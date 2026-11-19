using MegaMaintenance.Application.Records;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MegaMaintenance.Infrastructure.Persistence;

public static class MaintenanceRegistration
{
    public static IServiceCollection AddMaintenanceStorage(this IServiceCollection services, Func<IServiceProvider, string?> connectionString)
    {
        services.AddDbContext<MaintenanceContext>((provider, options) => options.UseNpgsql(connectionString(provider),
            postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "maintenance")));
        services.TryAddScoped<IRecordActorContext, UnavailableRecordActorContext>();
        services.AddScoped<RecordAuditTransaction>();
        return services;
    }
}
