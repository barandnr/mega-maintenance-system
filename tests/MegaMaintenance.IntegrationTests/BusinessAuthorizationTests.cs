using System.Net;
using System.Security.Claims;
using MegaMaintenance.Api.Authorization;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Domain.Identity;
using MegaMaintenance.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class BusinessAuthorizationTests(IdentityDatabaseFixture database)
{
    [Fact]
    public async Task ValidSessionNeedsCurrentBusinessEvidenceAndRevocationDoesNotEndSession()
    {
        var evidence = new SyntheticEvidence();
        await using var factory = CreateFactory(evidence);
        using var browser = new ApiBrowser(factory);
        using var anonymous = await browser.Send(HttpMethod.Get, evidence.Path);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        var user = await SessionTestAccounts.CreateAsync(factory.Services);
        using var login = await browser.Login(user.UserName);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var denied = await browser.Send(HttpMethod.Get, evidence.Path);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        evidence.UserId = user.Id;
        using var allowed = await browser.Send(HttpMethod.Get, evidence.Path);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        evidence.Revoked = true;
        using var revoked = await browser.Send(HttpMethod.Get, evidence.Path);
        Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
        using var session = await browser.Send(HttpMethod.Get, "/api/auth/session");
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        Assert.Equal(3, evidence.ReadCount);
    }

    [Theory]
    [InlineData("wrong-organization")]
    [InlineData("wrong-terminal")]
    [InlineData("missing-resource")]
    [InlineData("reader-error")]
    [InlineData("unknown-operation")]
    [InlineData("kind-mismatch")]
    [InlineData("internal-customer")]
    public async Task TrustedEvidenceFailureDeniesWithoutDisclosingDetails(string condition)
    {
        var evidence = new SyntheticEvidence { Condition = condition };
        await using var factory = CreateFactory(evidence);
        using var browser = new ApiBrowser(factory);
        var user = await SessionTestAccounts.CreateAsync(factory.Services);
        evidence.UserId = user.Id;
        using var login = await browser.Login(user.UserName);
        using var response = await browser.Send(HttpMethod.Get, evidence.Path);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("synthetic-private", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("invalid-operation")]
    [InlineData("missing-parameter")]
    [InlineData("invalid-id")]
    [InlineData("empty-id")]
    public async Task IncompleteOrAmbiguousEndpointMetadataNeverAuthorizes(string route)
    {
        var evidence = new SyntheticEvidence();
        await using var factory = CreateFactory(evidence);
        using var browser = new ApiBrowser(factory);
        var user = await SessionTestAccounts.CreateAsync(factory.Services);
        evidence.UserId = user.Id;
        using var login = await browser.Login(user.UserName);
        var path = route switch
        {
            "invalid-id" => "/synthetic-business/not-a-guid",
            "empty-id" => "/synthetic-business/" + Guid.Empty,
            _ => "/synthetic-" + route
        };
        using var response = await browser.Send(HttpMethod.Get, path);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, evidence.ReadCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClaimsAndAnotherHandlersSuccessCannotOverrideAnExplicitDenial(bool handlerFirst)
    {
        var evidence = new SyntheticEvidence();
        await using var factory = CreateFactory(evidence, handlerFirst);
        using var browser = new ApiBrowser(factory);
        var user = await SessionTestAccounts.CreateAsync(factory.Services);
        using var login = await browser.Login(user.UserName);
        var options = factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get("MegaSession");
        var ticket = options.TicketDataFormat.Unprotect(browser.Cookies.GetCookies(browser.Origin)["__Host-MegaSession"]!.Value)!;
        var identity = (ClaimsIdentity)ticket.Principal.Identity!;
        identity.AddClaims([new Claim(ClaimTypes.Role, "Administrator"), new Claim("Permission", SyntheticEvidence.Operation.Value),
            new Claim("AccountKind", "MegaPersonnel"), new Claim("TerminalId", evidence.TerminalId.ToString())]);
        browser.Cookies.SetCookies(browser.Origin, "__Host-MegaSession=" + options.TicketDataFormat.Protect(ticket) + "; Secure; Path=/");
        using var denied = await browser.Send(HttpMethod.Get, evidence.Path);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        evidence.UserId = user.Id;
        evidence.Condition = "kind-mismatch";
        using var wrongKind = await browser.Send(HttpMethod.Get, evidence.Path);
        Assert.Equal(HttpStatusCode.Forbidden, wrongKind.StatusCode);
        using var session = await browser.Send(HttpMethod.Get, "/api/auth/session");
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
    }

    [Fact]
    public async Task ClientIdentityScopeAndOperationFieldsAreIgnored()
    {
        var evidence = new SyntheticEvidence();
        await using var factory = CreateFactory(evidence);
        using var browser = new ApiBrowser(factory);
        var user = await SessionTestAccounts.CreateAsync(factory.Services);
        using var login = await browser.Login(user.UserName);
        var fakeUser = Guid.NewGuid();
        evidence.UserId = fakeUser;
        browser.Client.DefaultRequestHeaders.Add("X-UserId", fakeUser.ToString());
        browser.Client.DefaultRequestHeaders.Add("X-AccountKind", "MegaPersonnel");
        using var response = await browser.Send(HttpMethod.Get,
            evidence.Path + $"?UserId={fakeUser}&AccountKind=MegaPersonnel&Role=Administrator&Permission=all&OrganizationId={evidence.OrganizationId}&TerminalId={evidence.TerminalId}",
            content: System.Net.Http.Json.JsonContent.Create(new { UserId = fakeUser, AccountKind = "MegaPersonnel", Permission = "all" }));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(user.Id, evidence.LastActor);
        evidence.UserId = user.Id;
        using var allowed = await browser.Send(HttpMethod.Get, evidence.Path + "?Permission=all&AccountKind=MegaPersonnel");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    [Fact]
    public async Task ActualProductionRegistrationStaysClosedDespiteConfigurationAndExposesNoBusinessRoutes()
    {
        var configuration = DataProtectionTests.CreateKeyConfiguration("valid");
        configuration["Authorization:Enabled"] = "true";
        configuration["Authorization:AllowSyntheticPermissions"] = "true";
        configuration["Authorization:Operations:0"] = SyntheticEvidence.Operation.Value;
        await using var factory = new AuthApiFactory(database.ConnectionString, environment: "Production").WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(configuration)));
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        Assert.Null(services.GetService<IResourceResolver>());
        Assert.Null(services.GetService<PostgresResourceResolver>());
        Assert.Null(services.GetService<IInventoryQueries>());
        Assert.Null(services.GetService<IInventoryQueryPlanner>());
        Assert.Null(services.GetService<PostgresScopedInventoryQueries>());
        var proofType = typeof(BusinessAccessAuthorization).Assembly.GetType(
            "MegaMaintenance.Api.Authorization.Proof.InventoryProofIssuance", throwOnError: true)!;
        Assert.Null(services.GetService(proofType));
        Assert.Null(await services.GetRequiredService<IOperationCatalog>().FindAsync(SyntheticEvidence.Operation));
        Assert.Null(await services.GetRequiredService<IAuthorizationEvidenceReader>().ReadAsync(Guid.NewGuid(), Guid.NewGuid()));
        var decision = await services.GetRequiredService<IOperationAuthorizer>().AuthorizeAsync(new AuthorizationRequest(
            new AccountSecurityContext(Guid.NewGuid(), AccountKind.MegaPersonnel, true, true), SyntheticEvidence.Operation, Guid.NewGuid()));
        Assert.False(decision.IsAllowed);
        // Exercise every stored operation and typed kind against the ACTUAL Production registrations.
        // These favorable account/session values are synthetic; neither reader is replaced with positive evidence.
        foreach (var operation in StaticAuthorityPolicy.All)
            foreach (var accountKind in new[] { AccountKind.Customer, AccountKind.MegaPersonnel })
                foreach (var resourceKind in Enum.GetValues<AuthorityResourceKind>())
                {
                    var id = Guid.NewGuid();
                    ResourceReference resource = resourceKind switch
                    {
                        AuthorityResourceKind.Terminal => new ResourceReference.Terminal(id),
                        AuthorityResourceKind.Location => new ResourceReference.Location(id),
                        AuthorityResourceKind.FunctionalPosition => new ResourceReference.FunctionalPosition(id),
                        AuthorityResourceKind.PhysicalAsset => new ResourceReference.PhysicalAsset(id),
                        _ => new ResourceReference.AssetInstallation(id)
                    };
                    var key = new OperationKey(operation.Key);
                    var account = new AccountSecurityContext(Guid.NewGuid(), accountKind, true, true);
                    AuthorizationTarget target = operation.AccessMode == AuthorityAccessMode.Historical
                        ? new AuthorizationTarget.HistoricalSnapshot(resource, DateTimeOffset.UtcNow.AddMinutes(-1))
                        : new AuthorizationTarget.Current(resource);
                    var typed = new TypedAuthorizationRequest(account, Guid.NewGuid(), key, target);
                    Assert.Null(await services.GetRequiredService<IOperationCatalog>().FindAsync(key));
                    Assert.Null(await services.GetRequiredService<IAuthorizationEvidenceReader>().ReadTypedAsync(typed));
                    var authorizer = services.GetRequiredService<IOperationAuthorizer>();
                    var inventoryRequest = new InventoryQueryRequest(account, Guid.NewGuid(), key, InventoryReadKind.List, new());
                    Assert.Null(await services.GetRequiredService<IAuthorizationEvidenceReader>().ReadInventoryAsync(
                        new(account, inventoryRequest.SessionId, key, null, null)));
                    Assert.Equal(AuthorizationReason.UnknownOperation,
                        (await ((IInventoryQueryPlanner)authorizer).PlanInventoryAsync(inventoryRequest, DateTimeOffset.UtcNow)).Decision.Reason);
                    Assert.Equal(AuthorizationReason.UnknownOperation, (await authorizer.AuthorizeTypedAsync(typed)).Reason);
                    Assert.Equal(AuthorizationReason.UnknownOperation, (await authorizer.AuthorizeAsync(new(account, key, id))).Reason);
                }
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints;
        Assert.Equal(7, endpoints.Count);
        Assert.All(endpoints, endpoint => Assert.Null(endpoint.Metadata.GetMetadata<BusinessOperationMetadata>()));
        var policies = services.GetRequiredService<IOptions<AuthorizationOptions>>().Value;
        Assert.NotNull(policies.FallbackPolicy);
        Assert.Same(policies.DefaultPolicy, policies.FallbackPolicy);
        Assert.Single(policies.GetPolicy("SessionOnly")!.Requirements);
        var businessPolicy = policies.GetPolicy(BusinessAccessAuthorization.PolicyName)!;
        Assert.Contains("MegaSession", businessPolicy.AuthenticationSchemes);
        Assert.Contains(businessPolicy.Requirements, requirement => requirement is BusinessAccessRequirement);
        Assert.All(endpoints.OfType<RouteEndpoint>().Where(endpoint => endpoint.RoutePattern.RawText!.StartsWith("/api/auth/", StringComparison.Ordinal)), endpoint =>
        {
            var path = endpoint.RoutePattern.RawText!;
            if (path is "/api/auth/session" or "/api/auth/logout-all")
                Assert.Equal("SessionOnly", Assert.Single(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()).Policy);
            else Assert.NotNull(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
        });
    }

    [Fact]
    public async Task NonHttpAuthorizationResourceCannotBeAuthorizedByOtherHandler()
    {
        await using var factory = CreateFactory(new SyntheticEvidence());
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Administrator")], "MegaSession"));
        var result = await scope.ServiceProvider.GetRequiredService<IAuthorizationService>()
            .AuthorizeAsync(principal, new object(), BusinessAccessAuthorization.PolicyName);
        Assert.False(result.Succeeded);
    }

    private WebApplicationFactory<Program> CreateFactory(SyntheticEvidence evidence, bool handlerFirst = false) =>
        new AuthApiFactory(database.ConnectionString).WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IOperationCatalog>(evidence));
            services.Replace(ServiceDescriptor.Singleton<IAuthorizationEvidenceReader>(evidence));
            var hostile = ServiceDescriptor.Singleton<IAuthorizationHandler, ClaimOnlyHandler>();
            if (handlerFirst) services.Insert(0, hostile);
            else services.Add(hostile);
            services.AddSingleton<IStartupFilter, SyntheticEndpoints>();
        }));

    private sealed class ClaimOnlyHandler : AuthorizationHandler<BusinessAccessRequirement>
    {
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, BusinessAccessRequirement requirement)
        {
            context.Succeed(requirement);
            return Task.CompletedTask;
        }
    }

    private sealed class SyntheticEndpoints : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.UseEndpoints(endpoints =>
            {
                endpoints.MapGet("/synthetic-business/{resourceId}", () => Results.Ok()).RequireAuthorization(BusinessAccessAuthorization.PolicyName)
                    .WithMetadata(new BusinessOperationMetadata(SyntheticEvidence.Operation));
                endpoints.MapGet("/synthetic-missing", () => Results.Ok()).RequireAuthorization(BusinessAccessAuthorization.PolicyName);
                endpoints.MapGet("/synthetic-duplicate", () => Results.Ok()).RequireAuthorization(BusinessAccessAuthorization.PolicyName)
                    .WithMetadata(new BusinessOperationMetadata(SyntheticEvidence.Operation), new BusinessOperationMetadata(SyntheticEvidence.Operation));
                endpoints.MapGet("/synthetic-invalid-operation", () => Results.Ok()).RequireAuthorization(BusinessAccessAuthorization.PolicyName)
                    .WithMetadata(new BusinessOperationMetadata(new OperationKey("*")));
                endpoints.MapGet("/synthetic-missing-parameter", () => Results.Ok()).RequireAuthorization(BusinessAccessAuthorization.PolicyName)
                    .WithMetadata(new BusinessOperationMetadata(SyntheticEvidence.Operation, ""));
            });
        };
    }

    private sealed class SyntheticEvidence : IOperationCatalog, IAuthorizationEvidenceReader
    {
        internal static readonly OperationKey Operation = new("synthetic.asset.update");
        internal Guid UserId { get; set; }
        internal Guid OrganizationId { get; } = Guid.NewGuid();
        internal Guid TerminalId { get; } = Guid.NewGuid();
        private Guid ResourceId { get; } = Guid.NewGuid();
        internal string Path => "/synthetic-business/" + ResourceId;
        internal string? Condition { get; set; }
        internal bool Revoked { get; set; }
        internal int ReadCount { get; private set; }
        internal Guid LastActor { get; private set; }
        public Task<OperationDefinition?> FindAsync(OperationKey operation, CancellationToken cancellationToken = default) =>
            Task.FromResult(Condition == "unknown-operation" ? null : new OperationDefinition(Operation,
                Condition == "kind-mismatch" ? AccountKind.MegaPersonnel : AccountKind.Customer,
                Condition == "internal-customer" ? ResourceVisibility.MegaInternal : ResourceVisibility.OrganizationPrivate, ResourceAccessMode.Current));

        public Task<AuthorizationEvidence?> ReadAsync(Guid userId, Guid resourceId, CancellationToken cancellationToken = default)
        {
            ReadCount++;
            LastActor = userId;
            if (Condition == "reader-error") throw new InvalidOperationException("synthetic-private-resource");
            var now = DateTimeOffset.UtcNow;
            var resource = Condition == "missing-resource" ? null : new TrustedResourceContext(ResourceId, OrganizationId, TerminalId,
                Condition == "internal-customer" ? ResourceVisibility.MegaInternal : ResourceVisibility.OrganizationPrivate,
                ResourceAccessMode.Current, true, true, true);
            AuthorizationGrant[] grants = [new(UserId, Operation, AccountKind.Customer,
                new AuthorizationScope(Condition == "wrong-organization" ? Guid.NewGuid() : OrganizationId,
                    Condition == "wrong-terminal" ? Guid.NewGuid() : TerminalId), Guid.NewGuid(), true, Revoked,
                now.AddMinutes(-1), now.AddMinutes(1), ResourceAccessMode.Current)];
            return Task.FromResult<AuthorizationEvidence?>(new(resource, grants));
        }
    }
}
