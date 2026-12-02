using System.Globalization;
using MegaMaintenance.Application.Authorization;
using Npgsql;
using Xunit.Abstractions;
using static MegaMaintenance.IntegrationTests.CreateAndInstallPhysicalAssetRaceTestSupport;
using static MegaMaintenance.IntegrationTests.CreateAndInstallPhysicalAssetTests;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed partial class CreateAndInstallPhysicalAssetRaceTests(IdentityDatabaseFixture database, ITestOutputHelper output)
{
    private const int B13CommandTimeoutSeconds = 30;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FinalCheckRollsBackWhenGrantOrSessionExpiresDuringRegistration(bool expireSession)
    {
        await using var pilot = await CreateAndInstallPhysicalAssetTestSupport.CreateAsync(database, issueGrant: expireSession);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var ct = limit.Token;
        await using var observer = await OpenObserverAsync(pilot, ct);
        // Schedule the deadline after the real HTTPS clients have started and authenticated.
        var deadline = expireSession
            ? await ReadAsync<DateTime>(observer, """
                UPDATE public."UserSessions" SET "IdleExpiresAtUtc"=clock_timestamp()+interval '10 seconds'
                WHERE "Id"=$1 AND "UserId"=$2 AND "RevokedAtUtc" IS NULL
                    AND "LastActivityAtUtc"<clock_timestamp() AND "AbsoluteExpiresAtUtc">clock_timestamp()+interval '15 seconds'
                RETURNING "IdleExpiresAtUtc"
                """, ct, pilot.TargetActor.SessionId, pilot.TargetActor.AccountId)
            : await ReadAsync<DateTime>(observer, """
                UPDATE step5a_pilot.approval SET ends=clock_timestamp()+interval '10 seconds' RETURNING ends
                """, ct);
        if (!expireSession) await pilot.IssueGrantAsync();
        if (!expireSession)
            Assert.True(await ReadAsync<bool>(observer, """
                SELECT (t."ValidUntilUtc"=p."ValidUntilUtc" AND p."ValidUntilUtc"=$2
                        AND maintenance.authority_permission_live(p."Id"))
                FROM maintenance."AccountPermissionGrants" p JOIN maintenance."AccountTerminalGrants" t ON t."Id"=p."TerminalGrantId"
                WHERE p."Id"=$1
                """, ct, pilot.PermissionId, deadline));

        using var afterWrites = new RaceGate();
        var registration = pilot.RegisterAsync(pilot.TerminalId, pilot.LocationId, race: new("step5b-expiry", async (phase, connection, token) =>
        {
            if (phase != RegistrationPhase.BeforeFinalCheck) return;
            Assert.True(await ReadAsync<bool>(connection, "SELECT clock_timestamp() < $1", token, deadline));
            if (expireSession)
                Assert.Equal(deadline, await ReadAsync<DateTime>(connection,
                    """SELECT (maintenance.record_audit_assert_actor())."ActorValidUntilUtc" """, token));
            await AssertUncommittedEquipmentAsync(connection, token);
            await afterWrites.PauseAsync(connection, token);
        }), cancellationToken: ct);
        try
        {
            var writer = await afterWrites.Reached.WaitAsync(ct);
            Assert.NotEqual(observer.ProcessID, writer.Pid);
            await AssertNoEquipmentAsync(pilot);
            var observed = await WaitPastAsync(observer, deadline, ct);
            afterWrites.Release();
            if (expireSession)
                await AssertActorFailureAsync(() => registration, "record_audit_assert_actor");
            else
                await AssertGrantDeniedAsync(() => registration);
            await AssertNoEquipmentAsync(pilot);
            output.WriteLine($"{(expireSession ? "B06 session" : "B05 grant")} expired during pid={writer.Pid} xid={writer.Xid}; deadline={deadline:O}, database time={observed:O}; no commit.");
        }
        finally
        {
            await limit.CancelAsync();
            afterWrites.Release();
            await ObserveCleanupAsync(registration);
        }
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task InstallationLockFailureAfterAssetInsertRollsBackTheRegistration(bool deadlock, bool observeSecondWait)
    {
        await using var pilot = await CreateAndInstallPhysicalAssetTestSupport.CreateAsync(database);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var ct = limit.Token;
        await using var observer = await OpenObserverAsync(pilot, ct);
        await using var holder = await OpenObserverAsync(pilot, ct);
        await ConfigureB13DatabaseAsync(holder, ct);
        await using var held = await holder.BeginTransactionAsync(ct);
        await using var holderSettings = new NpgsqlCommand("""
            SET LOCAL statement_timeout='0'; SET LOCAL lock_timeout='0'; SET LOCAL deadlock_timeout='45s';
            """, holder, held);
        await holderSettings.ExecuteNonQueryAsync(ct);
        var headTuple = await ReadAsync<string>(holder, """
            SELECT ctid::text FROM maintenance."TerminalLocationHistoryHeads" WHERE "TerminalId"=$1 FOR UPDATE
            """, ct, pilot.TerminalId);
        var holding = new RaceTransaction(holder.ProcessID, await ReadB13XidAsync(holder, ct));

        using var afterInsert = new RaceGate();
        var registration = pilot.RegisterAsync(pilot.TerminalId, pilot.LocationId, race: new("step5b-lock-timeout", async (phase, connection, token) =>
        {
            if (phase != RegistrationPhase.BeforeInstallation) return;
            Assert.Equal(1L, await ReadAsync<long>(connection, """SELECT count(*) FROM maintenance."PhysicalAssets" """, token));
            Assert.Equal("C", await ReadAsync<string>(connection, "SHOW lc_messages", token));
            Assert.Equal("1s", await ReadAsync<string>(connection, "SHOW deadlock_timeout", token));
            await ReadAsync<string>(connection, "SELECT set_config('statement_timeout','20s',true)", token);
            await ReadAsync<string>(connection, "SELECT set_config('lock_timeout',$1,true)", token, deadlock ? "0" : "5s");
            await afterInsert.PauseAsync(connection, token);
        }, IncludeErrorDetail: true, CommandTimeout: B13CommandTimeoutSeconds), cancellationToken: ct);
        Task<Guid>? reverseWait = null;
        Task<string?>? secondWait = null;
        try
        {
            var writer = await afterInsert.Reached.WaitAsync(ct);
            Assert.NotEqual(writer.Pid, holding.Pid);
            Assert.NotEqual(observer.ProcessID, writer.Pid);
            Assert.NotEqual(observer.ProcessID, holding.Pid);
            Assert.NotEqual(writer.Xid, holding.Xid);
            await AssertNoEquipmentAsync(pilot);
            await AssertB13HeadHolderAsync(observer, holding, pilot.TerminalId, headTuple, ct);
            if (deadlock)
            {
                reverseWait = WaitForB13GrantLockAsync(holder, held, pilot.TerminalGrantId, ct);
                var firstEdge = await WaitForBlockAsync(observer, holder.ProcessID, writer.Pid, ct);
                output.WriteLine($"B13 injected reverse lock before completing the deadlock cycle: {firstEdge}.");
            }
            if (observeSecondWait)
                secondWait = ObserveBlockWhilePendingAsync(observer, writer.Pid, holding.Pid, registration, ct);
            afterInsert.Release();
            var failure = await Assert.ThrowsAsync<PostgresException>(() => registration);
            Assert.Equal(deadlock ? PostgresErrorCodes.DeadlockDetected : PostgresErrorCodes.LockNotAvailable, failure.SqlState);
            Assert.Equal(deadlock ? "deadlock detected" : "canceling statement due to lock timeout", failure.MessageText);
            Assert.True(MatchesInstallationHeadContext(failure.Where, headTuple),
                $"Expected the B2.6 lock on head tuple {headTuple}. PostgreSQL context: {failure.Where}");
            if (reverseWait is not null)
            {
                Assert.True(MatchesDeadlockDetail(failure.Detail, writer, holding),
                    $"Expected reciprocal transaction waits for {writer} and {holding}. PostgreSQL DETAIL: {failure.Detail}");
                Assert.Equal(pilot.TerminalGrantId, await reverseWait);
                output.WriteLine($"B13 40P01 DETAIL: {failure.Detail}");
            }
            Assert.Equal(holding.Xid, await ReadB13XidAsync(holder, ct));
            var sample = secondWait is null ? "deliberately disabled" : await secondWait ?? "wait already resolved";
            await held.RollbackAsync(ct);
            await AssertNoEquipmentAsync(pilot);
            output.WriteLine($"B13 {failure.SqlState}: victim {writer}; holder {holding}; head {headTuple}; live sample: {sample}; no commit or retry.");
            output.WriteLine($"B13 PostgreSQL context: {failure.Where}");
        }
        finally
        {
            await limit.CancelAsync();
            afterInsert.Release();
            await ObserveCleanupAsync(registration);
            if (reverseWait is not null) await ObserveCleanupAsync(reverseWait);
            if (secondWait is not null) await ObserveCleanupAsync(secondWait);
        }
    }

    [Fact]
    public void B13RejectsUnrelatedPostgreSqlEvidence()
    {
        var victim = new RaceTransaction(11464, (1UL << 32) + 802);
        var holder = new RaceTransaction(30364, (1UL << 32) + 801);
        const string detail = """
            Process 11464 waits for ShareLock on transaction 801; blocked by process 30364.
            Process 30364 waits for ShareLock on transaction 802; blocked by process 11464.
            """;
        Assert.True(MatchesDeadlockDetail(detail.Replace("\n", "\r\n", StringComparison.Ordinal), victim, holder));
        Assert.False(MatchesDeadlockDetail(detail, victim with { Pid = 11465 }, holder));
        Assert.False(MatchesDeadlockDetail(detail, victim, holder with { Xid = holder.Xid + 1 }));
        Assert.False(MatchesDeadlockDetail(detail.Replace("ShareLock", "ExclusiveLock", StringComparison.Ordinal), victim, holder));
        Assert.False(MatchesDeadlockDetail(detail.Split('\n')[0], victim, holder));

        const string context = """
            while locking tuple (0,2) in relation "TerminalLocationHistoryHeads"
            PL/pgSQL function maintenance.asset_installation_insert_guard() line 39 at SQL statement
            PL/pgSQL function maintenance.asset_installation_open(uuid,uuid,uuid,uuid,bigint) line 5 at SQL statement
            """;
        Assert.True(MatchesInstallationHeadContext(context, "(0,2)"));
        Assert.False(MatchesInstallationHeadContext(context, "(0,3)"));
        Assert.False(MatchesInstallationHeadContext(context.Replace("TerminalLocationHistoryHeads", "Locations", StringComparison.Ordinal), "(0,2)"));
        Assert.False(MatchesInstallationHeadContext(context.Replace("asset_installation_insert_guard", "unrelated_guard", StringComparison.Ordinal), "(0,2)"));
    }

    private static async Task ConfigureB13DatabaseAsync(NpgsqlConnection admin, CancellationToken ct)
    {
        // The connection is the administrator of the already validated disposable database, not the pilot runtime login.
        using var names = new NpgsqlCommandBuilder();
        var databaseName = names.QuoteIdentifier(admin.Database);
        await using var command = new NpgsqlCommand($"""
            ALTER DATABASE {databaseName} SET lc_messages='C';
            ALTER DATABASE {databaseName} SET deadlock_timeout='1s';
            """, admin);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task<ulong> ReadB13XidAsync(NpgsqlConnection connection, CancellationToken ct) =>
        ulong.Parse(await ReadAsync<string>(connection, "SELECT pg_current_xact_id()::text", ct), CultureInfo.InvariantCulture);

    private static async Task AssertB13HeadHolderAsync(NpgsqlConnection observer, RaceTransaction holder, Guid terminalId,
        string headTuple, CancellationToken ct)
    {
        var holderXid = unchecked((uint)holder.Xid).ToString(CultureInfo.InvariantCulture);
        Assert.True(await ReadAsync<bool>(observer, """
            SELECT EXISTS (
                SELECT 1 FROM pg_locks held JOIN pg_stat_activity backend ON backend.pid=held.pid
                WHERE held.pid=$1 AND held.locktype='transactionid' AND held.mode='ExclusiveLock' AND held.granted
                    AND held.transactionid::text=$2 AND backend.backend_xid=held.transactionid
                    AND backend.datname=current_database()
            )
            """, ct, holder.Pid, holderXid));
        // This fresh fixture has one exclusive row locker, so the tuple header identifies its transaction.
        Assert.Equal(holderXid, await ReadAsync<string>(observer, """
            SELECT xmax::text FROM maintenance."TerminalLocationHistoryHeads"
            WHERE "TerminalId"=$1 AND ctid=$2::tid
            """, ct, terminalId, headTuple));
        // Probe the exact held tuple while the registration remains at the barrier, before the timed command starts.
        var conflict = await Assert.ThrowsAsync<PostgresException>(() => ReadAsync<Guid>(observer, """
            SELECT "TerminalId" FROM maintenance."TerminalLocationHistoryHeads"
            WHERE "TerminalId"=$1 AND ctid=$2::tid FOR SHARE NOWAIT
            """, ct, terminalId, headTuple));
        Assert.Equal(PostgresErrorCodes.LockNotAvailable, conflict.SqlState);
    }

    private static async Task<Guid> WaitForB13GrantLockAsync(NpgsqlConnection holder, NpgsqlTransaction transaction,
        Guid grant, CancellationToken ct)
    {
        // The overall cancellation budget owns this reverse wait. It must survive the victim's server-side detection.
        await using var command = new NpgsqlCommand("""
            SELECT "Id" FROM maintenance."AccountTerminalGrants" WHERE "Id"=$1 FOR UPDATE
            """, holder, transaction) { CommandTimeout = 0 };
        command.Parameters.AddWithValue(grant);
        return Assert.IsType<Guid>(await command.ExecuteScalarAsync(ct));
    }

    [Fact]
    public async Task CancellationBeforeFinalCheckDisposesTransactionAndRollsBackEveryWrite()
    {
        await using var pilot = await CreateAndInstallPhysicalAssetTestSupport.CreateAsync(database);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var cancelRegistration = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
        await using var observer = await OpenObserverAsync(pilot, limit.Token);
        using var afterWrites = new RaceGate();
        var registration = RegisterPausedAfterWritesAsync(pilot, afterWrites, cancelRegistration.Token);
        try
        {
            var writer = await afterWrites.Reached.WaitAsync(limit.Token);
            Assert.NotEqual(observer.ProcessID, writer.Pid);
            await AssertNoEquipmentAsync(pilot);
            await cancelRegistration.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => registration);
            await WaitForBackendExitAsync(observer, writer.Pid, limit.Token);
            await AssertNoEquipmentAsync(pilot);
            output.WriteLine($"B14 cancellation before commit: pid={writer.Pid} xid={writer.Xid} closed, no commit.");
        }
        finally
        {
            await cancelRegistration.CancelAsync();
            afterWrites.Release();
            await ObserveCleanupAsync(registration);
        }
    }

    [Fact]
    public async Task FailedSetupAndHostShutdownStillReleaseTheBarrierAndDisposeTheFixture()
    {
        using var cancelRegistration = new CancellationTokenSource();
        using var afterWrites = new RaceGate();
        CreateAndInstallPhysicalAssetTestSupport? fixture = null;
        NpgsqlConnection? observer = null;
        Task<EquipmentRegistration>? registration = null;
        RaceTransaction? writer = null;
        string? executor = null;
        var setupFailure = new InvalidOperationException("Synthetic setup failure");
        var shutdownFailure = new InvalidOperationException("Synthetic host shutdown failure");
        try
        {
            var fault = new PilotSetupFault(async pilot =>
            {
                fixture = pilot;
                cancelRegistration.CancelAfter(TimeSpan.FromSeconds(20));
                observer = await OpenObserverAsync(pilot, cancelRegistration.Token);
                executor = new NpgsqlConnectionStringBuilder(pilot.ExecutorConnection).Username!;
                registration = RegisterPausedAfterWritesAsync(pilot, afterWrites, cancelRegistration.Token);
                writer = await afterWrites.Reached.WaitAsync(cancelRegistration.Token);
                throw setupFailure;
            }, async shutdown =>
            {
                await cancelRegistration.CancelAsync();
                afterWrites.Release();
                try
                {
                    if (registration is not null)
                        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => registration);
                }
                finally { await shutdown(); }
                throw shutdownFailure;
            });
            var failure = await Assert.ThrowsAsync<AggregateException>(() => CreateAndInstallPhysicalAssetTestSupport.CreateAsync(database, setupFault: fault));
            Assert.Equal([setupFailure, shutdownFailure], failure.InnerExceptions);
            Assert.NotNull(observer);
            Assert.NotNull(writer);
            using var check = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await WaitForBackendExitAsync(observer, writer.Pid, check.Token);
            Assert.False(await ReadAsync<bool>(observer, "SELECT EXISTS(SELECT 1 FROM pg_roles WHERE rolname=$1)", check.Token, executor!));
            await AssertNoEquipmentAsync(fixture!);
            output.WriteLine($"B15 real setup error path preserved both failures; pid={writer.Pid} xid={writer.Xid} closed, executor removed.");
        }
        finally
        {
            await cancelRegistration.CancelAsync();
            afterWrites.Release();
            if (registration is not null) await ObserveCleanupAsync(registration);
            if (observer is not null)
            {
                await using var cleanup = observer;
                if (executor is not null && await ReadAsync<bool>(cleanup, "SELECT EXISTS(SELECT 1 FROM pg_roles WHERE rolname=$1)", CancellationToken.None, executor))
                    await fixture!.DisposeAsync();
            }
        }
    }

    private static Task<EquipmentRegistration> RegisterPausedAfterWritesAsync(CreateAndInstallPhysicalAssetTestSupport pilot,
        RaceGate gate, CancellationToken ct) => pilot.RegisterAsync(pilot.TerminalId, pilot.LocationId,
        race: new("step5b-cleanup", async (phase, connection, token) =>
        {
            if (phase != RegistrationPhase.BeforeFinalCheck) return;
            await AssertUncommittedEquipmentAsync(connection, token);
            await gate.PauseAsync(connection, token);
        }), cancellationToken: ct);

    private static async Task AssertUncommittedEquipmentAsync(NpgsqlConnection connection, CancellationToken ct)
    {
        Assert.True(await ReadAsync<bool>(connection, """
            SELECT (SELECT count(*) FROM maintenance."PhysicalAssets")=1
               AND (SELECT count(*) FROM maintenance."AssetInstallations")=1
               AND (SELECT count(*) FROM maintenance."RecordResponsibilities" WHERE "TargetKind" IN (7,8))=2
               AND (SELECT count(*) FROM maintenance."AuditEvents" WHERE "DatabaseTransactionId"=pg_current_xact_id())=5
            """, ct));
    }

    private static async Task AssertGrantDeniedAsync(Func<Task> register)
    {
        var decision = await Assert.ThrowsAsync<EquipmentRegistrationDeniedException>(register);
        Assert.Equal(AuthorizationReason.NoMatchingGrant, decision.Decision.Reason);
    }

    private static async Task ObserveCleanupAsync(Task task)
    {
        // The test observes expected outcomes before cleanup. A second await must not mask its original assertion failure.
        try { await task; }
        catch (Exception) when (task.IsCompleted) { }
    }
}
