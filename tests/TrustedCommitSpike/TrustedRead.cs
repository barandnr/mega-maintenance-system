using System.Collections.Concurrent;
using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;

namespace TrustedCommitSpike;

internal sealed record ServerActor(Guid Account, Guid Session, Guid Association);
internal sealed record SignedRead(Guid Challenge, ServerActor Actor, string Operation, string Projection, long Expires, byte[] Tag);
internal sealed record InventoryRow(Guid AssetId, string DisplayName);

internal interface IServerActorSource
{
    // Future A2 adapter obtains this from the verified server principal and trusted scope resolution.
    ValueTask<ServerActor?> GetAsync(CancellationToken cancellationToken);
}

internal sealed class SyntheticActorSource(ServerActor actor) : IServerActorSource
{
    internal ServerActor? Current { get; set; } = actor;

    public ValueTask<ServerActor?> GetAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Current);
    }
}

internal sealed class ServerSigner(byte[] key) : IDisposable
{
    internal const string InventoryRead = "customer.inventory.read";
    internal const string MinimumProjection = "current-minimum";
    private readonly ConcurrentBag<byte[]> observedTags = [];

    internal SignedRead Issue(Guid challenge, ServerActor actor, long expires)
    {
        var canonical = string.Join('|', "c1-c1a-v1", challenge.ToString("D"), actor.Account.ToString("D"),
            actor.Session.ToString("D"), actor.Association.ToString("D"), InventoryRead, MinimumProjection,
            expires.ToString(CultureInfo.InvariantCulture));
        var tag = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(canonical));
        observedTags.Add(tag);
        return new(challenge, actor, InventoryRead, MinimumProjection, expires, tag);
    }

    internal bool ContainsSigningMaterial(string text) =>
        ContainsBytes(text, key) || observedTags.Any(tag => ContainsBytes(text, tag));

    private static bool ContainsBytes(string text, byte[] bytes) =>
        text.Contains(Convert.ToHexString(bytes), StringComparison.OrdinalIgnoreCase)
        || text.Contains(Convert.ToBase64String(bytes), StringComparison.Ordinal);

    public void Dispose() => CryptographicOperations.ZeroMemory(key);
}

internal enum TestFault { None, HoldBeforeCommit, HoldAfterHeaders, BeforeHeaders }

internal sealed class RequestObservation(TestFault fault = TestFault.None)
{
    internal TestFault Fault { get; } = fault;
    internal int Backend { get; set; }
    internal int Buffered { get; set; }
    internal bool Committed { get; set; }
    internal string? SqlState { get; set; }
    internal string? Outcome { get; set; }
    internal TaskCompletionSource<bool> Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TaskCompletionSource<bool> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TaskCompletionSource<bool> Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}

internal sealed class TestObservation
{
    // Out-of-band instrumentation set by the fixture driver, never by the request.
    internal RequestObservation Next { get; set; } = new();
}

internal sealed class TrustedReader(NpgsqlDataSource pool, ServerSigner signer)
{
    internal const int MaxRows = 4;
    internal const int MaxDisplayBytes = 128;
    internal const int MaxResponseBytes = 1024;

    internal async Task<byte[]> ReadAndCommitAsync(ServerActor actor, RequestObservation observation, CancellationToken ct)
    {
        await using var connection = await pool.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var challenge = await Pg.Value<Guid>(connection, "SELECT spike_access.open_read()", ct);
        var observed = await Pg.Value<long>(connection, "SELECT floor(extract(epoch FROM clock_timestamp()))::bigint", ct);
        var proof = signer.Issue(challenge, actor, observed + 20);
        var rows = new List<InventoryRow>();
        // The fixture's exact-asset predicate is bounded independently of this trusted client's cap.
        // Reject oversized text in SQL instead of materializing it into the process.
        await using (var cmd = Pg.ReadCommand(connection, proof))
        await using (var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess, ct))
        {
            while (await reader.ReadAsync(ct))
            {
                if (rows.Count == MaxRows) throw new InvalidOperationException("Inventory row cap exceeded.");
                var id = reader.GetGuid(0);
                if (reader.IsDBNull(1)) throw new InvalidOperationException("Inventory field cap exceeded.");
                rows.Add(new(id, reader.GetString(1)));
            }
        }

        // The SECURITY DEFINER call has staged the required audit in this same transaction.
        var payload = JsonSerializer.SerializeToUtf8Bytes(rows, JsonSerializerOptions.Web);
        if (payload.Length > MaxResponseBytes) throw new InvalidOperationException("Inventory byte cap exceeded.");
        observation.Buffered = rows.Count;
        observation.Backend = connection.ProcessID;
        observation.Ready.TrySetResult(true);
        if (observation.Fault == TestFault.HoldBeforeCommit)
            await observation.Release.Task.WaitAsync(ct);

        await transaction.CommitAsync(ct);
        observation.Committed = true;
        ct.ThrowIfCancellationRequested();
        return payload;
    }
}

internal sealed partial class TestServer(
    IServerActorSource actorSource, TrustedReader reader, TestObservation observation, ILogger<TestServer> logger)
{
    internal static readonly TimeSpan ReadDeadline = TimeSpan.FromSeconds(5);

    internal async Task Handle(HttpContext context)
    {
        var active = observation.Next;
        context.Response.Headers.CacheControl = "no-store";
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        deadline.CancelAfter(ReadDeadline);
        try
        {
            var actor = await actorSource.GetAsync(deadline.Token);
            if (actor is null)
            {
                await Reject(context, active, StatusCodes.Status401Unauthorized, "unauthenticated");
                return;
            }

            var payload = await reader.ReadAndCommitAsync(actor, active, deadline.Token);
            if (active.Fault == TestFault.BeforeHeaders) throw new InvalidOperationException("Fixture exception detail.");
            context.Response.ContentType = "application/json";
            context.Response.ContentLength = payload.Length;
            if (active.Fault == TestFault.HoldAfterHeaders)
            {
                await context.Response.StartAsync(deadline.Token);
                await context.Response.Body.FlushAsync(deadline.Token);
                active.Ready.TrySetResult(true);
                await active.Release.Task.WaitAsync(deadline.Token);
                throw new InvalidOperationException("Fixture exception detail.");
            }
            await context.Response.Body.WriteAsync(payload, deadline.Token);
            active.Outcome = "published";
        }
        catch (Exception) when (context.RequestAborted.IsCancellationRequested)
        {
            active.Outcome = "client_disconnected";
            LogDisconnected(logger);
            context.Abort();
        }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            active.SqlState = error.SqlState;
            await Reject(context, active, StatusCodes.Status404NotFound, "not_found");
        }
        catch (Exception error)
        {
            if (error is PostgresException postgres) active.SqlState = postgres.SqlState;
            await Reject(context, active, StatusCodes.Status503ServiceUnavailable, "unavailable");
        }
        finally
        {
            active.Finished.TrySetResult(true);
        }
    }

    private async Task Reject(HttpContext context, RequestObservation active, int status, string reason)
    {
        if (context.Response.HasStarted)
        {
            active.Outcome = "response_started_aborted";
            LogStartedResponseAborted(logger);
            context.Abort();
            return;
        }
        active.Outcome = reason;
        LogClassification(logger, reason);
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json";
        context.Response.ContentLength = null;
        try
        {
            await context.Response.WriteAsJsonAsync(new { error = reason }, context.RequestAborted);
        }
        catch (Exception) when (context.RequestAborted.IsCancellationRequested)
        {
            active.Outcome = "client_disconnected";
            context.Abort();
        }
    }

    [LoggerMessage(1, LogLevel.Warning, "Spike request disconnected.")]
    private static partial void LogDisconnected(ILogger logger);

    [LoggerMessage(2, LogLevel.Warning, "Spike response aborted after headers.")]
    private static partial void LogStartedResponseAborted(ILogger logger);

    [LoggerMessage(3, LogLevel.Warning, "Spike request classified {Reason}.")]
    private static partial void LogClassification(ILogger logger, string reason);
}

internal static class Pg
{
    internal static NpgsqlCommand Command(NpgsqlConnection connection, string sql, params object[] values)
    {
        var command = new NpgsqlCommand(sql, connection);
        foreach (var value in values) command.Parameters.Add(new NpgsqlParameter { Value = value });
        return command;
    }

    internal static NpgsqlCommand ReadCommand(NpgsqlConnection connection, SignedRead proof) =>
        Command(connection, """
            SELECT asset_id, CASE WHEN octet_length(display_name) <= $9 THEN display_name END
            FROM spike_access.read_current($1,$2,$3,$4,$5,$6,$7,$8)
            LIMIT $10
            """, proof.Challenge, proof.Actor.Account, proof.Actor.Session, proof.Actor.Association,
            proof.Operation, proof.Projection, proof.Expires, proof.Tag, TrustedReader.MaxDisplayBytes, TrustedReader.MaxRows + 1);

    internal static async Task<T> Value<T>(NpgsqlConnection connection, string sql, CancellationToken ct = default, params object[] values)
    {
        await using var command = Command(connection, sql, values);
        return (T)(await command.ExecuteScalarAsync(ct) ?? throw new InvalidOperationException("Expected a database value."));
    }

    internal static async Task Execute(NpgsqlConnection connection, string sql, params object[] values)
    {
        await using var command = Command(connection, sql, values);
        await command.ExecuteNonQueryAsync();
    }
}
