using System.Security.Cryptography;
using System.Text;
using MegaMaintenance.Application.Records;
using Npgsql;
using static MegaMaintenance.IntegrationTests.CreateAndInstallPhysicalAssetRaceTestSupport;

namespace MegaMaintenance.IntegrationTests;

public sealed partial class EquipmentRegistrationIdempotencyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task I07_AuthorizedAccountsIndependentlyCreateAndReplayTheSameFullKey(bool concurrent)
    {
        await using var fixture = await EquipmentRegistrationIdempotencyTestSupport.CreateAsync(database, withAdditionalAuthority: true);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(50));
        var ct = deadline.Token;
        var pilot = fixture.Pilot;
        var accountA = pilot.TargetActor;
        var accountB = await pilot.OpenIndependentTargetSessionAsync(ct);
        Assert.NotEqual(accountA.AccountId, accountB.AccountId);
        Assert.NotEqual(accountA.SessionId, accountB.SessionId);

        var pairA = new AuthorityGrantPair(pilot.TerminalGrantId, pilot.PermissionId);
        var pairB = await fixture.AdditionalAuthority.AddAsync(accountB, pilot.TerminalId, pilot.LocationId, ct);
        Assert.NotEqual(pairA.GrantId, pairB.GrantId);
        Assert.NotEqual(pairA.PermissionId, pairB.PermissionId);
        await fixture.AdditionalAuthority.AssertCommittedAsync(pairA, accountA.AccountId, pilot.TerminalId, pilot.LocationId, ct: ct);
        await fixture.AdditionalAuthority.AssertCommittedAsync(pairB, accountB.AccountId, pilot.TerminalId, pilot.LocationId, ct: ct);

        var key = fixture.NewKey();
        var request = CreateAndInstallPhysicalAssetTestSupport.DirectRegistration;
        var (createdA, createdB) = concurrent
            ? await CreateForBothAccountsConcurrentlyAsync(fixture, key, request, accountA, accountB, ct)
            : (AssertCommand(await fixture.ExecuteAsync(key, request, accountA, ct: ct), IdempotentEquipmentOutcome.Created),
                AssertCommand(await fixture.ExecuteAsync(key, request, accountB, ct: ct), IdempotentEquipmentOutcome.Created));

        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        Assert.Equal(accountA.AccountId, createdA.Identity.AccountId);
        Assert.Equal(accountB.AccountId, createdB.Identity.AccountId);
        Assert.Equal(digest, createdA.Identity.KeyDigest);
        Assert.Equal(createdA.Identity with { AccountId = accountB.AccountId }, createdB.Identity);
        Assert.Equal(accountA, createdA.Evidence.Actor);
        Assert.Equal(accountB, createdB.Evidence.Actor);
        Assert.NotEqual(createdA.CommandId, createdB.CommandId);
        Assert.NotEqual(createdA.ActorAuditId, createdB.ActorAuditId);
        Assert.NotEqual(createdA.Evidence.Registration.AssetId, createdB.Evidence.Registration.AssetId);
        Assert.NotEqual(createdA.Evidence.Registration.InstallationId, createdB.Evidence.Registration.InstallationId);
        Assert.NotEqual(createdA.Evidence.Registration.TransactionId, createdB.Evidence.Registration.TransactionId);
        Assert.NotEqual(createdA.Evidence.Registration.CorrelationId, createdB.Evidence.Registration.CorrelationId);
        Assert.NotNull(await fixture.ConfirmAsync(createdA, ct, caller: accountA));
        Assert.NotNull(await fixture.ConfirmAsync(createdB, ct, caller: accountB));

        await AssertCommittedCountsAsync(pilot, 2, ct);
        await using var observer = await OpenObserverAsync(pilot, ct);
        Assert.Equal(2L, await ReadAsync<long>(observer,
            "SELECT count(*) FROM step5d_idempotency.command_ledger WHERE key_digest=$1", ct, digest));
        var auditCountAfterCreation = await ReadAsync<long>(observer, """SELECT count(*) FROM maintenance."AuditEvents" """, ct);
        Assert.Equal(0L, await CountReplayActorAuditsAsync(observer, accountA, ct));
        Assert.Equal(0L, await CountReplayActorAuditsAsync(observer, accountB, ct));

        Assert.Equal(createdA, AssertCommand(await fixture.ExecuteAsync(key, request, accountA, ct: ct), IdempotentEquipmentOutcome.Replayed));
        Assert.Equal(1L, await CountReplayActorAuditsAsync(observer, accountA, ct));
        Assert.Equal(0L, await CountReplayActorAuditsAsync(observer, accountB, ct));
        Assert.Equal(createdB, AssertCommand(await fixture.ExecuteAsync(key, request, accountB, ct: ct), IdempotentEquipmentOutcome.Replayed));
        Assert.Equal(1L, await CountReplayActorAuditsAsync(observer, accountA, ct));
        Assert.Equal(1L, await CountReplayActorAuditsAsync(observer, accountB, ct));
        var auditCountAfterReplay = await ReadAsync<long>(observer, """SELECT count(*) FROM maintenance."AuditEvents" """, ct);
        Assert.Equal(auditCountAfterCreation + 2, auditCountAfterReplay);
        await AssertCommittedCountsAsync(pilot, 2, ct);

        Assert.Null(await fixture.ConfirmAsync(createdB, ct, caller: accountA));
        Assert.Null(await fixture.ConfirmAsync(createdA, ct, caller: accountB));
        Assert.Null(await fixture.ConfirmAsync(createdA with { CommandId = createdB.CommandId }, ct, caller: accountA));
        Assert.Null(await fixture.ConfirmAsync(createdB with { CommandId = createdA.CommandId }, ct, caller: accountB));
        Assert.Null(await fixture.ConfirmAsync(createdA with { Evidence = createdB.Evidence }, ct, caller: accountA));
        Assert.Null(await fixture.ConfirmAsync(createdB with { Evidence = createdA.Evidence }, ct, caller: accountB));
        Assert.Equal(auditCountAfterReplay, await ReadAsync<long>(observer, """SELECT count(*) FROM maintenance."AuditEvents" """, ct));
        await AssertCommittedCountsAsync(pilot, 2, ct);
        output.WriteLine($"I07 concurrent={concurrent}. Both A2 accounts created with the same full key and replayed their own result. " +
            "Two commands and original session receipts, four responsibilities, ten creation audits and two separate replay actor validations persisted. " +
            "Cross-account confirmation and substituted evidence were rejected without additional writes.");
    }

    private static Task<long> CountReplayActorAuditsAsync(NpgsqlConnection observer, RecordActorSession actor, CancellationToken ct) =>
        ReadAsync<long>(observer, """
            SELECT count(*) FROM maintenance."AuditEvents" audit
            WHERE audit."ActorAccountId"=$1 AND audit."EventKind"=1
                AND NOT EXISTS (SELECT 1 FROM step5d_idempotency.command_ledger original
                    WHERE original.transaction_id=audit."DatabaseTransactionId" OR original.correlation_id=audit."CorrelationId")
                AND NOT EXISTS (SELECT 1 FROM maintenance."AuditEvents" related
                    WHERE related."DatabaseTransactionId"=audit."DatabaseTransactionId" AND related."Id"<>audit."Id")
            """, ct, actor.AccountId);

    private static async Task<(CommittedEquipmentCommand A, CommittedEquipmentCommand B)> CreateForBothAccountsConcurrentlyAsync(
        EquipmentRegistrationIdempotencyTestSupport fixture, string key, EquipmentRegistrationRequest request,
        RecordActorSession accountA, RecordActorSession accountB, CancellationToken ct)
    {
        using var operationsDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var writerToken = operationsDeadline.Token;
        await using var observer = await OpenObserverAsync(fixture.Pilot, ct);
        var gateA = new ReservationGate();
        var gateB = new ReservationGate();
        var writerA = fixture.ExecuteAsync(key, request, accountA, applicationName: "d21-i07-account-a", afterReservation: gateA.PauseAsync, ct: writerToken);
        Task<IdempotentEquipmentResult>? writerB = null;
        try
        {
            var transactionA = await WaitForReservationAsync(gateA, writerA, ct);
            writerB = fixture.ExecuteAsync(key, request, accountB, applicationName: "d21-i07-account-b", afterReservation: gateB.PauseAsync, ct: writerToken);
            var transactionB = await WaitForReservationAsync(gateB, writerB, ct);
            Assert.NotEqual(transactionA.Pid, transactionB.Pid);
            Assert.NotEqual(transactionA.Xid, transactionB.Xid);
            await AssertTransactionStatusAsync(observer, transactionA, "in progress", ct);
            await AssertTransactionStatusAsync(observer, transactionB, "in progress", ct);
            await AssertCommittedCountsAsync(fixture.Pilot, 0, ct);

            gateA.Release();
            gateB.Release();
            var createdA = AssertCommand(await writerA.WaitAsync(ct), IdempotentEquipmentOutcome.Created);
            var createdB = AssertCommand(await writerB.WaitAsync(ct), IdempotentEquipmentOutcome.Created);
            Assert.Equal(transactionA.Pid, createdA.Evidence.WriterPid);
            Assert.Equal(transactionB.Pid, createdB.Evidence.WriterPid);
            Assert.Equal(transactionA.Xid, createdA.Evidence.Registration.TransactionId);
            Assert.Equal(transactionB.Xid, createdB.Evidence.Registration.TransactionId);
            await AssertTransactionStatusAsync(observer, transactionA, "committed", ct);
            await AssertTransactionStatusAsync(observer, transactionB, "committed", ct);
            await WaitForBackendExitAsync(observer, transactionA.Pid, ct);
            await WaitForBackendExitAsync(observer, transactionB.Pid, ct);
            return (createdA, createdB);
        }
        finally
        {
            await operationsDeadline.CancelAsync();
            gateA.Release();
            gateB.Release();
            await DrainReservationRaceAsync(writerA, writerB);
        }
    }
}
