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
    [InlineData("mega_tests", "mega_history_runtime")]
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
            foreach (var role in new[] { "mega_tests", "mega_record_audit_writer", "mega_record_audit_runtime", "mega_location_history_writer", "mega_asset_installation_writer" })
                await InstallationTestStore.AssertErrorAsync(connection, "SET ROLE " + role, "42501");
            await InstallationTestStore.AssertErrorAsync(connection, $"""
                INSERT INTO maintenance."AuditEvents"("Id","EventKind","ActorKind","ActorAccountId","TargetKind",
                    "ReasonCode","RecordedAtUtc","Outcome","CorrelationId","DatabaseTransactionId","ActorValidUntilUtc")
                VALUES(gen_random_uuid(),1,2,'{store.Session.User.Id}',0,0,clock_timestamp(),2,gen_random_uuid(),
                    pg_current_xact_id(),clock_timestamp()+interval '1 hour')
                """, "42501");
            await InstallationTestStore.AssertErrorAsync(connection, "SELECT maintenance.record_audit_capture()", "42501");
            await InstallationTestStore.AssertErrorAsync(connection,
                "GRANT mega_record_audit_runtime TO mega_history_runtime WITH ADMIN FALSE, INHERIT TRUE, SET FALSE", "42501");
            await InstallationTestStore.AssertErrorAsync(connection, "SELECT * FROM maintenance.\"__EFMigrationsHistory\"", "42501");
        }
        // Explicit bootstrap provider remains migration-only; it never configures an HTTP client.
        await using var bootstrap = await store.OpenAsync();
        await AssertExactMembershipsAsync(bootstrap);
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

    public static IEnumerable<object[]> MembershipAttacks()
    {
        string[] attacks = [
            "GRANT mega_record_audit_runtime TO mega_history_runtime WITH ADMIN FALSE, INHERIT TRUE, SET FALSE",
            "GRANT mega_app_runtime TO mega_history_runtime WITH ADMIN FALSE, INHERIT TRUE, SET FALSE",
            "GRANT mega_record_audit_runtime TO mega_app_runtime WITH ADMIN TRUE, INHERIT TRUE, SET FALSE",
            "GRANT mega_record_audit_runtime TO mega_app_runtime WITH ADMIN FALSE, INHERIT FALSE, SET FALSE",
            "GRANT mega_record_audit_runtime TO mega_app_runtime WITH ADMIN FALSE, INHERIT TRUE, SET TRUE",
            "GRANT mega_record_audit_writer TO mega_tests WITH ADMIN TRUE, INHERIT FALSE, SET TRUE",
            "GRANT mega_record_audit_writer TO mega_tests WITH ADMIN FALSE, INHERIT TRUE, SET TRUE",
            "GRANT mega_record_audit_writer TO mega_tests WITH ADMIN FALSE, INHERIT FALSE, SET FALSE",
            "GRANT mega_record_audit_writer TO mega_history_runtime WITH ADMIN FALSE, INHERIT FALSE, SET TRUE",
            "GRANT mega_tests TO mega_history_runtime WITH ADMIN FALSE, INHERIT FALSE, SET FALSE",
            "GRANT mega_history_runtime TO mega_record_audit_runtime WITH ADMIN FALSE, INHERIT TRUE, SET FALSE",
            "GRANT mega_history_runtime TO mega_record_audit_writer WITH ADMIN FALSE, INHERIT TRUE, SET FALSE",
            "ALTER ROLE mega_app_runtime RENAME TO mega_membership_probe",
            "ALTER ROLE mega_app_runtime CREATEROLE"
        ];
        foreach (var attack in attacks)
        {
            yield return [attack, false];
            yield return [attack, true];
        }
    }

    [Theory]
    [MemberData(nameof(MembershipAttacks))]
    public async Task OperatorAndForwardMigrationRejectUnexpectedMembersAndOptionsWithoutRepair(string corruption, bool migration)
    {
        // Only migration tests need an isolated business schema. Operator attacks use the validated synthetic base DB.
        await using var store = migration ? await RecordAuditTestStore.CreateAsync(database.ConnectionString) : null;
        await using var admin = await OpenAdminAsync(store?.ConnectionString ?? database.ConnectionString);
        var baseline = await ReadMembershipsAsync(admin);
        await using (var transaction = await admin.BeginTransactionAsync())
        {
            await HistoryTestSupport.ExecuteAsync(admin, corruption);
            var unsafeState = await ReadMembershipsAsync(admin);
            var unsafeGraph = await ReadMembershipGraphAsync(admin);
            var script = migration ? MembershipMigrationSql() : await OperatorBodyAsync();
            if (migration) await HistoryTestSupport.ExecuteAsync(admin, "SET LOCAL ROLE mega_tests");
            await HistoryTestSupport.ExecuteAsync(admin, "SAVEPOINT membership_validation");
            await InstallationTestStore.AssertErrorAsync(admin, script, "42501");
            // Recover the failed statement without undoing the injected unsafe state.
            await HistoryTestSupport.ExecuteAsync(admin, "ROLLBACK TO SAVEPOINT membership_validation");
            Assert.Equal(unsafeState, await ReadMembershipsAsync(admin));
            Assert.Equal(unsafeGraph, await ReadMembershipGraphAsync(admin));
            await transaction.RollbackAsync();
        }
        Assert.Equal(baseline, await ReadMembershipsAsync(admin));
        await AssertExactMembershipsAsync(admin);
    }

    [Theory]
    [InlineData("REVOKE mega_record_audit_runtime FROM mega_app_runtime")]
    [InlineData("REVOKE mega_record_audit_writer FROM mega_tests")]
    public async Task ForwardMigrationRequiresProvisionedMemberships(string corruption)
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        await using var admin = await OpenAdminAsync(store.ConnectionString);
        await using (var transaction = await admin.BeginTransactionAsync())
        {
            await HistoryTestSupport.ExecuteAsync(admin, corruption);
            await HistoryTestSupport.ExecuteAsync(admin, "SET LOCAL ROLE mega_tests");
            await InstallationTestStore.AssertErrorAsync(admin, MembershipMigrationSql(), "42501");
            await transaction.RollbackAsync();
        }
        await AssertExactMembershipsAsync(admin);
    }

    [Fact]
    public async Task OperatorProvisionsMissingGrantsAndRerunsWithExactCatalogOptionsAndOneEffectiveMember()
    {
        await using var admin = await OpenAdminAsync(database.ConnectionString);
        var before = await ReadMembershipsAsync(admin);
        await using (var transaction = await admin.BeginTransactionAsync())
        {
            await HistoryTestSupport.ExecuteAsync(admin, """
                REVOKE mega_record_audit_runtime FROM mega_app_runtime;
                REVOKE mega_record_audit_writer FROM mega_tests;
                """);
            Assert.Empty(await ReadMembershipsAsync(admin));
            var script = await OperatorBodyAsync();
            await HistoryTestSupport.ExecuteAsync(admin, script);
            await AssertExactMembershipsAsync(admin);
            var provisioned = await ReadMembershipsAsync(admin);
            await HistoryTestSupport.ExecuteAsync(admin, script);
            Assert.Equal(provisioned, await ReadMembershipsAsync(admin));
            await AssertExactMembershipsAsync(admin);
            await transaction.RollbackAsync();
        }
        Assert.Equal(before, await ReadMembershipsAsync(admin));
    }

    [Fact]
    public async Task ActualApiExecutesBothApprovedFunctionsAndRestoresRuntimeRole()
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        await using var factory = new AuthApiFactory(store.ConnectionString);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        await context.Database.OpenConnectionAsync();
        var connection = (NpgsqlConnection)context.Database.GetDbConnection();
        await using var transaction = await connection.BeginTransactionAsync();
        Assert.NotEqual(Guid.Empty, await store.BeginActorAsync(connection));
        await using var command = new NpgsqlCommand("SELECT (maintenance.record_audit_assert_actor()).\"ActorAccountId\"", connection);
        Assert.Equal(store.Session.User.Id, await command.ExecuteScalarAsync());
        await AssertApiRoleAsync(connection);
        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task ForwardMigrationPreservesActorFunctionsEvidenceAndRoleOptions()
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString, migrate: false);
        await using var scope = store.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        await context.GetService<IMigrator>().MigrateAsync(RecordAuditTestStore.RuntimeMigration);
        await using var admin = await OpenAdminAsync(store.ConnectionString);
        static async Task<string[]> FunctionsAsync(NpgsqlConnection connection)
        {
            await using var command = new NpgsqlCommand("""
                SELECT pg_get_functiondef(p.oid) FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace
                WHERE n.nspname='maintenance' AND p.proname LIKE 'record_audit_%' ORDER BY p.oid::regprocedure::text
                """, connection);
            await using var reader = await command.ExecuteReaderAsync();
            var rows = new List<string>();
            while (await reader.ReadAsync()) rows.Add(reader.GetString(0));
            return rows.ToArray();
        }
        var definitions = await FunctionsAsync(admin); // Includes owner-sensitive SECURITY DEFINER/search_path definitions.
        await using var owners = new NpgsqlCommand("""
            SELECT string_agg(p.proname||':'||p.proowner::regrole::text||':'||p.prosecdef::text,',' ORDER BY p.proname)
            FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace
            WHERE n.nspname='maintenance' AND p.proname LIKE 'record_audit_%'
            """, admin);
        var ownership = await owners.ExecuteScalarAsync();
        var evidence = (await store.AuditsAsync()).Select(row => row.Id).Order().ToArray();
        var responsibilities = (await store.ResponsibilitiesAsync()).Select(row => row.Id).Order().ToArray();
        var memberships = await ReadMembershipsAsync(admin);
        await context.GetService<IMigrator>().MigrateAsync(RecordAuditTestStore.MembershipMigration);
        await context.GetService<IMigrator>().MigrateAsync(RecordAuditTestStore.MembershipMigration);
        Assert.Equal(definitions, await FunctionsAsync(admin));
        Assert.Equal(ownership, await owners.ExecuteScalarAsync());
        Assert.Equal(evidence, (await store.AuditsAsync()).Select(row => row.Id).Order());
        Assert.Equal(responsibilities, (await store.ResponsibilitiesAsync()).Select(row => row.Id).Order());
        Assert.Equal(memberships, await ReadMembershipsAsync(admin));
        await AssertExactMembershipsAsync(admin);
        Assert.Equal(9, (await context.Database.GetAppliedMigrationsAsync()).Count());
    }

    private static async Task<NpgsqlConnection> OpenAdminAsync(string target)
    {
        var options = new NpgsqlConnectionStringBuilder(HistoryTestEnvironment.AdminConnectionString)
        {
            Database = new NpgsqlConnectionStringBuilder(target).Database,
            Pooling = false
        };
        var connection = new NpgsqlConnection(options.ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static async Task<string> OperatorBodyAsync()
    {
        var repository = typeof(HistoryTestEnvironment).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RepositoryRoot").Value!;
        var script = (await File.ReadAllTextAsync(Path.Combine(repository, "ops", "postgresql", "prepare-record-audit-role.sql")))
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Contains("\nBEGIN;\n", script, StringComparison.Ordinal);
        Assert.EndsWith("COMMIT;\n", script, StringComparison.Ordinal);
        // Keep the delivered PL/pgSQL body unchanged, but let the outer test transaction control rollback of cluster DDL.
        return script.Replace("\nBEGIN;\n", "\n", StringComparison.Ordinal)[..^"COMMIT;\n".Length]
            .Replace(":'migration_role'", "'mega_tests'", StringComparison.Ordinal)
            .Replace(":'runtime_role'", "'mega_app_runtime'", StringComparison.Ordinal);
    }

    private static string MembershipMigrationSql()
    {
        using var model = new MaintenanceDesignFactory().CreateDbContext([]);
        var assembly = model.GetService<IMigrationsAssembly>();
        var migration = assembly.CreateMigration(assembly.Migrations[RecordAuditTestStore.MembershipMigration], model.Database.ProviderName!);
        return Assert.IsType<SqlOperation>(Assert.Single(migration.UpOperations)).Sql;
    }

    private sealed record MembershipRow(string Role, string Member, bool Admin, bool Inherit, bool Set, string Grantor);

    private static async Task<MembershipRow[]> ReadMembershipsAsync(NpgsqlConnection connection)
    {
        await using var command = new NpgsqlCommand("""
            SELECT r.rolname,u.rolname,m.admin_option,m.inherit_option,m.set_option,g.rolname
            FROM pg_auth_members m JOIN pg_roles r ON r.oid=m.roleid JOIN pg_roles u ON u.oid=m.member
                JOIN pg_roles g ON g.oid=m.grantor
            WHERE r.rolname IN ('mega_record_audit_runtime','mega_record_audit_writer') ORDER BY r.rolname,u.rolname,g.rolname
            """, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<MembershipRow>();
        while (await reader.ReadAsync()) rows.Add(new(reader.GetString(0), reader.GetString(1), reader.GetBoolean(2),
            reader.GetBoolean(3), reader.GetBoolean(4), reader.GetString(5)));
        return rows.ToArray();
    }

    private static async Task AssertExactMembershipsAsync(NpgsqlConnection connection)
    {
        await using var flags = new NpgsqlCommand("""
            SELECT count(*) FROM pg_roles WHERE rolname IN ('mega_record_audit_runtime','mega_record_audit_writer')
                AND NOT rolcanlogin AND NOT rolsuper AND NOT rolcreatedb AND NOT rolcreaterole
                AND NOT rolinherit AND NOT rolreplication AND NOT rolbypassrls
            """, connection);
        Assert.Equal(2L, await flags.ExecuteScalarAsync());
        var rows = await ReadMembershipsAsync(connection);
        Assert.Collection(rows,
            runtime => Assert.Equal(("mega_record_audit_runtime", "mega_app_runtime", false, true, false),
                (runtime.Role, runtime.Member, runtime.Admin, runtime.Inherit, runtime.Set)),
            writer => Assert.Equal(("mega_record_audit_writer", "mega_tests", false, false, true),
                (writer.Role, writer.Member, writer.Admin, writer.Inherit, writer.Set)));
        await using var command = new NpgsqlCommand("""
            WITH RECURSIVE members(oid) AS (
                SELECT member FROM pg_auth_members WHERE roleid='mega_record_audit_runtime'::regrole
                UNION SELECT m.member FROM pg_auth_members m JOIN members p ON m.roleid=p.oid
            ) SELECT r.rolname FROM pg_roles r JOIN members m ON m.oid=r.oid ORDER BY r.rolname
            """, connection);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal("mega_app_runtime", reader.GetString(0));
        Assert.False(await reader.ReadAsync());
    }

    private static async Task<string?> ReadMembershipGraphAsync(NpgsqlConnection connection)
    {
        await using var command = new NpgsqlCommand("""
            SELECT string_agg(format('%s:%s:%s:%s:%s:%s',roleid,member,grantor,admin_option,inherit_option,set_option),
                ',' ORDER BY roleid,member,grantor) FROM pg_auth_members
            """, connection);
        return (string?)await command.ExecuteScalarAsync();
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
