using MegaMaintenance.Domain.Positions;
using MegaMaintenance.Domain.Terminals;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;

namespace MegaMaintenance.IntegrationTests;

internal sealed class PositionTestStore : IAsyncDisposable
{
    internal const string Migration = "20261117084707_AddFunctionalPositionRevisions";
    internal AuthApiFactory Factory { get; }
    internal string ConnectionString { get; }
    internal Guid TerminalId { get; } = Guid.NewGuid();
    internal Guid OtherTerminalId { get; } = Guid.NewGuid();

    private PositionTestStore(string connectionString)
    {
        ConnectionString = connectionString;
        Factory = new AuthApiFactory(connectionString, bootstrap: true);
    }

    internal static async Task<PositionTestStore> CreateAsync(string validatedConnection, bool isolated = false, string? migration = null)
    {
        var store = new PositionTestStore(isolated ? await HistoryTestSupport.CreateDatabaseAsync(validatedConnection) : validatedConnection);
        await using var scope = store.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        // Stage regressions keep their B2.6 boundary. B2.7 has an explicit Identity/actor prerequisite.
        await context.GetService<IMigrator>().MigrateAsync(migration ?? InstallationTestStore.Migration);
        context.AddRange(Terminal.Create(store.TerminalId, "Synthetic position terminal", TimeProvider.System),
            Terminal.Create(store.OtherTerminalId, "Synthetic separate position terminal", TimeProvider.System));
        await context.SaveChangesAsync();
        return store;
    }

    internal async Task<NpgsqlConnection> OpenAsync(bool runtime = false)
    {
        var connection = new NpgsqlConnection(runtime ? HistoryTestEnvironment.RuntimeConnection(ConnectionString) : ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    internal NpgsqlCommand Header(NpgsqlConnection connection, Guid id, Guid? terminal = null)
    {
        var command = new NpgsqlCommand("""
            INSERT INTO maintenance."FunctionalPositions"("Id","TerminalId","CreatedAtUtc") VALUES(@id,@terminal,@created)
            """, connection);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("terminal", terminal ?? TerminalId);
        command.Parameters.AddWithValue("created", NpgsqlDbType.TimestampTz, DateTime.UtcNow);
        return command;
    }

    internal NpgsqlCommand Revision(NpgsqlConnection connection, Guid id, long number = 1, long? previous = null,
        string name = " Sentetik İıŞş 日本語 🔧 ", string? tag = null, Guid? terminal = null)
    {
        var command = new NpgsqlCommand("""
            INSERT INTO maintenance."FunctionalPositionRevisions"
                ("TerminalId","PositionId","RevisionNumber","PreviousRevisionNumber","DisplayName","TagNumber")
            VALUES(@terminal,@id,@number,@previous,@name,@tag) RETURNING "RecordedAtUtc"
            """, connection);
        command.Parameters.AddWithValue("terminal", terminal ?? TerminalId);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("number", number);
        command.Parameters.AddWithValue("previous", NpgsqlDbType.Bigint, previous is null ? DBNull.Value : previous.Value);
        command.Parameters.AddWithValue("name", NpgsqlDbType.Text, name);
        command.Parameters.AddWithValue("tag", NpgsqlDbType.Text, tag is null ? DBNull.Value : tag);
        return command;
    }

    internal async Task<Guid> InsertAsync(string? tag = null, Guid? terminal = null)
    {
        var id = Guid.NewGuid();
        await using var connection = await OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var header = Header(connection, id, terminal);
        await header.ExecuteNonQueryAsync();
        await using var revision = Revision(connection, id, tag: tag, terminal: terminal);
        await revision.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
        return id;
    }

    internal async Task<FunctionalPositionRevision[]> ReadAsync(Guid id)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<MaintenanceContext>().FunctionalPositionRevisions.AsNoTracking()
            .Where(row => row.PositionId == id).OrderBy(row => row.RevisionNumber).ToArrayAsync();
    }

    internal async Task<bool> ExistsAsync(Guid id)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<MaintenanceContext>().FunctionalPositions.AnyAsync(row => row.Id == id);
    }

    public ValueTask DisposeAsync() => Factory.DisposeAsync();
}
