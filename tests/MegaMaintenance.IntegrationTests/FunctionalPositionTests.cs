using MegaMaintenance.Domain.Positions;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class FunctionalPositionTests(IdentityDatabaseFixture database)
{
    public static IEnumerable<object[]> InvalidRevisionText()
    {
        yield return ["name", DBNull.Value, "23502"];
        foreach (var field in new[] { "name", "tag" })
        {
            yield return [field, "", "23514"];
            foreach (var c in Enumerable.Range(0, char.MaxValue + 1).Select(value => (char)value).Where(char.IsWhiteSpace))
                yield return [field, new string(c, 3), "23514"];
        }
    }

    [Theory]
    [MemberData(nameof(InvalidRevisionText))]
    public async Task DirectSqlEnforcesDotNetWhitespaceAndNullName(string field, object value, string state)
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var id = Guid.NewGuid();
        await using var header = store.Header(connection, id);
        await header.ExecuteNonQueryAsync();
        await using var revision = store.Revision(connection, id);
        revision.Parameters[field].Value = value;
        Assert.Equal(state, (await Assert.ThrowsAsync<PostgresException>(() => revision.ExecuteNonQueryAsync())).SqlState);
        await transaction.RollbackAsync();
        Assert.False(await store.ExistsAsync(id));
    }

    [Theory]
    [InlineData("id", "empty", "23514")]
    [InlineData("terminal", "empty", "23514")]
    [InlineData("id", "null", "23502")]
    [InlineData("terminal", "null", "23502")]
    [InlineData("created", "null", "23502")]
    [InlineData("terminal", "missing", "23503")]
    public async Task HeaderRejectsInvalidRequiredIdentityScopeAndTime(string field, string invalid, string state)
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync();
        await using var command = store.Header(connection, Guid.NewGuid());
        command.Parameters[field].Value = invalid == "null" ? DBNull.Value : invalid == "empty" ? Guid.Empty : Guid.NewGuid();
        Assert.Equal(state, (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync())).SqlState);
    }

    [Theory]
    [InlineData("id")]
    [InlineData("terminal")]
    [InlineData("number")]
    public async Task RevisionRejectsNullKeyColumns(string field)
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        var id = await store.InsertAsync();
        await using var connection = await store.OpenAsync();
        await using var command = store.Revision(connection, id, 2, 1);
        command.Parameters[field].Value = DBNull.Value;
        Assert.Equal("23502", (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync())).SqlState);
        Assert.Single(await store.ReadAsync(id));
    }

    [Theory]
    [InlineData("missing-position")]
    [InlineData("wrong-terminal")]
    [InlineData("missing-terminal")]
    public async Task CompositeForeignKeysRejectMissingOrCrossTerminalPosition(string invalid)
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        var id = await store.InsertAsync();
        await using var connection = await store.OpenAsync();
        await using var command = store.Revision(connection, invalid == "missing-position" ? Guid.NewGuid() : id, 2, 1,
            terminal: invalid == "wrong-terminal" ? store.OtherTerminalId : invalid == "missing-terminal" ? Guid.NewGuid() : store.TerminalId);
        Assert.Equal("23503", (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync())).SqlState);
        Assert.Single(await store.ReadAsync(id));
    }

    [Theory]
    [InlineData(0L, null)]
    [InlineData(-1L, null)]
    [InlineData(1L, null)]
    [InlineData(1L, 1L)]
    [InlineData(2L, null)]
    [InlineData(2L, 0L)]
    [InlineData(3L, 1L)]
    [InlineData(3L, 2L)]
    public async Task RevisionCannotReplaySkipOrLieAboutItsPredecessor(long number, long? previous)
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        var id = await store.InsertAsync();
        await using var connection = await store.OpenAsync();
        await using var command = store.Revision(connection, id, number, previous);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal("23514", error.SqlState);
        Assert.Equal("CK_PositionRevisions_Sequence", error.ConstraintName);
        Assert.Single(await store.ReadAsync(id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" fT-101 İıŞş 日本語 🔧 ")]
    [InlineData("e\u0301")]
    [InlineData("\u200B")]
    public async Task TagIsOptionalNonuniqueAcrossPositionsAndTerminalsAndNeverNormalized(string? tag)
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        var a = await store.InsertAsync(tag);
        var b = await store.InsertAsync(tag);
        var c = await store.InsertAsync(tag, store.OtherTerminalId);
        Assert.Equal(3, new[] { a, b, c }.Distinct().Count());
        foreach (var id in new[] { a, b, c }) Assert.Equal(tag, Assert.Single(await store.ReadAsync(id)).TagNumber);
    }

    [Fact]
    public async Task EfCreatesAggregateAtomicallyAndAppendsFullStatesWithoutOverwritingHistory()
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        await using var scope = store.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        var position = FunctionalPosition.Create(Guid.NewGuid(), store.TerminalId, " İlk İsim 🔧 ", " fT-101 ", TimeProvider.System);
        context.Add(position);
        await context.SaveChangesAsync();
        var first = Assert.Single(position.Revisions);
        Assert.Equal(DateTimeKind.Utc, first.RecordedAtUtc.Kind);
        Assert.True(first.RecordedAtUtc.Year >= 2026);
        Assert.Equal(0, first.RecordedAtUtc.Ticks % 10);
        context.Add(FunctionalPositionRevision.Next(store.TerminalId, position.Id, 1, " Yeni İsim ", " fT-101a "));
        await context.SaveChangesAsync();
        context.Add(FunctionalPositionRevision.Next(store.TerminalId, position.Id, 2, " Yeni İsim ", null));
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        var read = await context.FunctionalPositions.Include(row => row.Revisions).SingleAsync(row => row.Id == position.Id);
        Assert.Equal(position.CreatedAtUtc, read.CreatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, read.CreatedAtUtc.Kind);
        var revisions = read.Revisions.OrderBy(row => row.RevisionNumber).ToArray();
        Assert.Equal([1L, 2L, 3L], revisions.Select(row => row.RevisionNumber));
        Assert.Equal([null, 1L, 2L], revisions.Select(row => row.PreviousRevisionNumber));
        Assert.Equal([" İlk İsim 🔧 ", " Yeni İsim ", " Yeni İsim "], revisions.Select(row => row.DisplayName));
        Assert.Equal([" fT-101 ", " fT-101a ", null], revisions.Select(row => row.TagNumber));
        Assert.Equal(first.RecordedAtUtc, revisions[0].RecordedAtUtc);
    }

    [Fact]
    public async Task RecordingTimeIsDatabaseGeneratedEvenIfDirectSqlSuppliesAForgedTime()
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        var id = await store.InsertAsync();
        await using var connection = await store.OpenAsync();
        await using var command = store.Revision(connection, id, 2, 1);
        command.CommandText = command.CommandText.Replace("\"DisplayName\",\"TagNumber\")", "\"DisplayName\",\"TagNumber\",\"RecordedAtUtc\")", StringComparison.Ordinal)
            .Replace("@name,@tag)", "@name,@tag,'2000-01-01Z'::timestamptz)", StringComparison.Ordinal);
        var recorded = Assert.IsType<DateTime>(await command.ExecuteScalarAsync());
        Assert.True(recorded.Year >= 2026);
        Assert.Equal(recorded, (await store.ReadAsync(id))[1].RecordedAtUtc);
    }

    [Fact]
    public void ModelHasOnlyApprovedFieldsAndAllPersistedFieldsAreImmutable()
    {
        using var context = new MaintenanceDesignFactory().CreateDbContext([]);
        var header = context.Model.FindEntityType(typeof(FunctionalPosition))!;
        var revision = context.Model.FindEntityType(typeof(FunctionalPositionRevision))!;
        Assert.Equal(["CreatedAtUtc", "Id", "TerminalId"], header.GetProperties().Select(p => p.Name).Order());
        Assert.Equal(["DisplayName", "PositionId", "PreviousRevisionNumber", "RecordedAtUtc", "RevisionNumber", "TagNumber", "TerminalId"], revision.GetProperties().Select(p => p.Name).Order());
        Assert.All(header.GetProperties().Concat(revision.GetProperties()), property => Assert.Equal(PropertySaveBehavior.Throw, property.GetAfterSaveBehavior()));
        Assert.DoesNotContain(header.GetIndexes().Concat(revision.GetIndexes()), index => index.Properties.Any(p => p.Name == "TagNumber"));
        Assert.False(context.Database.HasPendingModelChanges());
    }
}
