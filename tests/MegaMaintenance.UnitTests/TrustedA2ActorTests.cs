using System.Security.Claims;
using System.Text;
using MegaMaintenance.Api.Authentication;
using MegaMaintenance.Application.Authorization.Proof;
using MegaMaintenance.Application.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace MegaMaintenance.UnitTests;

public sealed class TrustedA2ActorTests
{
    private static readonly Guid AccountId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid SessionId = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid OtherId = Guid.Parse("33333333-3333-4333-8333-333333333333");

    [Fact]
    public async Task SuccessfulCookieValidationStampsTheServerValidatedActor()
    {
        var http = CreateRequest();
        var expectedUser = new SessionUser(AccountId, "synthetic");
        var events = new SessionCookieEvents(new Sessions(AccountId, SessionId, expectedUser));

        var validation = await ValidateAsync(http, events);

        Assert.NotNull(validation.Principal);
        Assert.Same(expectedUser, http.Items[SessionCookieEvents.UserItem]);
        var actor = Assert.IsType<SessionCookieEvents.TrustedA2Actor>(SessionCookieEvents.GetTrustedActor(http));
        Assert.Equal(AccountId, actor.AccountId);
        Assert.Equal(SessionId, actor.SessionId);
        Assert.Equal(A2ValidationProfile.HttpsMegaSession, actor.Profile);
        Assert.Equal("MegaSession", actor.AuthenticationScheme);
        Assert.Equal("SessionCookieEvents.ValidatePrincipal", actor.ValidationSource);
    }

    [Fact]
    public void PrincipalAndLegacySessionItemAloneDoNotProvideTrustedEvidence()
    {
        var http = CreateRequest();
        http.Items[SessionCookieEvents.UserItem] = new SessionUser(AccountId, "synthetic");

        Assert.NotNull(SessionRecordActorContext.GetCurrent(http));
        Assert.Null(SessionCookieEvents.GetTrustedActor(http));
        Assert.Null(SessionCookieEvents.GetTrustedActor(null));
    }

    [Fact]
    public async Task RequestInputsDoNotOverrideServerValidatedActor()
    {
        var http = CreateRequest();
        http.Request.Headers["X-Account-Id"] = OtherId.ToString();
        http.Request.Headers["X-Session-Id"] = OtherId.ToString();
        http.Request.QueryString = new QueryString($"?accountId={OtherId}&sessionId={OtherId}");
        http.Request.RouteValues["accountId"] = OtherId;
        http.Request.RouteValues["sessionId"] = OtherId;
        using var body = new MemoryStream(Encoding.UTF8.GetBytes($$"""{"accountId":"{{OtherId}}","sessionId":"{{OtherId}}"}"""));
        http.Request.Body = body;

        await ValidateAsync(http, ValidEvents());

        var actor = Assert.IsType<SessionCookieEvents.TrustedA2Actor>(SessionCookieEvents.GetTrustedActor(http));
        Assert.Equal(AccountId, actor.AccountId);
        Assert.Equal(SessionId, actor.SessionId);
        Assert.Equal(0, body.Position);
    }

    [Theory]
    [InlineData("http")]
    [InlineData("scheme")]
    [InlineData("identity")]
    [InlineData("account")]
    [InlineData("session")]
    [InlineData("empty-account")]
    [InlineData("empty-session")]
    [InlineData("session-user")]
    [InlineData("missing-user")]
    public async Task TrustedActorRequiresTheCurrentA2GuardsAndBothValidatedIdentifiers(string mismatch)
    {
        var http = CreateRequest();
        await ValidateAsync(http, ValidEvents());
        var actor = Assert.IsType<SessionCookieEvents.TrustedA2Actor>(SessionCookieEvents.GetTrustedActor(http));
        switch (mismatch)
        {
            case "http":
                http.Request.Scheme = "http";
                break;
            case "scheme":
                http.User = Principal(AccountId, SessionId, "OtherScheme");
                break;
            case "identity":
                http.User = Principal(AccountId, SessionId, null);
                break;
            case "account":
                http.User = Principal(OtherId, SessionId);
                http.Items[SessionCookieEvents.UserItem] = new SessionUser(OtherId, "synthetic");
                break;
            case "session":
                http.User = Principal(AccountId, OtherId);
                break;
            case "empty-account":
                http.User = Principal(Guid.Empty, SessionId);
                http.Items[SessionCookieEvents.UserItem] = new SessionUser(Guid.Empty, "synthetic");
                break;
            case "empty-session":
                http.User = Principal(AccountId, Guid.Empty);
                break;
            case "session-user":
                http.Items[SessionCookieEvents.UserItem] = new SessionUser(OtherId, "synthetic");
                break;
            case "missing-user":
                http.Items.Remove(SessionCookieEvents.UserItem);
                break;
        }

        Assert.Null(SessionCookieEvents.GetTrustedActor(http));
        Assert.False(actor.IsCurrent());
        Assert.False(actor.TryReserveIssuance());
    }

    [Fact]
    public async Task NonMegaCookieSchemeDoesNotStampActorEvenWhenStorageReturnsAUser()
    {
        var http = CreateRequest();

        await ValidateAsync(http, ValidEvents(), "OtherScheme");

        Assert.NotNull(http.Items[SessionCookieEvents.UserItem]);
        Assert.Null(SessionCookieEvents.GetTrustedActor(http));
    }

    [Theory]
    [InlineData("empty-account")]
    [InlineData("empty-session")]
    [InlineData("mismatched-account")]
    public async Task InvalidStorageSnapshotCannotStampActor(string mismatch)
    {
        var accountId = mismatch == "empty-account" ? Guid.Empty : AccountId;
        var sessionId = mismatch == "empty-session" ? Guid.Empty : SessionId;
        var userId = mismatch == "mismatched-account" ? OtherId : accountId;
        var http = CreateRequest();
        http.User = Principal(accountId, sessionId);
        var events = new SessionCookieEvents(new Sessions(accountId, sessionId, new SessionUser(userId, "synthetic")));

        await ValidateAsync(http, events);

        Assert.Null(SessionCookieEvents.GetTrustedActor(http));
    }

    [Theory]
    [InlineData("storage")]
    [InlineData("health")]
    [InlineData("http")]
    [InlineData("claims")]
    public async Task RejectedRevalidationPermanentlyInvalidatesTheRequestEvidence(string reason)
    {
        var http = CreateRequest();
        await ValidateAsync(http, ValidEvents());
        var actor = Assert.IsType<SessionCookieEvents.TrustedA2Actor>(SessionCookieEvents.GetTrustedActor(http));
        var rejectingEvents = ValidEvents();
        switch (reason)
        {
            case "storage":
                rejectingEvents = new SessionCookieEvents(new Sessions(AccountId, SessionId, null));
                break;
            case "health":
                http.Request.Path = "/api/health";
                break;
            case "http":
                http.Request.Scheme = "http";
                break;
            case "claims":
                http.User = new ClaimsPrincipal(new ClaimsIdentity());
                break;
        }

        var validation = await ValidateAsync(http, rejectingEvents);
        Assert.Null(validation.Principal);
        http.Request.Path = "/api/synthetic";
        http.Request.Scheme = "https";
        http.User = Principal(AccountId, SessionId);
        await ValidateAsync(http, ValidEvents());

        Assert.Null(SessionCookieEvents.GetTrustedActor(http));
        Assert.False(actor.TryReserveIssuance());
    }

    [Fact]
    public async Task OverwritingTheValidatedSnapshotInTheSameRequestCannotRebindEvidence()
    {
        var http = CreateRequest();
        await ValidateAsync(http, ValidEvents());
        var original = Assert.IsType<SessionCookieEvents.TrustedA2Actor>(SessionCookieEvents.GetTrustedActor(http));
        http.User = Principal(AccountId, OtherId);
        var otherSession = new SessionCookieEvents(new Sessions(AccountId, OtherId, new SessionUser(AccountId, "synthetic")));

        await ValidateAsync(http, otherSession);

        Assert.Null(SessionCookieEvents.GetTrustedActor(http));
        Assert.False(original.TryReserveIssuance());
    }

    [Fact]
    public async Task RepeatedSuccessfulValidationKeepsTheSameIssuanceSlot()
    {
        var http = CreateRequest();
        await ValidateAsync(http, ValidEvents());
        var actor = Assert.IsType<SessionCookieEvents.TrustedA2Actor>(SessionCookieEvents.GetTrustedActor(http));
        Assert.True(actor.TryReserveIssuance());

        await ValidateAsync(http, ValidEvents());

        Assert.Same(actor, SessionCookieEvents.GetTrustedActor(http));
        Assert.False(actor.TryReserveIssuance());
    }

    [Fact]
    public async Task ClearingItemsAndRevalidatingDoesNotCreateASecondIssuanceSlot()
    {
        var http = await CreateValidatedRequestAsync();
        var original = Assert.IsType<SessionCookieEvents.TrustedA2Actor>(SessionCookieEvents.GetTrustedActor(http));
        Assert.True(original.TryReserveIssuance());
        http.Items.Clear();

        await ValidateAsync(http, ValidEvents());

        Assert.Null(SessionCookieEvents.GetTrustedActor(http));
        Assert.False(original.TryReserveIssuance());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ValidationThatCompletesLaterCannotReplaceAnIssuedActor(bool succeeds)
    {
        var http = CreateRequest();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var user = succeeds ? new SessionUser(AccountId, "synthetic") : null;
        var waiting = ValidateAsync(http, new(new Sessions(AccountId, SessionId, user, release.Task)));
        await ValidateAsync(http, ValidEvents());
        var original = Assert.IsType<SessionCookieEvents.TrustedA2Actor>(SessionCookieEvents.GetTrustedActor(http));
        Assert.True(original.TryReserveIssuance());

        release.SetResult();
        await waiting;

        Assert.Same(succeeds ? original : null, SessionCookieEvents.GetTrustedActor(http));
        Assert.False(original.TryReserveIssuance());
    }

    [Fact]
    public async Task CopiedItemsCannotTransferEvidenceToAnotherRequest()
    {
        var original = CreateRequest();
        await ValidateAsync(original, ValidEvents());
        var actor = Assert.IsType<SessionCookieEvents.TrustedA2Actor>(SessionCookieEvents.GetTrustedActor(original));
        var second = CreateRequest();
        second.Items = original.Items;

        Assert.Null(SessionCookieEvents.GetTrustedActor(second));
        Assert.Same(actor, SessionCookieEvents.GetTrustedActor(original));
    }

    [Fact]
    public async Task ItemsKeyDoesNotGrantAccessToTheActorConstructor()
    {
        var http = await CreateValidatedRequestAsync();
        var observedKey = Assert.Single(http.Items.Keys, key => key is not string);
        var items = Assert.IsAssignableFrom<IItemsFeature>(http.Features.Get<IItemsFeature>());

        Assert.Throws<ArgumentException>(() =>
            new SessionCookieEvents.TrustedA2Actor(observedKey, http, items, AccountId, SessionId));
    }

    [Fact]
    public async Task ReusedHttpContextRequiresFreshEvidence()
    {
        var http = CreateRequest();
        await ValidateAsync(http, ValidEvents());
        var prior = Assert.IsType<SessionCookieEvents.TrustedA2Actor>(SessionCookieEvents.GetTrustedActor(http));
        var priorItems = http.Items;
        Assert.True(prior.TryReserveIssuance());
        http.Uninitialize();
        var features = new FeatureCollection();
        features.Set<IHttpRequestFeature>(new HttpRequestFeature { Scheme = "https", Path = "/api/synthetic" });
        http.Initialize(features);
        http.User = Principal(AccountId, SessionId);
        http.Items = priorItems;

        Assert.Null(SessionCookieEvents.GetTrustedActor(http));
        Assert.False(prior.IsCurrent());
        await ValidateAsync(http, ValidEvents());
        var fresh = Assert.IsType<SessionCookieEvents.TrustedA2Actor>(SessionCookieEvents.GetTrustedActor(http));
        Assert.NotSame(prior, fresh);
        Assert.True(fresh.TryReserveIssuance());
    }

    [Fact]
    public async Task OnlyOneConcurrentReservationSucceeds()
    {
        var http = CreateRequest();
        await ValidateAsync(http, ValidEvents());
        var actor = Assert.IsType<SessionCookieEvents.TrustedA2Actor>(SessionCookieEvents.GetTrustedActor(http));
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = Enumerable.Range(0, 8).Select(async _ =>
        {
            await start.Task;
            return actor.TryReserveIssuance();
        }).ToArray();
        start.SetResult();

        Assert.Single(await Task.WhenAll(attempts), success => success);
    }

    internal static async Task<DefaultHttpContext> CreateValidatedRequestAsync()
    {
        var http = CreateRequest();
        await ValidateAsync(http, ValidEvents());
        return http;
    }

    private static DefaultHttpContext CreateRequest()
    {
        var http = new DefaultHttpContext { User = Principal(AccountId, SessionId) };
        http.Request.Scheme = "https";
        http.Request.Path = "/api/synthetic";
        return http;
    }

    private static ClaimsPrincipal Principal(Guid accountId, Guid sessionId, string? scheme = "MegaSession") =>
        new(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, accountId.ToString()),
            new Claim(SessionCookieEvents.SessionClaim, sessionId.ToString())
        ], scheme));

    private static SessionCookieEvents ValidEvents() =>
        new(new Sessions(AccountId, SessionId, new SessionUser(AccountId, "synthetic")));

    private static async Task<CookieValidatePrincipalContext> ValidateAsync(
        HttpContext http, SessionCookieEvents events, string schemeName = "MegaSession")
    {
        var scheme = new AuthenticationScheme(schemeName, null, typeof(CookieAuthenticationHandler));
        var ticket = new AuthenticationTicket(http.User, schemeName);
        var validation = new CookieValidatePrincipalContext(http, scheme, new CookieAuthenticationOptions(), ticket);
        await events.ValidatePrincipal(validation);
        return validation;
    }

    private sealed class Sessions(Guid accountId, Guid sessionId, SessionUser? user, Task? gate = null) : IAuthenticationSessions
    {
        public Task<SessionGrant?> LoginAsync(string userName, string password, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public async Task<SessionUser?> ValidateAsync(Guid userId, Guid requestedSessionId, bool userActivity,
            CancellationToken cancellationToken)
        {
            if (gate is not null)
                await gate.WaitAsync(cancellationToken);
            return userId == accountId && requestedSessionId == sessionId && !userActivity ? user : null;
        }

        public Task RevokeAsync(Guid userId, Guid requestedSessionId, bool allSessions, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
