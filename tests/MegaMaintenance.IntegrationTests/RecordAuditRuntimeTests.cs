using System.Reflection;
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
public sealed class RecordAuditRuntimeTests(IdentityDatabaseFixture database)
{
    [Theory]
    [InlineData("mega_tests", "mega_tests")]
    [InlineData("mega_tests", "mega_record_audit_writer")]
    [InlineData("mega_tests", "mega_history_test_admin")]
    [InlineData("mega_app_runtime", "mega_app_runtime")]
    public async Task OperatorScriptRejectsSharedOrPrivilegedRuntimeAccounts(string migrationRole, string runtimeRole)
    {
        var repository = typeof(HistoryTestEnvironment).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RepositoryRoot").Value!;
        var script = await File.ReadAllTextAsync(Path.Combine(repository, "ops", "postgresql", "prepare-record-audit-role.sql"));
        script = script.Replace(":\"migration_role\"", '"' + migrationRole + '"', StringComparison.Ordinal)
            .Replace(":'migration_role'", "'" + migrationRole + "'", StringComparison.Ordinal)
            .Replace(":\"runtime_role\"", '"' + runtimeRole + '"', StringComparison.Ordinal)
            .Replace(":'runtime_role'", "'" + runtimeRole + "'", StringComparison.Ordinal);
        await using var admin = new NpgsqlConnection(HistoryTestEnvironment.AdminConnectionString);
        await admin.OpenAsync();
        await InstallationTestStore.AssertErrorAsync(admin, script, "42501");
        await HistoryTestSupport.ExecuteAsync(admin, "ROLLBACK");
    }

    [Theory]
    [InlineData("AuditEvents", "SELECT")]
    [InlineData("AuditEvents", "INSERT")]
    [InlineData("AuditEvents", "UPDATE")]
    [InlineData("AuditEvents", "DELETE")]
    [InlineData("AuditEvents", "TRUNCATE")]
    [InlineData("RecordResponsibilities", "SELECT")]
    [InlineData("RecordResponsibilities", "INSERT")]
    [InlineData("RecordResponsibilities", "UPDATE")]
    [InlineData("RecordResponsibilities", "DELETE")]
    [InlineData("RecordResponsibilities", "TRUNCATE")]
    public async Task ActualApiConnectionHasNoDirectEvidenceAccess(string table, string operation)
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        await using var factory = new AuthApiFactory(store.ConnectionString);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        await context.Database.OpenConnectionAsync();
        var connection = (NpgsqlConnection)context.Database.GetDbConnection();
        await AssertApiRoleAsync(connection);
        var sql = operation switch
        {
            "SELECT" => $"SELECT * FROM maintenance.\"{table}\"",
            "INSERT" => $"INSERT INTO maintenance.\"{table}\"(\"Id\") VALUES(gen_random_uuid())",
            "UPDATE" => $"UPDATE maintenance.\"{table}\" SET \"Id\"=\"Id\" WHERE false",
            "DELETE" => $"DELETE FROM maintenance.\"{table}\" WHERE false",
            _ => $"TRUNCATE maintenance.\"{table}\" CASCADE"
        };
        await InstallationTestStore.AssertErrorAsync(connection, sql, "42501");
    }

    [Fact]
    public async Task ActualApiIdentityAndMaintenanceConnectionsCannotBecomeMigrationOrWriterOrForgeProof()
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        await using var factory = new AuthApiFactory(store.ConnectionString);
        await using var scope = factory.Services.CreateAsyncScope();
        DbContext[] contexts = [scope.ServiceProvider.GetRequiredService<IdentityStorageContext>(),
            scope.ServiceProvider.GetRequiredService<MaintenanceContext>()];
        foreach (var context in contexts)
        {
            await context.Database.OpenConnectionAsync();
            var connection = (NpgsqlConnection)context.Database.GetDbConnection();
            await AssertApiRoleAsync(connection);
            foreach (var role in new[] { "mega_tests", "mega_record_audit_writer", "mega_location_history_writer", "mega_asset_installation_writer" })
                await InstallationTestStore.AssertErrorAsync(connection, "SET ROLE " + role, "42501");
            await InstallationTestStore.AssertErrorAsync(connection, $"""
                INSERT INTO maintenance."AuditEvents"("Id","EventKind","ActorKind","ActorAccountId","TargetKind",
                    "ReasonCode","RecordedAtUtc","Outcome","CorrelationId","DatabaseTransactionId","ActorValidUntilUtc")
                VALUES(gen_random_uuid(),1,2,'{store.Session.User.Id}',0,0,clock_timestamp(),2,gen_random_uuid(),
                    pg_current_xact_id(),clock_timestamp()+interval '1 hour')
                """, "42501");
            await InstallationTestStore.AssertErrorAsync(connection, "SELECT maintenance.record_audit_capture()", "42501");
            await InstallationTestStore.AssertErrorAsync(connection, "SELECT * FROM maintenance.\"__EFMigrationsHistory\"", "42501");
        }
        // Explicit bootstrap provider remains migration-only; it never configures an HTTP client.
        await using var bootstrap = await store.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT current_user", bootstrap);
        Assert.Equal("mega_tests", await command.ExecuteScalarAsync());
    }

    [Theory]
    [InlineData("missing-account")]
    [InlineData("missing-session")]
    [InlineData("other-account")]
    [InlineData("guc-only")]
    [InlineData("empty-account")]
    [InlineData("empty-session")]
    public async Task ActualApiConnectionRejectsFabricatedActorAndSession(string attack)
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        var other = await SessionTestAccounts.CreateAsync(store.Factory.Services);
        await using var factory = new AuthApiFactory(store.ConnectionString);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        await context.Database.OpenConnectionAsync();
        var connection = (NpgsqlConnection)context.Database.GetDbConnection();
        await AssertApiRoleAsync(connection);
        var before = (await store.AuditsAsync()).Length;
        await using var transaction = await connection.BeginTransactionAsync();
        await HistoryTestSupport.ExecuteAsync(connection, $"SET LOCAL mega.actor_id='{store.Session.User.Id}'; SET LOCAL mega.role='Admin'");
        var account = attack switch { "missing-account" => Guid.NewGuid(), "other-account" => other.Id, "empty-account" => Guid.Empty, _ => store.Session.User.Id };
        var session = attack switch { "missing-session" => Guid.NewGuid(), "empty-session" => Guid.Empty, _ => store.Session.SessionId };
        var sql = attack == "guc-only" ? "SELECT maintenance.record_audit_assert_actor()"
            : $"SELECT maintenance.record_audit_begin_actor('{account}','{session}')";
        await InstallationTestStore.AssertErrorAsync(connection, sql, "28000");
        await transaction.RollbackAsync();
        Assert.Equal(before, (await store.AuditsAsync()).Length);
    }

    [Theory]
    [InlineData("GRANT mega_record_audit_writer TO mega_app_runtime WITH INHERIT FALSE, SET TRUE")]
    [InlineData("GRANT mega_tests TO mega_app_runtime WITH INHERIT FALSE, SET TRUE")]
    [InlineData("GRANT mega_tests TO mega_history_runtime WITH INHERIT FALSE, SET TRUE; GRANT mega_history_runtime TO mega_app_runtime WITH INHERIT FALSE, SET TRUE")]
    [InlineData("GRANT SELECT ON maintenance.\"AuditEvents\" TO mega_app_runtime")]
    [InlineData("GRANT SELECT(\"Id\") ON maintenance.\"RecordResponsibilities\" TO mega_app_runtime")]
    [InlineData("GRANT CREATE ON SCHEMA maintenance TO mega_record_audit_runtime")]
    [InlineData("ALTER ROLE mega_record_audit_runtime LOGIN")]
    public async Task CorrectiveMigrationRejectsUnsafeRuntimeAuthority(string corruption)
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        var settings = new NpgsqlConnectionStringBuilder(HistoryTestEnvironment.AdminConnectionString)
        {
            Database = new NpgsqlConnectionStringBuilder(store.ConnectionString).Database,
            Pooling = false
        };
        await using var connection = new NpgsqlConnection(settings.ConnectionString);
        await connection.OpenAsync();
        using var model = new MaintenanceDesignFactory().CreateDbContext([]);
        var assembly = model.GetService<IMigrationsAssembly>();
        var migration = assembly.CreateMigration(assembly.Migrations[RecordAuditTestStore.RuntimeMigration], model.Database.ProviderName!);
        var sql = Assert.IsType<SqlOperation>(Assert.Single(migration.UpOperations)).Sql;
        await using var transaction = await connection.BeginTransactionAsync();
        await HistoryTestSupport.ExecuteAsync(connection, corruption);
        await HistoryTestSupport.ExecuteAsync(connection, "SET LOCAL ROLE mega_tests");
        await InstallationTestStore.AssertErrorAsync(connection, sql, "42501");
        await transaction.RollbackAsync();
    }

    internal static async Task AssertApiRoleAsync(NpgsqlConnection connection)
    {
        await using var role = new NpgsqlCommand("""
            SELECT current_user,session_user,pg_has_role(current_user,'mega_record_audit_writer','MEMBER'),
                pg_has_role(current_user,'mega_record_audit_writer','SET'),pg_has_role(current_user,'mega_tests','MEMBER'),
                has_function_privilege(current_user,'maintenance.record_audit_begin_actor(uuid,uuid)','EXECUTE'),
                has_function_privilege(current_user,'maintenance.record_audit_assert_actor()','EXECUTE')
            """, connection);
        await using var reader = await role.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(HistoryTestEnvironment.ApiRuntimeRole, reader.GetString(0));
        Assert.Equal(HistoryTestEnvironment.ApiRuntimeRole, reader.GetString(1));
        Assert.False(reader.GetBoolean(2));
        Assert.False(reader.GetBoolean(3));
        Assert.False(reader.GetBoolean(4));
        Assert.True(reader.GetBoolean(5));
        Assert.True(reader.GetBoolean(6));
    }
}
