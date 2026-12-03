using System.Globalization;
using System.Net;
using MegaMaintenance.Application.Records;
using MegaMaintenance.Domain.Records;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using static MegaMaintenance.IntegrationTests.CreateAndInstallPhysicalAssetRaceTestSupport;

namespace MegaMaintenance.IntegrationTests;

public sealed partial class CreateAndInstallPhysicalAssetHttpsTests
{
    [Fact]
    public async Task S02_S08_S10_DifferentA2SessionOfSameAccountWithMatchingDeadlineCannotConfirmCommit()
    {
        RecordActorSession? secondSession = null;
        var controls = new EquipmentHttpsControls
        {
            TransformEvidence = evidence => evidence with { Actor = Assert.IsType<RecordActorSession>(secondSession) }
        };
        await using var host = await CreateAndInstallPhysicalAssetHttpsTestSupport.CreateAsync(database, controls);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var ct = deadline.Token;
        var originalSession = host.Pilot.TargetActor;
        secondSession = await host.Pilot.OpenSecondTargetSessionAsync();
        Assert.Equal(originalSession.AccountId, secondSession.AccountId);
        Assert.NotEqual(originalSession.SessionId, secondSession.SessionId);

        await using var observer = await OpenObserverAsync(host.Pilot, ct);
        // Synthetic setup only: both independently issued and validated HTTPS sessions are still active.
        await using (var align = new NpgsqlCommand("""
            UPDATE public."UserSessions" AS other SET "IdleExpiresAtUtc"=least(original."IdleExpiresAtUtc", original."AbsoluteExpiresAtUtc")
            FROM public."UserSessions" AS original
            WHERE original."Id"=$1 AND other."Id"=$2 AND original."UserId"=other."UserId"
            """, observer))
        {
            align.Parameters.AddWithValue(originalSession.SessionId);
            align.Parameters.AddWithValue(secondSession.SessionId);
            Assert.Equal(1, await align.ExecuteNonQueryAsync(ct));
        }
        var sharedDeadline = await ReadAsync<DateTime>(observer, """
            SELECT min(least(s."IdleExpiresAtUtc",s."AbsoluteExpiresAtUtc"))
            FROM public."UserSessions" s JOIN public."AspNetUsers" u ON u."Id"=s."UserId"
            WHERE u."Id"=$1 AND s."Id" IN ($2,$3) AND s."RevokedAtUtc" IS NULL
                AND s."SecurityStampAtIssue"=u."SecurityStamp" AND least(s."IdleExpiresAtUtc",s."AbsoluteExpiresAtUtc")>clock_timestamp()
            HAVING count(*)=2 AND count(DISTINCT least(s."IdleExpiresAtUtc",s."AbsoluteExpiresAtUtc"))=1
            """, ct, originalSession.AccountId, originalSession.SessionId, secondSession.SessionId);

        using var response = await host.SendAsync(await host.GetCsrfAsync(), body: CreateAndInstallPhysicalAssetTestSupport.DirectRegistration, ct: ct);
        var actual = Assert.IsType<EquipmentCommitEvidence>(controls.Evidence);
        Assert.Equal(originalSession, actual.Actor);
        Assert.Equal(sharedDeadline, actual.ActorValidUntilUtc);
        Assert.True(controls.CommitReturned);
        Assert.True(controls.ObserverAttempted);
        Assert.Equal(1, controls.Attempts);
        var durable = await CreateAndInstallPhysicalAssetHttpsObserver.ConfirmAsync(host.Pilot, actual, ct);
        Assert.NotNull(durable);
        output.WriteLine($"S02/S08: two genuine HTTPS A2 sessions, same account and deadline, original writer committed; substituted session produced HTTP {(int)response.StatusCode}.");
        await AssertUnconfirmedReceiptResponseAsync(response, ct);
        Assert.False(controls.ObserverConfirmed);
        Assert.False(controls.SuccessStarted);
        Assert.Null(await CreateAndInstallPhysicalAssetHttpsObserver.ConfirmAsync(host.Pilot, actual with { Actor = secondSession }, ct));
        await AssertSessionReceiptCountAsync(host.Pilot, 1, ct);
        await CreateAndInstallPhysicalAssetTests.AssertCommittedEquipmentAsync(host.Pilot, actual.Registration);
    }

    public enum SessionEvidenceFault { DifferentActor, Missing, Transaction, Correlation }

    [Theory]
    [InlineData(SessionEvidenceFault.DifferentActor)]
    [InlineData(SessionEvidenceFault.Missing)]
    [InlineData(SessionEvidenceFault.Transaction)]
    [InlineData(SessionEvidenceFault.Correlation)]
    public async Task S03_S06_MissingOrMismatchedSessionReceiptRejectsCommittedRegistration(SessionEvidenceFault fault)
    {
        RecordActorSession? differentActor = null;
        ulong otherTransaction = 0;
        var otherCorrelation = Guid.NewGuid();
        EquipmentCommitEvidence Substitute(EquipmentCommitEvidence evidence) => fault switch
        {
            SessionEvidenceFault.DifferentActor => evidence with { Actor = Assert.IsType<RecordActorSession>(differentActor) },
            SessionEvidenceFault.Transaction => evidence with { Registration = evidence.Registration with { TransactionId = otherTransaction } },
            SessionEvidenceFault.Correlation => evidence with { Registration = evidence.Registration with { CorrelationId = otherCorrelation } },
            _ => evidence
        };
        var controls = new EquipmentHttpsControls { OmitSessionReceipt = fault == SessionEvidenceFault.Missing, TransformEvidence = Substitute };
        await using var host = await CreateAndInstallPhysicalAssetHttpsTestSupport.CreateAsync(database, controls);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var ct = deadline.Token;
        differentActor = host.Pilot.OperatorActor;
        Assert.NotEqual(host.Pilot.TargetActor.AccountId, differentActor.AccountId);
        await using var observer = await OpenObserverAsync(host.Pilot, ct);
        if (fault == SessionEvidenceFault.Transaction)
        {
            // This independent statement commits a different XID before the equipment request begins.
            otherTransaction = ulong.Parse(await ReadAsync<string>(observer, "SELECT pg_current_xact_id()::text", ct), CultureInfo.InvariantCulture);
            Assert.Equal("committed", await ReadAsync<string>(observer, "SELECT pg_xact_status($1::xid8)", ct,
                otherTransaction.ToString(CultureInfo.InvariantCulture)));
        }

        using var response = await host.SendAsync(await host.GetCsrfAsync(), body: CreateAndInstallPhysicalAssetTestSupport.DirectRegistration, ct: ct);
        await AssertUnconfirmedReceiptResponseAsync(response, ct);
        Assert.True(controls.CommitReturned);
        Assert.True(controls.ObserverAttempted);
        Assert.False(controls.ObserverConfirmed);
        Assert.False(controls.SuccessStarted);
        Assert.Equal(1, controls.Attempts);
        var actual = Assert.IsType<EquipmentCommitEvidence>(controls.Evidence);
        var substituted = Substitute(actual);
        Assert.Null(await CreateAndInstallPhysicalAssetHttpsObserver.ConfirmAsync(host.Pilot, substituted, ct));
        if (!controls.OmitSessionReceipt)
        {
            Assert.NotNull(await CreateAndInstallPhysicalAssetHttpsObserver.ConfirmAsync(host.Pilot, actual, ct));
            await AssertReceiptRejectsAsync(host.Pilot, actual, substituted, ct);
        }
        await AssertSessionReceiptCountAsync(host.Pilot, controls.OmitSessionReceipt ? 0 : 1, ct);
        await CreateAndInstallPhysicalAssetTests.AssertCommittedEquipmentAsync(host.Pilot, actual.Registration);
    }

    [Fact]
    public async Task S07_PreviousSuccessfulReceiptCannotPublishNewEquipment()
    {
        EquipmentCommitEvidence? previous = null;
        var controls = new EquipmentHttpsControls { TransformEvidence = evidence => previous ?? evidence };
        await using var host = await CreateAndInstallPhysicalAssetHttpsTestSupport.CreateAsync(database, controls);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var ct = deadline.Token;
        var csrf = await host.GetCsrfAsync();
        using var first = await host.SendAsync(csrf, ct: ct);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        previous = Assert.IsType<EquipmentCommitEvidence>(controls.Evidence);
        Assert.NotNull(await CreateAndInstallPhysicalAssetHttpsObserver.ConfirmAsync(host.Pilot, previous, ct));

        using var second = await host.SendAsync(csrf, ct: ct);
        await AssertUnconfirmedReceiptResponseAsync(second, ct);
        var current = Assert.IsType<EquipmentCommitEvidence>(controls.Evidence);
        Assert.NotEqual(previous.Registration.AssetId, current.Registration.AssetId);
        Assert.NotEqual(previous.Registration.InstallationId, current.Registration.InstallationId);
        Assert.NotEqual(previous.Registration.TransactionId, current.Registration.TransactionId);
        Assert.NotEqual(previous.Registration.CorrelationId, current.Registration.CorrelationId);
        // An exact replay still identifies the old commit. A hybrid must not attest the new equipment.
        var hybrid = current with
        {
            Registration = current.Registration with
            {
                TransactionId = previous.Registration.TransactionId,
                CorrelationId = previous.Registration.CorrelationId
            }
        };
        Assert.Null(await CreateAndInstallPhysicalAssetHttpsObserver.ConfirmAsync(host.Pilot, hybrid, ct));
        await AssertReceiptRejectsAsync(host.Pilot, previous, hybrid, ct);
        Assert.NotNull(await CreateAndInstallPhysicalAssetHttpsObserver.ConfirmAsync(host.Pilot, current, ct));
        Assert.Equal(2, controls.Attempts);
        await AssertSessionReceiptCountAsync(host.Pilot, 2, ct);
        await using var observer = await OpenObserverAsync(host.Pilot, ct);
        Assert.Equal(2L, await ReadAsync<long>(observer, """SELECT count(*) FROM maintenance."PhysicalAssets" """, ct));
        Assert.Equal(2L, await ReadAsync<long>(observer, """SELECT count(*) FROM maintenance."AssetInstallations" """, ct));
    }

    private static async Task AssertReceiptRejectsAsync(CreateAndInstallPhysicalAssetTestSupport pilot,
        EquipmentCommitEvidence valid, EquipmentCommitEvidence substituted, CancellationToken ct)
    {
        // Exercise the receipt lookup itself even when the full observer would reject at an earlier audit check.
        await using var reader = pilot.CreateContext();
        var actorProofId = await reader.AuditEvents.Where(row => row.CorrelationId == valid.Registration.CorrelationId
            && row.EventKind == AuditEventKind.ActorValidated).Select(row => row.Id).SingleAsync(ct);
        Assert.True(await EquipmentSessionReceipt.MatchesAsync(reader, valid, actorProofId, ct));
        Assert.False(await EquipmentSessionReceipt.MatchesAsync(reader, substituted, actorProofId, ct));
    }

    private static async Task AssertUnconfirmedReceiptResponseAsync(HttpResponseMessage response, CancellationToken ct)
    {
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Null(response.Headers.RetryAfter);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(ct));
    }

    private static async Task AssertSessionReceiptCountAsync(CreateAndInstallPhysicalAssetTestSupport pilot, long count, CancellationToken ct)
    {
        await using var observer = await OpenObserverAsync(pilot, ct);
        Assert.Equal(count, await ReadAsync<long>(observer, "SELECT count(*) FROM step5c_evidence.equipment_session_receipt", ct));
    }
}
