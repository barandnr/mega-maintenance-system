using System.Security.Cryptography;
using System.Text;
using MegaMaintenance.Domain.Assets;
using static MegaMaintenance.IntegrationTests.CreateAndInstallPhysicalAssetRaceTestSupport;
using static MegaMaintenance.IntegrationTests.EquipmentRegistrationIdempotencyTestSupport;

namespace MegaMaintenance.IntegrationTests;

public sealed partial class EquipmentRegistrationIdempotencyTests
{
    [Fact]
    public async Task CrossScopeRejectionDoesNotDiscloseARevokedScope()
    {
        await using var fixture = await CreateAsync(database, withAdditionalAuthority: true);
        var pilot = fixture.Pilot;
        var authority = fixture.AdditionalAuthority;
        var ct = CancellationToken.None;
        var scopeA = new AuthorityGrantPair(pilot.TerminalGrantId, pilot.PermissionId);
        var scopeB = await authority.AddAsync(pilot.TargetActor, pilot.OtherTerminalId, pilot.OtherLocationId, ct);
        await authority.AssertCommittedAsync(scopeA, pilot.TargetActor.AccountId, pilot.TerminalId, pilot.LocationId, ct: ct);
        await authority.AssertCommittedAsync(scopeB, pilot.TargetActor.AccountId, pilot.OtherTerminalId, pilot.OtherLocationId, ct: ct);

        var key = fixture.NewKey();
        var unknownScopeAKey = fixture.NewKey();
        var ledgerCalls = 0;
        var original = AssertCommand(await fixture.ExecuteAsync(key, ct: ct, beforeLedgerAccess: () => ledgerCalls++),
            IdempotentEquipmentOutcome.Created);
        Assert.Equal(3, ledgerCalls); // Reservation, completion, then independent lookup.
        Assert.NotNull(await fixture.ConfirmAsync(original, ct));
        ledgerCalls = 0;
        var replay = AssertCommand(await fixture.ExecuteAsync(key, ct: ct, beforeLedgerAccess: () => ledgerCalls++),
            IdempotentEquipmentOutcome.Replayed);
        Assert.Equal(3, ledgerCalls); // Reservation attempt, new READ COMMITTED statement, then independent lookup.
        Assert.Equal(original, replay);
        var changed = CreateAndInstallPhysicalAssetTestSupport.DirectRegistration with { Model = "Changed Model" };
        var conflict = await fixture.ExecuteAsync(key, changed, ct: ct);
        Assert.Equal(IdempotentEquipmentOutcome.Conflict, conflict.Outcome);
        Assert.Null(conflict.Command);

        // Both scopes are live. Neither a committed nor an unknown A-bound key may access the ledger through B.
        await AssertDeniedBeforeLedgerAsync(fixture, key, pilot.OtherTerminalId, pilot.OtherLocationId, ct);
        await AssertDeniedBeforeLedgerAsync(fixture, unknownScopeAKey, pilot.OtherTerminalId, pilot.OtherLocationId, ct);

        await authority.RevokeAsync(scopeA, ct);
        await authority.AssertCommittedAsync(scopeA, pilot.TargetActor.AccountId, pilot.TerminalId, pilot.LocationId, revoked: true, ct: ct);
        await using var observer = await pilot.OpenObserverAsync();
        Assert.False(await ReadAsync<bool>(observer, "SELECT maintenance.authority_permission_live($1)", ct, pilot.PermissionId));
        Assert.True(await ReadAsync<bool>(observer, "SELECT maintenance.authority_permission_live($1)", ct, scopeB.PermissionId));

        await AssertDeniedBeforeLedgerAsync(fixture, key, pilot.OtherTerminalId, pilot.OtherLocationId, ct);
        await AssertDeniedBeforeLedgerAsync(fixture, unknownScopeAKey, pilot.OtherTerminalId, pilot.OtherLocationId, ct);
        foreach (var scopeAKey in new[] { key, unknownScopeAKey })
        {
            var denied = await fixture.ExecuteAsync(scopeAKey, ct: ct);
            Assert.Equal(new IdempotentEquipmentResult(IdempotentEquipmentOutcome.Denied), denied);
        }
        await AssertCommittedCountsAsync(pilot, 1, ct);

        // A new scope binding yields a new full key and digest even when the random nonce is identical.
        var scopeBKey = fixture.NewKey(pilot.OtherTerminalId, pilot.OtherLocationId, nonce: key[^64..]);
        var second = AssertCommand(await fixture.ExecuteAsync(scopeBKey, terminalId: pilot.OtherTerminalId, locationId: pilot.OtherLocationId, ct: ct),
            IdempotentEquipmentOutcome.Created);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))), original.Identity.KeyDigest);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scopeBKey))), second.Identity.KeyDigest);
        Assert.NotEqual(original.Identity.KeyDigest, second.Identity.KeyDigest);
        Assert.NotNull(await fixture.ConfirmAsync(original, ct));
        Assert.NotNull(await fixture.ConfirmAsync(second, ct));
        await AssertCommittedCountsAsync(pilot, 2, ct);
        output.WriteLine("Known and unknown cross-scope keys returned identical Denied results before ledger access, both before and after scope A revocation.");
    }

    [Fact]
    public async Task MalformedKeysAndMismatchedOperationOrTerminalCannotAccessTheLedger()
    {
        await using var fixture = await CreateAsync(database);
        var pilot = fixture.Pilot;
        var ct = CancellationToken.None;
        var key = fixture.NewKey();
        var original = AssertCommand(await fixture.ExecuteAsync(key, ct: ct), IdempotentEquipmentOutcome.Created);
        var wrongOperation = EquipmentRegistrationCommandKey.Create(new("personnel.asset.read"), pilot.TerminalId, pilot.LocationId);
        await AssertDeniedBeforeLedgerAsync(fixture, wrongOperation, pilot.TerminalId, pilot.LocationId, ct);
        await AssertDeniedBeforeLedgerAsync(fixture, key, pilot.OtherTerminalId, pilot.LocationId, ct);

        var malformed = new[]
        {
            null, string.Empty, key[^64..], "v2" + key[2..], key[..^1], key + "0", key[..^1] + "a", key[..^1] + "Z",
            key.Replace(pilot.TerminalId.ToString("N"), pilot.TerminalId.ToString("D"), StringComparison.Ordinal)
        };
        foreach (var invalid in malformed)
            await AssertDeniedBeforeLedgerAsync(fixture, invalid, pilot.TerminalId, pilot.LocationId, ct);

        Assert.NotNull(await fixture.ConfirmAsync(original, ct));
        await AssertCommittedCountsAsync(pilot, 1, ct);
    }

    [Fact]
    public async Task InvalidDomainPayloadRollsBackTheReservationBeforeAnyEquipmentCommits()
    {
        await using var fixture = await CreateAsync(database);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var ct = deadline.Token;
        var key = fixture.NewKey();
        RaceTransaction? writer = null;
        var invalid = CreateAndInstallPhysicalAssetTestSupport.DirectRegistration with { SerialNumberPresence = (SerialNumberPresence)3 };
        var error = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => fixture.ExecuteAsync(key, invalid,
            afterReservation: (transaction, _) => { writer = transaction; return Task.CompletedTask; }, ct: ct));
        Assert.Equal("serialNumberPresence", error.ParamName);
        await AssertAbortedAsync(fixture.Pilot, Assert.IsType<RaceTransaction>(writer), ct);
        await AssertCommittedCountsAsync(fixture.Pilot, 0, ct);

        AssertCommand(await fixture.ExecuteAsync(key, ct: ct), IdempotentEquipmentOutcome.Created);
        await AssertCommittedCountsAsync(fixture.Pilot, 1, ct);
    }

    private static async Task AssertDeniedBeforeLedgerAsync(EquipmentRegistrationIdempotencyTestSupport fixture, string? key,
        Guid terminalId, Guid locationId, CancellationToken ct)
    {
        var ledgerCalls = 0;
        var denied = await fixture.ExecuteAsync(key, terminalId: terminalId, locationId: locationId, ct: ct,
            beforeLedgerAccess: () => ledgerCalls++);
        Assert.Equal(new IdempotentEquipmentResult(IdempotentEquipmentOutcome.Denied), denied);
        Assert.Equal(0, ledgerCalls);
    }
}
