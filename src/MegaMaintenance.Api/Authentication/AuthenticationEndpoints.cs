using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using MegaMaintenance.Application.Identity;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;

namespace MegaMaintenance.Api.Authentication;

internal static class AuthenticationEndpoints
{
    private static readonly JsonSerializerOptions LoginJson = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal static void MapAuthenticationEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/auth");
        group.AddEndpointFilter(async (invocation, next) =>
        {
            var context = invocation.HttpContext;
            if (!context.Request.IsHttps) return Results.BadRequest();
            if (HttpMethods.IsPost(context.Request.Method))
            {
                try
                {
                    await context.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context);
                }
                catch (AntiforgeryValidationException) { return Results.BadRequest(); }
            }
            return await next(invocation);
        });
        group.MapGet("/antiforgery", (HttpContext context, IAntiforgery antiforgery) =>
            Results.Ok(new { requestToken = antiforgery.GetAndStoreTokens(context).RequestToken })).AllowAnonymous();
        group.MapPost("/login", LoginAsync).AllowAnonymous().RequireRateLimiting("login");
        group.MapGet("/session", (HttpContext context) => Results.Ok((SessionUser)context.Items[SessionCookieEvents.UserItem]!))
            .RequireAuthorization("SessionOnly");
        group.MapPost("/logout", (HttpContext context, IAuthenticationSessions sessions) => LogoutAsync(context, sessions, false))
            .AllowAnonymous();
        group.MapPost("/logout-all", (HttpContext context, IAuthenticationSessions sessions) => LogoutAsync(context, sessions, true))
            .RequireAuthorization("SessionOnly");
    }

    private static async Task<IResult> LoginAsync(HttpContext context, IAuthenticationSessions sessions)
    {
        // Bound chunked bodies as well as Content-Length before JSON or expensive hash processing.
        if (!context.Request.HasJsonContentType() || context.Request.ContentLength > 4096) return Results.BadRequest();
        var buffer = new byte[4097];
        var length = await context.Request.Body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false,
            context.RequestAborted);
        if (length > 4096) return Results.BadRequest();
        LoginRequest? request;
        try { request = JsonSerializer.Deserialize<LoginRequest>(buffer.AsSpan(0, length), LoginJson); }
        catch (JsonException) { return Results.BadRequest(); }
        if (request is null || string.IsNullOrWhiteSpace(request.UserName) || request.UserName.Length > 256
            || string.IsNullOrEmpty(request.Password) || request.Password.Length > 1024) return Results.BadRequest();
        var grant = await sessions.LoginAsync(request.UserName, request.Password, context.RequestAborted);
        if (grant is null) return Results.Unauthorized();
        var identity = new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, grant.User.Id.ToString()),
            new Claim(SessionCookieEvents.SessionClaim, grant.SessionId.ToString())
        ], SessionCookieEvents.Scheme);
        var principal = new ClaimsPrincipal(identity);
        await context.SignInAsync(SessionCookieEvents.Scheme, principal, new AuthenticationProperties
        {
            IsPersistent = false,
            AllowRefresh = false,
            ExpiresUtc = grant.AbsoluteExpiresAtUtc
        });
        context.User = principal;
        RotateAntiforgeryCookie(context);
        return Results.Ok(grant.User);
    }

    private static async Task<IResult> LogoutAsync(HttpContext context, IAuthenticationSessions sessions, bool allSessions)
    {
        if (SessionCookieEvents.TryIds(context.User, out var userId, out var sessionId))
            await sessions.RevokeAsync(userId, sessionId, allSessions, context.RequestAborted);
        await context.SignOutAsync(SessionCookieEvents.Scheme);
        context.User = new ClaimsPrincipal(new ClaimsIdentity());
        RotateAntiforgeryCookie(context);
        return Results.NoContent();
    }

    private static void RotateAntiforgeryCookie(HttpContext context) => context.Response.Cookies.Delete(
        "__Host-MegaAntiforgery", new CookieOptions { Secure = true, HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/" });

    private sealed record LoginRequest(string UserName, string Password);
}
