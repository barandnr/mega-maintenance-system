using System.Data.Common;
using System.Diagnostics;
using MegaMaintenance.Domain.Records;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit.Abstractions;
using static MegaMaintenance.IntegrationTests.AuthorizationLockMigrationTestStore;
using LockTarget = MegaMaintenance.IntegrationTests.ProtectedAuthorizationLockSpikeStore.LockTarget;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class AuthorizationLockMigrationTests(IdentityDatabaseFixture database, ITestOutputHelper output)
{
    private static readonly string CommitFaultSql = $$"""
        DO $fault$
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM maintenance."__EFMigrationsHistory" WHERE "MigrationId" = '{{MigrationId}}') THEN
                RETURN;
            END IF;
            IF (SELECT count(*) FROM pg_attribute
                    WHERE attname = 'c1_lock_only' AND attnum > 0 AND NOT attisdropped
                        AND has_column_privilege('{{Role}}', attrelid, attnum, 'UPDATE')) <> 8
                OR (SELECT count(*) FROM pg_trigger WHERE tgname = '{{Trigger}}' AND tgenabled = 'A') <> 8
                OR to_regprocedure('{{Guard}}') IS NULL THEN
                RAISE EXCEPTION 'Fault reached before complete DDL and history.' USING ERRCODE = 'XX000';
            END IF;
            RAISE EXCEPTION 'Synthetic failure after the EF history insert.' USING ERRCODE = 'P0001';
        END;
        $fault$;
        """;

    private sealed class AbortAfterHistoryWrite : DbTransactionInterceptor
    {
        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            await using var command = transaction.Connection!.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = CommitFaultSql;
            await command.ExecuteNonQueryAsync(cancellationToken);
            return result;
        }
    }

    private static readonly LockTarget[] ExpectedTargets =
    [
        new("public", "AspNetUsers", ["Id"]),
        new("public", "UserSessions", ["Id", "UserId"]),
        new("maintenance", "AccountOrganizationMemberships", ["AccountId", "OrganizationId"]),
        new("maintenance", "OrganizationTerminalAssociations", ["Id", "OrganizationId", "TerminalId"]),
        new("maintenance", "AccountTerminalGrants", ["Id", "AccountId", "TerminalId", "OrganizationId", "AssociationId"]),
        new("maintenance", "AccountPermissionGrants", ["Id", "TerminalGrantId"]),
        new("maintenance", "TerminalLocationHistoryHeads", ["TerminalId"]),
        new("maintenance", "FunctionalPositions", ["Id", "TerminalId"])
    ];

    [Fact]
    public async Task OperatorAndEfRetriesPreserveExactPrivilegesAndSeparateHistories()
    {
        await using var store = await CreateAsync(database.ConnectionString, migrate: false);
        await using var scope = store.Authority.Records.Factory.Services.CreateAsyncScope();
        var maintenance = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        Assert.False(maintenance.Database.HasPendingModelChanges());
        Assert.Throws<NotSupportedException>(() => maintenance.GetService<IMigrator>().GenerateScript(MigrationId, AuthorityTestStore.Migration));
        await using var owner = await store.Authority.OpenAsync();
        await using var observer = await store.Authority.OpenAdminAsync();
        var priorMaintenance = await ReadHistoryAsync(observer, "maintenance");
        var priorIdentity = await ReadHistoryAsync(observer, "public");
        var priorRows = await SnapshotRowsAsync(observer);
        Assert.Equal(10, priorMaintenance.Length);
        Assert.Equal(2, priorIdentity.Length);
        await AssertAbsentAsync(observer);
        await VerifyCatalogAsync(owner);
        await using (var nonOperator = await store.Authority.OpenAsync())
        {
            await RefusedAsync("42501", () => ExecuteOperatorFileAsync(nonOperator, "prepare-authorization-lock-role.sql"));
        }

        await store.MigrateAsync();
        await VerifyCatalogAsync(owner);
        await AssertCatalogAsync(observer);

        await RefusedAsync("42501", () => store.PrepareRoleAsync());
        await store.MigrateAsync();
        var script = maintenance.GetService<IMigrator>().GenerateScript(
            AuthorityTestStore.Migration, MigrationId, MigrationsSqlGenerationOptions.Idempotent);
        await HistoryTestSupport.ExecuteAsync(owner, script);
        await VerifyCatalogAsync(owner);
        await AssertCatalogAsync(observer);
        Assert.Equal(priorMaintenance.Append(MigrationId), await ReadHistoryAsync(observer, "maintenance"));
        Assert.Equal(priorIdentity, await ReadHistoryAsync(observer, "public"));
        Assert.Equal(priorRows, await SnapshotRowsAsync(observer));
        output.WriteLine("PostgreSQL accepted the verified EF and generated-SQL retries. Identity (2) and Maintenance (11) histories remained separate.");
    }

    [Fact]
    public async Task ActualReadOwnerCanLockSeededRowsButCannotUpdateBusinessOrMarkerColumns()
    {
        await using var store = await CreateAsync(database.ConnectionString);
        await using var readOwner = await store.OpenReadOwnerAsync();
        await using var observer = await store.Authority.OpenAdminAsync();
        var before = await SnapshotRowsAsync(observer);
        Guid?[] rowKeys =
        [
            store.Account, store.Session, store.Account, store.Association, null, null,
            store.Authority.TerminalId, store.Authority.Records.PositionId
        ];
        await using var transaction = await readOwner.BeginTransactionAsync();
        foreach (var (target, key) in ExpectedTargets.Zip(rowKeys))
        {
            var table = target.QualifiedName;
            var pk = $"\"{target.ReadColumns[0]}\"";
            if (key is Guid id)
            {
                Assert.Equal(id, await ReadAsync(readOwner, $"SELECT {pk} FROM {table} WHERE {pk}=$1 FOR SHARE", id));
                Assert.Equal(1L, await ReadAsync(observer, $"SELECT count(*) FROM {table} WHERE {pk}=$1 AND NOT c1_lock_only", id));
                await AuthorityTestStore.RejectAsync(readOwner, $"UPDATE {table} SET {pk}='{Guid.NewGuid()}' WHERE {pk}='{id}'", "42501");
                await RejectMarkerAsync(readOwner, $"UPDATE {table} SET c1_lock_only=true WHERE {pk}='{id}'");
                await RejectMarkerAsync(readOwner, $"UPDATE {table} SET c1_lock_only=false WHERE {pk}='{id}'");
            }
            else
            {
                Assert.Null(await ReadAsync(readOwner, $"SELECT {pk} FROM {table} WHERE false FOR SHARE"));
            }

            await AuthorityTestStore.RejectAsync(readOwner, $"UPDATE {table} SET {pk}=NULL WHERE false", "42501");
            await RejectMarkerAsync(readOwner, $"UPDATE {table} SET c1_lock_only=true WHERE false");
        }
        await transaction.RollbackAsync();
        foreach (var target in ExpectedTargets)
            Assert.Equal(0L, await ReadAsync(observer, $"SELECT count(*) FROM {target.QualifiedName} WHERE c1_lock_only"));
        Assert.Equal(before, await SnapshotRowsAsync(observer));
        output.WriteLine("The effective NOLOGIN read owner locked six seeded rows. Eight statement guards rejected zero-row UPDATE (23514). Changed and no-op UPDATE on seeded rows also returned 23514, and business-column UPDATE returned 42501.");
    }

    [Fact]
    public async Task AlwaysEnabledMarkerGuardAlsoRejectsWritesInAReplicaSession()
    {
        await using var store = await CreateAsync(database.ConnectionString);
        await using var replica = await store.Authority.OpenAdminAsync();
        await using var observer = await store.Authority.OpenAdminAsync();
        await using var transaction = await replica.BeginTransactionAsync();
        // Only the trusted synthetic administrator can configure this session.
        await HistoryTestSupport.ExecuteAsync(replica, $"SET LOCAL session_replication_role=replica; SET LOCAL SESSION AUTHORIZATION {Role}");
        Assert.Equal(Role, await ReadAsync(replica, "SELECT session_user::text"));
        await RejectMarkerAsync(replica, $"""
            UPDATE maintenance."AccountOrganizationMemberships" SET c1_lock_only=true WHERE "AccountId"='{store.Account}'
            """);
        await transaction.RollbackAsync();
        Assert.Equal(false, await ReadAsync(observer, """
            SELECT c1_lock_only FROM maintenance."AccountOrganizationMemberships" WHERE "AccountId"=$1
            """, store.Account));
        output.WriteLine("ENABLE ALWAYS fired in a trusted synthetic replica session under the effective read owner and denied the marker UPDATE with 23514.");
    }

    [Fact]
    public async Task RuntimeLoginAndReadOwnerCannotAccessRestrictedRolesDdlAndFunctions()
    {
        await using var store = await CreateAsync(database.ConnectionString);
        await using var runtime = await store.OpenRuntimeAsync();
        await using var readOwner = await store.OpenReadOwnerAsync();
        await using var observer = await store.Authority.OpenAdminAsync();
        var before = await SnapshotRowsAsync(observer);
        Assert.Equal("mega_app_runtime/mega_app_runtime", await ReadAsync(runtime, "SELECT current_user || '/' || session_user"));
        Assert.Equal($"{Role}/{Role}", await ReadAsync(readOwner, "SELECT current_user || '/' || session_user"));
        await using var readOwnerLogin = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(store.Authority.ConnectionString)
        {
            Username = Role,
            Password = null
        }.ConnectionString);
        await RefusedAsync("28000", () => readOwnerLogin.OpenAsync());

        foreach (var actor in new[] { runtime, readOwner })
        {
            await using var transaction = await actor.BeginTransactionAsync();
            foreach (var role in new[] { "mega_tests", "mega_record_audit_writer", "mega_location_history_writer", "mega_asset_installation_writer" })
                await AuthorityTestStore.RejectAsync(actor, $"SET ROLE {role}", "42501");
            foreach (var sql in new[]
            {
                "CREATE TABLE maintenance.c2_forbidden(id int)",
                "CREATE TABLE public.c2_forbidden(id int)",
                $"ALTER TABLE maintenance.\"AccountOrganizationMemberships\" DISABLE TRIGGER {Trigger}",
                $"ALTER FUNCTION {Guard} RENAME TO c2_forbidden",
                $"SELECT {Guard}",
                "SELECT maintenance.authority_permission_live(NULL::uuid)",
                "SET session_replication_role=replica"
            })
                await AuthorityTestStore.RejectAsync(actor, sql, "42501");
            await transaction.RollbackAsync();
        }

        await using var runtimeTransaction = await runtime.BeginTransactionAsync();
        await AuthorityTestStore.RejectAsync(runtime, "SET ROLE " + Role, "42501");
        foreach (var target in ExpectedTargets.Where(target => target.Schema == "maintenance"))
        {
            var table = target.QualifiedName;
            var pk = $"\"{target.ReadColumns[0]}\"";
            foreach (var sql in new[]
            {
                $"SELECT {pk} FROM {table} WHERE false", $"SELECT {pk} FROM {table} WHERE false FOR SHARE",
                $"INSERT INTO {table} ({pk}) VALUES (NULL)", $"DELETE FROM {table} WHERE false",
                $"UPDATE {table} SET {pk}=NULL WHERE false", $"UPDATE {table} SET c1_lock_only=true WHERE false"
            })
                await AuthorityTestStore.RejectAsync(runtime, sql, "42501");
        }
        foreach (var target in ExpectedTargets.Where(target => target.Schema == "public"))
            await RejectMarkerAsync(runtime, $"UPDATE {target.QualifiedName} SET c1_lock_only=true WHERE false");
        await runtimeTransaction.RollbackAsync();

        var notices = new List<string>();
        readOwner.Notice += (_, args) => notices.Add(args.Notice.SqlState);
        await HistoryTestSupport.ExecuteAsync(readOwner, """
            GRANT SELECT ("AccountId") ON maintenance."AccountOrganizationMemberships" TO mega_app_runtime
            """);
        Assert.Contains("01007", notices);
        await AssertCatalogAsync(observer);
        Assert.Equal(before, await SnapshotRowsAsync(observer));
        output.WriteLine("Actual runtime, read owner and independent observer confirmed the role, DML, DDL and EXECUTE denials (42501). Attempted delegation emitted 01007 and granted no privilege.");
    }

    [Theory]
    [InlineData("""ALTER TABLE public."__EFMigrationsHistory" RENAME TO "IdentityHistoryMissingForTest" """)]
    [InlineData("""ALTER TABLE maintenance."AccountOrganizationMemberships" OWNER TO mega_history_runtime""")]
    [InlineData("""ALTER TABLE maintenance."AccountOrganizationMemberships" ENABLE ROW LEVEL SECURITY""")]
    [InlineData("""ALTER TABLE maintenance."AccountOrganizationMemberships" DISABLE TRIGGER c1_authority_write""")]
    [InlineData("""ALTER TABLE public."UserSessions" DROP CONSTRAINT "CK_Sessions_Times" """)]
    [InlineData("""CREATE VIEW maintenance.c2_test_view AS SELECT "AccountId" FROM maintenance."AccountOrganizationMemberships" """)]
    [InlineData("""GRANT SELECT ON maintenance."AccountOrganizationMemberships" TO PUBLIC""")]
    [InlineData("""GRANT SELECT ("AccountId") ON maintenance."AccountOrganizationMemberships" TO PUBLIC""")]
    [InlineData("""GRANT SELECT ON maintenance."Terminals" TO PUBLIC""")]
    [InlineData("""GRANT UPDATE ("IsActive") ON public."AspNetUsers" TO mega_authorization_read_owner""")]
    [InlineData("""ALTER DEFAULT PRIVILEGES FOR ROLE mega_tests GRANT EXECUTE ON FUNCTIONS TO mega_app_runtime""")]
    [InlineData("""ALTER DEFAULT PRIVILEGES FOR ROLE mega_tests IN SCHEMA maintenance GRANT SELECT ON TABLES TO PUBLIC""")]
    [InlineData("""ALTER DEFAULT PRIVILEGES FOR ROLE mega_tests IN SCHEMA maintenance GRANT EXECUTE ON FUNCTIONS TO mega_app_runtime""")]
    public async Task PreflightAndEfRefuseUnexpectedOwnerIdentityOrPrivileges(string drift)
    {
        await using var store = await CreateAsync(database.ConnectionString, migrate: false);
        await using var owner = await store.Authority.OpenAsync();
        await using var observer = await store.Authority.OpenAdminAsync();
        var before = await SnapshotRowsAsync(observer);
        await HistoryTestSupport.ExecuteAsync(observer, drift);
        await RefusedAsync("42501", () => VerifyCatalogAsync(owner));
        await RefusedAsync("42501", () => store.MigrateAsync());
        await AssertAbsentAsync(observer);
        Assert.Equal(before, await SnapshotRowsAsync(observer));
        output.WriteLine($"Operator preflight and EF both rejected synthetic drift with 42501. {drift}");
    }

    [Fact]
    public async Task SeparateOperatorCanPrepareMissingRoleAfterMigrationRefusesIt()
    {
        await using var store = await CreateAsync(database.ConnectionString, migrate: false, prepareRole: false);
        await using var observer = await store.Authority.OpenAdminAsync();
        var existed = Assert.IsType<bool>(await ReadAsync(observer,
            "SELECT EXISTS (SELECT 1 FROM pg_roles WHERE rolname=$1)", Role));
        var parkedRole = "mega_c2_parked_" + Guid.NewGuid().ToString("N");
        // The NOLOGIN role is cluster-scoped. Park it only on the opt-in, serialized synthetic fixture.
        if (existed)
            await HistoryTestSupport.ExecuteAsync(observer, $"ALTER ROLE {Role} RENAME TO {parkedRole}");
        try
        {
            await using var owner = await store.Authority.OpenAsync();
            await RefusedAsync("42501", () => VerifyCatalogAsync(owner));
            await RefusedAsync("42501", () => store.MigrateAsync());
            await AssertAbsentAsync(observer);
        }
        finally
        {
            if (existed)
                await HistoryTestSupport.ExecuteAsync(observer, $"ALTER ROLE {parkedRole} RENAME TO {Role}");
        }

        if (!existed)
        {
            await store.PrepareRoleAsync();
            await store.PrepareRoleAsync();
        }
        await store.MigrateAsync();
        await AssertCatalogAsync(observer);
        output.WriteLine("Operator preflight and EF rejected the missing role with 42501. With the trusted role available, the verified retry succeeded.");
    }

    [Fact]
    public async Task OperatorAndMigrationRefuseAnIncomingRoleMembership()
    {
        await using var store = await CreateAsync(database.ConnectionString, migrate: false);
        await using var observer = await store.Authority.OpenAdminAsync();
        await HistoryTestSupport.ExecuteAsync(observer, $"GRANT {Role} TO mega_history_runtime WITH INHERIT FALSE, SET TRUE");
        try
        {
            await RefusedAsync("42501", () => store.PrepareRoleAsync());
            await RefusedAsync("42501", () => store.MigrateAsync());
            await AssertAbsentAsync(observer);
        }
        finally
        {
            await HistoryTestSupport.ExecuteAsync(observer, $"REVOKE {Role} FROM mega_history_runtime");
        }
        output.WriteLine("Role preparation and EF refused the synthetic SET ROLE edge with 42501.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedCommitRollsBackAllDdlGrantsAndEfHistoryTogether(bool generatedSql)
    {
        await using var store = await CreateAsync(database.ConnectionString, migrate: false);
        await using var observer = await store.Authority.OpenAdminAsync();
        await using var owner = await store.Authority.OpenAsync();
        var before = await SnapshotRowsAsync(observer);
        var identityHistory = await ReadHistoryAsync(observer, "public");
        var maintenanceHistory = await ReadHistoryAsync(observer, "maintenance");
        await HistoryTestSupport.ExecuteAsync(owner, MigrationTimeouts);
        var options = new DbContextOptionsBuilder<MaintenanceContext>()
            .UseNpgsql(owner, postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "maintenance"))
            .AddInterceptors(new AbortAfterHistoryWrite()).Options;
        await using var intercepted = new MaintenanceContext(options);
        Func<Task> migrate = () => intercepted.GetService<IMigrator>().MigrateAsync(MigrationId);
        Func<Task> retry = store.MigrateAsync;
        if (generatedSql)
        {
            var script = intercepted.GetService<IMigrator>().GenerateScript(
                AuthorityTestStore.Migration, MigrationId, MigrationsSqlGenerationOptions.Idempotent);
            var commit = script.LastIndexOf("COMMIT;", StringComparison.Ordinal);
            Assert.True(commit >= 0);
            var faultedScript = script.Insert(commit, CommitFaultSql + "\n");
            migrate = () => HistoryTestSupport.ExecuteAsync(owner, faultedScript);
            retry = () => HistoryTestSupport.ExecuteAsync(owner, script);
        }

        var failure = await RefusedAsync("P0001", migrate);
        Assert.Equal("Synthetic failure after the EF history insert.", failure.MessageText);
        if (generatedSql)
            await HistoryTestSupport.ExecuteAsync(owner, "ROLLBACK");
        await AssertAbsentAsync(observer);
        Assert.Equal(identityHistory, await ReadHistoryAsync(observer, "public"));
        Assert.Equal(maintenanceHistory, await ReadHistoryAsync(observer, "maintenance"));
        Assert.Equal(before, await SnapshotRowsAsync(observer));

        await VerifyCatalogAsync(owner);
        await retry();
        await VerifyCatalogAsync(owner);
        await AssertCatalogAsync(observer);
        Assert.Equal(maintenanceHistory.Append(MigrationId), await ReadHistoryAsync(observer, "maintenance"));
        output.WriteLine($"Synthetic fault observed all eight marker ACLs, guards and the EF history insert before commit. P0001 rolled all of them back. Verified retry succeeded (generated SQL={generatedSql}).");
    }

    [Fact]
    public async Task UnexpectedHistoryTriggerBlocksPreflightAndEfBeforeDdl()
    {
        await using var store = await CreateAsync(database.ConnectionString, migrate: false);
        await using var owner = await store.Authority.OpenAsync();
        await using var observer = await store.Authority.OpenAdminAsync();
        var before = await ReadHistoryAsync(observer, "maintenance");
        await HistoryTestSupport.ExecuteAsync(owner, """
            CREATE FUNCTION maintenance.c2_test_history_trigger() RETURNS trigger
                LANGUAGE plpgsql AS $body$BEGIN RETURN NEW; END;$body$;
            CREATE TRIGGER c2_test_history_trigger BEFORE INSERT ON maintenance."__EFMigrationsHistory"
                FOR EACH ROW EXECUTE FUNCTION maintenance.c2_test_history_trigger();
            """);
        await RefusedAsync("42501", () => VerifyCatalogAsync(owner));
        await RefusedAsync("42501", () => store.MigrateAsync());
        await AssertAbsentAsync(observer);
        Assert.Equal(before, await ReadHistoryAsync(observer, "maintenance"));
    }

    [Fact]
    public async Task ExistingAuditGuardStillRejectsInventoryReadAfterLockMigration()
    {
        await using var store = await CreateAsync(database.ConnectionString);
        await using var writer = await store.Authority.OpenAsync();
        await using var observer = await store.Authority.OpenAdminAsync();
        await using var transaction = await writer.BeginTransactionAsync();
        var correlation = await store.Authority.Records.BeginActorAsync(writer);
        await HistoryTestSupport.ExecuteAsync(writer, "SET LOCAL ROLE mega_record_audit_writer");
        const string append = """
            INSERT INTO maintenance."AuditEvents"("Id","EventKind","ActorKind","ActorAccountId","TargetKind","TargetTerminalId",
                "ScopeTerminalId","ScopeOrganizationId","ReasonCode","RecordedAtUtc","Outcome","CorrelationId","DatabaseTransactionId")
            VALUES(gen_random_uuid(),$1,2,$2,2,$3,$3,$4,0,clock_timestamp(),2,$5,pg_current_xact_id())
            """;
        Assert.Equal(17, (int)AuditEventKind.InventoryRead);
        await using var command = ProtectedAuthorizationLockSpikeStore.Command(writer, append, (int)AuditEventKind.InventoryRead,
            store.Authority.Records.Session.User.Id, store.Authority.TerminalId, store.Authority.OrganizationId, correlation);
        var refusal = await RefusedAsync("23514", () => command.ExecuteNonQueryAsync());
        Assert.Equal("Invalid record audit context.", refusal.MessageText);
        await transaction.RollbackAsync();
        Assert.Equal(0L, await ReadAsync(observer, """
            SELECT count(*) FROM maintenance."AuditEvents" WHERE "CorrelationId"=$1
            """, correlation));
        output.WriteLine("InventoryRead (17) remained rejected with 23514 after C2; independent observer saw no committed attempt.");
    }

    [Theory]
    [InlineData("0", "0")]
    [InlineData("8s", "2s")]
    public async Task UnboundedOrInvertedServerDeadlinesRejectBeforeDdl(string lockTimeout, string statementTimeout)
    {
        await using var store = await CreateAsync(database.ConnectionString, migrate: false);
        await using var observer = await store.Authority.OpenAdminAsync();
        await using var migratorConnection = await store.Authority.OpenAsync();
        await ReadAsync(migratorConnection, """
            SELECT set_config('lock_timeout',$1,false), set_config('statement_timeout',$2,false)
            """, lockTimeout, statementTimeout);
        var options = new DbContextOptionsBuilder<MaintenanceContext>()
            .UseNpgsql(migratorConnection, postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "maintenance")).Options;
        await using var context = new MaintenanceContext(options);
        await RefusedAsync("42501", () => context.GetService<IMigrator>().MigrateAsync(MigrationId));
        await AssertAbsentAsync(observer);
        output.WriteLine("The migration rejected unsafe server deadlines with 42501 before applying any lock infrastructure.");
    }

    [Fact]
    public async Task ExternalDeadlineBoundsProviderHistoryLockBeforeMigrationBody()
    {
        await using var store = await CreateAsync(database.ConnectionString, migrate: false);
        await using var holder = await store.Authority.OpenAsync();
        await using var observer = await store.Authority.OpenAdminAsync();
        var history = await ReadHistoryAsync(observer, "maintenance");
        await using var blockedConnection = await store.Authority.OpenAsync();
        await HistoryTestSupport.ExecuteAsync(blockedConnection, "SET lock_timeout='2s'; SET statement_timeout='8s'");
        var options = new DbContextOptionsBuilder<MaintenanceContext>()
            .UseNpgsql(blockedConnection, postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "maintenance")).Options;
        await using var context = new MaintenanceContext(options);
        await using var blocker = await holder.BeginTransactionAsync();
        // An ACCESS SHARE lock lets ordinary history reads through but blocks the provider's ACCESS EXCLUSIVE lock.
        await HistoryTestSupport.ExecuteAsync(holder, """LOCK TABLE maintenance."__EFMigrationsHistory" IN ACCESS SHARE MODE""");
        var migration = context.GetService<IMigrator>().MigrateAsync(MigrationId);
        var elapsed = Stopwatch.StartNew();
        var observed = false;
        while (!migration.IsCompleted && elapsed.Elapsed < TimeSpan.FromSeconds(5))
        {
            if (await ReadAsync(observer, """
                SELECT $1=ANY(pg_blocking_pids($2))
                    AND EXISTS (SELECT 1 FROM pg_locks
                        WHERE pid=$2 AND relation='maintenance."__EFMigrationsHistory"'::regclass
                            AND mode='AccessExclusiveLock' AND NOT granted)
                """, holder.ProcessID, blockedConnection.ProcessID) is true)
            {
                observed = true;
                break;
            }
            await Task.Delay(10);
        }
        var wrappedTimeout = await Assert.ThrowsAsync<InvalidOperationException>(() => migration);
        Assert.Equal("55P03", Assert.IsType<PostgresException>(wrappedTimeout.InnerException).SqlState);
        Assert.True(observed, "Independent observer did not see the provider waiting for its history lock.");
        await blocker.RollbackAsync();
        await AssertAbsentAsync(observer);
        Assert.Equal(history, await ReadHistoryAsync(observer, "maintenance"));
        output.WriteLine("pg_blocking_pids and pg_locks observed the provider waiting on Maintenance history. The external connection deadline returned 55P03 with no migration DDL or history change.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EfRefusesTheBootstrapAdministratorEvenWithTheExpectedEffectiveOwner(bool setRole)
    {
        await using var store = await CreateAsync(database.ConnectionString, migrate: false);
        await using var observer = await store.Authority.OpenAdminAsync();
        await using var operatorConnection = await store.Authority.OpenAdminAsync();
        var history = await ReadHistoryAsync(observer, "maintenance");
        if (setRole)
            await HistoryTestSupport.ExecuteAsync(operatorConnection, "SET ROLE mega_tests");
        Assert.Equal(setRole ? "mega_tests/mega_history_test_admin" : "mega_history_test_admin/mega_history_test_admin",
            await ReadAsync(operatorConnection, "SELECT current_user || '/' || session_user"));
        await HistoryTestSupport.ExecuteAsync(operatorConnection, MigrationTimeouts);
        var options = new DbContextOptionsBuilder<MaintenanceContext>()
            .UseNpgsql(operatorConnection, postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "maintenance")).Options;
        await using var context = new MaintenanceContext(options);

        await RefusedAsync("42501", () => context.GetService<IMigrator>().MigrateAsync(MigrationId));
        await AssertAbsentAsync(observer);
        Assert.Equal(history, await ReadHistoryAsync(observer, "maintenance"));
        output.WriteLine($"EF rejected the bootstrap administrator session with 42501 (SET ROLE applied={setRole}). No marker, ACL, trigger or migration history entry was created.");
    }

    [Fact]
    public async Task IndependentCatalogRejectsDriftEvenWhenEfAlreadyHasTheMigration()
    {
        await using var store = await CreateAsync(database.ConnectionString);
        await using var owner = await store.Authority.OpenAsync();
        await using var observer = await store.Authority.OpenAdminAsync();
        await VerifyCatalogAsync(owner);
        await HistoryTestSupport.ExecuteAsync(owner,
            $"ALTER TABLE maintenance.\"AccountOrganizationMemberships\" DISABLE TRIGGER {Trigger}");
        await store.MigrateAsync(); // EF history skips Up. The pre-run catalog check is the independent acceptance gate.
        await RefusedAsync("42501", () => VerifyCatalogAsync(owner));
        Assert.Contains(MigrationId, await ReadHistoryAsync(observer, "maintenance"));
        Assert.Equal("D", await ReadAsync(observer, """
            SELECT tgenabled::text FROM pg_trigger
            WHERE tgrelid='maintenance."AccountOrganizationMemberships"'::regclass AND tgname=$1
            """, Trigger));
        output.WriteLine("With an applied history entry and disabled guard, independent verification returned 42501 even though EF skipped Up.");
    }

    [Fact]
    public async Task VerifierAndEfRejectInstalledObjectsWithMissingMigrationHistory()
    {
        await using var store = await CreateAsync(database.ConnectionString);
        await using var owner = await store.Authority.OpenAsync();
        await using var observer = await store.Authority.OpenAdminAsync();
        await HistoryTestSupport.ExecuteAsync(owner, $"""
            UPDATE maintenance."__EFMigrationsHistory" SET "MigrationId"='test_missing_lock_migration'
            WHERE "MigrationId"='{MigrationId}'
            """);
        await RefusedAsync("42501", () => VerifyCatalogAsync(owner));
        await RefusedAsync("42501", () => store.MigrateAsync());
        Assert.DoesNotContain(MigrationId, await ReadHistoryAsync(observer, "maintenance"));
        await AssertCatalogAsync(observer);
        output.WriteLine("The operator verifier and EF both rejected an installed schema lacking its migration history entry (42501).");
    }

    private static async Task VerifyCatalogAsync(NpgsqlConnection owner)
    {
        // Resolve the two psql directives for integration hosts without the psql client.
        // The remaining SQL is the actual operator history and read-only catalog transaction.
        var wrapper = await ReadOperatorFileAsync("verify-authorization-lock-migration.sql");
        var catalog = await ReadOperatorFileAsync("authorization-lock-catalog.sql");
        var sql = wrapper.Replace("\\set ON_ERROR_STOP on", "", StringComparison.Ordinal)
            .Replace("\\ir authorization-lock-catalog.sql", catalog, StringComparison.Ordinal);
        try
        {
            await HistoryTestSupport.ExecuteAsync(owner, sql);
        }
        catch (PostgresException)
        {
            await HistoryTestSupport.ExecuteAsync(owner, "ROLLBACK");
            throw;
        }
    }

    private static Task<object?> ReadAsync(NpgsqlConnection connection, string sql, params object[] values) =>
        ProtectedAuthorizationLockSpikeStore.ReadAsync(connection, sql, values);

    private static async Task RejectMarkerAsync(NpgsqlConnection readOwner, string sql)
    {
        await HistoryTestSupport.ExecuteAsync(readOwner, "SAVEPOINT rejected_marker");
        var failure = await RefusedAsync("23514", () => HistoryTestSupport.ExecuteAsync(readOwner, sql));
        Assert.Contains("c1_reject_authorization_lock_update()", failure.Where ?? "", StringComparison.Ordinal);
        await HistoryTestSupport.ExecuteAsync(readOwner, "ROLLBACK TO SAVEPOINT rejected_marker; RELEASE SAVEPOINT rejected_marker");
    }

    private static async Task<PostgresException> RefusedAsync(string sqlState, Func<Task> attempt)
    {
        var error = await Assert.ThrowsAsync<PostgresException>(attempt);
        Assert.Equal(sqlState, error.SqlState);
        return error;
    }

    private static async Task<string[]> ReadHistoryAsync(NpgsqlConnection observer, string schema) =>
        Assert.IsType<string[]>(await ReadAsync(observer, $"""
            SELECT array_agg("MigrationId" ORDER BY "MigrationId") FROM {schema}."__EFMigrationsHistory"
            """));

    private static Task<object?> SnapshotRowsAsync(NpgsqlConnection connection) => ReadAsync(connection, """
        SELECT md5(string_agg(row_text, ',' ORDER BY row_text))
        FROM (
            SELECT 'audit:' || to_jsonb(a)::text FROM maintenance."AuditEvents" a
            UNION ALL SELECT 'responsibility:' || to_jsonb(r)::text FROM maintenance."RecordResponsibilities" r
            UNION ALL SELECT 'installation:' || to_jsonb(i)::text FROM maintenance."AssetInstallations" i
            UNION ALL SELECT 'head:' || (to_jsonb(h) - 'c1_lock_only')::text FROM maintenance."TerminalLocationHistoryHeads" h
            UNION ALL SELECT 'position:' || (to_jsonb(p) - 'c1_lock_only')::text FROM maintenance."FunctionalPositions" p
            UNION ALL SELECT 'membership:' || (to_jsonb(m) - 'c1_lock_only')::text FROM maintenance."AccountOrganizationMemberships" m
            UNION ALL SELECT 'association:' || (to_jsonb(a) - 'c1_lock_only')::text FROM maintenance."OrganizationTerminalAssociations" a
            UNION ALL SELECT 'terminal_grant:' || (to_jsonb(t) - 'c1_lock_only')::text FROM maintenance."AccountTerminalGrants" t
            UNION ALL SELECT 'permission_grant:' || (to_jsonb(p) - 'c1_lock_only')::text FROM maintenance."AccountPermissionGrants" p
            UNION ALL SELECT 'user:' || (to_jsonb(u) - 'c1_lock_only')::text FROM public."AspNetUsers" u
            UNION ALL SELECT 'session:' || (to_jsonb(s) - 'c1_lock_only')::text FROM public."UserSessions" s
        ) evidence(row_text)
        """);

    private static async Task AssertAbsentAsync(NpgsqlConnection observer)
    {
        Assert.Equal(true, await ReadAsync(observer, """
            SELECT to_regprocedure($1) IS NULL
                AND NOT EXISTS (SELECT 1 FROM pg_attribute WHERE attname='c1_lock_only' AND attnum>0 AND NOT attisdropped)
                AND NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname=$2)
                AND NOT EXISTS (SELECT 1 FROM pg_namespace n CROSS JOIN LATERAL aclexplode(n.nspacl) a
                    WHERE n.nspname IN ('public','maintenance') AND a.grantee=to_regrole($3))
            """, Guard, Trigger, Role));
        Assert.DoesNotContain(MigrationId, await ReadHistoryAsync(observer, "maintenance"));
    }

    private static async Task AssertCatalogAsync(NpgsqlConnection observer)
    {
        Assert.Equal(true, await ReadAsync(observer, """
            SELECT NOT (rolcanlogin OR rolsuper OR rolinherit OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls)
                AND NOT EXISTS (SELECT 1 FROM pg_auth_members m WHERE m.member=r.oid OR m.roleid=r.oid)
                AND has_schema_privilege(r.oid,'public','USAGE') AND has_schema_privilege(r.oid,'maintenance','USAGE')
                AND NOT has_schema_privilege(r.oid,'public','CREATE') AND NOT has_schema_privilege(r.oid,'maintenance','CREATE')
                AND NOT has_schema_privilege(r.oid,'public','USAGE WITH GRANT OPTION')
                AND NOT has_schema_privilege(r.oid,'maintenance','USAGE WITH GRANT OPTION')
                AND EXISTS (SELECT 1 FROM pg_namespace n CROSS JOIN LATERAL aclexplode(n.nspacl) a
                    WHERE n.nspname='maintenance' AND a.grantee=r.oid
                        AND a.privilege_type='USAGE' AND NOT a.is_grantable)
                AND NOT EXISTS (SELECT 1 FROM pg_namespace n CROSS JOIN LATERAL aclexplode(n.nspacl) a
                    WHERE n.nspname='public' AND a.grantee=r.oid
                        AND (a.privilege_type<>'USAGE' OR a.is_grantable))
            FROM pg_roles r WHERE r.rolname=$1
            """, Role));
        Assert.Equal(true, await ReadAsync(observer, """
            SELECT p.proowner='mega_tests'::regrole AND NOT p.prosecdef
                AND p.proconfig=ARRAY['search_path=pg_catalog, pg_temp']
                AND NOT EXISTS (SELECT 1 FROM aclexplode(coalesce(p.proacl,acldefault('f',p.proowner))) a
                    WHERE a.grantee<>p.proowner)
                AND NOT has_function_privilege($1::name,p.oid,'EXECUTE')
                AND NOT has_function_privilege('mega_app_runtime',p.oid,'EXECUTE')
            FROM pg_proc p WHERE p.oid=$2::regprocedure
            """, Role, Guard));
        Assert.Equal(0L, await ReadAsync(observer, """
            SELECT count(*) FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace
            WHERE n.nspname IN ('maintenance','public') AND p.proowner=$1::regrole
            """, Role));

        foreach (var target in ExpectedTargets)
        {
            Assert.Equal(true, await ReadAsync(observer, """
                SELECT c.relowner='mega_tests'::regrole
                    AND NOT has_table_privilege($1::name,c.oid,'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER,MAINTAIN')
                    AND NOT has_any_column_privilege($1::name,c.oid,'INSERT,REFERENCES')
                    AND NOT EXISTS (SELECT 1 FROM aclexplode(coalesce(c.relacl,acldefault('r',c.relowner))) acl WHERE acl.grantee=0)
                    AND (SELECT bool_and(
                        has_column_privilege($1::name,c.oid,a.attnum,'SELECT')=(a.attname::text=ANY($3))
                        AND has_column_privilege($1::name,c.oid,a.attnum,'UPDATE')=(a.attname='c1_lock_only')
                        AND NOT has_column_privilege($1::name,c.oid,a.attnum,'SELECT WITH GRANT OPTION,UPDATE WITH GRANT OPTION')
                        AND NOT EXISTS (SELECT 1 FROM aclexplode(a.attacl) acl WHERE acl.grantee=0))
                        FROM pg_attribute a WHERE a.attrelid=c.oid AND a.attnum>0 AND NOT a.attisdropped)
                    AND EXISTS (SELECT 1 FROM pg_trigger t JOIN pg_attribute a ON a.attrelid=t.tgrelid
                        JOIN pg_attrdef d ON d.adrelid=a.attrelid AND d.adnum=a.attnum
                        WHERE t.tgrelid=c.oid AND t.tgfoid=$4::regprocedure AND t.tgname=$5
                            AND t.tgtype=18 AND t.tgenabled='A' AND a.attnum=ANY(t.tgattr)
                            AND a.attname='c1_lock_only' AND a.attnotnull AND a.atttypid='boolean'::regtype
                            AND pg_get_expr(d.adbin,d.adrelid)='false')
                FROM pg_class c WHERE c.oid=$2::regclass
                """, Role, target.QualifiedName, target.ReadColumns, Guard, Trigger));
            if (target.Schema == "maintenance")
            {
                Assert.Equal(true, await ReadAsync(observer, """
                    SELECT NOT has_table_privilege('mega_app_runtime',$1::regclass,
                        'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER,MAINTAIN')
                    AND NOT has_any_column_privilege('mega_app_runtime',$1::regclass,'SELECT,INSERT,UPDATE,REFERENCES')
                    """, target.QualifiedName));
            }
        }
    }
}
