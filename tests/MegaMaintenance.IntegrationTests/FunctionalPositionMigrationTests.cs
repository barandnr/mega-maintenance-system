using System.Data;
using MegaMaintenance.Domain.Assets;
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
public sealed class FunctionalPositionMigrationTests(IdentityDatabaseFixture database)
{
    [Fact]
    public void MigrationAddsOnlyTwoApprovedTablesAndCannotDropTheirHistory()
    {
        using var context = new MaintenanceDesignFactory().CreateDbContext([]);
        var assembly = context.GetService<IMigrationsAssembly>();
        var migration = assembly.CreateMigration(assembly.Migrations[PositionTestStore.Migration], context.Database.ProviderName!);
        Assert.Equal(["FunctionalPositionRevisions", "FunctionalPositions"], migration.UpOperations.OfType<CreateTableOperation>().Select(t => t.Name).Order());
        Assert.All(migration.UpOperations, op => Assert.True(op is CreateTableOperation or CreateIndexOperation or SqlOperation));
        var sql = context.GetService<IMigrator>().GenerateScript(AssetTestStore.Migration, PositionTestStore.Migration);
        foreach (var forbidden in new[] { "CREATE ROLE", "ALTER TABLE", "DROP ", "GRANT ", "SECURITY DEFINER", "TreeVersion", "location_history_group", "AspNet", "UserSessions" })
            Assert.DoesNotContain(forbidden, sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("DEFERRABLE INITIALLY DEFERRED", sql, StringComparison.Ordinal);
        Assert.Throws<NotSupportedException>(() => context.GetService<IMigrator>().GenerateScript(PositionTestStore.Migration, AssetTestStore.Migration));
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task UpgradePreservesAllSevenMaintenanceTablesDataObjectsAndIdentityHistory()
    {
        var connectionString = await HistoryTestSupport.CreateDatabaseAsync(database.ConnectionString);
        await using var factory = new AuthApiFactory(connectionString, bootstrap: true);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        var identity = scope.ServiceProvider.GetRequiredService<IdentityStorageContext>();
        await identity.Database.MigrateAsync();
        await context.GetService<IMigrator>().MigrateAsync(AssetTestStore.Migration);
        var terminal = Terminal.Create(Guid.NewGuid(), "Synthetic existing terminal", TimeProvider.System);
        context.AddRange(terminal, Organization.Create(Guid.NewGuid(), "Synthetic existing organization", TimeProvider.System),
            PhysicalAsset.Create(Guid.NewGuid(), "Synthetic existing asset", null, null, null, SerialNumberPresence.Unknown, TimeProvider.System));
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
        await context.GetService<IMigrator>().MigrateAsync(PositionTestStore.Migration);
        Assert.Equal(before, await ExistingState(connectionString));
        await using (var footprint = new NpgsqlConnection(connectionString))
        {
            await footprint.OpenAsync();
            await using var foreignKeyTriggers = new NpgsqlCommand("""
                SELECT count(*),bool_and(c.relname='Terminals' AND t.tgisinternal)
                FROM pg_trigger t JOIN pg_class c ON c.oid=t.tgrelid JOIN pg_constraint fk ON fk.oid=t.tgconstraint
                WHERE fk.conrelid IN ('maintenance."FunctionalPositions"'::regclass,'maintenance."FunctionalPositionRevisions"'::regclass)
                    AND c.oid NOT IN ('maintenance."FunctionalPositions"'::regclass,'maintenance."FunctionalPositionRevisions"'::regclass)
                """, footprint);
            await using var footprintReader = await foreignKeyTriggers.ExecuteReaderAsync();
            Assert.True(await footprintReader.ReadAsync());
            Assert.Equal(2L, footprintReader.GetInt64(0));
            Assert.True(footprintReader.GetBoolean(1));
        }
        Assert.Equal(oldHistory.Append(PositionTestStore.Migration), await context.Database.GetAppliedMigrationsAsync());
        Assert.Equal(identityHistory, await identity.Database.GetAppliedMigrationsAsync());
        Assert.Empty(await context.FunctionalPositions.ToArrayAsync());
        Assert.Empty(await context.FunctionalPositionRevisions.ToArrayAsync());
        await context.GetService<IMigrator>().MigrateAsync(PositionTestStore.Migration);
        var script = context.GetService<IMigrator>().GenerateScript(toMigration: PositionTestStore.Migration, options: MigrationsSqlGenerationOptions.Idempotent);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await HistoryTestSupport.ExecuteAsync(connection, script);
        await HistoryTestSupport.ExecuteAsync(connection, script);
        Assert.Equal(before, await ExistingState(connectionString));
        Assert.Equal(5, (await context.Database.GetAppliedMigrationsAsync()).Count());
        await using var command = new NpgsqlCommand("""
            SELECT table_name||':'||column_name||':'||data_type||':'||is_nullable
            FROM information_schema.columns WHERE table_schema='maintenance'
                AND table_name IN ('FunctionalPositions','FunctionalPositionRevisions') ORDER BY table_name,column_name
            """, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var columns = new List<string>();
        while (await reader.ReadAsync()) columns.Add(reader.GetString(0));
        Assert.Equal([
            "FunctionalPositionRevisions:DisplayName:text:NO", "FunctionalPositionRevisions:PositionId:uuid:NO",
            "FunctionalPositionRevisions:PreviousRevisionNumber:bigint:YES", "FunctionalPositionRevisions:RecordedAtUtc:timestamp with time zone:NO",
            "FunctionalPositionRevisions:RevisionNumber:bigint:NO", "FunctionalPositionRevisions:TagNumber:text:YES", "FunctionalPositionRevisions:TerminalId:uuid:NO",
            "FunctionalPositions:CreatedAtUtc:timestamp with time zone:NO", "FunctionalPositions:Id:uuid:NO", "FunctionalPositions:TerminalId:uuid:NO"
        ], columns);
    }

    [Theory]
    [InlineData("IN SCHEMA maintenance", "INSERT ON TABLES", "mega_history_runtime")]
    [InlineData("IN SCHEMA maintenance", "SELECT ON TABLES", "PUBLIC")]
    [InlineData("", "ALL ON TABLES", "mega_history_runtime")]
    [InlineData("", "ALL ON TABLES", "PUBLIC")]
    [InlineData("IN SCHEMA maintenance", "EXECUTE ON FUNCTIONS", "mega_history_runtime")]
    [InlineData("", "EXECUTE ON FUNCTIONS", "mega_history_runtime")]
    public async Task UnsafeDefaultsFailClosedAndRollBackBothTablesFunctionsAndHistory(string scopeSql, string privilege, string grantee)
    {
        var connectionString = await HistoryTestSupport.CreateDatabaseAsync(database.ConnectionString);
        await using var factory = new AuthApiFactory(connectionString, bootstrap: true);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        await context.GetService<IMigrator>().MigrateAsync(AssetTestStore.Migration);
        var before = await ExistingState(connectionString);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await HistoryTestSupport.ExecuteAsync(connection, $"ALTER DEFAULT PRIVILEGES {scopeSql} GRANT {privilege} TO {grantee}");
        var error = await Assert.ThrowsAsync<PostgresException>(() => context.GetService<IMigrator>().MigrateAsync(PositionTestStore.Migration));
        Assert.Equal("42501", error.SqlState);
        Assert.Equal("Unexpected functional position privileges; operator review required.", error.MessageText);
        await using var command = new NpgsqlCommand("""
            SELECT to_regclass('maintenance."FunctionalPositions"') IS NULL,
                to_regclass('maintenance."FunctionalPositionRevisions"') IS NULL,
                to_regprocedure('maintenance.functional_positions_reject_mutation()') IS NULL,
                to_regprocedure('maintenance.functional_position_revision_insert()') IS NULL,
                to_regprocedure('maintenance.functional_position_require_initial_revision()') IS NULL
            """, connection);
        await using (var reader = await command.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            for (var i = 0; i < reader.FieldCount; i++) Assert.True(reader.GetBoolean(i));
        }
        Assert.Equal(4, (await context.Database.GetAppliedMigrationsAsync()).Count());
        Assert.Equal(before, await ExistingState(connectionString));
        await HistoryTestSupport.ExecuteAsync(connection, $"ALTER DEFAULT PRIVILEGES {scopeSql} REVOKE {privilege} FROM {grantee}");
        await context.GetService<IMigrator>().MigrateAsync(PositionTestStore.Migration);
        Assert.Equal(5, (await context.Database.GetAppliedMigrationsAsync()).Count());
    }

    private static async Task<string[]> ExistingState(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        var result = new List<string>();
        foreach (var table in new[] { "Organizations", "Terminals", "Locations", "TerminalLocationHistoryHeads", "LocationChangeSets", "LocationRevisions", "PhysicalAssets" })
        {
            await using var data = new NpgsqlCommand($"SELECT row_to_json(t)::text FROM maintenance.\"{table}\" t ORDER BY row_to_json(t)::text", connection);
            await using var reader = await data.ExecuteReaderAsync();
            while (await reader.ReadAsync()) result.Add(table + ":" + reader.GetString(0));
        }
        await using var command = new NpgsqlCommand("""
            SELECT c.relname||':'||a.attname||':'||a.atttypid||':'||a.attnotnull||':'||c.relowner||':'||coalesce(c.relacl::text,'')
            FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace
            WHERE n.nspname IN ('public','maintenance') AND c.relkind='r' AND a.attnum>0 AND NOT a.attisdropped
                AND c.relname NOT IN ('FunctionalPositions','FunctionalPositionRevisions')
            UNION ALL
            SELECT pg_get_functiondef(p.oid) FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace
            WHERE n.nspname='maintenance' AND p.proname NOT IN ('functional_positions_reject_mutation','functional_position_revision_insert','functional_position_require_initial_revision')
            UNION ALL
            SELECT pg_get_constraintdef(co.oid) FROM pg_constraint co JOIN pg_class c ON c.oid=co.conrelid JOIN pg_namespace n ON n.oid=c.relnamespace
            WHERE n.nspname IN ('public','maintenance') AND c.relname NOT IN ('FunctionalPositions','FunctionalPositionRevisions')
            UNION ALL
            SELECT pg_get_triggerdef(t.oid) FROM pg_trigger t JOIN pg_class c ON c.oid=t.tgrelid JOIN pg_namespace n ON n.oid=c.relnamespace
            WHERE n.nspname='maintenance' AND c.relname NOT IN ('FunctionalPositions','FunctionalPositionRevisions')
                -- Preserve every existing trigger; separately verify only PostgreSQL's two new FK action triggers on Terminals.
                AND NOT EXISTS (SELECT 1 FROM pg_constraint fk JOIN pg_class source ON source.oid=fk.conrelid
                    WHERE fk.oid=t.tgconstraint AND source.relname IN ('FunctionalPositions','FunctionalPositionRevisions'))
            UNION ALL
            SELECT indexdef FROM pg_indexes WHERE schemaname IN ('public','maintenance') AND tablename NOT IN ('FunctionalPositions','FunctionalPositionRevisions')
            ORDER BY 1
            """, connection);
        await using var objects = await command.ExecuteReaderAsync();
        while (await objects.ReadAsync()) result.Add(objects.GetString(0));
        return [.. result];
    }
}
