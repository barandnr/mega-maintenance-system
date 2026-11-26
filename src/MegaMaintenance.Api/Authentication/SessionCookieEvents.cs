using System.Security.Claims;
using MegaMaintenance.Application.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace MegaMaintenance.Api.Authentication;

internal sealed partial class SessionCookieEvents(IAuthenticationSessions sessions) : CookieAuthenticationEvents
{
    internal const string Scheme = "MegaSession";
    internal const string SessionClaim = "mega:session";
    internal const string UserItem = "MegaSessionUser";

    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var http = context.HttpContext;
        var validationCompleted = false;
        try
        {
            // Health checks remain independent of the database and never renew idle expiry.
            if (context.Request.Path.StartsWithSegments("/api/health")
                || !context.Request.IsHttps || !TryIds(context.Principal, out var userId, out var sessionId))
            {
                context.RejectPrincipal();
                return;
            }
            // No periodic Identity validator or principal factory can replace this every-request chain.
            var user = await sessions.ValidateAsync(userId, sessionId, false, http.RequestAborted);
            if (user is null)
            {
                context.RejectPrincipal();
                return;
            }
            RecordValidatedSession(context, user, userId, sessionId);
            validationCompleted = true;
        }
        finally
        {
            if (!validationCompleted)
                InvalidateTrustedActor(http);
        }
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
