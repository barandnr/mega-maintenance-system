using System.Data;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class LocationHistoryTests(IdentityDatabaseFixture database)
{
    [Fact]
    public async Task NewInsertRoundTripsXid8AndRecordsUnknownActorAndEffectiveTime()
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        Assert.Null(await HistoryTestSupport.HeadAsync(store));
        var id = Guid.NewGuid();
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable);
        await using var command = new NpgsqlCommand("""
            INSERT INTO maintenance."Locations"("Id","TerminalId","DisplayName","CreatedAtUtc")
            VALUES (@id,@terminal,'Sentetik Ş日本語',CURRENT_TIMESTAMP);
            SELECT pg_current_xact_id()
            """, connection, transaction);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("terminal", store.TerminalId);
        var xid = Assert.IsType<ulong>(await command.ExecuteScalarAsync());
        await transaction.CommitAsync();
        var group = Assert.Single(await HistoryTestSupport.GroupsAsync(store));
        Assert.Equal(xid, group.DatabaseTransactionId);
        Assert.Equal(1, group.TreeVersion);
        Assert.Equal(2, group.OriginKind);
        Assert.Equal(DateTimeKind.Utc, group.FirstRecordedAtUtc.Kind);
        Assert.NotEqual(Guid.Empty, group.RecordingGenerationId);
        var head = (await HistoryTestSupport.HeadAsync(store))!;
        Assert.Equal(store.TerminalId, head.TerminalId);
        Assert.Equal(group.TreeVersion, head.LastTreeVersion);
        Assert.Equal(group.RecordingGenerationId, head.RecordingGenerationId);
        var revision = Assert.Single(await HistoryTestSupport.RevisionsAsync(store));
        Assert.Equal(id, revision.LocationId);
        Assert.Equal(store.TerminalId, revision.TerminalId);
        Assert.Equal("Sentetik Ş日本語", revision.DisplayName);
        Assert.Equal(1, revision.RevisionNumber);
        Assert.Null(revision.PreviousRevisionNumber);
        Assert.Equal(1, revision.TreeVersion);
        Assert.Equal(1, revision.CaptureOrdinal);
        Assert.Equal(2, revision.ChangeKind);
        Assert.Null(revision.ParentId);
        Assert.Null(revision.ActorUserId);
        Assert.Null(revision.EffectiveAtUtc);
        Assert.Equal(DateTimeKind.Utc, revision.RecordedAtUtc.Kind);
        Assert.Equal(0, revision.RecordedAtUtc.Ticks % 10);
    }

    [Fact]
    public async Task MultipleStatementsAndLocationsShareOneGroupAndKeepIntermediateRevisions()
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        await store.InsertAsync(a, name: "Before");
        await store.InsertAsync(b, name: "Other");
        await store.ExecuteAsync("""
            UPDATE maintenance."Locations" SET "DisplayName"='Middle' WHERE "Id"=@a;
            UPDATE maintenance."Locations" SET "DisplayName"='Final',"ParentId"=@b WHERE "Id"=@a;
            UPDATE maintenance."Locations" SET "DisplayName"='Other final' WHERE "Id"=@b
            """, IsolationLevel.Serializable, LocationTestStore.Parameter("a", NpgsqlDbType.Uuid, a),
            LocationTestStore.Parameter("b", NpgsqlDbType.Uuid, b));
        var groups = await HistoryTestSupport.GroupsAsync(store);
        Assert.Equal(3, groups.Length);
        var rows = await HistoryTestSupport.RevisionsAsync(store);
        var aRows = rows.Where(row => row.LocationId == a).ToArray();
        Assert.Equal(["Before", "Middle", "Final"], aRows.Select(row => row.DisplayName));
        Assert.Equal([1L, 2L, 3L], aRows.Select(row => row.RevisionNumber));
        Assert.Equal(new long?[] { null, 1, 2 }, aRows.Select(row => row.PreviousRevisionNumber));
        Assert.Equal([2, 3, 5], aRows.Select(row => (int)row.ChangeKind));
        Assert.Equal(b, aRows[^1].ParentId);
        var transactionRows = rows.Where(row => row.TreeVersion == 3).OrderBy(row => row.CaptureOrdinal).ToArray();
        Assert.Equal(3, transactionRows.Length);
        Assert.Equal([1L, 2L, 3L], transactionRows.Select(row => row.CaptureOrdinal));
        Assert.Equal("Other final", transactionRows[^1].DisplayName);
        var cut = (await HistoryTestSupport.ReadCutAsync(store, store.TerminalId, 3))!;
        var path = Assert.Single(cut, row => row.Id == a);
        Assert.Equal([b, a], path.Ids);
        Assert.Equal(["Other final", "Final"], path.Names);
        Assert.Equal([2L, 3L], path.Revisions);
    }

    [Fact]
    public async Task NoOpAndZeroRowsDoNotAdvanceTheHeadOrCreateGroups()
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var id = Guid.NewGuid();
        await store.InsertAsync(id);
        await store.ExecuteAsync("""
            UPDATE maintenance."Locations" SET "DisplayName"="DisplayName","ParentId"="ParentId" WHERE "Id"=@id;
            UPDATE maintenance."Locations" SET "DisplayName"='Nothing' WHERE false;
            INSERT INTO maintenance."Locations" SELECT * FROM maintenance."Locations" WHERE false
            """, IsolationLevel.Serializable, LocationTestStore.Parameter("id", NpgsqlDbType.Uuid, id));
        Assert.Single(await HistoryTestSupport.RevisionsAsync(store));
        Assert.Single(await HistoryTestSupport.GroupsAsync(store));
        Assert.Equal(1, (await HistoryTestSupport.HeadAsync(store))!.LastTreeVersion);
    }

    [Fact]
    public async Task UpsertCapturesInsertedAndUpdatedRowsExactlyOnce()
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var old = Guid.NewGuid();
        var added = Guid.NewGuid();
        await store.InsertAsync(old, name: "Old");
        await store.ExecuteAsync("""
            INSERT INTO maintenance."Locations"("Id","TerminalId","DisplayName","CreatedAtUtc")
            VALUES(@old,@terminal,'Updated',CURRENT_TIMESTAMP),(@added,@terminal,'Added',CURRENT_TIMESTAMP)
            ON CONFLICT("Id") DO UPDATE SET "DisplayName"=EXCLUDED."DisplayName"
            """, IsolationLevel.Serializable,
            LocationTestStore.Parameter("old", NpgsqlDbType.Uuid, old), LocationTestStore.Parameter("added", NpgsqlDbType.Uuid, added),
            LocationTestStore.Parameter("terminal", NpgsqlDbType.Uuid, store.TerminalId));
        var revisions = await HistoryTestSupport.RevisionsAsync(store);
        Assert.Equal(3, revisions.Length);
        Assert.Equal(2, revisions.Count(row => row.LocationId == old));
        Assert.Single(revisions, row => row.LocationId == added);
        Assert.Equal(2, revisions.Count(row => row.TreeVersion == 2));
        Assert.Equal(2, (await HistoryTestSupport.GroupsAsync(store)).Length);
    }

    [Fact]
    public async Task MultiRowUpdateUsesOneCaptureAndPreservesEveryPreviousValue()
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        foreach (var _ in Enumerable.Range(0, 4)) await store.InsertAsync(Guid.NewGuid(), name: "Before");
        await store.ExecuteAsync("""UPDATE maintenance."Locations" SET "DisplayName"='After' WHERE "TerminalId"=@terminal""",
            IsolationLevel.Serializable, LocationTestStore.Parameter("terminal", NpgsqlDbType.Uuid, store.TerminalId));
        var rows = await HistoryTestSupport.RevisionsAsync(store);
        Assert.Equal(8, rows.Length);
        var changed = rows.Where(row => row.TreeVersion == 5).ToArray();
        Assert.Equal(4, changed.Length);
        Assert.All(changed, row =>
        {
            Assert.Equal(2, row.RevisionNumber);
            Assert.Equal(1, row.PreviousRevisionNumber);
            Assert.Equal(1, row.CaptureOrdinal);
            Assert.Equal("After", row.DisplayName);
        });
        Assert.All(rows.Where(row => row.RevisionNumber == 1), row => Assert.Equal("Before", row.DisplayName));
    }

    [Fact]
    public async Task RollbackAndSavepointDiscardRevisionsCountersAndFirstHead()
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var id = Guid.NewGuid();
        await using (var connection = await store.OpenAsync())
        {
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable);
            await HistoryTestSupport.ExecuteAsync(connection, $"""
                INSERT INTO maintenance."Locations"("Id","TerminalId","DisplayName","CreatedAtUtc")
                VALUES('{id}','{store.TerminalId}','Rolled back',CURRENT_TIMESTAMP)
                """);
            await transaction.RollbackAsync();
        }
        Assert.Empty(await store.ReadAsync());
        Assert.Empty(await HistoryTestSupport.GroupsAsync(store));
        Assert.Null(await HistoryTestSupport.HeadAsync(store));
        await store.InsertAsync(id, name: "Initial");
        await using (var connection = await store.OpenAsync())
        {
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable);
            await transaction.SaveAsync("before_history");
            await HistoryTestSupport.ExecuteAsync(connection, $"""UPDATE maintenance."Locations" SET "DisplayName"='Discarded' WHERE "Id"='{id}'""");
            await transaction.RollbackAsync("before_history");
            await HistoryTestSupport.ExecuteAsync(connection, $"""UPDATE maintenance."Locations" SET "DisplayName"='Kept' WHERE "Id"='{id}'""");
            await transaction.SaveAsync("inside_group");
            await HistoryTestSupport.ExecuteAsync(connection, $"""UPDATE maintenance."Locations" SET "DisplayName"='Also discarded' WHERE "Id"='{id}'""");
            await transaction.RollbackAsync("inside_group");
            await transaction.CommitAsync();
        }
        var rows = await HistoryTestSupport.RevisionsAsync(store);
        Assert.Equal(["Initial", "Kept"], rows.Select(row => row.DisplayName));
        Assert.Equal([1L, 2L], rows.Select(row => row.TreeVersion));
        Assert.Equal(1, rows[^1].CaptureOrdinal);
        Assert.Equal(2, (await HistoryTestSupport.HeadAsync(store))!.LastTreeVersion);
    }

    [Fact]
    public async Task RejectedCycleRollsBackEarlierChangesAndLeavesNoSuccessfulHistory()
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        await store.InsertAsync(a);
        await store.InsertAsync(b, a);
        var error = await Assert.ThrowsAsync<PostgresException>(() => store.ExecuteAsync("""
            UPDATE maintenance."Locations" SET "DisplayName"='Discarded' WHERE "Id"=@b;
            UPDATE maintenance."Locations" SET "ParentId"=@b WHERE "Id"=@a
            """, IsolationLevel.Serializable, LocationTestStore.Parameter("a", NpgsqlDbType.Uuid, a),
            LocationTestStore.Parameter("b", NpgsqlDbType.Uuid, b)));
        Assert.Equal("23514", error.SqlState);
        Assert.Equal("CK_Locations_Acyclic", error.ConstraintName);
        Assert.Equal(2, (await HistoryTestSupport.RevisionsAsync(store)).Length);
        Assert.Equal(2, (await HistoryTestSupport.GroupsAsync(store)).Length);
        Assert.Equal(2, (await HistoryTestSupport.HeadAsync(store))!.LastTreeVersion);
    }
}
