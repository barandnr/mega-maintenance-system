using MegaMaintenance.Domain.Records;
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
public sealed class RecordAuditMigrationTests(IdentityDatabaseFixture database)
{
    [Fact]
    public void NewMigrationAddsOnlyTwoTablesHasTypedConstraintsAndCannotDropHistory()
    {
        using var context = new MaintenanceDesignFactory().CreateDbContext([]);
        Assert.False(context.Database.HasPendingModelChanges());
        var assembly = context.GetService<IMigrationsAssembly>();
        var migration = assembly.CreateMigration(assembly.Migrations[RecordAuditTestStore.Migration], context.Database.ProviderName!);
        Assert.Equal(["AuditEvents", "RecordResponsibilities"], migration.UpOperations.OfType<CreateTableOperation>().Select(row => row.Name).Order());
        Assert.Contains("Identity A2", Assert.IsType<SqlOperation>(migration.UpOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Throws<NotSupportedException>(() => context.GetService<IMigrator>().GenerateScript(RecordAuditTestStore.Migration, InstallationTestStore.Migration));
        var target = context.Model.FindEntityType(typeof(RecordResponsibility))!;
        Assert.True(target.FindProperty(nameof(RecordResponsibility.CreatedRecordedAtUtc))!.IsNullable);
        Assert.True(target.FindProperty(nameof(RecordResponsibility.CreatedByAccountId))!.IsNullable);
        Assert.All(target.GetProperties(), property => Assert.Equal(Microsoft.EntityFrameworkCore.Metadata.PropertySaveBehavior.Throw, property.GetAfterSaveBehavior()));
    }

    [Fact]
    public async Task IdentityA2IsRequiredAndExistingB26FunctionsDataAndMigrationHistoriesSurviveUpgradeAndIdempotentScript()
    {
        var connectionString = await HistoryTestSupport.CreateDatabaseAsync(database.ConnectionString);
        await using (var factory = new AuthApiFactory(connectionString, bootstrap: true))
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
            await RecordAuditTestStore.ThroughB26Async(context);
            var error = await Assert.ThrowsAsync<PostgresException>(() => context.GetService<IMigrator>().MigrateAsync(RecordAuditTestStore.MembershipMigration));
            Assert.Equal("23514", error.SqlState);
            Assert.Equal("Identity A2 must be migrated before B2.7.", error.MessageText);
            Assert.Equal(6, (await context.Database.GetAppliedMigrationsAsync()).Count());
            await scope.ServiceProvider.GetRequiredService<IdentityStorageContext>().Database.MigrateAsync();
            await context.GetService<IMigrator>().MigrateAsync(RecordAuditTestStore.MembershipMigration);
            Assert.Equal(9, (await context.Database.GetAppliedMigrationsAsync()).Count());
        }
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString, migrate: false);
        await using var connection = await store.OpenAsync();
        var functions = await OldFunctionsAsync(connection);
        await using var scope2 = store.Factory.Services.CreateAsyncScope();
        var maintenance = scope2.ServiceProvider.GetRequiredService<MaintenanceContext>();
        var identity = scope2.ServiceProvider.GetRequiredService<IdentityStorageContext>();
        var identityMigrations = (await identity.Database.GetAppliedMigrationsAsync()).ToArray();
        var oldInstallations = await store.Installations.ReadAsync();
        await store.MigrateAsync();
        Assert.Equal(functions, await OldFunctionsAsync(connection));
        Assert.Equal(identityMigrations, await identity.Database.GetAppliedMigrationsAsync());
        var current = await store.Installations.ReadAsync();
        Assert.Equal(oldInstallations.Select(row => (row.Id, row.AssetId, row.TerminalId, row.InstallationNumber, row.OpenedRecordedAtUtc)),
            current.Select(row => (row.Id, row.AssetId, row.TerminalId, row.InstallationNumber, row.OpenedRecordedAtUtc)));
        var ids = (await store.ResponsibilitiesAsync()).Select(row => row.Id).Order().ToArray();
        var script = maintenance.GetService<IMigrator>().GenerateScript(toMigration: RecordAuditTestStore.MembershipMigration,
            options: MigrationsSqlGenerationOptions.Idempotent);
        await HistoryTestSupport.ExecuteAsync(connection, script);
        await HistoryTestSupport.ExecuteAsync(connection, script);
        Assert.Equal(ids, (await store.ResponsibilitiesAsync()).Select(row => row.Id).Order());
        Assert.Equal(functions, await OldFunctionsAsync(connection));
        Assert.Equal(9, (await maintenance.Database.GetAppliedMigrationsAsync()).Count());
    }

    [Fact]
    public async Task MissingLegacySourceTimeRemainsUnknownInsteadOfBecomingObservationTime()
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString, migrate: false);
        await using var connection = await store.OpenAsync();
        // Isolated damaged-legacy fixture only. Approved/current source models all have required timestamps.
        // The B2.7 migration itself never weakens or rewrites those source columns.
        await HistoryTestSupport.ExecuteAsync(connection, $"""
            ALTER TABLE maintenance."Organizations" ALTER COLUMN "CreatedAtUtc" DROP NOT NULL;
            UPDATE maintenance."Organizations" SET "CreatedAtUtc"=NULL WHERE "Id"='{store.OrganizationId}'
            """);
        await store.MigrateAsync();
        var row = Assert.Single(await store.ResponsibilitiesAsync(), row => row.TargetOrganizationId == store.OrganizationId);
        Assert.Null(row.CreatedRecordedAtUtc);
        Assert.Null(row.CreatedByAccountId);
        Assert.Equal(RecordOriginKind.LegacyObservation, row.OriginKind);
        Assert.True(row.ObservedAtUtc > DateTime.UtcNow.AddMinutes(-5));
    }

    [Theory]
    [InlineData("IN SCHEMA maintenance", "SELECT ON TABLES", "PUBLIC")]
    [InlineData("", "ALL ON TABLES", "mega_history_runtime")]
    [InlineData("IN SCHEMA maintenance", "EXECUTE ON FUNCTIONS", "mega_history_runtime")]
    public async Task UnsafeDefaultPrivilegesRejectMigrationAtomicallyWithoutLeavingCaptureOrLegacyRows(string scopeSql, string privilege, string grantee)
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString, migrate: false);
        await using var connection = await store.OpenAsync();
        var before = await OldFunctionsAsync(connection);
        await HistoryTestSupport.ExecuteAsync(connection, $"ALTER DEFAULT PRIVILEGES {scopeSql} GRANT {privilege} TO {grantee}");
        var error = await Assert.ThrowsAsync<PostgresException>(() => store.MigrateAsync());
        Assert.Equal("42501", error.SqlState);
        Assert.Equal("Unexpected record audit privileges; operator review required.", error.MessageText);
        await using var check = new NpgsqlCommand("SELECT to_regclass('maintenance.\"AuditEvents\"') IS NULL AND to_regclass('maintenance.\"RecordResponsibilities\"') IS NULL", connection);
        Assert.Equal(true, await check.ExecuteScalarAsync());
        Assert.Equal(before, await OldFunctionsAsync(connection));
        await HistoryTestSupport.ExecuteAsync(connection, $"ALTER DEFAULT PRIVILEGES {scopeSql} REVOKE {privilege} FROM {grantee}");
        await store.MigrateAsync();
        Assert.NotEmpty(await store.ResponsibilitiesAsync());
    }

    [Theory]
    [InlineData("ALTER ROLE mega_record_audit_writer LOGIN")]
    [InlineData("ALTER ROLE mega_record_audit_writer BYPASSRLS")]
    [InlineData("GRANT mega_location_history_writer TO mega_record_audit_writer")]
    [InlineData("GRANT mega_record_audit_writer TO mega_history_runtime WITH SET TRUE")]
    [InlineData("GRANT UPDATE(\"IsActive\") ON public.\"AspNetUsers\" TO mega_record_audit_writer")]
    [InlineData("GRANT SELECT(\"PasswordHash\") ON public.\"AspNetUsers\" TO mega_record_audit_writer")]
    public async Task UnsafeRoleOrIdentityAuthorityFailsPreflight(string corruption)
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString, migrate: false);
        var settings = new NpgsqlConnectionStringBuilder(HistoryTestEnvironment.AdminConnectionString)
        {
            Database = new NpgsqlConnectionStringBuilder(store.ConnectionString).Database,
            Pooling = false
        };
        await using var connection = new NpgsqlConnection(settings.ConnectionString);
        await connection.OpenAsync();
        using var context = new MaintenanceDesignFactory().CreateDbContext([]);
        var assembly = context.GetService<IMigrationsAssembly>();
        var definition = assembly.CreateMigration(assembly.Migrations[RecordAuditTestStore.Migration], context.Database.ProviderName!);
        var sql = Assert.IsType<SqlOperation>(definition.UpOperations[0]).Sql;
        await using var transaction = await connection.BeginTransactionAsync();
        await HistoryTestSupport.ExecuteAsync(connection, "SET LOCAL ROLE mega_tests");
        await HistoryTestSupport.ExecuteAsync(connection, sql);
        await HistoryTestSupport.ExecuteAsync(connection, "RESET ROLE");
        await HistoryTestSupport.ExecuteAsync(connection, corruption);
        await HistoryTestSupport.ExecuteAsync(connection, "SET LOCAL ROLE mega_tests");
        await InstallationTestStore.AssertErrorAsync(connection, sql, "42501");
        await transaction.RollbackAsync();
    }

    private static async Task<string[]> OldFunctionsAsync(NpgsqlConnection connection)
    {
        await using var command = new NpgsqlCommand("""
            SELECT pg_get_functiondef(p.oid) FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace
            WHERE n.nspname='maintenance' AND p.proname NOT LIKE 'record_audit_%' ORDER BY p.oid::regprocedure::text
            """, connection);
        var rows = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) rows.Add(reader.GetString(0));
        return [.. rows];
    }
}
