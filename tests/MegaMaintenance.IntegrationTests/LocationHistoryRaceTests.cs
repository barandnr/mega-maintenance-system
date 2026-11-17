using System.Data;
using Npgsql;
using NpgsqlTypes;
using Xunit.Abstractions;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class LocationHistoryRaceTests(IdentityDatabaseFixture database, ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SameTerminalConcurrentChangesProduceOneCompleteVersionAndReevaluateTheLoser(bool sameLocation)
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var a = Guid.NewGuid();
        var b = sameLocation ? a : Guid.NewGuid();
        await store.InsertAsync(a, name: "Initial A");
        if (!sameLocation) await store.InsertAsync(b, name: "Initial B");
        var initialVersion = sameLocation ? 1L : 2L;
        var outcomes = await Race(store, a, b, store.TerminalId, store.TerminalId, false);
        Assert.Single(outcomes, outcome => outcome.State is null);
        Assert.Equal("40001", Assert.Single(outcomes, outcome => outcome.State is not null).State);
        Assert.Equal(initialVersion + 1, (await HistoryTestSupport.HeadAsync(store))!.LastTreeVersion);
        Assert.Equal(initialVersion + 1, (await HistoryTestSupport.GroupsAsync(store)).Length);
        Assert.Equal(initialVersion + 1, (await HistoryTestSupport.RevisionsAsync(store)).Length);
        var loserId = outcomes[0].State is null ? b : a;
        // Restart the entire decision on a new snapshot, including reading the current value.
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable);
        await using var read = new NpgsqlCommand("""SELECT "DisplayName" FROM maintenance."Locations" WHERE "Id"=@id""", connection, transaction);
        read.Parameters.AddWithValue("id", loserId);
        var currentName = Assert.IsType<string>(await read.ExecuteScalarAsync());
        await using var update = new NpgsqlCommand("""UPDATE maintenance."Locations" SET "DisplayName"=@name WHERE "Id"=@id""", connection, transaction);
        update.Parameters.AddWithValue("id", loserId);
        update.Parameters.AddWithValue("name", "Reevaluated from " + currentName);
        await update.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
        Assert.Equal(initialVersion + 2, (await HistoryTestSupport.HeadAsync(store))!.LastTreeVersion);
        Assert.Equal(sameLocation ? 1 : 2, (await HistoryTestSupport.ReadCutAsync(store, store.TerminalId, initialVersion + 2))!.Length);
    }

    [Fact]
    public async Task ConcurrentFirstInsertsCannotCreateDuplicateHeadsOrBaseline()
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        Assert.Null(await HistoryTestSupport.HeadAsync(store));
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var outcomes = await Race(store, a, b, store.TerminalId, store.TerminalId, true);
        Assert.Single(outcomes, outcome => outcome.State is null);
        Assert.Equal("40001", Assert.Single(outcomes, outcome => outcome.State is not null).State);
        Assert.Equal(1, (await HistoryTestSupport.HeadAsync(store))!.LastTreeVersion);
        Assert.Equal(2, Assert.Single(await HistoryTestSupport.RevisionsAsync(store)).ChangeKind);
        await store.InsertAsync(outcomes[0].State is null ? b : a);
        Assert.Equal([1L, 2L], (await HistoryTestSupport.GroupsAsync(store)).Select(row => row.TreeVersion));
        Assert.All(await HistoryTestSupport.RevisionsAsync(store), row => Assert.Equal(2, row.ChangeKind));
    }

    [Fact]
    public async Task DifferentTerminalsHaveIndependentVersionsAndCanFinishAfterSsiReevaluation()
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        await store.InsertAsync(a);
        await store.InsertAsync(b, terminalId: store.OtherTerminalId);
        var outcomes = await Race(store, a, b, store.TerminalId, store.OtherTerminalId, false);
        Assert.Contains(outcomes, outcome => outcome.State is null);
        Assert.All(outcomes, outcome => Assert.True(outcome.State is null or "40001"));
        if (outcomes[0].State is not null) await Rename(store, a, "Reevaluated left");
        if (outcomes[1].State is not null) await Rename(store, b, "Reevaluated right");
        Assert.Equal(2, (await HistoryTestSupport.HeadAsync(store))!.LastTreeVersion);
        var foreign = (await HistoryTestSupport.ReadCutAsync(store, store.OtherTerminalId, 2))!;
        Assert.Equal(b, Assert.Single(foreign).Id);
        Assert.Equal(a, Assert.Single((await HistoryTestSupport.ReadCutAsync(store, store.TerminalId, 2))!).Id);
    }

    [Fact]
    public async Task OneTransactionCanChangeTwoTerminalsWithoutCreatingAGlobalVersion()
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        await store.InsertAsync(a);
        await store.InsertAsync(b, terminalId: store.OtherTerminalId);
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable);
        await HistoryTestSupport.ExecuteAsync(connection, $"""
            UPDATE maintenance."Locations" SET "DisplayName"='Both terminals' WHERE "Id" IN ('{a}','{b}');
            UPDATE maintenance."Locations" SET "DisplayName"='Final other' WHERE "Id"='{b}'
            """);
        await using var command = new NpgsqlCommand("SELECT pg_current_xact_id()", connection, transaction);
        var xid = Assert.IsType<ulong>(await command.ExecuteScalarAsync());
        await transaction.CommitAsync();
        command.Transaction = null;
        command.CommandText = """
            SELECT "TerminalId","TreeVersion","DatabaseTransactionId" FROM maintenance."LocationChangeSets"
            WHERE "DatabaseTransactionId"=@xid AND "TerminalId" IN (@a,@b)
            """;
        command.Parameters.Add(new NpgsqlParameter("xid", NpgsqlDbType.Xid8) { Value = xid });
        command.Parameters.AddWithValue("a", store.TerminalId);
        command.Parameters.AddWithValue("b", store.OtherTerminalId);
        await using var reader = await command.ExecuteReaderAsync();
        var count = 0;
        while (await reader.ReadAsync()) { Assert.Equal(2, reader.GetInt64(1)); Assert.Equal(xid, reader.GetFieldValue<ulong>(2)); count++; }
        Assert.Equal(2, count);
        Assert.Equal("Both terminals", Assert.Single((await HistoryTestSupport.ReadCutAsync(store, store.TerminalId, 2))!).Names[0]);
        var other = Assert.Single((await HistoryTestSupport.ReadCutAsync(store, store.OtherTerminalId, 2))!);
        Assert.Equal("Final other", other.Names[0]);
        Assert.Equal(3, other.Revisions[0]);
    }

    [Fact]
    public async Task ActualHeadAndRowLockDeadlockAbortsOneWholeTransactionWithoutGhostHistory()
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        await store.InsertAsync(a);
        await store.InsertAsync(b);
        await using var left = await store.OpenAsync();
        await using var right = await store.OpenAsync();
        await using var leftTransaction = await left.BeginTransactionAsync(IsolationLevel.Serializable);
        await using var rightTransaction = await right.BeginTransactionAsync(IsolationLevel.Serializable);
        await HistoryTestSupport.ExecuteAsync(left, $"""UPDATE maintenance."Locations" SET "DisplayName"='Left A' WHERE "Id"='{a}'""");
        var rightTask = Complete(right, rightTransaction, $"""UPDATE maintenance."Locations" SET "DisplayName"='Right B' WHERE "Id"='{b}'""");
        await WaitForLock(store, right.ProcessID);
        var leftTask = Complete(left, leftTransaction, $"""UPDATE maintenance."Locations" SET "DisplayName"='Left B' WHERE "Id"='{b}'""");
        var outcomes = await Task.WhenAll(leftTask, rightTask).WaitAsync(TimeSpan.FromSeconds(25));
        output.WriteLine("Natural deadlock: " + string.Join(", ", outcomes.Select(row => (row.State ?? "committed") + "/" + row.Stage)));
        Assert.Single(outcomes, outcome => outcome.State is null);
        Assert.Equal("40P01", Assert.Single(outcomes, outcome => outcome.State is not null).State);
        Assert.Equal(3, (await HistoryTestSupport.HeadAsync(store))!.LastTreeVersion);
        var rows = await HistoryTestSupport.RevisionsAsync(store);
        Assert.Equal(outcomes[0].State is null ? 4 : 3, rows.Length);
        Assert.Equal(2, (await HistoryTestSupport.ReadCutAsync(store, store.TerminalId, 3))!.Length);
    }

    [Fact]
    public async Task CommitFailureRollsBackAlreadyCapturedHistoryAndFirstHead()
    {
        var databaseConnection = await HistoryTestSupport.CreateDatabaseAsync(database.ConnectionString);
        await using var store = await LocationTestStore.CreateAsync(databaseConnection);
        await using var connection = await store.OpenAsync();
        // Fault injection in a dedicated synthetic DB: Execute succeeds; COMMIT must fail.
        await HistoryTestSupport.ExecuteAsync(connection, """
            CREATE FUNCTION maintenance.synthetic_commit_failure() RETURNS trigger LANGUAGE plpgsql AS $test$
            BEGIN RAISE EXCEPTION USING ERRCODE='40001', MESSAGE='Synthetic commit failure'; END; $test$;
            CREATE CONSTRAINT TRIGGER synthetic_commit_failure AFTER INSERT ON maintenance."LocationRevisions"
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION maintenance.synthetic_commit_failure();
            """);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable);
        var id = Guid.NewGuid();
        await HistoryTestSupport.ExecuteAsync(connection, $"""
            INSERT INTO maintenance."Locations"("Id","TerminalId","DisplayName","CreatedAtUtc")
            VALUES('{id}','{store.TerminalId}','Commit fault',CURRENT_TIMESTAMP)
            """);
        var failure = await Assert.ThrowsAsync<PostgresException>(() => transaction.CommitAsync());
        Assert.Equal("40001", failure.SqlState);
        output.WriteLine("Injected COMMIT failure: " + failure.SqlState);
        Assert.Empty(await store.ReadAsync());
        Assert.Empty(await HistoryTestSupport.RevisionsAsync(store));
        Assert.Empty(await HistoryTestSupport.GroupsAsync(store));
        Assert.Null(await HistoryTestSupport.HeadAsync(store));
    }

    private sealed record Outcome(string? State, string Stage);

    private async Task<Outcome[]> Race(LocationTestStore store, Guid a, Guid b, Guid terminalA, Guid terminalB, bool insert)
    {
        var leftReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var rightReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var left = Worker(store, a, terminalA, "Left", insert, leftReady, release.Task);
        var right = Worker(store, b, terminalB, "Right", insert, rightReady, release.Task);
        try
        {
            await Task.WhenAll(leftReady.Task, rightReady.Task).WaitAsync(TimeSpan.FromSeconds(15));
            Assert.False(left.IsCompleted);
            Assert.False(right.IsCompleted);
        }
        finally { release.TrySetResult(); }
        var outcomes = await Task.WhenAll(left, right).WaitAsync(TimeSpan.FromSeconds(25));
        output.WriteLine("Concurrent old snapshots: " + string.Join(", ", outcomes.Select(row => (row.State ?? "committed") + "/" + row.Stage)));
        return outcomes;
    }

    private static async Task<Outcome> Worker(LocationTestStore store, Guid id, Guid terminal, string name, bool insert,
        TaskCompletionSource ready, Task release)
    {
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable);
        await HistoryTestSupport.ExecuteAsync(connection, "SELECT pg_current_snapshot()");
        ready.SetResult();
        await release.WaitAsync(TimeSpan.FromSeconds(15));
        var sql = insert
            ? $"""INSERT INTO maintenance."Locations"("Id","TerminalId","DisplayName","CreatedAtUtc") VALUES('{id}','{terminal}','{name}',CURRENT_TIMESTAMP)"""
            : $"""UPDATE maintenance."Locations" SET "DisplayName"='{name}' WHERE "Id"='{id}' AND "TerminalId"='{terminal}'""";
        return await Complete(connection, transaction, sql);
    }

    private static async Task<Outcome> Complete(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        var stage = "statement";
        try
        {
            await HistoryTestSupport.ExecuteAsync(connection, sql);
            stage = "commit";
            await transaction.CommitAsync();
            return new(null, stage);
        }
        catch (PostgresException error) { return new(error.SqlState, stage); }
    }

    private static Task Rename(LocationTestStore store, Guid id, string name) => store.ExecuteAsync(
        """UPDATE maintenance."Locations" SET "DisplayName"=@name WHERE "Id"=@id""", IsolationLevel.Serializable,
        LocationTestStore.Parameter("id", NpgsqlDbType.Uuid, id), LocationTestStore.Parameter("name", NpgsqlDbType.Text, name));

    private static async Task WaitForLock(LocationTestStore store, int pid)
    {
        await using var observer = await store.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT wait_event_type='Lock' FROM pg_stat_activity WHERE pid=@pid", observer);
        command.Parameters.AddWithValue("pid", pid);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!Equals(await command.ExecuteScalarAsync(deadline.Token), true)) await Task.Delay(25, deadline.Token);
    }
}
