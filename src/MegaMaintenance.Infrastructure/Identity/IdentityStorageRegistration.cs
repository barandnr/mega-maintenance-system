using MegaMaintenance.Application.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MegaMaintenance.Infrastructure.Identity;

public static class IdentityStorageRegistration
{
    public static IServiceCollection AddIdentityStorage(this IServiceCollection services, string? connectionString)
        => services.AddIdentityStorage(_ => connectionString);

    public static IServiceCollection AddIdentityStorage(this IServiceCollection services, Func<IServiceProvider, string?> connectionString)
    {
        services.AddDbContext<IdentityStorageContext>((provider, options) => options.UseNpgsql(connectionString(provider)));
        services.AddIdentityCore<StoredUser>(options =>
        {
            options.Stores.SchemaVersion = IdentitySchemaVersions.Version2;
            options.Lockout.AllowedForNewUsers = true;
            options.Lockout.MaxFailedAccessAttempts = SessionPolicy.FailedAttemptLimit;
            options.Lockout.DefaultLockoutTimeSpan = SessionPolicy.LockoutDuration;
        })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<IdentityStorageContext>();
        services.AddScoped<IAccountStorage, IdentityAccountStorage>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<UnknownAccountPassword>();
        services.AddScoped<IAuthenticationSessions, IdentityAuthenticationSessions>();
        return services;
    }
}
