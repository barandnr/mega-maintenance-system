using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MegaMaintenance.Application.Identity;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

internal sealed class InventoryReadAuditCapabilityFixture : IAsyncDisposable
{
    private const string Facade = "c2b_inventory_read_fixture";
    private readonly string executor = "c2b_executor_" + Guid.NewGuid().ToString("N");
    private readonly string verifier = "c2b_verifier_" + Guid.NewGuid().ToString("N");
    private readonly string syntheticPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private readonly byte[] key = RandomNumberGenerator.GetBytes(32);
    private readonly Guid scope = Guid.NewGuid();
    private readonly string database;
    private bool installed;

    private InventoryReadAuditCapabilityFixture(InventoryReadAuditMigrationTestStore store, int rows)
    {
        Store = store;
        database = new NpgsqlConnectionStringBuilder(store.Authority.ConnectionString).Database!;
        LeaseIssuer = new Issuer(key);
        Request = new ReadRequest(store.Account, store.Session, store.Authority.TerminalId, store.Authority.OrganizationId, store.Association);
        VisibleItems = Enumerable.Range(0, rows).Select(_ => Guid.NewGuid()).ToArray();
    }

    internal InventoryReadAuditMigrationTestStore Store { get; }
    internal Issuer LeaseIssuer { get; }
    internal ReadRequest Request { get; }
    internal Guid[] VisibleItems { get; }
    internal Guid OtherOrganization { get; } = Guid.NewGuid();
    internal Guid OtherAssociation { get; private set; }
    internal long InitialActorCount { get; private set; }

    internal static async Task<InventoryReadAuditCapabilityFixture> CreateAsync(
        string validatedConnection, string fault, int rows, int lifetimeMilliseconds)
    {
        var fixture = new InventoryReadAuditCapabilityFixture(await InventoryReadAuditMigrationTestStore.CreateAsync(validatedConnection), rows);
        try
        {
            await fixture.InstallAsync(fault, lifetimeMilliseconds);
            return fixture;
        }
        catch
        {
            await fixture.DisposeAsync();
            throw;
        }
    }

    private async Task InstallAsync(string fault, int lifetimeMilliseconds)
    {
        var otherTerminal = Store.Authority.Records.Installations.OtherTerminalId;
        Guid otherTerminalAssociation;
        await using (var writer = await Store.OpenOwnerAsync())
        await using (var seed = await writer.BeginTransactionAsync())
        {
            await Store.Authority.Records.BeginActorAsync(writer);
            await ExecuteAsync(writer, """
                INSERT INTO maintenance."Organizations"("Id","DisplayName","CreatedAtUtc")
                VALUES($1,'Synthetic C2b other organization',clock_timestamp())
                """, OtherOrganization);
            await ExecuteAsync(writer, "SET LOCAL ROLE mega_record_audit_writer");
            OtherAssociation = await Store.Authority.AssociationAsync(writer, OtherOrganization, Request.Terminal);
            otherTerminalAssociation = await Store.Authority.AssociationAsync(writer, OtherOrganization, otherTerminal);
            await seed.CommitAsync();
        }

        await using var admin = await Store.OpenAdminAsync();
        Assert.Matches("^mega_history_[a-f0-9]{32}_tests$", database);
        Assert.Equal(18, admin.PostgreSqlVersion.Major);
        Assert.Equal("mega_history_test_admin", admin.UserName);
        await using var installation = await admin.BeginTransactionAsync();
        await ExecuteAsync(admin, InventoryReadAuditCapabilitySql.Setup);
        await ExecuteAsync(admin, $"""
            CREATE ROLE {executor} LOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD '{syntheticPassword}';
            CREATE ROLE {verifier} NOLOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
            GRANT USAGE ON SCHEMA {Facade} TO {executor},{verifier};
            GRANT SELECT(inner_pad,outer_pad) ON {Facade}.seal TO {verifier};
            ALTER FUNCTION {Facade}.verify_tag(bytea,bytea) OWNER TO {verifier};
            GRANT EXECUTE ON FUNCTION {Facade}.open_challenge(),{Facade}.execute_read(bytea,bytea) TO {executor};
            """);
        // PostgreSQL's SHA-256 primitive verifies RFC 2104 HMAC. Only the isolated NOLOGIN verifier
        // can read the key-derived pads. The facade and the actual executor login have no such SELECT.
        var inner = HmacPad(key, 0x36);
        var outer = HmacPad(key, 0x5c);
        var sqlFault = fault is "omit-parent" or "duplicate-actor" or "query" or "slow-query" or "stale-actor" or "wrong-actor"
            ? fault : "none";
        try
        {
            var staleActor = await ScalarAsync<Guid>(admin, """
                SELECT "Id" FROM maintenance."AuditEvents" WHERE "ActorAccountId"=$1 AND "EventKind"=1
                ORDER BY "RecordedAtUtc" DESC LIMIT 1
                """, Request.Account);
            await ExecuteAsync(admin, """
                INSERT INTO c2b_inventory_read_fixture.seal VALUES(true,$1,$2,$3,$4,$5,$6,$7)
                """, Guid.NewGuid(), executor, lifetimeMilliseconds, inner, outer, sqlFault, staleActor);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(inner);
            CryptographicOperations.ZeroMemory(outer);
        }

        if (fault != "no-proof")
        {
            var sourceState = fault is "cycle" or "missing" or "revoked" or "wrong-origin" ? fault : "complete";
            await InsertScopeAsync(admin, scope, Request.Terminal, Request.Organization, Request.Association, sourceState);
            foreach (var item in VisibleItems)
                await InsertItemAsync(admin, scope, item);
        }
        // Same actor and the same terminal with another organization, and a distinct terminal. Neither
        // scope authorizes crossing or combining tuples from the signed request.
        var otherScope = Guid.NewGuid();
        await InsertScopeAsync(admin, otherScope, Request.Terminal, OtherOrganization, OtherAssociation, "missing");
        await InsertItemAsync(admin, otherScope, Guid.NewGuid());
        var otherTerminalScope = Guid.NewGuid();
        await InsertScopeAsync(admin, otherTerminalScope, otherTerminal, OtherOrganization, otherTerminalAssociation, "missing");
        await InsertItemAsync(admin, otherTerminalScope, Guid.NewGuid());

        switch (fault)
        {
            case "immediate":
                await ExecuteAsync(admin, """
                    ALTER TABLE maintenance."InventoryReadAuditDetails" ADD CONSTRAINT c2b_test_immediate CHECK(false)
                    """);
                break;
            case "omit-receipt":
                await ExecuteAsync(admin, InventoryReadAuditCapabilitySql.OmitReceipt);
                break;
            case "rewrite-parent":
                await ExecuteAsync(admin, InventoryReadAuditCapabilitySql.RewriteParent);
                break;
            case "commit-lock":
                await ExecuteAsync(admin, InventoryReadAuditCapabilitySql.HoldCommit);
                break;
        }
        InitialActorCount = await ScalarAsync<long>(admin, "SELECT count(*) FROM maintenance.\"AuditEvents\" WHERE \"EventKind\"=1");
        await installation.CommitAsync();
        installed = true;
    }

    private Task InsertScopeAsync(NpgsqlConnection admin, Guid id, Guid terminal, Guid organization, Guid association, string sourceState) =>
        ExecuteAsync(admin, """
            INSERT INTO c2b_inventory_read_fixture.synthetic_scopes
            VALUES($1,$2,$3,$4,$5,1,clock_timestamp()+interval '15 minutes',$6)
            """, id, Request.Account, terminal, organization, association, sourceState);

    private static Task InsertItemAsync(NpgsqlConnection admin, Guid scopeId, Guid id) => ExecuteAsync(admin, """
        INSERT INTO c2b_inventory_read_fixture.inventory(id,scope_id) VALUES($1,$2)
        """, id, scopeId);

    internal async Task RevokeSessionAsync()
    {
        await using var services = Store.Authority.Records.Factory.Services.CreateAsyncScope();
        await services.ServiceProvider.GetRequiredService<IAuthenticationSessions>().RevokeAsync(Request.Account, Request.Session, false);
    }

    internal async Task ExpireSessionAsync()
    {
        await using var admin = await Store.OpenAdminAsync();
        await ExecuteAsync(admin, """
            UPDATE public."UserSessions" SET "IdleExpiresAtUtc"="LastActivityAtUtc"+interval '1 microsecond' WHERE "Id"=$1
            """, Request.Session);
    }

    internal async Task ExpireScopeAsync()
    {
        await using var admin = await Store.OpenAdminAsync();
        await ExecuteAsync(admin, """
            UPDATE c2b_inventory_read_fixture.synthetic_scopes SET valid_until_utc=clock_timestamp() WHERE id=$1
            """, scope);
    }

    internal async Task<NpgsqlConnection> OpenExecutorAsync(bool pooled = false)
    {
        var settings = new NpgsqlConnectionStringBuilder(Store.Authority.ConnectionString)
        {
            Username = executor,
            Password = syntheticPassword,
            Pooling = pooled,
            MaxPoolSize = 1,
            Timeout = 5,
            CommandTimeout = 15
        };
        var connection = new NpgsqlConnection(settings.ConnectionString);
        try
        {
            await connection.OpenAsync();
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    internal async Task WaitForCommitBlockAsync(int pid, int blocker)
    {
        await using var observer = await Store.OpenAdminAsync();
        var start = Stopwatch.GetTimestamp();
        do
        {
            if (await ScalarAsync<bool>(observer, "SELECT $2=ANY(pg_blocking_pids($1))", pid, blocker)) return;
            await Task.Delay(20);
        } while (Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(5));
        throw new TimeoutException("The database session did not reach the test's commit blocker.");
    }

    internal async Task<int> GetExecutorPidAsync(NpgsqlConnection connection)
    {
        Assert.Equal(executor, await ScalarAsync<string>(connection, "SELECT session_user::text"));
        return await ScalarAsync<int>(connection, "SELECT pg_backend_pid()");
    }

    internal async Task<Envelope> CreateInvalidEnvelopeAsync(NpgsqlConnection connection, string fault)
    {
        var challenge = await OpenChallengeAsync(connection);
        var issuer = LeaseIssuer;
        var raw = Issuer.Canonical(challenge, Request);
        var fields = raw.Split('|');
        switch (fault)
        {
            case "tag":
                var validTag = issuer.Issue(challenge, Request);
                validTag.Tag[0] ^= 1;
                return validTag;
            case "payload":
                var original = issuer.Issue(challenge, Request);
                var changed = Issuer.Canonical(challenge, Request with { ReadKind = 3 });
                return original with { Payload = Encoding.UTF8.GetBytes(changed) };
            case "key":
                var wrongKey = RandomNumberGenerator.GetBytes(32);
                try { return new Issuer(wrongKey).Issue(challenge, Request); }
                finally { CryptographicOperations.ZeroMemory(wrongKey); }
            case "version":
                fields[0] = "2";
                break;
            case "audience":
                fields[1] = Guid.NewGuid().ToString("D");
                break;
            case "login":
                fields[2] = "different_test_login";
                break;
            case "deadline":
                fields[6] = (challenge.DeadlineUs + 1).ToString(CultureInfo.InvariantCulture);
                break;
            case "external-count":
                return issuer.SignRaw(raw + "|42");
            default:
                throw new ArgumentOutOfRangeException(nameof(fault));
        }
        return issuer.SignRaw(string.Join('|', fields));
    }

    internal async Task ReadAndPublishAsync(NpgsqlConnection connection, Publisher publisher, ReadRequest request,
        Func<ReadResult, Task>? beforeCommit = null, Func<NpgsqlTransaction, Task>? commit = null)
    {
        publisher.Outcome = CommitOutcome.NotConfirmed;
        publisher.Result = null;
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var challengeStart = Stopwatch.GetTimestamp();
        var challenge = await OpenChallengeAsync(connection);
        var envelope = LeaseIssuer.Issue(challenge, request);
        var buffer = await ExecuteReadAsync(connection, envelope);
        if (beforeCommit is not null) await beforeCommit(buffer);
        try
        {
            if (commit is null) await transaction.CommitAsync();
            else await commit(transaction);
            // Test-only independent observation. A normal driver return can also acknowledge a rollback.
            await using var observer = await Store.OpenAdminAsync();
            var confirmed = await ScalarAsync<bool>(observer, """
                SELECT coalesce(pg_xact_status($2::text::xid8) = 'committed', false) AND EXISTS (
                    SELECT 1 FROM maintenance."InventoryReadAuditDetails" d
                    JOIN maintenance."AuditEvents" a ON a."Id" = d."AuditEventId"
                    WHERE d."AuditEventId" = $1 AND d."DatabaseTransactionId" = $2::text::xid8
                        AND a."EventKind" = 17 AND a."DatabaseTransactionId" = d."DatabaseTransactionId")
                """, buffer.AuditId, challenge.Xid);
            if (!confirmed) return;
        }
        catch (Exception error) when (error is IOException or OperationCanceledException
            || error is NpgsqlException npgsql && (npgsql.SqlState is null or "57P01" || npgsql.SqlState.StartsWith("08", StringComparison.Ordinal)))
        {
            publisher.Outcome = CommitOutcome.Unknown;
            throw;
        }
        publisher.Outcome = CommitOutcome.Confirmed;
        // Start before the challenge command. This makes SQL/network time conservative relative to the
        // DB's reported remaining validity, and the SQL result can shorten it after live A2 validation.
        if (Stopwatch.GetElapsedTime(challengeStart) < TimeSpan.FromMicroseconds(buffer.DeadlineUs - challenge.ObservedUs))
            publisher.Result = buffer;
    }

    internal static async Task<Challenge> OpenChallengeAsync(NpgsqlConnection connection)
    {
        await using var command = Command(connection, $"SELECT * FROM {Facade}.open_challenge()");
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        var challenge = new Challenge(reader.GetGuid(0), reader.GetString(1), reader.GetInt32(2), reader.GetString(3),
            reader.GetInt64(4), reader.GetInt64(5), reader.GetInt64(6));
        Assert.False(await reader.ReadAsync());
        return challenge;
    }

    internal static async Task<ReadResult> ExecuteReadAsync(NpgsqlConnection connection, Envelope envelope)
    {
        await using var command = Command(connection, $"SELECT * FROM {Facade}.execute_read($1,$2)", envelope.Payload, envelope.Tag);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        var result = new ReadResult(reader.GetGuid(0), reader.GetInt64(1), reader.GetFieldValue<Guid[]>(2), reader.GetInt64(3));
        Assert.False(await reader.ReadAsync());
        return result;
    }

    internal static async Task<T> ScalarAsync<T>(NpgsqlConnection connection, string sql, params object[] values)
    {
        await using var command = Command(connection, sql, values);
        return Assert.IsType<T>(await command.ExecuteScalarAsync());
    }

    internal static async Task ExecuteAsync(NpgsqlConnection connection, string sql, params object[] values)
    {
        await using var command = Command(connection, sql, values);
        await command.ExecuteNonQueryAsync();
    }

    private static NpgsqlCommand Command(NpgsqlConnection connection, string sql, params object[] values)
    {
        var command = new NpgsqlCommand(sql, connection);
        foreach (var value in values) command.Parameters.Add(new NpgsqlParameter { Value = value });
        return command;
    }

    private static byte[] HmacPad(byte[] key, byte value)
    {
        var pad = Enumerable.Repeat(value, 64).ToArray();
        for (var index = 0; index < key.Length; index++) pad[index] ^= key[index];
        return pad;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (installed)
            {
                await using var admin = await Store.OpenAdminAsync();
                // The established isolated runner keeps fixture databases for diagnostics. Close the
                // temporary account and both entry points without deleting fixture data.
                await ExecuteAsync(admin, $"""
                    ALTER ROLE {executor} NOLOGIN PASSWORD NULL;
                    REVOKE EXECUTE ON FUNCTION {Facade}.open_challenge(),{Facade}.execute_read(bytea,bytea) FROM {executor};
                    """);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            await Store.DisposeAsync();
        }
    }

    internal sealed class Issuer(byte[] key)
    {
        private readonly ConcurrentDictionary<(int Backend, string Xid), byte> issued = new();

        internal Envelope Issue(Challenge challenge, ReadRequest request)
        {
            if (!issued.TryAdd((challenge.Backend, challenge.Xid), 0))
                throw new InvalidOperationException("The synthetic trusted lease has already issued its envelope.");
            return SignRaw(Canonical(challenge, request));
        }

        // Test-only helper for signing intentionally incorrect fields. The publisher uses Issue.
        internal Envelope SignRaw(string canonical)
        {
            var payload = Encoding.UTF8.GetBytes(canonical);
            return new Envelope(payload, HMACSHA256.HashData(key, payload));
        }

        internal static string Canonical(Challenge challenge, ReadRequest request) => string.Create(CultureInfo.InvariantCulture,
            $"1|{challenge.Audience:D}|{challenge.Executor}|{challenge.Backend}|{challenge.Xid}|{challenge.Nonce}|{challenge.DeadlineUs}|{request.Account:D}|{request.Session:D}|{request.Operation}|{request.Projection}|{request.Mode}|{request.ReadKind}|{request.Terminal:D}|{request.Organization:D}|{request.Association:D}");
    }

    internal sealed class Publisher
    {
        internal CommitOutcome Outcome { get; set; }
        internal ReadResult? Result { get; set; }
    }

    internal enum CommitOutcome { NotConfirmed, Confirmed, Unknown }
    internal sealed record ReadRequest(Guid Account, Guid Session, Guid Terminal, Guid Organization, Guid Association,
        short Operation = 1, short Projection = 1, short Mode = 1, short ReadKind = 2);
    internal sealed record Challenge(Guid Audience, string Executor, int Backend, string Xid, long Nonce, long DeadlineUs, long ObservedUs);
    internal sealed record Envelope(byte[] Payload, byte[] Tag);
    internal sealed record ReadResult(Guid AuditId, long Count, Guid[] Items, long DeadlineUs);
}
