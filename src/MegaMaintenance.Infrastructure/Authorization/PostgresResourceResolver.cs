using System.Data;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Domain.Assets;
using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MegaMaintenance.Infrastructure.Authorization;

// Deliberately NOT registered in production. No account, grant, permission or Allow is produced.
public sealed class PostgresResourceResolver(MaintenanceContext context) : IResourceResolver
{
    public async Task<ResourceResolution> ResolveAsync(ResourceResolutionRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request is null || request.ExpectedTerminalId == Guid.Empty || request.ExpectedAssetId == Guid.Empty
            || ReferenceFor(request.Target) is not { IsValid: true } reference
            || (request.Target is AuthorizationTarget.Current && reference is ResourceReference.LocationRevision or ResourceReference.PositionRevision))
            return new ResourceResolution.ContextMismatch();
        try
        {
            var result = await ResolveSnapshotAsync(request, reference, cancellationToken);
            // Includes early results, commit and async disposal: a completed dependency may cancel
            // the caller token without throwing. Never translate that cancellation into a result.
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // No raw exception, query, connection string or locator data is logged/returned.
            return new ResourceResolution.Unavailable();
        }
    }

    private async Task<ResourceResolution> ResolveSnapshotAsync(ResourceResolutionRequest request, ResourceReference reference, CancellationToken ct)
    {
        // This local read snapshot cannot join/commit an application operation UOW. C1-C must explicitly
        // design locked, transaction-bound re-resolution; a result returned here is only a locator.
        if (context.Database.CurrentTransaction is not null) return new ResourceResolution.Unavailable();
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await context.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", ct);
        var observed = await context.Database.SqlQueryRaw<DateTime>("SELECT clock_timestamp() AS \"Value\"").SingleAsync(ct);
        if (request.Target is AuthorizationTarget.HistoricalSnapshot snapshot && snapshot.AsOfUtc.UtcDateTime > observed)
            return new ResourceResolution.ContextMismatch();
        var result = await ResolveReferenceAsync(request.Target, reference, ct);
        if (result is ResourceResolution.Found found)
        {
            var asset = found.Resource.RecordContext is ResolvedRecordContext.InstallationOpening installation ? installation.AssetId
                : reference is ResourceReference.PhysicalAsset physical ? physical.AssetId : (Guid?)null;
            if ((request.ExpectedTerminalId is { } expectedTerminal && expectedTerminal != found.Resource.TerminalId)
                || (request.ExpectedAssetId is { } expectedAsset && expectedAsset != asset))
                return new ResourceResolution.ContextMismatch();
            result = new ResourceResolution.Found(found.Resource with { ObservedAtUtc = new DateTimeOffset(observed) });
        }
        ct.ThrowIfCancellationRequested();
        await transaction.CommitAsync(ct);
        return result;
    }

    private async Task<ResourceResolution> ResolveReferenceAsync(AuthorizationTarget target, ResourceReference reference, CancellationToken ct)
    {
        var asOf = target is AuthorizationTarget.HistoricalSnapshot snapshot ? snapshot.AsOfUtc.UtcDateTime : (DateTime?)null;
        switch (reference)
        {
            case ResourceReference.Terminal terminal:
                return await TerminalExistsAsync(terminal.TerminalId, ct) ? Found(target, terminal.TerminalId) : new ResourceResolution.Missing();
            case ResourceReference.Location location when asOf is null:
                var row = await context.Locations.AsNoTracking().SingleOrDefaultAsync(r => r.Id == location.LocationId, ct);
                if (row is null) return new ResourceResolution.Missing();
                return await TerminalExistsAsync(row.TerminalId, ct) && await CurrentPathValidAsync(row.TerminalId, row.Id, ct)
                    ? Found(target, row.TerminalId) : new ResourceResolution.BrokenRequiredReference();
            case ResourceReference.FunctionalPosition position when asOf is null:
                var header = await context.FunctionalPositions.AsNoTracking().SingleOrDefaultAsync(r => r.Id == position.PositionId, ct);
                if (header is null) return new ResourceResolution.Missing();
                return await TerminalExistsAsync(header.TerminalId, ct)
                    && await context.FunctionalPositionRevisions.AnyAsync(r => r.TerminalId == header.TerminalId && r.PositionId == header.Id && r.RevisionNumber == 1, ct)
                    ? Found(target, header.TerminalId) : new ResourceResolution.BrokenRequiredReference();
            case ResourceReference.PhysicalAsset asset:
                if (!await context.PhysicalAssets.AnyAsync(r => r.Id == asset.AssetId, ct)) return new ResourceResolution.Missing();
                var matches = context.AssetInstallations.AsNoTracking().TagWith("C1-B.2 installations").Where(r => r.AssetId == asset.AssetId);
                matches = asOf is { } instant ? matches.Where(r => r.OpenedRecordedAtUtc <= instant && (r.ClosedRecordedAtUtc == null || instant < r.ClosedRecordedAtUtc))
                    : matches.Where(r => r.ClosedRecordedAtUtc == null);
                var installations = await matches.Take(2).ToArrayAsync(ct);
                if (installations.Length == 0) return asOf is null ? new ResourceResolution.NoOpenInstallation() : new ResourceResolution.ContextMismatch();
                if (installations.Length > 1) return asOf is null ? new ResourceResolution.MultipleOpenInstallations() : new ResourceResolution.BrokenRequiredReference();
                return await ResolveInstallationAsync(target, installations[0], ct);
            case ResourceReference.AssetInstallation installation:
                var record = await context.AssetInstallations.AsNoTracking().SingleOrDefaultAsync(r => r.Id == installation.InstallationId, ct);
                if (record is null) return new ResourceResolution.Missing();
                if (asOf is { } time && (time < record.OpenedRecordedAtUtc || (record.ClosedRecordedAtUtc is { } closed && time >= closed)))
                    return new ResourceResolution.ContextMismatch();
                return await ResolveInstallationAsync(target, record, ct);
            case ResourceReference.LocationRevision revision when asOf is { } locationTime:
                var locationRevision = await context.LocationRevisions.AsNoTracking().SingleOrDefaultAsync(r => r.TerminalId == revision.TerminalId
                    && r.LocationId == revision.LocationId && r.RevisionNumber == revision.RevisionNumber, ct);
                if (locationRevision is null || locationRevision.RecordedAtUtc > locationTime) return new ResourceResolution.ContextMismatch();
                if (locationRevision.TerminalId != revision.TerminalId || locationRevision.LocationId != revision.LocationId
                    || locationRevision.RevisionNumber != revision.RevisionNumber) return new ResourceResolution.BrokenRequiredReference();
                if (!await LocationRevisionValidAsync(locationRevision, ct)) return new ResourceResolution.BrokenRequiredReference();
                return Found(target, revision.TerminalId, new ResolvedRecordContext.LocationRevision(revision, locationRevision.DisplayName,
                    locationRevision.ParentId, locationRevision.TreeVersion));
            case ResourceReference.PositionRevision revision when asOf is { } positionTime:
                var positionRevision = await context.FunctionalPositionRevisions.AsNoTracking().SingleOrDefaultAsync(r => r.TerminalId == revision.TerminalId
                    && r.PositionId == revision.PositionId && r.RevisionNumber == revision.RevisionNumber, ct);
                if (positionRevision is null || positionRevision.RecordedAtUtc > positionTime) return new ResourceResolution.ContextMismatch();
                if (positionRevision.TerminalId != revision.TerminalId || positionRevision.PositionId != revision.PositionId
                    || positionRevision.RevisionNumber != revision.RevisionNumber) return new ResourceResolution.BrokenRequiredReference();
                if (!await TerminalExistsAsync(revision.TerminalId, ct) || !await context.FunctionalPositions.AnyAsync(r => r.TerminalId == revision.TerminalId && r.Id == revision.PositionId, ct))
                    return new ResourceResolution.BrokenRequiredReference();
                return Found(target, revision.TerminalId, new ResolvedRecordContext.PositionRevision(new(revision, positionRevision.DisplayName, positionRevision.TagNumber)));
            default:
                // No independent Location/Position-as-of tree, collection or parent-create workflow.
                return new ResourceResolution.ContextMismatch();
        }
    }

    private async Task<ResourceResolution> ResolveInstallationAsync(AuthorizationTarget target, AssetInstallation row, CancellationToken ct)
    {
        if (row.Id == Guid.Empty || row.AssetId == Guid.Empty || row.OpenedTreeVersion <= 0
            || !await TerminalExistsAsync(row.TerminalId, ct) || !await context.PhysicalAssets.AnyAsync(r => r.Id == row.AssetId, ct)
            || (target is AuthorizationTarget.Current && !await CurrentPathValidAsync(row.TerminalId, row.LocationId, ct))
            || !await CutExistsAsync(row.TerminalId, row.OpenedTreeVersion, ct))
            return new ResourceResolution.BrokenRequiredReference();

        var path = new List<OpeningLocationNode>();
        var visited = new HashSet<Guid>();
        Guid? id = row.LocationId;
        while (id is { } locationId)
        {
            if (!visited.Add(locationId)) return new ResourceResolution.BrokenRequiredReference();
            var revision = await context.LocationRevisions.AsNoTracking().TagWith("C1-B.2 opening location")
                .Where(r => r.TerminalId == row.TerminalId && r.LocationId == locationId && r.TreeVersion <= row.OpenedTreeVersion)
                .OrderByDescending(r => r.TreeVersion).ThenByDescending(r => r.RevisionNumber).FirstOrDefaultAsync(ct);
            if (revision is null || revision.TerminalId != row.TerminalId || revision.LocationId != locationId
                || revision.TreeVersion <= 0 || revision.TreeVersion > row.OpenedTreeVersion
                || !await LocationRevisionValidAsync(revision, ct)) return new ResourceResolution.BrokenRequiredReference();
            path.Add(new(new(row.TerminalId, locationId, revision.RevisionNumber), revision.DisplayName, revision.ParentId));
            id = revision.ParentId;
        }
        path.Reverse();
        PinnedPositionRevision? position = null;
        if (row.FunctionalPositionId is { } positionId && row.PositionRevisionNumber is > 0)
        {
            var revision = await context.FunctionalPositionRevisions.AsNoTracking().TagWith("C1-B.2 opening position")
                .SingleOrDefaultAsync(r => r.TerminalId == row.TerminalId && r.PositionId == positionId && r.RevisionNumber == row.PositionRevisionNumber, ct);
            if (revision is null || revision.TerminalId != row.TerminalId || revision.PositionId != positionId
                || revision.RevisionNumber != row.PositionRevisionNumber
                || !await context.FunctionalPositions.AnyAsync(r => r.TerminalId == row.TerminalId && r.Id == positionId, ct))
                return new ResourceResolution.BrokenRequiredReference();
            position = new(new(row.TerminalId, positionId, revision.RevisionNumber), revision.DisplayName, revision.TagNumber);
        }
        else if (row.FunctionalPositionId is not null || row.PositionRevisionNumber is not null) return new ResourceResolution.BrokenRequiredReference();
        var details = new ResolvedRecordContext.InstallationOpening(row.Id, row.AssetId, row.LocationId, row.OpenedTreeVersion, [.. path], position);
        var current = target is AuthorizationTarget.Current { Resource: ResourceReference.PhysicalAsset }
            ? new CurrentInstallationEvidence(row.Id, row.AssetId, row.TerminalId) : null;
        return Found(target, row.TerminalId, details, current);
    }

    private async Task<bool> CurrentPathValidAsync(Guid terminal, Guid leaf, CancellationToken ct)
    {
        var visited = new HashSet<Guid>();
        Guid? id = leaf;
        while (id is { } location)
        {
            if (!visited.Add(location)) return false;
            var row = await context.Locations.AsNoTracking().TagWith("C1-B.2 current location").SingleOrDefaultAsync(r => r.Id == location && r.TerminalId == terminal, ct);
            if (row is null) return false;
            id = row.ParentId;
        }
        return visited.Count != 0;
    }

    private async Task<bool> LocationRevisionValidAsync(LocationRevision row, CancellationToken ct) =>
        await TerminalExistsAsync(row.TerminalId, ct)
        && await context.Locations.AnyAsync(r => r.TerminalId == row.TerminalId && r.Id == row.LocationId, ct)
        && (row.ParentId is null || await context.Locations.AnyAsync(r => r.TerminalId == row.TerminalId && r.Id == row.ParentId, ct))
        && await CutExistsAsync(row.TerminalId, row.TreeVersion, ct);

    private Task<bool> CutExistsAsync(Guid terminal, long version, CancellationToken ct) =>
        (from cut in context.LocationChangeSets
         join head in context.TerminalLocationHistoryHeads on new { cut.TerminalId, cut.RecordingGenerationId } equals new { head.TerminalId, head.RecordingGenerationId }
         where cut.TerminalId == terminal && cut.TreeVersion == version && version <= head.LastTreeVersion
         select cut).AnyAsync(ct);

    private Task<bool> TerminalExistsAsync(Guid id, CancellationToken ct) => context.Terminals.AnyAsync(r => r.Id == id, ct);

    private static ResourceResolution.Found Found(AuthorizationTarget target, Guid terminal, ResolvedRecordContext? record = null,
        CurrentInstallationEvidence? current = null) => new(new(target, terminal, ResourceVisibility.SharedPhysical, current) { RecordContext = record });

    private static ResourceReference? ReferenceFor(AuthorizationTarget? target) => target switch
    {
        AuthorizationTarget.Current current => current.Resource,
        AuthorizationTarget.HistoricalSnapshot historical => historical.Resource,
        _ => null
    };
}
