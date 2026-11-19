using System.Data;
using MegaMaintenance.Domain.Locations;
using MegaMaintenance.Domain.Terminals;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;
using Xunit.Abstractions;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class LocationHistoryMigrationTests(IdentityDatabaseFixture database, ITestOutputHelper output)
{
    [Fact]
    public async Task BaselineLockAndTriggerInstallationLeaveNoUnrecordedConcurrentWriteWindow()
    {
        var connectionString = await HistoryTestSupport.CreateDatabaseAsync(database.ConnectionString);
        await using var factory = new AuthApiFactory(connectionString, bootstrap: true);
        await using var scope = factory.Services.CreateAsyncScope();
        var maintenance = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        await maintenance.GetService<IMigrator>().MigrateAsync("20261116132335_AddTerminalLocations");
        var terminal = Terminal.Create(Guid.NewGuid(), "Synthetic migration race", TimeProvider.System);
        maintenance.Add(terminal);
        await maintenance.SaveChangesAsync();
        var location = Location.Create(Guid.NewGuid(), terminal.Id, null, "Before migration", TimeProvider.System);
        await using (var transaction = await maintenance.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            maintenance.Add(location);
            await maintenance.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        await maintenance.Database.OpenConnectionAsync();
        var migrationPid = ((NpgsqlConnection)maintenance.Database.GetDbConnection()).ProcessID;
        await using var blocker = new NpgsqlConnection(connectionString);
        await blocker.OpenAsync();
        await using var blockTransaction = await blocker.BeginTransactionAsync();
        await HistoryTestSupport.ExecuteAsync(blocker, """LOCK TABLE maintenance."Locations" IN SHARE ROW EXCLUSIVE MODE""");
        var migrationTask = RecordAuditTestStore.ThroughB26Async(maintenance);
        await using var writer = new NpgsqlConnection(connectionString);
        await writer.OpenAsync();
        await using var writerTransaction = await writer.BeginTransactionAsync(IsolationLevel.Serializable);
        await HistoryTestSupport.ExecuteAsync(writer, "SELECT pg_current_snapshot()");
        Task<(string? State, string? Message)>? writeTask = null;
        try
        {
            await WaitForLock(connectionString, migrationPid);
            writeTask = WriteAndCommit(writer, writerTransaction, location.Id);
            await WaitForLock(connectionString, writer.ProcessID);
            Assert.False(migrationTask.IsCompleted);
            Assert.False(writeTask.IsCompleted);
        }
        finally { await blockTransaction.CommitAsync(); }
        await migrationTask.WaitAsync(TimeSpan.FromSeconds(20));
        var result = await writeTask!.WaitAsync(TimeSpan.FromSeconds(20));
        output.WriteLine("Writer overlapping baseline: " + (result.State ?? "committed"));
        if (result.State is not null)
        {
            Assert.True(result.State is "40001" or "23514", result.State + ": " + result.Message);
            if (result.State == "23514") Assert.Equal("Location history baseline is missing.", result.Message);
            // An old snapshot cannot observe the newly installed baseline. Reevaluate from a fresh transaction.
            await using var fresh = new NpgsqlConnection(connectionString);
            await fresh.OpenAsync();
            await using var freshTransaction = await fresh.BeginTransactionAsync(IsolationLevel.Serializable);
            Assert.Null((await WriteAndCommit(fresh, freshTransaction, location.Id)).State);
        }
        var history = await maintenance.LocationRevisions.AsNoTracking().Where(row => row.LocationId == location.Id)
            .OrderBy(row => row.RevisionNumber).ToArrayAsync();
        Assert.Equal(["Before migration", "During migration"], history.Select(row => row.DisplayName));
        Assert.Equal([1L, 2L], history.Select(row => row.TreeVersion));
        Assert.Equal([1, 3], history.Select(row => (int)row.ChangeKind));
        Assert.Equal(location.CreatedAtUtc, (await maintenance.Locations.AsNoTracking().SingleAsync()).CreatedAtUtc);
    }

    private static async Task<(string? State, string? Message)> WriteAndCommit(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid id)
    {
        try
        {
            await using var command = new NpgsqlCommand(
                """UPDATE maintenance."Locations" SET "DisplayName"='During migration' WHERE "Id"=@id""", connection, transaction);
            command.Parameters.AddWithValue("id", id);
            await command.ExecuteNonQueryAsync();
            await transaction.CommitAsync();
            return (null, null);
        }
        catch (PostgresException error) { return (error.SqlState, error.MessageText); }
    }

    private static async Task WaitForLock(string connectionString, int pid)
    {
        await using var observer = new NpgsqlConnection(connectionString);
        await observer.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT wait_event_type='Lock' FROM pg_stat_activity WHERE pid=@pid", observer);
        command.Parameters.AddWithValue("pid", pid);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!Equals(await command.ExecuteScalarAsync(deadline.Token), true)) await Task.Delay(25, deadline.Token);
    }

    [Fact]
    public async Task MigrationRejectsAnUnpreparedPrincipalWithoutCreatingPartialHistory()
    {
        var connectionString = await HistoryTestSupport.CreateDatabaseAsync(database.ConnectionString);
        await using var factory = new AuthApiFactory(connectionString, bootstrap: true);
        await using var scope = factory.Services.CreateAsyncScope();
        var maintenance = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        await maintenance.GetService<IMigrator>().MigrateAsync("20261116132335_AddTerminalLocations");
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await HistoryTestSupport.ExecuteAsync(connection, """
            GRANT USAGE,CREATE ON SCHEMA maintenance TO mega_history_runtime;
            GRANT SELECT ON ALL TABLES IN SCHEMA maintenance TO mega_history_runtime;
            """);
        // Execute the real generated delta so EF's history-table lock cannot mask its role preflight.
        await using var unprepared = new NpgsqlConnection(HistoryTestEnvironment.RuntimeConnection(connectionString));
        await unprepared.OpenAsync();
        await using var delta = new NpgsqlCommand(
            maintenance.GetService<IMigrator>().GenerateScript("20261116132335_AddTerminalLocations", InstallationTestStore.Migration), unprepared);
        var error = await Assert.ThrowsAsync<PostgresException>(() => delta.ExecuteNonQueryAsync());
        Assert.Equal("42501", error.SqlState);
        Assert.Equal("The migration principal requires SET ROLE to the location history owner.", error.MessageText);
        await using var command = new NpgsqlCommand("""
            SELECT to_regclass('maintenance."LocationRevisions"') IS NULL,
                to_regclass('maintenance."LocationChangeSets"') IS NULL,
                to_regclass('maintenance."TerminalLocationHistoryHeads"') IS NULL
            """, connection);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        for (var i = 0; i < 3; i++) Assert.True(reader.GetBoolean(i));
        Assert.Equal(2, (await maintenance.Database.GetAppliedMigrationsAsync()).Count());
    }

    [Fact]
    public void HistoryMigrationAddsOnlyTheApprovedTablesAndCannotDropHistoryOnRollback()
    {
        using var context = new MaintenanceDesignFactory().CreateDbContext([]);
        var assembly = context.GetService<IMigrationsAssembly>();
        const string id = "20261117053448_AddLocationHistory";
        var migration = assembly.CreateMigration(assembly.Migrations[id], context.Database.ProviderName!);
        Assert.Equal(["LocationChangeSets", "LocationRevisions", "TerminalLocationHistoryHeads"],
            migration.UpOperations.OfType<CreateTableOperation>().Select(operation => operation.Name).Order());
        Assert.All(migration.UpOperations.OfType<CreateTableOperation>(), operation => Assert.Equal("maintenance", operation.Schema));
        var sql = context.GetService<IMigrator>().GenerateScript("20261116132335_AddTerminalLocations", InstallationTestStore.Migration);
        Assert.DoesNotContain("CREATE ROLE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("AspNet", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("UserSessions", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("ALTER TABLE maintenance.\"Locations\"", sql, StringComparison.Ordinal);
        Assert.Contains("LOCK TABLE", sql, StringComparison.Ordinal);
        Assert.Contains("REFERENCING OLD TABLE AS history_old_rows NEW TABLE AS history_new_rows", sql, StringComparison.Ordinal);
        Assert.Throws<NotSupportedException>(() => context.GetService<IMigrator>().GenerateScript(id, "20261116132335_AddTerminalLocations"));
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Theory]
    [InlineData("INSERT ON TABLES")]
    [InlineData("EXECUTE ON FUNCTIONS")]
    public async Task UnsafeDefaultPrivilegesFailTheMigrationAndRollBackItsEntireSchema(string privilege)
    {
        var connectionString = await HistoryTestSupport.CreateDatabaseAsync(database.ConnectionString);
        await using var factory = new AuthApiFactory(connectionString, bootstrap: true);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        await context.GetService<IMigrator>().MigrateAsync("20261116132335_AddTerminalLocations");
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await HistoryTestSupport.ExecuteAsync(connection,
            $"ALTER DEFAULT PRIVILEGES IN SCHEMA maintenance GRANT {privilege} TO mega_history_runtime");
        var error = await Assert.ThrowsAsync<PostgresException>(() => RecordAuditTestStore.ThroughB26Async(context));
        Assert.Equal("42501", error.SqlState);
        Assert.Equal("Unexpected location history privileges; operator review required.", error.MessageText);
        await using var command = new NpgsqlCommand("""SELECT to_regclass('maintenance."LocationRevisions"') IS NULL""", connection);
        Assert.Equal(true, await command.ExecuteScalarAsync());
        Assert.Equal(2, (await context.Database.GetAppliedMigrationsAsync()).Count());
    }

    [Theory]
    [InlineData("actor", "23514")]
    [InlineData("effective", "23514")]
    [InlineData("sequence", "23514")]
    [InlineData("capture", "23514")]
    [InlineData("kind", "23514")]
    [InlineData("name", "23514")]
    [InlineData("foreign-parent", "23503")]
    [InlineData("missing-previous", "23503")]
    public async Task DatabaseConstraintsProtectUnknownFactsAndRevisionLinks(string invalid, string state)
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var id = Guid.NewGuid();
        var foreign = Guid.NewGuid();
        await store.InsertAsync(id);
        await store.InsertAsync(foreign, terminalId: store.OtherTerminalId);
        var error = await Assert.ThrowsAsync<PostgresException>(() => store.ExecuteAsync("""
            INSERT INTO maintenance."LocationRevisions"
                ("TerminalId","LocationId","RevisionNumber","PreviousRevisionNumber","TreeVersion","CaptureOrdinal",
                 "DisplayName","ParentId","RecordedAtUtc","ChangeKind","ActorUserId","EffectiveAtUtc")
            VALUES(@terminal,@id,@revision,@previous,1,@capture,@name,@parent,CURRENT_TIMESTAMP,@kind,@actor,@effective)
            """, IsolationLevel.Serializable,
            LocationTestStore.Parameter("terminal", NpgsqlDbType.Uuid, store.TerminalId),
            LocationTestStore.Parameter("id", NpgsqlDbType.Uuid, id),
            LocationTestStore.Parameter("revision", NpgsqlDbType.Bigint, invalid == "missing-previous" ? 99L : 2L),
            LocationTestStore.Parameter("previous", NpgsqlDbType.Bigint, invalid == "sequence" ? DBNull.Value : invalid == "missing-previous" ? 98L : 1L),
            LocationTestStore.Parameter("capture", NpgsqlDbType.Bigint, invalid == "capture" ? 0L : 2L),
            LocationTestStore.Parameter("name", NpgsqlDbType.Text, invalid == "name" ? "\u2003" : "Synthetic"),
            LocationTestStore.Parameter("parent", NpgsqlDbType.Uuid, invalid == "foreign-parent" ? foreign : DBNull.Value),
            LocationTestStore.Parameter("kind", NpgsqlDbType.Smallint, invalid == "kind" ? (short)1 : (short)3),
            LocationTestStore.Parameter("actor", NpgsqlDbType.Uuid, invalid == "actor" ? Guid.NewGuid() : DBNull.Value),
            LocationTestStore.Parameter("effective", NpgsqlDbType.TimestampTz, invalid == "effective" ? DateTime.UtcNow : DBNull.Value)));
        Assert.Equal(state, error.SqlState);
        Assert.Single(await HistoryTestSupport.RevisionsAsync(store));
    }
}
