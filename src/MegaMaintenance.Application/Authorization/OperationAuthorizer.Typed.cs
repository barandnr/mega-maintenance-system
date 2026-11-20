using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Domain.Identity;

namespace MegaMaintenance.Application.Authorization;

public sealed partial class OperationAuthorizer
{
    public async Task<AuthorizationDecision> AuthorizeTypedAsync(TypedAuthorizationRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request is null || request.Account is null || !request.Operation.IsValid || request.SessionId == Guid.Empty
            || !IsValidTarget(request.Target))
            return AuthorizationDecision.Denied(AuthorizationReason.InvalidRequest);
        var account = request.Account;
        if (account.UserId == Guid.Empty || !account.IsActive || !account.HasValidSession || !AccountKinds.IsValid(account.AccountKind))
            return AuthorizationDecision.Denied(AuthorizationReason.InvalidAccount);
        try
        {
            var operation = await catalog.FindAsync(request.Operation, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (operation is null || operation.Key != request.Operation)
                return AuthorizationDecision.Denied(AuthorizationReason.UnknownOperation);
            if (operation.AccountKind != account.AccountKind)
                return AuthorizationDecision.Denied(AuthorizationReason.AccountKindMismatch);
            if (!MatchesTypedMetadata(operation, request.Target))
                return AuthorizationDecision.Denied(AuthorizationReason.InvalidRequest);
            var now = time.GetUtcNow(); // A synthetic/test clock here; C1-C must supply transaction-bound DB time.
            if (request.Target is AuthorizationTarget.HistoricalSnapshot snapshot && snapshot.AsOfUtc > now)
                return AuthorizationDecision.Denied(AuthorizationReason.InvalidRequest);
            var evidence = await evidenceReader.ReadTypedAsync(request, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (evidence is null || evidence.Request != request || evidence.Paths.IsDefault)
                return AuthorizationDecision.Unavailable();
            if (evidence.Resolution is ResourceResolution.Missing or ResourceResolution.ContextMismatch or ResourceResolution.NoOpenInstallation)
                return AuthorizationDecision.Denied(AuthorizationReason.InvalidResource);
            if (evidence.Resolution is not ResourceResolution.Found { Resource: { } resource })
                return AuthorizationDecision.Unavailable();
            if (resource.TerminalId == Guid.Empty) return AuthorizationDecision.Unavailable();
            if (resource.Target != request.Target || !MatchesTerminal(request.Target, resource.TerminalId))
                return AuthorizationDecision.Denied(AuthorizationReason.InvalidResource);
            if (resource.Visibility is not (ResourceVisibility.SharedPhysical or ResourceVisibility.OrganizationPrivate or ResourceVisibility.MegaInternal)
                || resource.Visibility != operation.Visibility
                || (account.AccountKind == AccountKind.Customer && resource.Visibility == ResourceVisibility.MegaInternal))
                return AuthorizationDecision.Denied(AuthorizationReason.VisibilityDenied);
            if (request.Target is AuthorizationTarget.Current { Resource: ResourceReference.PhysicalAsset asset }
                && (resource.CurrentInstallation is not { } installation || installation.InstallationId == Guid.Empty
                    || installation.AssetId != asset.AssetId || installation.TerminalId != resource.TerminalId))
                return AuthorizationDecision.Unavailable();
            if (request.Target is not AuthorizationTarget.HistoricalSnapshot && resource.HistoricalBasis is not null)
                return AuthorizationDecision.Denied(AuthorizationReason.InvalidResource);

            var unavailable = false;
            foreach (var path in evidence.Paths)
            {
                var decision = EvaluateTypedPath(request, operation, resource, path, now);
                if (decision.IsAllowed) return decision;
                unavailable |= decision.Outcome == AuthorizationOutcome.Unavailable;
            }
            return unavailable ? AuthorizationDecision.Unavailable() : AuthorizationDecision.Denied(AuthorizationReason.NoMatchingGrant);
        }
        catch (Exception exception) when (exception is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            // No raw evidence, dependency exception or internal scope escapes this boundary.
            return AuthorizationDecision.Unavailable();
        }
    }

    private static AuthorizationDecision EvaluateTypedPath(TypedAuthorizationRequest request, OperationDefinition operation,
        ResolvedAuthorizationResource resource, CompleteAuthorityPath? path, DateTimeOffset now)
    {
        var denied = AuthorizationDecision.Denied(AuthorizationReason.NoMatchingGrant);
        if (path?.TerminalGrant?.Scope?.TerminalId != resource.TerminalId
            || !MatchesSelector(path?.PermissionGrant?.Selector, request, operation)) return denied;
        if (request.Target is AuthorizationTarget.HistoricalSnapshot historical
            && !MatchesHistoricalBasis(resource.HistoricalBasis, path!.TerminalGrant.Scope, historical.AsOfUtc)) return denied;
        return EvaluateAuthorityPath(request.Account, operation, path, now,
            request.Target is AuthorizationTarget.HistoricalSnapshot snapshot ? snapshot.AsOfUtc : null, resource.Visibility);
    }

    // Shared by single-resource decisions and symbolic inventory row-set compilation. Resource/selector
    // binding stays with each caller: the inventory binding is enforced by SQL, never a fabricated Found.
    private static AuthorizationDecision EvaluateAuthorityPath(AccountSecurityContext account, OperationDefinition operation,
        CompleteAuthorityPath? path, DateTimeOffset now, DateTimeOffset? asOfUtc, ResourceVisibility visibility)
    {
        var denied = AuthorizationDecision.Denied(AuthorizationReason.NoMatchingGrant);
        if (path?.TerminalGrant is not { } grant || path.PermissionGrant is not { } permission
            || grant.Id == Guid.Empty || grant.AccountId != account.UserId || grant.AccountKind != account.AccountKind
            || BusinessRoles.AccountKindFor(grant.Role) != grant.AccountKind || !StaticAuthorityPolicy.IsEligible(grant.Role, operation.Key.Value)
            || grant.Scope is not { IsValid: true } scope
            || grant.AccessMode != operation.AccessMode || grant.IsRevoked || !grant.Validity.Contains(now)
            || permission.Id == Guid.Empty || permission.TerminalGrantId != grant.Id || permission.Operation != operation.Key
            || permission.IsRevoked || !permission.Validity.Contains(now))
            return denied;

        var contextTime = asOfUtc ?? now;
        if (path.Relationship is not { } relationship || relationship.Scope != scope || !relationship.CoveredPeriod.Contains(contextTime))
            return denied;
        if (scope is AuthorityScopeReference.OrganizationTerminal organizationScope)
        {
            if (path.Association is not { } association || association.Id != organizationScope.AssociationId
                || association.OrganizationId != organizationScope.OrganizationId || association.TerminalId != scope.TerminalId
                || !association.Period.Contains(contextTime))
                return denied;
            if (grant.AccountKind == AccountKind.Customer && (path.Membership is not { } membership
                || membership.AccountId != grant.AccountId || membership.OrganizationId != organizationScope.OrganizationId
                || membership.IsRevoked || !membership.Validity.Contains(now)))
                return denied;
            if (grant.AccountKind == AccountKind.MegaPersonnel && path.Membership is not null) return denied;
        }
        else if (scope is not AuthorityScopeReference.Terminal || grant.AccountKind != AccountKind.MegaPersonnel
            || visibility == ResourceVisibility.OrganizationPrivate || path.Membership is not null || path.Association is not null)
            return denied;

        if (asOfUtc is { } snapshotTime)
        {
            if (grant.HistoricalWindow is not { UntilUtc: not null } window || !window.Contains(snapshotTime))
                return denied;
        }
        else if (grant.HistoricalWindow is not null) return denied;

        if (path.Source is not { } source || source.TerminalGrantId != grant.Id || source.PermissionGrantId != permission.Id
            || source.Operation != permission.Operation || source.Scope != scope || !source.Validity.Contains(now))
            return denied;
        if (source.State == AuthoritySourceState.Unavailable) return AuthorizationDecision.Unavailable();
        return source.State == AuthoritySourceState.Live ? AuthorizationDecision.Allowed() : denied;
    }

    private static bool IsValidTarget(AuthorizationTarget? target) => target switch
    {
        AuthorizationTarget.Current { Resource: { IsValid: true } reference } => IsCurrentIdentity(reference),
        AuthorizationTarget.HistoricalSnapshot { Resource.IsValid: true } => true,
        AuthorizationTarget.CollectionTarget collection => Enum.IsDefined(collection.ElementKind) && (collection.Parent is null || collection.Parent.IsValid),
        AuthorizationTarget.ParentCreate { Parent: { IsValid: true } reference } => IsCurrentIdentity(reference),
        _ => false
    };

    private static bool IsCurrentIdentity(ResourceReference reference) => reference is not (ResourceReference.LocationRevision or ResourceReference.PositionRevision);

    private static bool MatchesTypedMetadata(OperationDefinition operation, AuthorizationTarget target)
    {
        var policy = StaticAuthorityPolicy.Find(operation.Key.Value);
        if (!IsKnownTypedOperation(operation, target.ResourceKind)) return false;
        var metadata = operation.TypedMetadata!;
        return target switch
        {
            AuthorizationTarget.Current => metadata.TargetKind == AuthorizationTargetKind.Current && operation.AccessMode == ResourceAccessMode.Current
                && policy!.TargetBinding is AuthorityTargetBinding.SingleRecord or AuthorityTargetBinding.TerminalControl,
            AuthorizationTarget.HistoricalSnapshot => metadata.TargetKind == AuthorizationTargetKind.HistoricalSnapshot
                && operation.AccessMode == ResourceAccessMode.Historical && policy!.Projection == AuthorityProjection.HistoricalInventorySnapshot
                && policy.TargetBinding == AuthorityTargetBinding.SingleRecord,
            AuthorizationTarget.CollectionTarget => metadata.TargetKind == AuthorizationTargetKind.Collection
                && operation.AccessMode == ResourceAccessMode.Current && policy!.Projection == AuthorityProjection.CurrentInventory
                && policy.TargetBinding == AuthorityTargetBinding.SingleRecord,
            AuthorizationTarget.ParentCreate => metadata.TargetKind == AuthorizationTargetKind.ParentCreate
                && operation.AccessMode == ResourceAccessMode.Current && policy!.TargetBinding == AuthorityTargetBinding.ParentCreate,
            _ => false
        };
    }

    private static bool IsKnownTypedOperation(OperationDefinition operation, AuthorityResourceKind resourceKind)
    {
        var policy = StaticAuthorityPolicy.Find(operation.Key.Value);
        if (operation.TypedMetadata is not { } metadata || policy is null || metadata.ResourceKind != resourceKind
            || !policy.ResourceKinds.Contains(metadata.ResourceKind) || policy.AccountKind != operation.AccountKind
            || (int)policy.AccessMode != (int)operation.AccessMode || (int)policy.Visibility != (int)operation.Visibility
            || policy.Projection != metadata.Projection)
            return false;
        return true;
    }

    private static bool MatchesTerminal(AuthorizationTarget target, Guid terminalId) => ReferenceFor(target) switch
    {
        ResourceReference.Terminal terminal => terminal.TerminalId == terminalId,
        ResourceReference.LocationRevision revision => revision.TerminalId == terminalId,
        ResourceReference.PositionRevision revision => revision.TerminalId == terminalId,
        _ => true
    };

    private static ResourceReference? ReferenceFor(AuthorizationTarget target) => target switch
    {
        AuthorizationTarget.Current current => current.Resource,
        AuthorizationTarget.HistoricalSnapshot historical => historical.Resource,
        AuthorizationTarget.CollectionTarget collection => collection.Parent,
        AuthorizationTarget.ParentCreate create => create.Parent,
        _ => null
    };

    private static bool MatchesSelector(PermissionSelector? selector, TypedAuthorizationRequest request, OperationDefinition operation)
    {
        var allowed = StaticAuthorityPolicy.Find(operation.Key.Value)!.Selectors;
        return selector switch
        {
            PermissionSelector.TerminalAll => allowed.Contains(AuthoritySelectorKind.TerminalAll),
            PermissionSelector.SingleRecord { Resource.IsValid: true } single => allowed.Contains(AuthoritySelectorKind.SingleRecord)
                && request.Target is not AuthorizationTarget.CollectionTarget && single.Resource == ReferenceFor(request.Target),
            _ => false
        };
    }

    private static bool MatchesHistoricalBasis(HistoricalResourceBasis? basis, AuthorityScopeReference scope, DateTimeOffset asOf) =>
        (basis, scope) switch
        {
            (HistoricalResourceBasis.AssociationSnapshot snapshot, AuthorityScopeReference.OrganizationTerminal organization) =>
                snapshot.AssociationId == organization.AssociationId && snapshot.OrganizationId == organization.OrganizationId
                && snapshot.TerminalId == organization.TerminalId && snapshot.AsOfUtc == asOf,
            (HistoricalResourceBasis.TerminalSnapshot snapshot, AuthorityScopeReference.Terminal terminal) =>
                snapshot.TerminalId == terminal.TerminalId && snapshot.AsOfUtc == asOf,
            _ => false
        };
}
