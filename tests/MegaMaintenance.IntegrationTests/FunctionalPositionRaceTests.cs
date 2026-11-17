using System.Data;
using Npgsql;
using Xunit.Abstractions;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class FunctionalPositionRaceTests(IdentityDatabaseFixture database, ITestOutputHelper output)
{
    [Theory]
    [InlineData(IsolationLevel.ReadCommitted)]
    [InlineData(IsolationLevel.RepeatableRead)]
    [InlineData(IsolationLevel.Serializable)]
    public async Task ConcurrentSamePredecessorBlocksAndOnlyOneAppendCommits(IsolationLevel isolation)
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        var id = await store.InsertAsync("initial");
        await using var left = await store.OpenAsync();
        await using var right = await store.OpenAsync();
        await using var a = await left.BeginTransactionAsync(isolation);
        await using var b = await right.BeginTransactionAsync(isolation);
        // Both explicit old snapshots are established before either proposal.
        var snapshotSql = """SELECT count(*) FROM maintenance."FunctionalPositionRevisions" WHERE "PositionId"='""" + id + "'";
        await HistoryTestSupport.ExecuteAsync(left, snapshotSql);
        await HistoryTestSupport.ExecuteAsync(right, snapshotSql);
        await using var winner = store.Revision(left, id, 2, 1, tag: "left");
        await winner.ExecuteNonQueryAsync();
        await using var loser = store.Revision(right, id, 2, 1, tag: "right");
        var pending = loser.ExecuteNonQueryAsync();
        try
        {
            await WaitForLock(store, right.ProcessID);
            Assert.False(pending.IsCompleted);
            Assert.Single(await store.ReadAsync(id));
        }
        finally { await a.CommitAsync(); }
        var error = await Assert.ThrowsAsync<PostgresException>(() => pending);
        Assert.True(error.SqlState is "23514" or "23505" or "40001", error.SqlState + ": " + error.MessageText);
        output.WriteLine(isolation + " actual competing append: committed / " + error.SqlState);
        await b.RollbackAsync();
        var rows = await store.ReadAsync(id);
        Assert.Equal(["initial", "left"], rows.Select(row => row.TagNumber));
        // Retry is a fresh decision using the committed predecessor, never blind replay.
        await using var fresh = await store.OpenAsync();
        await using var retry = store.Revision(fresh, id, 3, 2, tag: "reevaluated");
        await retry.ExecuteNonQueryAsync();
        Assert.Equal([1L, 2L, 3L], (await store.ReadAsync(id)).Select(row => row.RevisionNumber));
    }

    [Fact]
    public async Task DifferentPositionsInOneTerminalHaveNoSharedTerminalWriteLock()
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        var a = await store.InsertAsync("same");
        var b = await store.InsertAsync("same");
        await using var left = await store.OpenAsync();
        await using var right = await store.OpenAsync();
        await using var ta = await left.BeginTransactionAsync();
        await using var tb = await right.BeginTransactionAsync();
        await using var ca = store.Revision(left, a, 2, 1, tag: "same");
        await using var cb = store.Revision(right, b, 2, 1, tag: "same");
        await Task.WhenAll(ca.ExecuteNonQueryAsync(), cb.ExecuteNonQueryAsync()).WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Single(await store.ReadAsync(a));
        Assert.Single(await store.ReadAsync(b));
        await ta.CommitAsync();
        await tb.CommitAsync();
        Assert.Equal(2, (await store.ReadAsync(a)).Length);
        Assert.Equal(2, (await store.ReadAsync(b)).Length);
    }

    [Fact]
    public async Task ReversePositionLockOrderCanDeadlockAndVictimLeavesNoRevision()
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        var a = await store.InsertAsync("initial-a");
        var b = await store.InsertAsync("initial-b");
        await using var left = await store.OpenAsync();
        await using var right = await store.OpenAsync();
        await using var ta = await left.BeginTransactionAsync();
        await using var tb = await right.BeginTransactionAsync();
        await using var firstA = store.Revision(left, a, 2, 1, tag: "left");
        await using var firstB = store.Revision(right, b, 2, 1, tag: "right");
        await firstA.ExecuteNonQueryAsync();
        await firstB.ExecuteNonQueryAsync();
        var pending = AppendAndCommit(left, ta, b, "left");
        await WaitForLock(store, left.ProcessID);
        var other = AppendAndCommit(right, tb, a, "right");
        var outcomes = await Task.WhenAll(pending, other).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Single(outcomes, state => state is null);
        Assert.Equal("40P01", Assert.Single(outcomes, state => state is not null));
        var expected = outcomes[0] is null ? "left" : "right";
        Assert.Equal(expected, (await store.ReadAsync(a))[1].TagNumber);
        Assert.Equal(expected, (await store.ReadAsync(b))[1].TagNumber);
        output.WriteLine("Actual reverse-lock race: " + string.Join(" / ", outcomes.Select(state => state ?? "committed")));

        async Task<string?> AppendAndCommit(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid id, string tag)
        {
            try
            {
                await using var command = store.Revision(connection, id, 2, 1, tag: tag);
                await command.ExecuteNonQueryAsync();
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

    private static async Task WaitForLock(PositionTestStore store, int pid)
    {
        await using var observer = await store.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT wait_event_type='Lock' FROM pg_stat_activity WHERE pid=@pid", observer);
        command.Parameters.AddWithValue("pid", pid);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!Equals(await command.ExecuteScalarAsync(deadline.Token), true)) await Task.Delay(25, deadline.Token);
    }
}
