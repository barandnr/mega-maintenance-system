using System.Data;
using Npgsql;
using Xunit.Abstractions;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class AssetInstallationRaceTests(IdentityDatabaseFixture database, ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcurrentMoveRevalidatesExpectedOpenInstallationAfterAssetLock(bool rollbackWinner)
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        var destination = await store.AddLocationAsync();
        var original = await store.InstallAsync();
        await using var left = await store.OpenAsync();
        await using var right = await store.OpenAsync();
        await using var a = await left.BeginTransactionAsync();
        await using var b = await right.BeginTransactionAsync();
        await HistoryTestSupport.ExecuteAsync(right, "SELECT count(*) FROM maintenance.\"AssetInstallations\"");
        await HistoryTestSupport.ExecuteAsync(left,
            $"SELECT maintenance.asset_installation_move('{store.AssetId}','{original}','{destination}')");
        var pending = HistoryTestSupport.ExecuteAsync(right,
            $"SELECT maintenance.asset_installation_move('{store.AssetId}','{original}','{store.LocationId}')");
        await InstallationProtocolProofTests.WaitForLockAsync(store.ConnectionString, right.ProcessID);
        Assert.False(pending.IsCompleted);
        if (rollbackWinner) await a.RollbackAsync();
        else await a.CommitAsync();
        var error = await Assert.ThrowsAsync<PostgresException>(() => pending);
        Assert.Equal("23514", error.SqlState);
        Assert.Equal(rollbackWinner ? "A move requires a different physical location." : "Expected open installation does not exist.", error.MessageText);
        await b.RollbackAsync();
        var rows = await store.ReadAsync();
        var open = Assert.Single(rows, row => row.ClosedRecordedAtUtc is null);
        Assert.Equal(rollbackWinner ? 1 : 2, rows.Length);
        Assert.Equal(rollbackWinner ? store.LocationId : destination, open.LocationId);
        Assert.All(rows, row => Assert.Equal(store.AssetId, row.AssetId));
        await HistoryTestSupport.ExecuteAsync(right,
            $"SELECT maintenance.asset_installation_move('{store.AssetId}','{open.Id}','{(rollbackWinner ? destination : store.LocationId)}')");
        Assert.Equal(Enumerable.Range(1, rollbackWinner ? 2 : 3).Select(number => (long)number),
            (await store.ReadAsync()).Select(row => row.InstallationNumber));
        output.WriteLine($"Concurrent move rollbackWinner={rollbackWinner}: actual asset lock wait, 23514, consecutive numbers preserved.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ParallelOpenOfSameAssetWaitsAndOnlyOneCommitsAcrossAllTerminals(bool differentTerminal)
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        await using var left = await store.OpenAsync();
        await using var right = await store.OpenAsync();
        await using var a = await left.BeginTransactionAsync();
        await using var b = await right.BeginTransactionAsync();
        await using var first = store.OpenCommand(left);
        await first.ExecuteScalarAsync();
        await using var second = store.OpenCommand(right, terminal: differentTerminal ? store.OtherTerminalId : null,
            location: differentTerminal ? store.OtherLocationId : null);
        var pending = second.ExecuteScalarAsync();
        await InstallationProtocolProofTests.WaitForLockAsync(store.ConnectionString, right.ProcessID);
        Assert.False(pending.IsCompleted);
        Assert.Empty(await store.ReadAsync());
        await a.CommitAsync();
        Assert.Equal("23505", (await Assert.ThrowsAsync<PostgresException>(() => pending)).SqlState);
        await b.RollbackAsync();
        Assert.Equal(1, Assert.Single(await store.ReadAsync()).InstallationNumber);
        output.WriteLine($"Parallel same asset, differentTerminal={differentTerminal}: actual wait, committed / 23505");
    }

    [Fact]
    public async Task ConcurrentCloseThenOpenUsesCommittedClosureAndConsecutiveNumber()
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        var original = await store.InstallAsync();
        await using var left = await store.OpenAsync();
        await using var right = await store.OpenAsync();
        await using var a = await left.BeginTransactionAsync();
        await using var b = await right.BeginTransactionAsync();
        await using var close = InstallationTestStore.CloseCommand(left, store.AssetId, original);
        await close.ExecuteNonQueryAsync();
        await using var open = store.OpenCommand(right);
        var pending = open.ExecuteScalarAsync();
        await InstallationProtocolProofTests.WaitForLockAsync(store.ConnectionString, right.ProcessID);
        await a.CommitAsync();
        await pending;
        await b.CommitAsync();
        var rows = await store.ReadAsync();
        Assert.Equal([1L, 2L], rows.Select(row => row.InstallationNumber));
        Assert.True(rows[1].OpenedRecordedAtUtc >= rows[0].ClosedRecordedAtUtc);
        Assert.Null(rows[1].ClosedRecordedAtUtc);
        output.WriteLine("Parallel close/open: actual asset lock wait, committed / committed, numbers 1,2.");
    }

    [Fact]
    public async Task IndependentAssetsCanBothWriteBeforeEitherCommits()
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        var other = await store.AddAssetAsync();
        await using var left = await store.OpenAsync();
        await using var right = await store.OpenAsync();
        await using var a = await left.BeginTransactionAsync();
        await using var b = await right.BeginTransactionAsync();
        await using var first = store.OpenCommand(left);
        await using var second = store.OpenCommand(right, asset: other);
        await Task.WhenAll(first.ExecuteScalarAsync(), second.ExecuteScalarAsync()).WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Empty(await store.ReadAsync());
        await a.CommitAsync();
        await b.CommitAsync();
        Assert.Equal(2, (await store.ReadAsync()).Length);
    }

    [Fact]
    public async Task RealReverseAssetLockDeadlockRollsBackVictimsEntireInstallation()
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        var other = await store.AddAssetAsync();
        await using var left = await store.OpenAsync();
        await using var right = await store.OpenAsync();
        await using var a = await left.BeginTransactionAsync();
        await using var b = await right.BeginTransactionAsync();
        await using var first = store.OpenCommand(left);
        await using var second = store.OpenCommand(right, asset: other);
        await first.ExecuteScalarAsync();
        await second.ExecuteScalarAsync();
        var pending = Finish(left, a, other);
        await InstallationProtocolProofTests.WaitForLockAsync(store.ConnectionString, left.ProcessID);
        var competing = Finish(right, b, store.AssetId);
        var results = await Task.WhenAll(pending, competing).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Single(results, state => state is null);
        Assert.Equal("40P01", Assert.Single(results, state => state is not null));
        Assert.Equal(2, (await store.ReadAsync()).Length);
        Assert.All(await store.ReadAsync(), row => Assert.Equal(1, row.InstallationNumber));
        output.WriteLine("Actual reverse asset lock race: " + string.Join(" / ", results.Select(state => state ?? "committed")));

        async Task<string?> Finish(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid asset)
        {
            try
            {
                await using var command = store.OpenCommand(connection, asset: asset);
                await command.ExecuteScalarAsync();
                await transaction.CommitAsync();
                return null;
            }
            catch (PostgresException error)
            {
                await transaction.RollbackAsync();
                return error.SqlState;
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProductionPositionLockSelectsCorrectRevisionInBothOrders(bool installationFirst)
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        var position = await store.Positions.InsertAsync("old");
        await using var left = await store.OpenAsync();
        await using var right = await store.OpenAsync();
        await using var a = await left.BeginTransactionAsync();
        await using var b = await right.BeginTransactionAsync();
        // Establish an earlier READ COMMITTED statement before any waiting command.
        await HistoryTestSupport.ExecuteAsync(left, "SELECT count(*) FROM maintenance.\"FunctionalPositionRevisions\"");
        await using var open = store.OpenCommand(left, position: position);
        await using var revision = store.Positions.Revision(right, position, 2, 1, tag: "new");
        if (installationFirst)
        {
            await open.ExecuteScalarAsync();
            var pending = revision.ExecuteNonQueryAsync();
            await InstallationProtocolProofTests.WaitForLockAsync(store.ConnectionString, right.ProcessID);
            await a.CommitAsync();
            await pending;
            await b.CommitAsync();
        }
        else
        {
            await revision.ExecuteNonQueryAsync();
            var pending = open.ExecuteScalarAsync();
            await InstallationProtocolProofTests.WaitForLockAsync(store.ConnectionString, left.ProcessID);
            await b.CommitAsync();
            await pending;
            await a.CommitAsync();
        }
        Assert.Equal(installationFirst ? 1 : 2, Assert.Single(await store.ReadAsync()).PositionRevisionNumber);
        output.WriteLine($"Production position race installationFirst={installationFirst}: actual wait, revision {(installationFirst ? 1 : 2)}.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ActualLocationInsertAndUpdateHeadRacesSelectNewCommittedCut(bool insert)
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        await using var writer = await store.OpenAsync();
        await using var reader = await store.OpenAsync();
        await using var a = await writer.BeginTransactionAsync(IsolationLevel.Serializable);
        await using var b = await reader.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var sql = insert
            ? $"""INSERT INTO maintenance."Locations"("Id","TerminalId","DisplayName","CreatedAtUtc") VALUES('{Guid.NewGuid()}','{store.TerminalId}','Concurrent child',clock_timestamp())"""
            : $"""UPDATE maintenance."Locations" SET "DisplayName"='Concurrent rename' WHERE "Id"='{store.LocationId}'""";
        await HistoryTestSupport.ExecuteAsync(writer, sql);
        await using var open = store.OpenCommand(reader);
        var pending = open.ExecuteScalarAsync();
        await InstallationProtocolProofTests.WaitForLockAsync(store.ConnectionString, reader.ProcessID);
        Assert.False(pending.IsCompleted);
        await a.CommitAsync();
        await pending;
        await b.CommitAsync();
        Assert.Equal(2, Assert.Single(await store.ReadAsync()).OpenedTreeVersion);
        output.WriteLine($"Actual Location {(insert ? "INSERT" : "UPDATE")} / Installation race: waited for head, TreeVersion=2.");
    }

    [Fact]
    public async Task InstallationHeadLockPreservesOldCutWhileLocationUpdateWaits()
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        await using var installation = await store.OpenAsync();
        await using var location = await store.OpenAsync();
        await using var a = await installation.BeginTransactionAsync();
        await using var b = await location.BeginTransactionAsync(IsolationLevel.Serializable);
        await using var open = store.OpenCommand(installation);
        await open.ExecuteScalarAsync();
        var pending = HistoryTestSupport.ExecuteAsync(location,
            $"""UPDATE maintenance."Locations" SET "DisplayName"='After installation' WHERE "Id"='{store.LocationId}'""");
        await InstallationProtocolProofTests.WaitForLockAsync(store.ConnectionString, location.ProcessID);
        await a.CommitAsync();
        await pending;
        await b.CommitAsync();
        Assert.Equal(1, Assert.Single(await store.ReadAsync()).OpenedTreeVersion);
        output.WriteLine("Installation / Location UPDATE race: actual writer head wait, opening cut remains TreeVersion=1.");
    }

    [Fact]
    public async Task ParallelReplacementUsesOrderedAssetLocksAndStaleExpectedInstallationFails()
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        var original = await store.InstallAsync();
        var replacement = await store.AddAssetAsync();
        await using var left = await store.OpenAsync();
        await using var right = await store.OpenAsync();
        await using var a = await left.BeginTransactionAsync();
        await using var b = await right.BeginTransactionAsync();
        var sql = $"SELECT maintenance.asset_installation_replace('{store.AssetId}','{original}','{replacement}')";
        await HistoryTestSupport.ExecuteAsync(left, sql);
        var pending = HistoryTestSupport.ExecuteAsync(right, sql);
        await InstallationProtocolProofTests.WaitForLockAsync(store.ConnectionString, right.ProcessID);
        await a.CommitAsync();
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => pending)).SqlState);
        await b.RollbackAsync();
        var rows = await store.ReadAsync();
        Assert.Equal(2, rows.Length);
        Assert.Equal(replacement, Assert.Single(rows, row => row.ClosedRecordedAtUtc is null).AssetId);
        output.WriteLine("Parallel replacement: deterministic UUID lock order, committed / 23514.");
    }
}
