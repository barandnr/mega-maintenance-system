using System.Data;
using MegaMaintenance.Domain.Assets;
using MegaMaintenance.Domain.Locations;
using MegaMaintenance.Infrastructure.Identity;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class AssetInstallationMigrationTests(IdentityDatabaseFixture database)
{
    [Fact]
    public void MigrationAddsOnlyApprovedObjectsAndDownCannotDropHistory()
    {
        using var context = new MaintenanceDesignFactory().CreateDbContext([]);
        var assembly = context.GetService<IMigrationsAssembly>();
        var migration = assembly.CreateMigration(assembly.Migrations[InstallationTestStore.Migration], context.Database.ProviderName!);
        Assert.Equal("AssetInstallations", Assert.Single(migration.UpOperations.OfType<CreateTableOperation>()).Name);
        Assert.All(migration.UpOperations, operation => Assert.True(operation is SqlOperation or CreateTableOperation or CreateIndexOperation));
        var script = context.GetService<IMigrator>().GenerateScript(PositionTestStore.Migration, InstallationTestStore.Migration);
        foreach (var forbidden in new[] { "CREATE ROLE", "ALTER TABLE", "DROP ", "AspNet", "UserSessions", "location_history_group(" })
            Assert.DoesNotContain(forbidden, script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("functional_position_aa_installation_transaction", script, StringComparison.Ordinal);
        Assert.Throws<NotSupportedException>(() => context.GetService<IMigrator>().GenerateScript(InstallationTestStore.Migration, PositionTestStore.Migration));
        Assert.False(context.Database.HasPendingModelChanges());
        var entity = context.Model.FindEntityType(typeof(AssetInstallation))!;
        Assert.All(entity.GetProperties(), property => Assert.Equal(Microsoft.EntityFrameworkCore.Metadata.PropertySaveBehavior.Throw, property.GetAfterSaveBehavior()));
        Assert.Empty(typeof(AssetInstallation).GetConstructors());
    }

    [Fact]
    public async Task UpgradePreservesNineTablesDataColumnsOldObjectsAndIdentityHistoryAndIsIdempotent()
    {
        await using var positions = await PositionTestStore.CreateAsync(database.ConnectionString, isolated: true, migration: PositionTestStore.Migration);
        await positions.InsertAsync("Synthetic existing tag");
        await using var scope = positions.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        var identity = scope.ServiceProvider.GetRequiredService<IdentityStorageContext>();
        await identity.Database.MigrateAsync();
        context.Add(PhysicalAsset.Create(Guid.NewGuid(), "Synthetic preserved device", null, null, null, SerialNumberPresence.Unknown, TimeProvider.System));
        await context.SaveChangesAsync();
        await using (var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            context.Add(Location.Create(Guid.NewGuid(), positions.TerminalId, null, "Synthetic preserved location", TimeProvider.System));
            await context.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        var before = await ExistingStateAsync(positions.ConnectionString);
        var oldMigrations = (await context.Database.GetAppliedMigrationsAsync()).ToArray();
        var identityMigrations = (await identity.Database.GetAppliedMigrationsAsync()).ToArray();
        Assert.Equal(5, oldMigrations.Length);
        await RecordAuditTestStore.ThroughB26Async(context);
        Assert.Equal(before, await ExistingStateAsync(positions.ConnectionString));
        Assert.Equal(oldMigrations.Append(InstallationTestStore.Migration), await context.Database.GetAppliedMigrationsAsync());
        Assert.Equal(identityMigrations, await identity.Database.GetAppliedMigrationsAsync());
        Assert.Empty(await context.AssetInstallations.ToArrayAsync());
        await using var connection = await positions.OpenAsync();
        await using var footprint = new NpgsqlCommand("""
            SELECT count(*),bool_and(t.tgisinternal AND t.tgrelid IN('maintenance."PhysicalAssets"'::regclass,
                'maintenance."Locations"'::regclass,'maintenance."LocationChangeSets"'::regclass,'maintenance."FunctionalPositionRevisions"'::regclass))
            FROM pg_trigger t JOIN pg_constraint fk ON fk.oid=t.tgconstraint
            WHERE fk.conrelid='maintenance."AssetInstallations"'::regclass AND t.tgrelid<>fk.conrelid
            """, connection);
        await using (var reader = await footprint.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            Assert.Equal(8L, reader.GetInt64(0));
            Assert.True(reader.GetBoolean(1));
        }
        footprint.CommandText = """
            SELECT count(*) FROM pg_trigger WHERE tgrelid='maintenance."FunctionalPositionRevisions"'::regclass
                AND tgname='functional_position_aa_installation_transaction' AND NOT tgisinternal
            """;
        Assert.Equal(1L, await footprint.ExecuteScalarAsync());
        await RecordAuditTestStore.ThroughB26Async(context);
        var script = context.GetService<IMigrator>().GenerateScript(toMigration: InstallationTestStore.Migration, options: MigrationsSqlGenerationOptions.Idempotent);
        await HistoryTestSupport.ExecuteAsync(connection, script);
        await HistoryTestSupport.ExecuteAsync(connection, script);
        Assert.Equal(before, await ExistingStateAsync(positions.ConnectionString));
        Assert.Equal(6, (await context.Database.GetAppliedMigrationsAsync()).Count());
    }

    [Theory]
    [InlineData("IN SCHEMA maintenance", "SELECT ON TABLES", "PUBLIC")]
    [InlineData("", "ALL ON TABLES", "PUBLIC")]
    [InlineData("IN SCHEMA maintenance", "INSERT ON TABLES", "mega_history_runtime")]
    [InlineData("", "ALL ON TABLES", "mega_history_runtime")]
    [InlineData("IN SCHEMA maintenance", "EXECUTE ON FUNCTIONS", "mega_history_runtime")]
    [InlineData("", "EXECUTE ON FUNCTIONS", "mega_history_runtime")]
    public async Task UnsafeDefaultPrivilegesRollBackTableFunctionsTriggerAndMigrationRecord(string scopeSql, string privilege, string grantee)
    {
        await using var positions = await PositionTestStore.CreateAsync(database.ConnectionString, isolated: true, migration: PositionTestStore.Migration);
        await using var scope = positions.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        var before = await ExistingStateAsync(positions.ConnectionString);
        await using var connection = await positions.OpenAsync();
        await HistoryTestSupport.ExecuteAsync(connection, $"ALTER DEFAULT PRIVILEGES {scopeSql} GRANT {privilege} TO {grantee}");
        var error = await Assert.ThrowsAsync<PostgresException>(() => RecordAuditTestStore.ThroughB26Async(context));
        Assert.Equal("42501", error.SqlState);
        Assert.Equal("Unexpected installation privileges; operator review required.", error.MessageText);
        Assert.Equal(before, await ExistingStateAsync(positions.ConnectionString));
        Assert.Equal(5, (await context.Database.GetAppliedMigrationsAsync()).Count());
        await using var check = new NpgsqlCommand("""
            SELECT to_regclass('maintenance."AssetInstallations"') IS NULL
                AND NOT EXISTS(SELECT 1 FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace
                    WHERE n.nspname='maintenance' AND p.proname LIKE 'asset_installation_%')
                AND NOT EXISTS(SELECT 1 FROM pg_trigger WHERE tgname='functional_position_aa_installation_transaction')
            """, connection);
        Assert.Equal(true, await check.ExecuteScalarAsync());
        await HistoryTestSupport.ExecuteAsync(connection, $"ALTER DEFAULT PRIVILEGES {scopeSql} REVOKE {privilege} FROM {grantee}");
        await RecordAuditTestStore.ThroughB26Async(context);
        Assert.Equal(6, (await context.Database.GetAppliedMigrationsAsync()).Count());
    }

    [Theory]
    [InlineData("ALTER ROLE mega_asset_installation_writer LOGIN")]
    [InlineData("ALTER ROLE mega_asset_installation_writer BYPASSRLS")]
    [InlineData("ALTER ROLE mega_asset_installation_writer RENAME TO b26_missing_writer")]
    [InlineData("GRANT mega_location_history_writer TO mega_asset_installation_writer")]
    [InlineData("GRANT mega_asset_installation_writer TO mega_history_runtime WITH SET TRUE")]
    public async Task UnsafeOrMissingRoleIsRejectedBeforeAnyBusinessObjects(string corruption)
    {
        // Transactional cluster-role fault injection is rolled back on the isolated test administrator.
        await using var positions = await PositionTestStore.CreateAsync(database.ConnectionString, isolated: true, migration: PositionTestStore.Migration);
        var administrator = new NpgsqlConnectionStringBuilder(HistoryTestEnvironment.AdminConnectionString)
        {
            Database = new NpgsqlConnectionStringBuilder(positions.ConnectionString).Database,
            Pooling = false
        };
        await using var connection = new NpgsqlConnection(administrator.ConnectionString);
        await connection.OpenAsync();
        using var context = new MaintenanceDesignFactory().CreateDbContext([]);
        var assembly = context.GetService<IMigrationsAssembly>();
        var migration = assembly.CreateMigration(assembly.Migrations[InstallationTestStore.Migration], context.Database.ProviderName!);
        var preflight = Assert.IsType<SqlOperation>(migration.UpOperations[0]).Sql;
        await using var transaction = await connection.BeginTransactionAsync();
        await HistoryTestSupport.ExecuteAsync(connection, "SET LOCAL ROLE mega_tests");
        await HistoryTestSupport.ExecuteAsync(connection, preflight); // Prove no unrelated precondition masks this role check.
        await HistoryTestSupport.ExecuteAsync(connection, "RESET ROLE");
        await HistoryTestSupport.ExecuteAsync(connection, corruption);
        await HistoryTestSupport.ExecuteAsync(connection, "SET LOCAL ROLE mega_tests");
        await InstallationTestStore.AssertErrorAsync(connection, preflight, "42501");
        await transaction.RollbackAsync();
    }

    private static async Task<string[]> ExistingStateAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        var result = new List<string>();
        foreach (var table in new[] { "Organizations", "Terminals", "Locations", "TerminalLocationHistoryHeads", "LocationChangeSets", "LocationRevisions", "PhysicalAssets", "FunctionalPositions", "FunctionalPositionRevisions" })
        {
            await using var data = new NpgsqlCommand($"SELECT row_to_json(t)::text FROM maintenance.\"{table}\" t ORDER BY row_to_json(t)::text", connection);
            await using var reader = await data.ExecuteReaderAsync();
            while (await reader.ReadAsync()) result.Add(table + ":" + reader.GetString(0));
        }
        await using var objects = new NpgsqlCommand("""
            SELECT c.relname||':'||a.attname||':'||a.atttypid||':'||a.attnotnull||':'||c.relowner||':'||coalesce(c.relacl::text,'')
            FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace
            WHERE n.nspname IN('maintenance','public') AND c.relkind='r' AND c.relname<>'AssetInstallations' AND a.attnum>0 AND NOT a.attisdropped
            UNION ALL
            SELECT pg_get_functiondef(p.oid) FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace
            WHERE n.nspname='maintenance' AND p.proname NOT LIKE 'asset_installation_%'
            UNION ALL
            SELECT pg_get_constraintdef(c.oid) FROM pg_constraint c JOIN pg_namespace n ON n.oid=c.connamespace
            WHERE n.nspname IN('maintenance','public') AND c.conrelid IS DISTINCT FROM to_regclass('maintenance."AssetInstallations"')
            UNION ALL
            SELECT pg_get_triggerdef(t.oid) FROM pg_trigger t JOIN pg_class c ON c.oid=t.tgrelid JOIN pg_namespace n ON n.oid=c.relnamespace
            WHERE n.nspname='maintenance' AND c.relname<>'AssetInstallations' AND t.tgname<>'functional_position_aa_installation_transaction'
                AND NOT EXISTS(SELECT 1 FROM pg_constraint fk JOIN pg_class source ON source.oid=fk.conrelid
                    WHERE fk.oid=t.tgconstraint AND source.relname='AssetInstallations')
            UNION ALL
            SELECT indexdef FROM pg_indexes WHERE schemaname IN('maintenance','public') AND tablename<>'AssetInstallations'
            ORDER BY 1
            """, connection);
        await using var objectReader = await objects.ExecuteReaderAsync();
        while (await objectReader.ReadAsync()) result.Add(objectReader.GetString(0));
        return [.. result];
    }
}
