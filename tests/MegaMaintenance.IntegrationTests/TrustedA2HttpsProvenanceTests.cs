using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MegaMaintenance.Api.Authentication;
using MegaMaintenance.Api.Authorization.Proof;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Application.Authorization.Proof;
using MegaMaintenance.Application.Identity;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class TrustedA2HttpsProvenanceTests(IdentityDatabaseFixture database)
{
    private const string ProbePath = "/synthetic-c3a3a/unsigned-proof";
    private static readonly InventoryProofOperation Operation = InventoryProofOperation.Read(InventoryProofOperationCode.PersonnelCurrent);
    private static readonly InventoryProofScope Scope = new(new Guid("01234567-89ab-cdef-0123-456789abcdef"));
    private static readonly InventoryProofDomain Domain = new(
        new("10000000-0000-4000-8000-000000000001"), new("20000000-0000-4000-8000-000000000002"),
        new("30000000-0000-4000-8000-000000000003"), new("40000000-0000-4000-8000-000000000004"));
    private static readonly InventoryProofChallenge Challenge = new(3072, 9384, 15,
        DateTimeOffset.UnixEpoch.AddDays(1), DateTimeOffset.UnixEpoch.AddDays(1).AddSeconds(5));

    [Fact]
    public async Task RealHttpsCookieBindsOneUnsignedAttemptToTheValidatedDatabaseSession()
    {
        var observations = new ProbeObservations();
        await using var factory = new AuthApiFactory(database.ConnectionString, environment: "Development")
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                services.AddSingleton(observations);
                services.AddSingleton<IStartupFilter, SyntheticProbeEndpoint>();
            }));
        factory.UseKestrel(options => options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps()));
        factory.StartServer();
        var addresses = factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
        var address = Assert.Single(addresses).Replace("127.0.0.1", "localhost", StringComparison.Ordinal);
        Assert.StartsWith("https://", address, StringComparison.Ordinal);

        // Use the OS trust store; no callback bypasses TLS certificate verification.
        using var trustedTls = new HttpClient();
        using var health = await trustedTls.GetAsync(address + "/api/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);

        var user = await SessionTestAccounts.CreateAsync(factory.Services);
        using var browser = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = true,
            CookieContainer = new CookieContainer()
        })
        {
            BaseAddress = new Uri(address)
        };
        using var anonymous = await browser.PostAsync(ProbePath, null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var loginToken = await TokenAsync(browser);
        using var loginRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { userName = user.UserName, password = SessionTestAccounts.Password })
        };
        loginRequest.Headers.Add("X-CSRF-TOKEN", loginToken);
        using var login = await browser.SendAsync(loginRequest);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var missingCsrf = await browser.PostAsync(ProbePath, null);
        Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);
        Assert.Empty(observations.Snapshot());

        var token = await TokenAsync(browser);
        var forgedId = Guid.NewGuid();
        using var acceptedRequest = new HttpRequestMessage(HttpMethod.Post,
            ProbePath + $"?accountId={forgedId}&sessionId={forgedId}&role=Administrator")
        {
            Content = JsonContent.Create(new { accountId = forgedId, sessionId = forgedId, role = "Administrator" })
        };
        acceptedRequest.Headers.Add("X-CSRF-TOKEN", token);
        using var accepted = await browser.SendAsync(acceptedRequest);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Contains("no-store", accepted.Headers.CacheControl?.ToString());
        Assert.Equal("{\"accepted\":true}", await accepted.Content.ReadAsStringAsync());

        var observation = Assert.Single(observations.Snapshot());
        Assert.Equal(user.Id, observation.AccountId);
        Assert.NotEqual(forgedId, observation.AccountId);
        Assert.NotEqual(forgedId, observation.SessionId);
        Assert.Equal(observation.AccountId, observation.EncodedAccountId);
        Assert.Equal(observation.SessionId, observation.EncodedSessionId);
        Assert.Equal(235, observation.BodyLength);
        Assert.InRange(observation.PayloadLength, 8, 2048);

        // Keep the validated cookie, but revoke its real database session out of band.
        await SessionTestAccounts.InScope(factory.Services, async services =>
        {
            await services.GetRequiredService<IAuthenticationSessions>()
                .RevokeAsync(user.Id, observation.SessionId, false, CancellationToken.None);
            return true;
        });
        using var revokedRequest = new HttpRequestMessage(HttpMethod.Post, ProbePath);
        revokedRequest.Headers.Add("X-CSRF-TOKEN", token);
        using var revoked = await browser.SendAsync(revokedRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        Assert.Single(observations.Snapshot());
    }

    private static async Task<string> TokenAsync(HttpClient browser)
    {
        using var response = await browser.GetAsync("/api/auth/antiforgery");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("requestToken").GetString()!;
    }

    // The endpoint exists only inside the integration test host, never the shipped API.
    private sealed class SyntheticProbeEndpoint : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.UseEndpoints(endpoints =>
                endpoints.MapPost(ProbePath, ExecuteAsync).RequireAuthorization("SessionOnly"));
        };

        private static async Task<IResult> ExecuteAsync(HttpContext http, IAntiforgery antiforgery,
            ProbeObservations observations)
        {
            http.Response.Headers.CacheControl = "no-store";
            try
            {
                await antiforgery.ValidateRequestAsync(http);
            }
            catch (AntiforgeryValidationException)
            {
                return Results.BadRequest();
            }

            var actor = SessionCookieEvents.GetTrustedActor(http);
            if (actor is null)
                return Results.Unauthorized();

            // No key, HMAC, real verifier, protected read or audit is connected in this slice.
            var request = new InventoryProofRequest(new());
            var issuance = InventoryProofIssuance.TryBegin(http, Operation, InventoryReadKind.List,
                Scope, request, TimeProvider.System);
            var unsigned = issuance?.TryEncode(http, request, Domain, Challenge);
            if (unsigned is null || issuance!.TryEncode(http, request, Domain, Challenge) is not null
                || InventoryProofIssuance.TryBegin(http, Operation, InventoryReadKind.List,
                    Scope, request, TimeProvider.System) is not null)
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

            observations.Add(new ProbeObservation(actor.AccountId, actor.SessionId,
                new Guid(unsigned.Body.AsSpan().Slice(94, 16), bigEndian: true),
                new Guid(unsigned.Body.AsSpan().Slice(110, 16), bigEndian: true),
                unsigned.Body.Length, unsigned.Payload.Length));
            return Results.Ok(new { accepted = true });
        }
    }

    private sealed record ProbeObservation(Guid AccountId, Guid SessionId,
        Guid EncodedAccountId, Guid EncodedSessionId, int BodyLength, int PayloadLength);

    private sealed class ProbeObservations
    {
        private readonly List<ProbeObservation> observations = [];

        internal void Add(ProbeObservation observation)
        {
            lock (observations)
                observations.Add(observation);
        }

        internal ProbeObservation[] Snapshot()
        {
            lock (observations)
                return [.. observations];
        }
    }
}
