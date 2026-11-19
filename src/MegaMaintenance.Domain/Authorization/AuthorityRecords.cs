using MegaMaintenance.Domain.Identity;

namespace MegaMaintenance.Domain.Authorization;

// DB-owned authority records. No public assignment, revocation or bootstrap command is exposed.
public sealed class OrganizationTerminalAssociation
{
    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid TerminalId { get; private set; }
    public DateTime ValidFromUtc { get; private set; }
    public DateTime? ValidUntilUtc { get; private set; }
    public DateTime RecordedAtUtc { get; private set; }
    // Creation provenance only; never proof that the real business relationship was verified.
    public Guid SourceEvidenceReference { get; private set; }
    private OrganizationTerminalAssociation() { }
}

public sealed class AccountOrganizationMembership
{
    public Guid AccountId { get; private set; }
    public Guid OrganizationId { get; private set; }
    public DateTime RecordedAtUtc { get; private set; }
    public DateTime? RevokedAtUtc { get; private set; }
    private AccountOrganizationMembership() { }
}

public sealed class AccountTerminalGrant
{
    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public AccountKind AccountKind { get; private set; }
    public BusinessRole RoleCode { get; private set; }
    public AuthorityScopeKind ScopeKind { get; private set; }
    public Guid TerminalId { get; private set; }
    public Guid? OrganizationId { get; private set; }
    public Guid? AssociationId { get; private set; }
    public AuthorityAccessMode AccessMode { get; private set; }
    public DateTime ValidFromUtc { get; private set; }
    public DateTime? ValidUntilUtc { get; private set; }
    public DateTime? RevokedAtUtc { get; private set; }
    public DateTime? HistoryFromUtc { get; private set; }
    public DateTime? HistoryUntilUtc { get; private set; }
    public TerminalGrantSourceKind SourceKind { get; private set; }
    public Guid? AuthoritySourcePermissionGrantId { get; private set; }
    public Guid SourceAuditEventId { get; private set; }
    private AccountTerminalGrant() { }
}

public sealed class AccountPermissionGrant
{
    public Guid Id { get; private set; }
    public Guid TerminalGrantId { get; private set; }
    public string OperationKey { get; private set; } = null!;
    public AuthoritySelectorKind ResourceSelectorKind { get; private set; }
    public AuthorityResourceKind? ResourceKind { get; private set; }
    public Guid? ResourceId { get; private set; }
    public bool MayDelegate { get; private set; }
    public PermissionAssignmentKind AssignmentKind { get; private set; }
    public Guid? SourcePermissionGrantId { get; private set; }
    public Guid? DelegationAuthorityPermissionGrantId { get; private set; }
    public DateTime GrantedAtUtc { get; private set; }
    public DateTime? ValidUntilUtc { get; private set; }
    public DateTime? RevokedAtUtc { get; private set; }
    public Guid GrantAuditEventId { get; private set; }
    private AccountPermissionGrant() { }
}
