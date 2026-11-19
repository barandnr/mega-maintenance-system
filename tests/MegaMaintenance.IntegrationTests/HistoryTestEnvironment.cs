using System.Reflection;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

internal static class HistoryTestEnvironment
{
    private static readonly string[] LocalHosts = ["localhost", "127.0.0.1", "::1"];
    internal const string RuntimeRole = "mega_history_runtime";
    internal const string ApiRuntimeRole = "mega_app_runtime";
    internal const string WriterRole = "mega_location_history_writer";
    internal static string AdminConnectionString { get; private set; } = "";

    internal static async Task PrepareAsync(string migrationConnection)
    {
        // Mandatory opt-in: never create cluster roles on an ordinary developer DB.
        Assert.Equal("location-history-synthetic-only", Environment.GetEnvironmentVariable("MEGA_TEST_HISTORY_ISOLATED_CLUSTER"));
        AdminConnectionString = Environment.GetEnvironmentVariable("MEGA_TEST_HISTORY_ADMIN_CONNECTION")
            ?? throw new InvalidOperationException("Explicit isolated history test administrator connection required.");
        var admin = new NpgsqlConnectionStringBuilder(AdminConnectionString);
        var migration = new NpgsqlConnectionStringBuilder(migrationConnection);
        Assert.Equal("mega_history_test_admin", admin.Username);
        Assert.Equal("mega_tests", migration.Username);
        Assert.Contains(admin.Host, LocalHosts);
        Assert.EndsWith("_tests", admin.Database, StringComparison.Ordinal);
        Assert.Equal((admin.Host, admin.Port, admin.Database), (migration.Host, migration.Port, migration.Database));
        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync();
        Assert.Equal(18, connection.PostgreSqlVersion.Major);
        await using var command = new NpgsqlCommand("""
            DO $test$
            BEGIN
                IF NOT EXISTS(SELECT 1 FROM pg_roles WHERE rolname='mega_tests') THEN
                    CREATE ROLE mega_tests LOGIN NOSUPERUSER CREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
                END IF;
                IF NOT EXISTS(SELECT 1 FROM pg_roles WHERE rolname='mega_history_runtime') THEN
                    CREATE ROLE mega_history_runtime LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
                END IF;
                IF NOT EXISTS(SELECT 1 FROM pg_roles WHERE rolname='mega_app_runtime') THEN
                    CREATE ROLE mega_app_runtime LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
                END IF;
                IF EXISTS(SELECT 1 FROM pg_roles WHERE rolname IN ('mega_tests','mega_history_runtime')
                    AND (rolsuper OR rolcreaterole OR rolreplication OR rolbypassrls))
                   OR EXISTS(SELECT 1 FROM pg_roles WHERE rolname='mega_history_runtime' AND rolcreatedb)
                   THEN
                    RAISE EXCEPTION 'Unsafe roles in isolated history test environment.';
                END IF;
            END;
            $test$;
            """, connection);
        await command.ExecuteNonQueryAsync();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM pg_roles WHERE rolname='mega_location_history_writer')";
        if (!Assert.IsType<bool>(await command.ExecuteScalarAsync()))
        {
            // Fresh isolated bootstrap exercises the real migration's missing-role refusal before provisioning.
            using var design = new MaintenanceDesignFactory().CreateDbContext([]);
            var assembly = design.GetService<IMigrationsAssembly>();
            var migrationDefinition = assembly.CreateMigration(assembly.Migrations["20261117053448_AddLocationHistory"], design.Database.ProviderName!);
            command.CommandText = migrationDefinition.UpOperations.OfType<SqlOperation>().First().Sql;
            var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
            Assert.Equal("42501", refused.SqlState);
            Assert.Equal("Prepare the restricted NOLOGIN location history owner before this migration.", refused.MessageText);
            Console.WriteLine("Isolated bootstrap: missing history owner rejected with 42501.");
        }
        var repository = typeof(HistoryTestEnvironment).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RepositoryRoot").Value!;
        var preparation = await File.ReadAllTextAsync(Path.Combine(repository, "ops", "postgresql", "prepare-location-history-role.sql"));
        command.CommandText = preparation.Replace(":\"migration_role\"", "\"mega_tests\"", StringComparison.Ordinal);
        await command.ExecuteNonQueryAsync(); // Exercise the delivered operator prerequisite, outside EF.
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM pg_roles WHERE rolname='mega_asset_installation_writer')";
        if (!Assert.IsType<bool>(await command.ExecuteScalarAsync()))
        {
            using var design = new MaintenanceDesignFactory().CreateDbContext([]);
            var assembly = design.GetService<IMigrationsAssembly>();
            var definition = assembly.CreateMigration(assembly.Migrations[InstallationTestStore.Migration], design.Database.ProviderName!);
            command.CommandText = Assert.IsType<SqlOperation>(definition.UpOperations[0]).Sql;
            var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
            Assert.Equal("42501", refused.SqlState);
            Assert.Equal("Prepare the restricted NOLOGIN installation writer before this migration.", refused.MessageText);
            Console.WriteLine("Isolated bootstrap: missing installation writer rejected with 42501.");
        }
        var installationPreparation = await File.ReadAllTextAsync(Path.Combine(repository, "ops", "postgresql", "prepare-asset-installation-role.sql"));
        command.CommandText = installationPreparation.Replace(":\"migration_role\"", "\"mega_tests\"", StringComparison.Ordinal);
        await command.ExecuteNonQueryAsync();
        command.CommandText = "SELECT NOT pg_has_role('mega_history_runtime','mega_asset_installation_writer','MEMBER')";
        Assert.Equal(true, await command.ExecuteScalarAsync());
        var recordPreparation = await File.ReadAllTextAsync(Path.Combine(repository, "ops", "postgresql", "prepare-record-audit-role.sql"));
        command.CommandText = recordPreparation.Replace(":\"migration_role\"", "\"mega_tests\"", StringComparison.Ordinal)
            .Replace(":'migration_role'", "'mega_tests'", StringComparison.Ordinal)
            .Replace(":\"runtime_role\"", "\"mega_app_runtime\"", StringComparison.Ordinal)
            .Replace(":'runtime_role'", "'mega_app_runtime'", StringComparison.Ordinal);
        await command.ExecuteNonQueryAsync();
        command.CommandText = "SELECT NOT pg_has_role('mega_history_runtime','mega_record_audit_writer','MEMBER')";
        Assert.Equal(true, await command.ExecuteScalarAsync());
        command.CommandText = "SELECT NOT pg_has_role('mega_history_runtime','mega_location_history_writer','MEMBER')";
        Assert.Equal(true, await command.ExecuteScalarAsync());
        using var identifiers = new NpgsqlCommandBuilder();
        command.CommandText = "GRANT CONNECT, CREATE ON DATABASE " + identifiers.QuoteIdentifier(admin.Database!) + " TO mega_tests";
        await command.ExecuteNonQueryAsync();
        command.CommandText = "GRANT USAGE, CREATE ON SCHEMA public TO mega_tests";
        await command.ExecuteNonQueryAsync();
    }

    internal static string RuntimeConnection(string migrationConnection) =>
        new NpgsqlConnectionStringBuilder(migrationConnection) { Username = RuntimeRole, Password = null }.ConnectionString;

    internal static string ApiRuntimeConnection(string migrationConnection) =>
        new NpgsqlConnectionStringBuilder(migrationConnection) { Username = ApiRuntimeRole, Password = null }.ConnectionString;

    internal static async Task GrantApiIdentityAsync(string migrationConnection)
    {
        await using var connection = new NpgsqlConnection(migrationConnection);
        await connection.OpenAsync();
        // A2's existing Identity operations. No schema, role assignment, migration history or evidence write access.
        await HistoryTestSupport.ExecuteAsync(connection, """
            GRANT USAGE ON SCHEMA public TO mega_app_runtime;
            GRANT SELECT,INSERT,UPDATE ON public."AspNetUsers",public."UserSessions" TO mega_app_runtime;
            GRANT SELECT ON public."AspNetRoles",public."AspNetUserRoles",public."AspNetUserClaims" TO mega_app_runtime;
            """);
    }
}
