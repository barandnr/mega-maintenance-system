using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Npgsql;
using Xunit.Abstractions;
using static MegaMaintenance.IntegrationTests.CreateAndInstallPhysicalAssetRaceTestSupport;
using static MegaMaintenance.IntegrationTests.CreateAndInstallPhysicalAssetTests;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed partial class CreateAndInstallPhysicalAssetHttpsTests(IdentityDatabaseFixture database, ITestOutputHelper output)
{
    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task C01_C08_C10_FirstHttpsByteWaitsForCommitAndExactObserverConfirmation()
    {
        var beforeCommit = new PublicationGate();
        var beforeObserve = new PublicationGate();
        var controls = new EquipmentHttpsControls
        {
            BeforeCommit = beforeCommit.HoldAsync,
            BeforeObserve = beforeObserve.HoldAsync
        };
        await using var support = await CreateAndInstallPhysicalAssetHttpsTestSupport.CreateAsync(database, controls);
        var csrf = await support.GetCsrfAsync();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = limit.Token;
        using var client = new TcpClient(AddressFamily.InterNetwork);
        await client.ConnectAsync(IPAddress.Loopback, support.Address.Port, ct);
        await using var tls = new SslStream(client.GetStream());
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = support.Address.IdnHost }, ct);

        var uri = CreateAndInstallPhysicalAssetHttpsTestSupport.Path(support.Pilot.TerminalId, support.Pilot.LocationId);
        var equipment = CreateAndInstallPhysicalAssetHttpsTestSupport.ValidRequest with
        {
            DisplayName = "HTTPS registration test asset",
            Manufacturer = "HTTPS manufacturer",
            Model = "HTTPS model",
            SerialNumber = "HTTPS-759"
        };
        using var request = CreateAndInstallPhysicalAssetHttpsTestSupport.NewRequest(support.Pilot.TerminalId, support.Pilot.LocationId, csrf, equipment);
        var body = await request.Content!.ReadAsByteArrayAsync(ct);
        var cookie = support.Cookies.GetCookieHeader(new Uri(support.Address, uri));
        var headers = FormattableString.Invariant($"POST {uri} HTTP/1.1\r\nHost: {support.Address.Authority}\r\nCookie: {cookie}\r\nX-CSRF-TOKEN: {csrf}\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        await tls.WriteAsync(Encoding.ASCII.GetBytes(headers), ct);
        await tls.WriteAsync(body, ct);
        var firstBuffer = new byte[1];
        var firstByte = tls.ReadAsync(firstBuffer.AsMemory(), ct).AsTask();

        try
        {
            var staged = await beforeCommit.Arrived.Task.WaitAsync(ct);
            await using var observer = await OpenObserverAsync(support.Pilot, ct);
            Assert.NotEqual(observer.ProcessID, staged.WriterPid);
            Assert.Equal("in progress", await ReadAsync<string>(observer,
                "SELECT pg_xact_status($1::xid8)", ct, staged.Registration.TransactionId.ToString(CultureInfo.InvariantCulture)));
            await AssertNoEquipmentAsync(support.Pilot);
            Assert.False(firstByte.IsCompleted);
            Assert.False(controls.SuccessStarted);
            beforeCommit.Release();

            var committed = await beforeObserve.Arrived.Task.WaitAsync(ct);
            Assert.Equal(staged, committed);
            Assert.True(controls.CommitReturned);
            Assert.False(controls.ObserverAttempted);
            var confirmed = await CreateAndInstallPhysicalAssetHttpsObserver.ConfirmAsync(support.Pilot, committed, ct);
            Assert.NotNull(confirmed);
            Assert.True(await ReadAsync<bool>(observer, """
                SELECT EXISTS(SELECT 1 FROM maintenance."PhysicalAssets" WHERE "Id"=$1 AND "DisplayName"=$2
                    AND "Manufacturer"=$3 AND "Model"=$4 AND "SerialNumberPresence"=$5 AND "SerialNumber"=$6)
                """, ct, confirmed.AssetId, equipment.DisplayName!, equipment.Manufacturer!, equipment.Model!,
                (short)equipment.SerialNumberPresence!.Value, equipment.SerialNumber!));
            Assert.False(firstByte.IsCompleted);
            Assert.False(controls.SuccessStarted);
            beforeObserve.Release();

            Assert.Equal(1, await firstByte.WaitAsync(ct));
            using var rest = new StreamReader(tls, Encoding.UTF8, leaveOpen: true);
            var wire = (char)firstBuffer[0] + await rest.ReadToEndAsync(ct);
            var parts = wire.Split("\r\n\r\n", 2, StringSplitOptions.None);
            Assert.Equal(2, parts.Length);
            Assert.StartsWith("HTTP/1.1 201 ", parts[0], StringComparison.Ordinal);
            Assert.Contains("Cache-Control: no-store", parts[0], StringComparison.OrdinalIgnoreCase);
            using var json = JsonDocument.Parse(parts[1]);
            var fields = json.RootElement.EnumerateObject().Select(field => field.Name).Order().ToArray();
            Assert.Equal(["assetId", "installationId", "locationId", "openedRecordedAtUtc", "terminalId"], fields);
            var received = json.RootElement.Deserialize<EquipmentRegistrationResponse>(WireJson);
            Assert.Equal(confirmed, received);
            Assert.True(controls.ObserverConfirmed);
            Assert.True(controls.SuccessStarted);
            Assert.False(controls.PrematureSuccessStarted);
            Assert.Equal(1, controls.Attempts);
            await AssertSessionReceiptCountAsync(support.Pilot, 1, ct);
            output.WriteLine($"C08–C10: TLS first byte pending while xid {staged.Registration.TransactionId} was in progress and while committed but observer-gated; exact HTTP 201 followed both barriers.");
        }
        finally
        {
            beforeCommit.Release();
            beforeObserve.Release();
            await limit.CancelAsync();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task C11_C12_DatabaseRejectsInstallationOrCommitAndHttpsLeavesNoPartialRecords(bool commitFailure)
    {
        var controls = new EquipmentHttpsControls { StaleOpeningTree = !commitFailure };
        await using var support = await CreateAndInstallPhysicalAssetHttpsTestSupport.CreateAsync(database, controls);
        if (commitFailure) await support.Pilot.SuppressRequiredInstallationMutationAuditAsync();
        using var response = await support.SendAsync(await support.GetCsrfAsync());
        Assert.Equal(commitFailure ? HttpStatusCode.InternalServerError : HttpStatusCode.Conflict, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
        Assert.False(controls.CommitReturned);
        Assert.False(controls.ObserverAttempted);
        Assert.False(controls.SuccessStarted);
        Assert.Equal(1, controls.Attempts);
        var failure = Assert.IsType<PostgresException>(controls.WriteError);
        Assert.Equal(PostgresErrorCodes.CheckViolation, failure.SqlState);
        Assert.Equal(commitFailure ? "Record responsibility and audit must commit atomically." : "Stale location tree precondition.",
            failure.MessageText);
        if (commitFailure)
        {
            var staged = Assert.IsType<EquipmentCommitEvidence>(controls.Evidence);
            await using var observer = await support.Pilot.OpenObserverAsync();
            Assert.Equal("aborted", await ReadAsync<string>(observer, "SELECT pg_xact_status($1::xid8)", CancellationToken.None,
                staged.Registration.TransactionId.ToString(CultureInfo.InvariantCulture)));
        }
        else Assert.Null(controls.Evidence);
        await AssertNoEquipmentAsync(support.Pilot);
        await AssertSessionReceiptCountAsync(support.Pilot, 0, CancellationToken.None);
    }

    public enum PublicationFault { ObserverFailure, WrongInstallation, MissingAuditCorrelation, LostAcknowledgementSimulation }

    [Fact]
    public async Task C13_PostgresDisconnectDuringBlockedCommitLeavesThePublisherUnconfirmed()
    {
        var beforeCommit = new PublicationGate();
        var controls = new EquipmentHttpsControls { BeforeCommit = beforeCommit.HoldAsync };
        await using var support = await CreateAndInstallPhysicalAssetHttpsTestSupport.CreateAsync(database, controls);
        var csrf = await support.GetCsrfAsync();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var ct = limit.Token;
        await using var observer = await OpenObserverAsync(support.Pilot, ct);
        // Install only in the verified scratch database. As in the C2b fixture, this deferred
        // trigger makes the business transaction wait on a database lock during COMMIT.
        await HistoryTestSupport.ExecuteAsync(observer, """
            CREATE FUNCTION step5a_pilot.hold_equipment_commit() RETURNS trigger
            LANGUAGE plpgsql SET search_path=pg_catalog,pg_temp AS $fault$
            BEGIN PERFORM pg_advisory_xact_lock(882965134); RETURN NULL; END;
            $fault$;
            REVOKE ALL ON FUNCTION step5a_pilot.hold_equipment_commit() FROM PUBLIC;
            CREATE CONSTRAINT TRIGGER zz_step5c_hold_equipment_commit AFTER INSERT ON maintenance."PhysicalAssets"
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION step5a_pilot.hold_equipment_commit();
            """);
        await using var blocker = await OpenObserverAsync(support.Pilot, ct);
        await using var hold = await blocker.BeginTransactionAsync(ct);
        await HistoryTestSupport.ExecuteAsync(blocker, "SELECT pg_advisory_xact_lock(882965134)");
        var pending = support.SendAsync(csrf, ct: ct);
        try
        {
            await WaitAtHttpsGateAsync(beforeCommit.Arrived.Task, pending, ct);
            var staged = await beforeCommit.Arrived.Task;
            beforeCommit.Release();
            var blocking = await WaitForBlockAsync(observer, staged.WriterPid, blocker.ProcessID, ct, lockType: "advisory");
            Assert.False(pending.IsCompleted);
            Assert.Equal("in progress", await ReadAsync<string>(observer, "SELECT pg_xact_status($1::xid8)", ct,
                staged.Registration.TransactionId.ToString(CultureInfo.InvariantCulture)));
            // Exact PID, writer role, database, label, XID, statement and blocker all have to match.
            var writerRole = new NpgsqlConnectionStringBuilder(support.Pilot.ConnectionString).Username!;
            Assert.True(await ReadAsync<bool>(observer, """
                SELECT pg_terminate_backend(pid,5000) FROM pg_stat_activity
                WHERE pid=$1 AND datname=current_database() AND usename=$5
                    AND application_name=$2 AND backend_xid::text=$3 AND backend_type='client backend'
                    AND query ~* '^COMMIT[[:space:];]*$' AND pg_blocking_pids(pid)=ARRAY[$4]
                """, ct, staged.WriterPid, EquipmentHttpsControls.WriteApplicationName,
                unchecked((uint)staged.Registration.TransactionId).ToString(CultureInfo.InvariantCulture), blocker.ProcessID, writerRole));

            using var response = await pending.WaitAsync(ct);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Null(response.Headers.RetryAfter);
            Assert.Empty(await response.Content.ReadAsByteArrayAsync(ct));
            Assert.False(controls.CommitReturned);
            Assert.False(controls.ObserverAttempted);
            Assert.False(controls.SuccessStarted);
            Assert.Equal(1, controls.Attempts);
            await WaitForBackendExitAsync(observer, staged.WriterPid, ct);
            Assert.Equal("aborted", await ReadAsync<string>(observer, "SELECT pg_xact_status($1::xid8)", ct,
                staged.Registration.TransactionId.ToString(CultureInfo.InvariantCulture)));
            await AssertNoEquipmentAsync(support.Pilot);
            await AssertSessionReceiptCountAsync(support.Pilot, 0, ct);
            output.WriteLine($"C13: actual PostgreSQL connection termination during COMMIT. {blocking}. HTTP 503 without retry; the independent connection observed rollback.");
        }
        finally
        {
            beforeCommit.Release();
            await limit.CancelAsync();
            try
            {
                await DrainHttpsRaceAsync(pending);
                if (beforeCommit.Arrived.Task.IsCompletedSuccessfully)
                    await DrainHttpsRaceAsync(controls.Finished.Task);
            }
            finally { await hold.RollbackAsync(); }
        }
    }

    [Theory]
    [InlineData(PublicationFault.ObserverFailure)]
    [InlineData(PublicationFault.WrongInstallation)]
    [InlineData(PublicationFault.MissingAuditCorrelation)]
    [InlineData(PublicationFault.LostAcknowledgementSimulation)]
    public async Task C13_C14_UnconfirmedCommitNeverReturnsSuccessOrReplays(PublicationFault fault)
    {
        var simulated = fault == PublicationFault.LostAcknowledgementSimulation;
        var controls = new EquipmentHttpsControls
        {
            FailObserver = fault == PublicationFault.ObserverFailure,
            SimulateLostAcknowledgement = simulated,
            TransformEvidence = fault switch
            {
                PublicationFault.WrongInstallation => evidence => evidence with
                {
                    Registration = evidence.Registration with { InstallationId = Guid.NewGuid() }
                },
                PublicationFault.MissingAuditCorrelation => evidence => evidence with
                {
                    Registration = evidence.Registration with { CorrelationId = Guid.Empty }
                },
                _ => null
            }
        };
        await using var support = await CreateAndInstallPhysicalAssetHttpsTestSupport.CreateAsync(database, controls);
        using var response = await support.SendAsync(await support.GetCsrfAsync());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Null(response.Headers.RetryAfter);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(!simulated, controls.CommitReturned);
        Assert.Equal(!simulated, controls.ObserverAttempted);
        Assert.False(controls.ObserverConfirmed);
        Assert.False(controls.SuccessStarted);
        Assert.Equal(1, controls.Attempts);
        var staged = Assert.IsType<EquipmentCommitEvidence>(controls.Evidence);
        Assert.NotNull(await CreateAndInstallPhysicalAssetHttpsObserver.ConfirmAsync(support.Pilot, staged, CancellationToken.None));
        await using var observer = await support.Pilot.OpenObserverAsync();
        Assert.Equal(1L, await ReadAsync<long>(observer, """SELECT count(*) FROM maintenance."PhysicalAssets" """, CancellationToken.None));
        Assert.Equal(1L, await ReadAsync<long>(observer, """SELECT count(*) FROM maintenance."AssetInstallations" """, CancellationToken.None));
        await AssertSessionReceiptCountAsync(support.Pilot, 1, CancellationToken.None);
        if (simulated)
            output.WriteLine("C13: an interceptor threw after PostgreSQL committed; this was an acknowledgement simulation, not PostgreSQL socket loss.");
    }

    private sealed class PublicationGate
    {
        internal TaskCompletionSource<EquipmentCommitEvidence> Arrived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource resume = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal async Task HoldAsync(EquipmentCommitEvidence evidence, CancellationToken ct)
        {
            Assert.True(Arrived.TrySetResult(evidence));
            await resume.Task.WaitAsync(TimeSpan.FromSeconds(45), ct);
        }

        internal void Release() => resume.TrySetResult();
    }
}
