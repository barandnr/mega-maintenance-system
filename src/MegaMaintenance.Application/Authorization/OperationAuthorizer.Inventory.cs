using MegaMaintenance.Domain.Authorization;

namespace MegaMaintenance.Application.Authorization;

public sealed partial class OperationAuthorizer : IInventoryQueryPlanner
{
    public async Task<InventoryPlanResult> PlanInventoryAsync(InventoryQueryRequest request, DateTimeOffset observedAtUtc,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!InventoryQueryBinding.IsValid(request) || observedAtUtc == default || request.AsOfUtc > observedAtUtc)
            return new(AuthorizationDecision.Denied(AuthorizationReason.InvalidRequest));
        try
        {
            var operation = await catalog.FindAsync(request.Operation, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (operation is null || operation.Key != request.Operation) return new(AuthorizationDecision.Denied(AuthorizationReason.UnknownOperation));
            if (!MatchesInventoryOperation(operation, request)) return new(AuthorizationDecision.Denied(AuthorizationReason.InvalidRequest));
            var bound = new InventoryAuthorityRequest(request.Account, request.SessionId, request.Operation, request.ParentTerminalId, request.AsOfUtc);
            var evidence = await evidenceReader.ReadInventoryAsync(bound, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (evidence is null || evidence.Request != bound || evidence.Paths.IsDefault) return new(AuthorizationDecision.Unavailable());
            var paths = new List<InventoryPathPredicate>();
            var unavailable = false;
            foreach (var path in evidence.Paths)
            {
                var decision = EvaluateAuthorityPath(request.Account, operation, path, observedAtUtc, request.AsOfUtc, ResourceVisibility.SharedPhysical);
                unavailable |= decision.Outcome == AuthorizationOutcome.Unavailable;
                if (!decision.IsAllowed || !IsInventorySelector(path.PermissionGrant.Selector, operation)
                    || (request.ParentTerminalId is { } parent && path.TerminalGrant.Scope.TerminalId != parent)) continue;
                var asset = path.PermissionGrant.Selector is PermissionSelector.SingleRecord single ? single.Resource.Id : (Guid?)null;
                paths.Add(new(path.TerminalGrant.Scope.TerminalId, asset));
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (paths.Count != 0) return new(AuthorizationDecision.Allowed(), new(request, observedAtUtc, [.. paths.Distinct()]));
            return new(unavailable ? AuthorizationDecision.Unavailable() : AuthorizationDecision.Denied(AuthorizationReason.NoMatchingGrant));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new(AuthorizationDecision.Unavailable());
        }
    }

    private static bool MatchesInventoryOperation(OperationDefinition operation, InventoryQueryRequest request) =>
        operation.AccountKind == request.Account.AccountKind && operation.Visibility == ResourceVisibility.SharedPhysical
        && IsKnownTypedOperation(operation, AuthorityResourceKind.PhysicalAsset)
        && StaticAuthorityPolicy.Find(operation.Key.Value)!.TargetBinding == AuthorityTargetBinding.SingleRecord
        && (request.AsOfUtc is null
            ? operation.AccessMode == ResourceAccessMode.Current && operation.TypedMetadata is { TargetKind: AuthorizationTargetKind.Collection, Projection: AuthorityProjection.CurrentInventory }
            : operation.AccessMode == ResourceAccessMode.Historical && operation.TypedMetadata is { TargetKind: AuthorizationTargetKind.HistoricalSnapshot, Projection: AuthorityProjection.HistoricalInventorySnapshot });

    private static bool IsInventorySelector(PermissionSelector? selector, OperationDefinition operation)
    {
        var allowed = StaticAuthorityPolicy.Find(operation.Key.Value)!.Selectors;
        return selector switch
        {
            PermissionSelector.TerminalAll => allowed.Contains(AuthoritySelectorKind.TerminalAll),
            PermissionSelector.SingleRecord { Resource: ResourceReference.PhysicalAsset { IsValid: true } } => allowed.Contains(AuthoritySelectorKind.SingleRecord),
            _ => false
        };
    }
}
