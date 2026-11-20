using System.Collections.Immutable;
using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Domain.Identity;

namespace MegaMaintenance.Application.Authorization;

public enum AuthorizationTargetKind { Current = 1, HistoricalSnapshot = 2, Collection = 3, ParentCreate = 4 }

public abstract record AuthorizationTarget
{
    private AuthorizationTarget() { }
    public abstract AuthorityResourceKind ResourceKind { get; }

    public sealed record Current(ResourceReference Resource) : AuthorizationTarget
    {
        public override AuthorityResourceKind ResourceKind => Resource.Kind;
    }

    public sealed record HistoricalSnapshot(ResourceReference Resource, DateTimeOffset AsOfUtc) : AuthorizationTarget
    {
        public override AuthorityResourceKind ResourceKind => Resource.Kind;
    }

    // Current collections only. Historical inventory is a terminal HistoricalSnapshot target.
    // Parent is a binding assertion; a query filter is not an authorization scope.
    public sealed record CollectionTarget(AuthorityResourceKind ElementKind, ResourceReference.Terminal? Parent = null) : AuthorizationTarget
    {
        public override AuthorityResourceKind ResourceKind => ElementKind;
    }

    public sealed record ParentCreate(ResourceReference Parent) : AuthorizationTarget
    {
        public override AuthorityResourceKind ResourceKind => Parent.Kind;
    }
}

// Supplied by the trusted operation catalog/metadata, never by a request body or role claim.
public sealed record TypedOperationMetadata(AuthorityResourceKind ResourceKind, AuthorizationTargetKind TargetKind,
    AuthorityProjection Projection);

public sealed record TypedAuthorizationRequest(AccountSecurityContext Account, Guid SessionId, OperationKey Operation,
    AuthorizationTarget Target);

// These are server evidence contracts, not database validators or public transport DTOs.
public sealed record CurrentInstallationEvidence(Guid InstallationId, Guid AssetId, Guid TerminalId);

public abstract record HistoricalResourceBasis
{
    private HistoricalResourceBasis() { }
    public sealed record AssociationSnapshot(Guid AssociationId, Guid OrganizationId, Guid TerminalId, DateTimeOffset AsOfUtc)
        : HistoricalResourceBasis;
    public sealed record TerminalSnapshot(Guid TerminalId, DateTimeOffset AsOfUtc) : HistoricalResourceBasis;
}

public sealed record ResolvedAuthorizationResource(AuthorizationTarget Target, Guid TerminalId, ResourceVisibility Visibility,
    CurrentInstallationEvidence? CurrentInstallation = null, HistoricalResourceBasis? HistoricalBasis = null)
{
    public ResolvedRecordContext? RecordContext { get; init; }
    // Observation only, not a lease, commit time, physical event time or an authorization token.
    public DateTimeOffset? ObservedAtUtc { get; init; }
}

public abstract record ResourceResolution
{
    private ResourceResolution() { }
    public sealed record Found(ResolvedAuthorizationResource Resource) : ResourceResolution;
    public sealed record Missing : ResourceResolution;
    public sealed record ContextMismatch : ResourceResolution;
    public sealed record NoOpenInstallation : ResourceResolution;
    public sealed record MultipleOpenInstallations : ResourceResolution;
    public sealed record BrokenRequiredReference : ResourceResolution;
    public sealed record Unavailable : ResourceResolution;
}

public sealed record TerminalAuthorityGrant(Guid Id, Guid AccountId, AccountKind AccountKind, BusinessRole Role,
    AuthorityScopeReference Scope, ResourceAccessMode AccessMode, AuthorityPeriod Validity, bool IsRevoked,
    AuthorityPeriod? HistoricalWindow = null);

public sealed record PermissionAuthorityGrant(Guid Id, Guid TerminalGrantId, OperationKey Operation,
    PermissionSelector? Selector, AuthorityPeriod Validity, bool IsRevoked);

public sealed record MembershipEvidence(Guid AccountId, Guid OrganizationId, AuthorityPeriod Validity, bool IsRevoked);
public sealed record AssociationEvidence(Guid Id, Guid OrganizationId, Guid TerminalId, AuthorityPeriod Period);

// An opaque, scope-bound claim from a future approved verifier. There is NO production producer,
// source schema or verification procedure here. Association creation audit cannot establish this claim.
public sealed record RelationshipVerificationEvidence(AuthorityScopeReference Scope, AuthorityPeriod CoveredPeriod);

public enum AuthoritySourceState { Unverified, Live, Incomplete, Revoked, Cyclic, Unavailable }

// Reports a trusted reader's source-chain validation, bound to BOTH grants and the exact operation/scope.
// C1-B.1 does not implement that database validation. No reader is registered to produce it in production.
public sealed record AuthoritySourceEvidence(Guid TerminalGrantId, Guid PermissionGrantId, OperationKey Operation,
    AuthorityScopeReference Scope, AuthorityPeriod Validity, AuthoritySourceState State);

public sealed record CompleteAuthorityPath(TerminalAuthorityGrant TerminalGrant, PermissionAuthorityGrant PermissionGrant,
    MembershipEvidence? Membership, AssociationEvidence? Association, RelationshipVerificationEvidence? Relationship,
    AuthoritySourceEvidence? Source);

public sealed record TypedAuthorizationEvidence(TypedAuthorizationRequest Request, ResourceResolution Resolution,
    ImmutableArray<CompleteAuthorityPath> Paths);
