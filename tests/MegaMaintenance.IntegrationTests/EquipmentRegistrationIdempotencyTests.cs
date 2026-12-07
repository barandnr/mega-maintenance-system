using System.Globalization;
using MegaMaintenance.Application.Records;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit.Abstractions;
using static MegaMaintenance.IntegrationTests.CreateAndInstallPhysicalAssetRaceTestSupport;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed partial class EquipmentRegistrationIdempotencyTests(IdentityDatabaseFixture database, ITestOutputHelper output)
{
    [Fact]
    public async Task I01_I02_SequentialSameKeyReturnsOneEquipmentRegistration()
    {
        await using var fixture = await EquipmentRegistrationIdempotencyTestSupport.CreateAsync(database);
        var key = fixture.NewKey();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var ct = limit.Token;
        var created = AssertCommand(await fixture.ExecuteAsync(key, ct: ct), IdempotentEquipmentOutcome.Created);
        var replayed = AssertCommand(await fixture.ExecuteAsync(key, ct: ct), IdempotentEquipmentOutcome.Replayed);
        Assert.Equal(created, replayed);
        Assert.Equal(fixture.Pilot.TargetActor, created.Evidence.Actor);
        Assert.NotNull(await fixture.ConfirmAsync(created, ct));
        await AssertCommittedCountsAsync(fixture.Pilot, 1, ct);

        await using var writer = fixture.Pilot.CreateContext();
        var immutable = await Assert.ThrowsAsync<PostgresException>(() => writer.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE step5d_idempotency.command_ledger SET asset_id={Guid.NewGuid()} WHERE command_id={created.CommandId}
            """, ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, immutable.SqlState);
        Assert.Equal("command_ledger_immutable", immutable.ConstraintName);
        Assert.NotNull(await fixture.ConfirmAsync(created, ct));

        await using var observer = await OpenObserverAsync(fixture.Pilot, ct);
        Assert.Equal(1L, await ReadAsync<long>(observer, """
            SELECT count(*) FROM maintenance."AuditEvents" e
            WHERE e."ActorAccountId"=$1 AND e."EventKind"=1
                AND e."DatabaseTransactionId"<>$2::xid8
                AND NOT EXISTS (SELECT 1 FROM maintenance."AuditEvents" related
                    WHERE related."DatabaseTransactionId"=e."DatabaseTransactionId" AND related."Id"<>e."Id")
            """, ct, fixture.Pilot.TargetActor.AccountId, created.Evidence.Registration.TransactionId.ToString(CultureInfo.InvariantCulture)));
        output.WriteLine("I01/I02: one committed command and equipment bundle. The replay kept the original result and recorded only its own actor validation.");
    }

    [Fact]
    public async Task I12_DeferredAuditFailureRollsBackCommandReceiptAndEquipment()
    {
        await using var fixture = await EquipmentRegistrationIdempotencyTestSupport.CreateAsync(database);
        await fixture.Pilot.SuppressRequiredInstallationMutationAuditAsync();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var ct = limit.Token;
        RaceTransaction? staged = null;
        var fault = await Assert.ThrowsAsync<PostgresException>(() => fixture.ExecuteAsync(fixture.NewKey(),
            afterReservation: (transaction, _) => { staged = transaction; return Task.CompletedTask; }, ct: ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, fault.SqlState);
        Assert.Equal("Record responsibility and audit must commit atomically.", fault.MessageText);
        await AssertAbortedAsync(fixture.Pilot, Assert.IsType<RaceTransaction>(staged), ct);
        await AssertCommittedCountsAsync(fixture.Pilot, 0, ct);
    }

    [Fact]
    public async Task I12_IncompleteReservationCannotCommit()
    {
        await using var fixture = await EquipmentRegistrationIdempotencyTestSupport.CreateAsync(database);
        await using var writer = fixture.Pilot.CreateContext();
        var actor = fixture.Pilot.TargetActor;
        var scoped = new ScopedEquipmentCommand(fixture.Pilot.TerminalId, fixture.Pilot.LocationId, actor,
            CreateAndInstallPhysicalAssetTestSupport.Operation, CreateAndInstallPhysicalAssetTestSupport.DirectRegistration);
        var identity = Assert.IsType<EquipmentCommandIdentity>(EquipmentRegistrationIdempotencyTestSupport.Identify(scoped, fixture.NewKey()));
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var ct = limit.Token;
        string? xid = null;
        var error = await Assert.ThrowsAsync<PostgresException>(() => new RecordAuditTransaction(writer, new TestActor(actor)).ExecuteAsync(async token =>
        {
            Assert.NotNull(await EquipmentRegistrationCommandLedger.TryReserveAsync(writer, identity, actor, token));
            xid = await writer.Database.SqlQueryRaw<string>("""SELECT pg_current_xact_id()::text AS "Value" """).SingleAsync(token);
        }, cancellationToken: ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Equal("command_ledger_complete", error.ConstraintName);
        await using var observer = await OpenObserverAsync(fixture.Pilot, ct);
        Assert.Equal("aborted", await ReadAsync<string>(observer, "SELECT pg_xact_status($1::xid8)", ct, Assert.IsType<string>(xid)));
        await AssertCommittedCountsAsync(fixture.Pilot, 0, ct);
    }

    [Fact]
    public async Task I14_NewReservationCannotCommitUsingPreviousEquipment()
    {
        await using var fixture = await EquipmentRegistrationIdempotencyTestSupport.CreateAsync(database);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var ct = limit.Token;
        var previous = AssertCommand(await fixture.ExecuteAsync(fixture.NewKey(), ct: ct), IdempotentEquipmentOutcome.Created);
        var actor = previous.Evidence.Actor;
        var identity = previous.Identity with { KeyDigest = previous.Identity.PayloadDigest };
        Assert.NotEqual(previous.Identity.KeyDigest, identity.KeyDigest);
        await using var writer = fixture.Pilot.CreateContext();
        string? xid = null;
        var priorResult = previous.Evidence.Registration;
        var error = await Assert.ThrowsAsync<PostgresException>(() => new RecordAuditTransaction(writer, new TestActor(actor)).ExecuteAsync(async token =>
        {
            var commandId = Assert.IsType<Guid>(await EquipmentRegistrationCommandLedger.TryReserveAsync(writer, identity, actor, token));
            xid = await writer.Database.SqlQueryRaw<string>("""SELECT pg_current_xact_id()::text AS "Value" """).SingleAsync(token);
            await EquipmentSessionReceipt.AppendAsync(writer, actor, identity.Operation, priorResult.AssetId, priorResult.InstallationId, token);
            Assert.Equal(1, await writer.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE step5d_idempotency.command_ledger
                SET asset_id={priorResult.AssetId}, installation_id={priorResult.InstallationId},
                    opened_tree_version={previous.Evidence.OpenedTreeVersion}, opened_recorded_at_utc={previous.Evidence.OpenedRecordedAtUtc}
                WHERE command_id={commandId}
                """, token));
        }, cancellationToken: ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Equal("command_ledger_complete", error.ConstraintName);
        await using var observer = await OpenObserverAsync(fixture.Pilot, ct);
        Assert.Equal("aborted", await ReadAsync<string>(observer, "SELECT pg_xact_status($1::xid8)", ct, Assert.IsType<string>(xid)));
        Assert.NotNull(await fixture.ConfirmAsync(previous, ct));
        await AssertCommittedCountsAsync(fixture.Pilot, 1, ct);
    }

    [Fact]
    public async Task I13_I14_ExactCommandAndOriginalSessionAreRequiredInTheCommitSnapshot()
    {
        await using var fixture = await EquipmentRegistrationIdempotencyTestSupport.CreateAsync(database);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var ct = limit.Token;
        var previous = AssertCommand(await fixture.ExecuteAsync(fixture.NewKey(), ct: ct), IdempotentEquipmentOutcome.Created);
        var currentKey = fixture.NewKey();
        var current = AssertCommand(await fixture.ExecuteAsync(currentKey, ct: ct), IdempotentEquipmentOutcome.Created);
        var alternate = await fixture.Pilot.OpenSecondTargetSessionAsync();
        Assert.NotEqual(current.Evidence.Actor.SessionId, alternate.SessionId);

        Assert.NotNull(await fixture.ConfirmAsync(previous, ct));
        Assert.NotNull(await fixture.ConfirmAsync(current, ct));
        Assert.Null(await fixture.ConfirmAsync(current with { CommandId = Guid.NewGuid() }, ct));
        Assert.Null(await fixture.ConfirmAsync(current with { Identity = current.Identity with { KeyDigest = previous.Identity.PayloadDigest } }, ct));
        Assert.Null(await fixture.ConfirmAsync(current with { Identity = current.Identity with { PayloadDigest = previous.Identity.KeyDigest } }, ct));
        var wrongActorAuditId = Guid.NewGuid();
        Assert.Null(await fixture.ConfirmAsync(current with { ActorAuditId = wrongActorAuditId }, ct));
        Assert.Null(await fixture.ConfirmAsync(current with { ActorAuditId = previous.ActorAuditId }, ct));
        Assert.Null(await fixture.ConfirmAsync(current with { Evidence = current.Evidence with { Actor = alternate } }, ct));
        Assert.Null(await fixture.ConfirmAsync(current with { Evidence = previous.Evidence }, ct));

        // Hold the correct expected ledger row constant. Vary only the observed audit reference
        // supplied to the ledger verifier from the same read-only snapshot.
        foreach (var substitutedAuditId in new[] { wrongActorAuditId, previous.ActorAuditId })
        {
            var reachedLedger = false;
            var confirmation = await CreateAndInstallPhysicalAssetHttpsObserver.ConfirmAsync(fixture.Pilot, current.Evidence, ct,
                (db, actualAuditId, token) =>
                {
                    reachedLedger = true;
                    Assert.Equal(current.ActorAuditId, actualAuditId);
                    return EquipmentRegistrationCommandLedger.MatchesAsync(db, current, substitutedAuditId, token);
                });
            Assert.True(reachedLedger);
            Assert.Null(confirmation);
        }
        var replayLedgerCalls = 0;
        var unconfirmed = await fixture.ExecuteAsync(currentKey, beforeLedgerAccess: () => replayLedgerCalls++,
            substitutedActorAuditId: previous.ActorAuditId, ct: ct);
        Assert.Equal(3, replayLedgerCalls);
        Assert.Equal(new IdempotentEquipmentResult(IdempotentEquipmentOutcome.Unconfirmed), unconfirmed);
        await AssertCommittedCountsAsync(fixture.Pilot, 2, ct);
    }

    private static CommittedEquipmentCommand AssertCommand(IdempotentEquipmentResult response, IdempotentEquipmentOutcome outcome)
    {
        Assert.Equal(outcome, response.Outcome);
        return Assert.IsType<CommittedEquipmentCommand>(response.Command);
    }

    private static async Task AssertAbortedAsync(CreateAndInstallPhysicalAssetTestSupport pilot, RaceTransaction transaction, CancellationToken ct)
    {
        await using var observer = await OpenObserverAsync(pilot, ct);
        await WaitForBackendExitAsync(observer, transaction.Pid, ct);
        Assert.Equal("aborted", await ReadAsync<string>(observer, "SELECT pg_xact_status($1::xid8)", ct,
            transaction.Xid.ToString(CultureInfo.InvariantCulture)));
    }

    private static async Task AssertCommittedCountsAsync(CreateAndInstallPhysicalAssetTestSupport pilot, int commands, CancellationToken ct)
    {
        await using var observer = await OpenObserverAsync(pilot, ct);
        Assert.Equal((long)commands, await ReadAsync<long>(observer, "SELECT count(*) FROM step5d_idempotency.command_ledger", ct));
        Assert.Equal((long)commands, await ReadAsync<long>(observer, """SELECT count(*) FROM maintenance."PhysicalAssets" """, ct));
        Assert.Equal((long)commands, await ReadAsync<long>(observer, """
            SELECT count(*) FROM maintenance."AssetInstallations" WHERE "InstallationNumber"=1 AND "ClosedRecordedAtUtc" IS NULL
            """, ct));
        Assert.Equal((long)commands, await ReadAsync<long>(observer, """SELECT count(*) FROM maintenance."AssetInstallations" """, ct));
        Assert.Equal(commands * 2L, await ReadAsync<long>(observer, """
            SELECT count(*) FROM maintenance."RecordResponsibilities" WHERE "TargetAssetId" IS NOT NULL OR "TargetInstallationId" IS NOT NULL
            """, ct));
        Assert.Equal(commands * 4L, await ReadAsync<long>(observer, """
            SELECT count(*) FROM maintenance."AuditEvents" WHERE "TargetAssetId" IS NOT NULL OR "TargetInstallationId" IS NOT NULL
            """, ct));
        Assert.Equal(commands * 5L, await ReadAsync<long>(observer, """
            SELECT count(*) FROM maintenance."AuditEvents" a JOIN step5d_idempotency.command_ledger c ON a."DatabaseTransactionId"=c.transaction_id
                AND a."CorrelationId"=c.correlation_id
            """, ct));
        Assert.Equal((long)commands, await ReadAsync<long>(observer, "SELECT count(*) FROM step5c_evidence.equipment_session_receipt", ct));
    }

    private sealed record TestActor(RecordActorSession Current) : IRecordActorContext;
}
