using System.Data;
using MegaMaintenance.Domain.Locations;
using MegaMaintenance.Domain.Organizations;
using MegaMaintenance.Domain.Terminals;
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
public sealed class PhysicalAssetMigrationTests(IdentityDatabaseFixture database)
{
    [Fact]
    public void MigrationIsAdditiveAndRollbackRequiresADataPreservationPlan()
    {
        using var context = new MaintenanceDesignFactory().CreateDbContext([]);
        var assembly = context.GetService<IMigrationsAssembly>();
        var migration = assembly.CreateMigration(assembly.Migrations[AssetTestStore.Migration], context.Database.ProviderName!);
        var table = Assert.Single(migration.UpOperations.OfType<CreateTableOperation>());
        Assert.Equal("PhysicalAssets", table.Name);
        Assert.Equal("maintenance", table.Schema);
        Assert.Equal(7, table.Columns.Count);
        Assert.Equal(6, table.CheckConstraints.Count);
        Assert.Empty(table.ForeignKeys);
        Assert.All(migration.UpOperations, operation => Assert.True(operation is CreateTableOperation or SqlOperation));
        var sql = context.GetService<IMigrator>().GenerateScript(HistoryTestSupport.Migration, AssetTestStore.Migration);
        foreach (var forbidden in new[] { "CREATE ROLE", "ALTER TABLE", "DROP ", "GRANT ", "SECURITY DEFINER", "AspNet", "UserSessions", "location_history_group" })
            Assert.DoesNotContain(forbidden, sql, StringComparison.OrdinalIgnoreCase);
        Assert.Throws<NotSupportedException>(() => context.GetService<IMigrator>().GenerateScript(AssetTestStore.Migration, HistoryTestSupport.Migration));
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task UpgradePreservesAllExistingMaintenanceDataObjectsAndSeparateIdentityHistory()
    {
        var connectionString = await HistoryTestSupport.CreateDatabaseAsync(database.ConnectionString);
        await using var factory = new AuthApiFactory(connectionString, bootstrap: true);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        var identity = scope.ServiceProvider.GetRequiredService<IdentityStorageContext>();
        await identity.Database.MigrateAsync();
        await context.GetService<IMigrator>().MigrateAsync(HistoryTestSupport.Migration);
        var terminal = Terminal.Create(Guid.NewGuid(), "Synthetic existing terminal", TimeProvider.System);
        context.AddRange(terminal, Organization.Create(Guid.NewGuid(), "Synthetic existing organization", TimeProvider.System));
        await context.SaveChangesAsync();
        await using (var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            context.Add(Location.Create(Guid.NewGuid(), terminal.Id, null, "Synthetic existing location", TimeProvider.System));
            await context.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        var before = await ExistingState(connectionString);
        var oldHistory = (await context.Database.GetAppliedMigrationsAsync()).ToArray();
        var identityHistory = (await identity.Database.GetAppliedMigrationsAsync()).ToArray();
        await context.GetService<IMigrator>().MigrateAsync(AssetTestStore.Migration);
        Assert.Equal(before, await ExistingState(connectionString));
        Assert.Equal(oldHistory.Append(AssetTestStore.Migration), await context.Database.GetAppliedMigrationsAsync());
        Assert.Equal(identityHistory, await identity.Database.GetAppliedMigrationsAsync());
        Assert.Empty(await context.PhysicalAssets.ToArrayAsync());
        await context.GetService<IMigrator>().MigrateAsync(AssetTestStore.Migration);
        var script = context.GetService<IMigrator>().GenerateScript(toMigration: AssetTestStore.Migration, options: MigrationsSqlGenerationOptions.Idempotent);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await HistoryTestSupport.ExecuteAsync(connection, script);
        await HistoryTestSupport.ExecuteAsync(connection, script);
        Assert.Equal(before, await ExistingState(connectionString));
        Assert.Equal(4, (await context.Database.GetAppliedMigrationsAsync()).Count());
        await using var command = new NpgsqlCommand("""
            SELECT column_name||':'||data_type||':'||is_nullable FROM information_schema.columns
            WHERE table_schema='maintenance' AND table_name='PhysicalAssets' ORDER BY column_name
            """, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var columns = new List<string>();
        while (await reader.ReadAsync()) columns.Add(reader.GetString(0));
        Assert.Equal(["CreatedAtUtc:timestamp with time zone:NO", "DisplayName:text:NO", "Id:uuid:NO", "Manufacturer:text:YES",
            "Model:text:YES", "SerialNumber:text:YES", "SerialNumberPresence:smallint:NO"], columns);
    }

    [Theory]
    [InlineData("IN SCHEMA maintenance", "INSERT ON TABLES", "mega_history_runtime")]
    [InlineData("IN SCHEMA maintenance", "SELECT ON TABLES", "PUBLIC")]
    [InlineData("", "ALL ON TABLES", "mega_history_runtime")]
    [InlineData("", "ALL ON TABLES", "PUBLIC")]
    [InlineData("IN SCHEMA maintenance", "EXECUTE ON FUNCTIONS", "mega_history_runtime")]
    public async Task UnsafeDefaultsRefuseEntireMigrationWithoutPartialObjects(string scopeSql, string privilege, string grantee)
    {
        var connectionString = await HistoryTestSupport.CreateDatabaseAsync(database.ConnectionString);
        await using var factory = new AuthApiFactory(connectionString, bootstrap: true);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        await context.GetService<IMigrator>().MigrateAsync(HistoryTestSupport.Migration);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        var before = await ExistingState(connectionString);
        await HistoryTestSupport.ExecuteAsync(connection, $"ALTER DEFAULT PRIVILEGES {scopeSql} GRANT {privilege} TO {grantee}");
        var error = await Assert.ThrowsAsync<PostgresException>(() => context.GetService<IMigrator>().MigrateAsync(AssetTestStore.Migration));
        Assert.Equal("42501", error.SqlState);
        Assert.Equal("Unexpected physical asset privileges; operator review required.", error.MessageText);
        await using var command = new NpgsqlCommand("""
            SELECT to_regclass('maintenance."PhysicalAssets"') IS NULL,
                to_regprocedure('maintenance.physical_assets_reject_mutation()') IS NULL
            """, connection);
        await using (var reader = await command.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            Assert.True(reader.GetBoolean(0));
            Assert.True(reader.GetBoolean(1));
        }
        Assert.Equal(3, (await context.Database.GetAppliedMigrationsAsync()).Count());
        Assert.Equal(before, await ExistingState(connectionString));
        await HistoryTestSupport.ExecuteAsync(connection, $"ALTER DEFAULT PRIVILEGES {scopeSql} REVOKE {privilege} FROM {grantee}");
        await context.GetService<IMigrator>().MigrateAsync(AssetTestStore.Migration);
        Assert.Equal(4, (await context.Database.GetAppliedMigrationsAsync()).Count());
    }

    private static async Task<string[]> ExistingState(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        var result = new List<string>();
        foreach (var table in new[] { "Organizations", "Terminals", "Locations", "TerminalLocationHistoryHeads", "LocationChangeSets", "LocationRevisions" })
        {
            await using var data = new NpgsqlCommand($"SELECT row_to_json(t)::text FROM maintenance.\"{table}\" t ORDER BY row_to_json(t)::text", connection);
            await using var reader = await data.ExecuteReaderAsync();
            while (await reader.ReadAsync()) result.Add(table + ":" + reader.GetString(0));
        }
        await using var command = new NpgsqlCommand("""
            SELECT c.relname||':'||a.attname||':'||a.atttypid||':'||a.attnotnull||':'||c.relowner||':'||coalesce(c.relacl::text,'')
            FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace
            WHERE n.nspname IN ('public','maintenance') AND c.relkind='r' AND a.attnum>0 AND NOT a.attisdropped
                AND c.relname<>'PhysicalAssets'
            UNION ALL
            SELECT pg_get_functiondef(p.oid) FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace
            WHERE n.nspname='maintenance' AND p.proname<>'physical_assets_reject_mutation'
            UNION ALL
            SELECT pg_get_constraintdef(co.oid) FROM pg_constraint co JOIN pg_class c ON c.oid=co.conrelid JOIN pg_namespace n ON n.oid=c.relnamespace
            WHERE n.nspname IN ('public','maintenance') AND c.relname<>'PhysicalAssets'
            UNION ALL
            SELECT pg_get_triggerdef(t.oid) FROM pg_trigger t JOIN pg_class c ON c.oid=t.tgrelid JOIN pg_namespace n ON n.oid=c.relnamespace
            WHERE n.nspname='maintenance' AND c.relname<>'PhysicalAssets'
            UNION ALL
            SELECT indexdef FROM pg_indexes WHERE schemaname IN ('public','maintenance') AND tablename<>'PhysicalAssets'
            ORDER BY 1
            """, connection);
        await using var objects = await command.ExecuteReaderAsync();
        while (await objects.ReadAsync()) result.Add(objects.GetString(0));
        return [.. result];
    }
}
