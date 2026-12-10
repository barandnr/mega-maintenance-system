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
        var auditIndex = Array.IndexOf(migrations, InventoryReadAuditMigrationTestStore.MigrationId);
        Assert.Equal(migrations.Length - 2, auditIndex);
        Assert.Equal(EquipmentRegistrationCommandLedgerMigrationTests.MigrationId(context), migrations[^1]);
        Assert.Equal(AuthorizationLockMigrationTestStore.MigrationId, migrations[auditIndex - 1]);
        Assert.False(context.Database.HasPendingModelChanges());
    }
}
