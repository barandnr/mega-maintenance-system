using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Infrastructure.Authorization;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MegaMaintenance.UnitTests;

public sealed class ResourceResolutionContractTests
{
    [Theory]
    [InlineData("request")]
    [InlineData("target")]
    [InlineData("reference")]
    [InlineData("empty-id")]
    [InlineData("revision-current")]
    [InlineData("incomplete-revision")]
    [InlineData("collection")]
    [InlineData("parent-create")]
    [InlineData("empty-terminal")]
    [InlineData("empty-asset")]
    public async Task InvalidTargetsRejectWithoutAConfiguredDatabase(string invalid)
    {
        await using var context = new MaintenanceContext(new DbContextOptionsBuilder<MaintenanceContext>().Options);
        var request = new ResourceResolutionRequest(new AuthorizationTarget.Current(new ResourceReference.Terminal(Guid.NewGuid())));
        request = invalid switch
        {
            "request" => null!,
            "target" => request with { Target = null! },
            "reference" => request with { Target = new AuthorizationTarget.Current(null!) },
            "empty-id" => request with { Target = new AuthorizationTarget.Current(new ResourceReference.Terminal(Guid.Empty)) },
            "revision-current" => request with { Target = new AuthorizationTarget.Current(new ResourceReference.PositionRevision(Guid.NewGuid(), Guid.NewGuid(), 1)) },
            "incomplete-revision" => request with { Target = new AuthorizationTarget.HistoricalSnapshot(new ResourceReference.LocationRevision(Guid.Empty, Guid.NewGuid(), 1), DateTimeOffset.UtcNow) },
            "collection" => request with { Target = new AuthorizationTarget.CollectionTarget(AuthorityResourceKind.PhysicalAsset) },
            "parent-create" => request with { Target = new AuthorizationTarget.ParentCreate(new ResourceReference.Terminal(Guid.NewGuid())) },
            "empty-terminal" => request with { ExpectedTerminalId = Guid.Empty },
            _ => request with { ExpectedAssetId = Guid.Empty }
        };
        Assert.IsType<ResourceResolution.ContextMismatch>(await new PostgresResourceResolver(context).ResolveAsync(request));
    }

    [Fact]
    public async Task MissingDatabaseDependencyIsUnavailableAndCancellationPropagates()
    {
        await using var context = new MaintenanceContext(new DbContextOptionsBuilder<MaintenanceContext>().Options);
        var resolver = new PostgresResourceResolver(context);
        var request = new ResourceResolutionRequest(new AuthorizationTarget.Current(new ResourceReference.Terminal(Guid.NewGuid())));
        var result = await resolver.ResolveAsync(request);
        Assert.IsType<ResourceResolution.Unavailable>(result);
        Assert.DoesNotContain("provider", result.ToString(), StringComparison.OrdinalIgnoreCase);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => resolver.ResolveAsync(request, cancellation.Token));
    }
}
