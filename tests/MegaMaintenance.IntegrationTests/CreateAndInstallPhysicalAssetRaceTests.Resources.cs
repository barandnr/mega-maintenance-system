using System.Data;
using MegaMaintenance.Application.Records;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using static MegaMaintenance.IntegrationTests.CreateAndInstallPhysicalAssetRaceTestSupport;

namespace MegaMaintenance.IntegrationTests;

public sealed partial class CreateAndInstallPhysicalAssetRaceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LocationHistoryWriterAndRegistrationPreserveTheAuthorizedCut(bool registrationFirst)
    {
        const string renamed = "Synthetic raced location rename";
        const string writerName = "step5b-b10-location-writer";
        await using var pilot = await CreateAndInstallPhysicalAssetTestSupport.CreateAsync(database);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = deadline.Token;
        await using var observer = await OpenObserverAsync(pilot, ct);
        var originalCut = await ReadLocationRaceHeadAsync(observer, pilot.TerminalId, ct);
        using var registrationGate = new RaceGate();
        using var writerGate = new RaceGate();
        var phaseToPause = registrationFirst ? RegistrationPhase.BeforeFinalCheck : RegistrationPhase.BeforeInstallation;
        var registrationHooks = new RegistrationRaceHooks("step5b-b10-registration", async (phase, connection, token) =>
        {
            if (phase != phaseToPause)
                return;
            await ReadAsync<string>(connection, "SELECT pg_catalog.set_config('lock_timeout','12s',true)", token);
            await registrationGate.PauseAsync(connection, token);
        });
        Task<EquipmentRegistration>? registration = null;
        Task? rename = null;
        try
        {
            if (registrationFirst)
            {
                registration = pilot.RegisterAsync(pilot.TerminalId, pilot.LocationId, race: registrationHooks, cancellationToken: ct);
                var registering = await WaitForResourceGateAsync(registrationGate, registration, ct);
                rename = RenameRaceLocationAsync(pilot, pilot.LocationId, renamed, writerName, writerGate, ct);
                var writerPid = await WaitForBackendAsync(observer, writerName, ct);
                AssertResourceBackends(observer.ProcessID, registering.Pid, writerPid);
                var blocked = await WaitForBlockAsync(observer, writerPid, registering.Pid, ct);
                Assert.Equal(originalCut, await ReadLocationRaceHeadAsync(observer, pilot.TerminalId, ct));

                registrationGate.Release();
                var registered = await registration;
                var writer = await WaitForResourceGateAsync(writerGate, rename, ct);
                Assert.Equal(writerPid, writer.Pid);
                Assert.NotEqual(registering.Xid, writer.Xid);
                writerGate.Release();
                await rename;

                Assert.Equal(originalCut, await ReadRaceInstallationCutAsync(observer, registered.InstallationId, ct));
                await CreateAndInstallPhysicalAssetTests.AssertCommittedEquipmentAsync(pilot, registered);
                output.WriteLine($"B10 registration-first. Location writer xid={writer.Xid} waited for registration xid={registering.Xid}. " +
                    $"The installation retained cut {originalCut}. {blocked}");
            }
            else
            {
                rename = RenameRaceLocationAsync(pilot, pilot.LocationId, renamed, writerName, writerGate, ct);
                var writer = await WaitForResourceGateAsync(writerGate, rename, ct);
                registration = pilot.RegisterAsync(pilot.TerminalId, pilot.LocationId, race: registrationHooks, cancellationToken: ct);
                var registering = await WaitForResourceGateAsync(registrationGate, registration, ct);
                AssertResourceBackends(observer.ProcessID, registering.Pid, writer.Pid);
                Assert.NotEqual(registering.Xid, writer.Xid);
                Assert.Equal(originalCut, await ReadLocationRaceHeadAsync(observer, pilot.TerminalId, ct));
                registrationGate.Release();
                var blocked = await WaitForBlockAsync(observer, registering.Pid, writer.Pid, ct);

                writerGate.Release();
                await rename;
                var failure = await Assert.ThrowsAsync<PostgresException>(() => registration);
                Assert.Equal(PostgresErrorCodes.CheckViolation, failure.SqlState);
                Assert.Equal("Stale location tree precondition.", failure.MessageText);
                Assert.Contains("asset_installation_insert_guard", failure.Where ?? string.Empty, StringComparison.Ordinal);
                await CreateAndInstallPhysicalAssetTests.AssertNoEquipmentAsync(pilot);
                output.WriteLine($"B10 writer-first. Registration xid={registering.Xid} waited for writer xid={writer.Xid}. " +
                    $"The stale cut caused {failure.SqlState} and registration rolled back. {blocked}");
            }

            Assert.Equal(originalCut + 1, await ReadLocationRaceHeadAsync(observer, pilot.TerminalId, ct));
            Assert.Equal(renamed, await ReadAsync<string>(observer, """
                SELECT "DisplayName" FROM maintenance."LocationRevisions"
                WHERE "TerminalId"=$1 AND "LocationId"=$2 AND "TreeVersion"=$3
                """, ct, pilot.TerminalId, pilot.LocationId, originalCut + 1));
        }
        finally
        {
            registrationGate.Release();
            writerGate.Release();
            await deadline.CancelAsync();
            await DrainResourceRaceAsync(registration);
            await DrainResourceRaceAsync(rename);
        }
    }

    [Fact]
    public async Task RegistrationUsesTheLatestLocationRevisionAtTheCurrentTerminalCut()
    {
        const string intermediate = "Synthetic intermediate location revision";
        const string latest = "Synthetic latest location revision";
        const string writerName = "step5b-b11-location-writer";
        await using var pilot = await CreateAndInstallPhysicalAssetTestSupport.CreateAsync(database);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = deadline.Token;
        await using var observer = await OpenObserverAsync(pilot, ct);
        var originalCut = await ReadLocationRaceHeadAsync(observer, pilot.TerminalId, ct);
        await RenameRaceLocationAsync(pilot, pilot.LocationId, intermediate, writerName, null, ct);
        await RenameRaceLocationAsync(pilot, pilot.LocationId, latest, writerName, null, ct);
        // An unrelated location advances the terminal cut without creating a revision of the authorized location.
        var otherLocation = await pilot.AddSameTerminalLocationAsync();
        Assert.NotEqual(pilot.LocationId, otherLocation);
        var currentCut = await ReadLocationRaceHeadAsync(observer, pilot.TerminalId, ct);
        Assert.Equal(originalCut + 3, currentCut);
        var history = await ReadAsync<string[]>(observer, """
            SELECT array_agg("DisplayName" ORDER BY "RevisionNumber")
            FROM maintenance."LocationRevisions" WHERE "TerminalId"=$1 AND "LocationId"=$2
            """, ct, pilot.TerminalId, pilot.LocationId);
        Assert.Equal(["Synthetic initial location", intermediate, latest], history);
        Assert.Equal(originalCut + 2, await ReadAsync<long>(observer, """
            SELECT "TreeVersion" FROM maintenance."LocationRevisions"
            WHERE "TerminalId"=$1 AND "LocationId"=$2 AND "DisplayName"=$3
            """, ct, pilot.TerminalId, pilot.LocationId, latest));

        var registered = await pilot.RegisterAsync(pilot.TerminalId, pilot.LocationId, cancellationToken: ct);

        Assert.Equal(currentCut, await ReadRaceInstallationCutAsync(observer, registered.InstallationId, ct));
        await CreateAndInstallPhysicalAssetTests.AssertCommittedEquipmentAsync(pilot, registered, latest);
        output.WriteLine($"B11 authorized location had three committed revisions. " +
            $"Registration opened at terminal cut {currentCut} using the authorized location revision at cut {originalCut + 2}.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcurrentOpeningsForOneAssetWaitOnItsAdvisoryLockAndLeaveExactlyOneOpenInstallation(bool otherTerminal)
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString, isolated: true);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = deadline.Token;
        await using var first = await store.OpenAsync();
        await using var second = await store.OpenAsync();
        await using var observer = await store.OpenAsync();
        AssertResourceBackends(observer.ProcessID, first.ProcessID, second.ProcessID);
        await using var firstTransaction = await first.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await using var secondTransaction = await second.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await ReadAsync<string>(second, "SELECT pg_catalog.set_config('lock_timeout','12s',true)", ct);
        var firstXid = await ReadAsync<string>(first, "SELECT pg_catalog.pg_current_xact_id()::text", ct);
        var secondXid = await ReadAsync<string>(second, "SELECT pg_catalog.pg_current_xact_id()::text", ct);
        Assert.NotEqual(firstXid, secondXid);

        await using var firstOpen = store.OpenCommand(first);
        var winner = Assert.IsType<Guid>(await firstOpen.ExecuteScalarAsync(ct));
        await using var secondOpen = store.OpenCommand(second, terminal: otherTerminal ? store.OtherTerminalId : store.TerminalId,
            location: otherTerminal ? store.OtherLocationId : store.LocationId);
        var pending = secondOpen.ExecuteScalarAsync(ct);
        try
        {
            var blocked = await WaitForBlockAsync(observer, second.ProcessID, first.ProcessID, ct, "advisory");
            Assert.True(await ReadAsync<bool>(observer, """
                SELECT EXISTS (
                    SELECT 1 FROM pg_catalog.pg_locks AS held JOIN pg_catalog.pg_locks AS waiting
                        USING (locktype, database, classid, objid, objsubid)
                    CROSS JOIN LATERAL (SELECT pg_catalog.hashtextextended($3::uuid::text,16026) AS key) AS asset_lock
                    WHERE held.pid=$1 AND waiting.pid=$2 AND held.locktype='advisory' AND held.objsubid=1
                        AND held.granted AND NOT waiting.granted
                        AND held.mode='ExclusiveLock' AND waiting.mode='ExclusiveLock'
                        AND held.classid::bigint=((asset_lock.key >> 32) & 4294967295::bigint)
                        AND held.objid::bigint=(asset_lock.key & 4294967295::bigint)
                )
                """, ct, first.ProcessID, second.ProcessID, store.AssetId));
            Assert.Equal(0L, await CountRaceInstallationsAsync(observer, store.AssetId, ct));
            await firstTransaction.CommitAsync(ct);
            var failure = await Assert.ThrowsAsync<PostgresException>(() => pending);
            Assert.Equal(PostgresErrorCodes.UniqueViolation, failure.SqlState);
            Assert.Equal("The asset already has an open installation.", failure.MessageText);
            Assert.Contains("asset_installation_insert_guard", failure.Where ?? string.Empty, StringComparison.Ordinal);
            await secondTransaction.RollbackAsync(ct);

            Assert.Equal(1L, await CountRaceInstallationsAsync(observer, store.AssetId, ct));
            Assert.True(await ReadAsync<bool>(observer, """
                SELECT EXISTS (SELECT 1 FROM maintenance."AssetInstallations"
                    WHERE "AssetId"=$1 AND "Id"=$2 AND "TerminalId"=$3 AND "LocationId"=$4
                        AND "InstallationNumber"=1 AND "ClosedRecordedAtUtc" IS NULL)
                """, ct, store.AssetId, winner, store.TerminalId, store.LocationId));
            output.WriteLine($"B12 other terminal={otherTerminal}. The second real B2.6 open (xid={secondXid}) waited on " +
                $"the same asset's exclusive advisory key held by the first open (xid={firstXid}). " +
                $"The second open returned {failure.SqlState}, leaving one open installation. {blocked}");
        }
        finally
        {
            await deadline.CancelAsync();
            await DrainResourceRaceAsync(pending);
        }
    }

    private static async Task RenameRaceLocationAsync(CreateAndInstallPhysicalAssetTestSupport pilot, Guid locationId,
        string name, string applicationName, RaceGate? afterWrite, CancellationToken ct)
    {
        await using var db = pilot.CreateContext(applicationName);
        await new RecordAuditTransaction(db, new LocationRaceActor(pilot.OperatorActor)).ExecuteAsync(async token =>
        {
            await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout='12s'", token);
            var changed = await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE maintenance."Locations" SET "DisplayName"={name}
                WHERE "TerminalId"={pilot.TerminalId} AND "Id"={locationId}
                """, token);
            Assert.Equal(1, changed);
            if (afterWrite is not null)
                await afterWrite.PauseAsync((NpgsqlConnection)db.Database.GetDbConnection(), token);
        }, IsolationLevel.Serializable, ct);
    }

    private static Task<long> ReadLocationRaceHeadAsync(NpgsqlConnection connection, Guid terminalId, CancellationToken ct) =>
        ReadAsync<long>(connection, """
            SELECT "LastTreeVersion" FROM maintenance."TerminalLocationHistoryHeads" WHERE "TerminalId"=$1
            """, ct, terminalId);

    private static Task<long> ReadRaceInstallationCutAsync(NpgsqlConnection connection, Guid installationId, CancellationToken ct) =>
        ReadAsync<long>(connection, """
            SELECT "OpenedTreeVersion" FROM maintenance."AssetInstallations" WHERE "Id"=$1
            """, ct, installationId);

    private static Task<long> CountRaceInstallationsAsync(NpgsqlConnection connection, Guid assetId, CancellationToken ct) =>
        ReadAsync<long>(connection, """
            SELECT count(*) FROM maintenance."AssetInstallations" WHERE "AssetId"=$1
            """, ct, assetId);

    private static void AssertResourceBackends(int observer, int first, int second)
    {
        Assert.NotEqual(observer, first);
        Assert.NotEqual(observer, second);
        Assert.NotEqual(first, second);
    }

    private static async Task<RaceTransaction> WaitForResourceGateAsync(RaceGate gate, Task operation, CancellationToken ct)
    {
        var reached = gate.Reached;
        await Task.WhenAny(reached, operation).WaitAsync(ct);
        if (reached.IsCompleted)
            return await reached;

        await operation;
        throw new InvalidOperationException("The resource race transaction finished before reaching its barrier.");
    }

    private static async Task DrainResourceRaceAsync(Task? task)
    {
        if (task is not null)
            await task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private sealed record LocationRaceActor(RecordActorSession Current) : IRecordActorContext;
}
