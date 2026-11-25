using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MegaMaintenance.IntegrationTests;

public sealed class InventoryReadAuditMigrationRegistrationTests
{
    [Fact]
    public void AuditMigrationFollowsAuthorizationLocksInMaintenanceHistory()
    {
        using var context = new MaintenanceDesignFactory().CreateDbContext([]);
        var migrations = context.GetService<IMigrationsAssembly>().Migrations.Keys.ToArray();
        Assert.Equal("20261125123000_AddProtectedInventoryReadAudit", migrations[^1]);
        Assert.Equal(AuthorizationLockMigrationTestStore.MigrationId, migrations[^2]);
        Assert.False(context.Database.HasPendingModelChanges());
    }
}
