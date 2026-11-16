using System.Security.Claims;
using MegaMaintenance.Api.Authentication;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Application.Identity;
using MegaMaintenance.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authorization;

namespace MegaMaintenance.Api.Authorization;

public sealed record BusinessOperationMetadata(OperationKey Operation, string ResourceRouteParameter = "resourceId");
public sealed class BusinessAccessRequirement : IAuthorizationRequirement;

public static class BusinessAccessAuthorization
{
    public const string PolicyName = "BusinessAccess";

    internal static void AddBusinessAccessAuthorization(this IServiceCollection services)
    {
        services.AddClosedOperationAuthorization();
        services.AddScoped<IAuthorizationHandler, BusinessAccessHandler>();
        services.AddAuthorization(options => options.AddPolicy(PolicyName, policy => policy
            .AddAuthenticationSchemes(SessionCookieEvents.Scheme).RequireAuthenticatedUser()
            .AddRequirements(new BusinessAccessRequirement())));
    }
}

internal sealed class BusinessAccessHandler(IOperationAuthorizer authorizer, IAccountStorage accounts)
    : AuthorizationHandler<BusinessAccessRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, BusinessAccessRequirement requirement)
    {
        // Fail explicitly: another handler's role/claim-only Succeed must not override this decision.
        if (context.Resource is not HttpContext http || !http.Request.IsHttps
            || context.User.Identity?.IsAuthenticated != true
            || context.User.Identity.AuthenticationType != SessionCookieEvents.Scheme
            || http.Items[SessionCookieEvents.UserItem] is not SessionUser sessionUser
            || !Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) || userId != sessionUser.Id)
        {
            context.Fail();
            return;
        }
        var metadata = http.GetEndpoint()?.Metadata.GetOrderedMetadata<BusinessOperationMetadata>();
        if (metadata is null || metadata.Count != 1 || !metadata[0].Operation.IsValid
            || string.IsNullOrWhiteSpace(metadata[0].ResourceRouteParameter)
            || !Guid.TryParse(http.Request.RouteValues[metadata[0].ResourceRouteParameter]?.ToString(), out var resourceId)
            || resourceId == Guid.Empty)
        {
            context.Fail();
            return;
        }
        try
        {
            // SessionUser's public ID/name response and cookie remain unchanged. AccountKind comes from the server.
            var account = await accounts.FindAsync(userId, http.RequestAborted);
            if (account is null || account.Id != userId)
            {
                context.Fail();
                return;
            }
            var request = new AuthorizationRequest(new AccountSecurityContext(account.Id, account.AccountKind, account.IsActive, true),
                metadata[0].Operation, resourceId);
            var decision = await authorizer.AuthorizeAsync(request, http.RequestAborted);
            if (decision?.IsAllowed == true) context.Succeed(requirement);
            else context.Fail();
        }
        catch (Exception) when (!http.RequestAborted.IsCancellationRequested)
        {
            context.Fail();
        }
    }
}
