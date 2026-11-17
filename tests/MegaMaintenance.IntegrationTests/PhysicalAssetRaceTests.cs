using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class PhysicalAssetRaceTests(IdentityDatabaseFixture database)
{
    [Fact]
    public async Task DistinctIdsWithIdenticalNamesAndSerialsCanInsertBeforeEitherCommits()
    {
        await using var store = await AssetTestStore.CreateAsync(database.ConnectionString);
        await using var left = await store.OpenAsync();
        await using var right = await store.OpenAsync();
        await using var leftTransaction = await left.BeginTransactionAsync();
        await using var rightTransaction = await right.BeginTransactionAsync();
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid() };
        await using var a = AssetTestStore.InsertCommand(left, ids[0], "same-serial", 1);
        await using var b = AssetTestStore.InsertCommand(right, ids[1], "same-serial", 1);
        var inserted = await Task.WhenAll(a.ExecuteNonQueryAsync(), b.ExecuteNonQueryAsync()).WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal([1, 1], inserted);
        Assert.Equal(0L, await Count(store, ids)); // Both writes are still uncommitted.
        await leftTransaction.CommitAsync();
        await rightTransaction.CommitAsync();
        Assert.Equal(2L, await Count(store, ids));
    }

    [Fact]
    public async Task ConcurrentSameUuidWaitsForWinnerThenFailsWithUniqueViolation()
    {
        await using var store = await AssetTestStore.CreateAsync(database.ConnectionString);
        await using var left = await store.OpenAsync();
        await using var right = await store.OpenAsync();
        await using var leftTransaction = await left.BeginTransactionAsync();
        await using var rightTransaction = await right.BeginTransactionAsync();
        var id = Guid.NewGuid();
        await using var a = AssetTestStore.InsertCommand(left, id);
        await using var b = AssetTestStore.InsertCommand(right, id);
        await a.ExecuteNonQueryAsync();
        var pending = b.ExecuteNonQueryAsync();
        try
        {
            await using var observer = await store.OpenAsync();
            await using var wait = new NpgsqlCommand("SELECT wait_event_type='Lock' FROM pg_stat_activity WHERE pid=@pid", observer);
            wait.Parameters.AddWithValue("pid", right.ProcessID);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (!Equals(await wait.ExecuteScalarAsync(deadline.Token), true)) await Task.Delay(25, deadline.Token);
            Assert.False(pending.IsCompleted);
        }
        finally { await leftTransaction.CommitAsync(); }
        var error = await Assert.ThrowsAsync<PostgresException>(() => pending);
        Assert.Equal("23505", error.SqlState);
        Assert.Equal("PK_PhysicalAssets", error.ConstraintName);
        await rightTransaction.RollbackAsync();
        Assert.Equal(1L, await Count(store, [id]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RolledBackOrFailedInsertTransactionLeavesNoRecord(bool failure)
    {
        await using var store = await AssetTestStore.CreateAsync(database.ConnectionString);
        var id = Guid.NewGuid();
        await using var connection = await store.OpenAsync();
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            await using var command = AssetTestStore.InsertCommand(connection, id);
            await command.ExecuteNonQueryAsync();
            if (failure)
            {
                command.Parameters["id"].Value = Guid.Empty;
                Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync())).SqlState);
            }
            await transaction.RollbackAsync();
        }
        Assert.Equal(0L, await Count(store, [id]));
    }

    private static async Task<long> Count(AssetTestStore store, Guid[] ids)
    {
        await using var connection = await store.OpenAsync();
        await using var command = new NpgsqlCommand("""SELECT count(*) FROM maintenance."PhysicalAssets" WHERE "Id"=ANY(@ids)""", connection);
        command.Parameters.AddWithValue("ids", ids);
        return Assert.IsType<long>(await command.ExecuteScalarAsync());
    }
}
