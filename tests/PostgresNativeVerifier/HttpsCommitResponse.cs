using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Npgsql;

namespace PostgresNativeVerifier;

internal enum CommitFault { None, MissingReceipt, AbortedTransaction, LostAcknowledgement, WrongCorrelation }

internal sealed record CommitEvidence(Guid Correlation, string Xid, int BackendPid, Guid Audience, Guid Epoch,
    int Length, DateTimeOffset ExpiresAtUtc);

internal sealed class CommitRequest(int length = 64, CommitFault fault = CommitFault.None)
{
    internal int Length { get; } = length;
    internal CommitFault Fault { get; } = fault;
    internal Func<CancellationToken, Task>? BeforeCommit { get; init; }
    internal Func<CancellationToken, Task>? BeforeObserve { get; init; }
    internal Action? BeforePublish { get; init; }
    internal CommitEvidence? Evidence { get; set; }
    internal bool CommitReturned { get; set; }
    internal bool ObserverAttempted { get; set; }
    internal bool ObserverConfirmed { get; set; }
    internal string? FailureSqlState { get; set; }
    internal bool ClientAborted { get; set; }
    internal TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}

internal sealed class HttpsCommitResponse(HttpsA2Proof proof, NpgsqlDataSource observer)
{
    internal const int MaximumBytes = 64 * 1024;
    internal const byte SyntheticByte = 0x41;
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(5);
    private readonly object fenceGate = new();
    private bool fenced;
    private CommitRequest? nextRequest;

    internal void Arm(CommitRequest request) =>
        Checks.Require(Interlocked.CompareExchange(ref nextRequest, request, null) is null,
            "A synthetic commit request was already armed.");

    internal Task<IResult> ExecuteNextAsync(HttpContext http) => Interlocked.Exchange(ref nextRequest, null) is { } request
        ? ExecuteAsync(http, request) : Task.FromResult(Unavailable());

    internal void CloseFence()
    {
        lock (fenceGate)
            fenced = true;
    }

    private async Task<IResult> ExecuteAsync(HttpContext http, CommitRequest request)
    {
        var started = Stopwatch.GetTimestamp();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);
        deadline.CancelAfter(Budget);
        var cancellation = deadline.Token;
        byte[]? buffer = null;
        try
        {
            lock (fenceGate)
            {
                if (fenced)
                    return Unavailable();
            }

            var committed = await proof.TryVerifyAsync(http, async (connection, transaction, attempt, wire, token) =>
            {
                if (request.Length is < 1 or > MaximumBytes)
                    return false;

                var fields = attempt.Fields;
                var evidence = new CommitEvidence(Guid.NewGuid(), fields.Challenge.TransactionId.ToString(CultureInfo.InvariantCulture),
                    checked((int)fields.Challenge.BackendPid), fields.Domain.Audience, fields.Domain.DatabaseEpoch,
                    request.Length, fields.Challenge.ExpiresAtUtc);
                await using var durability = VerifierFixture.Command(connection, "SET LOCAL synchronous_commit TO on", transaction);
                await durability.ExecuteNonQueryAsync(token);
                await using var stage = VerifierFixture.Command(connection, """
                    SELECT c3a3c_api.stage_result($1, $2, $3, $4, $5)
                    """, transaction, wire, attempt.Payload, evidence.Correlation, evidence.Length,
                    request.Fault == CommitFault.MissingReceipt);
                if (!Equals(true, await stage.ExecuteScalarAsync(token)))
                    return false;

                request.Evidence = evidence;
                buffer = new byte[evidence.Length];
                Array.Fill(buffer, SyntheticByte);
                if (request.BeforeCommit is { } beforeCommit)
                    await beforeCommit(token);
                if (request.Fault == CommitFault.AbortedTransaction)
                    await AbortTransactionAsync(connection, transaction, token);

                await transaction.CommitAsync(token);
                if (request.Fault == CommitFault.LostAcknowledgement)
                    throw new IOException("Synthetic loss of the commit result at the caller boundary.");

                request.CommitReturned = true;
                return true;
            }, cancellation);

            if (!committed || buffer is null || request.Evidence is not { } expected)
                return Unavailable();
            if (request.BeforeObserve is { } beforeObserve)
                await beforeObserve(cancellation);
            var lookup = request.Fault == CommitFault.WrongCorrelation ? expected with { Correlation = Guid.NewGuid() } : expected;
            request.ObserverAttempted = true;
            request.ObserverConfirmed = await ConfirmAsync(lookup, cancellation);
            if (!request.ObserverConfirmed)
                return Unavailable();

            request.BeforePublish?.Invoke();
            var responseStart = TryStartAsync(http.Response, expected, started, cancellation);
            if (responseStart is null)
                return Unavailable();

            await responseStart;
            await http.Response.Body.WriteAsync(buffer, cancellation);
            return Results.Empty;
        }
        catch (Exception failure) when (failure is NpgsqlException or IOException or TimeoutException
            || (failure is OperationCanceledException && cancellation.IsCancellationRequested))
        {
            request.FailureSqlState = (failure as PostgresException)?.SqlState;
            if (http.Response.HasStarted || http.RequestAborted.IsCancellationRequested)
            {
                http.Abort();
                return Results.Empty;
            }

            // A failed StartAsync can leave the proposed headers on a response that has not started.
            http.Response.ContentType = null;
            http.Response.ContentLength = null;
            return Unavailable();
        }
        finally
        {
            if (buffer is not null)
                CryptographicOperations.ZeroMemory(buffer);
            request.ClientAborted = http.RequestAborted.IsCancellationRequested;
            request.Finished.TrySetResult();
        }
    }

    private Task? TryStartAsync(HttpResponse response, CommitEvidence evidence, long started, CancellationToken cancellation)
    {
        lock (fenceGate)
        {
            if (fenced || response.HasStarted || cancellation.IsCancellationRequested
                || Stopwatch.GetElapsedTime(started) >= Budget || DateTimeOffset.UtcNow >= evidence.ExpiresAtUtc)
                return null;

            response.StatusCode = StatusCodes.Status200OK;
            response.ContentType = "application/octet-stream";
            response.ContentLength = evidence.Length;
            return response.StartAsync(cancellation);
        }
    }

    internal async Task<bool> ConfirmAsync(CommitEvidence evidence, CancellationToken cancellation)
    {
        await using var connection = await observer.OpenConnectionAsync(cancellation);
        await using var transaction = await connection.BeginTransactionAsync(cancellation);
        await using var readOnly = VerifierFixture.Command(connection, "SET TRANSACTION READ ONLY", transaction);
        await readOnly.ExecuteNonQueryAsync(cancellation);
        await using var verify = VerifierFixture.Command(connection, """
            SELECT c3a3c_api.confirm_result($1, $2, $3, $4, $5, $6)
            """, transaction, evidence.Correlation, evidence.Xid, evidence.BackendPid,
            evidence.Audience, evidence.Epoch, evidence.Length);
        return Equals(true, await verify.ExecuteScalarAsync(cancellation));
    }

    private static async Task AbortTransactionAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellation)
    {
        await using var failure = VerifierFixture.Command(connection, "SELECT 1 / 0", transaction);
        try
        {
            await failure.ExecuteNonQueryAsync(cancellation);
            throw new TestFailure("The synthetic SQL error did not abort the commit transaction.");
        }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.DivisionByZero)
        {
            // The aborted transaction allows PostgreSQL to return a ROLLBACK tag for the subsequent COMMIT.
        }
    }

    private static IResult Unavailable() => Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
}
