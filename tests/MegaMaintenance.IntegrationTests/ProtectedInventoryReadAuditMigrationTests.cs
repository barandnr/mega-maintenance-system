using System.Data.Common;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit.Abstractions;
using static MegaMaintenance.IntegrationTests.InventoryReadAuditMigrationTestStore;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class ProtectedInventoryReadAuditMigrationTests(IdentityDatabaseFixture database, ITestOutputHelper output)
{
    private static readonly string CommitFault = $$"""
        DO $c2b_fault$
        BEGIN
            IF EXISTS (SELECT 1 FROM maintenance."__EFMigrationsHistory" WHERE "MigrationId" = '{{MigrationId}}') THEN
                IF to_regclass('maintenance."InventoryReadAuditDetails"') IS NULL
                    OR NOT has_column_privilege('mega_inventory_read_append_owner', 'maintenance."AuditEvents"', 'EventKind', 'INSERT') THEN
                    RAISE EXCEPTION 'Synthetic fault did not reach the installed schema.';
                END IF;
                RAISE EXCEPTION 'Synthetic C2b rollback after DDL, ACL and history.' USING ERRCODE = 'P0001';
            END IF;
        END;
        $c2b_fault$;
        """;

    private sealed class RejectCommit : DbTransactionInterceptor
    {
        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            await using var command = transaction.Connection!.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = CommitFault;
            await command.ExecuteNonQueryAsync(cancellationToken);
            return result;
        }
    }

    [Fact]
    public async Task InstalledMigrationPreservesLegacyRowsIndependentHistoriesAndTheLockVerifier()
    {
        await using var store = await CreateAsync(database.ConnectionString, migrate: false);
        await using var owner = await store.OpenOwnerAsync();
        await using var observer = await store.OpenAdminAsync();
        var auditBefore = await AuditDigestAsync(observer);
        var maintenanceBefore = await HistoryAsync(observer, "maintenance");
        var identityBefore = await HistoryAsync(observer, "public");
        await store.PrepareRoleWindowAsync();
        try
        {
            await VerifyAsync(owner);
            await store.ApplyAsync();
        }
        finally
        {
            await store.CloseRoleWindowAsync();
        }
        await store.ApplyAsync(); // Already applied. The obsolete ownership window is closed.
        await VerifyAsync(owner);
        await VerifyAsync(owner, "verify-authorization-lock-migration.sql");
        Assert.Equal(maintenanceBefore.Append(MigrationId), await HistoryAsync(observer, "maintenance"));
        Assert.Equal(identityBefore, await HistoryAsync(observer, "public"));
        Assert.Equal(auditBefore, await AuditDigestAsync(observer));
        Assert.Equal(true, await ReadAsync(observer, """
            SELECT count(*) = 2 AND bool_and(NOT (rolcanlogin OR rolsuper OR rolcreatedb OR rolcreaterole
                    OR rolinherit OR rolreplication OR rolbypassrls)
                AND NOT has_schema_privilege(r.oid, 'maintenance', 'CREATE')
                AND NOT EXISTS (SELECT 1 FROM pg_auth_members m WHERE m.roleid = r.oid OR m.member = r.oid))
            FROM pg_roles r WHERE rolname IN ($1,$2)
            """, AppendOwner, FacadeOwner));
        Assert.Equal(0L, await ReadAsync(observer, """SELECT count(*) FROM maintenance."InventoryReadAuditDetails" """));
        await using (var writer = await store.OpenOwnerAsync())
        await using (var transaction = await writer.BeginTransactionAsync())
        {
            var correlation = await store.Authority.Records.BeginActorAsync(writer);
            await HistoryTestSupport.ExecuteAsync(writer, """
                INSERT INTO maintenance."Organizations"("Id","DisplayName","CreatedAtUtc")
                VALUES(gen_random_uuid(),'Synthetic C2b legacy mutation',clock_timestamp())
                """);
            await HistoryTestSupport.ExecuteAsync(writer, "SET LOCAL ROLE mega_record_audit_writer");
            await using var close = ProtectedAuthorizationLockSpikeStore.Command(writer, """
                UPDATE maintenance."OrganizationTerminalAssociations" SET "ValidUntilUtc"=statement_timestamp() WHERE "Id"=$1
                """, store.Association);
            Assert.Equal(1, await close.ExecuteNonQueryAsync());
            await transaction.CommitAsync();
            var kinds = Assert.IsType<int[]>(await ReadAsync(observer, """
                SELECT array_agg("EventKind" ORDER BY "EventKind") FROM maintenance."AuditEvents" WHERE "CorrelationId"=$1
                """, correlation));
            Assert.Equal<int>([1, 2, 3, 15], kinds);
        }
        output.WriteLine("Independent observer verified untouched legacy audit digest, separate histories, closed owner window, and both C2a/C2b catalogs.");
    }

    [Fact]
    public async Task MissingOwnershipWindowRejectsBeforeDdlAndWrongDirectPrincipalCannotPrepare()
    {
        await using var store = await CreateAsync(database.ConnectionString, migrate: false);
        await using var owner = await store.OpenOwnerAsync();
        await using var observer = await store.OpenAdminAsync();
        var history = await HistoryAsync(observer, "maintenance");
        await RefuseAsync("42501", store.ApplyAsync);
        await RefuseAsync("42501", () => VerifyAsync(owner, "prepare-inventory-read-audit-roles.sql"));
        await AssertAbsentAsync(observer, history);
        output.WriteLine("Direct restricted DDL login cannot prepare roles; absent bootstrap ownership window stops EF before DDL (42501).");
    }

    [Theory]
    [InlineData("missing-a2", "23514")]
    [InlineData("audit-id-in-identity", "23514")]
    [InlineData("unknown-prior-maintenance-id", "23514")]
    [InlineData("history-column-drift", "42501")]
    public async Task HistoryPrerequisitesFailBeforeDdl(string scenario, string state)
    {
        await using var store = await CreateAsync(database.ConnectionString, migrate: false);
        await using var admin = await store.OpenAdminAsync();
        await store.PrepareRoleWindowAsync();
        try
        {
            var tamper = scenario switch
            {
                "audit-id-in-identity" => $$"""
                    INSERT INTO public."__EFMigrationsHistory" ("MigrationId","ProductVersion") VALUES ('{{MigrationId}}','10.0.15')
                    """,
                "unknown-prior-maintenance-id" => """
                    INSERT INTO maintenance."__EFMigrationsHistory" ("MigrationId","ProductVersion")
                    VALUES ('20200101000000_SyntheticUnknownPredecessor','10.0.15')
                    """,
                "history-column-drift" => """
                    ALTER TABLE public."__EFMigrationsHistory" ALTER COLUMN "ProductVersion" TYPE character varying(33)
                    """,
                _ => """
                    UPDATE public."__EFMigrationsHistory" SET "MigrationId"='synthetic_missing_a2_prerequisite'
                    WHERE "MigrationId"='20261116074553_AddUserSessions'
                    """
            };
            await HistoryTestSupport.ExecuteAsync(admin, tamper);
            var before = await HistoryAsync(admin, "maintenance");
            await RefuseAsync(state, store.ApplyAsync);
            await AssertAbsentAsync(admin, before);
        }
        finally
        {
            await store.CloseRoleWindowAsync();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FaultAfterHistoryInsertRollsBackSchemaAclAndLegacyGuardAndAllowsRetry(bool generatedSql)
    {
        await using var store = await CreateAsync(database.ConnectionString, migrate: false);
        await using var owner = await store.OpenOwnerAsync();
        await using var observer = await store.OpenAdminAsync();
        var before = await AuditDigestAsync(observer);
        var identity = await HistoryAsync(observer, "public");
        var maintenance = await HistoryAsync(observer, "maintenance");
        var guard = await ReadAsync(observer, "SELECT prosrc FROM pg_proc WHERE oid='maintenance.record_audit_append_guard()'::regprocedure");
        await HistoryTestSupport.ExecuteAsync(owner, AuthorizationLockMigrationTestStore.MigrationTimeouts);
        using var context = new MaintenanceContext(new DbContextOptionsBuilder<MaintenanceContext>()
            .UseNpgsql(owner, postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "maintenance"))
            .AddInterceptors(new RejectCommit()).Options);
        var migrator = context.GetService<IMigrator>();
        var script = migrator.GenerateScript(AuthorizationLockMigrationTestStore.MigrationId, MigrationId, MigrationsSqlGenerationOptions.Idempotent);

        await store.PrepareRoleWindowAsync();
        try
        {
            if (generatedSql)
            {
                var commit = script.LastIndexOf("COMMIT;", StringComparison.Ordinal);
                Assert.True(commit >= 0);
                var failure = await RefuseAsync("P0001", () => HistoryTestSupport.ExecuteAsync(owner, script.Insert(commit, CommitFault + "\n")));
                Assert.Equal("Synthetic C2b rollback after DDL, ACL and history.", failure.MessageText);
                await HistoryTestSupport.ExecuteAsync(owner, "ROLLBACK");
            }
            else
            {
                var failure = await RefuseAsync("P0001", () => migrator.MigrateAsync(MigrationId));
                Assert.Equal("Synthetic C2b rollback after DDL, ACL and history.", failure.MessageText);
            }
            await AssertAbsentAsync(observer, maintenance);
            Assert.Equal(guard, await ReadAsync(observer, "SELECT prosrc FROM pg_proc WHERE oid='maintenance.record_audit_append_guard()'::regprocedure"));
            Assert.Equal(before, await AuditDigestAsync(observer));
            Assert.Equal(identity, await HistoryAsync(observer, "public"));
            await VerifyAsync(owner);
            if (generatedSql)
            {
                await HistoryTestSupport.ExecuteAsync(owner, script);
                await HistoryTestSupport.ExecuteAsync(owner, script);
            }
            else
                await store.ApplyAsync();
        }
        finally
        {
            await store.CloseRoleWindowAsync();
        }
        await VerifyAsync(owner);
        Assert.Equal(maintenance.Append(MigrationId), await HistoryAsync(observer, "maintenance"));
        Assert.Equal(identity, await HistoryAsync(observer, "public"));
        Assert.Equal(before, await AuditDigestAsync(observer));
        output.WriteLine($"P0001 after the history insert rolled back new DDL and ACL, restored the prior guard, and preserved audit rows. Retry committed (script={generatedSql}).");
    }

    [Fact]
    public async Task LegacyWriterRuntimeAndC2aLockOwnerCannotCreateInventoryRead()
    {
        await using var store = await CreateAsync(database.ConnectionString);
        await using var observer = await store.OpenAdminAsync();
        await using var writer = await store.OpenOwnerAsync();
        await using var runtime = await store.OpenRuntimeAsync();
        await using var readOwner = await store.OpenReadOwnerAsync();
        const string append = """
            INSERT INTO maintenance."AuditEvents"("Id", "EventKind", "ActorKind", "ActorAccountId",
                "TargetKind", "ScopeTerminalId", "ScopeOrganizationId", "ReasonCode", "RecordedAtUtc",
                "Outcome", "CorrelationId", "DatabaseTransactionId")
            VALUES(gen_random_uuid(), 17, 2, $1, 0, $2, $3, 0, clock_timestamp(), 2, $4, pg_current_xact_id())
            """;
        foreach (var principal in new[] { runtime, readOwner })
        {
            await using var command = ProtectedAuthorizationLockSpikeStore.Command(principal, append, store.Account, store.Authority.TerminalId,
                store.Authority.OrganizationId, Guid.NewGuid());
            await RefuseAsync("42501", () => command.ExecuteNonQueryAsync());
            await RefuseAsync("42501", () => HistoryTestSupport.ExecuteAsync(principal, "SET ROLE " + AppendOwner));
            await RefuseAsync("42501", () => HistoryTestSupport.ExecuteAsync(principal, "SELECT maintenance.append_inventory_read(gen_random_uuid())"));
        }

        await using var transaction = await writer.BeginTransactionAsync();
        var correlation = await store.Authority.Records.BeginActorAsync(writer);
        await HistoryTestSupport.ExecuteAsync(writer, "SET LOCAL ROLE mega_record_audit_writer");
        await using var attempt = ProtectedAuthorizationLockSpikeStore.Command(writer, append, store.Account, store.Authority.TerminalId,
            store.Authority.OrganizationId, correlation);
        var error = await RefuseAsync("23514", () => attempt.ExecuteNonQueryAsync());
        Assert.Equal("Invalid record audit context.", error.MessageText);
        await transaction.RollbackAsync();
        await AssertNoInventoryReadAsync(observer);
        output.WriteLine("Runtime/C2a direct insert, append EXECUTE and SET ROLE refused 42501; real legacy writer with valid actor refused 23514.");
    }

    [Fact]
    public async Task AppendOwnerNeedsAReceiptAndCannotActAsTheLegacyWriter()
    {
        await using var store = await CreateAsync(database.ConnectionString);
        await using var observer = await store.OpenAdminAsync();
        await using var restricted = await store.OpenAdminAsync();
        await HistoryTestSupport.ExecuteAsync(restricted, "SET SESSION AUTHORIZATION " + AppendOwner);
        await RefuseAsync("42501", () => HistoryTestSupport.ExecuteAsync(restricted, "SELECT maintenance.append_inventory_read(gen_random_uuid())"));
        await RefuseAsync("42501", () => HistoryTestSupport.ExecuteAsync(restricted, """
            INSERT INTO maintenance."AuditEvents"("Id","EventKind","ActorKind","TargetKind","ReasonCode","RecordedAtUtc","Outcome","CorrelationId","DatabaseTransactionId")
            VALUES (gen_random_uuid(),2,2,0,0,clock_timestamp(),2,gen_random_uuid(),pg_current_xact_id())
            """));
        await RefuseAsync("42501", () => HistoryTestSupport.ExecuteAsync(restricted, """
            INSERT INTO maintenance."InventoryReadAuditDetails"("AuditEventId") VALUES (gen_random_uuid())
            """));
        await RefuseAsync("42501", () => HistoryTestSupport.ExecuteAsync(restricted, "SET ROLE mega_record_audit_writer"));
        await AssertNoInventoryReadAsync(observer);
    }

    [Fact]
    public async Task DdlOwnerCannotMutateReceiptAndIndependentVerifierDetectsDisabledTrigger()
    {
        await using var store = await CreateAsync(database.ConnectionString);
        await using var owner = await store.OpenOwnerAsync();
        await using var observer = await store.OpenAdminAsync();
        foreach (var sql in new[]
        {
            """UPDATE maintenance."InventoryReadAuditDetails" SET "ResultCount"=0 WHERE false""",
            """DELETE FROM maintenance."InventoryReadAuditDetails" WHERE false""",
            "TRUNCATE maintenance.\"InventoryReadAuditDetails\""
        })
        {
            await RefuseAsync("42501", () => HistoryTestSupport.ExecuteAsync(owner, sql));
        }

        await HistoryTestSupport.ExecuteAsync(owner, """
            ALTER TABLE maintenance."InventoryReadAuditDetails" DISABLE TRIGGER inventory_read_receipt_complete
            """);
        await RefuseAsync("42501", () => VerifyAsync(owner));
        Assert.Contains(MigrationId, await HistoryAsync(observer, "maintenance"));
        await AssertNoInventoryReadAsync(observer);
        output.WriteLine("UPDATE/DELETE/TRUNCATE were refused even with zero rows; installed history did not hide disabled constraint-trigger drift.");
    }

    [Fact]
    public async Task UnsafePublicDefaultOrReplicationPrivilegeMustFailClosed()
    {
        await using var store = await CreateAsync(database.ConnectionString, migrate: false);
        await using var own = await store.OpenOwnerAsync();
        await using var observer = await store.OpenAdminAsync();
        var before = await HistoryAsync(observer, "maintenance");
        await store.PrepareRoleWindowAsync();
        var defaultAcl = false;
        try
        {
            await HistoryTestSupport.ExecuteAsync(own, "ALTER DEFAULT PRIVILEGES IN SCHEMA maintenance GRANT INSERT ON TABLES TO PUBLIC");
            defaultAcl = true;
            await RefuseAsync("42501", store.ApplyAsync);
            await AssertAbsentAsync(observer, before);
            await HistoryTestSupport.ExecuteAsync(own, "ALTER DEFAULT PRIVILEGES IN SCHEMA maintenance REVOKE INSERT ON TABLES FROM PUBLIC");
            defaultAcl = false;
        }
        finally
        {
            if (defaultAcl)
                await HistoryTestSupport.ExecuteAsync(own, "ALTER DEFAULT PRIVILEGES IN SCHEMA maintenance REVOKE INSERT ON TABLES FROM PUBLIC");
            await store.CloseRoleWindowAsync();
        }

        await HistoryTestSupport.ExecuteAsync(observer, "GRANT SET ON PARAMETER session_replication_role TO mega_record_audit_writer");
        try
        {
            await RefuseAsync("42501", store.MigrateAsync);
            await AssertAbsentAsync(observer, before);
        }
        finally
        {
            await HistoryTestSupport.ExecuteAsync(observer, "REVOKE SET ON PARAMETER session_replication_role FROM mega_record_audit_writer");
        }
    }

    [Fact]
    public async Task UnexpectedMembershipCannotOpenTheFacadeOrPassMigrationPreflight()
    {
        await using var store = await CreateAsync(database.ConnectionString, migrate: false);
        await using var observer = await store.OpenAdminAsync();
        var before = await HistoryAsync(observer, "maintenance");
        await store.PrepareRoleWindowAsync();
        try
        {
            await HistoryTestSupport.ExecuteAsync(observer, "GRANT mega_inventory_read_facade_owner TO mega_history_runtime WITH INHERIT FALSE");
            try
            {
                await RefuseAsync("42501", store.ApplyAsync);
                await AssertAbsentAsync(observer, before);
            }
            finally
            {
                await HistoryTestSupport.ExecuteAsync(observer, "REVOKE mega_inventory_read_facade_owner FROM mega_history_runtime");
            }
        }
        finally
        {
            await store.CloseRoleWindowAsync();
        }
    }

    private static Task<object?> ReadAsync(NpgsqlConnection connection, string sql, params object[] parameters) =>
        ProtectedAuthorizationLockSpikeStore.ReadAsync(connection, sql, parameters);

    private static async Task<PostgresException> RefuseAsync(string state, Func<Task> attempt)
    {
        var error = await Assert.ThrowsAsync<PostgresException>(attempt);
        Assert.Equal(state, error.SqlState);
        return error;
    }

    private static async Task<string[]> HistoryAsync(NpgsqlConnection connection, string schema) =>
        Assert.IsType<string[]>(await ReadAsync(connection, $"""
            SELECT array_agg("MigrationId" ORDER BY "MigrationId") FROM {schema}."__EFMigrationsHistory"
            """));

    private static Task<object?> AuditDigestAsync(NpgsqlConnection connection) => ReadAsync(connection, """
        SELECT md5(string_agg(to_jsonb(a)::text, ',' ORDER BY "Id")) FROM maintenance."AuditEvents" a
        """);

    private static async Task AssertAbsentAsync(NpgsqlConnection observer, string[] previousHistory)
    {
        Assert.Equal(true, await ReadAsync(observer, """
            SELECT to_regclass('maintenance."InventoryReadAuditDetails"') IS NULL
                AND to_regclass('maintenance.inventory_read_attempt_nonce') IS NULL
                AND to_regprocedure('maintenance.append_inventory_read(uuid)') IS NULL
                AND NOT EXISTS (SELECT 1 FROM pg_proc WHERE proname IN ('inventory_read_receipt_guard','inventory_read_require_complete'))
                AND NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname='inventory_read_audit_complete')
                AND NOT EXISTS (
                    SELECT 1 FROM pg_attribute a CROSS JOIN LATERAL aclexplode(a.attacl) acl
                    WHERE a.attrelid='maintenance."AuditEvents"'::regclass
                    AND acl.grantee IN (SELECT oid FROM pg_roles WHERE rolname IN ($1,$2)))
            """, AppendOwner, FacadeOwner));
        Assert.Equal(previousHistory, await HistoryAsync(observer, "maintenance"));
    }

    private static async Task AssertNoInventoryReadAsync(NpgsqlConnection observer)
    {
        Assert.Equal(0L, await ReadAsync(observer, """SELECT count(*) FROM maintenance."AuditEvents" WHERE "EventKind"=17"""));
        Assert.Equal(0L, await ReadAsync(observer, """SELECT count(*) FROM maintenance."InventoryReadAuditDetails" """));
    }
}
