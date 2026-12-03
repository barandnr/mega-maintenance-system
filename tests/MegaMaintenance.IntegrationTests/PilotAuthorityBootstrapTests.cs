using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MegaMaintenance.Api.Authentication;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Application.Identity;
using MegaMaintenance.Application.Records;
using MegaMaintenance.Domain.Identity;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit.Abstractions;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class PilotAuthorityBootstrapTests(IdentityDatabaseFixture database, ITestOutputHelper output)
{
    private const string GrantRoute = "/synthetic-step5a/authority/grant";
    private const string RevokeRoute = "/synthetic-step5a/authority/revoke";
    private const string CreateOperation = "personnel.asset.create-and-install";

    [Fact]
    public async Task ApprovedA2OperatorCommitsOneScopedGrantAndRevokesItWithMatchingAudit()
    {
        await using var pilot = await PilotAuthorityBootstrapSql.CreateAsync(database);
        await using var host = CreateHost(pilot);
        var address = Start(host);
        using var operatorBrowser = Browser(address);
        using var targetBrowser = Browser(address);
        await LoginAsync(operatorBrowser, pilot.Operator);
        await LoginAsync(targetBrowser, pilot.Target);
        var operatorToken = await TokenAsync(operatorBrowser);
        var targetToken = await TokenAsync(targetBrowser);
        var approved = new GrantRequest(pilot.Target.Id, pilot.TerminalId, pilot.LocationId, CreateOperation);

        using var anonymous = Browser(address);
        var malformedCookies = new CookieContainer();
        malformedCookies.Add(address, new Cookie("__Host-MegaSession", "invalid-synthetic-cookie", "/") { Secure = true });
        using var malformed = Browser(address, malformedCookies);
        await PostAsync(anonymous, GrantRoute, null, approved, HttpStatusCode.Unauthorized);
        await PostAsync(malformed, GrantRoute, null, approved, HttpStatusCode.Unauthorized);
        await PostAsync(operatorBrowser, GrantRoute, null, approved, HttpStatusCode.BadRequest);
        await PostAsync(operatorBrowser, GrantRoute, targetToken, approved, HttpStatusCode.BadRequest);
        await PostAsync(targetBrowser, GrantRoute + $"?actorId={pilot.Operator.Id}&role=MegaAdmin", targetToken, approved,
            HttpStatusCode.Forbidden);
        await PostAsync(targetBrowser, GrantRoute, targetToken, approved with { Target = pilot.Operator.Id },
            HttpStatusCode.Forbidden);
        await PostAsync(operatorBrowser, GrantRoute, operatorToken, approved with { Target = pilot.Operator.Id },
            HttpStatusCode.Forbidden);
        await PostAsync(operatorBrowser, GrantRoute, operatorToken, approved with { Terminal = pilot.OtherTerminalId },
            HttpStatusCode.Forbidden);
        await PostAsync(operatorBrowser, GrantRoute, operatorToken, approved with { Location = pilot.OtherLocationId },
            HttpStatusCode.Forbidden);
        await PostAsync(operatorBrowser, GrantRoute, operatorToken, approved with { Operation = "personnel.inventory.read" },
            HttpStatusCode.Forbidden);
        await PostAsync(operatorBrowser, GrantRoute, operatorToken, approved with { Operation = "personnel.authorization.manage" },
            HttpStatusCode.Forbidden);
        await pilot.AssertNoGrantsAsync();
        await pilot.AssertDirectAccessDeniedAsync();

        await pilot.SetAuditFaultAsync(enable: true);
        await PostAsync(operatorBrowser, GrantRoute, operatorToken, approved, HttpStatusCode.Conflict);
        await pilot.AssertNoGrantsAsync();
        await pilot.SetAuditFaultAsync(enable: false);

        // Separate requests and transactions compete for the same one-time approval.
        using var secondOperatorBrowser = Browser(address);
        await LoginAsync(secondOperatorBrowser, pilot.Operator);
        var secondToken = await TokenAsync(secondOperatorBrowser);
        var attempts = await Task.WhenAll(
            SendAsync(operatorBrowser, GrantRoute, operatorToken, approved),
            SendAsync(secondOperatorBrowser, GrantRoute, secondToken, approved));
        try
        {
            Assert.Equal(1, attempts.Count(result => result.StatusCode == HttpStatusCode.NoContent));
            Assert.Equal(1, attempts.Count(result => result.StatusCode == HttpStatusCode.Conflict));
        }
        finally
        {
            foreach (var response in attempts) response.Dispose();
        }

        var grantAudit = await pilot.AssertCommittedAsync(revoked: false);
        Assert.True(await pilot.IsLiveAsync(pilot.Target.Id, pilot.TerminalId, pilot.LocationId, CreateOperation));
        Assert.False(await pilot.IsLiveAsync(pilot.Target.Id, pilot.TerminalId, pilot.OtherLocationId, CreateOperation));
        Assert.False(await pilot.IsLiveAsync(pilot.Target.Id, pilot.OtherTerminalId, pilot.OtherLocationId, CreateOperation));
        Assert.False(await pilot.IsLiveAsync(pilot.Target.Id, pilot.TerminalId, pilot.LocationId, "personnel.inventory.read"));
        Assert.False(await pilot.IsLiveAsync(pilot.Operator.Id, pilot.TerminalId, pilot.LocationId, CreateOperation));
        output.WriteLine($"PostgreSQL COMMIT independently observed: terminal={pilot.TerminalGrantId}, permission={pilot.PermissionId}, grant-audits={grantAudit}");

        await PostAsync(targetBrowser, RevokeRoute, targetToken, null, HttpStatusCode.Forbidden);
        await pilot.RevokeSessionsAsync(pilot.Operator);
        await PostAsync(operatorBrowser, RevokeRoute, operatorToken, null, HttpStatusCode.Unauthorized);
        Assert.True(await pilot.IsLiveAsync(pilot.Target.Id, pilot.TerminalId, pilot.LocationId, CreateOperation));

        using var renewedOperator = Browser(address);
        await LoginAsync(renewedOperator, pilot.Operator);
        var renewedToken = await TokenAsync(renewedOperator);
        await PostAsync(renewedOperator, RevokeRoute, null, null, HttpStatusCode.BadRequest);
        await pilot.SetAuditFaultAsync(enable: true);
        await PostAsync(renewedOperator, RevokeRoute, renewedToken, null, HttpStatusCode.Conflict);
        await pilot.AssertCommittedAsync(revoked: false);
        Assert.True(await pilot.IsLiveAsync(pilot.Target.Id, pilot.TerminalId, pilot.LocationId, CreateOperation));
        await pilot.SetAuditFaultAsync(enable: false);

        await PostAsync(renewedOperator, RevokeRoute, renewedToken, null, HttpStatusCode.NoContent);
        var revokeAudit = await pilot.AssertCommittedAsync(revoked: true);
        Assert.False(await pilot.IsLiveAsync(pilot.Target.Id, pilot.TerminalId, pilot.LocationId, CreateOperation));
        await PostAsync(renewedOperator, GrantRoute, renewedToken, approved, HttpStatusCode.Conflict);
        output.WriteLine($"PostgreSQL revocation independently observed: revocation-audits={revokeAudit}, permission-live=false");
    }

    [Fact]
    public async Task ExpiredApprovalCannotCreateAnyGrantOrAudit()
    {
        await using var pilot = await PilotAuthorityBootstrapSql.CreateAsync(database, TimeSpan.FromMinutes(-1));
        await using var host = CreateHost(pilot);
        using var browser = Browser(Start(host));
        await LoginAsync(browser, pilot.Operator);
        await PostAsync(browser, GrantRoute, await TokenAsync(browser),
            new(pilot.Target.Id, pilot.TerminalId, pilot.LocationId, CreateOperation), HttpStatusCode.Forbidden);
        await pilot.AssertNoGrantsAsync();
    }

    [Fact]
    public async Task CommittedPermissionStopsBeingLiveWhenItsDeadlinePasses()
    {
        await using var pilot = await PilotAuthorityBootstrapSql.CreateAsync(database, TimeSpan.FromSeconds(15));
        await using var host = CreateHost(pilot);
        using var browser = Browser(Start(host));
        await LoginAsync(browser, pilot.Operator);
        await PostAsync(browser, GrantRoute, await TokenAsync(browser),
            new(pilot.Target.Id, pilot.TerminalId, pilot.LocationId, CreateOperation), HttpStatusCode.NoContent);
        Assert.True(await pilot.IsLiveAsync(pilot.Target.Id, pilot.TerminalId, pilot.LocationId, CreateOperation));
        await pilot.WaitForExpirationAsync();
        Assert.False(await pilot.IsLiveAsync(pilot.Target.Id, pilot.TerminalId, pilot.LocationId, CreateOperation));
        await pilot.AssertCommittedAsync(revoked: false);
    }

    [Fact]
    public async Task UnrelatedDatabaseRejectsInstallationAndProductionHostHasNoPilotSurface()
    {
        await using var pilot = await PilotAuthorityBootstrapSql.CreateAsync(database);
        await pilot.AssertInvalidInstallationsRejectedAsync(database.ConnectionString);
        var configuration = DataProtectionTests.CreateKeyConfiguration("valid");
        configuration["Authorization:Enabled"] = "true";
        configuration["Authorization:AllowSyntheticPermissions"] = "true";
        configuration["Authorization:Operations:0"] = CreateOperation;
        await using var production = new AuthApiFactory(pilot.ConnectionString, environment: "Production")
            .WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, settings) => settings.AddInMemoryCollection(configuration)));
        using var browser = Browser(Start(production));
        // The production fallback rejects even authenticated requests to unregistered routes.
        await LoginAsync(browser, pilot.Operator);
        var token = await TokenAsync(browser);
        await PostAsync(browser, GrantRoute, token, new(pilot.Target.Id, pilot.TerminalId, pilot.LocationId, CreateOperation),
            HttpStatusCode.Forbidden);
        await PostAsync(browser, RevokeRoute, token, null, HttpStatusCode.Forbidden);
        await using var scope = production.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var operation = new OperationKey(CreateOperation);
        Assert.Null(await services.GetRequiredService<IOperationCatalog>().FindAsync(operation));
        Assert.DoesNotContain(services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>(),
            endpoint => endpoint.RoutePattern.RawText?.StartsWith("/synthetic-step5a", StringComparison.Ordinal) == true);
        var decision = await services.GetRequiredService<IOperationAuthorizer>().AuthorizeAsync(new AuthorizationRequest(
            new AccountSecurityContext(pilot.Target.Id, AccountKind.MegaPersonnel, true, true), operation, pilot.LocationId));
        Assert.False(decision.IsAllowed);
        Assert.DoesNotContain(typeof(global::Program).Assembly.GetReferencedAssemblies(),
            assembly => assembly.Name == typeof(PilotAuthorityBootstrapTests).Assembly.GetName().Name);
        Assert.DoesNotContain(typeof(global::Program).Assembly.GetTypes(),
            type => type.Name.Contains("PilotAuthorityBootstrap", StringComparison.Ordinal));
    }

    internal static Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<global::Program> CreateHost(PilotAuthorityBootstrapSql pilot,
        PilotRevocationHooks? revocation = null) =>
        new AuthApiFactory(pilot.ConnectionString, environment: "Development").WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new PilotEndpoints(pilot.ExecutorConnection, revocation))));

    internal static Uri Start(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<global::Program> factory)
    {
        factory.UseKestrel(options => options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps()));
        factory.StartServer();
        var addresses = factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
        var address = Assert.Single(addresses).Replace("127.0.0.1", "localhost", StringComparison.Ordinal);
        Assert.StartsWith("https://", address, StringComparison.Ordinal);
        return new Uri(address);
    }

    internal static HttpClient Browser(Uri address, CookieContainer? cookies = null) =>
        new(new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = cookies ?? new CookieContainer() }) { BaseAddress = address };

    internal static async Task<string> TokenAsync(HttpClient browser, CancellationToken ct = default)
    {
        using var response = await browser.GetAsync("/api/auth/antiforgery", ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return body.RootElement.GetProperty("requestToken").GetString()!;
    }

    internal static async Task LoginAsync(HttpClient browser, SessionUser user)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { userName = user.UserName, password = SessionTestAccounts.Password })
        };
        request.Headers.Add("X-CSRF-TOKEN", await TokenAsync(browser));
        using var response = await browser.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    internal static async Task GrantAsync(HttpClient browser, PilotAuthorityBootstrapSql pilot) =>
        await PostAsync(browser, GrantRoute, await TokenAsync(browser),
            new(pilot.Target.Id, pilot.TerminalId, pilot.LocationId, CreateOperation), HttpStatusCode.NoContent);

    internal static async Task RevokeAsync(HttpClient browser, CancellationToken ct = default) =>
        await PostAsync(browser, RevokeRoute, await TokenAsync(browser, ct), null, HttpStatusCode.NoContent, ct);

    internal static Task<int> RevokeGrantInTransactionAsync(MaintenanceContext db, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlRawAsync("SELECT step5a_pilot.revoke_grant()", cancellationToken);

    private static async Task<HttpResponseMessage> SendAsync(HttpClient browser, string path, string? token, GrantRequest? grant,
        CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (token is not null) request.Headers.Add("X-CSRF-TOKEN", token);
        if (grant is not null) request.Content = JsonContent.Create(grant);
        return await browser.SendAsync(request, ct);
    }

    private static async Task PostAsync(HttpClient browser, string path, string? token, GrantRequest? grant, HttpStatusCode expected,
        CancellationToken ct = default)
    {
        using var response = await SendAsync(browser, path, token, grant, ct);
        Assert.Equal(expected, response.StatusCode);
    }

    private sealed record GrantRequest(Guid Target, Guid Terminal, Guid Location, string Operation);

    private sealed class PilotEndpoints(string executorConnection, PilotRevocationHooks? revocation) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.UseEndpoints(endpoints =>
            {
                endpoints.MapPost(GrantRoute, (HttpContext http, IAntiforgery csrf, IRecordActorContext actor, GrantRequest grant) =>
                    ExecuteAsync(http, csrf, actor, grant)).RequireAuthorization("SessionOnly");
                endpoints.MapPost(RevokeRoute, (HttpContext http, IAntiforgery csrf, IRecordActorContext actor) =>
                    ExecuteAsync(http, csrf, actor, null)).RequireAuthorization("SessionOnly");
            });
        };

        private async Task<IResult> ExecuteAsync(HttpContext http, IAntiforgery csrf, IRecordActorContext actor, GrantRequest? grant)
        {
            http.Response.Headers.CacheControl = "no-store";
            try
            {
                await csrf.ValidateRequestAsync(http);
            }
            catch (AntiforgeryValidationException)
            {
                return Results.BadRequest();
            }

            if (SessionCookieEvents.GetTrustedActor(http) is not { } trusted
                || actor.Current is not { } session
                || session.AccountId != trusted.AccountId || session.SessionId != trusted.SessionId)
                return Results.Unauthorized();

            var hooks = grant is null ? revocation : null;
            var connection = hooks is null ? executorConnection
                : new NpgsqlConnectionStringBuilder(executorConnection) { ApplicationName = hooks.ApplicationName }.ConnectionString;
            await using var db = new MaintenanceContext(new DbContextOptionsBuilder<MaintenanceContext>().UseNpgsql(connection).Options);
            try
            {
                await new RecordAuditTransaction(db, actor).ExecuteAsync(async cancellation =>
                {
                    if (grant is null)
                    {
                        await RevokeGrantInTransactionAsync(db, cancellation);
                        if (hooks?.Gate is { } gate)
                            await gate.PauseAsync((NpgsqlConnection)db.Database.GetDbConnection(), cancellation);
                    }
                    else
                        await db.Database.ExecuteSqlInterpolatedAsync(
                            $"SELECT step5a_pilot.grant_create({grant.Target},{grant.Terminal},{grant.Location},{grant.Operation})",
                            cancellation);
                }, cancellationToken: http.RequestAborted);
                return Results.NoContent();
            }
            catch (PostgresException ex) when (ex.SqlState is "42501" or "28000")
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }
            catch (PostgresException ex) when (ex.SqlState is "23503" or "23505" or "23514")
            {
                return Results.Conflict();
            }
        }
    }
}

internal sealed record PilotRevocationHooks(string ApplicationName, CreateAndInstallPhysicalAssetRaceTestSupport.RaceGate Gate);
