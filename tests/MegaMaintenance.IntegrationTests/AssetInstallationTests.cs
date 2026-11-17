using System.Data;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class AssetInstallationTests(IdentityDatabaseFixture database)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SameLocationMoveRejectsEvenPositionChangeAndValidMoveReusesNextNumber(bool changePosition)
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        var destination = await store.AddLocationAsync();
        var originalPosition = await store.Positions.InsertAsync("Original move context");
        var requestedPosition = changePosition ? await store.Positions.InsertAsync("Different move context") : originalPosition;
        var original = await store.InstallAsync(position: originalPosition);
        var before = Assert.Single(await store.ReadAsync());
        await using var connection = await store.OpenAsync();
        await InstallationTestStore.AssertErrorAsync(connection,
            $"SELECT maintenance.asset_installation_move('{store.AssetId}','{original}','{store.LocationId}','{requestedPosition}')", "23514");
        var after = Assert.Single(await store.ReadAsync());
        Assert.Equal(original, after.Id);
        Assert.Equal(store.AssetId, after.AssetId);
        Assert.Equal(store.LocationId, after.LocationId);
        Assert.Equal(originalPosition, after.FunctionalPositionId);
        Assert.Equal(before.PositionRevisionNumber, after.PositionRevisionNumber);
        Assert.Equal(before.OpenedRecordedAtUtc, after.OpenedRecordedAtUtc);
        Assert.Equal(before.OpenedTreeVersion, after.OpenedTreeVersion);
        Assert.Equal(1, after.InstallationNumber);
        Assert.Null(after.ClosedRecordedAtUtc);

        await InstallationTestStore.AssertErrorAsync(connection,
            $"SELECT maintenance.asset_installation_move('{Guid.NewGuid()}','{original}','{destination}')", "23514");
        await InstallationTestStore.AssertErrorAsync(connection,
            $"SELECT maintenance.asset_installation_move('{store.AssetId}','{Guid.NewGuid()}','{destination}')", "23514");
        await InstallationTestStore.AssertErrorAsync(connection,
            $"SELECT maintenance.asset_installation_move('{store.AssetId}','{original}','{store.OtherLocationId}')", "23503");
        Assert.Null(Assert.Single(await store.ReadAsync()).ClosedRecordedAtUtc);

        await HistoryTestSupport.ExecuteAsync(connection,
            $"SELECT maintenance.asset_installation_move('{store.AssetId}','{original}','{destination}','{requestedPosition}')");
        var rows = await store.ReadAsync();
        Assert.Equal([1L, 2L], rows.Select(row => row.InstallationNumber));
        Assert.Equal(original, rows[0].Id);
        Assert.NotNull(rows[0].ClosedRecordedAtUtc);
        Assert.Null(rows[1].ClosedRecordedAtUtc);
        Assert.Equal(destination, rows[1].LocationId);
        Assert.Equal(requestedPosition, rows[1].FunctionalPositionId);
        Assert.All(rows, row => Assert.Equal((store.AssetId, store.TerminalId), (row.AssetId, row.TerminalId)));
    }

    [Fact]
    public async Task FirstInstallationHasDatabaseCutTimesAndOptionalPositionAndMultipleAssetsCanShareContext()
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        var position = await store.Positions.InsertAsync("initial tag");
        var id = await store.InstallAsync();
        var other = await store.AddAssetAsync();
        await store.InstallAsync(other, position);
        var third = await store.AddAssetAsync();
        await store.InstallAsync(third, position);
        var rows = await store.ReadAsync();
        Assert.Equal(3, rows.Length);
        var first = Assert.Single(rows, row => row.Id == id);
        Assert.Null(first.FunctionalPositionId);
        Assert.Null(first.PositionRevisionNumber);
        Assert.All(rows, row =>
        {
            Assert.Equal(1, row.InstallationNumber);
            Assert.Equal(1, row.OpenedTreeVersion);
            Assert.Equal(store.LocationId, row.LocationId);
            Assert.Equal(store.TerminalId, row.TerminalId);
            Assert.NotEqual(Guid.Empty, row.AssetId);
            Assert.Equal(DateTimeKind.Utc, row.OpenedRecordedAtUtc.Kind);
            Assert.Equal(0, row.OpenedRecordedAtUtc.Ticks % 10);
            Assert.Null(row.ClosedRecordedAtUtc);
            Assert.Null(row.InstalledEffectiveAtUtc);
            Assert.Null(row.RemovedEffectiveAtUtc);
        });
        Assert.All(rows.Where(row => row.FunctionalPositionId is not null), row => Assert.Equal(1, row.PositionRevisionNumber));
    }

    [Theory]
    [InlineData("asset")]
    [InlineData("location")]
    [InlineData("terminal")]
    [InlineData("cross-location")]
    [InlineData("position")]
    [InlineData("cross-position")]
    public async Task MissingAndCrossTerminalReferencesFailWithoutRows(string reference)
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        var crossPosition = await store.Positions.InsertAsync(terminal: store.OtherTerminalId);
        await using var connection = await store.OpenAsync();
        await using var command = store.OpenCommand(connection,
            asset: reference == "asset" ? Guid.NewGuid() : null,
            terminal: reference == "terminal" ? Guid.NewGuid() : null,
            location: reference == "location" ? Guid.NewGuid() : reference == "cross-location" ? store.OtherLocationId : null,
            position: reference == "position" ? Guid.NewGuid() : reference == "cross-position" ? crossPosition : null);
        Assert.Equal("23503", (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteScalarAsync())).SqlState);
        Assert.Empty(await store.ReadAsync());
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(2, null)]
    [InlineData(null, 0)]
    [InlineData(null, 2)]
    public async Task StaleClientCutAndRevisionPreconditionsFail(int? tree, int? revision)
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        var position = await store.Positions.InsertAsync();
        await using var connection = await store.OpenAsync();
        // Version/revision 2 are real, FK-valid historical values. They must still fail as stale preconditions.
        for (var number = 2; number <= 3; number++)
        {
            await using (var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable))
            {
                await HistoryTestSupport.ExecuteAsync(connection,
                    $"""UPDATE maintenance."Locations" SET "DisplayName"='Synthetic revision {number}' WHERE "Id"='{store.LocationId}'""");
                await transaction.CommitAsync();
            }
            await using var append = store.Positions.Revision(connection, position, number, number - 1);
            await append.ExecuteNonQueryAsync();
        }
        await using var command = store.OpenCommand(connection, position: position, tree: tree, revision: revision);
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteScalarAsync())).SqlState);
        Assert.Empty(await store.ReadAsync());
    }

    [Fact]
    public async Task DuplicateOpenCloseOnceStaleCloseAndCrossTerminalTransferAreRejected()
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        var first = await store.InstallAsync();
        await using var connection = await store.OpenAsync();
        await using var duplicate = store.OpenCommand(connection);
        Assert.Equal("23505", (await Assert.ThrowsAsync<PostgresException>(() => duplicate.ExecuteScalarAsync())).SqlState);
        await using var wrongAsset = InstallationTestStore.CloseCommand(connection, Guid.NewGuid(), first);
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => wrongAsset.ExecuteNonQueryAsync())).SqlState);
        await using var close = InstallationTestStore.CloseCommand(connection, store.AssetId, first);
        await close.ExecuteNonQueryAsync();
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => close.ExecuteNonQueryAsync())).SqlState);
        await using var crossTerminal = store.OpenCommand(connection, terminal: store.OtherTerminalId, location: store.OtherLocationId);
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => crossTerminal.ExecuteScalarAsync())).SqlState);
        var second = await store.InstallAsync();
        Assert.NotEqual(first, second);
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => close.ExecuteNonQueryAsync())).SqlState);
        var rows = await store.ReadAsync();
        Assert.Equal([1L, 2L], rows.Select(row => row.InstallationNumber));
        Assert.NotNull(rows[0].ClosedRecordedAtUtc);
        Assert.Null(rows[1].ClosedRecordedAtUtc);
    }

    [Fact]
    public async Task RenameReparentAndTagRevisionPreserveRecordedInstallationAndFullHistoricalPath()
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        var position = await store.Positions.InsertAsync("old tag");
        var installation = await store.InstallAsync(position: position);
        var before = Assert.Single(await store.ReadAsync());
        var parent = Guid.NewGuid();
        await using var connection = await store.OpenAsync();
        await using (var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await HistoryTestSupport.ExecuteAsync(connection, $"""
                INSERT INTO maintenance."Locations"("Id","TerminalId","DisplayName","CreatedAtUtc")
                    VALUES('{parent}','{store.TerminalId}','Synthetic parent',clock_timestamp());
                UPDATE maintenance."Locations" SET "DisplayName"='Renamed',"ParentId"='{parent}' WHERE "Id"='{store.LocationId}';
                """);
            await transaction.CommitAsync();
        }
        await using var revision = store.Positions.Revision(connection, position, 2, 1, tag: "new tag");
        await revision.ExecuteNonQueryAsync();
        var after = Assert.Single(await store.ReadAsync());
        Assert.Equal(installation, after.Id);
        Assert.Equal(before.OpenedTreeVersion, after.OpenedTreeVersion);
        Assert.Equal(before.PositionRevisionNumber, after.PositionRevisionNumber);
        Assert.Null(after.ClosedRecordedAtUtc);
        await using var historical = new NpgsqlCommand($"""
            SELECT l."DisplayName",l."ParentId",p."TagNumber" FROM maintenance."AssetInstallations" i
            JOIN LATERAL(SELECT * FROM maintenance."LocationRevisions" r WHERE r."TerminalId"=i."TerminalId"
                AND r."LocationId"=i."LocationId" AND r."TreeVersion"<=i."OpenedTreeVersion"
                ORDER BY r."TreeVersion" DESC,r."RevisionNumber" DESC LIMIT 1) l ON true
            JOIN maintenance."FunctionalPositionRevisions" p ON p."TerminalId"=i."TerminalId"
                AND p."PositionId"=i."FunctionalPositionId" AND p."RevisionNumber"=i."PositionRevisionNumber"
            WHERE i."Id"='{installation}'
            """, connection);
        await using var reader = await historical.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal("Synthetic initial location", reader.GetString(0));
        Assert.True(reader.IsDBNull(1));
        Assert.Equal("old tag", reader.GetString(2));
    }

    [Fact]
    public async Task MoveAndReplacementAreAtomicAndKeepPermanentAssetIdentities()
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString);
        var position = await store.Positions.InsertAsync("Synthetic replacement context");
        var original = await store.InstallAsync(position: position);
        await using var connection = await store.OpenAsync();
        await InstallationTestStore.AssertErrorAsync(connection,
            $"SELECT maintenance.asset_installation_move('{store.AssetId}','{original}','{Guid.NewGuid()}')", "23503");
        Assert.Null(Assert.Single(await store.ReadAsync()).ClosedRecordedAtUtc);
        var destination = Guid.NewGuid();
        await using (var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await HistoryTestSupport.ExecuteAsync(connection, $"""
                INSERT INTO maintenance."Locations"("Id","TerminalId","DisplayName","CreatedAtUtc")
                VALUES('{destination}','{store.TerminalId}','Synthetic move destination',clock_timestamp())
                """);
            await transaction.CommitAsync();
        }
        await HistoryTestSupport.ExecuteAsync(connection,
            $"SELECT maintenance.asset_installation_move('{store.AssetId}','{original}','{destination}','{position}')");
        var moved = (await store.ReadAsync())[1];
        Assert.Equal(destination, moved.LocationId);
        Assert.Equal(2, moved.OpenedTreeVersion);
        var replacement = await store.AddAssetAsync();
        await HistoryTestSupport.ExecuteAsync(connection,
            $"SELECT maintenance.asset_installation_replace('{store.AssetId}','{moved.Id}','{replacement}')");
        var rows = await store.ReadAsync();
        Assert.Equal(3, rows.Length);
        Assert.Equal(2, rows.Count(row => row.AssetId == store.AssetId && row.ClosedRecordedAtUtc is not null));
        var installedReplacement = Assert.Single(rows, row => row.ClosedRecordedAtUtc is null);
        Assert.Equal(replacement, installedReplacement.AssetId);
        Assert.Equal(destination, installedReplacement.LocationId);
        Assert.Equal(position, installedReplacement.FunctionalPositionId);
        await using var close = InstallationTestStore.CloseCommand(connection, replacement, rows.Single(row => row.AssetId == replacement).Id);
        await close.ExecuteNonQueryAsync();
        await using var assets = new NpgsqlCommand($"""SELECT count(*) FROM maintenance."PhysicalAssets" WHERE "Id" IN('{store.AssetId}','{replacement}')""", connection);
        Assert.Equal(2L, await assets.ExecuteScalarAsync());
    }
}
