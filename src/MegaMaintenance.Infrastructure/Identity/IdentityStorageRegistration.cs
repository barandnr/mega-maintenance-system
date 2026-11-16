using MegaMaintenance.Application.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MegaMaintenance.Infrastructure.Identity;

public static class IdentityStorageRegistration
{
    public static IServiceCollection AddIdentityStorage(this IServiceCollection services, string? connectionString)
    {
        services.AddDbContext<IdentityStorageContext>(options => options.UseNpgsql(connectionString));
        services.AddIdentityCore<StoredUser>(options => options.Stores.SchemaVersion = IdentitySchemaVersions.Version2)
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<IdentityStorageContext>();
        services.AddScoped<IAccountStorage, IdentityAccountStorage>();
        return services;
    }
}
