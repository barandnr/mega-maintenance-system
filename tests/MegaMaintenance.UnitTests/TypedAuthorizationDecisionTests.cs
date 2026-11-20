using System.Collections.Immutable;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Domain.Identity;
using MegaMaintenance.Infrastructure.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace MegaMaintenance.UnitTests;

// All positive evidence below is synthetic. No database/business relationship is verified by these tests.
public sealed class TypedAuthorizationDecisionTests
{
    [Theory]
    [InlineData(AuthorityResourceKind.Terminal)]
    [InlineData(AuthorityResourceKind.Location)]
    [InlineData(AuthorityResourceKind.FunctionalPosition)]
    [InlineData(AuthorityResourceKind.PhysicalAsset)]
    public async Task CompleteSyntheticPathAllowsEachApprovedCurrentKind(AuthorityResourceKind kind)
    {
        var scenario = new Scenario();
        scenario.SetTarget(new AuthorizationTarget.Current(Reference(kind, scenario.TerminalId)));
        var engine = scenario.Engine();
        Assert.True((await engine.AuthorizeTypedAsync(scenario.Request)).IsAllowed);
        scenario.Paths = [];
        Assert.Equal(AuthorizationReason.NoMatchingGrant, (await engine.AuthorizeTypedAsync(scenario.Request)).Reason);
        Assert.Equal(2, scenario.TypedReads);
        Assert.Equal(0, scenario.LegacyReads);
    }

    [Theory]
    [InlineData("metadata-kind")]
    [InlineData("evidence-kind")]
    [InlineData("selector-kind")]
    public async Task IdenticalGuidDoesNotMakeDifferentResourceKindsInterchangeable(string mismatch)
    {
        var scenario = new Scenario();
        var assetTarget = scenario.Request.Target;
        var assetSelector = new PermissionSelector.SingleRecord(((AuthorizationTarget.Current)assetTarget).Resource);
        scenario.SetTarget(new AuthorizationTarget.Current(new ResourceReference.Location(scenario.AssetId)));
        if (mismatch == "metadata-kind")
            scenario.Definition = scenario.Definition! with { TypedMetadata = scenario.Definition.TypedMetadata! with { ResourceKind = AuthorityResourceKind.PhysicalAsset } };
        else if (mismatch == "evidence-kind") scenario.Resource = scenario.Resource with { Target = assetTarget };
        else scenario.Path = scenario.Path with { PermissionGrant = scenario.Path.PermissionGrant with { Selector = assetSelector } };
        Assert.Equal(AuthorizationOutcome.Deny, (await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).Outcome);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoricalRevisionRequiresFullCompositeIdentityAndExactSelector(bool position)
    {
        var scenario = new Scenario();
        var id = Guid.NewGuid();
        var reference = position ? (ResourceReference)new ResourceReference.PositionRevision(scenario.TerminalId, id, 2)
            : new ResourceReference.LocationRevision(scenario.TerminalId, id, 2);
        scenario.UseHistory(reference);
        scenario.Path = scenario.Path with { PermissionGrant = scenario.Path.PermissionGrant with { Selector = new PermissionSelector.SingleRecord(reference) } };
        Assert.True((await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).IsAllowed);
        var otherRevision = position ? (ResourceReference)new ResourceReference.PositionRevision(scenario.TerminalId, id, 3)
            : new ResourceReference.LocationRevision(scenario.TerminalId, id, 3);
        scenario.Path = scenario.Path with { PermissionGrant = scenario.Path.PermissionGrant with { Selector = new PermissionSelector.SingleRecord(otherRevision) } };
        Assert.False((await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).IsAllowed);
    }

    [Fact]
    public async Task SingleRecordSelectorAllowsOnlyItsExactTypedCurrentResource()
    {
        var scenario = new Scenario();
        scenario.Path = scenario.Path with
        {
            PermissionGrant = scenario.Path.PermissionGrant with
            { Selector = new PermissionSelector.SingleRecord(new ResourceReference.PhysicalAsset(scenario.AssetId)) }
        };
        Assert.True((await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).IsAllowed);
        Assert.True(new ResourceReference.PositionRevision(scenario.TerminalId, Guid.NewGuid(), (long)int.MaxValue + 1).IsValid);
        Assert.True(new ResourceReference.LocationRevision(scenario.TerminalId, Guid.NewGuid(), long.MaxValue).IsValid);
    }

    [Theory]
    [InlineData("terminal")]
    [InlineData("id")]
    [InlineData("revision")]
    [InlineData("negative-revision")]
    public async Task IncompleteLocationAndPositionRevisionIdentitiesDenyBeforeReadingEvidence(string missing)
    {
        var scenario = new Scenario();
        var terminal = missing == "terminal" ? Guid.Empty : scenario.TerminalId;
        var id = missing == "id" ? Guid.Empty : Guid.NewGuid();
        var revision = missing == "revision" ? 0 : missing == "negative-revision" ? -1 : 1;
        ResourceReference[] references = [new ResourceReference.LocationRevision(terminal, id, revision), new ResourceReference.PositionRevision(terminal, id, revision)];
        foreach (var reference in references)
        {
            scenario.UseHistory(reference);
            Assert.Equal(AuthorizationReason.InvalidRequest, (await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).Reason);
        }
        Assert.Equal(0, scenario.TypedReads);
    }

    [Theory]
    [InlineData("current-revision")]
    [InlineData("create-revision")]
    [InlineData("null-target")]
    [InlineData("null-reference")]
    [InlineData("empty-id")]
    [InlineData("collection-kind")]
    [InlineData("collection-parent")]
    [InlineData("create-empty")]
    [InlineData("null-account")]
    [InlineData("session")]
    [InlineData("operation")]
    [InlineData("request")]
    public async Task MalformedTypedRequestsHaveNoDependencySideEffects(string invalid)
    {
        var scenario = new Scenario();
        var revision = new ResourceReference.PositionRevision(scenario.TerminalId, Guid.NewGuid(), 1);
        var request = invalid switch
        {
            "current-revision" => scenario.Request with { Target = new AuthorizationTarget.Current(revision) },
            "create-revision" => scenario.Request with { Target = new AuthorizationTarget.ParentCreate(revision) },
            "null-target" => scenario.Request with { Target = null! },
            "null-reference" => scenario.Request with { Target = new AuthorizationTarget.Current(null!) },
            "empty-id" => scenario.Request with { Target = new AuthorizationTarget.Current(new ResourceReference.AssetInstallation(Guid.Empty)) },
            "collection-kind" => scenario.Request with { Target = new AuthorizationTarget.CollectionTarget((AuthorityResourceKind)99) },
            "collection-parent" => scenario.Request with { Target = new AuthorizationTarget.CollectionTarget(AuthorityResourceKind.Location, new(Guid.Empty)) },
            "create-empty" => scenario.Request with { Target = new AuthorizationTarget.ParentCreate(new ResourceReference.Terminal(Guid.Empty)) },
            "null-account" => scenario.Request with { Account = null! },
            "session" => scenario.Request with { SessionId = Guid.Empty },
            "operation" => scenario.Request with { Operation = default },
            _ => null!
        };
        Assert.Equal(AuthorizationReason.InvalidRequest, (await scenario.Engine().AuthorizeTypedAsync(request)).Reason);
        Assert.Equal(0, scenario.CatalogReads);
        Assert.Equal(0, scenario.TypedReads);
    }

    [Theory]
    [InlineData("user")]
    [InlineData("inactive")]
    [InlineData("session")]
    [InlineData("kind")]
    public async Task InvalidAccountFactsCannotBeReplacedByEligibleRole(string invalid)
    {
        var scenario = new Scenario();
        var account = scenario.Request.Account;
        scenario.Request = scenario.Request with
        {
            Account = invalid switch
            {
                "user" => account with { UserId = Guid.Empty },
                "inactive" => account with { IsActive = false },
                "session" => account with { HasValidSession = false },
                _ => account with { AccountKind = (AccountKind)99 }
            }
        };
        Assert.Equal(AuthorizationReason.InvalidAccount, (await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).Reason);
        Assert.Equal(0, scenario.CatalogReads);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("other-key")]
    [InlineData("kind")]
    [InlineData("no-metadata")]
    [InlineData("target-kind")]
    [InlineData("projection")]
    [InlineData("mode")]
    [InlineData("visibility")]
    [InlineData("policy-kind")]
    [InlineData("unknown-policy")]
    public async Task UntrustedOrInapplicableOperationMetadataDeniesBeforeEvidence(string invalid)
    {
        var scenario = new Scenario();
        var definition = scenario.Definition!;
        scenario.Definition = invalid switch
        {
            "missing" => null,
            "other-key" => definition with { Key = new("other.operation") },
            "kind" => definition with { AccountKind = AccountKind.MegaPersonnel },
            "no-metadata" => definition with { TypedMetadata = null },
            "target-kind" => definition with { TypedMetadata = definition.TypedMetadata! with { TargetKind = AuthorizationTargetKind.Collection } },
            "projection" => definition with { TypedMetadata = definition.TypedMetadata! with { Projection = AuthorityProjection.InventoryMutation } },
            "mode" => definition with { AccessMode = ResourceAccessMode.Historical },
            "visibility" => definition with { Visibility = ResourceVisibility.OrganizationPrivate },
            "policy-kind" => definition with { Key = new("personnel.inventory.read") },
            "unknown-policy" => definition with { Key = new("provider.inventory.read") },
            _ => throw new InvalidOperationException()
        };
        if (invalid is "policy-kind" or "unknown-policy") scenario.Request = scenario.Request with { Operation = scenario.Definition!.Key };
        Assert.Equal(AuthorizationOutcome.Deny, (await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).Outcome);
        Assert.Equal(0, scenario.TypedReads);
    }

    [Fact]
    public async Task FutureAsOfDeniesBeforeEvidenceButDecisionInstantIsAllowed()
    {
        var scenario = new Scenario();
        scenario.UseHistory(new ResourceReference.AssetInstallation(Guid.NewGuid()), scenario.Now.AddTicks(1));
        Assert.Equal(AuthorizationReason.InvalidRequest, (await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).Reason);
        Assert.Equal(0, scenario.TypedReads);
        scenario.UseHistory(new ResourceReference.AssetInstallation(Guid.NewGuid()), scenario.Now);
        Assert.True((await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).IsAllowed);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("context")]
    [InlineData("no-open")]
    public async Task KnownResourceAbsenceAndScopeMismatchDeny(string status)
    {
        var scenario = new Scenario
        {
            Resolution = status switch
            {
                "missing" => new ResourceResolution.Missing(),
                "context" => new ResourceResolution.ContextMismatch(),
                _ => new ResourceResolution.NoOpenInstallation()
            }
        };
        Assert.Equal(AuthorizationReason.InvalidResource, (await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).Reason);
    }

    [Theory]
    [InlineData("multiple-open")]
    [InlineData("broken-reference")]
    [InlineData("unavailable")]
    [InlineData("null-resolution")]
    [InlineData("null-found")]
    [InlineData("no-installation-proof")]
    [InlineData("wrong-installation-asset")]
    [InlineData("wrong-installation-terminal")]
    [InlineData("empty-installation-id")]
    [InlineData("empty-terminal")]
    public async Task IntegrityAndDependencyFailuresAreUnavailableWithoutInternalDetails(string status)
    {
        var scenario = new Scenario();
        var resource = scenario.Resource;
        scenario.Resolution = status switch
        {
            "multiple-open" => new ResourceResolution.MultipleOpenInstallations(),
            "broken-reference" => new ResourceResolution.BrokenRequiredReference(),
            "unavailable" => new ResourceResolution.Unavailable(),
            "null-resolution" => null!,
            "null-found" => new ResourceResolution.Found(null!),
            "no-installation-proof" => new ResourceResolution.Found(resource with { CurrentInstallation = null }),
            "wrong-installation-asset" => new ResourceResolution.Found(resource with { CurrentInstallation = resource.CurrentInstallation! with { AssetId = Guid.NewGuid() } }),
            "wrong-installation-terminal" => new ResourceResolution.Found(resource with { CurrentInstallation = resource.CurrentInstallation! with { TerminalId = Guid.NewGuid() } }),
            "empty-terminal" => new ResourceResolution.Found(resource with { TerminalId = Guid.Empty }),
            _ => new ResourceResolution.Found(resource with { CurrentInstallation = resource.CurrentInstallation! with { InstallationId = Guid.Empty } })
        };
        var decision = await scenario.Engine().AuthorizeTypedAsync(scenario.Request);
        Assert.Equal(AuthorizationDecision.Unavailable(), decision);
        Assert.DoesNotContain(scenario.TerminalId.ToString(), decision.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(status, decision.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("request-user")]
    [InlineData("request-session")]
    [InlineData("request-target")]
    [InlineData("null-evidence")]
    [InlineData("default-paths")]
    [InlineData("catalog-error")]
    [InlineData("reader-error")]
    public async Task UnboundOrUnavailableEvidenceNeverFallsBackToLegacyGuidReader(string failure)
    {
        var scenario = new Scenario();
        scenario.EvidenceRequest = failure switch
        {
            "request-user" => scenario.Request with { Account = scenario.Request.Account with { UserId = Guid.NewGuid() } },
            "request-session" => scenario.Request with { SessionId = Guid.NewGuid() },
            "request-target" => scenario.Request with { Target = new AuthorizationTarget.Current(new ResourceReference.Location(scenario.AssetId)) },
            _ => null
        };
        scenario.Fault = failure;
        if (failure == "default-paths") scenario.Paths = default;
        Assert.Equal(AuthorizationDecision.Unavailable(), await scenario.Engine().AuthorizeTypedAsync(scenario.Request));
        Assert.Equal(0, scenario.LegacyReads);
    }

    [Theory]
    [InlineData("terminal-target")]
    [InlineData("revision-terminal")]
    [InlineData("parent-terminal")]
    [InlineData("target")]
    [InlineData("visibility")]
    [InlineData("unknown-visibility")]
    [InlineData("current-with-history-basis")]
    public async Task ResolvedContextMustMatchTypedRequestAndTrustedVisibility(string mismatch)
    {
        var scenario = new Scenario();
        if (mismatch == "terminal-target") scenario.SetTarget(new AuthorizationTarget.Current(new ResourceReference.Terminal(Guid.NewGuid())));
        else if (mismatch == "parent-terminal") scenario.SetTarget(new AuthorizationTarget.CollectionTarget(AuthorityResourceKind.PhysicalAsset, new(Guid.NewGuid())));
        else if (mismatch == "revision-terminal") scenario.UseHistory(new ResourceReference.LocationRevision(Guid.NewGuid(), Guid.NewGuid(), 1));
        else scenario.Resource = mismatch switch
        {
            "target" => scenario.Resource with { Target = new AuthorizationTarget.Current(new ResourceReference.Location(Guid.NewGuid())) },
            "visibility" => scenario.Resource with { Visibility = ResourceVisibility.OrganizationPrivate },
            "unknown-visibility" => scenario.Resource with { Visibility = ResourceVisibility.Unknown },
            _ => scenario.Resource with { HistoricalBasis = new HistoricalResourceBasis.TerminalSnapshot(scenario.TerminalId, scenario.Now) }
        };
        Assert.Equal(AuthorizationOutcome.Deny, (await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).Outcome);
    }

    [Theory]
    [InlineData("path")]
    [InlineData("terminal-grant")]
    [InlineData("permission")]
    [InlineData("grant-id")]
    [InlineData("account")]
    [InlineData("kind")]
    [InlineData("role")]
    [InlineData("scope")]
    [InlineData("invalid-scope")]
    [InlineData("terminal")]
    [InlineData("mode")]
    [InlineData("revoked-grant")]
    [InlineData("expired-grant")]
    [InlineData("future-grant")]
    [InlineData("permission-id")]
    [InlineData("permission-binding")]
    [InlineData("operation")]
    [InlineData("revoked-permission")]
    [InlineData("expired-permission")]
    [InlineData("selector-missing")]
    [InlineData("selector-record")]
    [InlineData("selector-invalid")]
    [InlineData("membership")]
    [InlineData("membership-user")]
    [InlineData("membership-organization")]
    [InlineData("membership-revoked")]
    [InlineData("membership-expired")]
    [InlineData("association")]
    [InlineData("association-id")]
    [InlineData("association-organization")]
    [InlineData("association-terminal")]
    [InlineData("association-ended")]
    [InlineData("relationship")]
    [InlineData("relationship-scope")]
    [InlineData("relationship-period")]
    [InlineData("source")]
    [InlineData("source-grant")]
    [InlineData("source-permission")]
    [InlineData("source-operation")]
    [InlineData("source-scope")]
    [InlineData("source-expired")]
    [InlineData("source-unverified")]
    [InlineData("source-incomplete")]
    [InlineData("source-revoked")]
    [InlineData("source-cyclic")]
    [InlineData("current-history-window")]
    public async Task RemovingAnySinglePathProofDeniesWithoutCombiningOtherFacts(string missing)
    {
        var scenario = new Scenario();
        var path = scenario.Path;
        var grant = path.TerminalGrant;
        var permission = path.PermissionGrant;
        var expired = new AuthorityPeriod(scenario.Now.AddDays(-1), scenario.Now);
        scenario.Path = missing switch
        {
            "path" => null!,
            "terminal-grant" => path with { TerminalGrant = null! },
            "permission" => path with { PermissionGrant = null! },
            "grant-id" => path with { TerminalGrant = grant with { Id = Guid.Empty } },
            "account" => path with { TerminalGrant = grant with { AccountId = Guid.NewGuid() } },
            "kind" => path with { TerminalGrant = grant with { AccountKind = AccountKind.MegaPersonnel } },
            "role" => path with { TerminalGrant = grant with { Role = BusinessRole.MegaAdmin } },
            "scope" => path with { TerminalGrant = grant with { Scope = null! } },
            "invalid-scope" => path with { TerminalGrant = grant with { Scope = new AuthorityScopeReference.OrganizationTerminal(Guid.Empty, scenario.TerminalId, Guid.NewGuid()) } },
            "terminal" => path with { TerminalGrant = grant with { Scope = new AuthorityScopeReference.Terminal(Guid.NewGuid()) } },
            "mode" => path with { TerminalGrant = grant with { AccessMode = ResourceAccessMode.Historical } },
            "revoked-grant" => path with { TerminalGrant = grant with { IsRevoked = true } },
            "expired-grant" => path with { TerminalGrant = grant with { Validity = expired } },
            "future-grant" => path with { TerminalGrant = grant with { Validity = new(scenario.Now.AddTicks(1), null) } },
            "permission-id" => path with { PermissionGrant = permission with { Id = Guid.Empty } },
            "permission-binding" => path with { PermissionGrant = permission with { TerminalGrantId = Guid.NewGuid() } },
            "operation" => path with { PermissionGrant = permission with { Operation = new("customer.inventory.history.read") } },
            "revoked-permission" => path with { PermissionGrant = permission with { IsRevoked = true } },
            "expired-permission" => path with { PermissionGrant = permission with { Validity = expired } },
            "selector-missing" => path with { PermissionGrant = permission with { Selector = null } },
            "selector-record" => path with { PermissionGrant = permission with { Selector = new PermissionSelector.SingleRecord(new ResourceReference.PhysicalAsset(Guid.NewGuid())) } },
            "selector-invalid" => path with { PermissionGrant = permission with { Selector = new PermissionSelector.SingleRecord(new ResourceReference.PhysicalAsset(Guid.Empty)) } },
            "membership" => path with { Membership = null },
            "membership-user" => path with { Membership = path.Membership! with { AccountId = Guid.NewGuid() } },
            "membership-organization" => path with { Membership = path.Membership! with { OrganizationId = Guid.NewGuid() } },
            "membership-revoked" => path with { Membership = path.Membership! with { IsRevoked = true } },
            "membership-expired" => path with { Membership = path.Membership! with { Validity = expired } },
            "association" => path with { Association = null },
            "association-id" => path with { Association = path.Association! with { Id = Guid.NewGuid() } },
            "association-organization" => path with { Association = path.Association! with { OrganizationId = Guid.NewGuid() } },
            "association-terminal" => path with { Association = path.Association! with { TerminalId = Guid.NewGuid() } },
            "association-ended" => path with { Association = path.Association! with { Period = expired } },
            "relationship" => path with { Relationship = null },
            "relationship-scope" => path with { Relationship = path.Relationship! with { Scope = new AuthorityScopeReference.Terminal(scenario.TerminalId) } },
            "relationship-period" => path with { Relationship = path.Relationship! with { CoveredPeriod = expired } },
            "source" => path with { Source = null },
            "source-grant" => path with { Source = path.Source! with { TerminalGrantId = Guid.NewGuid() } },
            "source-permission" => path with { Source = path.Source! with { PermissionGrantId = Guid.NewGuid() } },
            "source-operation" => path with { Source = path.Source! with { Operation = new("other.read") } },
            "source-scope" => path with { Source = path.Source! with { Scope = new AuthorityScopeReference.Terminal(scenario.TerminalId) } },
            "source-expired" => path with { Source = path.Source! with { Validity = expired } },
            "source-unverified" => path with { Source = path.Source! with { State = AuthoritySourceState.Unverified } },
            "source-incomplete" => path with { Source = path.Source! with { State = AuthoritySourceState.Incomplete } },
            "source-revoked" => path with { Source = path.Source! with { State = AuthoritySourceState.Revoked } },
            "source-cyclic" => path with { Source = path.Source! with { State = AuthoritySourceState.Cyclic } },
            _ => path with { TerminalGrant = grant with { HistoricalWindow = new(scenario.Now.AddDays(-1), scenario.Now.AddDays(1)) } }
        };
        Assert.Equal(AuthorizationReason.NoMatchingGrant, (await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).Reason);
    }

    [Fact]
    public async Task TwoIncompletePathsCannotSplicePermissionAndScopeButOneCompletePathCanAllow()
    {
        var scenario = new Scenario();
        var complete = scenario.Path;
        scenario.Paths = [
            complete with { TerminalGrant = complete.TerminalGrant with { Scope = new AuthorityScopeReference.Terminal(Guid.NewGuid()) } },
            complete with { PermissionGrant = complete.PermissionGrant with { TerminalGrantId = Guid.NewGuid() } },
            complete with { Relationship = null }
        ];
        Assert.False((await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).IsAllowed);
        scenario.Paths = [.. scenario.Paths, complete];
        Assert.True((await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).IsAllowed);
    }

    [Fact]
    public async Task UnavailableSourceIsNotAllowAndDoesNotInvalidateAnIndependentCompletePath()
    {
        var scenario = new Scenario();
        var complete = scenario.Path;
        scenario.Path = complete with { Source = complete.Source! with { State = AuthoritySourceState.Unavailable } };
        Assert.Equal(AuthorizationDecision.Unavailable(), await scenario.Engine().AuthorizeTypedAsync(scenario.Request));
        scenario.Paths = [.. scenario.Paths, complete];
        Assert.True((await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).IsAllowed);
    }

    [Theory]
    [InlineData("window-missing")]
    [InlineData("window-open")]
    [InlineData("window-before")]
    [InlineData("window-end")]
    [InlineData("basis-missing")]
    [InlineData("basis-terminal")]
    [InlineData("basis-association")]
    [InlineData("basis-organization")]
    [InlineData("basis-time")]
    [InlineData("basis-wrong-kind")]
    public async Task HistoricalWindowAndAssociationBasisCannotBeSubstituted(string invalid)
    {
        var scenario = new Scenario();
        scenario.UseHistory(new ResourceReference.PhysicalAsset(scenario.AssetId));
        var asOf = ((AuthorizationTarget.HistoricalSnapshot)scenario.Request.Target).AsOfUtc;
        var grant = scenario.Path.TerminalGrant;
        if (invalid.StartsWith("window", StringComparison.Ordinal)) scenario.Path = scenario.Path with
        {
            TerminalGrant = grant with
            {
                HistoricalWindow = invalid switch
                {
                    "window-missing" => null,
                    "window-open" => new AuthorityPeriod(asOf.AddDays(-1), null),
                    "window-before" => new AuthorityPeriod(asOf.AddTicks(1), scenario.Now),
                    _ => new AuthorityPeriod(asOf.AddDays(-1), asOf)
                }
            }
        };
        else
        {
            var basis = (HistoricalResourceBasis.AssociationSnapshot)scenario.Resource.HistoricalBasis!;
            scenario.Resource = scenario.Resource with
            {
                HistoricalBasis = invalid switch
                {
                    "basis-missing" => null,
                    "basis-terminal" => basis with { TerminalId = Guid.NewGuid() },
                    "basis-association" => basis with { AssociationId = Guid.NewGuid() },
                    "basis-organization" => basis with { OrganizationId = Guid.NewGuid() },
                    "basis-time" => basis with { AsOfUtc = asOf.AddTicks(1) },
                    _ => new HistoricalResourceBasis.TerminalSnapshot(scenario.TerminalId, asOf)
                }
            };
        }
        Assert.False((await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).IsAllowed);
    }

    [Fact]
    public async Task HistoricalAssociationMayHaveEndedButMembershipAndGrantMustBeLiveNow()
    {
        var scenario = new Scenario();
        scenario.UseHistory(new ResourceReference.PhysicalAsset(scenario.AssetId));
        scenario.Path = scenario.Path with { Association = scenario.Path.Association! with { Period = new(scenario.Now.AddDays(-10), scenario.Now) } };
        Assert.True((await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).IsAllowed);
        scenario.Path = scenario.Path with { Membership = scenario.Path.Membership! with { IsRevoked = true } };
        Assert.False((await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).IsAllowed);
    }

    [Fact]
    public async Task CurrentAndHistoricalModeCannotSubstituteForEachOther()
    {
        var scenario = new Scenario();
        var currentGrant = scenario.Path.TerminalGrant;
        scenario.UseHistory(new ResourceReference.PhysicalAsset(scenario.AssetId));
        scenario.Path = scenario.Path with { TerminalGrant = currentGrant };
        Assert.False((await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).IsAllowed);
        scenario = new Scenario();
        scenario.Path = scenario.Path with { TerminalGrant = scenario.Path.TerminalGrant with { AccessMode = ResourceAccessMode.Historical } };
        Assert.False((await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).IsAllowed);
    }

    [Fact]
    public async Task CollectionAndParentCreateHaveDistinctMetadataAndDoNotWidenSingleRecordSelectors()
    {
        var scenario = new Scenario();
        scenario.SetTarget(new AuthorizationTarget.CollectionTarget(AuthorityResourceKind.PhysicalAsset, new(scenario.TerminalId)));
        Assert.True((await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).IsAllowed);
        scenario.Path = scenario.Path with { PermissionGrant = scenario.Path.PermissionGrant with { Selector = new PermissionSelector.SingleRecord(new ResourceReference.PhysicalAsset(scenario.AssetId)) } };
        Assert.False((await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).IsAllowed);
        scenario = new Scenario();
        scenario.UsePersonnel();
        scenario.SetOperation("personnel.location.create", ResourceVisibility.SharedPhysical, ResourceAccessMode.Current);
        scenario.SetTarget(new AuthorizationTarget.ParentCreate(new ResourceReference.Terminal(scenario.TerminalId)), AuthorityProjection.InventoryMutation);
        Assert.True((await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).IsAllowed);
        scenario.Request = scenario.Request with { Target = new AuthorizationTarget.Current(new ResourceReference.Terminal(scenario.TerminalId)) };
        Assert.False((await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).IsAllowed);
    }

    [Fact]
    public async Task TerminalPersonnelHistoryUsesTerminalBasisWithoutInventingCustomerAssociation()
    {
        var scenario = new Scenario();
        scenario.UsePersonnel();
        scenario.UseHistory(new ResourceReference.AssetInstallation(Guid.NewGuid()));
        var asOf = ((AuthorizationTarget.HistoricalSnapshot)scenario.Request.Target).AsOfUtc;
        scenario.Resource = scenario.Resource with { HistoricalBasis = new HistoricalResourceBasis.TerminalSnapshot(scenario.TerminalId, asOf) };
        Assert.True((await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).IsAllowed);
        Assert.Null(scenario.Path.Association);
        Assert.Null(scenario.Path.Membership);
        scenario.Path = scenario.Path with { Relationship = null };
        Assert.False((await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).IsAllowed);
    }

    [Theory]
    [InlineData("customer-terminal-scope")]
    [InlineData("personnel-membership")]
    [InlineData("personnel-association")]
    [InlineData("private-terminal-scope")]
    [InlineData("ineligible-role")]
    [InlineData("restricted-selector")]
    public async Task ScopeRoleAndSelectorShapeCannotBypassStaticUpperBounds(string invalid)
    {
        var scenario = new Scenario();
        if (invalid == "customer-terminal-scope")
            scenario.Path = scenario.Path with { TerminalGrant = scenario.Path.TerminalGrant with { Scope = new AuthorityScopeReference.Terminal(scenario.TerminalId) }, Relationship = new(new AuthorityScopeReference.Terminal(scenario.TerminalId), scenario.Period) };
        else
        {
            var customerPath = scenario.Path;
            scenario.UsePersonnel();
            if (invalid == "personnel-membership") scenario.Path = scenario.Path with { Membership = customerPath.Membership };
            else if (invalid == "personnel-association") scenario.Path = scenario.Path with { Association = customerPath.Association };
            else
            {
                scenario.SetOperation("personnel.authorization.manage", ResourceVisibility.MegaInternal, ResourceAccessMode.Current);
                scenario.SetTarget(new AuthorizationTarget.Current(new ResourceReference.Terminal(scenario.TerminalId)), AuthorityProjection.AuthorizationControl);
                scenario.Resource = scenario.Resource with { Visibility = invalid == "private-terminal-scope" ? ResourceVisibility.OrganizationPrivate : ResourceVisibility.MegaInternal };
                if (invalid == "private-terminal-scope") scenario.Definition = scenario.Definition! with { Visibility = ResourceVisibility.OrganizationPrivate };
                if (invalid == "ineligible-role") scenario.Path = scenario.Path with { TerminalGrant = scenario.Path.TerminalGrant with { Role = BusinessRole.MegaFieldTechnicalService } };
                if (invalid == "restricted-selector") scenario.Path = scenario.Path with { PermissionGrant = scenario.Path.PermissionGrant with { Selector = new PermissionSelector.SingleRecord(new ResourceReference.Terminal(scenario.TerminalId)) } };
            }
        }
        Assert.False((await scenario.Engine().AuthorizeTypedAsync(scenario.Request)).IsAllowed);
    }

    [Theory]
    [InlineData("before")]
    [InlineData("catalog")]
    [InlineData("reader")]
    [InlineData("after-catalog")]
    [InlineData("after-reader")]
    public async Task CancellationIsNeverTranslatedIntoAnAuthorizationDecision(string when)
    {
        var scenario = new Scenario();
        using var cancellation = new CancellationTokenSource();
        if (when == "before") cancellation.Cancel();
        if (when is "catalog" or "reader") scenario.Fault = "cancel-" + when;
        if (when == "after-catalog") scenario.AfterCatalog = cancellation.Cancel;
        if (when == "after-reader") scenario.AfterReader = cancellation.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scenario.Engine().AuthorizeTypedAsync(scenario.Request, cancellation.Token));
    }

    [Fact]
    public async Task ExistingClosedReaderHasNoTypedFallbackEvenWhenCalledDirectly()
    {
        var services = new ServiceCollection();
        services.AddClosedOperationAuthorization();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var scenario = new Scenario();
        var reader = scope.ServiceProvider.GetRequiredService<IAuthorizationEvidenceReader>();
        Assert.Null(await reader.ReadTypedAsync(scenario.Request));
        Assert.Equal(AuthorizationReason.UnknownOperation,
            (await scope.ServiceProvider.GetRequiredService<IOperationAuthorizer>().AuthorizeTypedAsync(scenario.Request)).Reason);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadTypedAsync(scenario.Request, cancellation.Token));
    }

    [Fact]
    public void PeriodsAreHalfOpenAndDefaultOrInvertedPeriodsAreInvalid()
    {
        var from = new DateTimeOffset(2026, 11, 19, 0, 0, 0, TimeSpan.Zero);
        var period = new AuthorityPeriod(from, from.AddHours(1));
        Assert.True(period.Contains(from));
        Assert.False(period.Contains(from.AddTicks(-1)));
        Assert.False(period.Contains(from.AddHours(1)));
        Assert.True(new AuthorityPeriod(from, null).Contains(from.AddYears(1)));
        Assert.False(default(AuthorityPeriod).IsValid);
        Assert.False(new AuthorityPeriod(from, from).IsValid);
        Assert.False(new AuthorityPeriod(from, from.AddTicks(-1)).Contains(from));
        Assert.False(new AuthorityScopeReference.Terminal(Guid.Empty).IsValid);
        Assert.False(new AuthorityScopeReference.OrganizationTerminal(Guid.NewGuid(), Guid.Empty, Guid.NewGuid()).IsValid);
        Assert.False(new AuthorityScopeReference.OrganizationTerminal(Guid.NewGuid(), Guid.NewGuid(), Guid.Empty).IsValid);
    }

    private static ResourceReference Reference(AuthorityResourceKind kind, Guid id) => kind switch
    {
        AuthorityResourceKind.Terminal => new ResourceReference.Terminal(id),
        AuthorityResourceKind.Location => new ResourceReference.Location(id),
        AuthorityResourceKind.FunctionalPosition => new ResourceReference.FunctionalPosition(id),
        AuthorityResourceKind.PhysicalAsset => new ResourceReference.PhysicalAsset(id),
        _ => new ResourceReference.AssetInstallation(id)
    };

    private sealed class Scenario : TimeProvider, IOperationCatalog, IAuthorizationEvidenceReader
    {
        internal DateTimeOffset Now { get; } = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);
        internal Guid TerminalId { get; } = Guid.NewGuid();
        internal Guid AssetId { get; } = Guid.NewGuid();
        internal AuthorityPeriod Period => new(Now.AddDays(-10), Now.AddDays(10));
        internal TypedAuthorizationRequest Request { get; set; }
        internal OperationDefinition? Definition { get; set; }
        internal ResourceResolution Resolution { get; set; }
        internal ImmutableArray<CompleteAuthorityPath> Paths { get; set; }
        internal TypedAuthorizationRequest? EvidenceRequest { get; set; }
        internal string? Fault { get; set; }
        internal Action? AfterCatalog { get; set; }
        internal Action? AfterReader { get; set; }
        internal int CatalogReads { get; private set; }
        internal int TypedReads { get; private set; }
        internal int LegacyReads { get; private set; }
        internal CompleteAuthorityPath Path { get => Paths[0]; set => Paths = [value]; }
        internal ResolvedAuthorizationResource Resource
        {
            get => ((ResourceResolution.Found)Resolution).Resource;
            set => Resolution = new ResourceResolution.Found(value);
        }

        internal Scenario()
        {
            Request = new(new(Guid.NewGuid(), AccountKind.Customer, true, true), Guid.NewGuid(), new("customer.inventory.read"),
                new AuthorizationTarget.Current(new ResourceReference.PhysicalAsset(AssetId)));
            Definition = new(Request.Operation, AccountKind.Customer, ResourceVisibility.SharedPhysical, ResourceAccessMode.Current)
            { TypedMetadata = new(AuthorityResourceKind.PhysicalAsset, AuthorizationTargetKind.Current, AuthorityProjection.CurrentInventory) };
            Resolution = new ResourceResolution.Found(new(Request.Target, TerminalId, ResourceVisibility.SharedPhysical,
                new(Guid.NewGuid(), AssetId, TerminalId)));
            var scope = new AuthorityScopeReference.OrganizationTerminal(Guid.NewGuid(), TerminalId, Guid.NewGuid());
            var grant = new TerminalAuthorityGrant(Guid.NewGuid(), Request.Account.UserId, AccountKind.Customer,
                BusinessRole.CustomerTerminalEmployee, scope, ResourceAccessMode.Current, Period, false);
            var permission = new PermissionAuthorityGrant(Guid.NewGuid(), grant.Id, Request.Operation, new PermissionSelector.TerminalAll(), Period, false);
            Paths = [new(grant, permission, new(Request.Account.UserId, scope.OrganizationId, Period, false),
                new(scope.AssociationId, scope.OrganizationId, TerminalId, Period), new(scope, Period),
                new(grant.Id, permission.Id, Request.Operation, scope, Period, AuthoritySourceState.Live))];
        }

        internal void SetTarget(AuthorizationTarget target, AuthorityProjection? projection = null)
        {
            Request = Request with { Target = target };
            var targetKind = target switch
            {
                AuthorizationTarget.Current => AuthorizationTargetKind.Current,
                AuthorizationTarget.HistoricalSnapshot => AuthorizationTargetKind.HistoricalSnapshot,
                AuthorizationTarget.CollectionTarget => AuthorizationTargetKind.Collection,
                _ => AuthorizationTargetKind.ParentCreate
            };
            Definition = Definition! with { TypedMetadata = new(target.ResourceKind, targetKind, projection ?? Definition.TypedMetadata!.Projection) };
            var installation = target is AuthorizationTarget.Current { Resource: ResourceReference.PhysicalAsset asset }
                ? new CurrentInstallationEvidence(Guid.NewGuid(), asset.AssetId, TerminalId) : null;
            Resource = Resource with { Target = target, CurrentInstallation = installation };
        }

        internal void SetOperation(string key, ResourceVisibility visibility, ResourceAccessMode mode)
        {
            Request = Request with { Operation = new(key) };
            Definition = Definition! with { Key = Request.Operation, AccountKind = Request.Account.AccountKind, AccessMode = mode, Visibility = visibility };
            Path = Path with { PermissionGrant = Path.PermissionGrant with { Operation = Request.Operation }, Source = Path.Source! with { Operation = Request.Operation } };
        }

        internal void UseHistory(ResourceReference reference, DateTimeOffset? asOf = null)
        {
            SetOperation(Request.Account.AccountKind == AccountKind.Customer ? "customer.inventory.history.read" : "personnel.inventory.history.read",
                ResourceVisibility.SharedPhysical, ResourceAccessMode.Historical);
            var time = asOf ?? Now.AddDays(-1);
            SetTarget(new AuthorizationTarget.HistoricalSnapshot(reference, time), AuthorityProjection.HistoricalInventorySnapshot);
            Path = Path with { TerminalGrant = Path.TerminalGrant with { AccessMode = ResourceAccessMode.Historical, HistoricalWindow = Period } };
            Resource = Resource with
            {
                HistoricalBasis = Path.TerminalGrant.Scope is AuthorityScopeReference.OrganizationTerminal organization
                ? new HistoricalResourceBasis.AssociationSnapshot(organization.AssociationId, organization.OrganizationId, TerminalId, time)
                : new HistoricalResourceBasis.TerminalSnapshot(TerminalId, time)
            };
        }

        internal void UsePersonnel()
        {
            Request = Request with { Account = Request.Account with { AccountKind = AccountKind.MegaPersonnel } };
            var scope = new AuthorityScopeReference.Terminal(TerminalId);
            Path = Path with
            {
                TerminalGrant = Path.TerminalGrant with { AccountKind = AccountKind.MegaPersonnel, Role = BusinessRole.MegaAdmin, Scope = scope },
                Membership = null,
                Association = null,
                Relationship = new(scope, Period),
                Source = Path.Source! with { Scope = scope }
            };
            SetOperation("personnel.inventory.read", ResourceVisibility.SharedPhysical, ResourceAccessMode.Current);
        }

        internal OperationAuthorizer Engine() => new(this, this, this);
        public override DateTimeOffset GetUtcNow() => Now;
        public Task<OperationDefinition?> FindAsync(OperationKey operation, CancellationToken cancellationToken = default)
        {
            CatalogReads++;
            if (Fault == "catalog-error") throw new InvalidOperationException("synthetic-private-error");
            if (Fault == "cancel-catalog") throw new OperationCanceledException(cancellationToken);
            AfterCatalog?.Invoke();
            return Task.FromResult(Definition);
        }
        public Task<AuthorizationEvidence?> ReadAsync(Guid userId, Guid resourceId, CancellationToken cancellationToken = default)
        {
            LegacyReads++;
            throw new InvalidOperationException("Legacy fallback must never be called.");
        }
        public Task<TypedAuthorizationEvidence?> ReadTypedAsync(TypedAuthorizationRequest request, CancellationToken cancellationToken = default)
        {
            TypedReads++;
            if (Fault == "reader-error") throw new InvalidOperationException("synthetic-private-error");
            if (Fault == "cancel-reader") throw new OperationCanceledException(cancellationToken);
            AfterReader?.Invoke();
            return Task.FromResult(Fault == "null-evidence" ? null : new TypedAuthorizationEvidence(EvidenceRequest ?? request, Resolution, Paths));
        }
    }
}
