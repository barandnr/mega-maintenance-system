using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Domain.Identity;
using MegaMaintenance.Infrastructure.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace MegaMaintenance.UnitTests;

public sealed class AuthorizationDecisionTests
{
    [Fact]
    public async Task OneCompleteVerifiedPathAllowsAndEveryDecisionReadsFreshEvidence()
    {
        var scenario = new Scenario();
        var engine = scenario.Engine();
        Assert.True((await engine.AuthorizeAsync(scenario.Request)).IsAllowed);
        scenario.Grants = [];
        var revoked = await engine.AuthorizeAsync(scenario.Request);
        Assert.Equal(AuthorizationReason.NoMatchingGrant, revoked.Reason);
        Assert.False(revoked.IsAllowed);
        Assert.True(scenario.Request.Account.HasValidSession);
        Assert.Equal(2, scenario.ReadCount);
    }

    [Theory]
    [InlineData("user")]
    [InlineData("operation")]
    [InlineData("kind")]
    [InlineData("scope")]
    [InlineData("organization")]
    [InlineData("terminal")]
    [InlineData("empty-scope")]
    [InlineData("source")]
    [InlineData("unverified-source")]
    [InlineData("revoked")]
    [InlineData("future")]
    [InlineData("expired")]
    [InlineData("mode")]
    [InlineData("null-grant")]
    public async Task RemovingAnyAuthorityPathProofDenies(string missing)
    {
        var scenario = new Scenario();
        var grant = scenario.Grant;
        scenario.Grants = [missing switch
        {
            "user" => grant with { UserId = Guid.NewGuid() },
            "operation" => grant with { Operation = new("synthetic.asset.read") },
            "kind" => grant with { AccountKind = AccountKind.MegaPersonnel },
            "scope" => grant with { Scope = null },
            "organization" => grant with { Scope = grant.Scope! with { OrganizationId = Guid.NewGuid() } },
            "terminal" => grant with { Scope = grant.Scope! with { TerminalId = Guid.NewGuid() } },
            "empty-scope" => grant with { Scope = new(Guid.Empty, Guid.Empty) },
            "source" => grant with { SourceId = Guid.Empty },
            "unverified-source" => grant with { SourceVerified = false },
            "revoked" => grant with { IsRevoked = true },
            "future" => grant with { ValidFromUtc = scenario.Now.AddTicks(1) },
            "expired" => grant with { ValidUntilUtc = scenario.Now },
            "mode" => grant with { AccessMode = ResourceAccessMode.Historical },
            _ => null!
        }];
        Assert.Equal(AuthorizationReason.NoMatchingGrant, (await scenario.Engine().AuthorizeAsync(scenario.Request)).Reason);
    }

    [Fact]
    public async Task SeparateOperationScopeSourceAndValidityCannotBeCombined()
    {
        var scenario = new Scenario();
        scenario.Grants = [
            scenario.Grant with { Scope = scenario.Grant.Scope! with { TerminalId = Guid.NewGuid() } },
            scenario.Grant with { Operation = new("synthetic.asset.read") },
            scenario.Grant with { SourceVerified = false },
            scenario.Grant with { ValidUntilUtc = scenario.Now }
        ];
        Assert.False((await scenario.Engine().AuthorizeAsync(scenario.Request)).IsAllowed);
        scenario.Grants = [.. scenario.Grants, scenario.Grant];
        Assert.True((await scenario.Engine().AuthorizeAsync(scenario.Request)).IsAllowed);
    }

    [Theory]
    [InlineData("null-request")]
    [InlineData("null-account")]
    [InlineData("resource-id")]
    [InlineData("operation")]
    [InlineData("wildcard")]
    [InlineData("too-long")]
    public async Task InvalidRequestHasNoDependencySideEffects(string invalid)
    {
        var scenario = new Scenario();
        var request = invalid switch
        {
            "null-request" => null!,
            "null-account" => scenario.Request with { Account = null! },
            "resource-id" => scenario.Request with { ResourceId = Guid.Empty },
            "operation" => scenario.Request with { Operation = default },
            "wildcard" => scenario.Request with { Operation = new("*") },
            _ => scenario.Request with { Operation = new(new string('x', 129)) }
        };
        Assert.Equal(AuthorizationReason.InvalidRequest, (await scenario.Engine().AuthorizeAsync(request)).Reason);
        Assert.Equal(0, scenario.ReadCount);
    }

    [Theory]
    [InlineData("empty-user")]
    [InlineData("inactive")]
    [InlineData("no-session")]
    [InlineData("invalid-kind")]
    public async Task InvalidAccountNeverGainsAuthority(string invalid)
    {
        var scenario = new Scenario();
        var account = scenario.Request.Account;
        account = invalid switch
        {
            "empty-user" => account with { UserId = Guid.Empty },
            "inactive" => account with { IsActive = false },
            "no-session" => account with { HasValidSession = false },
            _ => account with { AccountKind = (AccountKind)99 }
        };
        Assert.Equal(AuthorizationReason.InvalidAccount,
            (await scenario.Engine().AuthorizeAsync(scenario.Request with { Account = account })).Reason);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("mismatched-key")]
    [InlineData("wrong-kind")]
    public async Task UnknownOrInapplicableCatalogEntryDenies(string invalid)
    {
        var scenario = new Scenario();
        scenario.Definition = invalid switch
        {
            "missing" => null,
            "mismatched-key" => scenario.Definition! with { Key = new("synthetic.other") },
            _ => scenario.Definition! with { AccountKind = AccountKind.MegaPersonnel }
        };
        Assert.False((await scenario.Engine().AuthorizeAsync(scenario.Request)).IsAllowed);
        Assert.Equal(0, scenario.ReadCount);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("id")]
    [InlineData("organization")]
    [InlineData("terminal")]
    [InlineData("access-basis")]
    [InlineData("conditions")]
    [InlineData("unknown-mode")]
    [InlineData("wrong-mode")]
    public async Task MissingOrUnverifiedResourceContextDenies(string invalid)
    {
        var scenario = new Scenario();
        scenario.Resource = invalid switch
        {
            "missing" => null,
            "id" => scenario.Resource! with { ResourceId = Guid.NewGuid() },
            "organization" => scenario.Resource! with { OrganizationId = Guid.Empty },
            "terminal" => scenario.Resource! with { TerminalId = Guid.Empty },
            "access-basis" => scenario.Resource! with { AccessBasisVerified = false },
            "conditions" => scenario.Resource! with { AdditionalConditionsSatisfied = false },
            "unknown-mode" => scenario.Resource! with { AccessMode = ResourceAccessMode.Unknown },
            _ => scenario.Resource! with { AccessMode = ResourceAccessMode.Historical }
        };
        Assert.Equal(AuthorizationReason.InvalidResource, (await scenario.Engine().AuthorizeAsync(scenario.Request)).Reason);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("mismatch")]
    [InlineData("internal")]
    [InlineData("private-owner")]
    [InlineData("historical-owner")]
    [InlineData("historical-shared")]
    public async Task VisibilityAndHistoricalOwnershipCannotBeBypassed(string invalid)
    {
        var scenario = new Scenario();
        var visibility = invalid switch
        {
            "unknown" => ResourceVisibility.Unknown,
            "mismatch" or "historical-shared" => ResourceVisibility.SharedPhysical,
            "internal" => ResourceVisibility.MegaInternal,
            _ => ResourceVisibility.OrganizationPrivate
        };
        var mode = invalid.StartsWith("historical", StringComparison.Ordinal) ? ResourceAccessMode.Historical : ResourceAccessMode.Current;
        scenario.Resource = scenario.Resource! with { Visibility = visibility, AccessMode = mode, OwnershipVerified = false };
        if (invalid != "mismatch") scenario.Definition = scenario.Definition! with { Visibility = visibility, AccessMode = mode };
        scenario.Grants = [scenario.Grant with { AccessMode = mode }];
        Assert.Equal(AuthorizationReason.VisibilityDenied, (await scenario.Engine().AuthorizeAsync(scenario.Request)).Reason);
    }

    [Theory]
    [InlineData(AccountKind.Customer, ResourceVisibility.SharedPhysical, ResourceAccessMode.Current)]
    [InlineData(AccountKind.Customer, ResourceVisibility.OrganizationPrivate, ResourceAccessMode.Historical)]
    [InlineData(AccountKind.MegaPersonnel, ResourceVisibility.MegaInternal, ResourceAccessMode.Current)]
    public async Task VerifiedSyntheticContextsAllowOnlyWithAnExplicitMatchingGrant(AccountKind kind,
        ResourceVisibility visibility, ResourceAccessMode mode)
    {
        var scenario = new Scenario();
        scenario.Definition = scenario.Definition! with { AccountKind = kind, Visibility = visibility, AccessMode = mode };
        scenario.Resource = scenario.Resource! with { Visibility = visibility, AccessMode = mode };
        scenario.Grants = [scenario.Grant with { AccountKind = kind, AccessMode = mode, ValidFromUtc = scenario.Now }];
        var request = scenario.Request with { Account = scenario.Request.Account with { AccountKind = kind } };
        Assert.True((await scenario.Engine().AuthorizeAsync(request)).IsAllowed);
        scenario.Grants = [];
        Assert.False((await scenario.Engine().AuthorizeAsync(request)).IsAllowed);
    }

    [Theory]
    [InlineData("catalog-fault")]
    [InlineData("reader-fault")]
    [InlineData("reader-missing")]
    [InlineData("grants-missing")]
    public async Task DependencyFailureIsUnavailableAndDoesNotDiscloseExceptionData(string fault)
    {
        var scenario = new Scenario { Fault = fault };
        var decision = await scenario.Engine().AuthorizeAsync(scenario.Request);
        Assert.Equal(AuthorizationOutcome.Unavailable, decision.Outcome);
        Assert.False(decision.IsAllowed);
        Assert.DoesNotContain("synthetic-private-error", decision.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ClosedProductionAdaptersHaveNoPositiveCatalogOrEvidence()
    {
        var services = new ServiceCollection();
        services.AddClosedOperationAuthorization();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var scenario = new Scenario();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<IOperationCatalog>().FindAsync(scenario.Request.Operation));
        Assert.Null(await scope.ServiceProvider.GetRequiredService<IAuthorizationEvidenceReader>().ReadAsync(Guid.NewGuid(), Guid.NewGuid()));
        Assert.Equal(AuthorizationReason.UnknownOperation,
            (await scope.ServiceProvider.GetRequiredService<IOperationAuthorizer>().AuthorizeAsync(scenario.Request)).Reason);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scope.ServiceProvider.GetRequiredService<IOperationCatalog>()
            .FindAsync(scenario.Request.Operation, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scope.ServiceProvider.GetRequiredService<IAuthorizationEvidenceReader>()
            .ReadAsync(Guid.NewGuid(), Guid.NewGuid(), cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scenario.Engine().AuthorizeAsync(scenario.Request, cancellation.Token));
        Assert.False(new AuthorizationDecision(AuthorizationOutcome.Allow, AuthorizationReason.InvalidAccount).IsAllowed);
        Assert.False(new AuthorizationDecision((AuthorizationOutcome)99, AuthorizationReason.None).IsAllowed);
    }

    private sealed class Scenario : TimeProvider, IOperationCatalog, IAuthorizationEvidenceReader
    {
        internal DateTimeOffset Now { get; } = new(2026, 11, 16, 0, 0, 0, TimeSpan.Zero);
        internal AuthorizationRequest Request { get; }
        internal OperationDefinition? Definition { get; set; }
        internal TrustedResourceContext? Resource { get; set; }
        internal AuthorizationGrant Grant { get; }
        internal IReadOnlyList<AuthorizationGrant> Grants { get; set; }
        internal string? Fault { get; set; }
        internal int ReadCount { get; private set; }
        internal Scenario()
        {
            var user = Guid.NewGuid();
            var organization = Guid.NewGuid();
            var terminal = Guid.NewGuid();
            var resource = Guid.NewGuid();
            var operation = new OperationKey("synthetic.asset.update");
            Request = new(new(user, AccountKind.Customer, true, true), operation, resource);
            Definition = new(operation, AccountKind.Customer, ResourceVisibility.OrganizationPrivate, ResourceAccessMode.Current);
            Resource = new(resource, organization, terminal, ResourceVisibility.OrganizationPrivate, ResourceAccessMode.Current, true, true, true);
            Grant = new(user, operation, AccountKind.Customer, new(organization, terminal), Guid.NewGuid(), true, false,
                Now.AddMinutes(-1), Now.AddMinutes(1), ResourceAccessMode.Current);
            Grants = [Grant];
        }
        internal OperationAuthorizer Engine() => new(this, this, this);
        public override DateTimeOffset GetUtcNow() => Now;
        public Task<OperationDefinition?> FindAsync(OperationKey operation, CancellationToken cancellationToken = default) =>
            Fault == "catalog-fault" ? throw new InvalidOperationException("synthetic-private-error") : Task.FromResult(Definition);
        public Task<AuthorizationEvidence?> ReadAsync(Guid userId, Guid resourceId, CancellationToken cancellationToken = default)
        {
            ReadCount++;
            return Fault switch
            {
                "reader-fault" => throw new InvalidOperationException("synthetic-private-error"),
                "reader-missing" => Task.FromResult<AuthorizationEvidence?>(null),
                "grants-missing" => Task.FromResult<AuthorizationEvidence?>(new(Resource, null)),
                _ => Task.FromResult<AuthorizationEvidence?>(new(Resource, Grants))
            };
        }
    }
}
