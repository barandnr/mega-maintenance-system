using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;

namespace MegaMaintenance.IntegrationTests;

internal sealed class AssetTestStore : IAsyncDisposable
{
    internal const string Migration = "20261117072527_AddPhysicalAssetIdentity";
    internal const string InsertSql = """
        INSERT INTO maintenance."PhysicalAssets"
            ("Id","DisplayName","Manufacturer","Model","SerialNumber","SerialNumberPresence","CreatedAtUtc")
        VALUES (@id,@name,@manufacturer,@model,@serial,@presence,@created)
        """;
    internal AuthApiFactory Factory { get; }
    internal string ConnectionString { get; }

    private AssetTestStore(string connectionString)
    {
        ConnectionString = connectionString;
        Factory = new AuthApiFactory(connectionString, bootstrap: true);
    }

    internal static async Task<AssetTestStore> CreateAsync(string validatedConnection, bool isolated = false)
    {
        var store = new AssetTestStore(isolated ? await HistoryTestSupport.CreateDatabaseAsync(validatedConnection) : validatedConnection);
        await using var scope = store.Factory.Services.CreateAsyncScope();
        await RecordAuditTestStore.ThroughB26Async(scope.ServiceProvider.GetRequiredService<MaintenanceContext>());
        return store;
    }

    internal async Task<NpgsqlConnection> OpenAsync(bool runtime = false)
    {
        var connection = new NpgsqlConnection(runtime ? HistoryTestEnvironment.RuntimeConnection(ConnectionString) : ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    internal static NpgsqlCommand InsertCommand(NpgsqlConnection connection, Guid id, string? serial = null, short presence = 0)
    {
        var command = new NpgsqlCommand(InsertSql, connection);
        command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, id);
        command.Parameters.AddWithValue("name", NpgsqlDbType.Text, " Sentetik İıŞş 日本語 🔧 ");
        command.Parameters.AddWithValue("manufacturer", NpgsqlDbType.Text, DBNull.Value);
        command.Parameters.AddWithValue("model", NpgsqlDbType.Text, DBNull.Value);
        command.Parameters.AddWithValue("serial", NpgsqlDbType.Text, serial is null ? DBNull.Value : serial);
        command.Parameters.AddWithValue("presence", NpgsqlDbType.Smallint, presence);
        command.Parameters.AddWithValue("created", NpgsqlDbType.TimestampTz, new DateTime(2026, 11, 17, 9, 0, 0, DateTimeKind.Utc).AddTicks(123450));
        return command;
    }

    public ValueTask DisposeAsync() => Factory.DisposeAsync();
}
