using MegaMaintenance.Domain.Identity;

namespace MegaMaintenance.Application.Authorization;

public sealed partial class OperationAuthorizer(IOperationCatalog catalog, IAuthorizationEvidenceReader evidenceReader,
    TimeProvider time) : IOperationAuthorizer
{
    public async Task<AuthorizationDecision> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request is null || request.Account is null || !request.Operation.IsValid || request.ResourceId == Guid.Empty)
            return AuthorizationDecision.Denied(AuthorizationReason.InvalidRequest);
        var account = request.Account;
        if (account.UserId == Guid.Empty || !account.IsActive || !account.HasValidSession || !AccountKinds.IsValid(account.AccountKind))
            return AuthorizationDecision.Denied(AuthorizationReason.InvalidAccount);
        try
        {
            var operation = await catalog.FindAsync(request.Operation, cancellationToken);
            if (operation is null || operation.Key != request.Operation)
                return AuthorizationDecision.Denied(AuthorizationReason.UnknownOperation);
            if (operation.AccountKind != account.AccountKind)
                return AuthorizationDecision.Denied(AuthorizationReason.AccountKindMismatch);
            var evidence = await evidenceReader.ReadAsync(account.UserId, request.ResourceId, cancellationToken);
            if (evidence is null || evidence.Grants is null) return AuthorizationDecision.Unavailable();
            var resource = evidence.Resource;
            if (resource is null || resource.ResourceId != request.ResourceId || resource.OrganizationId == Guid.Empty
                || resource.TerminalId == Guid.Empty || !resource.AccessBasisVerified || !resource.AdditionalConditionsSatisfied
                || resource.AccessMode is not (ResourceAccessMode.Current or ResourceAccessMode.Historical)
                || resource.AccessMode != operation.AccessMode)
                return AuthorizationDecision.Denied(AuthorizationReason.InvalidResource);
            if (resource.Visibility is not (ResourceVisibility.SharedPhysical or ResourceVisibility.OrganizationPrivate or ResourceVisibility.MegaInternal)
                || resource.Visibility != operation.Visibility
                || (account.AccountKind == AccountKind.Customer && resource.Visibility == ResourceVisibility.MegaInternal)
                || (account.AccountKind == AccountKind.Customer && resource.Visibility == ResourceVisibility.OrganizationPrivate && !resource.OwnershipVerified)
                || (resource.AccessMode == ResourceAccessMode.Historical && (!resource.OwnershipVerified || resource.Visibility == ResourceVisibility.SharedPhysical)))
                return AuthorizationDecision.Denied(AuthorizationReason.VisibilityDenied);
            var now = time.GetUtcNow();
            foreach (var grant in evidence.Grants)
            {
                if (grant is not null && grant.UserId == account.UserId && grant.Operation == request.Operation
                    && grant.AccountKind == account.AccountKind && grant.SourceId != Guid.Empty && grant.SourceVerified
                    && !grant.IsRevoked && grant.Scope is not null
                    && grant.Scope.OrganizationId == resource.OrganizationId && grant.Scope.TerminalId == resource.TerminalId
                    && grant.AccessMode == resource.AccessMode && grant.ValidFromUtc <= now && now < grant.ValidUntilUtc)
                    return AuthorizationDecision.Allowed();
            }
            return AuthorizationDecision.Denied(AuthorizationReason.NoMatchingGrant);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Never log dependency exceptions, raw evidence or ownership details at this boundary.
            return AuthorizationDecision.Unavailable();
        }
    }
}
