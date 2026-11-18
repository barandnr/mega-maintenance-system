using System.Data;
using MegaMaintenance.Domain.Locations;
using MegaMaintenance.Domain.Organizations;
using MegaMaintenance.Domain.Terminals;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class LocationHistoryQueryTests(IdentityDatabaseFixture database)
{
    [Fact]
    public async Task BaselineObservesExistingStateWithoutInventingItsPriorTimeOrActor()
    {
        var connection = await HistoryTestSupport.CreateDatabaseAsync(database.ConnectionString);
        await using var factory = new AuthApiFactory(connection, bootstrap: true);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        await context.GetService<IMigrator>().MigrateAsync("20261116132335_AddTerminalLocations");
        var terminal = Terminal.Create(Guid.NewGuid(), "Synthetic existing terminal", TimeProvider.System);
        var emptyTerminal = Terminal.Create(Guid.NewGuid(), "Synthetic empty terminal", TimeProvider.System);
        var organization = Organization.Create(Guid.NewGuid(), "Synthetic existing organization", TimeProvider.System);
        context.AddRange(terminal, emptyTerminal, organization);
        await context.SaveChangesAsync();
        var root = Location.Create(Guid.NewGuid(), terminal.Id, null, "Original root", TimeProvider.System);
        var child = Location.Create(Guid.NewGuid(), terminal.Id, root.Id, "Original child", TimeProvider.System);
        await using (var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            context.AddRange(root, child);
            await context.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        await RecordAuditTestStore.ThroughB26Async(context);
        context.ChangeTracker.Clear();
        Assert.Equal(terminal.DisplayName, (await context.Terminals.SingleAsync(row => row.Id == terminal.Id)).DisplayName);
        Assert.Equal(organization.DisplayName, (await context.Organizations.SingleAsync()).DisplayName);
        var current = await context.Locations.OrderBy(row => row.Id).ToArrayAsync();
        Assert.Equal(2, current.Length);
        Assert.Equal(root.CreatedAtUtc, Assert.Single(current, row => row.Id == root.Id).CreatedAtUtc);
        Assert.Equal(child.CreatedAtUtc, Assert.Single(current, row => row.Id == child.Id).CreatedAtUtc);
        var rows = await context.LocationRevisions.OrderBy(row => row.LocationId).ToArrayAsync();
        Assert.Equal(2, rows.Length);
        Assert.All(rows, row =>
        {
            Assert.Equal(1, row.RevisionNumber);
            Assert.Equal(1, row.TreeVersion);
            Assert.Equal(1, row.ChangeKind); // Observation, not a reconstructed creation event.
            Assert.Null(row.PreviousRevisionNumber);
            Assert.Null(row.ActorUserId);
            Assert.Null(row.EffectiveAtUtc);
            Assert.Equal(current.Single(location => location.Id == row.LocationId).DisplayName, row.DisplayName);
            Assert.Equal(current.Single(location => location.Id == row.LocationId).ParentId, row.ParentId);
        });
        var groups = await context.LocationChangeSets.ToArrayAsync();
        Assert.Equal(2, groups.Length); // Empty existing terminal also has an observed empty cut.
        Assert.All(groups, group => Assert.Equal(1, group.OriginKind));
        Assert.All(rows, row => Assert.Equal(groups.Single(group => group.TerminalId == row.TerminalId).FirstRecordedAtUtc, row.RecordedAtUtc));
        Assert.Equal(2, await context.TerminalLocationHistoryHeads.CountAsync());
        var history = (await context.Database.GetAppliedMigrationsAsync()).ToArray();
        await RecordAuditTestStore.ThroughB26Async(context);
        Assert.Equal(history, await context.Database.GetAppliedMigrationsAsync());
        Assert.Equal(2, await context.LocationRevisions.CountAsync());
    }

    [Fact]
    public async Task HistoricalPathsUseOneTerminalCutForEveryAncestorAndExcludeLaterLocations()
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var chain = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToArray();
        var names = new[] { "Sentetik Alan / A", "Bölge İı", "Pano 🔧", "Bölüm 日本語", "Montaj" };
        for (var i = 0; i < chain.Length; i++) await store.InsertAsync(chain[i], i == 0 ? null : chain[i - 1], name: names[i]);
        var otherRoot = Guid.NewGuid();
        await store.InsertAsync(otherRoot, name: "Other root");
        await store.ExecuteAsync("""UPDATE maintenance."Locations" SET "DisplayName"='Renamed root' WHERE "Id"=@id""",
            IsolationLevel.Serializable, LocationTestStore.Parameter("id", NpgsqlDbType.Uuid, chain[0]));
        await store.ReparentAsync(chain[1], otherRoot);
        var late = Guid.NewGuid();
        await store.InsertAsync(late, chain[^1], name: "Later location");
        var foreign = Guid.NewGuid();
        await store.InsertAsync(foreign, terminalId: store.OtherTerminalId, name: "Foreign root");
        Assert.Null(await HistoryTestSupport.ReadCutAsync(store, store.TerminalId, 0));
        Assert.Null(await HistoryTestSupport.ReadCutAsync(store, store.TerminalId, 999));
        var before = (await HistoryTestSupport.ReadCutAsync(store, store.TerminalId, 5))!;
        Assert.Equal(5, before.Length);
        var oldPath = Assert.Single(before, row => row.Id == chain[^1]);
        Assert.Equal(chain, oldPath.Ids);
        Assert.Equal(names, oldPath.Names);
        Assert.Equal(Enumerable.Repeat(1L, 5), oldPath.Revisions);
        var renamed = (await HistoryTestSupport.ReadCutAsync(store, store.TerminalId, 7))!;
        Assert.Equal("Renamed root", Assert.Single(renamed, row => row.Id == chain[^1]).Names[0]);
        var moved = (await HistoryTestSupport.ReadCutAsync(store, store.TerminalId, 8))!;
        var movedPath = Assert.Single(moved, row => row.Id == chain[^1]);
        Assert.Equal(new[] { otherRoot }.Concat(chain[1..]), movedPath.Ids);
        Assert.Equal(names[1..].Prepend("Other root"), movedPath.Names);
        Assert.Equal([1L, 2L, 1L, 1L, 1L], movedPath.Revisions);
        Assert.DoesNotContain(moved, row => row.Id == late || row.Id == foreign);
        Assert.Equal(7, (await HistoryTestSupport.ReadCutAsync(store, store.TerminalId, 9))!.Length);
        Assert.Equal(foreign, Assert.Single((await HistoryTestSupport.ReadCutAsync(store, store.OtherTerminalId, 1))!).Id);
        Assert.Equal(names, Assert.Single((await HistoryTestSupport.ReadCutAsync(store, store.TerminalId, 5))!, row => row.Id == chain[^1]).Names);
    }

    [Fact]
    public async Task UncommittedTransactionNeverPublishesAnIntermediateHistoricalCut()
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var id = Guid.NewGuid();
        await store.InsertAsync(id, name: "Initial");
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable);
        await HistoryTestSupport.ExecuteAsync(connection, $"""UPDATE maintenance."Locations" SET "DisplayName"='Middle' WHERE "Id"='{id}'""");
        Assert.Null(await HistoryTestSupport.ReadCutAsync(store, store.TerminalId, 2));
        Assert.Equal("Initial", Assert.Single((await HistoryTestSupport.ReadCutAsync(store, store.TerminalId, 1))!).Names[0]);
        await HistoryTestSupport.ExecuteAsync(connection, $"""UPDATE maintenance."Locations" SET "DisplayName"='Final' WHERE "Id"='{id}'""");
        Assert.Null(await HistoryTestSupport.ReadCutAsync(store, store.TerminalId, 2));
        await transaction.CommitAsync();
        var final = Assert.Single((await HistoryTestSupport.ReadCutAsync(store, store.TerminalId, 2))!);
        Assert.Equal("Final", final.Names[0]);
        Assert.Equal(3, final.Revisions[0]);
        Assert.Contains(await HistoryTestSupport.RevisionsAsync(store), row => row.DisplayName == "Middle");
    }

    [Fact]
    public async Task MissingHistoricalAncestorIsRejectedInsteadOfUsingTheCurrentParentState()
    {
        var connectionString = await HistoryTestSupport.CreateDatabaseAsync(database.ConnectionString);
        await using var store = await LocationTestStore.CreateAsync(connectionString);
        var a = Guid.NewGuid();
        var laterParent = Guid.NewGuid();
        await store.InsertAsync(a);
        await store.InsertAsync(laterParent);
        // Simulate privileged DBA corruption using INSERT only in a dedicated synthetic DB.
        // The current parent exists, but had no state at cut 1. Runtime cannot perform this INSERT.
        await store.ExecuteAsync("""
            INSERT INTO maintenance."LocationRevisions"
                ("TerminalId","LocationId","RevisionNumber","PreviousRevisionNumber","TreeVersion","CaptureOrdinal",
                 "DisplayName","ParentId","RecordedAtUtc","ChangeKind","ActorUserId","EffectiveAtUtc")
            VALUES(@terminal,@id,2,1,1,2,'Corrupt historical state',@parent,CURRENT_TIMESTAMP,4,NULL,NULL)
            """, IsolationLevel.Serializable, LocationTestStore.Parameter("terminal", NpgsqlDbType.Uuid, store.TerminalId),
            LocationTestStore.Parameter("id", NpgsqlDbType.Uuid, a), LocationTestStore.Parameter("parent", NpgsqlDbType.Uuid, laterParent));
        await Assert.ThrowsAsync<InvalidOperationException>(() => HistoryTestSupport.ReadCutAsync(store, store.TerminalId, 1));
    }

    [Fact]
    public async Task HistoryWriteFailureAbortsInsertAndUpdateAndDoesNotAdvanceTheVersion()
    {
        var connectionString = await HistoryTestSupport.CreateDatabaseAsync(database.ConnectionString);
        await using var store = await LocationTestStore.CreateAsync(connectionString);
        var id = Guid.NewGuid();
        await using (var connection = await store.OpenAsync())
            await HistoryTestSupport.ExecuteAsync(connection, """
                ALTER TABLE maintenance."LocationRevisions" ADD CONSTRAINT synthetic_history_failure CHECK ("DisplayName" <> 'Blocked history')
                """);
        var insert = await Assert.ThrowsAsync<PostgresException>(() => store.InsertAsync(id, name: "Blocked history"));
        Assert.Equal("23514", insert.SqlState);
        Assert.Equal("synthetic_history_failure", insert.ConstraintName);
        Assert.Empty(await store.ReadAsync());
        Assert.Null(await HistoryTestSupport.HeadAsync(store));
        await store.InsertAsync(id, name: "Initial");
        var update = await Assert.ThrowsAsync<PostgresException>(() => store.ExecuteAsync(
            """UPDATE maintenance."Locations" SET "DisplayName"='Blocked history' WHERE "Id"=@id""", IsolationLevel.Serializable,
            LocationTestStore.Parameter("id", NpgsqlDbType.Uuid, id)));
        Assert.Equal("23514", update.SqlState);
        Assert.Equal("Initial", Assert.Single(await HistoryTestSupport.RevisionsAsync(store)).DisplayName);
        Assert.Equal(1, (await HistoryTestSupport.HeadAsync(store))!.LastTreeVersion);
        await using var scope = store.Factory.Services.CreateAsyncScope();
        Assert.Equal("Initial", (await scope.ServiceProvider.GetRequiredService<MaintenanceContext>().Locations.SingleAsync(row => row.Id == id)).DisplayName);
    }
}
