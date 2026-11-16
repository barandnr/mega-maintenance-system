using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MegaMaintenance.Infrastructure.Persistence;

public sealed class MaintenanceDesignFactory : IDesignTimeDbContextFactory<MaintenanceContext>
{
    public MaintenanceContext CreateDbContext(string[] args)
    {
        // Model/script generation only; never connected to by migrations add/script.
        var options = new DbContextOptionsBuilder<MaintenanceContext>().UseNpgsql(
            "Host=127.0.0.1;Port=1;Database=maintenance_design_only;Username=design_only",
            postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "maintenance")).Options;
        return new MaintenanceContext(options);
    }
}
