using System.Data;
using MegaMaintenance.Domain.Assets;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;

namespace MegaMaintenance.IntegrationTests;

internal sealed class InstallationTestStore(PositionTestStore positions) : IAsyncDisposable
{
    internal const string Migration = "20261117124406_AddAssetInstallationHistory";
    internal const string Writer = "mega_asset_installation_writer";
    internal PositionTestStore Positions { get; } = positions;
    internal string ConnectionString => Positions.ConnectionString;
    internal Guid TerminalId => Positions.TerminalId;
    internal Guid OtherTerminalId => Positions.OtherTerminalId;
    internal Guid LocationId { get; } = Guid.NewGuid();
    internal Guid OtherLocationId { get; } = Guid.NewGuid();
    internal Guid AssetId { get; } = Guid.NewGuid();

    internal static async Task<InstallationTestStore> CreateAsync(string connection, bool isolated = false, bool seedAsset = true)
    {
        var store = new InstallationTestStore(await PositionTestStore.CreateAsync(connection, isolated));
        await using var db = await store.OpenAsync();
        await using (var transaction = await db.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await HistoryTestSupport.ExecuteAsync(db, $"""
                INSERT INTO maintenance."Locations"("Id","TerminalId","DisplayName","CreatedAtUtc")
                VALUES('{store.LocationId}','{store.TerminalId}','Synthetic initial location',clock_timestamp()),
                    ('{store.OtherLocationId}','{store.OtherTerminalId}','Synthetic other location',clock_timestamp());
                """);
            await transaction.CommitAsync();
        }
        if (seedAsset)
        {
            await using var asset = AssetTestStore.InsertCommand(db, store.AssetId);
            await asset.ExecuteNonQueryAsync();
        }
        return store;
    }

    internal Task<NpgsqlConnection> OpenAsync(bool runtime = false) => Positions.OpenAsync(runtime);

    internal NpgsqlCommand OpenCommand(NpgsqlConnection connection, Guid? asset = null, Guid? terminal = null,
        Guid? location = null, Guid? position = null, long? tree = null, long? revision = null)
    {
        var command = new NpgsqlCommand("""
            SELECT "Id" FROM maintenance.asset_installation_open(@asset,@terminal,@location,@position,@tree,@revision)
            """, connection);
        command.Parameters.AddWithValue("asset", asset ?? AssetId);
        command.Parameters.AddWithValue("terminal", terminal ?? TerminalId);
        command.Parameters.AddWithValue("location", location ?? LocationId);
        command.Parameters.AddWithValue("position", NpgsqlDbType.Uuid, position is null ? DBNull.Value : position);
        command.Parameters.AddWithValue("tree", NpgsqlDbType.Bigint, tree is null ? DBNull.Value : tree);
        command.Parameters.AddWithValue("revision", NpgsqlDbType.Bigint, revision is null ? DBNull.Value : revision);
        return command;
    }

    internal async Task<Guid> InstallAsync(Guid? asset = null, Guid? position = null)
    {
        await using var connection = await OpenAsync();
        await using var command = OpenCommand(connection, asset: asset, position: position);
        return Assert.IsType<Guid>(await command.ExecuteScalarAsync());
    }

    internal static NpgsqlCommand CloseCommand(NpgsqlConnection connection, Guid asset, Guid installation)
    {
        var command = new NpgsqlCommand("SELECT maintenance.asset_installation_close(@asset,@installation)", connection);
        command.Parameters.AddWithValue("asset", asset);
        command.Parameters.AddWithValue("installation", installation);
        return command;
    }

    internal async Task<AssetInstallation[]> ReadAsync()
    {
        await using var scope = Positions.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<MaintenanceContext>().AssetInstallations.AsNoTracking()
            .Where(row => row.TerminalId == TerminalId || row.TerminalId == OtherTerminalId)
            .OrderBy(row => row.AssetId).ThenBy(row => row.InstallationNumber).ToArrayAsync();
    }

    internal async Task<Guid> AddAssetAsync()
    {
        var id = Guid.NewGuid();
        await using var connection = await OpenAsync();
        await using var command = AssetTestStore.InsertCommand(connection, id);
        await command.ExecuteNonQueryAsync();
        return id;
    }

    internal async Task<Guid> AddLocationAsync()
    {
        var id = Guid.NewGuid();
        await using var connection = await OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable);
        await using var command = new NpgsqlCommand("""
            INSERT INTO maintenance."Locations"("Id","TerminalId","DisplayName","CreatedAtUtc")
            VALUES(@id,@terminal,'Synthetic move destination',clock_timestamp())
            """, connection);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("terminal", TerminalId);
        await command.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
        return id;
    }

    internal static async Task AssertErrorAsync(NpgsqlConnection connection, string sql, string state)
    {
        var error = await Assert.ThrowsAsync<PostgresException>(() => HistoryTestSupport.ExecuteAsync(connection, sql));
        Assert.Equal(state, error.SqlState);
    }

    public ValueTask DisposeAsync() => Positions.DisposeAsync();
}
