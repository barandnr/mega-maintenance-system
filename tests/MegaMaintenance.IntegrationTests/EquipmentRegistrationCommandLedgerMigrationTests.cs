using System.Data;
using System.Text.Json;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class EquipmentRegistrationCommandLedgerMigrationTests(IdentityDatabaseFixture database)
{
    private const string Table = "EquipmentRegistrationCommands";
    private const string MigrationName = "_AddEquipmentRegistrationCommandLedger";
    private const string Schema = "maintenance";

    private static readonly Column[] Columns =
    [
        new("CommandId", "uuid", false, typeof(Guid)),
        new("AccountId", "uuid", false, typeof(Guid)),
        new("KeyContractVersion", "smallint", false, typeof(short)),
        new("KeyDigest", "bytea", false, typeof(byte[])),
        new("OperationIdentifier", "character varying(128)", false, typeof(string)),
        new("TerminalId", "uuid", false, typeof(Guid)),
        new("LocationId", "uuid", false, typeof(Guid)),
        new("CanonicalPayloadVersion", "smallint", false, typeof(short)),
        new("CanonicalPayloadDigest", "bytea", false, typeof(byte[])),
        new("OriginalSessionId", "uuid", false, typeof(Guid)),
        new("DatabaseTransactionId", "xid8", false, typeof(ulong)),
        new("CorrelationId", "uuid", false, typeof(Guid)),
        new("ActorAuditId", "uuid", false, typeof(Guid)),
        new("AssetId", "uuid", true, typeof(Guid?)),
        new("InstallationId", "uuid", true, typeof(Guid?)),
        new("CreatedAtUtc", "timestamp(6) with time zone", false, typeof(DateTime)),
        new("CompletedAtUtc", "timestamp(6) with time zone", true, typeof(DateTime?))
    ];

    internal static string MigrationId(MaintenanceContext context) =>
        context.Database.GetMigrations().Single(id => id.EndsWith(MigrationName, StringComparison.Ordinal));

    [Fact]
    public async Task FreshMigrationChainCreatesTheOwnerOnlyCommandLedger()
    {
        await using var store = await InventoryReadAuditMigrationTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenOwnerAsync();
        await RequirePostgres187Async(connection);
        await using var scope = store.Authority.Records.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        await db.Database.MigrateAsync();

        Assert.Equal(
            """maintenance."EquipmentRegistrationCommands" """.TrimEnd(),
            await ScalarAsync(connection, """SELECT to_regclass('maintenance."EquipmentRegistrationCommands"')::text"""));
        Assert.Equal(MigrationId(db), (await db.Database.GetAppliedMigrationsAsync()).Last());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Equal(2L, await ScalarAsync(connection, """SELECT count(*) FROM public."__EFMigrationsHistory" """));
        Assert.Equal(0L, await ScalarAsync(connection, """SELECT count(*) FROM maintenance."EquipmentRegistrationCommands" """));
    }

    [Fact]
    public async Task UpgradingFromTheProductionBaselinePreservesBusinessDataAndProtectedCatalogs()
    {
        await using var store = await InventoryReadAuditMigrationTestStore.CreateAsync(database.ConnectionString);
        await using var owner = await store.OpenOwnerAsync();
        await RequirePostgres187Async(owner);
        await using var scope = store.Authority.Records.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        var migration = MigrationId(db);
        var appliedBefore = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        Assert.Equal(InventoryReadAuditMigrationTestStore.MigrationId, appliedBefore.Last());
        Assert.Equal(migration, Assert.Single(await db.Database.GetPendingMigrationsAsync()));
        Assert.Equal(true, await ScalarAsync(owner, """SELECT to_regclass('maintenance."EquipmentRegistrationCommands"') IS NULL"""));

        var assetId = Guid.NewGuid();
        var records = store.Authority.Records;
        Guid installationId;
        await using (var transaction = await owner.BeginTransactionAsync())
        {
            await records.BeginActorAsync(owner);
            await using var asset = AssetTestStore.InsertCommand(owner, assetId);
            Assert.Equal(1, await asset.ExecuteNonQueryAsync());
            await using var installation = records.Installations.OpenCommand(owner, asset: assetId);
            installationId = Assert.IsType<Guid>(await installation.ExecuteScalarAsync());
            await transaction.CommitAsync();
        }

        await InventoryReadAuditMigrationTestStore.VerifyAsync(owner, "verify-authorization-lock-migration.sql");
        await InventoryReadAuditMigrationTestStore.VerifyAsync(owner);
        var rowsBefore = await BaselineBusinessDataAsync(owner, assetId, installationId, store.Account, store.Session);
        using (var observed = JsonDocument.Parse(rowsBefore))
        {
            Assert.Equal(assetId, observed.RootElement.GetProperty("asset").GetProperty("Id").GetGuid());
            Assert.Equal(installationId, observed.RootElement.GetProperty("installation").GetProperty("Id").GetGuid());
            Assert.Equal(store.Account, observed.RootElement.GetProperty("account").GetProperty("Id").GetGuid());
            Assert.Equal(store.Session, observed.RootElement.GetProperty("session").GetProperty("Id").GetGuid());
            Assert.Equal(2, observed.RootElement.GetProperty("responsibilities").GetArrayLength());
            Assert.Equal(5, observed.RootElement.GetProperty("audit").GetArrayLength());
        }

        await db.GetService<IMigrator>().MigrateAsync(migration);

        Assert.Equal(appliedBefore.Append(migration), await db.Database.GetAppliedMigrationsAsync());
        Assert.Equal(rowsBefore, await BaselineBusinessDataAsync(owner, assetId, installationId, store.Account, store.Session));
        await InventoryReadAuditMigrationTestStore.VerifyAsync(owner, "verify-authorization-lock-migration.sql");
        // The C2b release verifier requires C2b to be the last migration. Its catalog verifier
        // still applies unchanged after this upgrade, and the exact extended history is checked above.
        await using var catalogSnapshot = await owner.BeginTransactionAsync(IsolationLevel.RepeatableRead);
        await HistoryTestSupport.ExecuteAsync(owner, """
            SET TRANSACTION READ ONLY;
            SET LOCAL search_path = pg_catalog, pg_temp;
            SET LOCAL lock_timeout = '3s';
            SET LOCAL statement_timeout = '15s';
            """);
        await AuthorizationLockMigrationTestStore.ExecuteOperatorFileAsync(owner, "inventory-read-audit-catalog.sql");
        await catalogSnapshot.CommitAsync();
    }

    [Fact]
    public async Task EntityMappingAndSnapshotMatchThePostgresLedgerSchema()
    {
        await using var store = await InventoryReadAuditMigrationTestStore.CreateAsync(database.ConnectionString);
        await using var owner = await store.OpenOwnerAsync();
        await RequirePostgres187Async(owner);
        await using var scope = store.Authority.Records.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        await db.Database.MigrateAsync();
        Assert.False(db.Database.HasPendingModelChanges());

        var entity = Assert.IsAssignableFrom<IEntityType>(
            db.Model.FindEntityType("MegaMaintenance.Infrastructure.Persistence.EquipmentRegistrationCommand"));
        Assert.Equal(Schema, entity.GetSchema());
        Assert.Equal(Table, entity.GetTableName());
        Assert.Equal("CommandId", Assert.Single(entity.FindPrimaryKey()!.Properties).Name);
        Assert.Contains(entity.GetKeys(), key => key.Properties.Select(property => property.Name).SequenceEqual(["AccountId", "KeyDigest"]));
        var foreignKeys = entity.GetForeignKeys().OrderBy(key => key.PrincipalEntityType.GetTableName(), StringComparer.Ordinal).ToArray();
        Assert.Equal(["AssetInstallations", "Locations", "PhysicalAssets"], foreignKeys.Select(key => key.PrincipalEntityType.GetTableName()));
        Assert.All(foreignKeys, key => Assert.Equal(DeleteBehavior.Restrict, key.DeleteBehavior));
        Assert.Equal(["TerminalId", "LocationId"], foreignKeys[1].Properties.Select(property => property.Name));
        Assert.Equal(["TerminalId", "Id"], foreignKeys[1].PrincipalKey.Properties.Select(property => property.Name));
        Assert.Equal(Columns.Length, entity.GetProperties().Count());
        var table = StoreObjectIdentifier.Table(Table, Schema);

        await using var columns = new NpgsqlCommand("""
            SELECT a.attname::text, pg_catalog.format_type(a.atttypid, a.atttypmod), NOT a.attnotnull
            FROM pg_catalog.pg_attribute a
            WHERE a.attrelid = 'maintenance."EquipmentRegistrationCommands"'::regclass AND a.attnum > 0 AND NOT a.attisdropped
            ORDER BY a.attname COLLATE "C"
            """, owner);
        await using (var rows = await columns.ExecuteReaderAsync())
        {
            foreach (var expected in Columns.OrderBy(column => column.Name, StringComparer.Ordinal))
            {
                Assert.True(await rows.ReadAsync());
                Assert.Equal(expected.Name, rows.GetString(0));
                Assert.Equal(expected.StoreType, rows.GetString(1));
                Assert.Equal(expected.Nullable, rows.GetBoolean(2));
                var property = Assert.IsAssignableFrom<IProperty>(entity.FindProperty(expected.Name));
                Assert.Equal(expected.Name, property.GetColumnName(table));
                Assert.Equal(expected.ClrType, property.ClrType);
                Assert.Equal(expected.Nullable, property.IsNullable);
                Assert.Equal(expected.StoreType, property.GetColumnType(table));
            }
            Assert.False(await rows.ReadAsync());
        }

        Assert.Equal(128, entity.FindProperty("OperationIdentifier")!.GetMaxLength());
        Assert.Equal(32, entity.FindProperty("KeyDigest")!.GetMaxLength());
        Assert.Equal(32, entity.FindProperty("CanonicalPayloadDigest")!.GetMaxLength());
        Assert.Equal(6, entity.FindProperty("CreatedAtUtc")!.GetPrecision());
        Assert.Equal(6, entity.FindProperty("CompletedAtUtc")!.GetPrecision());
        Assert.Equal(["AccountId,KeyDigest", "CommandId", "DatabaseTransactionId"], await ColumnKeysAsync(owner));
        Assert.Equal(3L, await ScalarAsync(owner, """
            SELECT count(*) FROM pg_constraint c
            WHERE c.conrelid = 'maintenance."EquipmentRegistrationCommands"'::regclass
              AND c.contype = 'f' AND c.confdeltype = 'r' AND c.convalidated
              AND c.confrelid IN ('maintenance."AssetInstallations"'::regclass, 'maintenance."Locations"'::regclass,
                  'maintenance."PhysicalAssets"'::regclass)
            """));
        Assert.Equal(3L, await ScalarAsync(owner, """
            SELECT count(*) FROM pg_trigger t
            WHERE t.tgrelid = 'maintenance."EquipmentRegistrationCommands"'::regclass
              AND NOT t.tgisinternal AND t.tgenabled = 'A'
              AND ((t.tgname = 'equipment_registration_command_complete' AND t.tgdeferrable AND t.tginitdeferred)
                OR (t.tgname IN ('equipment_registration_command_write', 'equipment_registration_command_no_truncate')
                    AND NOT t.tgdeferrable))
            """));
        Assert.Equal(1L, await ScalarAsync(owner, """
            SELECT count(*) FROM pg_trigger t JOIN pg_proc p ON p.oid = t.tgfoid
            WHERE t.tgrelid = 'maintenance."AssetInstallations"'::regclass
              AND t.tgname = 'equipment_registration_command_installation_close'
              AND NOT t.tgisinternal AND t.tgenabled = 'A' AND NOT t.tgdeferrable
              AND p.oid = 'maintenance.equipment_registration_command_guard_installation_close()'::regprocedure
              AND p.prosecdef AND p.proconfig = ARRAY['search_path=pg_catalog, pg_temp']
            """));
    }

    [Fact]
    public async Task LedgerPrivilegesStayWithTheMigrationOwner()
    {
        await using var store = await InventoryReadAuditMigrationTestStore.CreateAsync(database.ConnectionString);
        await using var owner = await store.OpenOwnerAsync();
        await RequirePostgres187Async(owner);
        await using var scope = store.Authority.Records.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<MaintenanceContext>().Database.MigrateAsync();

        Assert.Equal(true, await ScalarAsync(owner, """
            SELECT c.relowner = current_user::regrole AND NOT EXISTS (
                SELECT 1 FROM aclexplode(coalesce(c.relacl, acldefault('r', c.relowner))) acl
                WHERE acl.grantee <> c.relowner)
            FROM pg_class c WHERE c.oid = 'maintenance."EquipmentRegistrationCommands"'::regclass
            """));
        Assert.Equal(3L, await ScalarAsync(owner, """
            SELECT count(*)
            FROM pg_proc p
            WHERE p.oid IN ('maintenance.equipment_registration_command_write_guard()'::regprocedure,
                'maintenance.equipment_registration_command_require_complete()'::regprocedure,
                'maintenance.equipment_registration_command_guard_installation_close()'::regprocedure)
              AND p.proowner = current_user::regrole
              AND NOT EXISTS (
                  SELECT 1 FROM aclexplode(coalesce(p.proacl, acldefault('f', p.proowner))) acl
                  WHERE acl.grantee <> p.proowner)
            """));
        Assert.Equal(0L, await ScalarAsync(owner, """
            SELECT count(*) FROM pg_roles r
            WHERE r.rolname IN ('mega_app_runtime', 'mega_history_runtime', 'mega_record_audit_runtime',
                'mega_asset_installation_writer')
              AND (pg_has_role(r.oid, current_user::regrole, 'MEMBER')
                OR has_table_privilege(r.oid, 'maintenance."EquipmentRegistrationCommands"'::regclass,
                    'SELECT, INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN')
                OR has_any_column_privilege(r.oid, 'maintenance."EquipmentRegistrationCommands"'::regclass,
                    'SELECT, INSERT, UPDATE, REFERENCES')
                OR has_function_privilege(r.oid, 'maintenance.equipment_registration_command_write_guard()'::regprocedure, 'EXECUTE')
                OR has_function_privilege(r.oid, 'maintenance.equipment_registration_command_require_complete()'::regprocedure, 'EXECUTE')
                OR has_function_privilege(r.oid, 'maintenance.equipment_registration_command_guard_installation_close()'::regprocedure, 'EXECUTE'))
            """));

        await using var runtime = await store.OpenRuntimeAsync();
        Assert.Equal(HistoryTestEnvironment.ApiRuntimeRole, await ScalarAsync(runtime, "SELECT current_user::text"));
        string[] denied =
        [
            """SELECT 1 FROM maintenance."EquipmentRegistrationCommands" WHERE false""",
            """INSERT INTO maintenance."EquipmentRegistrationCommands"("CommandId") SELECT gen_random_uuid() WHERE false""",
            """UPDATE maintenance."EquipmentRegistrationCommands" SET "CompletedAtUtc" = NULL WHERE false""",
            """DELETE FROM maintenance."EquipmentRegistrationCommands" WHERE false"""
        ];
        foreach (var sql in denied)
            await InstallationTestStore.AssertErrorAsync(runtime, sql, PostgresErrorCodes.InsufficientPrivilege);
    }

    [Fact]
    public async Task DefaultRuntimeGrantRejectsTheEntireLedgerMigration()
    {
        await using var store = await InventoryReadAuditMigrationTestStore.CreateAsync(database.ConnectionString);
        await using var owner = await store.OpenOwnerAsync();
        await RequirePostgres187Async(owner);
        await using var scope = store.Authority.Records.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        var migration = MigrationId(db);
        var appliedBefore = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        await HistoryTestSupport.ExecuteAsync(owner,
            "ALTER DEFAULT PRIVILEGES IN SCHEMA maintenance GRANT SELECT ON TABLES TO mega_app_runtime");
        try
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() =>
                db.GetService<IMigrator>().MigrateAsync(migration));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
            Assert.Contains("equipment command ledger privileges", error.MessageText, StringComparison.Ordinal);
            Assert.Equal(appliedBefore, await db.Database.GetAppliedMigrationsAsync());
            Assert.Equal(true, await ScalarAsync(owner, """
                SELECT to_regclass('maintenance."EquipmentRegistrationCommands"') IS NULL
                   AND to_regprocedure('maintenance.equipment_registration_command_write_guard()') IS NULL
                   AND to_regprocedure('maintenance.equipment_registration_command_require_complete()') IS NULL
                   AND to_regprocedure('maintenance.equipment_registration_command_guard_installation_close()') IS NULL
                   AND NOT EXISTS (
                       SELECT 1 FROM pg_trigger
                       WHERE tgrelid = 'maintenance."AssetInstallations"'::regclass
                         AND tgname = 'equipment_registration_command_installation_close')
                """));
        }
        finally
        {
            await HistoryTestSupport.ExecuteAsync(owner,
                "ALTER DEFAULT PRIVILEGES IN SCHEMA maintenance REVOKE SELECT ON TABLES FROM mega_app_runtime");
        }
    }

    private static async Task RequirePostgres187Async(NpgsqlConnection connection) =>
        Assert.Equal("180007", await ScalarAsync(connection, "SHOW server_version_num"));

    private static async Task<object?> ScalarAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync();
    }

    private static async Task<string> BaselineBusinessDataAsync(NpgsqlConnection owner, Guid assetId, Guid installationId,
        Guid accountId, Guid sessionId)
    {
        await using var command = new NpgsqlCommand("""
            SELECT jsonb_build_object(
                'asset', (SELECT to_jsonb(a) FROM maintenance."PhysicalAssets" a WHERE a."Id" = $1),
                'installation', (SELECT to_jsonb(i) FROM maintenance."AssetInstallations" i WHERE i."Id" = $2),
                'responsibilities', (SELECT jsonb_agg(to_jsonb(r) ORDER BY r."Id")
                    FROM maintenance."RecordResponsibilities" r WHERE r."TargetAssetId" = $1 OR r."TargetInstallationId" = $2),
                'audit', (SELECT jsonb_agg(to_jsonb(a) ORDER BY a."Id") FROM maintenance."AuditEvents" a
                    WHERE a."DatabaseTransactionId" IN (SELECT m."DatabaseTransactionId" FROM maintenance."AuditEvents" m
                        WHERE m."TargetAssetId" = $1 OR m."TargetInstallationId" = $2)),
                'association', (SELECT jsonb_agg(to_jsonb(a) ORDER BY a."Id")
                    FROM maintenance."OrganizationTerminalAssociations" a),
                'account', (SELECT jsonb_build_object('Id', u."Id", 'Kind', u."AccountKind", 'Active', u."IsActive")
                    FROM public."AspNetUsers" u WHERE u."Id" = $3),
                'session', (SELECT jsonb_build_object('Id', s."Id", 'UserId', s."UserId", 'RevokedAtUtc', s."RevokedAtUtc",
                    'IdleExpiresAtUtc', s."IdleExpiresAtUtc", 'AbsoluteExpiresAtUtc', s."AbsoluteExpiresAtUtc")
                    FROM public."UserSessions" s WHERE s."Id" = $4),
                'identityHistory', (SELECT jsonb_agg(to_jsonb(h) ORDER BY h."MigrationId") FROM public."__EFMigrationsHistory" h)
            )::text
            """, owner);
        command.Parameters.AddWithValue(assetId);
        command.Parameters.AddWithValue(installationId);
        command.Parameters.AddWithValue(accountId);
        command.Parameters.AddWithValue(sessionId);
        return Assert.IsType<string>(await command.ExecuteScalarAsync());
    }

    private static async Task<string[]> ColumnKeysAsync(NpgsqlConnection owner)
    {
        await using var command = new NpgsqlCommand("""
            SELECT array_agg(k.columns ORDER BY k.columns COLLATE "C") FROM (
                SELECT string_agg(a.attname, ',' ORDER BY column_key.ordinality) AS columns
                FROM pg_index i
                CROSS JOIN LATERAL unnest(i.indkey) WITH ORDINALITY AS column_key(attnum, ordinality)
                JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = column_key.attnum
                WHERE i.indrelid = 'maintenance."EquipmentRegistrationCommands"'::regclass
                    AND i.indisunique AND i.indpred IS NULL AND column_key.ordinality <= i.indnkeyatts
                GROUP BY i.indexrelid
            ) k
            """, owner);
        return Assert.IsType<string[]>(await command.ExecuteScalarAsync());
    }

    private sealed record Column(string Name, string StoreType, bool Nullable, Type ClrType);
}
