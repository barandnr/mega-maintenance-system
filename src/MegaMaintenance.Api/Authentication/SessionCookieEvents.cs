using System.Security.Claims;
using MegaMaintenance.Application.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace MegaMaintenance.Api.Authentication;

internal sealed class SessionCookieEvents(IAuthenticationSessions sessions) : CookieAuthenticationEvents
{
    internal const string Scheme = "MegaSession";
    internal const string SessionClaim = "mega:session";
    internal const string UserItem = "MegaSessionUser";

    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        // Health checks remain independent of the database and never renew idle expiry.
        if (context.Request.Path.StartsWithSegments("/api/health"))
        {
            context.RejectPrincipal();
            return;
        }
        if (!context.Request.IsHttps || !TryIds(context.Principal, out var userId, out var sessionId))
        {
            context.RejectPrincipal();
            return;
        }
        var user = await sessions.ValidateAsync(userId, sessionId, false, context.HttpContext.RequestAborted);
        if (user is null) context.RejectPrincipal();
        else context.HttpContext.Items[UserItem] = user;
        // No periodic Identity validator or principal factory can replace this every-request chain.
    }

    internal static bool TryIds(ClaimsPrincipal? principal, out Guid userId, out Guid sessionId)
    {
        userId = default;
        sessionId = default;
        return Guid.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), out userId)
            && Guid.TryParse(principal?.FindFirstValue(SessionClaim), out sessionId);
    }

    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }
}
