using System.Data;
using Npgsql;
using Xunit.Abstractions;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class AssetInstallationTransactionTests(IdentityDatabaseFixture database, ITestOutputHelper output)
{
    [Fact]
    public async Task PositionHeaderWithoutRealRevisionCannotBeInstalled()
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        var position = Guid.NewGuid();
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var header = store.Positions.Header(connection, position);
        await header.ExecuteNonQueryAsync();
        await using var open = store.OpenCommand(connection, position: position);
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => open.ExecuteScalarAsync())).SqlState);
        await transaction.RollbackAsync();
        Assert.False(await store.Positions.ExistsAsync(position));
        Assert.Empty(await store.ReadAsync());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PreseededSessionLockCannotSuppressRealTransactionMarker(bool installationFirst, bool exclusive)
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        var position = await store.Positions.InsertAsync();
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var markerNamespace = installationFirst ? 1602602 : 1602601;
        var suffix = exclusive ? "" : "_shared";
        await HistoryTestSupport.ExecuteAsync(connection,
            $"SELECT pg_advisory_lock{suffix}({markerNamespace},hashtext('{position}'))");
        await using var open = store.OpenCommand(connection, position: position);
        await using var revision = store.Positions.Revision(connection, position, 2, 1);
        if (installationFirst) await open.ExecuteScalarAsync();
        else await revision.ExecuteNonQueryAsync();
        await HistoryTestSupport.ExecuteAsync(connection, $"""
            SELECT pg_advisory_unlock{suffix}({markerNamespace},hashtext('{position}'));
            SELECT pg_advisory_unlock_all();
            """);
        var error = installationFirst
            ? await Assert.ThrowsAsync<PostgresException>(() => revision.ExecuteNonQueryAsync())
            : await Assert.ThrowsAsync<PostgresException>(() => open.ExecuteScalarAsync());
        Assert.Equal("25000", error.SqlState);
        await transaction.RollbackAsync();
        Assert.Empty(await store.ReadAsync());
        Assert.Single(await store.Positions.ReadAsync(position));
        output.WriteLine($"Preseeded session marker installationFirst={installationFirst}, exclusive={exclusive}: unlock cannot remove real transaction marker, 25000.");
    }

    [Fact]
    public async Task DifferentPositionsCanBeRevisedAndInstalledInOneTransaction()
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        var first = await store.Positions.InsertAsync();
        var second = await store.Positions.InsertAsync();
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var revision = store.Positions.Revision(connection, first, 2, 1);
        await revision.ExecuteNonQueryAsync();
        await using var open = store.OpenCommand(connection, position: second);
        await open.ExecuteScalarAsync();
        await transaction.CommitAsync();
        Assert.Equal(second, Assert.Single(await store.ReadAsync()).FunctionalPositionId);
        Assert.Equal(2, (await store.Positions.ReadAsync(first)).Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForgedSessionMarkerAndRealHashCollisionOnlyCauseSafeDenial(bool collision)
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString, isolated: true);
        // Synthetic distinct UUIDs whose PostgreSQL 18 hashtext values collide. Validate the collision in DB.
        var first = Guid.Parse("fb9bcb0b-0d64-0942-127a-d89c71893675");
        var second = Guid.Parse("84d98912-251e-c042-018c-bc5935cf3cb4");
        await using var connection = await store.OpenAsync();
        await using (var setup = await connection.BeginTransactionAsync())
        {
            foreach (var id in new[] { first, second })
            {
                await using var header = store.Positions.Header(connection, id);
                await header.ExecuteNonQueryAsync();
                await using var initial = store.Positions.Revision(connection, id);
                await initial.ExecuteNonQueryAsync();
            }
            await setup.CommitAsync();
        }
        await using var hash = new NpgsqlCommand($"SELECT hashtext('{first}')=hashtext('{second}')", connection);
        Assert.Equal(true, await hash.ExecuteScalarAsync());
        await using var transaction = await connection.BeginTransactionAsync();
        if (collision)
        {
            await using var revision = store.Positions.Revision(connection, first, 2, 1);
            await revision.ExecuteNonQueryAsync();
        }
        else await HistoryTestSupport.ExecuteAsync(connection, $"SELECT pg_advisory_lock_shared(1602601,hashtext('{second}'))");
        await using var open = store.OpenCommand(connection, position: second);
        Assert.Equal("25000", (await Assert.ThrowsAsync<PostgresException>(() => open.ExecuteScalarAsync())).SqlState);
        await transaction.RollbackAsync();
        await HistoryTestSupport.ExecuteAsync(connection, "SELECT pg_advisory_unlock_all()");
        Assert.Empty(await store.ReadAsync());
        output.WriteLine($"Production forged marker/hash collision collision={collision}: safe denial 25000, no installation.");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ProductionMarkerRejectsBothOrdersForOpeningAndClosingAfterUnlockAndGuc(bool installationFirst, bool close)
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        var position = await store.Positions.InsertAsync();
        var original = close ? await store.InstallAsync(position: position) : Guid.Empty;
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var installation = close ? InstallationTestStore.CloseCommand(connection, store.AssetId, original)
            : store.OpenCommand(connection, position: position);
        await using var revision = store.Positions.Revision(connection, position, 2, 1);
        if (installationFirst) await installation.ExecuteNonQueryAsync();
        else await revision.ExecuteNonQueryAsync();
        await HistoryTestSupport.ExecuteAsync(connection, $"""
            SET LOCAL app.installation_marker='false';
            SELECT pg_advisory_unlock_all();
            SELECT pg_advisory_unlock(1602601,hashtext('{position}'));
            SELECT pg_advisory_unlock_shared(1602602,hashtext('{position}'));
            """);
        await transaction.SaveAsync("after_first");
        var error = installationFirst
            ? await Assert.ThrowsAsync<PostgresException>(() => revision.ExecuteNonQueryAsync())
            : await Assert.ThrowsAsync<PostgresException>(() => installation.ExecuteNonQueryAsync());
        Assert.Equal("25000", error.SqlState);
        await transaction.RollbackAsync("after_first");
        // Releasing a session lock or rolling back only the failing operation cannot erase the earlier marker.
        error = installationFirst
            ? await Assert.ThrowsAsync<PostgresException>(() => revision.ExecuteNonQueryAsync())
            : await Assert.ThrowsAsync<PostgresException>(() => installation.ExecuteNonQueryAsync());
        Assert.Equal("25000", error.SqlState);
        await transaction.RollbackAsync();
        Assert.Single(await store.Positions.ReadAsync(position));
        if (close) Assert.Null(Assert.Single(await store.ReadAsync()).ClosedRecordedAtUtc);
        else Assert.Empty(await store.ReadAsync());
        output.WriteLine($"Production marker installationFirst={installationFirst}, close={close}: 25000 twice, full rollback.");
    }

    [Theory]
    [InlineData(IsolationLevel.Serializable)]
    [InlineData(IsolationLevel.RepeatableRead)]
    public async Task DisallowedIsolationCannotOpenOrClose(IsolationLevel isolation)
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        var original = await store.InstallAsync();
        await using var connection = await store.OpenAsync();
        await using (var transaction = await connection.BeginTransactionAsync(isolation))
        {
            await using var open = store.OpenCommand(connection);
            Assert.Equal("25000", (await Assert.ThrowsAsync<PostgresException>(() => open.ExecuteScalarAsync())).SqlState);
            await transaction.RollbackAsync();
        }
        await using (var transaction = await connection.BeginTransactionAsync(isolation))
        {
            await using var close = InstallationTestStore.CloseCommand(connection, store.AssetId, original);
            Assert.Equal("25000", (await Assert.ThrowsAsync<PostgresException>(() => close.ExecuteNonQueryAsync())).SqlState);
            await transaction.RollbackAsync();
        }
        Assert.Null(Assert.Single(await store.ReadAsync()).ClosedRecordedAtUtc);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActualLocationWritesAndInstallationCannotShareTransaction(bool locationFirst)
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(locationFirst ? IsolationLevel.Serializable : IsolationLevel.ReadCommitted);
        await transaction.SaveAsync("operations");
        var location = $"""UPDATE maintenance."Locations" SET "DisplayName"='Uncommitted rename' WHERE "Id"='{store.LocationId}'""";
        await using var open = store.OpenCommand(connection);
        if (locationFirst)
        {
            await HistoryTestSupport.ExecuteAsync(connection, location);
            Assert.Equal("25000", (await Assert.ThrowsAsync<PostgresException>(() => open.ExecuteScalarAsync())).SqlState);
        }
        else
        {
            await open.ExecuteScalarAsync();
            await InstallationTestStore.AssertErrorAsync(connection, location, "25000");
        }
        await transaction.RollbackAsync("operations");
        await transaction.CommitAsync();
        Assert.Empty(await store.ReadAsync());
    }

    [Fact]
    public async Task SavepointRollbackRemovesOpeningAndMarkerAndReusesNumber()
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        var position = await store.Positions.InsertAsync();
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await transaction.SaveAsync("opening");
        await using var open = store.OpenCommand(connection, position: position);
        await open.ExecuteScalarAsync();
        await transaction.RollbackAsync("opening");
        await using var revision = store.Positions.Revision(connection, position, 2, 1);
        await revision.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
        Assert.Empty(await store.ReadAsync());
        await store.InstallAsync(position: position);
        var row = Assert.Single(await store.ReadAsync());
        Assert.Equal(1, row.InstallationNumber);
        Assert.Equal(2, row.PositionRevisionNumber);
    }

    [Fact]
    public async Task CommitFailureFromRealDeferredConstraintRollsBackCloseAndReopen()
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        var destination = await store.AddLocationAsync();
        var original = await store.InstallAsync();
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await HistoryTestSupport.ExecuteAsync(connection,
            $"SELECT maintenance.asset_installation_move('{store.AssetId}','{original}','{destination}')");
        await using var incompleteHeader = store.Positions.Header(connection, Guid.NewGuid());
        await incompleteHeader.ExecuteNonQueryAsync();
        var error = await Assert.ThrowsAsync<PostgresException>(() => transaction.CommitAsync());
        Assert.Equal("23514", error.SqlState);
        Assert.Equal("CK_FunctionalPositions_InitialRevision", error.ConstraintName);
        var row = Assert.Single(await store.ReadAsync());
        Assert.Equal(original, row.Id);
        Assert.Equal(store.LocationId, row.LocationId);
        Assert.Equal(1, row.InstallationNumber);
        Assert.Null(row.ClosedRecordedAtUtc);
        output.WriteLine("Actual deferred constraint COMMIT failure: 23514; close and reopen both rolled back.");
    }

    [Fact]
    public async Task FailedReplacementAndSavepointMoveLeaveOriginalOpenAndNumberConsecutive()
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        var destination = await store.AddLocationAsync();
        var original = await store.InstallAsync();
        var alreadyInstalled = await store.AddAssetAsync();
        await store.InstallAsync(alreadyInstalled);
        await using var connection = await store.OpenAsync();
        await InstallationTestStore.AssertErrorAsync(connection,
            $"SELECT maintenance.asset_installation_replace('{store.AssetId}','{original}','{alreadyInstalled}')", "23505");
        Assert.All(await store.ReadAsync(), row => Assert.Null(row.ClosedRecordedAtUtc));
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            await transaction.SaveAsync("move");
            await HistoryTestSupport.ExecuteAsync(connection,
                $"SELECT maintenance.asset_installation_move('{store.AssetId}','{original}','{destination}')");
            await transaction.RollbackAsync("move");
            await transaction.CommitAsync();
        }
        Assert.All(await store.ReadAsync(), row => Assert.Null(row.ClosedRecordedAtUtc));
        var originalAfterRollback = Assert.Single((await store.ReadAsync()), row => row.AssetId == store.AssetId);
        Assert.Equal(original, originalAfterRollback.Id);
        Assert.Equal(store.LocationId, originalAfterRollback.LocationId);
        await HistoryTestSupport.ExecuteAsync(connection,
            $"SELECT maintenance.asset_installation_move('{store.AssetId}','{original}','{destination}')");
        var rows = (await store.ReadAsync()).Where(row => row.AssetId == store.AssetId).ToArray();
        Assert.Equal([1L, 2L], rows.Select(row => row.InstallationNumber));
        Assert.Equal(destination, rows[1].LocationId);
    }

    [Fact]
    public async Task RawMultirowInsertIsAtomicAndCannotForgeHistoryOrEffectiveTime()
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        var other = await store.AddAssetAsync();
        await using var connection = await store.OpenAsync();
        await HistoryTestSupport.ExecuteAsync(connection, "SET ROLE mega_asset_installation_writer");
        await InstallationTestStore.AssertErrorAsync(connection, $"""
            INSERT INTO maintenance."AssetInstallations"("Id","AssetId","TerminalId","LocationId") VALUES
                (gen_random_uuid(),'{store.AssetId}','{store.TerminalId}','{store.LocationId}'),
                (gen_random_uuid(),'{other}','{store.TerminalId}','{Guid.NewGuid()}')
            """, "23503");
        Assert.Empty(await store.ReadAsync());
        await InstallationTestStore.AssertErrorAsync(connection, $"""
            INSERT INTO maintenance."AssetInstallations"("Id","AssetId","TerminalId","LocationId","InstalledEffectiveAtUtc")
            VALUES(gen_random_uuid(),'{store.AssetId}','{store.TerminalId}','{store.LocationId}',clock_timestamp())
            """, "23514");
        await HistoryTestSupport.ExecuteAsync(connection, $"""
            INSERT INTO maintenance."AssetInstallations"("Id","AssetId","TerminalId","LocationId","OpenedRecordedAtUtc")
            VALUES(gen_random_uuid(),'{store.AssetId}','{store.TerminalId}','{store.LocationId}','1900-01-01T00:00:00Z')
            """);
        var row = Assert.Single(await store.ReadAsync());
        Assert.True(row.OpenedRecordedAtUtc > DateTime.UtcNow.AddMinutes(-1));
        Assert.Equal(1, row.InstallationNumber);
    }
}
