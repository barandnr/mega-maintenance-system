using System.Collections.Immutable;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Domain.Identity;

namespace MegaMaintenance.UnitTests;

public sealed class InventoryQueryPlanTests
{
    [Fact]
    public async Task OneCompletePathProducesAnExactImmutableRowPredicate()
    {
        var scenario = new Scenario();
        var result = await scenario.Engine().PlanInventoryAsync(scenario.Request, scenario.Now);
        Assert.True(result.Decision.IsAllowed);
        var path = Assert.Single(result.Plan!.Paths);
        Assert.Equal(scenario.TerminalId, path.TerminalId);
        Assert.Null(path.AssetId);
        Assert.Equal(scenario.Request, result.Plan.Request);
        Assert.Equal(scenario.Now, result.Plan.ObservedAtUtc);
    }

    [Theory]
    [InlineData("account")]
    [InlineData("kind")]
    [InlineData("role")]
    [InlineData("scope")]
    [InlineData("membership")]
    [InlineData("membership-organization")]
    [InlineData("membership-revoked")]
    [InlineData("association")]
    [InlineData("association-terminal")]
    [InlineData("relationship")]
    [InlineData("relationship-scope")]
    [InlineData("grant-expired")]
    [InlineData("grant-revoked")]
    [InlineData("permission-parent")]
    [InlineData("operation")]
    [InlineData("permission-expired")]
    [InlineData("selector")]
    [InlineData("other-kind-selector")]
    [InlineData("source")]
    [InlineData("source-parent")]
    [InlineData("source-operation")]
    [InlineData("source-scope")]
    [InlineData("cyclic")]
    public async Task IncompleteOrMismatchedPathNeverProducesAPlan(string fault)
    {
        var scenario = new Scenario();
        var path = scenario.Path;
        path = fault switch
        {
            "account" => path with { TerminalGrant = path.TerminalGrant with { AccountId = Guid.NewGuid() } },
            "kind" => path with { TerminalGrant = path.TerminalGrant with { AccountKind = AccountKind.MegaPersonnel } },
            "role" => path with { TerminalGrant = path.TerminalGrant with { Role = BusinessRole.MegaAdmin } },
            "scope" => path with { TerminalGrant = path.TerminalGrant with { Scope = new AuthorityScopeReference.Terminal(Guid.Empty) } },
            "membership" => path with { Membership = null },
            "membership-organization" => path with { Membership = path.Membership! with { OrganizationId = Guid.NewGuid() } },
            "membership-revoked" => path with { Membership = path.Membership! with { IsRevoked = true } },
            "association" => path with { Association = null },
            "association-terminal" => path with { Association = path.Association! with { TerminalId = Guid.NewGuid() } },
            "relationship" => path with { Relationship = null },
            "relationship-scope" => path with { Relationship = path.Relationship! with { Scope = new AuthorityScopeReference.Terminal(scenario.TerminalId) } },
            "grant-expired" => path with { TerminalGrant = path.TerminalGrant with { Validity = new(scenario.Now.AddDays(-2), scenario.Now) } },
            "grant-revoked" => path with { TerminalGrant = path.TerminalGrant with { IsRevoked = true } },
            "permission-parent" => path with { PermissionGrant = path.PermissionGrant with { TerminalGrantId = Guid.NewGuid() } },
            "operation" => path with { PermissionGrant = path.PermissionGrant with { Operation = new("personnel.inventory.read") } },
            "permission-expired" => path with { PermissionGrant = path.PermissionGrant with { Validity = new(scenario.Now.AddDays(-2), scenario.Now) } },
            "selector" => path with { PermissionGrant = path.PermissionGrant with { Selector = null } },
            "other-kind-selector" => path with { PermissionGrant = path.PermissionGrant with { Selector = new PermissionSelector.SingleRecord(new ResourceReference.Terminal(scenario.TerminalId)) } },
            "source" => path with { Source = null },
            "source-parent" => path with { Source = path.Source! with { PermissionGrantId = Guid.NewGuid() } },
            "source-operation" => path with { Source = path.Source! with { Operation = new("personnel.inventory.read") } },
            "source-scope" => path with { Source = path.Source! with { Scope = new AuthorityScopeReference.Terminal(scenario.TerminalId) } },
            _ => path with { Source = path.Source! with { State = AuthoritySourceState.Cyclic } }
        };
        scenario.Paths = [path];
        var result = await scenario.Engine().PlanInventoryAsync(scenario.Request, scenario.Now);
        Assert.Equal(AuthorizationOutcome.Deny, result.Decision.Outcome);
        Assert.Null(result.Plan);
    }

    [Fact]
    public async Task TwoIncompletePathsCannotBeCombinedAndIndependentCompletePathsDoNotBroadenSelectors()
    {
        var scenario = new Scenario();
        var asset = Guid.NewGuid();
        var complete = scenario.Path;
        scenario.Paths = [complete with { Relationship = null }, complete with { Membership = null }];
        Assert.Null((await scenario.Engine().PlanInventoryAsync(scenario.Request, scenario.Now)).Plan);
        scenario.Paths = [complete with { PermissionGrant = complete.PermissionGrant with { Selector = new PermissionSelector.SingleRecord(new ResourceReference.PhysicalAsset(asset)) } }];
        var predicate = Assert.Single((await scenario.Engine().PlanInventoryAsync(scenario.Request, scenario.Now)).Plan!.Paths);
        Assert.Equal(asset, predicate.AssetId);
    }

    [Fact]
    public async Task HistoricalWindowIsSeparateFromLiveGrantValidityAndFutureAsOfIsRejected()
    {
        var scenario = new Scenario();
        scenario.UseHistory();
        Assert.NotNull((await scenario.Engine().PlanInventoryAsync(scenario.Request, scenario.Now)).Plan);
        scenario.Paths = [scenario.Path with { TerminalGrant = scenario.Path.TerminalGrant with { HistoricalWindow = new(scenario.Now.AddHours(-1), scenario.Now) } }];
        Assert.Null((await scenario.Engine().PlanInventoryAsync(scenario.Request, scenario.Now)).Plan);
        scenario.Request = scenario.Request with { AsOfUtc = scenario.Now.AddSeconds(1) };
        Assert.Equal(AuthorizationReason.InvalidRequest, (await scenario.Engine().PlanInventoryAsync(scenario.Request, scenario.Now)).Decision.Reason);
    }

    [Theory]
    [InlineData("before")]
    [InlineData("catalog")]
    [InlineData("reader")]
    public async Task CancellationAfterDependencyCompletionIsNeverAnAuthorizationResult(string boundary)
    {
        var scenario = new Scenario();
        using var source = new CancellationTokenSource();
        if (boundary == "before") source.Cancel();
        if (boundary == "catalog") scenario.AfterCatalog = source.Cancel;
        if (boundary == "reader") scenario.AfterReader = source.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scenario.Engine().PlanInventoryAsync(scenario.Request, scenario.Now, source.Token));
    }

    [Fact]
    public async Task MissingEvidenceAndUnavailableSourcesFailClosedWithoutLeakingErrors()
    {
        var scenario = new Scenario { MissingEvidence = true };
        Assert.Equal(AuthorizationOutcome.Unavailable, (await scenario.Engine().PlanInventoryAsync(scenario.Request, scenario.Now)).Decision.Outcome);
        scenario.MissingEvidence = false;
        scenario.Paths = [scenario.Path with { Source = scenario.Path.Source! with { State = AuthoritySourceState.Unavailable } }];
        Assert.Equal(AuthorizationOutcome.Unavailable, (await scenario.Engine().PlanInventoryAsync(scenario.Request, scenario.Now)).Decision.Outcome);
        scenario.AfterReader = () => throw new InvalidOperationException("synthetic-private-dependency-error");
        var result = await scenario.Engine().PlanInventoryAsync(scenario.Request, scenario.Now);
        Assert.Null(result.Plan);
        Assert.DoesNotContain("synthetic-private", result.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("request")]
    [InlineData("account")]
    [InlineData("inactive")]
    [InlineData("session")]
    [InlineData("filter")]
    [InlineData("asset")]
    [InlineData("terminal")]
    [InlineData("location")]
    [InlineData("position")]
    [InlineData("parent")]
    [InlineData("kind")]
    [InlineData("sort")]
    [InlineData("distinct")]
    [InlineData("small-page")]
    [InlineData("large-page")]
    [InlineData("detail")]
    [InlineData("search")]
    [InlineData("history-global")]
    public async Task InvalidInputsNeverProduceAPlan(string invalid)
    {
        var scenario = new Scenario();
        var request = scenario.Request;
        request = invalid switch
        {
            "request" => null!,
            "account" => request with { Account = null! },
            "inactive" => request with { Account = request.Account with { IsActive = false } },
            "session" => request with { SessionId = Guid.Empty },
            "filter" => request with { Filter = null! },
            "asset" => request with { Filter = new(AssetId: Guid.Empty) },
            "terminal" => request with { Filter = new(TerminalId: Guid.Empty) },
            "location" => request with { Filter = new(LocationId: Guid.Empty) },
            "position" => request with { Filter = new(PositionId: Guid.Empty) },
            "parent" => request with { ParentTerminalId = Guid.Empty },
            "kind" => request with { Kind = (InventoryReadKind)999 },
            "sort" => request with { Sort = (InventorySort)999 },
            "distinct" => request with { DistinctField = (InventoryDistinctField)999 },
            "small-page" => request with { PageSize = 0 },
            "large-page" => request with { PageSize = 101 },
            "detail" => request with { Kind = InventoryReadKind.Detail },
            "search" => request with { Kind = InventoryReadKind.Search },
            _ => request with { AsOfUtc = scenario.Now.AddDays(-1) }
        };
        var result = await scenario.Engine().PlanInventoryAsync(request, scenario.Now);
        Assert.Equal(AuthorizationReason.InvalidRequest, result.Decision.Reason);
        Assert.Null(result.Plan);
    }

    [Theory]
    [InlineData("resource")]
    [InlineData("projection")]
    [InlineData("target")]
    [InlineData("kind")]
    [InlineData("visibility")]
    [InlineData("mode")]
    [InlineData("missing")]
    public async Task CatalogMetadataCannotOpenPrivateOrUnknownQueries(string mismatch)
    {
        var scenario = new Scenario();
        scenario.TransformCatalog = definition => mismatch switch
        {
            "resource" => definition with { TypedMetadata = definition.TypedMetadata! with { ResourceKind = AuthorityResourceKind.Terminal } },
            "projection" => definition with { TypedMetadata = definition.TypedMetadata! with { Projection = AuthorityProjection.AuthorizationControl } },
            "target" => definition with { TypedMetadata = definition.TypedMetadata! with { TargetKind = AuthorizationTargetKind.ParentCreate } },
            "kind" => definition with { AccountKind = AccountKind.MegaPersonnel },
            "visibility" => definition with { Visibility = ResourceVisibility.OrganizationPrivate },
            "mode" => definition with { AccessMode = ResourceAccessMode.Historical },
            _ => null
        };
        var result = await scenario.Engine().PlanInventoryAsync(scenario.Request, scenario.Now);
        Assert.Equal(AuthorizationOutcome.Deny, result.Decision.Outcome);
        Assert.Null(result.Plan);
    }

    private sealed class Scenario : IOperationCatalog, IAuthorizationEvidenceReader
    {
        internal DateTimeOffset Now { get; } = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);
        internal Guid TerminalId { get; } = Guid.NewGuid();
        internal InventoryQueryRequest Request { get; set; }
        internal ImmutableArray<CompleteAuthorityPath> Paths { get; set; }
        internal CompleteAuthorityPath Path => Paths[0];
        internal Action? AfterCatalog { get; set; }
        internal Action? AfterReader { get; set; }
        internal bool MissingEvidence { get; set; }
        internal Func<OperationDefinition, OperationDefinition?>? TransformCatalog { get; set; }
        internal Scenario()
        {
            Request = new(new(Guid.NewGuid(), AccountKind.Customer, true, true), Guid.NewGuid(), new("customer.inventory.read"), InventoryReadKind.List, new());
            var period = new AuthorityPeriod(Now.AddDays(-10), Now.AddDays(1));
            var scope = new AuthorityScopeReference.OrganizationTerminal(Guid.NewGuid(), TerminalId, Guid.NewGuid());
            var grant = new TerminalAuthorityGrant(Guid.NewGuid(), Request.Account.UserId, AccountKind.Customer,
                BusinessRole.CustomerTerminalEmployee, scope, ResourceAccessMode.Current, period, false);
            var permission = new PermissionAuthorityGrant(Guid.NewGuid(), grant.Id, Request.Operation, new PermissionSelector.TerminalAll(), period, false);
            Paths = [new(grant, permission, new(Request.Account.UserId, scope.OrganizationId, period, false),
                new(scope.AssociationId, scope.OrganizationId, TerminalId, period), new(scope, period),
                new(grant.Id, permission.Id, Request.Operation, scope, period, AuthoritySourceState.Live))];
        }
        internal void UseHistory()
        {
            Request = Request with { Operation = new("customer.inventory.history.read"), AsOfUtc = Now.AddDays(-1), ParentTerminalId = TerminalId };
            Paths = [Path with
            {
                TerminalGrant = Path.TerminalGrant with { AccessMode = ResourceAccessMode.Historical, HistoricalWindow = new(Now.AddDays(-2), Now) },
                PermissionGrant = Path.PermissionGrant with { Operation = Request.Operation },
                Source = Path.Source! with { Operation = Request.Operation }
            }];
        }
        internal OperationAuthorizer Engine() => new(this, this, TimeProvider.System);
        public Task<OperationDefinition?> FindAsync(OperationKey operation, CancellationToken cancellationToken = default)
        {
            AfterCatalog?.Invoke();
            var history = Request.AsOfUtc is not null;
            var definition = new OperationDefinition(operation, Request.Account.AccountKind, ResourceVisibility.SharedPhysical,
                history ? ResourceAccessMode.Historical : ResourceAccessMode.Current)
            {
                TypedMetadata = new(AuthorityResourceKind.PhysicalAsset, history ? AuthorizationTargetKind.HistoricalSnapshot : AuthorizationTargetKind.Collection,
                history ? AuthorityProjection.HistoricalInventorySnapshot : AuthorityProjection.CurrentInventory)
            };
            return Task.FromResult(TransformCatalog is null ? definition : TransformCatalog(definition));
        }
        public Task<AuthorizationEvidence?> ReadAsync(Guid userId, Guid resourceId, CancellationToken cancellationToken = default) => throw new InvalidOperationException("No GUID fallback.");
        public Task<InventoryAuthorityEvidence?> ReadInventoryAsync(InventoryAuthorityRequest request, CancellationToken cancellationToken = default)
        {
            AfterReader?.Invoke();
            return Task.FromResult<InventoryAuthorityEvidence?>(MissingEvidence ? null : new(request, Paths));
        }
    }
}
