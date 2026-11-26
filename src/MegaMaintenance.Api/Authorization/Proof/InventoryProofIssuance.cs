using System.Collections.Immutable;
using System.Security.Cryptography;
using MegaMaintenance.Api.Authentication;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Application.Authorization.Proof;

namespace MegaMaintenance.Api.Authorization.Proof;

// In-process issuance state. The challenge fields become transaction evidence only in a later integration.
internal sealed class InventoryProofIssuance
{
    private static readonly TimeSpan MaximumBudget = TimeSpan.FromMicroseconds(InventoryProofEnvelopeCodec.LifetimeMicroseconds);
    private readonly SessionCookieEvents.TrustedA2Actor actor;
    private readonly InventoryProofRequest request;
    private readonly InventoryProofOperation operation;
    private readonly InventoryReadKind kind;
    private readonly InventoryProofScope scope;
    private readonly TimeProvider clock;
    private readonly TimeSpan budget;
    private readonly long started;
    private readonly CancellationToken requestAborted;
    private int spent;

    private InventoryProofIssuance(SessionCookieEvents.TrustedA2Actor actor, InventoryProofRequest request,
        InventoryProofOperation operation, InventoryReadKind kind, InventoryProofScope scope, TimeProvider clock,
        TimeSpan budget, CancellationToken requestAborted)
    {
        this.actor = actor;
        this.request = request;
        this.operation = operation;
        this.kind = kind;
        this.scope = scope;
        this.clock = clock;
        this.budget = budget;
        this.requestAborted = requestAborted;
        started = clock.GetTimestamp();
    }

    internal static InventoryProofIssuance? TryBegin(HttpContext? http, InventoryProofOperation operation,
        InventoryReadKind kind, InventoryProofScope scope, InventoryProofRequest request, TimeProvider clock, TimeSpan? budget = null)
    {
        if (http is null)
            return null;
        var actor = SessionCookieEvents.GetTrustedActor(http);
        if (actor is null || !actor.TryReserveIssuance())
            return null;

        var effectiveBudget = budget ?? MaximumBudget;
        var requestAborted = http.RequestAborted;
        if (effectiveBudget <= TimeSpan.Zero || effectiveBudget > MaximumBudget || requestAborted.IsCancellationRequested)
            return null;

        return new(actor, request, operation, kind, scope, clock, effectiveBudget, requestAborted);
    }

    internal UnsignedInventoryProof? TryEncode(HttpContext? http, InventoryProofRequest submittedRequest,
        InventoryProofDomain domain, InventoryProofChallenge challenge, CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref spent, 1) != 0 || !ReferenceEquals(request, submittedRequest)
            || !IsLive(http, cancellationToken))
            return null;

        try
        {
            var payload = InventoryProofPayloadCodec.Encode(request, operation, kind, scope);
            var fields = new InventoryProofEnvelope(domain, challenge, actor.AccountId, actor.SessionId,
                actor.Profile, operation, kind, scope, [.. SHA256.HashData(payload)]);
            var body = InventoryProofEnvelopeCodec.EncodeBody(fields);
            return IsLive(http, cancellationToken) ? new([.. body], [.. payload]) : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private bool IsLive(HttpContext? http, CancellationToken cancellationToken)
    {
        if (http is null || cancellationToken.IsCancellationRequested || requestAborted.IsCancellationRequested || http.RequestAborted.IsCancellationRequested
            || !ReferenceEquals(actor, SessionCookieEvents.GetTrustedActor(http)))
            return false;

        var elapsed = clock.GetElapsedTime(started);
        return elapsed >= TimeSpan.Zero && elapsed < budget;
    }
}

internal sealed record UnsignedInventoryProof(ImmutableArray<byte> Body, ImmutableArray<byte> Payload);
