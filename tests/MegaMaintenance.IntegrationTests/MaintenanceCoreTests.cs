using System.Net;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Domain.Identity;
using MegaMaintenance.Domain.Organizations;
using MegaMaintenance.Domain.Terminals;
using MegaMaintenance.Infrastructure.Identity;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class MaintenanceCoreTests(IdentityDatabaseFixture database)
{
    private static readonly string[] IdentityMigrations = ["20261116055710_InitialIdentityStorage", "20261116074553_AddUserSessions"];
    private static readonly string[] MaintenanceColumns = ["CreatedAtUtc", "DisplayName", "Id"];
    private static readonly string[] ExpandedMaintenanceTables =
    [
        "AccountOrganizationMemberships", "AccountPermissionGrants", "AccountTerminalGrants", "AssetInstallations", "AuditEvents",
        "EquipmentRegistrationCommands", "FunctionalPositionRevisions", "FunctionalPositions", "InventoryReadAuditDetails", "LocationChangeSets", "LocationRevisions", "Locations",
        "Organizations", "OrganizationTerminalAssociations", "PhysicalAssets", "RecordResponsibilities", "TerminalLocationHistoryHeads", "Terminals"
    ];
    private static readonly string[] MaintenanceMigrations = ["20261116115544_InitialMaintenanceCore", "20261116132335_AddTerminalLocations", "20261117053448_AddLocationHistory", "20261117072527_AddPhysicalAssetIdentity", "20261117084707_AddFunctionalPositionRevisions", InstallationTestStore.Migration];
    private static readonly string[] MaintenanceMigrationsAfterInstallation =
    [
        RecordAuditTestStore.Migration, RecordAuditTestStore.RuntimeMigration, RecordAuditTestStore.MembershipMigration,
        AuthorityTestStore.Migration, AuthorizationLockMigrationTestStore.MigrationId, InventoryReadAuditMigrationTestStore.MigrationId
    ];

    public static IEnumerable<object[]> BlankNames()
    {
        foreach (var terminal in new[] { false, true })
        {
            yield return [terminal, ""];
            foreach (var character in Enumerable.Range(0, char.MaxValue + 1).Select(value => (char)value).Where(char.IsWhiteSpace))
                yield return [terminal, new string(character, 3)];
            yield return [terminal, " \t\r\n\u0085\u00A0\u1680\u2003\u2028\u202F\u205F\u3000"];
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothMigrationOrdersKeepIndependentHistoriesAndNeverMigrateAtStartup(bool maintenanceFirst)
    {
        // Separate empty databases prove both orders without dropping tables or modifying existing data.
        var connectionString = await CreateIsolatedDatabase();
        await using var factory = new AuthApiFactory(connectionString, bootstrap: true);
        await using var api = new AuthApiFactory(connectionString);
        using var client = api.CreateClient();
        using var health = await client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Empty(await QueryStrings(connectionString,
            "SELECT schemaname || '.' || tablename FROM pg_tables WHERE schemaname IN ('public', 'maintenance')"));
        await using var scope = factory.Services.CreateAsyncScope();
        var maintenance = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        var identity = scope.ServiceProvider.GetRequiredService<IdentityStorageContext>();
        var first = maintenanceFirst ? (DbContext)maintenance : identity;
        var second = maintenanceFirst ? (DbContext)identity : maintenance;
        await MigrateLegacyAsync(first);
        var before = await SchemaDefinition(connectionString, maintenanceFirst ? "maintenance" : "public");
        await MigrateLegacyAsync(second);
        Assert.Equal(before, await SchemaDefinition(connectionString, maintenanceFirst ? "maintenance" : "public"));
        Assert.Equal(IdentityMigrations, await identity.Database.GetAppliedMigrationsAsync());
        Assert.Equal(MaintenanceMigrations, await maintenance.Database.GetAppliedMigrationsAsync());
        Assert.False(identity.Database.HasPendingModelChanges());
        Assert.False(maintenance.Database.HasPendingModelChanges());
        Assert.Empty(await identity.Database.GetPendingMigrationsAsync());
        Assert.Equal(MaintenanceMigrationsAfterInstallation.Append(EquipmentRegistrationCommandLedgerMigrationTests.MigrationId(maintenance)),
            await maintenance.Database.GetPendingMigrationsAsync());

        var tables = await QueryStrings(connectionString,
            "SELECT schemaname || '.' || tablename FROM pg_tables WHERE schemaname IN ('public', 'maintenance') ORDER BY 1");
        Assert.Equal([
            "maintenance.AssetInstallations", "maintenance.FunctionalPositionRevisions", "maintenance.FunctionalPositions",
            "maintenance.LocationChangeSets", "maintenance.LocationRevisions", "maintenance.Locations",
            "maintenance.Organizations", "maintenance.PhysicalAssets", "maintenance.TerminalLocationHistoryHeads", "maintenance.Terminals", "maintenance.__EFMigrationsHistory",
            "public.AspNetRoleClaims", "public.AspNetRoles", "public.AspNetUserClaims", "public.AspNetUserLogins",
            "public.AspNetUserRoles", "public.AspNetUserTokens", "public.AspNetUsers", "public.UserSessions", "public.__EFMigrationsHistory"
        ], tables.Order(StringComparer.Ordinal));
        Assert.Empty(await QueryStrings(connectionString,
            "SELECT conname FROM pg_constraint c JOIN pg_namespace n ON n.oid = c.connamespace JOIN pg_class t ON t.oid = c.conrelid WHERE n.nspname = 'maintenance' AND t.relname IN ('Organizations', 'Terminals') AND c.contype IN ('f', 'u')"));

        var id = Guid.NewGuid();
        maintenance.Organizations.Add(Organization.Create(id, "Synthetic migration-order organization", TimeProvider.System));
        maintenance.Terminals.Add(Terminal.Create(id, "Synthetic migration-order terminal", TimeProvider.System));
        await maintenance.SaveChangesAsync();
        var maintenanceHistory = (await maintenance.Database.GetAppliedMigrationsAsync()).ToArray();
        await RecordAuditTestStore.ThroughB26Async(maintenance);
        await identity.Database.MigrateAsync();
        Assert.Equal(maintenanceHistory, await maintenance.Database.GetAppliedMigrationsAsync());
        Assert.Equal(IdentityMigrations, await identity.Database.GetAppliedMigrationsAsync());
        Assert.Equal(1, await maintenance.Organizations.CountAsync());
        Assert.Equal(1, await maintenance.Terminals.CountAsync());

        // Run the generated idempotent SQL twice as well as MigrateAsync twice.
        var script = maintenance.GetService<IMigrator>().GenerateScript(toMigration: InstallationTestStore.Migration, options: MigrationsSqlGenerationOptions.Idempotent);
        Assert.DoesNotContain("AspNet", script, StringComparison.Ordinal);
        Assert.DoesNotContain("UserSessions", script, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP ", script, StringComparison.OrdinalIgnoreCase);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(script, connection);
        await command.ExecuteNonQueryAsync();
        await command.ExecuteNonQueryAsync();
        Assert.Equal(1, await maintenance.Organizations.CountAsync());
        Assert.Equal(1, await maintenance.Terminals.CountAsync());
        Assert.Equal(maintenanceHistory, await maintenance.Database.GetAppliedMigrationsAsync());
    }

    [Fact]
    public async Task LocationUpgradePreservesExistingCoreDataIdentitySchemaAndMigrationHistory()
    {
        var connectionString = await CreateIsolatedDatabase();
        await using var factory = new AuthApiFactory(connectionString, bootstrap: true);
        await using var scope = factory.Services.CreateAsyncScope();
        var maintenance = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        var identity = scope.ServiceProvider.GetRequiredService<IdentityStorageContext>();
        await identity.Database.MigrateAsync();
        await maintenance.GetService<IMigrator>().MigrateAsync(MaintenanceMigrations[0]);
        var organization = Organization.Create(Guid.NewGuid(), "Synthetic existing organization", new FixedClock());
        var terminal = Terminal.Create(Guid.NewGuid(), "Synthetic existing terminal", new FixedClock());
        maintenance.AddRange(organization, terminal);
        await maintenance.SaveChangesAsync();
        var user = await SessionTestAccounts.CreateAsync(factory.Services);
        var identitySchema = await SchemaDefinition(connectionString, "public");
        var identityHistory = await QueryStrings(connectionString,
            """SELECT "MigrationId" || ':' || "ProductVersion" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId" """);
        var coreHistory = Assert.Single(await QueryStrings(connectionString,
            """SELECT "MigrationId" || ':' || "ProductVersion" FROM maintenance."__EFMigrationsHistory" """));

        await RecordAuditTestStore.ThroughB26Async(maintenance);
        maintenance.ChangeTracker.Clear();
        var readOrganization = await maintenance.Organizations.SingleAsync();
        var readTerminal = await maintenance.Terminals.SingleAsync();
        Assert.Equal(organization.Id, readOrganization.Id);
        Assert.Equal(organization.DisplayName, readOrganization.DisplayName);
        Assert.Equal(organization.CreatedAtUtc, readOrganization.CreatedAtUtc);
        Assert.Equal(terminal.Id, readTerminal.Id);
        Assert.Equal(terminal.DisplayName, readTerminal.DisplayName);
        Assert.Equal(terminal.CreatedAtUtc, readTerminal.CreatedAtUtc);
        Assert.Empty(await maintenance.Locations.ToArrayAsync());
        Assert.Equal(user.Id, (await identity.Users.SingleAsync()).Id);
        Assert.Equal(identitySchema, await SchemaDefinition(connectionString, "public"));
        Assert.Equal(identityHistory, await QueryStrings(connectionString,
            """SELECT "MigrationId" || ':' || "ProductVersion" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId" """));
        Assert.Contains(coreHistory, await QueryStrings(connectionString,
            """SELECT "MigrationId" || ':' || "ProductVersion" FROM maintenance."__EFMigrationsHistory" """));
        Assert.Equal(MaintenanceMigrations, await maintenance.Database.GetAppliedMigrationsAsync());
    }

    [Fact]
    public void ExpandedModelPreservesBothCoreEntitiesAndTheOriginalTwoTableMigration()
    {
        using var context = new MaintenanceDesignFactory().CreateDbContext([]);
        Assert.Equal("maintenance", context.Model.GetDefaultSchema());
        Assert.Equal(ExpandedMaintenanceTables.Order(StringComparer.Ordinal),
            context.Model.GetEntityTypes().Select(entity => entity.GetTableName()!).Order(StringComparer.Ordinal));
        Assert.All(context.Model.GetEntityTypes().Where(entity => entity.GetTableName() is "Organizations" or "Terminals"), entity =>
        {
            Assert.Empty(entity.GetForeignKeys());
            Assert.Empty(entity.GetIndexes());
            Assert.Equal(MaintenanceColumns, entity.GetProperties().Select(property => property.Name).Order());
            Assert.All(entity.GetProperties(), property => Assert.False(property.IsNullable));
            Assert.Null(entity.FindProperty("DisplayName")!.GetMaxLength());
            Assert.Equal("text", entity.FindProperty("DisplayName")!.GetColumnType());
            Assert.Equal("timestamp with time zone", entity.FindProperty("CreatedAtUtc")!.GetColumnType());
        });
        var migrations = context.GetService<IMigrationsAssembly>();
        Assert.Equal(MaintenanceMigrations.Concat(MaintenanceMigrationsAfterInstallation)
            .Append(EquipmentRegistrationCommandLedgerMigrationTests.MigrationId(context)), migrations.Migrations.Keys);
        var migration = migrations.CreateMigration(migrations.Migrations[MaintenanceMigrations[0]], context.Database.ProviderName!);
        Assert.Equal("maintenance", Assert.Single(migration.UpOperations.OfType<EnsureSchemaOperation>()).Name);
        Assert.Equal(3, migration.UpOperations.Count);
        Assert.All(migration.UpOperations.OfType<CreateTableOperation>(), table =>
        {
            Assert.Equal("maintenance", table.Schema);
            Assert.Equal(MaintenanceColumns, table.Columns.Select(column => column.Name).Order());
            Assert.Empty(table.ForeignKeys);
            Assert.Equal(2, table.CheckConstraints.Count);
            Assert.NotNull(table.PrimaryKey);
        });
        var script = context.GetService<IMigrator>().GenerateScript(toMigration: MaintenanceMigrations[0]);
        Assert.Contains("maintenance.\"__EFMigrationsHistory\"", script, StringComparison.Ordinal);
        Assert.DoesNotContain("INSERT INTO maintenance.\"Organizations\"", script, StringComparison.Ordinal);
        Assert.DoesNotContain("INSERT INTO maintenance.\"Terminals\"", script, StringComparison.Ordinal);
        Assert.Throws<NotSupportedException>(() => context.GetService<IMigrator>().GenerateScript(
            fromMigration: MaintenanceMigrations[0], toMigration: "0"));
    }

    [Theory]
    [InlineData("Sentetik Kuruluş İıŞşĞğ")]
    [InlineData(" \u00A0Örnek 日本語 🔧\u3000 ")]
    [InlineData("e\u0301")]
    [InlineData("\u200B")]
    public async Task DuplicateUnicodeNamesAndIndependentIdsRoundTripWithoutCreatingAccountsOrPermissions(string name)
    {
        await using var factory = new AuthApiFactory(database.ConnectionString, bootstrap: true);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        await RecordAuditTestStore.ThroughB26Async(context);
        var identity = scope.ServiceProvider.GetRequiredService<IdentityStorageContext>();
        var accounts = await identity.Users.CountAsync();
        var assignments = await identity.UserRoles.CountAsync();
        var roles = await identity.Roles.CountAsync();
        var sessions = await identity.UserSessions.CountAsync();
        var time = new FixedClock();
        var first = Organization.Create(Guid.NewGuid(), name, time);
        var second = Organization.Create(Guid.NewGuid(), name, time);
        var terminal = Terminal.Create(first.Id, name, time);
        var otherTerminal = Terminal.Create(second.Id, name, time);
        context.AddRange(first, second, terminal, otherTerminal);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        var read = await context.Organizations.SingleAsync(entity => entity.Id == first.Id);
        var readTerminal = await context.Terminals.SingleAsync(entity => entity.Id == terminal.Id);
        Assert.Equal(name, read.DisplayName);
        Assert.Equal(name, readTerminal.DisplayName);
        Assert.Equal(first.CreatedAtUtc, read.CreatedAtUtc);
        Assert.Equal(terminal.CreatedAtUtc, readTerminal.CreatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, read.CreatedAtUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, readTerminal.CreatedAtUtc.Kind);
        Assert.True(await context.Organizations.AnyAsync(entity => entity.Id == second.Id && entity.DisplayName == name));
        Assert.True(await context.Terminals.AnyAsync(entity => entity.Id == otherTerminal.Id && entity.DisplayName == name));
        Assert.Equal(accounts, await identity.Users.CountAsync());
        Assert.Equal(assignments, await identity.UserRoles.CountAsync());
        Assert.Equal(roles, await identity.Roles.CountAsync());
        Assert.Equal(sessions, await identity.UserSessions.CountAsync());
        Assert.Null(await scope.ServiceProvider.GetRequiredService<IOperationCatalog>().FindAsync(new("synthetic.registry.read")));
        Assert.Null(await scope.ServiceProvider.GetRequiredService<IAuthorizationEvidenceReader>().ReadAsync(Guid.NewGuid(), first.Id));
        var decision = await scope.ServiceProvider.GetRequiredService<IOperationAuthorizer>().AuthorizeAsync(new(
            new(Guid.NewGuid(), AccountKind.MegaPersonnel, true, true), new("synthetic.registry.read"), first.Id));
        Assert.False(decision.IsAllowed);
    }

    [Fact]
    public async Task NamesHaveNoImplicitMaximumLength()
    {
        var name = new string('Ş', 10000);
        await using var factory = new AuthApiFactory(database.ConnectionString, bootstrap: true);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        await RecordAuditTestStore.ThroughB26Async(context);
        var organization = Organization.Create(Guid.NewGuid(), name, TimeProvider.System);
        var terminal = Terminal.Create(Guid.NewGuid(), name, TimeProvider.System);
        context.AddRange(organization, terminal);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        Assert.Equal(name, (await context.Organizations.SingleAsync(entity => entity.Id == organization.Id)).DisplayName);
        Assert.Equal(name, (await context.Terminals.SingleAsync(entity => entity.Id == terminal.Id)).DisplayName);
    }

    [Theory]
    [MemberData(nameof(BlankNames))]
    public async Task DatabaseRejectsEveryDotNetWhitespaceNameWithoutDomainValidation(bool terminal, string name)
    {
        var error = await Assert.ThrowsAsync<PostgresException>(() => InsertDirectly(terminal, Guid.NewGuid(), name, DateTime.UtcNow));
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Equal("CK_" + (terminal ? "Terminals" : "Organizations") + "_DisplayName", error.ConstraintName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DatabaseRejectsReusingAnIdentityWithinTheSameTable(bool terminal)
    {
        var id = Guid.NewGuid();
        await InsertDirectly(terminal, id, "Synthetic first identity", DateTime.UtcNow);
        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            InsertDirectly(terminal, id, "Synthetic different name", DateTime.UtcNow));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);
        Assert.Equal("PK_" + (terminal ? "Terminals" : "Organizations"), error.ConstraintName);
    }

    [Theory]
    [InlineData(false, "empty-id")]
    [InlineData(true, "empty-id")]
    [InlineData(false, "null-id")]
    [InlineData(true, "null-id")]
    [InlineData(false, "null-name")]
    [InlineData(true, "null-name")]
    [InlineData(false, "null-time")]
    [InlineData(true, "null-time")]
    public async Task DatabaseRejectsInvalidIdentitiesAndNullRequiredValues(bool terminal, string invalid)
    {
        var error = await Assert.ThrowsAsync<PostgresException>(() => InsertDirectly(terminal,
            invalid == "empty-id" ? Guid.Empty : invalid == "null-id" ? DBNull.Value : Guid.NewGuid(),
            invalid == "null-name" ? DBNull.Value : "Synthetic direct SQL",
            invalid == "null-time" ? DBNull.Value : DateTime.UtcNow));
        Assert.Equal(invalid == "empty-id" ? PostgresErrorCodes.CheckViolation : PostgresErrorCodes.NotNullViolation, error.SqlState);
        if (invalid == "empty-id")
            Assert.Equal("CK_" + (terminal ? "Terminals" : "Organizations") + "_Id", error.ConstraintName);
    }

    private async Task InsertDirectly(bool terminal, object id, object name, object createdAt)
    {
        await using var factory = new AuthApiFactory(database.ConnectionString, bootstrap: true);
        await using var scope = factory.Services.CreateAsyncScope();
        await RecordAuditTestStore.ThroughB26Async(scope.ServiceProvider.GetRequiredService<MaintenanceContext>());
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        var table = terminal ? "Terminals" : "Organizations";
        await using var command = new NpgsqlCommand(
            $"INSERT INTO maintenance.\"{table}\" (\"Id\", \"DisplayName\", \"CreatedAtUtc\") VALUES (@id, @name, @created)", connection);
        command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, id);
        command.Parameters.AddWithValue("name", NpgsqlDbType.Text, name);
        command.Parameters.AddWithValue("created", NpgsqlDbType.TimestampTz, createdAt);
        await command.ExecuteNonQueryAsync();
    }

    // B2.1-B2.6 historical compatibility boundary; B2.7 Identity-first behavior has separate latest-schema tests.
    private static Task MigrateLegacyAsync(DbContext context) => context is MaintenanceContext maintenance
        ? RecordAuditTestStore.ThroughB26Async(maintenance) : context.Database.MigrateAsync();

    private async Task<string> CreateIsolatedDatabase()
    {
        // IdentityDatabaseFixture has already validated the explicit loopback *_tests connection and PostgreSQL 18.
        var name = "mega_maintenance_" + Guid.NewGuid().ToString("N") + "_tests";
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        using var identifiers = new NpgsqlCommandBuilder();
        await using var command = new NpgsqlCommand("CREATE DATABASE " + identifiers.QuoteIdentifier(name), connection);
        await command.ExecuteNonQueryAsync();
        return new NpgsqlConnectionStringBuilder(database.ConnectionString) { Database = name }.ConnectionString;
        // Intentionally no DROP DATABASE or destructive cleanup; local synthetic databases are retained.
    }

    private static Task<string[]> SchemaDefinition(string connectionString, string schema) => QueryStrings(connectionString,
        """
        SELECT table_name || ':' || column_name || ':' || data_type || ':' || is_nullable
        FROM information_schema.columns WHERE table_schema = @schema
        UNION ALL
        SELECT c.relname || ':' || co.conname || ':' || pg_get_constraintdef(co.oid)
        FROM pg_constraint co JOIN pg_class c ON co.conrelid = c.oid JOIN pg_namespace n ON c.relnamespace = n.oid
        WHERE n.nspname = @schema
        UNION ALL
        SELECT tablename || ':' || indexname || ':' || indexdef FROM pg_indexes WHERE schemaname = @schema
        ORDER BY 1
        """, schema);

    private static async Task<string[]> QueryStrings(string connectionString, string sql, string? schema = null)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        if (schema is not null) command.Parameters.AddWithValue("schema", schema);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync()) rows.Add(reader.GetString(0));
        return [.. rows];
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() =>
            new DateTimeOffset(2026, 11, 16, 12, 0, 0, TimeSpan.FromHours(3)).AddTicks(123457);
    }
}
