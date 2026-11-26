using System.Runtime.CompilerServices;
using MegaMaintenance.Application.Authorization.Proof;
using MegaMaintenance.Application.Identity;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http.Features;

namespace MegaMaintenance.Api.Authentication;

internal sealed partial class SessionCookieEvents
{
    // Discovery of the Items key must not grant the capability to mint an actor.
    private static readonly object ActorItem = new();
    private static readonly object ActorIssuer = new();
    private static readonly ConditionalWeakTable<HttpContext, Lock> ActorLocks = new();
    // Preserve the issuance slot even if server code clears the Items dictionary.
    private sealed record ActorSlot(TrustedA2Actor Actor);

    private static void RecordValidatedSession(CookieValidatePrincipalContext context, SessionUser user, Guid accountId, Guid sessionId)
    {
        var http = context.HttpContext;
        lock (ActorLocks.GetValue(http, static _ => new Lock()))
        {
            http.Items[UserItem] = user;
            var previous = GetRequestActor(http);
            if (context.Scheme.Name != Scheme
                || context.Principal?.Identity is not { IsAuthenticated: true, AuthenticationType: Scheme }
                || user.Id != accountId || accountId == Guid.Empty || sessionId == Guid.Empty
                || http.Features.Get<IItemsFeature>() is not { } itemsFeature)
            {
                previous?.Invalidate();
                return;
            }
            if (previous is not null)
            {
                if (previous.AccountId != accountId || previous.SessionId != sessionId || !previous.HasCurrentMarker())
                    previous.Invalidate();
                return;
            }

            var actor = new TrustedA2Actor(ActorIssuer, http, itemsFeature, accountId, sessionId);
            itemsFeature.Items[ActorItem] = actor;
            http.Features.Set(new ActorSlot(actor));
        }
    }

    private static void InvalidateTrustedActor(HttpContext http)
    {
        lock (ActorLocks.GetValue(http, static _ => new Lock()))
            GetRequestActor(http)?.Invalidate();
    }

    internal static TrustedA2Actor? GetTrustedActor(HttpContext? http)
    {
        var actor = GetRequestActor(http);
        return actor?.IsCurrent() == true ? actor : null;
    }

    private static TrustedA2Actor? GetRequestActor(HttpContext? http)
    {
        if (http is null || http.Features.Get<ActorSlot>()?.Actor is not { } actor || !actor.IsBoundTo(http))
            return null;
        return actor;
    }

    internal sealed class TrustedA2Actor
    {
        private const int Available = 0;
        private const int Reserved = 1;
        private const int Invalidated = 2;
        private readonly HttpContext _http;
        private readonly IFeatureCollection _features;
        private readonly IItemsFeature _itemsFeature;
        private int _state;

        internal TrustedA2Actor(object issuer, HttpContext http, IItemsFeature itemsFeature, Guid accountId, Guid sessionId)
        {
            if (!ReferenceEquals(issuer, ActorIssuer))
                throw new ArgumentException("Trusted A2 actors require cookie validation evidence.", nameof(issuer));
            _http = http;
            _features = http.Features;
            _itemsFeature = itemsFeature;
            AccountId = accountId;
            SessionId = sessionId;
        }

        internal Guid AccountId { get; }
        internal Guid SessionId { get; }
        internal A2ValidationProfile Profile { get; } = A2ValidationProfile.HttpsMegaSession;
        internal string AuthenticationScheme { get; } = Scheme;
        internal string ValidationSource { get; } = nameof(SessionCookieEvents) + "." + nameof(ValidatePrincipal);

        internal bool IsCurrent() =>
            Volatile.Read(ref _state) != Invalidated
            && ReferenceEquals(GetRequestActor(_http), this)
            && HasCurrentMarker()
            && SessionRecordActorContext.GetCurrent(_http) is { } current
            && current.AccountId == AccountId && current.SessionId == SessionId;

        internal bool TryReserveIssuance() =>
            IsCurrent() && Interlocked.CompareExchange(ref _state, Reserved, Available) == Available;

        internal bool IsBoundTo(HttpContext http) => ReferenceEquals(_http, http) && ReferenceEquals(_features, http.Features);

        internal bool HasCurrentMarker() =>
            ReferenceEquals(_http.Features.Get<IItemsFeature>(), _itemsFeature)
            && _itemsFeature.Items.TryGetValue(ActorItem, out var item) && ReferenceEquals(item, this);

        internal void Invalidate() => Interlocked.Exchange(ref _state, Invalidated);
    }
}
