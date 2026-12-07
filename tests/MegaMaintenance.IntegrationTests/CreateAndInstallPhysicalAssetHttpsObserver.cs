using System.Data;
using System.Globalization;
using MegaMaintenance.Domain.Records;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MegaMaintenance.IntegrationTests;

internal static class CreateAndInstallPhysicalAssetHttpsObserver
{
    internal static async Task<EquipmentRegistrationResponse?> ConfirmAsync(CreateAndInstallPhysicalAssetTestSupport pilot,
        EquipmentCommitEvidence expected, CancellationToken ct,
        Func<MaintenanceContext, Guid, CancellationToken, Task<bool>>? confirmCommand = null)
    {
        var registration = expected.Registration;
        if (registration.TransactionId < 3 || expected.WriterPid <= 0)
            return null;

        // The fixture connection targets the verified scratch database and disables pooling.
        await using var observer = pilot.CreateContext();
        await using var snapshot = await observer.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await observer.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", ct);
        var databaseName = observer.Database.GetDbConnection().Database;
        var xid = registration.TransactionId.ToString(CultureInfo.InvariantCulture);
        var committed = await observer.Database.SqlQuery<bool>($"""
            SELECT CASE WHEN pg_catalog.pg_is_in_recovery() OR pg_catalog.pg_backend_pid() = {expected.WriterPid}
                    OR pg_catalog.current_database()::text <> {databaseName}
                THEN false
                WHEN pg_catalog.pg_visible_in_snapshot(CAST({xid} AS xid8), pg_catalog.pg_current_snapshot())
                THEN coalesce(pg_catalog.pg_xact_status(CAST({xid} AS xid8)) = 'committed', false)
                ELSE false END AS "Value"
            """).SingleAsync(ct);
        if (!committed)
            return null;

        var asset = await observer.PhysicalAssets.AsNoTracking().SingleOrDefaultAsync(row => row.Id == registration.AssetId, ct);
        var installations = await observer.AssetInstallations.AsNoTracking()
            .Where(row => row.AssetId == registration.AssetId || row.Id == registration.InstallationId).Take(2).ToArrayAsync(ct);
        if (asset is null || installations.Length != 1)
            return null;

        var installation = installations[0];
        if (installation.AssetId != asset.Id || installation.Id != registration.InstallationId
            || installation.TerminalId != expected.TerminalId || installation.LocationId != expected.LocationId
            || installation.InstallationNumber != 1 || installation.ClosedRecordedAtUtc is not null
            || installation.FunctionalPositionId is not null || installation.PositionRevisionNumber is not null
            || installation.InstalledEffectiveAtUtc is not null || installation.RemovedEffectiveAtUtc is not null
            || installation.OpenedRecordedAtUtc != expected.OpenedRecordedAtUtc
            || installation.OpenedTreeVersion != expected.OpenedTreeVersion)
            return null;

        var historicalCut = await (
            from head in observer.TerminalLocationHistoryHeads
            join change in observer.LocationChangeSets on head.TerminalId equals change.TerminalId
            where head.TerminalId == installation.TerminalId && head.LastTreeVersion >= installation.OpenedTreeVersion
                && change.TreeVersion == installation.OpenedTreeVersion && head.RecordingGenerationId == change.RecordingGenerationId
            select change).AnyAsync(ct);
        var locationRevision = await observer.LocationRevisions.AsNoTracking()
            .Where(row => row.TerminalId == installation.TerminalId && row.LocationId == installation.LocationId
                && row.TreeVersion <= installation.OpenedTreeVersion)
            .OrderByDescending(row => row.TreeVersion).ThenByDescending(row => row.RevisionNumber).FirstOrDefaultAsync(ct);
        if (!historicalCut || locationRevision is null || locationRevision.RecordedAtUtc > installation.OpenedRecordedAtUtc)
            return null;

        if (await FindExactActorAuditIdAsync(observer, expected, ct) is not Guid actorAuditId)
            return null;
        if (confirmCommand is not null && !await confirmCommand(observer, actorAuditId, ct))
            return null;

        await snapshot.CommitAsync(ct);
        return new(asset.Id, installation.Id, installation.TerminalId, installation.LocationId, installation.OpenedRecordedAtUtc);
    }

    private static async Task<Guid?> FindExactActorAuditIdAsync(MaintenanceContext observer, EquipmentCommitEvidence expected,
        CancellationToken ct)
    {
        var registration = expected.Registration;
        // Query both keys so evidence attached to only one of the expected keys cannot be omitted from the count.
        var events = await observer.AuditEvents.AsNoTracking()
            .Where(row => row.CorrelationId == registration.CorrelationId || row.DatabaseTransactionId == registration.TransactionId)
            .Take(6).ToArrayAsync(ct);
        if (events.Length != 5 || events.Any(row => row.CorrelationId != registration.CorrelationId
            || row.DatabaseTransactionId != registration.TransactionId || row.ActorAccountId != expected.Actor.AccountId
            || row.ActorKind != AuditActorKind.Account || row.Outcome != AuditOutcome.Succeeded || row.ReasonCode != AuditReasonCode.None
            || row.RecordedAtUtc >= expected.ActorValidUntilUtc || row.ScopeOrganizationId is not null || row.AuthorityTargetKind != 0))
            return null;

        var actorEvents = events.Where(row => row.EventKind == AuditEventKind.ActorValidated).ToArray();
        if (actorEvents.Length != 1)
            return null;

        var actor = actorEvents[0];
        if (actor.TargetKind != RecordTargetKind.None
            || actor.RelatedResponsibilityId is not null || actor.ScopeTerminalId is not null
            || actor.ActorValidUntilUtc != expected.ActorValidUntilUtc
            || events.Any(row => row.RecordedAtUtc < actor.RecordedAtUtc))
            return null;

        if (!await EquipmentSessionReceipt.MatchesAsync(observer, expected, actor.Id, ct))
            return null;

        var eventIds = events.Select(row => row.Id).ToArray();
        var responsibilities = await observer.RecordResponsibilities.AsNoTracking()
            .Where(row => row.TargetAssetId == registration.AssetId || row.TargetInstallationId == registration.InstallationId
                || eventIds.Contains(row.CreationAuditEventId)).Take(3).ToArrayAsync(ct);
        if (responsibilities.Length != 2 || responsibilities.Any(row => row.OriginKind != RecordOriginKind.AuthenticatedCreation
            || row.CreatedByAccountId != expected.Actor.AccountId || row.WorkOrganizationId is not null || row.WorkAssociationId is not null
            || row.CreatedRecordedAtUtc != row.ObservedAtUtc || row.ObservedAtUtc >= expected.ActorValidUntilUtc))
            return null;

        if (!HasTargetEvidence(responsibilities, events, RecordTargetKind.PhysicalAsset, registration.AssetId, null, null)
            || !HasTargetEvidence(responsibilities, events, RecordTargetKind.AssetInstallation, null, registration.InstallationId, expected.TerminalId))
            return null;

        return actor.Id;
    }

    private static bool HasTargetEvidence(RecordResponsibility[] responsibilities, AuditEvent[] events, RecordTargetKind kind,
        Guid? assetId, Guid? installationId, Guid? terminalId)
    {
        var targets = responsibilities.Where(row => row.TargetKind == kind && row.TargetAssetId == assetId
            && row.TargetInstallationId == installationId && row.WorkTerminalId == terminalId).ToArray();
        if (targets.Length != 1)
            return false;

        var responsibility = targets[0];
        var linked = events.Where(row => row.RelatedResponsibilityId == responsibility.Id).ToArray();
        return linked.Length == 2 && linked.All(row => row.TargetKind == kind && row.TargetAssetId == assetId
                && row.TargetInstallationId == installationId && row.ScopeTerminalId == terminalId && row.ActorValidUntilUtc is null)
            && linked.Count(row => row.EventKind == AuditEventKind.RecordMutation) == 1
            && linked.Count(row => row.EventKind == AuditEventKind.ResponsibilityCreation && row.Id == responsibility.CreationAuditEventId) == 1;
    }
}
