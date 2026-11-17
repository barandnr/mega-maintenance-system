using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class FunctionalPositionTransactionTests(IdentityDatabaseFixture database)
{
    [Fact]
    public async Task HeaderAndFirstRevisionAreInvisibleUntilTheirAtomicCommit()
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var id = Guid.NewGuid();
        await using var header = store.Header(connection, id);
        await header.ExecuteNonQueryAsync();
        Assert.False(await store.ExistsAsync(id));
        await using var revision = store.Revision(connection, id);
        await revision.ExecuteNonQueryAsync();
        Assert.False(await store.ExistsAsync(id));
        Assert.Empty(await store.ReadAsync(id));
        await HistoryTestSupport.ExecuteAsync(connection, "SET CONSTRAINTS ALL IMMEDIATE");
        await transaction.CommitAsync();
        Assert.True(await store.ExistsAsync(id));
        Assert.Single(await store.ReadAsync(id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingInitialRevisionFailsAtCommitOrWhenConstraintsBecomeImmediate(bool immediate)
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        var id = Guid.NewGuid();
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var header = store.Header(connection, id);
        Assert.Equal(1, await header.ExecuteNonQueryAsync());
        var error = immediate
            ? await Assert.ThrowsAsync<PostgresException>(() => HistoryTestSupport.ExecuteAsync(connection, "SET CONSTRAINTS ALL IMMEDIATE"))
            : await Assert.ThrowsAsync<PostgresException>(() => transaction.CommitAsync());
        Assert.Equal("23514", error.SqlState);
        Assert.Equal("CK_FunctionalPositions_InitialRevision", error.ConstraintName);
        if (immediate) await transaction.RollbackAsync();
        Assert.False(await store.ExistsAsync(id));
        Assert.Empty(await store.ReadAsync(id));
    }

    [Fact]
    public async Task FailedCommitRollsBackAnotherValidAppendAndANewValidPositionToo()
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        var existing = await store.InsertAsync();
        var complete = Guid.NewGuid();
        var dangling = Guid.NewGuid();
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var next = store.Revision(connection, existing, 2, 1, tag: "changed");
        await next.ExecuteNonQueryAsync();
        await using var header = store.Header(connection, complete);
        await header.ExecuteNonQueryAsync();
        await using var initial = store.Revision(connection, complete);
        await initial.ExecuteNonQueryAsync();
        await using var missing = store.Header(connection, dangling);
        await missing.ExecuteNonQueryAsync();
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => transaction.CommitAsync())).SqlState);
        Assert.Single(await store.ReadAsync(existing));
        Assert.False(await store.ExistsAsync(complete));
        Assert.False(await store.ExistsAsync(dangling));
        Assert.Empty(await store.ReadAsync(complete));
    }

    [Fact]
    public async Task SavepointsRestoreRevisionNumbersAndRemoveDeferredEventsForRolledBackHeaders()
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        var id = await store.InsertAsync("old");
        var discarded = Guid.NewGuid();
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await transaction.SaveAsync("before_append");
        await using var append = store.Revision(connection, id, 2, 1, tag: "discarded");
        await append.ExecuteNonQueryAsync();
        await using var header = store.Header(connection, discarded);
        await header.ExecuteNonQueryAsync();
        await transaction.RollbackAsync("before_append");
        await using var replacement = store.Revision(connection, id, 2, 1, tag: "retained");
        await replacement.ExecuteNonQueryAsync();
        await HistoryTestSupport.ExecuteAsync(connection, "SET CONSTRAINTS ALL IMMEDIATE");
        await transaction.CommitAsync();
        Assert.Equal(["old", "retained"], (await store.ReadAsync(id)).Select(row => row.TagNumber));
        Assert.False(await store.ExistsAsync(discarded));
    }

    [Fact]
    public async Task RollingBackOnlyTheInitialRevisionStillRejectsTheSurvivingHeader()
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        var id = Guid.NewGuid();
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var header = store.Header(connection, id);
        await header.ExecuteNonQueryAsync();
        await transaction.SaveAsync("before_initial");
        await using var initial = store.Revision(connection, id);
        await initial.ExecuteNonQueryAsync();
        await transaction.RollbackAsync("before_initial");
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => transaction.CommitAsync())).SqlState);
        Assert.False(await store.ExistsAsync(id));
    }

    [Fact]
    public async Task FullRollbackLeavesNeitherHeaderNorInitialRevision()
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        var id = Guid.NewGuid();
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var header = store.Header(connection, id);
        await header.ExecuteNonQueryAsync();
        await using var initial = store.Revision(connection, id);
        await initial.ExecuteNonQueryAsync();
        await transaction.RollbackAsync();
        Assert.False(await store.ExistsAsync(id));
        Assert.Empty(await store.ReadAsync(id));
    }

    [Fact]
    public async Task AutocommitHeaderWithoutRevisionIsRejectedAndLeavesNoHeader()
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        var id = Guid.NewGuid();
        await using var connection = await store.OpenAsync();
        await using var header = store.Header(connection, id);
        var error = await Assert.ThrowsAsync<PostgresException>(() => header.ExecuteNonQueryAsync());
        Assert.Equal("23514", error.SqlState);
        Assert.Equal("CK_FunctionalPositions_InitialRevision", error.ConstraintName);
        Assert.False(await store.ExistsAsync(id));
    }

    [Fact]
    public async Task OrderedMultirowInsertHasOneConsecutiveChainAndNoMissingInitialRevision()
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        var id = Guid.NewGuid();
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var header = store.Header(connection, id);
        await header.ExecuteNonQueryAsync();
        await using var rows = new NpgsqlCommand("""
            INSERT INTO maintenance."FunctionalPositionRevisions"
                ("TerminalId","PositionId","RevisionNumber","PreviousRevisionNumber","DisplayName","TagNumber")
            VALUES(@terminal,@id,1,NULL,'First',' tag '),(@terminal,@id,2,1,'Second',NULL),(@terminal,@id,3,2,'Third',' tag ')
            """, connection);
        rows.Parameters.AddWithValue("terminal", store.TerminalId);
        rows.Parameters.AddWithValue("id", id);
        Assert.Equal(3, await rows.ExecuteNonQueryAsync());
        await transaction.CommitAsync();
        Assert.Equal([1L, 2L, 3L], (await store.ReadAsync(id)).Select(row => row.RevisionNumber));
    }

    [Theory]
    [InlineData(0L, null)]
    [InlineData(1L, 1L)]
    [InlineData(2L, 1L)]
    [InlineData(99L, 98L)]
    public async Task TheFirstRevisionCannotStartAtAnArbitrarySequence(long number, long? previous)
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        var id = Guid.NewGuid();
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var header = store.Header(connection, id);
        await header.ExecuteNonQueryAsync();
        await using var revision = store.Revision(connection, id, number, previous);
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => revision.ExecuteNonQueryAsync())).SqlState);
        await transaction.RollbackAsync();
        Assert.False(await store.ExistsAsync(id));
    }
}
