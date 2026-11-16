using System.Data;
using Npgsql;
using NpgsqlTypes;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class LocationRaceTests(IdentityDatabaseFixture database)
{
    [Fact]
    public async Task ConcurrentReciprocalChangesCannotBothCommitAndRetryReevaluatesTheNewTree()
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var alternativeRoot = Guid.NewGuid();
        await store.InsertAsync(a);
        await store.InsertAsync(b);
        await store.InsertAsync(alternativeRoot);
        await using var left = await store.OpenAsync();
        await using var right = await store.OpenAsync();
        var leftReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var rightReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var leftTask = ChangeAfterSnapshot(left, a, b, store.TerminalId, leftReady, release.Task);
        var rightTask = ChangeAfterSnapshot(right, b, a, store.TerminalId, rightReady, release.Task);
        try
        {
            await Task.WhenAll(leftReady.Task, rightReady.Task).WaitAsync(TimeSpan.FromSeconds(15));
            Assert.False(leftTask.IsCompleted);
            Assert.False(rightTask.IsCompleted);
        }
        finally { release.TrySetResult(); }
        var results = await Task.WhenAll(leftTask, rightTask).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Single(results, result => result is null);
        var failure = Assert.Single(results, result => result is not null);
        Assert.Equal(PostgresErrorCodes.SerializationFailure, failure);
        var state = await store.ReadAsync();
        Assert.Single(state, row => row.ParentId is not null);
        var loser = results[0] is null ? b : a;
        var winner = results[0] is null ? a : b;

        // A fresh connection/transaction evaluates the winning edge. Replaying the losing intent is now invalid.
        var rejected = await Assert.ThrowsAsync<PostgresException>(() => store.ReparentAsync(loser, winner));
        Assert.Equal(PostgresErrorCodes.CheckViolation, rejected.SqlState);
        Assert.Equal("CK_Locations_Acyclic", rejected.ConstraintName);
        Assert.Equal(state, await store.ReadAsync());
        await store.ReparentAsync(loser, alternativeRoot);
        Assert.Contains((loser, (Guid?)alternativeRoot), await store.ReadAsync());
        Assert.Contains((winner, (Guid?)loser), await store.ReadAsync());
    }

    [Fact]
    public async Task IndependentIntentsCanCommitAfterReevaluationIfSsiDetectsAConflict()
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var parentA = Guid.NewGuid();
        var parentB = Guid.NewGuid();
        foreach (var id in new[] { a, b, parentA, parentB }) await store.InsertAsync(id);
        await using var left = await store.OpenAsync();
        await using var right = await store.OpenAsync();
        var leftReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var rightReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var leftTask = ChangeAfterSnapshot(left, a, parentA, store.TerminalId, leftReady, release.Task);
        var rightTask = ChangeAfterSnapshot(right, b, parentB, store.TerminalId, rightReady, release.Task);
        try
        {
            await Task.WhenAll(leftReady.Task, rightReady.Task).WaitAsync(TimeSpan.FromSeconds(15));
            Assert.False(leftTask.IsCompleted);
            Assert.False(rightTask.IsCompleted);
        }
        finally { release.TrySetResult(); }
        var results = await Task.WhenAll(leftTask, rightTask).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.All(results, result => Assert.True(result is null or PostgresErrorCodes.SerializationFailure));
        if (results[0] is not null) await store.ReparentAsync(a, parentA);
        if (results[1] is not null) await store.ReparentAsync(b, parentB);
        var state = await store.ReadAsync();
        Assert.Contains((a, (Guid?)parentA), state);
        Assert.Contains((b, (Guid?)parentB), state);
        Assert.Equal(2, state.Count(row => row.ParentId is not null));
    }

    private static async Task<string?> ChangeAfterSnapshot(NpgsqlConnection connection,
        Guid id, Guid parent, Guid terminal, TaskCompletionSource ready, Task release)
    {
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            // Establish both old snapshots without reading Locations. The trigger itself must read
            // the other edge and establish SSI dependencies; a broad test SELECT must not supply them.
            await using (var snapshot = new NpgsqlCommand(
                "SELECT pg_catalog.pg_current_snapshot()::text", connection, transaction))
            {
                Assert.NotNull(await snapshot.ExecuteScalarAsync());
            }
            ready.SetResult();
            await release.WaitAsync(TimeSpan.FromSeconds(15));
            await using var command = new NpgsqlCommand(
                """UPDATE maintenance."Locations" SET "ParentId" = @parent WHERE "Id" = @id AND "TerminalId" = @terminal""", connection, transaction);
            command.Parameters.Add(LocationTestStore.Parameter("id", NpgsqlDbType.Uuid, id));
            command.Parameters.Add(LocationTestStore.Parameter("parent", NpgsqlDbType.Uuid, parent));
            command.Parameters.Add(LocationTestStore.Parameter("terminal", NpgsqlDbType.Uuid, terminal));
            await command.ExecuteNonQueryAsync();
            await transaction.CommitAsync(); // Failure may occur here, not only at ExecuteNonQuery.
            return null;
        }
        catch (PostgresException exception)
        {
            // DisposeAsync handles both an aborted statement and an already completed failed commit.
            return exception.SqlState;
        }
    }
}
