using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using MegaMaintenance.Application.Identity;
using MegaMaintenance.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class AuthenticationApiTests(IdentityDatabaseFixture database)
{
    [Fact]
    public async Task SuccessfulLoginUsesSecureSessionCookieAndLimitedSummaryAndPreventsFixation()
    {
        await using var factory = new AuthApiFactory(database.ConnectionString);
        var user = await SessionTestAccounts.CreateAsync(factory.Services);
        using var browser = new ApiBrowser(factory);
        using var first = await browser.Login(user.UserName);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var cookieHeader = first.Headers.GetValues("Set-Cookie").Single(x => x.StartsWith("__Host-MegaSession=", StringComparison.Ordinal));
        Assert.Contains("secure", cookieHeader, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookieHeader, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookieHeader, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookieHeader, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", cookieHeader, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("expires=", cookieHeader, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("max-age=", cookieHeader, StringComparison.OrdinalIgnoreCase);
        var body = await first.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        Assert.Equal(["id", "userName"], document.RootElement.EnumerateObject().Select(x => x.Name).Order());
        Assert.DoesNotContain(SessionTestAccounts.Password, body, StringComparison.Ordinal);
        Assert.DoesNotContain("stamp", body, StringComparison.OrdinalIgnoreCase);
        using var session = await browser.Send(HttpMethod.Get, "/api/auth/session");
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        var oldCookie = browser.Cookies.GetCookieHeader(browser.Origin);
        using var second = await browser.Login(user.UserName);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.NotEqual(oldCookie, browser.Cookies.GetCookieHeader(browser.Origin));
        using var business = await browser.Send(HttpMethod.Get, "/api/customers");
        Assert.Equal(HttpStatusCode.Forbidden, business.StatusCode);
    }

    [Theory]
    [InlineData("wrong")]
    [InlineData("unknown")]
    [InlineData("inactive")]
    [InlineData("mfa")]
    [InlineData("locked")]
    public async Task RejectedLoginsAreIndistinguishableAndIssueNoCookie(string condition)
    {
        await using var factory = new AuthApiFactory(database.ConnectionString);
        var user = await SessionTestAccounts.CreateAsync(factory.Services, condition != "inactive", condition == "mfa");
        if (condition == "locked")
        {
            await using var scope = factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IdentityStorageContext>().Users.Where(x => x.Id == user.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.LockoutEnd, DateTimeOffset.UtcNow.AddMinutes(15)));
        }
        using var browser = new ApiBrowser(factory);
        using var response = await browser.Login(condition == "unknown" ? "missing-" + Guid.NewGuid() : user.UserName,
            condition == "wrong" ? "wrong" : SessionTestAccounts.Password);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync());
        Assert.False(response.Headers.TryGetValues("Set-Cookie", out _));
        Assert.Null(response.Headers.Location);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("broken")]
    [InlineData("foreign")]
    public async Task InvalidCsrfHasNoAuthenticationSideEffects(string condition)
    {
        await using var factory = new AuthApiFactory(database.ConnectionString);
        var user = await SessionTestAccounts.CreateAsync(factory.Services);
        using var browser = new ApiBrowser(factory);
        using var other = new ApiBrowser(factory);
        var token = condition == "foreign" ? await other.Token() : condition == "broken" ? "invalid" : null;
        await browser.Token();
        using var response = await browser.Send(HttpMethod.Post, "/api/auth/login", token,
            JsonContent.Create(new { userName = user.UserName, password = "wrong" }));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityStorageContext>();
        Assert.Equal(0, (await context.Users.SingleAsync(x => x.Id == user.Id)).AccessFailedCount);
        Assert.False(await context.UserSessions.AnyAsync(x => x.UserId == user.Id));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("{")]
    [InlineData("{\"userName\":\"synthetic\",\"password\":\"synthetic\",\"role\":\"admin\"}")]
    [InlineData("{\"userName\":\" \",\"password\":\"synthetic\"}")]
    [InlineData("{\"userName\":\"synthetic\",\"password\":\"\"}")]
    public async Task InvalidJsonAndUnapprovedInputFieldsAreRejected(string json)
    {
        await using var factory = new AuthApiFactory(database.ConnectionString);
        using var browser = new ApiBrowser(factory);
        using var response = await browser.Send(HttpMethod.Post, "/api/auth/login", await browser.Token(),
            new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("body")]
    [InlineData("name")]
    [InlineData("password")]
    [InlineData("content-type")]
    public async Task InputSizesAndContentTypeAreBounded(string condition)
    {
        await using var factory = new AuthApiFactory(database.ConnectionString);
        using var browser = new ApiBrowser(factory);
        HttpContent body = condition == "body" ? new StringContent(new string('x', 4097), Encoding.UTF8, "application/json")
            : condition == "content-type" ? new StringContent("synthetic")
            : JsonContent.Create(new { userName = condition == "name" ? new string('x', 257) : "synthetic", password = new string('x', condition == "password" ? 1025 : 10) });
        using var response = await browser.Send(HttpMethod.Post, "/api/auth/login", await browser.Token(), body);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task LoginLogoutRotateCsrfAndLogoutIsIdempotentWithRefreshedToken()
    {
        await using var factory = new AuthApiFactory(database.ConnectionString);
        var user = await SessionTestAccounts.CreateAsync(factory.Services);
        using var browser = new ApiBrowser(factory);
        var anonymousToken = await browser.Token();
        using var login = await browser.Send(HttpMethod.Post, "/api/auth/login", anonymousToken,
            JsonContent.Create(new { userName = user.UserName, password = SessionTestAccounts.Password }));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var oldTokenLogout = await browser.Send(HttpMethod.Post, "/api/auth/logout", anonymousToken);
        Assert.Equal(HttpStatusCode.BadRequest, oldTokenLogout.StatusCode);
        var authToken = await browser.Token();
        Assert.NotEqual(anonymousToken, authToken);
        using var csrfMissing = await browser.Send(HttpMethod.Post, "/api/auth/logout");
        Assert.Equal(HttpStatusCode.BadRequest, csrfMissing.StatusCode);
        var replay = browser.Cookies.GetCookieHeader(browser.Origin);
        using var logout = await browser.Send(HttpMethod.Post, "/api/auth/logout", authToken);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        using var replayRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/session");
        replayRequest.Headers.Add("Cookie", replay);
        using var replayResponse = await browser.Client.SendAsync(replayRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, replayResponse.StatusCode);
        using var staleLogout = await browser.Send(HttpMethod.Post, "/api/auth/logout", authToken);
        Assert.Equal(HttpStatusCode.BadRequest, staleLogout.StatusCode);
        using var repeated = await browser.Send(HttpMethod.Post, "/api/auth/logout", await browser.Token());
        Assert.Equal(HttpStatusCode.NoContent, repeated.StatusCode);
    }

    [Fact]
    public async Task LogoutAllRequiresCsrfAndRevokesOtherDevices()
    {
        await using var factory = new AuthApiFactory(database.ConnectionString);
        var user = await SessionTestAccounts.CreateAsync(factory.Services);
        using var first = new ApiBrowser(factory);
        using var second = new ApiBrowser(factory);
        using var login1 = await first.Login(user.UserName);
        using var login2 = await second.Login(user.UserName);
        using var invalid = await first.Send(HttpMethod.Post, "/api/auth/logout-all");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var stillValid = await second.Send(HttpMethod.Get, "/api/auth/session");
        Assert.Equal(HttpStatusCode.OK, stillValid.StatusCode);
        using var logout = await first.Send(HttpMethod.Post, "/api/auth/logout-all", await first.Token());
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        using var revoked = await second.Send(HttpMethod.Get, "/api/auth/session");
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
    }

    [Theory]
    [InlineData("tampered")]
    [InlineData("missing-session")]
    [InlineData("wrong-user")]
    [InlineData("missing-claims")]
    public async Task InvalidCookiesCannotImpersonateSessions(string condition)
    {
        await using var factory = new AuthApiFactory(database.ConnectionString);
        var user = await SessionTestAccounts.CreateAsync(factory.Services);
        using var browser = new ApiBrowser(factory);
        using var login = await browser.Login(user.UserName);
        var options = factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get("MegaSession");
        var cookie = browser.Cookies.GetCookies(browser.Origin)["__Host-MegaSession"]!.Value;
        if (condition == "tampered") cookie = "invalid-cookie";
        else
        {
            var ticket = options.TicketDataFormat.Unprotect(cookie)!;
            var identity = (ClaimsIdentity)ticket.Principal.Identity!;
            var claimType = condition == "missing-session" ? "mega:session" : ClaimTypes.NameIdentifier;
            identity.RemoveClaim(identity.FindFirst(claimType));
            if (condition != "missing-claims") identity.AddClaim(new Claim(claimType, Guid.NewGuid().ToString()));
            cookie = options.TicketDataFormat.Protect(ticket);
        }
        browser.Cookies.SetCookies(browser.Origin, "__Host-MegaSession=" + cookie + "; Secure; Path=/");
        using var response = await browser.Send(HttpMethod.Get, "/api/auth/session");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task RateLimitIsThirtyPerMinuteAndForwardedHeadersCannotBypassIt()
    {
        await using var factory = new AuthApiFactory(database.ConnectionString);
        using var browser = new ApiBrowser(factory);
        for (var i = 0; i < 31; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login");
            request.Headers.Add("X-Forwarded-For", "192.0.2." + i);
            using var response = await browser.Client.SendAsync(request);
            Assert.Equal(i == 30 ? HttpStatusCode.TooManyRequests : HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
        }
    }

    [Fact]
    public async Task DatabaseFailureReturnsGenericErrorAndNeverAuthenticates()
    {
        await using var working = new AuthApiFactory(database.ConnectionString);
        var user = await SessionTestAccounts.CreateAsync(working.Services);
        using var browser = new ApiBrowser(working);
        using var login = await browser.Login(user.UserName);
        var cookie = browser.Cookies.GetCookies(browser.Origin)["__Host-MegaSession"]!.Value;
        var ticket = working.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get("MegaSession").TicketDataFormat.Unprotect(cookie)!;
        await using var broken = new AuthApiFactory("Host=127.0.0.1;Port=1;Database=synthetic_tests;Username=synthetic;Timeout=1;Pooling=false");
        using var failing = new ApiBrowser(broken);
        var protectedCookie = broken.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get("MegaSession").TicketDataFormat.Protect(ticket);
        failing.Cookies.SetCookies(failing.Origin, "__Host-MegaSession=" + protectedCookie + "; Secure; Path=/");
        using var response = await failing.Send(HttpMethod.Get, "/api/auth/session");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Npgsql", body, StringComparison.Ordinal);
        Assert.DoesNotContain("synthetic_tests", body, StringComparison.Ordinal);
        using var health = await failing.Send(HttpMethod.Get, "/api/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
    }

    [Fact]
    public async Task HttpAuthenticationIsRejectedWhileHealthRemainsAvailable()
    {
        await using var factory = new AuthApiFactory(database.ConnectionString);
        using var browser = new ApiBrowser(factory, "http://localhost");
        using var token = await browser.Send(HttpMethod.Get, "/api/auth/antiforgery");
        Assert.Equal(HttpStatusCode.BadRequest, token.StatusCode);
        using var health = await browser.Send(HttpMethod.Get, "/api/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
    }
}

internal sealed class ApiBrowser : IDisposable
{
    internal Uri Origin { get; }
    internal HttpClient Client { get; }
    internal CookieContainer Cookies { get; } = new();
    internal ApiBrowser(WebApplicationFactory<Program> factory, string origin = "https://localhost")
    {
        Origin = new Uri(origin);
        var configured = factory.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()
            .GetConnectionString("PostgreSql");
        if (!string.IsNullOrEmpty(configured))
            Assert.NotEqual("mega_tests", new Npgsql.NpgsqlConnectionStringBuilder(configured).Username);
        Client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = Origin, HandleCookies = false, AllowAutoRedirect = false });
    }
    internal async Task<HttpResponseMessage> Send(HttpMethod method, string path, string? token = null, HttpContent? content = null)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        var cookies = Cookies.GetCookieHeader(Origin);
        if (cookies.Length != 0) request.Headers.Add("Cookie", cookies);
        if (token is not null) request.Headers.Add("X-CSRF-TOKEN", token);
        var response = await Client.SendAsync(request);
        if (response.Headers.TryGetValues("Set-Cookie", out var values))
            foreach (var value in values) Cookies.SetCookies(Origin, value);
        if (path.StartsWith("/api/auth", StringComparison.Ordinal))
            Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
        return response;
    }
    internal async Task<string> Token()
    {
        using var response = await Send(HttpMethod.Get, "/api/auth/antiforgery");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("requestToken").GetString()!;
    }
    internal async Task<HttpResponseMessage> Login(string userName, string password = SessionTestAccounts.Password) =>
        await Send(HttpMethod.Post, "/api/auth/login", await Token(), JsonContent.Create(new { userName, password }));
    public void Dispose() => Client.Dispose();
}
