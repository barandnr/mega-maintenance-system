using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MegaMaintenance.Api.Authorization;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Domain.Identity;
using MegaMaintenance.Domain.Records;
using MegaMaintenance.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

public sealed partial class CreateAndInstallPhysicalAssetHttpsTests
{
    private const string SessionCookieName = "__Host-MegaSession";
    private const string AntiforgeryCookieName = "__Host-MegaAntiforgery";

    [Fact]
    public async Task C02_AnonymousMissingAndInvalidSessionCookiesStopBeforeBusinessTransaction()
    {
        await using var test = await CreateAndInstallPhysicalAssetHttpsTestSupport.CreateAsync(database);
        using var anonymous = PilotAuthorityBootstrapTests.Browser(test.Address);
        using var anonymousResponse = await test.SendAsync(null, anonymous);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);

        var csrf = await test.GetCsrfAsync();
        var cookies = new CookieContainer();
        var csrfCookie = Assert.IsType<Cookie>(test.Cookies.GetCookies(test.Address)[AntiforgeryCookieName]);
        cookies.Add(test.Address, new Cookie(AntiforgeryCookieName, csrfCookie.Value, "/") { Secure = true });
        using var browser = PilotAuthorityBootstrapTests.Browser(test.Address, cookies);
        using var missing = await test.SendAsync(csrf, browser);
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);

        cookies.Add(test.Address, new Cookie(SessionCookieName, "synthetic-invalid-a2-cookie", "/") { Secure = true });
        using var invalid = await test.SendAsync(csrf, browser);
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
        Assert.Equal(0, test.Controls.Attempts);
        await CreateAndInstallPhysicalAssetTests.AssertNoEquipmentAsync(test.Pilot);
    }

    [Theory]
    [InlineData("revoked")]
    [InlineData("expired")]
    [InlineData("inactive")]
    [InlineData("security stamp changed")]
    public async Task C03_A2SessionInvalidationStopsBeforeBusinessTransaction(string state)
    {
        await using var test = await CreateAndInstallPhysicalAssetHttpsTestSupport.CreateAsync(database);
        var csrf = await test.GetCsrfAsync();
        using var sessionBefore = await test.Browser.GetAsync("/api/auth/session");
        Assert.Equal(HttpStatusCode.OK, sessionBefore.StatusCode);

        if (state == "revoked")
            await test.Pilot.RevokeTargetSessionAsync();
        else
            await InvalidateEquipmentSessionAsync(test.Pilot, state);

        Assert.NotNull(test.Cookies.GetCookies(test.Address)[SessionCookieName]);
        using var response = await test.SendAsync(csrf);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, test.Controls.Attempts);
        await CreateAndInstallPhysicalAssetTests.AssertNoEquipmentAsync(test.Pilot);
    }

    private static async Task InvalidateEquipmentSessionAsync(CreateAndInstallPhysicalAssetTestSupport pilot, string state)
    {
        // Change only the exact synthetic session or account inside the verified disposable pilot database.
        // Moving the persisted session timestamps together preserves their ordering constraints and leaves the HTTPS cookie intact.
        var sql = state switch
        {
            "expired" => """
                UPDATE public."UserSessions"
                SET "CreatedAtUtc"="CreatedAtUtc"-interval '9 hours',
                    "LastActivityAtUtc"="LastActivityAtUtc"-interval '9 hours',
                    "IdleExpiresAtUtc"="IdleExpiresAtUtc"-interval '9 hours',
                    "AbsoluteExpiresAtUtc"="AbsoluteExpiresAtUtc"-interval '9 hours'
                WHERE "UserId"=$1 AND "Id"=$2 AND "RevokedAtUtc" IS NULL
                """,
            "inactive" => """UPDATE public."AspNetUsers" SET "IsActive"=FALSE WHERE "Id"=$1 AND "IsActive" """,
            "security stamp changed" => """UPDATE public."AspNetUsers" SET "SecurityStamp"=$2 WHERE "Id"=$1 """,
            _ => throw new ArgumentOutOfRangeException(nameof(state))
        };
        await using var observer = await pilot.OpenObserverAsync();
        await using var command = new NpgsqlCommand(sql, observer);
        command.Parameters.AddWithValue(pilot.TargetActor.AccountId);
        if (state == "expired")
            command.Parameters.AddWithValue(pilot.TargetActor.SessionId);
        if (state == "security stamp changed")
            command.Parameters.AddWithValue(Guid.NewGuid().ToString("N"));
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task C04_MissingInvalidAndForeignContextCsrfStopBeforeBusinessTransaction()
    {
        await using var test = await CreateAndInstallPhysicalAssetHttpsTestSupport.CreateAsync(database);
        await test.GetCsrfAsync();
        using var missing = await test.SendAsync(null);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        using var invalid = await test.SendAsync("synthetic-invalid-csrf");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        using var operatorBrowser = await test.CreateOperatorBrowserAsync();
        using var foreignContext = await operatorBrowser.GetAsync("/api/auth/antiforgery");
        Assert.Equal(HttpStatusCode.OK, foreignContext.StatusCode);
        using var body = JsonDocument.Parse(await foreignContext.Content.ReadAsStringAsync());
        var foreignToken = body.RootElement.GetProperty("requestToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(foreignToken));
        var foreignCookie = Assert.Single(foreignContext.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith(AntiforgeryCookieName + "=", StringComparison.Ordinal));
        var mixedCookies = new CookieContainer();
        var targetSession = Assert.IsType<Cookie>(test.Cookies.GetCookies(test.Address)[SessionCookieName]);
        mixedCookies.Add(test.Address, new Cookie(SessionCookieName, targetSession.Value, "/") { Secure = true });
        mixedCookies.SetCookies(test.Address, foreignCookie);
        Assert.NotNull(mixedCookies.GetCookies(test.Address)[AntiforgeryCookieName]);
        using var mixedBrowser = PilotAuthorityBootstrapTests.Browser(test.Address, mixedCookies);
        using var mixedSession = await mixedBrowser.GetAsync("/api/auth/session");
        Assert.Equal(HttpStatusCode.OK, mixedSession.StatusCode);
        using var foreign = await test.SendAsync(foreignToken, mixedBrowser);
        Assert.Equal(HttpStatusCode.BadRequest, foreign.StatusCode);
        Assert.Equal(0, test.Controls.Attempts);
        await CreateAndInstallPhysicalAssetTests.AssertNoEquipmentAsync(test.Pilot);
    }

    [Fact]
    public async Task C05_UnmappedSecuritySensitiveFieldsAreRejectedBeforeBusinessTransaction()
    {
        await using var test = await CreateAndInstallPhysicalAssetHttpsTestSupport.CreateAsync(database);
        var csrf = await test.GetCsrfAsync();
        var fields = new Dictionary<string, object>
        {
            ["actorId"] = Guid.NewGuid(),
            ["accountId"] = Guid.NewGuid(),
            ["sessionId"] = Guid.NewGuid(),
            ["permissionId"] = Guid.NewGuid(),
            ["grantId"] = Guid.NewGuid(),
            ["authorizationDecision"] = "Allow",
            ["operation"] = "personnel.inventory.read",
            ["auditIdentity"] = Guid.NewGuid(),
            ["recordResponsibility"] = Guid.NewGuid(),
            ["assetId"] = Guid.NewGuid(),
            ["installationId"] = Guid.NewGuid(),
            ["terminalId"] = Guid.NewGuid(),
            ["locationId"] = Guid.NewGuid(),
            ["createdAtUtc"] = DateTimeOffset.UnixEpoch,
            ["openedRecordedAtUtc"] = DateTimeOffset.UnixEpoch,
            ["unexpectedField"] = true
        };
        foreach (var field in fields)
        {
            var request = new Dictionary<string, object>
            {
                ["displayName"] = "Synthetic equipment",
                ["serialNumberPresence"] = "Provided",
                ["serialNumber"] = "SYNTHETIC-001",
                [field.Key] = field.Value
            };
            using var response = await test.SendAsync(csrf, body: request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        Assert.Equal(0, test.Controls.Attempts);
        await CreateAndInstallPhysicalAssetTests.AssertNoEquipmentAsync(test.Pilot);
    }

    [Fact]
    public async Task C05_ClientIdentityAndOperationHintsDoNotReplaceTrustedRequestContext()
    {
        await using var test = await CreateAndInstallPhysicalAssetHttpsTestSupport.CreateAsync(database);
        var csrf = await test.GetCsrfAsync();
        var pilot = test.Pilot;
        var endpoint = Assert.Single(pilot.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>(),
            candidate => candidate.RoutePattern.RawText == CreateAndInstallPhysicalAssetHttpsTestSupport.Route);
        Assert.Equal(HttpMethods.Post, Assert.Single(endpoint.Metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods));
        Assert.Equal("SessionOnly", Assert.Single(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()).Policy);
        var operation = Assert.Single(endpoint.Metadata.GetOrderedMetadata<EquipmentHttpsOperation>());
        Assert.Equal(CreateAndInstallPhysicalAssetTestSupport.Operation, operation.Key);
        var (otherAccount, otherSession) = pilot.OperatorActor;
        const string otherOperation = "personnel.inventory.read";
        test.Cookies.Add(test.Address, new Cookie("actorId", otherAccount.ToString(), "/") { Secure = true });
        test.Cookies.Add(test.Address, new Cookie("sessionId", otherSession.ToString(), "/") { Secure = true });
        test.Cookies.Add(test.Address, new Cookie("operation", otherOperation, "/") { Secure = true });

        using var request = CreateAndInstallPhysicalAssetHttpsTestSupport.NewRequest(pilot.TerminalId, pilot.LocationId, csrf);
        request.RequestUri = new Uri(CreateAndInstallPhysicalAssetHttpsTestSupport.Path(pilot.TerminalId, pilot.LocationId) +
            $"?actorId={otherAccount}&accountId={otherAccount}&sessionId={otherSession}&operation={otherOperation}",
            UriKind.Relative);
        request.Headers.Add("X-Actor-Id", otherAccount.ToString());
        request.Headers.Add("X-Account-Id", otherAccount.ToString());
        request.Headers.Add("X-Session-Id", otherSession.ToString());
        request.Headers.Add("X-Operation", otherOperation);
        using var response = await test.Browser.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(1, test.Controls.Attempts);
        Assert.Equal(pilot.TargetActor, Assert.IsType<EquipmentCommitEvidence>(test.Controls.Evidence).Actor);

        var created = Assert.IsType<EquipmentRegistrationResponse>(
            await response.Content.ReadFromJsonAsync<EquipmentRegistrationResponse>());
        await using var observer = pilot.CreateContext();
        var installation = Assert.Single(await observer.AssetInstallations.AsNoTracking().ToArrayAsync());
        Assert.Equal(created.AssetId, installation.AssetId);
        Assert.Equal(created.InstallationId, installation.Id);
        Assert.Equal(pilot.TerminalId, installation.TerminalId);
        Assert.Equal(pilot.LocationId, installation.LocationId);
        var events = await observer.AuditEvents.AsNoTracking()
            .Where(row => row.ActorAccountId == pilot.TargetActor.AccountId).ToArrayAsync();
        Assert.Equal(5, events.Length);
        var proof = Assert.Single(events, row => row.EventKind == AuditEventKind.ActorValidated);
        var sessionDeadline = await observer.Database.SqlQuery<DateTime>($"""
            SELECT least("IdleExpiresAtUtc","AbsoluteExpiresAtUtc") AS "Value"
            FROM public."UserSessions" WHERE "Id"={pilot.TargetActor.SessionId} AND "UserId"={pilot.TargetActor.AccountId}
            """).SingleAsync();
        Assert.Equal(sessionDeadline, proof.ActorValidUntilUtc);
    }

    [Fact]
    public async Task C06_UnauthorizedAndMissingScopesReturnTheSameGenericDenial()
    {
        await using var test = await CreateAndInstallPhysicalAssetHttpsTestSupport.CreateAsync(database);
        var pilot = test.Pilot;
        var otherLocationInTerminal = await pilot.AddSameTerminalLocationAsync();
        var csrf = await test.GetCsrfAsync();
        var missingTerminal = Guid.NewGuid();
        var missingLocation = Guid.NewGuid();
        (Guid Terminal, Guid Location)[] scopes =
        [
            (pilot.TerminalId, otherLocationInTerminal),
            (pilot.OtherTerminalId, pilot.OtherLocationId),
            (pilot.OtherTerminalId, pilot.LocationId),
            (missingTerminal, pilot.LocationId),
            (pilot.TerminalId, missingLocation)
        ];

        var denials = new List<(string Body, string? ContentType)>();
        foreach (var (terminal, location) in scopes)
        {
            using var response = await test.SendAsync(csrf, terminalId: terminal, locationId: location);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(terminal.ToString(), body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(location.ToString(), body, StringComparison.OrdinalIgnoreCase);
            denials.Add((body, response.Content.Headers.ContentType?.ToString()));
        }
        Assert.Single(denials.Distinct());
        Assert.Equal(scopes.Length, test.Controls.Attempts);
        await CreateAndInstallPhysicalAssetTests.AssertNoEquipmentAsync(pilot);
    }

    [Theory]
    [InlineData("{", false)]
    [InlineData("""{"serialNumberPresence":"Unknown"}""", false)]
    [InlineData("""{"displayName":"Synthetic equipment","serialNumberPresence":"NotDefined"}""", false)]
    [InlineData("""{"displayName":"Synthetic equipment","serialNumberPresence":1,"serialNumber":"SYNTHETIC-001"}""", false)]
    [InlineData("""{"displayName":" ","serialNumberPresence":"Unknown"}""", true)]
    [InlineData("""{"displayName":"Synthetic equipment","serialNumberPresence":"Provided"}""", true)]
    [InlineData("""{"displayName":"Synthetic equipment","serialNumberPresence":"Unknown","serialNumber":"SYNTHETIC-001"}""", true)]
    [InlineData("""{"displayName":"Synthetic equipment","serialNumberPresence":"Absent","serialNumber":"SYNTHETIC-001"}""", true)]
    public async Task C07_InvalidEquipmentInputReturnsBadRequestAndLeavesNoEquipment(string json, bool entersWriter)
    {
        await using var test = await CreateAndInstallPhysicalAssetHttpsTestSupport.CreateAsync(database);
        var csrf = await test.GetCsrfAsync();
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await test.SendAsync(csrf, body: content);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(entersWriter ? 1 : 0, test.Controls.Attempts);
        await CreateAndInstallPhysicalAssetTests.AssertNoEquipmentAsync(test.Pilot);
    }

    [Fact]
    public async Task C07_ChunkedHttpsBodyWithoutContentLengthEnforcesTheByteLimitBeforeWriting()
    {
        await using var test = await CreateAndInstallPhysicalAssetHttpsTestSupport.CreateAsync(database);
        var csrf = await test.GetCsrfAsync();
        const string valid = """{"displayName":"Synthetic equipment","serialNumberPresence":"Unknown"}""";
        async Task<HttpResponseMessage> SendChunkedAsync(int size)
        {
            using var content = new StringContent(valid.PadRight(size), Encoding.UTF8, "application/json");
            using var request = CreateAndInstallPhysicalAssetHttpsTestSupport.NewRequest(test.Pilot.TerminalId, test.Pilot.LocationId, csrf, content);
            request.Version = HttpVersion.Version11;
            request.VersionPolicy = HttpVersionPolicy.RequestVersionExact;
            request.Headers.TransferEncodingChunked = true;
            return await test.Browser.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        }

        using var oversized = await SendChunkedAsync(4097);
        Assert.Equal(HttpStatusCode.BadRequest, oversized.StatusCode);
        Assert.True(oversized.Headers.CacheControl?.NoStore);
        Assert.Equal(0, test.Controls.Attempts);
        await CreateAndInstallPhysicalAssetTests.AssertNoEquipmentAsync(test.Pilot);
        await AssertSessionReceiptCountAsync(test.Pilot, 0, CancellationToken.None);

        using var allowed = await SendChunkedAsync(4096);
        Assert.Equal(HttpStatusCode.Created, allowed.StatusCode);
        Assert.Equal(1, test.Controls.Attempts);
    }

    [Fact]
    public async Task C17_ProductionHttpsHasNoEquipmentEndpointAndBusinessAuthorizationStaysClosed()
    {
        await using var fixtureServices = database.BuildProvider();
        var user = await SessionTestAccounts.CreateAsync(fixtureServices, kind: AccountKind.MegaPersonnel);
        var operation = CreateAndInstallPhysicalAssetTestSupport.Operation;
        var configuration = DataProtectionTests.CreateKeyConfiguration("valid");
        configuration["Authorization:Enabled"] = "true";
        configuration["Authorization:AllowSyntheticPermissions"] = "true";
        configuration["Authorization:Operations:0"] = operation.Value;
        await using var production = new AuthApiFactory(database.ConnectionString, environment: "Production")
            .WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(configuration)));
        using var browser = PilotAuthorityBootstrapTests.Browser(PilotAuthorityBootstrapTests.Start(production));
        await PilotAuthorityBootstrapTests.LoginAsync(browser, user);
        using var session = await browser.GetAsync("/api/auth/session");
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        var csrf = await PilotAuthorityBootstrapTests.TokenAsync(browser);

        var terminal = Guid.NewGuid();
        var location = Guid.NewGuid();
        using var request = CreateAndInstallPhysicalAssetHttpsTestSupport.NewRequest(terminal, location, csrf);
        using var response = await browser.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        var endpoints = production.Services.GetRequiredService<EndpointDataSource>().Endpoints;
        Assert.DoesNotContain(endpoints.OfType<RouteEndpoint>(), endpoint =>
            endpoint.RoutePattern.RawText is { } route
            && route.StartsWith("/api/terminals/", StringComparison.Ordinal)
            && route.EndsWith("/equipment", StringComparison.Ordinal));
        Assert.All(endpoints, endpoint => Assert.Null(endpoint.Metadata.GetMetadata<BusinessOperationMetadata>()));
        Assert.All(endpoints, endpoint => Assert.Null(endpoint.Metadata.GetMetadata<EquipmentHttpsOperation>()));
        await using var productionScope = production.Services.CreateAsyncScope();
        var services = productionScope.ServiceProvider;
        var policies = services.GetRequiredService<IOptions<AuthorizationOptions>>().Value;
        Assert.Contains(policies.GetPolicy(BusinessAccessAuthorization.PolicyName)!.Requirements,
            requirement => requirement is BusinessAccessRequirement);
        Assert.Same(policies.DefaultPolicy, policies.FallbackPolicy);
        Assert.Null(await services.GetRequiredService<IOperationCatalog>().FindAsync(operation));
        await using var fixtureScope = fixtureServices.CreateAsyncScope();
        var identity = fixtureScope.ServiceProvider.GetRequiredService<IdentityStorageContext>();
        var sessionId = await identity.UserSessions.Where(row => row.UserId == user.Id).Select(row => row.Id).SingleAsync();
        var account = new AccountSecurityContext(user.Id, AccountKind.MegaPersonnel, true, true);
        var authorizer = services.GetRequiredService<IOperationAuthorizer>();
        var typed = await authorizer.AuthorizeTypedAsync(new(account, sessionId, operation,
            new AuthorizationTarget.ParentCreate(new ResourceReference.Location(location))));
        Assert.Equal(AuthorizationReason.UnknownOperation, typed.Reason);
        var legacy = await authorizer.AuthorizeAsync(new(account, operation, location));
        Assert.Equal(AuthorizationReason.UnknownOperation, legacy.Reason);
    }
}
