using MegaMaintenance.Application.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MegaMaintenance.Infrastructure.Authorization;

public static class ClosedAuthorizationRegistration
{
    public static IServiceCollection AddClosedOperationAuthorization(this IServiceCollection services)
    {
        services.AddSingleton<IOperationCatalog, EmptyOperationCatalog>();
        services.AddScoped<IAuthorizationEvidenceReader, UnavailableAuthorizationEvidenceReader>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IOperationAuthorizer, OperationAuthorizer>();
        return services;
    }
}

// No configuration/environment switch, database store, seed or production positive catalog exists in B1.1.
internal sealed class EmptyOperationCatalog : IOperationCatalog
{
    public Task<OperationDefinition?> FindAsync(OperationKey operation, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<OperationDefinition?>(null);
    }
}
internal sealed class UnavailableAuthorizationEvidenceReader : IAuthorizationEvidenceReader
{
    public Task<AuthorizationEvidence?> ReadAsync(Guid userId, Guid resourceId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<AuthorizationEvidence?>(null);
    }
}
