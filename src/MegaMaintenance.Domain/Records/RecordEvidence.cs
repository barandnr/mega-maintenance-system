namespace MegaMaintenance.Domain.Records;

public enum RecordTargetKind { None, Organization, Terminal, Location, LocationRevision, FunctionalPosition, PositionRevision, PhysicalAsset, AssetInstallation }
public enum RecordOriginKind { LegacyObservation = 1, AuthenticatedCreation = 2 }
public enum AuditActorKind { Unknown = 1, Account = 2 }
public enum AuditOutcome { Observed = 1, Succeeded = 2, Denied = 3, Failed = 4 }
public enum AuditReasonCode { None, LegacyObservation, InvalidSession, AccessDenied, IdorAttempt, IntegrityFailure }

// Numeric, static vocabulary. C1 event kinds do not enable any C1 use case or permission.
public enum AuditEventKind
{
    ActorValidated = 1, RecordMutation = 2, ResponsibilityCreation = 3,
    PermissionGrant = 10, PermissionRevoke = 11, TerminalAssignment = 12, TerminalRevocation = 13,
    RoleChange = 14, AssociationChange = 15, SensitiveRead = 16, InventoryRead = 17,
    AccessDenied = 18, IdorAttempt = 19, SecurityAttempt = 20
}

public readonly record struct RecordTarget(RecordTargetKind Kind, Guid Id, Guid? TerminalId = null, long? RevisionNumber = null)
{
    public bool IsValid => Id != Guid.Empty && Kind switch
    {
        RecordTargetKind.Organization or RecordTargetKind.Terminal or RecordTargetKind.PhysicalAsset
            or RecordTargetKind.AssetInstallation => TerminalId is null && RevisionNumber is null,
        RecordTargetKind.Location or RecordTargetKind.FunctionalPosition => TerminalId is { } terminal
            && terminal != Guid.Empty && RevisionNumber is null,
        RecordTargetKind.LocationRevision or RecordTargetKind.PositionRevision => TerminalId is { } terminal
            && terminal != Guid.Empty && RevisionNumber > 0,
        _ => false
    };
}
