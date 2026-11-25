using System.Reflection;
using System.Text;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

internal sealed class AuthorizationLockMigrationTestStore(AuthorityTestStore authority) : IAsyncDisposable
{
    internal const string MigrationId = "20261123141000_AddAuthorizationLockInfrastructure";
    internal const string MigrationTimeouts = "SET lock_timeout='5s'; SET statement_timeout='30s'";
    internal const string Role = "mega_authorization_read_owner";
    internal const string Guard = "maintenance.c1_reject_authorization_lock_update()";
    internal const string Trigger = "c1_authorization_lock_reject_update";

    internal AuthorityTestStore Authority { get; } = authority;
    internal Guid Account => Authority.Records.Session.User.Id;
    internal Guid Session => Authority.Records.Session.SessionId;
    internal Guid Association { get; private set; }

    internal static async Task<AuthorizationLockMigrationTestStore> CreateAsync(
        string validatedConnection, bool migrate = true, bool seedScope = true, bool prepareRole = true)
    {
        var store = new AuthorizationLockMigrationTestStore(
            await AuthorityTestStore.CreateAsync(validatedConnection, identityFirst: true));
        try
        {
            await store.MarkFixtureAndPrepareMissingRoleAsync(prepareRole);
            if (seedScope)
            {
                await using var writer = await store.Authority.OpenAsync();
                await using var seed = await writer.BeginTransactionAsync();
                await store.Authority.BeginWriterAsync(writer);
                await AuthorityTestStore.MembershipAsync(writer, store.Account, store.Authority.OrganizationId);
                store.Association = await store.Authority.AssociationAsync(writer);
                await seed.CommitAsync();
            }

            if (migrate) await store.MigrateAsync();
            return store;
        }
        catch
        {
            await store.DisposeAsync();
            throw;
        }
    }

    private async Task MarkFixtureAndPrepareMissingRoleAsync(bool prepareRole)
    {
        // HistoryTestEnvironment validates the opt-in, administrator, loopback client target and PG major.
        await using var admin = await Authority.OpenAdminAsync();
        Assert.Matches("^mega_history_[a-f0-9]{32}_tests$", admin.Database);
        using var identifiers = new NpgsqlCommandBuilder();
        await HistoryTestSupport.ExecuteAsync(admin, $"""
            COMMENT ON DATABASE {identifiers.QuoteIdentifier(admin.Database)} IS 'mega-c1-c2a-isolated-pg18-fixture'
            """);
        if (prepareRole && await ProtectedAuthorizationLockSpikeStore.ReadAsync(admin,
                "SELECT EXISTS (SELECT 1 FROM pg_roles WHERE rolname=$1)", Role) is false)
            await ExecuteOperatorFileAsync(admin, "prepare-authorization-lock-role.sql");
    }

    internal async Task PrepareRoleAsync()
    {
        await using var admin = await Authority.OpenAdminAsync();
        await ExecuteOperatorFileAsync(admin, "prepare-authorization-lock-role.sql");
    }

    internal async Task MigrateAsync()
    {
        await using var scope = Authority.Records.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        await context.Database.OpenConnectionAsync();
        await context.Database.ExecuteSqlRawAsync(MigrationTimeouts);
        await context.GetService<IMigrator>().MigrateAsync(MigrationId);
    }

    internal Task<NpgsqlConnection> OpenRuntimeAsync() => Authority.Records.OpenApiRuntimeAsync();

    internal async Task<NpgsqlConnection> OpenReadOwnerAsync()
    {
        var connection = await Authority.OpenAdminAsync();
        try
        {
            // This also changes session_user, so privilege and SET ROLE checks use the restricted identity.
            await HistoryTestSupport.ExecuteAsync(connection, "SET SESSION AUTHORIZATION " + Role);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    internal static async Task ExecuteOperatorFileAsync(NpgsqlConnection connection, string fileName)
    {
        var repository = typeof(AuthorizationLockMigrationTestStore).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RepositoryRoot").Value!;
        var directory = Path.Combine(repository, "ops", "postgresql");
        var sql = new StringBuilder();
        // The integration host runs the actual operator transaction through Npgsql.
        foreach (var line in await File.ReadAllLinesAsync(Path.Combine(directory, fileName)))
        {
            if (line.StartsWith("\\ir ", StringComparison.Ordinal))
                sql.AppendLine(await File.ReadAllTextAsync(Path.Combine(directory, line[4..])));
            else if (!string.Equals(line, "\\set ON_ERROR_STOP on", StringComparison.Ordinal))
                sql.AppendLine(line);
        }
        await HistoryTestSupport.ExecuteAsync(connection, sql.ToString());
    }

    public ValueTask DisposeAsync() => Authority.DisposeAsync();
}
