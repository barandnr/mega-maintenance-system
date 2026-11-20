using System.Collections.Immutable;
using MegaMaintenance.Domain.Authorization;

namespace MegaMaintenance.Application.Authorization;

// Server-only locator assertions, never authority, membership or relationship evidence.
public sealed record ResourceResolutionRequest(AuthorizationTarget Target, Guid? ExpectedTerminalId = null, Guid? ExpectedAssetId = null);

public interface IResourceResolver
{
    Task<ResourceResolution> ResolveAsync(ResourceResolutionRequest request, CancellationToken cancellationToken = default);
}

// Internal application data contracts, NOT customer projections/transport DTOs.
// In particular, no future closure, installation sequence, actor or effective time is exposed here.
public sealed record OpeningLocationNode(ResourceReference.LocationRevision Reference, string DisplayName, Guid? ParentId);
public sealed record PinnedPositionRevision(ResourceReference.PositionRevision Reference, string DisplayName, string? TagNumber);

public abstract record ResolvedRecordContext
{
    private ResolvedRecordContext() { }
    public sealed record InstallationOpening(Guid InstallationId, Guid AssetId, Guid LocationId, long OpenedTreeVersion,
        ImmutableArray<OpeningLocationNode> LocationPath, PinnedPositionRevision? Position) : ResolvedRecordContext;
    public sealed record LocationRevision(ResourceReference.LocationRevision Reference, string DisplayName, Guid? ParentId,
        long TreeVersion) : ResolvedRecordContext;
    public sealed record PositionRevision(PinnedPositionRevision Revision) : ResolvedRecordContext;
}
