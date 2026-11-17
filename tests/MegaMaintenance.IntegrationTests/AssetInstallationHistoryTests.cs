using System.Data;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class AssetInstallationHistoryTests(IdentityDatabaseFixture database)
{
    [Fact]
    public async Task RevisionNumberSelectsLatestContextEvenWhenRecordedClockOrderIsReversed()
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString, isolated: true);
        var position = await store.Positions.InsertAsync("old");
        await using var connection = await store.OpenAsync();
        await using var revision = store.Positions.Revision(connection, position, 2, 1, tag: "latest");
        await revision.ExecuteNonQueryAsync();
        // Isolated DDL fault injection simulates a clock discontinuity without changing the server clock.
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            await HistoryTestSupport.ExecuteAsync(connection, $"""
                ALTER TABLE maintenance."FunctionalPositionRevisions" DISABLE TRIGGER functional_position_revisions_immutable;
                UPDATE maintenance."FunctionalPositionRevisions" SET "RecordedAtUtc"='1900-01-01T00:00:00Z'
                    WHERE "PositionId"='{position}' AND "RevisionNumber"=2;
                ALTER TABLE maintenance."FunctionalPositionRevisions" ENABLE TRIGGER functional_position_revisions_immutable;
                """);
            await transaction.CommitAsync();
        }
        var revisions = await store.Positions.ReadAsync(position);
        Assert.True(revisions[1].RecordedAtUtc < revisions[0].RecordedAtUtc);
        await store.InstallAsync(position: position);
        Assert.Equal(2, Assert.Single(await store.ReadAsync()).PositionRevisionNumber);
    }

    [Theory]
    [InlineData("missing-location")]
    [InlineData("missing-ancestor")]
    [InlineData("cycle")]
    public async Task CorruptedHistoricalCutNeverFallsBackToCurrentLocations(string corruption)
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString, isolated: true);
        var parent = Guid.NewGuid();
        await using var connection = await store.OpenAsync();
        await using (var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            // Isolated DDL fault injection creates a current Location with no captured historical row.
            await HistoryTestSupport.ExecuteAsync(connection, $"""
                ALTER TABLE maintenance."Locations" DISABLE TRIGGER locations_zz_history_insert;
                INSERT INTO maintenance."Locations"("Id","TerminalId","DisplayName","CreatedAtUtc")
                    VALUES('{parent}','{store.TerminalId}','Synthetic uncaptured ancestor',clock_timestamp());
                ALTER TABLE maintenance."Locations" ENABLE TRIGGER locations_zz_history_insert;
                """);
            await transaction.CommitAsync();
        }
        if (corruption != "missing-location")
        {
            if (corruption == "cycle")
            {
                await HistoryTestSupport.ExecuteAsync(connection, $"""
                    INSERT INTO maintenance."LocationRevisions"
                        ("TerminalId","LocationId","RevisionNumber","TreeVersion","CaptureOrdinal","DisplayName","ParentId","RecordedAtUtc","ChangeKind")
                    VALUES('{store.TerminalId}','{parent}',1,1,2,'Cyclic parent','{store.LocationId}',clock_timestamp(),2)
                    """);
            }
            // Append a deliberately inconsistent observation using the trusted DDL principal.
            await HistoryTestSupport.ExecuteAsync(connection, $"""
                INSERT INTO maintenance."LocationRevisions"
                    ("TerminalId","LocationId","RevisionNumber","PreviousRevisionNumber","TreeVersion","CaptureOrdinal",
                     "DisplayName","ParentId","RecordedAtUtc","ChangeKind")
                VALUES('{store.TerminalId}','{store.LocationId}',2,1,1,2,'Corrupt historical state','{parent}',clock_timestamp(),4)
                """);
        }
        await using var open = store.OpenCommand(connection, location: corruption == "missing-location" ? parent : null);
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => open.ExecuteScalarAsync())).SqlState);
        Assert.Empty(await store.ReadAsync());
    }

    [Fact]
    public async Task AllAncestorsResolveAtTheSameOpeningTreeVersion()
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString, isolated: true);
        var ancestors = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToArray();
        await using var connection = await store.OpenAsync();
        await using (var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            for (var index = 0; index < ancestors.Length; index++)
            {
                var parent = index == 0 ? "NULL" : $"'{ancestors[index - 1]}'";
                await HistoryTestSupport.ExecuteAsync(connection, $"""
                    INSERT INTO maintenance."Locations"("Id","TerminalId","ParentId","DisplayName","CreatedAtUtc")
                    VALUES('{ancestors[index]}','{store.TerminalId}',{parent},'Ancestor {index}',clock_timestamp())
                    """);
            }
            await HistoryTestSupport.ExecuteAsync(connection, $"""UPDATE maintenance."Locations" SET "ParentId"='{ancestors[^1]}' WHERE "Id"='{store.LocationId}'""");
            await transaction.CommitAsync();
        }
        await store.InstallAsync();
        var installation = Assert.Single(await store.ReadAsync());
        Assert.Equal(2, installation.OpenedTreeVersion);
        await using (var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await HistoryTestSupport.ExecuteAsync(connection, $"""UPDATE maintenance."Locations" SET "DisplayName"='Changed ancestor',"ParentId"=NULL WHERE "TerminalId"='{store.TerminalId}'""");
            await transaction.CommitAsync();
        }
        await using var path = new NpgsqlCommand($"""
            WITH RECURSIVE state AS MATERIALIZED (
                SELECT DISTINCT ON("LocationId") "LocationId","ParentId","DisplayName" FROM maintenance."LocationRevisions"
                WHERE "TerminalId"='{store.TerminalId}' AND "TreeVersion"<={installation.OpenedTreeVersion}
                ORDER BY "LocationId","TreeVersion" DESC,"RevisionNumber" DESC
            ), chain AS (
                SELECT *,0 depth FROM state WHERE "LocationId"='{store.LocationId}'
                UNION ALL SELECT s.*,c.depth+1 FROM state s JOIN chain c ON s."LocationId"=c."ParentId"
            ) SELECT "DisplayName" FROM chain ORDER BY depth DESC
            """, connection);
        await using var reader = await path.ExecuteReaderAsync();
        var names = new List<string>();
        while (await reader.ReadAsync()) names.Add(reader.GetString(0));
        Assert.Equal(["Ancestor 0", "Ancestor 1", "Ancestor 2", "Ancestor 3", "Ancestor 4", "Synthetic initial location"], names);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClockReversalIsRejectedWithoutClampingOrInventingTimes(bool alreadyClosed)
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString, isolated: true);
        var id = Guid.NewGuid();
        await using var connection = await store.OpenAsync();
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            // Simulate a row recorded before a backwards clock jump. The OS/database clock is untouched.
            await HistoryTestSupport.ExecuteAsync(connection, "ALTER TABLE maintenance.\"AssetInstallations\" DISABLE TRIGGER asset_installations_insert; SET LOCAL ROLE mega_asset_installation_writer");
            var closed = alreadyClosed ? "'9999-01-01T00:00:01Z'" : "NULL";
            await HistoryTestSupport.ExecuteAsync(connection, $"""
                INSERT INTO maintenance."AssetInstallations"
                    ("Id","AssetId","TerminalId","LocationId","InstallationNumber","OpenedTreeVersion","OpenedRecordedAtUtc","ClosedRecordedAtUtc")
                VALUES('{id}','{store.AssetId}','{store.TerminalId}','{store.LocationId}',1,1,'9999-01-01T00:00:00Z',{closed})
                """);
            await HistoryTestSupport.ExecuteAsync(connection, "RESET ROLE; ALTER TABLE maintenance.\"AssetInstallations\" ENABLE TRIGGER asset_installations_insert");
            await transaction.CommitAsync();
        }
        await using var command = alreadyClosed ? store.OpenCommand(connection) : InstallationTestStore.CloseCommand(connection, store.AssetId, id);
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync())).SqlState);
        var row = Assert.Single(await store.ReadAsync());
        Assert.Equal(9999, row.OpenedRecordedAtUtc.Year);
        Assert.Equal(alreadyClosed, row.ClosedRecordedAtUtc is not null);
    }
}
