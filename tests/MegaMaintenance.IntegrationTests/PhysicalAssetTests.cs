using MegaMaintenance.Domain.Assets;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class PhysicalAssetTests(IdentityDatabaseFixture database)
{
    public static IEnumerable<object[]> InvalidValues()
    {
        yield return ["id", Guid.Empty, "23514"];
        foreach (var field in new[] { "id", "name", "presence", "created" }) yield return [field, DBNull.Value, "23502"];
        foreach (var field in new[] { "name", "manufacturer", "model", "serial" })
        {
            yield return [field, "", "23514"];
            foreach (var c in Enumerable.Range(0, char.MaxValue + 1).Select(value => (char)value).Where(char.IsWhiteSpace))
                yield return [field, new string(c, 3), "23514"];
        }
        yield return ["presence", (short)(-1), "23514"];
        yield return ["presence", (short)3, "23514"];
    }

    [Theory]
    [MemberData(nameof(InvalidValues))]
    public async Task DirectSqlCannotBypassIdentityNullEnumOrUnicodeChecks(string field, object value, string state)
    {
        await using var store = await AssetTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync();
        var id = Guid.NewGuid();
        await using var command = AssetTestStore.InsertCommand(connection, id, field == "serial" ? "synthetic" : null, field == "serial" ? (short)1 : (short)0);
        command.Parameters[field].Value = value;
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(state, error.SqlState);
        command.CommandText = """SELECT count(*) FROM maintenance."PhysicalAssets" WHERE "Id"=@id""";
        command.Parameters["id"].Value = id;
        Assert.Equal(0L, await command.ExecuteScalarAsync());
    }

    [Theory]
    [InlineData(0, null, true)]
    [InlineData(2, null, true)]
    [InlineData(1, " s-12 İı ", true)]
    [InlineData(1, null, false)]
    [InlineData(0, "serial", false)]
    [InlineData(2, "serial", false)]
    [InlineData(0, "", false)]
    [InlineData(2, " ", false)]
    public async Task SerialCombinationChecksDoNotLeakThroughSqlUnknown(int presence, string? serial, bool valid)
    {
        await using var store = await AssetTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync();
        var id = Guid.NewGuid();
        await using var command = AssetTestStore.InsertCommand(connection, id, serial, (short)presence);
        if (valid) Assert.Equal(1, await command.ExecuteNonQueryAsync());
        else Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync())).SqlState);
        await using var scope = store.Factory.Services.CreateAsyncScope();
        var asset = await scope.ServiceProvider.GetRequiredService<MaintenanceContext>().PhysicalAssets.AsNoTracking().SingleOrDefaultAsync(row => row.Id == id);
        if (!valid) Assert.Null(asset);
        else
        {
            Assert.NotNull(asset);
            Assert.Equal(serial, asset.SerialNumber);
            Assert.Equal((SerialNumberPresence)presence, asset.SerialNumberPresence);
            Assert.Null(asset.Manufacturer);
            Assert.Null(asset.Model);
            Assert.Equal(" Sentetik İıŞş 日本語 🔧 ", asset.DisplayName);
        }
    }

    [Fact]
    public async Task EfRoundTripPreservesDuplicateNamesSerialsAndRegistrationMicroseconds()
    {
        await using var store = await AssetTestStore.CreateAsync(database.ConnectionString);
        await using var scope = store.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        var first = PhysicalAsset.Create(Guid.NewGuid(), " Sentetik 🔧 ", " üretici ", " model ", " aB-12 ", SerialNumberPresence.Provided, TimeProvider.System);
        var second = PhysicalAsset.Create(Guid.NewGuid(), first.DisplayName, null, null, first.SerialNumber, SerialNumberPresence.Provided, TimeProvider.System);
        context.AddRange(first, second);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        var read = await context.PhysicalAssets.SingleAsync(row => row.Id == first.Id);
        Assert.Equal(first.CreatedAtUtc, read.CreatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, read.CreatedAtUtc.Kind);
        Assert.Equal(0, read.CreatedAtUtc.Ticks % 10);
        Assert.Equal(first.DisplayName, read.DisplayName);
        Assert.Equal(first.Manufacturer, read.Manufacturer);
        Assert.Equal(first.Model, read.Model);
        Assert.Equal(first.SerialNumber, read.SerialNumber);
        Assert.Equal(2, await context.PhysicalAssets.CountAsync(row => row.Id == first.Id || row.Id == second.Id));
    }

    [Theory]
    [InlineData("DisplayName", "Changed")]
    [InlineData("Manufacturer", "Changed")]
    [InlineData("Model", "Changed")]
    [InlineData("SerialNumber", "Changed")]
    [InlineData("SerialNumberPresence", SerialNumberPresence.Absent)]
    [InlineData("CreatedAtUtc", null)]
    [InlineData("Id", null)]
    public async Task EfRejectsEveryPropertyMutationBeforeSendingAnUpdate(string field, object? value)
    {
        await using var store = await AssetTestStore.CreateAsync(database.ConnectionString);
        await using var scope = store.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        var asset = PhysicalAsset.Create(Guid.NewGuid(), "Synthetic", null, null, null, SerialNumberPresence.Unknown, TimeProvider.System);
        context.Add(asset);
        await context.SaveChangesAsync();
        var originalId = asset.Id;
        if (field == "Id")
            Assert.Throws<InvalidOperationException>(() => context.Entry(asset).Property(field).CurrentValue = Guid.NewGuid());
        else
        {
            context.Entry(asset).Property(field).CurrentValue = field == "CreatedAtUtc" ? asset.CreatedAtUtc.AddSeconds(1) : value;
            await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        }
        context.ChangeTracker.Clear();
        Assert.Equal("Synthetic", (await context.PhysicalAssets.SingleAsync(row => row.Id == originalId)).DisplayName);
    }

    [Fact]
    public void ModelHasOnlyApprovedFieldsNoScopeOrSpeculativeIndexAndAllFieldsAreImmutable()
    {
        using var context = new MaintenanceDesignFactory().CreateDbContext([]);
        var entity = context.Model.FindEntityType(typeof(PhysicalAsset))!;
        Assert.Equal(["CreatedAtUtc", "DisplayName", "Id", "Manufacturer", "Model", "SerialNumber", "SerialNumberPresence"], entity.GetProperties().Select(p => p.Name).Order());
        Assert.Empty(entity.GetForeignKeys());
        Assert.Empty(entity.GetIndexes());
        Assert.All(entity.GetProperties(), p => Assert.Equal(PropertySaveBehavior.Throw, p.GetAfterSaveBehavior()));
        Assert.Equal("smallint", entity.FindProperty("SerialNumberPresence")!.GetColumnType());
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task MalformedUuidIsRejectedByPostgresTypeBeforeInsertion()
    {
        await using var store = await AssetTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync();
        await using var command = new NpgsqlCommand("""
            INSERT INTO maintenance."PhysicalAssets"("Id","DisplayName","SerialNumberPresence","CreatedAtUtc")
            VALUES ('not-a-uuid','Synthetic',0,CURRENT_TIMESTAMP)
            """, connection);
        Assert.Equal("22P02", (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync())).SqlState);
    }
}
