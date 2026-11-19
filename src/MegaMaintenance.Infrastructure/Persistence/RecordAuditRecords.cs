using MegaMaintenance.Domain.Records;

namespace MegaMaintenance.Infrastructure.Persistence;

// DB-owned append-only evidence. There are no application construction/mutation methods.
public sealed class RecordResponsibility
{
    public Guid Id { get; private set; }
    public RecordTargetKind TargetKind { get; private set; }
    public Guid? TargetOrganizationId { get; private set; }
    public Guid? TargetTerminalId { get; private set; }
    public Guid? TargetLocationId { get; private set; }
    public Guid? TargetPositionId { get; private set; }
    public Guid? TargetAssetId { get; private set; }
    public Guid? TargetInstallationId { get; private set; }
    public long? TargetRevisionNumber { get; private set; }
    public Guid? WorkTerminalId { get; private set; }
    public Guid? WorkOrganizationId { get; private set; }
    public Guid? WorkAssociationId { get; private set; }
    public Guid? CreatedByAccountId { get; private set; }
    public DateTime? CreatedRecordedAtUtc { get; private set; }
    public DateTime ObservedAtUtc { get; private set; }
    public RecordOriginKind OriginKind { get; private set; }
    public Guid CreationAuditEventId { get; private set; }
    private RecordResponsibility() { }
}

public sealed class AuditEvent
{
    public Guid Id { get; private set; }
    public AuditEventKind EventKind { get; private set; }
    public AuditActorKind ActorKind { get; private set; }
    public Guid? ActorAccountId { get; private set; }
    public RecordTargetKind TargetKind { get; private set; }
    public Guid? TargetOrganizationId { get; private set; }
    public Guid? TargetTerminalId { get; private set; }
    public Guid? TargetLocationId { get; private set; }
    public Guid? TargetPositionId { get; private set; }
    public Guid? TargetAssetId { get; private set; }
    public Guid? TargetInstallationId { get; private set; }
    public long? TargetRevisionNumber { get; private set; }
    public Guid? ScopeTerminalId { get; private set; }
    public Guid? ScopeOrganizationId { get; private set; }
    public Guid? RelatedGrantId { get; private set; }
    public int AuthorityTargetKind { get; private set; }
    public Guid? TargetAssociationId { get; private set; }
    public Guid? TargetTerminalGrantId { get; private set; }
    public Guid? TargetPermissionGrantId { get; private set; }
    public Guid? TargetMembershipAccountId { get; private set; }
    public int? AuthorityOperationCode { get; private set; }
    public Guid? AuthoritySourcePermissionGrantId { get; private set; }
    public Guid? DelegationAuthorityPermissionGrantId { get; private set; }
    public Guid? RelatedResponsibilityId { get; private set; }
    public AuditReasonCode ReasonCode { get; private set; }
    public DateTime RecordedAtUtc { get; private set; }
    public AuditOutcome Outcome { get; private set; }
    public Guid CorrelationId { get; private set; }
    public ulong DatabaseTransactionId { get; private set; }
    public DateTime? ActorValidUntilUtc { get; private set; }
    private AuditEvent() { }
}
