using MegaMaintenance.Application.Identity;
using MegaMaintenance.Application.Records;

namespace MegaMaintenance.Api.Authentication;

internal sealed class SessionRecordActorContext(IHttpContextAccessor accessor) : IRecordActorContext
{
    public RecordActorSession? Current => GetCurrent(accessor.HttpContext);

    internal static RecordActorSession? GetCurrent(HttpContext? http)
    {
        if (http is null || !http.Request.IsHttps || http.User.Identity?.IsAuthenticated != true
            || http.User.Identity.AuthenticationType != SessionCookieEvents.Scheme
            || http.Items[SessionCookieEvents.UserItem] is not SessionUser user
            || !SessionCookieEvents.TryIds(http.User, out var accountId, out var sessionId)
            || user.Id != accountId || accountId == Guid.Empty || sessionId == Guid.Empty)
            return null;
        return new RecordActorSession(accountId, sessionId);
    }
}
