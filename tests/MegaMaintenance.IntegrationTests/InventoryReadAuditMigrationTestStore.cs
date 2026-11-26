using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

internal sealed class InventoryReadAuditMigrationTestStore(AuthorizationLockMigrationTestStore locks) : IAsyncDisposable
{
    internal const string MigrationId = "20261125123000_AddProtectedInventoryReadAudit";
    internal const string AppendOwner = "mega_inventory_read_append_owner";
    internal const string FacadeOwner = "mega_inventory_read_facade_owner";
    internal AuthorityTestStore Authority => locks.Authority;
    internal Guid Account => locks.Account;
    internal Guid Session => locks.Session;
    internal Guid Association => locks.Association;

    internal static async Task<InventoryReadAuditMigrationTestStore> CreateAsync(string validatedConnection, bool migrate = true)
    {
        var store = new InventoryReadAuditMigrationTestStore(await AuthorizationLockMigrationTestStore.CreateAsync(validatedConnection));
        try
        {
            await using (var admin = await store.OpenAdminAsync())
            {
                Assert.Matches("^mega_history_[a-f0-9]{32}_tests$", admin.Database);
                using var names = new NpgsqlCommandBuilder();
                await HistoryTestSupport.ExecuteAsync(admin, "REVOKE TEMPORARY ON DATABASE " + names.QuoteIdentifier(admin.Database) + " FROM PUBLIC");
            }
            if (migrate)
                await store.MigrateAsync();
            return store;
        }
        catch
        {
            await store.DisposeAsync();
            throw;
        }
    }

    internal async Task MigrateAsync()
    {
        await PrepareRoleWindowAsync();
        try
        {
            await ApplyAsync();
        }
        finally
        {
            await CloseRoleWindowAsync();
        }
    }

    internal async Task ApplyAsync()
    {
        await using var scope = Authority.Records.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        await context.Database.OpenConnectionAsync();
        await context.Database.ExecuteSqlRawAsync(AuthorizationLockMigrationTestStore.MigrationTimeouts);
        await context.GetService<IMigrator>().MigrateAsync(MigrationId);
    }

    internal Task<NpgsqlConnection> OpenAdminAsync() => Authority.OpenAdminAsync();
    internal Task<NpgsqlConnection> OpenOwnerAsync() => Authority.OpenAsync();
    internal Task<NpgsqlConnection> OpenRuntimeAsync() => locks.OpenRuntimeAsync();
    internal Task<NpgsqlConnection> OpenReadOwnerAsync() => locks.OpenReadOwnerAsync();

    internal async Task PrepareRoleWindowAsync() => await RunOperatorAsync("prepare-inventory-read-audit-roles.sql");
    internal async Task CloseRoleWindowAsync() => await RunOperatorAsync("close-inventory-read-audit-role-window.sql");

    internal static async Task VerifyAsync(NpgsqlConnection owner, string script = "verify-inventory-read-audit.sql")
    {
        try
        {
            await AuthorizationLockMigrationTestStore.ExecuteOperatorFileAsync(owner, script);
        }
        catch (PostgresException)
        {
            await HistoryTestSupport.ExecuteAsync(owner, "ROLLBACK");
            throw;
        }
    }

    private async Task RunOperatorAsync(string fileName)
    {
        await using var admin = await OpenAdminAsync();
        await AuthorizationLockMigrationTestStore.ExecuteOperatorFileAsync(admin, fileName);
    }

    public ValueTask DisposeAsync() => locks.DisposeAsync();
}
