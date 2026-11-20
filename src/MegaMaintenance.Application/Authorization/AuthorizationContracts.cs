using MegaMaintenance.Domain.Identity;

namespace MegaMaintenance.Application.Authorization;

public readonly record struct OperationKey(string Value)
{
    public bool IsValid => !string.IsNullOrWhiteSpace(Value) && Value.Length <= 128
        && Value.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_');
}

public enum AuthorizationOutcome { Deny, Allow, Unavailable }
public enum AuthorizationReason
{
    None, InvalidRequest, InvalidAccount, UnknownOperation, AccountKindMismatch,
    InvalidResource, VisibilityDenied, NoMatchingGrant, SecurityDataUnavailable
}
public enum ResourceVisibility { Unknown, SharedPhysical, OrganizationPrivate, MegaInternal }
public enum ResourceAccessMode { Unknown, Current, Historical }

public sealed record AuthorizationDecision(AuthorizationOutcome Outcome, AuthorizationReason Reason)
{
    public bool IsAllowed => Outcome == AuthorizationOutcome.Allow && Reason == AuthorizationReason.None;
    public static AuthorizationDecision Allowed() => new(AuthorizationOutcome.Allow, AuthorizationReason.None);
    public static AuthorizationDecision Denied(AuthorizationReason reason) => new(AuthorizationOutcome.Deny, reason);
    public static AuthorizationDecision Unavailable() => new(AuthorizationOutcome.Unavailable, AuthorizationReason.SecurityDataUnavailable);
}

// Internal server evidence, never bound from HTTP bodies, headers, query strings or role claims.
public sealed record AccountSecurityContext(Guid UserId, AccountKind AccountKind, bool IsActive, bool HasValidSession);
public sealed record AuthorizationRequest(AccountSecurityContext Account, OperationKey Operation, Guid ResourceId);
public sealed record OperationDefinition(OperationKey Key, AccountKind AccountKind,
    ResourceVisibility Visibility, ResourceAccessMode AccessMode)
{
    public TypedOperationMetadata? TypedMetadata { get; init; }
}
public sealed record AuthorizationScope(Guid OrganizationId, Guid TerminalId);

// AccessBasisVerified represents a B2-owned proof of current eligibility or historical basis.
// This contract does not implement actual ownership, membership or relationship storage.
public sealed record TrustedResourceContext(Guid ResourceId, Guid OrganizationId, Guid TerminalId,
    ResourceVisibility Visibility, ResourceAccessMode AccessMode, bool AccessBasisVerified,
    bool OwnershipVerified, bool AdditionalConditionsSatisfied);

// Each row is a complete authority path. Its fields cannot be combined with another row.
public sealed record AuthorizationGrant(Guid UserId, OperationKey Operation, AccountKind AccountKind,
    AuthorizationScope? Scope, Guid SourceId, bool SourceVerified, bool IsRevoked,
    DateTimeOffset ValidFromUtc, DateTimeOffset ValidUntilUtc, ResourceAccessMode AccessMode);
public sealed record AuthorizationEvidence(TrustedResourceContext? Resource, IReadOnlyList<AuthorizationGrant>? Grants);

public interface IOperationCatalog
{
    Task<OperationDefinition?> FindAsync(OperationKey operation, CancellationToken cancellationToken = default);
}
public interface IAuthorizationEvidenceReader
{
    Task<AuthorizationEvidence?> ReadAsync(Guid userId, Guid resourceId, CancellationToken cancellationToken = default);

    // No producer is registered for inventory authority. Association audit is not relationship proof.
    Task<InventoryAuthorityEvidence?> ReadInventoryAsync(InventoryAuthorityRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<InventoryAuthorityEvidence?>(null);
    }

    // No legacy-GUID fallback: implementations must explicitly opt into the typed contract.
    Task<TypedAuthorizationEvidence?> ReadTypedAsync(TypedAuthorizationRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<TypedAuthorizationEvidence?>(null);
    }
}
public interface IOperationAuthorizer
{
    Task<AuthorizationDecision> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken = default);
    Task<AuthorizationDecision> AuthorizeTypedAsync(TypedAuthorizationRequest request, CancellationToken cancellationToken = default);
}
