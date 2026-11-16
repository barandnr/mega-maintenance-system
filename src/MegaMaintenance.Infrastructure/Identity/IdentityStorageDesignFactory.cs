using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;

namespace MegaMaintenance.Infrastructure.Identity;

// Model generation only. This address is never connected to by migrations add/script.
public sealed class IdentityStorageDesignFactory : IDesignTimeDbContextFactory<IdentityStorageContext>
{
    public IdentityStorageContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddIdentityStorage("Host=127.0.0.1;Port=1;Database=identity_design_only;Username=design_only");
        return services.BuildServiceProvider().GetRequiredService<IdentityStorageContext>();
    }
}
