using System.Security.Cryptography;
using MegaMaintenance.Api.Authentication;
using MegaMaintenance.Api.Authorization.Proof;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Application.Authorization.Proof;
using Microsoft.AspNetCore.Http;

namespace MegaMaintenance.UnitTests;

public sealed class InventoryProofIssuanceTests
{
    private static readonly InventoryProofOperation Operation = InventoryProofOperation.Read(InventoryProofOperationCode.PersonnelCurrent);
    private static readonly InventoryProofScope Scope = new(new Guid("01234567-89ab-cdef-0123-456789abcdef"));
    private static readonly InventoryProofDomain Domain = new(
        new("10000000-0000-4000-8000-000000000001"), new("20000000-0000-4000-8000-000000000002"),
        new("30000000-0000-4000-8000-000000000003"), new("40000000-0000-4000-8000-000000000004"));
    private static readonly InventoryProofChallenge Challenge = new(3072, 9384, 15,
        DateTimeOffset.UnixEpoch.AddDays(1), DateTimeOffset.UnixEpoch.AddDays(1).AddSeconds(5));

    [Fact]
    public void UnvalidatedHttpContextCannotStartIssuance()
    {
        Assert.Null(Begin(null, new(new()), new Clock()));
        Assert.Null(Begin(new DefaultHttpContext(), new(new()), new Clock()));
    }

    [Fact]
    public async Task ARequestCanIssueOnlyItsUnsignedCanonicalPayloadAndBody()
    {
        var http = await TrustedA2ActorTests.CreateValidatedRequestAsync();
        var request = new InventoryProofRequest(new(Search: "synthetic"));
        var actor = Assert.IsType<SessionCookieEvents.TrustedA2Actor>(SessionCookieEvents.GetTrustedActor(http));
        var issuance = Assert.IsType<InventoryProofIssuance>(Begin(http, request, new Clock()));
        var unsigned = Assert.IsType<UnsignedInventoryProof>(issuance.TryEncode(http, request, Domain, Challenge));
        Assert.Equal(235, unsigned.Body.Length);
        Assert.Equal(request, InventoryProofPayloadCodec.Decode(unsigned.Payload.AsSpan(), Operation, InventoryReadKind.List, Scope));
        Assert.Equal(SHA256.HashData(unsigned.Payload.AsSpan()), unsigned.Body.AsSpan().Slice(187, 32).ToArray());
        Assert.Equal(actor.AccountId, new Guid(unsigned.Body.AsSpan().Slice(94, 16), bigEndian: true));
        Assert.Equal(actor.SessionId, new Guid(unsigned.Body.AsSpan().Slice(110, 16), bigEndian: true));
        Assert.Null(issuance.TryEncode(http, request, Domain, Challenge));
        Assert.Null(Begin(http, request, new Clock()));
    }

    [Fact]
    public async Task ConcurrentAttemptsAndConcurrentEncodesEachHaveOneWinner()
    {
        var http = await TrustedA2ActorTests.CreateValidatedRequestAsync();
        var request = new InventoryProofRequest(new());
        var clock = new Clock();
        var attempts = await Race(() => Begin(http, request, clock));
        var issuance = Assert.Single(attempts.OfType<InventoryProofIssuance>());

        var results = await Race(() => issuance.TryEncode(http, request, Domain, Challenge));

        Assert.Single(results.OfType<UnsignedInventoryProof>());
        Assert.Null(Begin(http, request, clock));
    }

    [Theory]
    [InlineData("request")]
    [InlineData("context")]
    [InlineData("lost-proof")]
    public async Task RequestAndActorCannotBePairedAgainAfterABindingFailure(string mismatch)
    {
        var http = await TrustedA2ActorTests.CreateValidatedRequestAsync();
        var request = new InventoryProofRequest(new());
        var issuance = Assert.IsType<InventoryProofIssuance>(Begin(http, request, new Clock()));

        var submittedRequest = mismatch == "request" ? request with { } : request;
        var submittedContext = mismatch == "context" ? await TrustedA2ActorTests.CreateValidatedRequestAsync() : http;
        if (mismatch == "lost-proof")
            http.Items.Clear();
        Assert.Null(issuance.TryEncode(submittedContext, submittedRequest, Domain, Challenge));
        Assert.Null(issuance.TryEncode(http, request, Domain, Challenge));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InvalidEncodingConsumesTheSlot(bool badRequest)
    {
        var http = await TrustedA2ActorTests.CreateValidatedRequestAsync();
        var request = new InventoryProofRequest(new(), PageSize: badRequest ? 0 : 100);
        var issuance = Assert.IsType<InventoryProofIssuance>(Begin(http, request, new Clock()));
        var domain = badRequest ? Domain : Domain with { Audience = Guid.Empty };
        Assert.Null(issuance.TryEncode(http, request, domain, Challenge));
        Assert.Null(issuance.TryEncode(http, request, Domain, Challenge));
        Assert.Null(Begin(http, new(new()), new Clock()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationPermanentlyClosesTheRequestAttempt(bool requestCancellation)
    {
        var http = await TrustedA2ActorTests.CreateValidatedRequestAsync();
        var request = new InventoryProofRequest(new());
        using var cancellation = new CancellationTokenSource();
        if (requestCancellation)
            http.RequestAborted = cancellation.Token;
        var issuance = Assert.IsType<InventoryProofIssuance>(Begin(http, request, new Clock()));

        await cancellation.CancelAsync();
        Assert.Null(issuance.TryEncode(http, request, Domain, Challenge, requestCancellation ? default : cancellation.Token));

        http.RequestAborted = default;
        Assert.Null(issuance.TryEncode(http, request, Domain, Challenge));
        Assert.Null(Begin(http, request, new Clock()));
    }

    [Fact]
    public async Task ReplacingTheRequestCancellationTokenCannotRecoverACancelledAttempt()
    {
        var http = await TrustedA2ActorTests.CreateValidatedRequestAsync();
        var request = new InventoryProofRequest(new());
        using var cancellation = new CancellationTokenSource();
        http.RequestAborted = cancellation.Token;
        var issuance = Assert.IsType<InventoryProofIssuance>(Begin(http, request, new Clock()));

        await cancellation.CancelAsync();
        http.RequestAborted = default;

        Assert.Null(issuance.TryEncode(http, request, Domain, Challenge));
        Assert.Null(Begin(http, request, new Clock()));
    }

    [Theory]
    [InlineData(4999, true)]
    [InlineData(5000, false)]
    [InlineData(5001, false)]
    [InlineData(-1, false)]
    public async Task DeadlineUsesMonotonicTimeAndCannotBeRewound(int elapsedMilliseconds, bool expected)
    {
        var http = await TrustedA2ActorTests.CreateValidatedRequestAsync();
        var request = new InventoryProofRequest(new());
        var clock = new Clock();
        var issuance = Assert.IsType<InventoryProofIssuance>(Begin(http, request, clock));
        clock.Advance(TimeSpan.FromMilliseconds(elapsedMilliseconds));

        Assert.Equal(expected, issuance.TryEncode(http, request, Domain, Challenge) is not null);

        clock.Advance(TimeSpan.FromMilliseconds(-elapsedMilliseconds));
        Assert.Null(issuance.TryEncode(http, request, Domain, Challenge));
    }

    [Fact]
    public async Task ConfiguredBudgetMayShortenTheAttemptWithoutExtendingTheV1Maximum()
    {
        var request = new InventoryProofRequest(new());
        var clock = new Clock();
        var http = await TrustedA2ActorTests.CreateValidatedRequestAsync();
        var issuance = Assert.IsType<InventoryProofIssuance>(Begin(http, request, clock, TimeSpan.FromSeconds(2)));
        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Null(issuance.TryEncode(http, request, Domain, Challenge));

        var second = await TrustedA2ActorTests.CreateValidatedRequestAsync();
        Assert.Null(Begin(second, request, clock, TimeSpan.FromSeconds(5).Add(TimeSpan.FromTicks(1))));
        Assert.Null(Begin(second, request, clock));
    }

    private static InventoryProofIssuance? Begin(HttpContext? http, InventoryProofRequest request, Clock clock, TimeSpan? budget = null) =>
        InventoryProofIssuance.TryBegin(http, Operation, InventoryReadKind.List, Scope, request, clock, budget);

    private static async Task<T[]> Race<T>(Func<T> action)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var contenders = Enumerable.Range(0, 8).Select(async _ =>
        {
            await gate.Task;
            return action();
        }).ToArray();
        gate.SetResult();
        return await Task.WhenAll(contenders);
    }

    private sealed class Clock : TimeProvider
    {
        private long stamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref stamp);
        internal void Advance(TimeSpan elapsed) => Interlocked.Add(ref stamp, elapsed.Ticks);
    }
}
