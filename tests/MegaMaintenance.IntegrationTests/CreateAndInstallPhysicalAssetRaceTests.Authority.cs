using System.Globalization;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Application.Records;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using static MegaMaintenance.IntegrationTests.CreateAndInstallPhysicalAssetRaceTestSupport;

namespace MegaMaintenance.IntegrationTests;

public sealed partial class CreateAndInstallPhysicalAssetRaceTests
{
    [Fact]
    public async Task B01_B09_RevocationFirstDeniesRegistrationAfterTheDirectGrantCascadeCommits()
    {
        const string registrationName = "step5b-b01-registration";
        await using var pilot = await CreateAndInstallPhysicalAssetTestSupport.CreateAsync(database);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var ct = deadline.Token;
        await using var observer = await OpenObserverAsync(pilot, ct);
        using var gate = new RaceGate();
        var revoke = RevokePilotAuthorityAsync(pilot, "step5b-b01-revoke", gate, ct);
        Task<EquipmentRegistration>? registration = null;
        try
        {
            var holder = await WaitForAuthorityGateAsync(gate, revoke, ct);
            registration = pilot.RegisterAsync(pilot.TerminalId, pilot.LocationId,
                race: new RegistrationRaceHooks(registrationName), cancellationToken: ct);
            var waiterPid = await WaitForBackendAsync(observer, registrationName, ct);
            var wait = await WaitForBlockAsync(observer, waiterPid, holder.Pid, ct);
            var waiterXid = await ObserveAuthorityXidAsync(observer, waiterPid, ct);
            Assert.Equal((long)(uint)holder.Xid, await ObserveAuthorityXidAsync(observer, holder.Pid, ct));
            Assert.NotEqual((long)(uint)holder.Xid, waiterXid);

            await AssertDirectGrantStateAsync(observer, pilot, live: true, ct);
            await CreateAndInstallPhysicalAssetTests.AssertNoEquipmentAsync(pilot);
            gate.Release();

            var revoked = await revoke;
            Assert.Equal(holder.Xid, revoked.Xid);
            await AssertRegistrationRejectedAfterRevocationAsync(() => registration);
            await AssertDirectGrantStateAsync(observer, pilot, live: false, ct);
            await AssertCommittedAuthorityRevokeAsync(observer, pilot, revoked, ct);
            await CreateAndInstallPhysicalAssetTests.AssertNoEquipmentAsync(pilot);
            output.WriteLine($"B01/B09 revoke PID={holder.Pid}, xid={holder.Xid}; registration PID={waiterPid}, backend_xid={waiterXid}; {wait}. Direct permission cascade and both audit events committed; registration denied and left no equipment evidence.");
        }
        finally
        {
            gate.Release();
            await deadline.CancelAsync();
            await ObserveCleanupAsync(Task.WhenAll(revoke, (Task?)registration ?? Task.CompletedTask));
        }
    }

    [Fact]
    public async Task B02_B09_RegistrationFirstCommitsBeforeTheDirectGrantCascadeAndNextAttemptIsDenied()
    {
        const string revocationName = "step5b-b02-revoke";
        await using var pilot = await CreateAndInstallPhysicalAssetTestSupport.CreateAsync(database);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var ct = deadline.Token;
        await using var observer = await OpenObserverAsync(pilot, ct);
        using var gate = new RaceGate();
        var hooks = new RegistrationRaceHooks("step5b-b02-registration", (phase, connection, token) =>
            phase == RegistrationPhase.BeforeFinalCheck ? gate.PauseAsync(connection, token) : Task.CompletedTask);
        var registration = pilot.RegisterAsync(pilot.TerminalId, pilot.LocationId, race: hooks, cancellationToken: ct);
        Task<AuthorityRevocation>? revoke = null;
        try
        {
            var holder = await WaitForAuthorityGateAsync(gate, registration, ct);
            revoke = RevokePilotAuthorityAsync(pilot, revocationName, gate: null, ct);
            var waiterPid = await WaitForBackendAsync(observer, revocationName, ct);
            var wait = await WaitForBlockAsync(observer, waiterPid, holder.Pid, ct);
            var waiterXid = await ObserveAuthorityXidAsync(observer, waiterPid, ct);
            Assert.Equal((long)(uint)holder.Xid, await ObserveAuthorityXidAsync(observer, holder.Pid, ct));
            Assert.NotEqual((long)(uint)holder.Xid, waiterXid);

            await AssertDirectGrantStateAsync(observer, pilot, live: true, ct);
            await CreateAndInstallPhysicalAssetTests.AssertNoEquipmentAsync(pilot);
            gate.Release();

            var result = await registration;
            var revoked = await revoke;
            Assert.Equal(holder.Xid, result.TransactionId);
            Assert.Equal(waiterXid, (long)(uint)revoked.Xid);
            await AssertDirectGrantStateAsync(observer, pilot, live: false, ct);
            await AssertCommittedAuthorityRevokeAsync(observer, pilot, revoked, ct);
            await AssertRegistrationRejectedAfterRevocationAsync(() =>
                pilot.RegisterAsync(pilot.TerminalId, pilot.LocationId, cancellationToken: ct));
            await CreateAndInstallPhysicalAssetTests.AssertCommittedEquipmentAsync(pilot, result);
            Assert.Equal(5L, await ReadAsync<long>(observer, """
                SELECT count(*) FROM maintenance."AuditEvents" WHERE "ActorAccountId"=$1
                """, ct, pilot.TargetActor.AccountId));
            output.WriteLine($"B02/B09 registration PID={holder.Pid}, xid={holder.Xid}; revoke PID={waiterPid}, backend_xid={waiterXid}; {wait}. Registration committed first, the direct permission cascade then committed, and a fresh registration was denied.");
        }
        finally
        {
            gate.Release();
            await deadline.CancelAsync();
            await ObserveCleanupAsync(Task.WhenAll(registration, (Task?)revoke ?? Task.CompletedTask));
        }
    }

    private static async Task<AuthorityRevocation> RevokePilotAuthorityAsync(CreateAndInstallPhysicalAssetTestSupport pilot,
        string applicationName, RaceGate? gate, CancellationToken ct)
    {
        var connectionString = new NpgsqlConnectionStringBuilder(pilot.ExecutorConnection) { ApplicationName = applicationName };
        await using var db = new MaintenanceContext(new DbContextOptionsBuilder<MaintenanceContext>()
            .UseNpgsql(connectionString.ConnectionString).Options);
        AuthorityRevocation? result = null;
        var executorName = connectionString.Username!;
        await new RecordAuditTransaction(db, new AuthorityRevokeActorContext(pilot.OperatorActor)).ExecuteAsync(async token =>
        {
            await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout='15s'", token);
            Assert.True(await db.Database.SqlQuery<bool>($"""
                SELECT (current_user=session_user AND current_user::text={executorName}
                    AND NOT pg_has_role(current_user,'mega_record_audit_writer','MEMBER')
                    AND current_setting('transaction_isolation')='read committed') AS "Value"
                """).SingleAsync(token));
            var correlation = await db.Database.SqlQueryRaw<Guid>(
                """SELECT (maintenance.record_audit_assert_actor())."CorrelationId" AS "Value" """).SingleAsync(token);
            var xid = await db.Database.SqlQueryRaw<string>(
                """SELECT pg_current_xact_id()::text AS "Value" """).SingleAsync(token);
            await PilotAuthorityBootstrapTests.RevokeGrantInTransactionAsync(db, token);
            if (gate is not null)
                await gate.PauseAsync((NpgsqlConnection)db.Database.GetDbConnection(), token);
            result = new(correlation, ulong.Parse(xid, CultureInfo.InvariantCulture));
        }, cancellationToken: ct);
        return Assert.IsType<AuthorityRevocation>(result);
    }

    private static async Task AssertRegistrationRejectedAfterRevocationAsync(Func<Task> registration)
    {
        var denied = await Assert.ThrowsAsync<EquipmentRegistrationDeniedException>(registration);
        Assert.Equal(AuthorizationReason.NoMatchingGrant, denied.Decision.Reason);
    }

    private static async Task<RaceTransaction> WaitForAuthorityGateAsync(RaceGate gate, Task holder, CancellationToken ct)
    {
        if (await Task.WhenAny(gate.Reached, holder).WaitAsync(ct) == holder)
        {
            await holder;
            Assert.Fail("The authority race transaction completed before reaching its synchronization gate.");
        }
        return await gate.Reached;
    }

    private static async Task<long> ObserveAuthorityXidAsync(NpgsqlConnection observer, int pid, CancellationToken ct)
    {
        var xid = await ReadAsync<long>(observer, """
            SELECT backend_xid::text::bigint FROM pg_catalog.pg_stat_activity WHERE pid=$1
            """, ct, pid);
        Assert.True(xid > 0);
        return xid;
    }

    internal static async Task AssertDirectGrantStateAsync(NpgsqlConnection observer,
        CreateAndInstallPhysicalAssetTestSupport pilot, bool live, CancellationToken ct)
    {
        Assert.True(await ReadAsync<bool>(observer, """
            SELECT EXISTS (
                SELECT 1 FROM maintenance."AccountTerminalGrants" t
                JOIN maintenance."AccountPermissionGrants" p ON p."TerminalGrantId"=t."Id"
                WHERE t."Id"=$1 AND p."Id"=$2 AND (t."RevokedAtUtc" IS NULL)=$3
                    AND (p."RevokedAtUtc" IS NULL)=$3 AND t."RevokedAtUtc" IS NOT DISTINCT FROM p."RevokedAtUtc"
                    AND maintenance.authority_permission_live(p."Id")=$3
            )
            """, ct, pilot.TerminalGrantId, pilot.PermissionId, live));
        Assert.Equal(live ? 0L : 2L, await ReadAsync<long>(observer, """
            SELECT count(*) FROM maintenance."AuditEvents"
            WHERE ("EventKind"=13 AND "TargetTerminalGrantId"=$1)
               OR ("EventKind"=11 AND "TargetPermissionGrantId"=$2)
            """, ct, pilot.TerminalGrantId, pilot.PermissionId));
    }

    internal static async Task AssertCommittedAuthorityRevokeAsync(NpgsqlConnection observer,
        CreateAndInstallPhysicalAssetTestSupport pilot, AuthorityRevocation revoked, CancellationToken ct)
    {
        Assert.True(await ReadAsync<bool>(observer, """
            SELECT count(*)=3
                AND count(*) FILTER (WHERE "EventKind"=1)=1
                AND count(*) FILTER (WHERE "EventKind"=13 AND "AuthorityTargetKind"=2
                    AND "TargetTerminalGrantId"=$3 AND "ScopeTerminalId"=$5)=1
                AND count(*) FILTER (WHERE "EventKind"=11 AND "AuthorityTargetKind"=3
                    AND "TargetPermissionGrantId"=$4 AND "ScopeTerminalId"=$5 AND "AuthorityOperationCode"=12)=1
                AND bool_and("ActorAccountId"=$6 AND "ActorKind"=2)
            FROM maintenance."AuditEvents" WHERE "CorrelationId"=$1 AND "DatabaseTransactionId"::text=$2
            """, ct, revoked.CorrelationId, revoked.Xid.ToString(CultureInfo.InvariantCulture),
            pilot.TerminalGrantId, pilot.PermissionId, pilot.TerminalId, pilot.OperatorActor.AccountId));
    }

    internal sealed record AuthorityRevocation(Guid CorrelationId, ulong Xid);

    private sealed record AuthorityRevokeActorContext(RecordActorSession Current) : IRecordActorContext;
}
