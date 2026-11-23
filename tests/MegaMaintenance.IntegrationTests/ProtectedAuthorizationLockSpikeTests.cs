using System.Data;
using System.Diagnostics;
using Npgsql;
using Xunit.Abstractions;
using static MegaMaintenance.IntegrationTests.ProtectedAuthorizationLockSpikeStore;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class ProtectedAuthorizationLockSpikeTests(IdentityDatabaseFixture database, ITestOutputHelper output)
{
    [Fact]
    public async Task ReadOwnerTakesShareLocksAndTheStatementGuardRejectsEveryFormOfLockColumnUpdate()
    {
        await using var store = await CreateStoreAsync();
        await using var reader = await store.OpenReadOwnerAsync();
        await using var transaction = await reader.BeginTransactionAsync();
        await HistoryTestSupport.ExecuteAsync(reader, "SET LOCAL search_path=pg_temp,public");
        Assert.True(await store.HasLiveScopeRowsAsync(reader));
        Assert.Null(await ReadAsync(reader, """
            SELECT "Id" FROM maintenance."AccountTerminalGrants"
            WHERE "AccountId"=$1 AND "TerminalId"=$2 AND "RevokedAtUtc" IS NULL FOR SHARE
            """, store.Account, store.Authority.TerminalId));
        Assert.Null(await ReadAsync(reader, """
            SELECT "Id", "SourcePermissionGrantId" FROM maintenance."AccountPermissionGrants"
            WHERE "TerminalGrantId"=$1 AND "RevokedAtUtc" IS NULL FOR SHARE
            """, Guid.NewGuid()));
        await LockAssetAsync(reader, store.Authority.Records.Installations.AssetId);
        Assert.IsType<long>(await ReadAsync(reader, """
            SELECT "LastTreeVersion" FROM maintenance."TerminalLocationHistoryHeads" WHERE "TerminalId"=$1 FOR SHARE
            """, store.Authority.TerminalId));
        Assert.Equal(store.Authority.Records.PositionId, await ReadAsync(reader, """
            SELECT "Id" FROM maintenance."FunctionalPositions" WHERE "Id"=$1 AND "TerminalId"=$2 FOR SHARE
            """, store.Authority.Records.PositionId, store.Authority.TerminalId));

        foreach (var target in Targets)
        {
            var table = target.QualifiedName;
            // No live permission/source-chain row is seeded. These statements check the ACL for every target.
            Assert.Null(await ReadAsync(reader, $"""SELECT "{target.ReadColumns[0]}" FROM {table} WHERE false FOR SHARE"""));
            await RejectAsync(reader, $"""UPDATE {table} SET "{target.ReadColumns[0]}"=NULL WHERE false""", "42501");
            await RejectAsync(reader, $"UPDATE {table} SET {LockColumn}=true", "23514", GuardMessage);
            await RejectAsync(reader, $"UPDATE {table} SET {LockColumn}=false", "23514", GuardMessage);
            await RejectAsync(reader, $"UPDATE {table} SET {LockColumn}=true WHERE false", "23514", GuardMessage);
        }

        await transaction.RollbackAsync();
        await using var observer = await store.Authority.OpenAdminAsync();
        foreach (var target in Targets)
            Assert.Equal(0L, await ReadAsync(observer, $"SELECT count(*) FROM {target.QualifiedName} WHERE {LockColumn}"));
        output.WriteLine("FOR SHARE granted on 8 real targets; business-column UPDATE denied (42501); changed, no-op and zero-row lock-column UPDATE rejected by the statement guard (23514).");
    }

    [Fact]
    public async Task ReadOwnerAndRuntimeHaveOnlyTheirIntendedPrivileges()
    {
        await using var store = await CreateStoreAsync();
        await using var reader = await store.OpenReadOwnerAsync();
        await using var runtime = await store.Authority.Records.OpenApiRuntimeAsync();
        await using var admin = await store.Authority.OpenAdminAsync();
        Assert.Equal(store.Role, await ReadAsync(reader, "SELECT current_user::text"));
        Assert.Equal(store.Role, await ReadAsync(reader, "SELECT session_user::text"));
        Assert.Equal("mega_app_runtime", await ReadAsync(runtime, "SELECT current_user::text"));
        Assert.Equal(true, await ReadAsync(admin, """
            SELECT NOT (rolcanlogin OR rolsuper OR rolinherit OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls)
                AND NOT EXISTS (SELECT 1 FROM pg_auth_members m WHERE m.member=r.oid OR m.roleid=r.oid)
            FROM pg_roles r WHERE r.rolname=$1
            """, store.Role));
        Assert.Equal(true, await ReadAsync(admin, """
            SELECT NOT p.prosecdef AND p.proowner<>$1::regrole
                AND p.proconfig @> ARRAY['search_path=pg_catalog, pg_temp']
                AND NOT EXISTS (SELECT 1 FROM aclexplode(coalesce(p.proacl,acldefault('f',p.proowner))) a WHERE a.grantee=0)
                AND NOT has_function_privilege($1::name,p.oid,'EXECUTE')
                AND NOT has_function_privilege('mega_app_runtime',p.oid,'EXECUTE')
                AND EXISTS (SELECT 1 FROM pg_default_acl d WHERE d.defaclrole=$1::regrole
                    AND d.defaclnamespace=0 AND d.defaclobjtype='f'
                    AND NOT EXISTS (SELECT 1 FROM aclexplode(d.defaclacl) a WHERE a.grantee=0))
            FROM pg_proc p WHERE p.oid='maintenance.c1d_spike_reject_lock_update()'::regprocedure
            """, store.Role));
        Assert.Equal(2L, await ReadAsync(admin, """
            SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
            WHERE c.relname='__EFMigrationsHistory' AND n.nspname IN ('public','maintenance')
            """));

        foreach (var target in Targets)
        {
            Assert.Equal(true, await ReadAsync(admin, """
                SELECT c.relowner<>$1::regrole
                    AND NOT has_table_privilege($1::name,c.oid,'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER,MAINTAIN')
                    AND NOT has_any_column_privilege($1::name,c.oid,'INSERT,REFERENCES')
                    AND NOT EXISTS (SELECT 1 FROM aclexplode(coalesce(c.relacl,acldefault('r',c.relowner))) acl
                        WHERE acl.grantee=0)
                    AND (SELECT bool_and(
                        has_column_privilege($1::name,c.oid,a.attnum,'SELECT')=(a.attname::text=ANY($3))
                        AND has_column_privilege($1::name,c.oid,a.attnum,'UPDATE')=(a.attname='c1d_spike_lock_only')
                        AND NOT has_column_privilege($1::name,c.oid,a.attnum,'UPDATE WITH GRANT OPTION')
                        AND NOT EXISTS (SELECT 1 FROM aclexplode(a.attacl) acl WHERE acl.grantee=0))
                        FROM pg_attribute a WHERE a.attrelid=c.oid AND a.attnum>0 AND NOT a.attisdropped)
                    AND EXISTS (SELECT 1 FROM pg_trigger t JOIN pg_attribute a ON a.attrelid=t.tgrelid
                        WHERE t.tgrelid=c.oid AND t.tgfoid='maintenance.c1d_spike_reject_lock_update()'::regprocedure
                        AND t.tgtype=18 AND t.tgenabled='A' AND a.attnum=ANY(t.tgattr) AND a.attname='c1d_spike_lock_only')
                FROM pg_class c WHERE c.oid=$2::regclass
                """, store.Role, target.QualifiedName, target.ReadColumns));
            if (target.Schema == "maintenance")
            {
                Assert.Equal(true, await ReadAsync(admin, """
                    SELECT NOT has_table_privilege('mega_app_runtime',$1::regclass,
                        'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER,MAINTAIN')
                    AND NOT has_any_column_privilege('mega_app_runtime',$1::regclass,'SELECT,INSERT,UPDATE,REFERENCES')
                    """, target.QualifiedName));
                await RefusedAsync("42501", () => ReadAsync(runtime,
                    $"""SELECT "{target.ReadColumns[0]}" FROM {target.QualifiedName} WHERE false FOR SHARE"""));
            }
        }

        foreach (var deniedRole in new[] { "mega_tests", "mega_record_audit_writer", "mega_location_history_writer", "mega_asset_installation_writer" })
        {
            await RefusedAsync("42501", () => HistoryTestSupport.ExecuteAsync(reader, "SET ROLE " + deniedRole));
            await RefusedAsync("42501", () => HistoryTestSupport.ExecuteAsync(runtime, "SET ROLE " + deniedRole));
        }
        await RefusedAsync("42501", () => HistoryTestSupport.ExecuteAsync(runtime, "SET ROLE " + store.Role));
        foreach (var sql in new[]
        {
            "CREATE TABLE maintenance.c1d_forbidden(id int)",
            "CREATE TABLE public.c1d_forbidden(id int)",
            """ALTER TABLE maintenance."AccountOrganizationMemberships" DISABLE TRIGGER c1d_spike_reject_lock_update""",
            """ALTER TABLE maintenance."AccountOrganizationMemberships" ADD COLUMN c1d_forbidden int""",
            """ALTER FUNCTION maintenance.c1d_spike_reject_lock_update() RENAME TO c1d_forbidden""",
            "SET session_replication_role=replica",
            "SELECT maintenance.authority_permission_live(NULL::uuid)",
            "SELECT maintenance.c1d_spike_reject_lock_update()"
        })
            await RefusedAsync("42501", () => HistoryTestSupport.ExecuteAsync(reader, sql));

        output.WriteLine("Catalog verified restricted NOLOGIN owner, exact column grants, no PUBLIC ACL or function default EXECUTE, and ENABLE ALWAYS statement guards. Existing A2 runtime Identity grants were left intact.");
    }

    [Theory]
    [InlineData(true, true, true, IsolationLevel.ReadCommitted)]
    [InlineData(false, true, false, IsolationLevel.ReadCommitted)]
    [InlineData(true, false, false, IsolationLevel.ReadCommitted)]
    [InlineData(false, false, false, IsolationLevel.ReadCommitted)]
    [InlineData(true, false, false, IsolationLevel.Serializable)]
    [InlineData(false, false, false, IsolationLevel.Serializable)]
    public async Task SameRowShareLockSerializesWithExistingC1aWriter(
        bool membership, bool readerFirst, bool commitRead, IsolationLevel isolation)
    {
        await using var store = await CreateStoreAsync();
        await using var reader = await store.OpenReadOwnerAsync();
        await using var writer = await store.Authority.OpenAsync();
        await using var observer = await store.Authority.OpenAdminAsync();
        await using var readTransaction = await reader.BeginTransactionAsync(isolation);
        await using var writeTransaction = await writer.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        await store.Authority.BeginWriterAsync(writer);
        Assert.Equal("mega_record_audit_writer", await ReadAsync(writer, "SELECT current_user::text"));
        if (readerFirst)
        {
            Assert.True(await store.HasLiveScopeRowsAsync(reader));
            var pending = store.CloseScopeAsync(writer, membership);
            await WaitForBlockAsync(observer, writer, reader);
            if (commitRead)
                await readTransaction.CommitAsync();
            else
                await readTransaction.RollbackAsync();
            Assert.Equal(1, await pending);
            await writeTransaction.CommitAsync();
        }
        else
        {
            Assert.Equal(1, await store.CloseScopeAsync(writer, membership));
            var pending = store.HasLiveScopeRowsAsync(reader);
            await WaitForBlockAsync(observer, reader, writer);
            await writeTransaction.CommitAsync();
            if (isolation == IsolationLevel.Serializable)
                await RefusedAsync("40001", () => pending);
            else
                Assert.False(await pending);
            await readTransaction.RollbackAsync();
        }

        await using var fresh = await reader.BeginTransactionAsync();
        Assert.False(await store.HasLiveScopeRowsAsync(reader));
        await fresh.RollbackAsync();
        Assert.Equal(2L, await ReadAsync(observer, """
            SELECT count(*) FROM maintenance."AuditEvents" WHERE "EventKind"=15
                AND CASE WHEN $1 THEN "TargetMembershipAccountId"=$2 ELSE "TargetAssociationId"=$3 END
            """, membership, store.Account, store.Association));
        output.WriteLine($"pg_blocking_pids: membership={membership}, read-first={readerFirst}, read-commit={commitRead}, isolation={isolation}. Existing C1-A writer committed with its audit and a fresh read rejected the scope.");
    }

    [Theory]
    [InlineData(false, "55P03")]
    [InlineData(true, "57014")]
    public async Task LockTimeoutAndCancellationCloseThePendingRead(bool cancel, string sqlState)
    {
        await using var store = await CreateStoreAsync();
        await using var reader = await store.OpenReadOwnerAsync();
        await using var writer = await store.Authority.OpenAsync();
        await using var observer = await store.Authority.OpenAdminAsync();
        await using var writeTransaction = await writer.BeginTransactionAsync();
        await using var readTransaction = await reader.BeginTransactionAsync();
        await store.Authority.BeginWriterAsync(writer);
        Assert.Equal(1, await store.CloseScopeAsync(writer, membership: true));
        if (!cancel)
            await HistoryTestSupport.ExecuteAsync(reader, "SET LOCAL lock_timeout='1s'");

        var pending = store.HasLiveScopeRowsAsync(reader);
        if (cancel)
        {
            await WaitForBlockAsync(observer, reader, writer);
            Assert.Equal(true, await ReadAsync(observer, "SELECT pg_cancel_backend($1)", reader.ProcessID));
        }
        await RefusedAsync(sqlState, () => pending);
        await RefusedAsync("25P02", () => ReadAsync(reader, "SELECT 1"));
        await readTransaction.RollbackAsync();
        await writeTransaction.CommitAsync();
        await using var fresh = await reader.BeginTransactionAsync();
        Assert.False(await store.HasLiveScopeRowsAsync(reader));
        await fresh.RollbackAsync();
        output.WriteLine($"Blocked read aborted with {sqlState}; failed transaction rejected further SQL (25P02), fresh scope rejected after revoke.");
    }

    [Fact]
    public async Task PostgreSqlDeadlockRejectsOneTransactionWhenAuthorityRowsAreLockedOutOfOrder()
    {
        await using var store = await CreateStoreAsync();
        await using var reader = await store.OpenReadOwnerAsync();
        await using var writer = await store.Authority.OpenAsync();
        await using var observer = await store.Authority.OpenAdminAsync();
        await using var readTransaction = await reader.BeginTransactionAsync();
        await using var writeTransaction = await writer.BeginTransactionAsync();
        await store.Authority.BeginWriterAsync(writer);

        Assert.Equal(store.Account, await ReadAsync(reader, """
            SELECT "AccountId" FROM maintenance."AccountOrganizationMemberships" WHERE "AccountId"=$1 FOR SHARE
            """, store.Account));
        // Reverse membership/association order intentionally to verify the failure contract.
        Assert.Equal(1, await store.CloseScopeAsync(writer, membership: false));
        var read = store.HasLiveScopeRowsAsync(reader);
        await WaitForBlockAsync(observer, reader, writer);
        var write = store.CloseScopeAsync(writer, membership: true);
        var states = await Task.WhenAll(GetSqlStateAsync(read), GetSqlStateAsync(write));
        Assert.Single(states, state => state is null);
        Assert.Single(states, state => state == "40P01");
        await RefusedAsync("25P02", () => ReadAsync(states[0] == "40P01" ? reader : writer, "SELECT 1"));
        await readTransaction.RollbackAsync();
        await writeTransaction.RollbackAsync();
        output.WriteLine("Reverse authority row ordering produced SQLSTATE 40P01 and the failed transaction rejected further SQL (25P02).");
    }

    [Fact]
    public async Task CurrentB26AssetAdvisoryLockCoordinatesWithTheExistingInstallationWriter()
    {
        await using var store = await CreateStoreAsync();
        await using var reader = await store.OpenReadOwnerAsync();
        await using var writer = await store.Authority.OpenAsync();
        await using var observer = await store.Authority.OpenAdminAsync();
        await using var readTransaction = await reader.BeginTransactionAsync();
        await using var writeTransaction = await writer.BeginTransactionAsync();
        var correlation = await store.Authority.Records.BeginActorAsync(writer);
        Assert.True(await store.HasLiveScopeRowsAsync(reader));
        var asset = store.Authority.Records.Installations.AssetId;
        var installation = store.Authority.Records.InstallationId;
        await LockAssetAsync(reader, asset);
        await using var close = InstallationTestStore.CloseCommand(writer, asset, installation);
        close.CommandTimeout = 12;
        var pending = close.ExecuteNonQueryAsync();
        await WaitForBlockAsync(observer, writer, reader);
        await readTransaction.CommitAsync();
        await pending;
        await writeTransaction.CommitAsync();
        Assert.Equal(true, await ReadAsync(observer, """
            SELECT "ClosedRecordedAtUtc" IS NOT NULL FROM maintenance."AssetInstallations" WHERE "Id"=$1
            """, installation));
        Assert.Equal(1L, await ReadAsync(observer, """
            SELECT count(*) FROM maintenance."AuditEvents"
            WHERE "CorrelationId"=$1 AND "EventKind"=2 AND "TargetInstallationId"=$2
            """, correlation, installation));
        output.WriteLine("Existing B2.6 installation close waited on the exact shared asset advisory key and committed after release.");
    }

    [Fact]
    public async Task SeparateCoordinationRowSerializesCooperatingParticipantsOnTheSameKey()
    {
        await using var store = await CreateStoreAsync();
        await using var coordinator = await store.Authority.OpenAdminAsync();
        await using var reader = await store.Authority.OpenAdminAsync();
        await using var writer = await store.Authority.OpenAdminAsync();
        await using var observer = await store.Authority.OpenAdminAsync();
        await HistoryTestSupport.ExecuteAsync(coordinator, """
            -- Spike-only stand-in for a coordination key used by every writer and reader.
            CREATE TABLE maintenance.c1d_spike_coordination (id uuid PRIMARY KEY);
            """);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        await ExecuteAsync(coordinator, "INSERT INTO maintenance.c1d_spike_coordination(id) VALUES ($1), ($2)", first, second);
        await using var readTransaction = await reader.BeginTransactionAsync();
        await using var writeTransaction = await writer.BeginTransactionAsync();
        const string shared = "SELECT id FROM maintenance.c1d_spike_coordination WHERE id=$1 FOR SHARE";
        const string exclusive = "SELECT id FROM maintenance.c1d_spike_coordination WHERE id=$1 FOR UPDATE";
        Assert.Equal(first, await ReadAsync(reader, shared, first));
        Assert.Equal(second, await ReadAsync(writer, exclusive, second));
        var pending = ReadAsync(writer, exclusive, first);
        await WaitForBlockAsync(observer, writer, reader);
        await readTransaction.RollbackAsync();
        Assert.Equal(first, await pending);
        await writeTransaction.CommitAsync();
        output.WriteLine("A fixture coordination row serializes cooperating participants on the same key; a different key did not wait.");
    }

    private Task<ProtectedAuthorizationLockSpikeStore> CreateStoreAsync() =>
        ProtectedAuthorizationLockSpikeStore.CreateAsync(database.ConnectionString);

    private static Task<int> LockAssetAsync(NpgsqlConnection connection, Guid asset) => ExecuteAsync(connection, """
        SELECT pg_catalog.pg_advisory_xact_lock_shared(pg_catalog.hashtextextended($1::uuid::text,16026))
        """, asset);

    private static async Task RejectAsync(NpgsqlConnection connection, string sql, string state, string? message = null)
    {
        await HistoryTestSupport.ExecuteAsync(connection, "SAVEPOINT c1d_rejection");
        var error = await RefusedAsync(state, () => HistoryTestSupport.ExecuteAsync(connection, sql));
        if (message is not null)
            Assert.Equal(message, error.MessageText);
        await HistoryTestSupport.ExecuteAsync(connection, "ROLLBACK TO SAVEPOINT c1d_rejection; RELEASE SAVEPOINT c1d_rejection");
    }

    private static async Task<PostgresException> RefusedAsync(string state, Func<Task> action)
    {
        var error = await Assert.ThrowsAsync<PostgresException>(action);
        Assert.Equal(state, error.SqlState);
        return error;
    }

    private static async Task<string?> GetSqlStateAsync(Task operation)
    {
        try
        {
            await operation;
            return null;
        }
        catch (PostgresException error)
        {
            return error.SqlState;
        }
    }

    private static async Task WaitForBlockAsync(NpgsqlConnection observer, NpgsqlConnection waiting, NpgsqlConnection holding)
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(5))
        {
            if (await ReadAsync(observer, "SELECT $1=ANY(pg_blocking_pids($2))", holding.ProcessID, waiting.ProcessID) is true)
                return;
            await Task.Delay(20);
        }
        Assert.Fail("pg_blocking_pids did not report the expected holder.");
    }
}
