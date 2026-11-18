using System.Data;
using MegaMaintenance.Domain.Terminals;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;

namespace MegaMaintenance.IntegrationTests;

internal sealed class LocationTestStore : IAsyncDisposable
{
    internal AuthApiFactory Factory { get; }
    internal string ConnectionString { get; }
    internal Guid TerminalId { get; } = Guid.NewGuid();
    internal Guid OtherTerminalId { get; } = Guid.NewGuid();

    private LocationTestStore(string connectionString)
    {
        ConnectionString = connectionString;
        Factory = new AuthApiFactory(connectionString, bootstrap: true);
    }

    internal static async Task<LocationTestStore> CreateAsync(string connectionString)
    {
        // Caller uses the existing validated loopback PostgreSQL 18 *_tests fixture.
        var store = new LocationTestStore(connectionString);
        await using var scope = store.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        await RecordAuditTestStore.ThroughB26Async(context);
        context.Terminals.AddRange(
            Terminal.Create(store.TerminalId, "Synthetic location test terminal", TimeProvider.System),
            Terminal.Create(store.OtherTerminalId, "Synthetic isolated terminal", TimeProvider.System));
        await context.SaveChangesAsync();
        return store;
    }

    internal async Task<NpgsqlConnection> OpenAsync()
    {
        var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    internal async Task ExecuteAsync(string sql, IsolationLevel isolation = IsolationLevel.Serializable, params NpgsqlParameter[] parameters)
    {
        await using var connection = await OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(isolation);
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
    }

    internal Task InsertAsync(Guid id, Guid? parentId = null, Guid? terminalId = null, string name = "Synthetic location") =>
        InsertRawAsync(id, terminalId ?? TerminalId, parentId is null ? DBNull.Value : parentId.Value, name,
            new DateTime(2026, 11, 16, 12, 0, 0, DateTimeKind.Utc));

    internal Task InsertRawAsync(object id, object terminalId, object parentId, object name, object createdAt) =>
        ExecuteAsync("""
            INSERT INTO maintenance."Locations" ("Id", "TerminalId", "ParentId", "DisplayName", "CreatedAtUtc")
            VALUES (@id, @terminal, @parent, @name, @created)
            """, IsolationLevel.Serializable,
            Parameter("id", NpgsqlDbType.Uuid, id), Parameter("terminal", NpgsqlDbType.Uuid, terminalId),
            Parameter("parent", NpgsqlDbType.Uuid, parentId), Parameter("name", NpgsqlDbType.Text, name),
            Parameter("created", NpgsqlDbType.TimestampTz, createdAt));

    internal Task ReparentAsync(Guid id, Guid? parentId) => ExecuteAsync(
        """UPDATE maintenance."Locations" SET "ParentId" = @parent WHERE "Id" = @id""", IsolationLevel.Serializable,
        Parameter("id", NpgsqlDbType.Uuid, id), Parameter("parent", NpgsqlDbType.Uuid, parentId is null ? DBNull.Value : parentId.Value));

    internal static NpgsqlParameter Parameter(string name, NpgsqlDbType type, object value) => new(name, type) { Value = value };

    internal async Task<(Guid Id, Guid? ParentId)[]> ReadAsync()
    {
        await using var connection = await OpenAsync();
        await using var command = new NpgsqlCommand(
            """SELECT "Id", "ParentId" FROM maintenance."Locations" WHERE "TerminalId" = @terminal ORDER BY "Id" """, connection);
        command.Parameters.AddWithValue("terminal", TerminalId);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<(Guid, Guid?)>();
        while (await reader.ReadAsync()) rows.Add((reader.GetGuid(0), reader.IsDBNull(1) ? null : reader.GetGuid(1)));
        return [.. rows];
    }

    public ValueTask DisposeAsync() => Factory.DisposeAsync();
}
