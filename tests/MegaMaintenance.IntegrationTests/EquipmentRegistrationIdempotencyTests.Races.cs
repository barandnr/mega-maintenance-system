using System.Globalization;
using Npgsql;
using static MegaMaintenance.IntegrationTests.CreateAndInstallPhysicalAssetRaceTests;
using static MegaMaintenance.IntegrationTests.CreateAndInstallPhysicalAssetRaceTestSupport;

namespace MegaMaintenance.IntegrationTests;

public sealed partial class EquipmentRegistrationIdempotencyTests
{
    [Fact]
    public async Task I03_ConcurrentSameKeyWaitsOnTheReservationAndReplaysTheCommittedResult()
    {
        const string contenderName = "d21-i03-contender";
        await using var support = await EquipmentRegistrationIdempotencyTestSupport.CreateAsync(database);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var ct = deadline.Token;
        await using var observer = await OpenObserverAsync(support.Pilot, ct);
        var key = support.NewKey();
        var winnerGate = new ReservationGate();
        var winner = support.ExecuteAsync(key, applicationName: "d21-i03-winner", afterReservation: winnerGate.PauseAsync, ct: ct);
        Task<IdempotentEquipmentResult>? contender = null;
        try
        {
            var holder = await WaitForReservationAsync(winnerGate, winner, ct);
            contender = support.ExecuteAsync(key, applicationName: contenderName, ct: ct);
            var waiting = await ObserveReservationWaitAsync(observer, contenderName, holder, ct);
            Assert.False(winner.IsCompleted);
            Assert.False(contender.IsCompleted);
            await AssertTransactionStatusAsync(observer, holder, "in progress", ct);
            await AssertCommittedCountsAsync(support.Pilot, 0, ct);

            winnerGate.Release();
            var created = await winner.WaitAsync(ct);
            var replayed = await contender.WaitAsync(ct);
            Assert.Equal(IdempotentEquipmentOutcome.Created, created.Outcome);
            Assert.Equal(IdempotentEquipmentOutcome.Replayed, replayed.Outcome);
            var original = Assert.IsType<CommittedEquipmentCommand>(created.Command);
            var replay = Assert.IsType<CommittedEquipmentCommand>(replayed.Command);
            Assert.Equal(holder.Pid, original.Evidence.WriterPid);
            Assert.Equal(holder.Xid, original.Evidence.Registration.TransactionId);
            Assert.Equal(original.CommandId, replay.CommandId);
            Assert.Equal(original.Evidence, replay.Evidence);
            Assert.Equal(original.ActorAuditId, replay.ActorAuditId);

            await AssertTransactionStatusAsync(observer, holder, "committed", ct);
            var confirmed = Assert.IsType<EquipmentRegistrationResponse>(await support.ConfirmAsync(original, ct));
            Assert.Equal(confirmed, await support.ConfirmAsync(replay, ct));
            await AssertCommittedCountsAsync(support.Pilot, 1, ct);
            await WaitForBackendExitAsync(observer, holder.Pid, ct);
            await WaitForBackendExitAsync(observer, waiting.Pid, ct);
            output.WriteLine($"I03 {waiting.Evidence}. Winner xid8={holder.Xid} committed. The contender replayed the original command, receipt and equipment. Exactly one result persisted and both backends closed.");
        }
        finally
        {
            await deadline.CancelAsync();
            winnerGate.Release();
            await DrainReservationRaceAsync(winner, contender);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task I04_ContenderTakesOverAfterRollbackAndUsesCurrentAuthority(bool revokeWhileWaiting)
    {
        const string contenderName = "d21-i04-contender";
        await using var support = await EquipmentRegistrationIdempotencyTestSupport.CreateAsync(database);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var ct = deadline.Token;
        await using var observer = await OpenObserverAsync(support.Pilot, ct);
        var key = support.NewKey();
        var winnerGate = new ReservationGate();
        var contenderGate = new ReservationGate();
        var failure = new ReservationAbortedException();
        var winner = support.ExecuteAsync(key, applicationName: "d21-i04-winner", afterReservation: async (transaction, token) =>
        {
            await winnerGate.PauseAsync(transaction, token);
            throw failure;
        }, ct: ct);
        Task<IdempotentEquipmentResult>? contender = null;
        try
        {
            var holder = await WaitForReservationAsync(winnerGate, winner, ct);
            contender = support.ExecuteAsync(key, applicationName: contenderName, afterReservation: contenderGate.PauseAsync, ct: ct);
            var waiting = await ObserveReservationWaitAsync(observer, contenderName, holder, ct);
            Assert.False(contenderGate.Reached.IsCompleted);
            await AssertTransactionStatusAsync(observer, holder, "in progress", ct);
            await AssertDirectGrantStateAsync(observer, support.Pilot, live: true, ct);
            if (revokeWhileWaiting)
            {
                await support.Pilot.RevokeGrantAsync(ct);
                await AssertDirectGrantStateAsync(observer, support.Pilot, live: false, ct);
                Assert.False(winner.IsCompleted);
                Assert.False(contender.IsCompleted);
            }

            winnerGate.Release();
            var aborted = await Assert.ThrowsAsync<ReservationAbortedException>(() => winner.WaitAsync(ct));
            Assert.Same(failure, aborted);
            var successor = await WaitForReservationAsync(contenderGate, contender, ct);
            Assert.Equal(waiting.Pid, successor.Pid);
            Assert.Equal(waiting.Xid, NarrowXid(successor.Xid));
            Assert.NotEqual(holder.Xid, successor.Xid);
            await AssertTransactionStatusAsync(observer, holder, "aborted", ct);
            await AssertTransactionStatusAsync(observer, successor, "in progress", ct);
            await AssertCommittedCountsAsync(support.Pilot, 0, ct);

            contenderGate.Release();
            var result = await contender.WaitAsync(ct);
            if (revokeWhileWaiting)
            {
                Assert.Equal(IdempotentEquipmentOutcome.Denied, result.Outcome);
                Assert.Null(result.Command);
                await AssertTransactionStatusAsync(observer, successor, "aborted", ct);
                await AssertCommittedCountsAsync(support.Pilot, 0, ct);
            }
            else
            {
                Assert.Equal(IdempotentEquipmentOutcome.Created, result.Outcome);
                var command = Assert.IsType<CommittedEquipmentCommand>(result.Command);
                Assert.Equal(successor.Pid, command.Evidence.WriterPid);
                Assert.Equal(successor.Xid, command.Evidence.Registration.TransactionId);
                await AssertTransactionStatusAsync(observer, successor, "committed", ct);
                Assert.NotNull(await support.ConfirmAsync(command, ct));
                await AssertCommittedCountsAsync(support.Pilot, 1, ct);
            }
            await WaitForBackendExitAsync(observer, holder.Pid, ct);
            await WaitForBackendExitAsync(observer, successor.Pid, ct);
            output.WriteLine($"I04 {waiting.Evidence}. Winner xid8={holder.Xid} aborted. Contender xid8={successor.Xid} took ownership and returned {result.Outcome}. Grant revoked while waiting={revokeWhileWaiting}. Both backends closed.");
        }
        finally
        {
            await deadline.CancelAsync();
            winnerGate.Release();
            contenderGate.Release();
            await DrainReservationRaceAsync(winner, contender);
        }
    }

    private static async Task<(int Pid, long Xid, string Evidence)> ObserveReservationWaitAsync(NpgsqlConnection observer,
        string contenderName, RaceTransaction holder, CancellationToken ct)
    {
        var pid = await WaitForBackendAsync(observer, contenderName, ct);
        var blocking = await WaitForBlockAsync(observer, pid, holder.Pid, ct);
        // The actor is already registered and has a top-level XID. Verify the waiter is blocked on
        // this command's unique insert before either transaction is allowed to continue.
        var xid = await ReadAsync<long>(observer, """
            SELECT waiting.backend_xid::text::bigint
            FROM pg_catalog.pg_stat_activity waiting
            JOIN pg_catalog.pg_locks requested ON requested.pid=waiting.pid
            WHERE waiting.pid=$1 AND waiting.state='active'
                AND waiting.query ILIKE '%ON CONFLICT (account_id, key_digest)%'
                AND requested.locktype='transactionid' AND NOT requested.granted
                AND requested.transactionid::text::bigint=$2
            """, ct, pid, NarrowXid(holder.Xid));
        Assert.InRange(xid, 3L, (long)uint.MaxValue);
        Assert.NotEqual(NarrowXid(holder.Xid), xid);
        return (pid, xid, blocking);
    }

    private static long NarrowXid(ulong xid) => unchecked((uint)xid);

    private static async Task AssertTransactionStatusAsync(NpgsqlConnection observer, RaceTransaction transaction,
        string status, CancellationToken ct) =>
        Assert.Equal(status, await ReadAsync<string>(observer, "SELECT pg_catalog.pg_xact_status(CAST($1 AS xid8))", ct,
            transaction.Xid.ToString(CultureInfo.InvariantCulture)));

    private static async Task<RaceTransaction> WaitForReservationAsync(ReservationGate gate, Task operation, CancellationToken ct)
    {
        if (await Task.WhenAny(gate.Reached, operation).WaitAsync(ct) == operation)
        {
            await operation;
            Assert.Fail("The command completed before reaching its reservation barrier.");
        }
        return await gate.Reached.WaitAsync(ct);
    }

    private static async Task DrainReservationRaceAsync(Task winner, Task? contender)
    {
        var operations = Task.WhenAll(winner, contender ?? Task.CompletedTask);
        try { await operations.WaitAsync(TimeSpan.FromSeconds(20)); }
        catch (Exception) when (operations.IsCompleted) { } // Preserve the test's first failure after awaiting both transactions.
    }

    private sealed class ReservationGate
    {
        private readonly TaskCompletionSource<RaceTransaction> reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource resume = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task<RaceTransaction> Reached => reached.Task;

        internal async Task PauseAsync(RaceTransaction transaction, CancellationToken ct)
        {
            Assert.True(reached.TrySetResult(transaction));
            await resume.Task.WaitAsync(ct);
        }

        internal void Release() => resume.TrySetResult();
    }

    private sealed class ReservationAbortedException : Exception;
}
