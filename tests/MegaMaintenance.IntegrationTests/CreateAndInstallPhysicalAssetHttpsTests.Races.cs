using System.Globalization;
using System.Net;
using System.Text.Json;
using Npgsql;
using static MegaMaintenance.IntegrationTests.CreateAndInstallPhysicalAssetRaceTests;
using static MegaMaintenance.IntegrationTests.CreateAndInstallPhysicalAssetRaceTestSupport;

namespace MegaMaintenance.IntegrationTests;

public sealed partial class CreateAndInstallPhysicalAssetHttpsTests
{
    private static readonly TimeSpan HttpsRaceDeadline = TimeSpan.FromSeconds(40);
    private static readonly TimeSpan HttpsGateTimeout = TimeSpan.FromSeconds(45);

    [Fact]
    public async Task C15_SessionRevokedAfterHttpsAuthenticationIsRejectedByTheBusinessTransaction()
    {
        using var beforeWrites = new HttpsRaceGate();
        var controls = new EquipmentHttpsControls { BeforeWrites = beforeWrites.PauseAsync };
        await using var host = await CreateAndInstallPhysicalAssetHttpsTestSupport.CreateAsync(database, controls);
        var csrf = await host.GetCsrfAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var ct = deadline.Token;
        var pending = host.SendAsync(csrf, ct: ct);
        try
        {
            await WaitAtHttpsGateAsync(beforeWrites.Reached, pending, ct);
            Assert.Equal(0, controls.Attempts);
            await host.Pilot.RevokeTargetSessionAsync();
            beforeWrites.Release();
            using var response = await pending.WaitAsync(ct);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Empty(await response.Content.ReadAsByteArrayAsync(ct));
            Assert.Equal(1, controls.Attempts);
            Assert.False(controls.CommitReturned);
            Assert.False(controls.ObserverAttempted);
            Assert.Null(controls.Evidence);
            await CreateAndInstallPhysicalAssetTests.AssertNoEquipmentAsync(host.Pilot);
            output.WriteLine("C15: A2 and CSRF passed in Kestrel, session revocation committed before the writer started, and the business transaction rejected that session.");
        }
        finally
        {
            beforeWrites.Release();
            await deadline.CancelAsync();
            await DrainHttpsRaceAsync(pending);
        }
    }

    [Fact]
    public async Task C15_RevocationFirstBlocksHttpsRegistrationUntilTheGrantCascadeCommits()
    {
        const string revokeApplication = "step5c-revoke-first";
        var controls = new EquipmentHttpsControls();
        using var revokeGate = new RaceGate(HttpsGateTimeout);
        await using var host = await CreateAndInstallPhysicalAssetHttpsTestSupport.CreateAsync(database, controls,
            revocation: new(revokeApplication, revokeGate));
        var csrf = await host.GetCsrfAsync();
        using var deadline = new CancellationTokenSource(HttpsRaceDeadline);
        var ct = deadline.Token;
        var pilot = host.Pilot;
        await using var observer = await OpenObserverAsync(pilot, ct);
        var revoke = pilot.RevokeGrantAsync(ct);
        Task<HttpResponseMessage>? registration = null;
        var writerStarted = false;
        try
        {
            await WaitAtHttpsGateAsync(revokeGate.Reached, revoke, ct);
            var holder = await revokeGate.Reached;
            registration = host.SendAsync(csrf, ct: ct);
            using var observation = StartHttpsObservation(ct);
            var writerPid = await WaitForBackendAsync(observer, EquipmentHttpsControls.WriteApplicationName, observation.Token);
            writerStarted = true;
            var blocking = await WaitForBlockAsync(observer, writerPid, holder.Pid, observation.Token);
            Assert.False(registration.IsCompleted);
            await AssertDirectGrantStateAsync(observer, pilot, live: true, ct);
            await CreateAndInstallPhysicalAssetTests.AssertNoEquipmentAsync(pilot);

            revokeGate.Release();
            await revoke.WaitAsync(ct);
            using var response = await registration.WaitAsync(ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            await controls.Finished.Task.WaitAsync(ct);
            Assert.Equal(1, controls.Attempts);
            Assert.False(controls.CommitReturned);
            await AssertDirectGrantStateAsync(observer, pilot, live: false, ct);
            await AssertHttpsRevocationAuditAsync(observer, pilot, holder.Xid, ct);
            await CreateAndInstallPhysicalAssetTests.AssertNoEquipmentAsync(pilot);
            output.WriteLine($"C15 revocation-first over HTTPS. {blocking}. HTTP 404 after grant cascade and no persisted equipment writes.");
        }
        finally
        {
            revokeGate.Release();
            await deadline.CancelAsync();
            await DrainHttpsRaceAsync(revoke);
            if (registration is not null)
                await DrainHttpsRaceAsync(registration);
            if (writerStarted)
                await DrainHttpsRaceAsync(controls.Finished.Task);
        }
    }

    [Fact]
    public async Task C16_RegistrationFirstHoldsTheGrantUntilHttpsRegistrationCanCommit()
    {
        const string revokeApplication = "step5c-register-first-revoke";
        using var commitGate = new HttpsRaceGate();
        using var revokeGate = new RaceGate(HttpsGateTimeout);
        var controls = new EquipmentHttpsControls { BeforeCommit = (_, token) => commitGate.PauseAsync(token) };
        await using var host = await CreateAndInstallPhysicalAssetHttpsTestSupport.CreateAsync(database, controls,
            revocation: new(revokeApplication, revokeGate));
        var csrf = await host.GetCsrfAsync();
        using var deadline = new CancellationTokenSource(HttpsRaceDeadline);
        var ct = deadline.Token;
        var pilot = host.Pilot;
        await using var observer = await OpenObserverAsync(pilot, ct);
        var registration = host.SendAsync(csrf, ct: ct);
        Task? revoke = null;
        try
        {
            await WaitAtHttpsGateAsync(commitGate.Reached, registration, ct);
            var evidence = Assert.IsType<EquipmentCommitEvidence>(controls.Evidence);
            revoke = pilot.RevokeGrantAsync(ct);
            using var observation = StartHttpsObservation(ct);
            var revokePid = await WaitForBackendAsync(observer, revokeApplication, observation.Token);
            var blocking = await WaitForBlockAsync(observer, revokePid, evidence.WriterPid, observation.Token);
            Assert.False(registration.IsCompleted);
            Assert.False(revoke.IsCompleted);
            await AssertDirectGrantStateAsync(observer, pilot, live: true, ct);
            await CreateAndInstallPhysicalAssetTests.AssertNoEquipmentAsync(pilot);

            commitGate.Release();
            using var response = await registration.WaitAsync(ct);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            Assert.Equal(evidence.Registration.AssetId, body.RootElement.GetProperty("assetId").GetGuid());
            Assert.Equal(evidence.Registration.InstallationId, body.RootElement.GetProperty("installationId").GetGuid());
            await controls.Finished.Task.WaitAsync(ct);
            Assert.True(controls.ObserverConfirmed);
            Assert.Equal(1, controls.Attempts);

            await WaitAtHttpsGateAsync(revokeGate.Reached, revoke, ct);
            var revocation = await revokeGate.Reached;
            Assert.Equal(revokePid, revocation.Pid);
            Assert.NotEqual(evidence.Registration.TransactionId, revocation.Xid);
            revokeGate.Release();
            await revoke.WaitAsync(ct);
            await AssertDirectGrantStateAsync(observer, pilot, live: false, ct);
            await AssertHttpsRevocationAuditAsync(observer, pilot, revocation.Xid, ct);
            using var next = await host.SendAsync(csrf, ct: ct);
            Assert.Equal(HttpStatusCode.NotFound, next.StatusCode);
            Assert.NotNull(await CreateAndInstallPhysicalAssetHttpsObserver.ConfirmAsync(pilot, evidence, ct));
            Assert.Equal(1L, await ReadAsync<long>(observer, """SELECT count(*) FROM maintenance."PhysicalAssets" """, ct));
            Assert.Equal(5L, await ReadAsync<long>(observer, """
                SELECT count(*) FROM maintenance."AuditEvents" WHERE "ActorAccountId"=$1
                """, ct, evidence.Actor.AccountId));
            output.WriteLine($"C16 registration-first over HTTPS. {blocking}. HTTP 201 for the committed equipment. A fresh request after the grant cascade returned HTTP 404.");
        }
        finally
        {
            commitGate.Release();
            revokeGate.Release();
            await deadline.CancelAsync();
            await DrainHttpsRaceAsync(registration);
            if (revoke is not null)
                await DrainHttpsRaceAsync(revoke);
            if (commitGate.Reached.IsCompleted)
                await DrainHttpsRaceAsync(controls.Finished.Task);
        }
    }

    private static CancellationTokenSource StartHttpsObservation(CancellationToken ct)
    {
        // Identifying the backend and observing its lock share one budget, inside the HTTP and gate deadlines.
        var observation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        observation.CancelAfter(TimeSpan.FromSeconds(15));
        return observation;
    }

    private static async Task AssertHttpsRevocationAuditAsync(NpgsqlConnection observer,
        CreateAndInstallPhysicalAssetTestSupport pilot, ulong xid, CancellationToken ct)
    {
        var correlation = await ReadAsync<Guid>(observer, """
            SELECT "CorrelationId" FROM maintenance."AuditEvents"
            WHERE "EventKind"=13 AND "TargetTerminalGrantId"=$1 AND "DatabaseTransactionId"::text=$2
            """, ct, pilot.TerminalGrantId, xid.ToString(CultureInfo.InvariantCulture));
        await AssertCommittedAuthorityRevokeAsync(observer, pilot, new(correlation, xid), ct);
    }

    public enum HttpsAbortPhase { BeforeWrites, BeforeCommit, BeforePublish }

    [Theory]
    [InlineData(HttpsAbortPhase.BeforeWrites)]
    [InlineData(HttpsAbortPhase.BeforeCommit)]
    [InlineData(HttpsAbortPhase.BeforePublish)]
    public async Task C15_C16_ClientDisconnectPreservesOnlyConfirmedCommits(HttpsAbortPhase phase)
    {
        using var gate = new HttpsRaceGate();
        var controls = new EquipmentHttpsControls
        {
            BeforeWrites = phase == HttpsAbortPhase.BeforeWrites ? gate.PauseAsync : null,
            BeforeCommit = phase == HttpsAbortPhase.BeforeCommit ? (_, token) => gate.PauseAsync(token) : null,
            BeforePublish = phase == HttpsAbortPhase.BeforePublish ? (_, token) => gate.PauseAsync(token) : null
        };
        await using var host = await CreateAndInstallPhysicalAssetHttpsTestSupport.CreateAsync(database, controls);
        var csrf = await host.GetCsrfAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var ct = deadline.Token;
        await using var observer = await OpenObserverAsync(host.Pilot, ct);
        using var clientCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var request = host.SendAsync(csrf, ct: clientCancellation.Token);
        try
        {
            await WaitAtHttpsGateAsync(gate.Reached, request, ct);
            Assert.False(request.IsCompleted);
            var committed = phase == HttpsAbortPhase.BeforePublish;
            Assert.Equal(committed, controls.CommitReturned);
            Assert.Equal(committed, controls.ObserverConfirmed);
            Assert.Equal(phase == HttpsAbortPhase.BeforeWrites ? 0 : 1, controls.Attempts);
            string? xid = null;
            if (phase == HttpsAbortPhase.BeforeWrites)
            {
                Assert.Null(controls.Evidence);
            }
            else
            {
                var evidence = Assert.IsType<EquipmentCommitEvidence>(controls.Evidence);
                xid = evidence.Registration.TransactionId.ToString(CultureInfo.InvariantCulture);
                Assert.Equal(committed ? "committed" : "in progress", await ReadAsync<string>(observer,
                    "SELECT pg_catalog.pg_xact_status(CAST($1 AS xid8))", ct, xid));
            }

            if (committed)
                Assert.NotNull(await CreateAndInstallPhysicalAssetHttpsObserver.ConfirmAsync(host.Pilot, controls.Evidence!, ct));
            else
                await CreateAndInstallPhysicalAssetTests.AssertNoEquipmentAsync(host.Pilot);
            await AssertSessionReceiptCountAsync(host.Pilot, committed ? 1 : 0, ct);

            await clientCancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
            // The gate still waits on Kestrel's RequestAborted. Finished proves that the server
            // processed the transport disconnect and completed transaction cleanup.
            await controls.Finished.Task.WaitAsync(ct);
            Assert.True(controls.ClientAborted);
            Assert.Equal(committed, controls.CommitReturned);
            Assert.Equal(committed, controls.ObserverConfirmed);
            Assert.Equal(phase == HttpsAbortPhase.BeforeWrites ? 0 : 1, controls.Attempts);

            if (committed)
            {
                Assert.NotNull(await CreateAndInstallPhysicalAssetHttpsObserver.ConfirmAsync(host.Pilot, controls.Evidence!, ct));
            }
            else
            {
                if (xid is not null)
                    Assert.Equal("aborted", await ReadAsync<string>(observer,
                        "SELECT pg_catalog.pg_xact_status(CAST($1 AS xid8))", ct, xid));
                await CreateAndInstallPhysicalAssetTests.AssertNoEquipmentAsync(host.Pilot);
            }
            await AssertSessionReceiptCountAsync(host.Pilot, committed ? 1 : 0, ct);
            output.WriteLine($"C15/C16 phase={phase}. Kestrel observed client disconnect before response headers; confirmed commit={committed}, writer attempts={controls.Attempts}.");
        }
        finally
        {
            await clientCancellation.CancelAsync();
            gate.Release();
            await DrainHttpsRaceAsync(request);
            if (gate.Reached.IsCompleted)
                await DrainHttpsRaceAsync(controls.Finished.Task);
        }
    }

    private static async Task WaitAtHttpsGateAsync(Task reached, Task operation, CancellationToken ct)
    {
        if (await Task.WhenAny(reached, operation).WaitAsync(ct) == operation)
        {
            await operation;
            Assert.Fail("The race operation completed before reaching its synchronization gate.");
        }
        await reached;
    }

    private static async Task DrainHttpsRaceAsync(Task operation)
    {
        // Normal assertions observe the outcome. Cleanup must preserve any earlier assertion failure.
        try
        {
            await operation.WaitAsync(TimeSpan.FromSeconds(20));
            if (operation is Task<HttpResponseMessage> response)
                (await response).Dispose();
        }
        catch (Exception) when (operation.IsCompleted) { }
    }

    private sealed class HttpsRaceGate : IDisposable
    {
        private readonly TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource resume = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task Reached => reached.Task;

        internal async Task PauseAsync(CancellationToken ct)
        {
            Assert.True(reached.TrySetResult());
            await resume.Task.WaitAsync(HttpsGateTimeout, ct);
        }

        internal void Release() => resume.TrySetResult();
        public void Dispose() => Release();
    }
}
