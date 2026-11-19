using System.Data;
using MegaMaintenance.Domain.Records;
using MegaMaintenance.Domain.Terminals;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class RecordAuditTests(IdentityDatabaseFixture database)
{
    [Fact]
    public async Task LegacyCaptureCoversAllEightKindsPreservesSourceTimesAndNeverInventsActorsOrAssociations()
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        var rows = await store.ResponsibilitiesAsync();
        Assert.Equal(Enumerable.Range(1, 8), rows.Select(row => (int)row.TargetKind).Distinct().Order());
        Assert.All(rows, row =>
        {
            Assert.Equal(RecordOriginKind.LegacyObservation, row.OriginKind);
            Assert.Null(row.CreatedByAccountId);
            Assert.Null(row.WorkAssociationId);
            Assert.NotNull(row.CreatedRecordedAtUtc); // Every current source kind has an actual timestamp.
            Assert.True(row.ObservedAtUtc >= row.CreatedRecordedAtUtc);
        });
        var asset = Assert.Single(rows, row => row.TargetAssetId == store.Installations.AssetId);
        Assert.Null(asset.WorkTerminalId);
        Assert.Null(asset.WorkOrganizationId);
        Assert.Equal(new DateTime(2026, 11, 17, 9, 0, 0, DateTimeKind.Utc).AddTicks(123450), asset.CreatedRecordedAtUtc);
        Assert.All(await store.AuditsAsync(), row =>
        {
            Assert.Equal(AuditActorKind.Unknown, row.ActorKind);
            Assert.Null(row.ActorAccountId);
            Assert.Equal(AuditReasonCode.LegacyObservation, row.ReasonCode);
        });
        await store.MigrateAsync();
        Assert.Equal(rows.Select(row => row.Id).Order(), (await store.ResponsibilitiesAsync()).Select(row => row.Id).Order());
    }

    [Fact]
    public async Task RecordResponsibilityAndBothAuditEventsCommitTogetherWithRealA2ActorAndIndependentCorrelation()
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        var id = Guid.NewGuid();
        await using var scope = store.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        var unit = new RecordAuditTransaction(context, new RecordAuditTestStore.ServerActor(store.Session));
        var before = DateTime.UtcNow.AddSeconds(-1);
        await unit.ExecuteAsync(_ =>
        {
            context.Terminals.Add(Terminal.Create(id, "Synthetic atomic terminal", TimeProvider.System));
            return Task.CompletedTask;
        });
        Assert.True(await store.TerminalExistsAsync(id));
        var row = Assert.Single(await store.ResponsibilitiesAsync(), row => row.TargetTerminalId == id);
        Assert.Equal(store.Session.User.Id, row.CreatedByAccountId);
        Assert.Equal(RecordOriginKind.AuthenticatedCreation, row.OriginKind);
        Assert.InRange(row.CreatedRecordedAtUtc!.Value, before, DateTime.UtcNow.AddSeconds(1));
        var audits = (await store.AuditsAsync()).Where(item => item.TargetTerminalId == id).ToArray();
        Assert.Equal(2, audits.Length);
        Assert.Contains(audits, item => item.EventKind == AuditEventKind.RecordMutation);
        Assert.Contains(audits, item => item.EventKind == AuditEventKind.ResponsibilityCreation && item.Id == row.CreationAuditEventId);
        Assert.All(audits, item =>
        {
            Assert.Equal(store.Session.User.Id, item.ActorAccountId);
            Assert.Equal(row.Id, item.RelatedResponsibilityId);
            Assert.NotEqual(Guid.Empty, item.CorrelationId);
            Assert.NotEqual(store.Session.SessionId, item.CorrelationId);
        });
        Assert.Single(audits.Select(item => item.CorrelationId).Distinct());
    }

    [Theory]
    [InlineData("RecordResponsibilities", false)]
    [InlineData("RecordResponsibilities", true)]
    [InlineData("AuditEvents", false)]
    public async Task MissingResponsibilityOrAuditFailureRollsBackBusinessRecordAndAllEvidence(string evidenceTable, bool silentlySkip)
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        var before = (await store.AuditsAsync()).Length;
        var id = Guid.NewGuid();
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await store.BeginActorAsync(connection);
        await HistoryTestSupport.ExecuteAsync(connection, $"""
            CREATE FUNCTION pg_temp.b27_fault() RETURNS trigger LANGUAGE plpgsql AS $fault$
            BEGIN
                {(silentlySkip ? "RETURN NULL;" : "RAISE EXCEPTION 'Synthetic evidence failure' USING ERRCODE='23514';")}
            END; $fault$;
            CREATE TRIGGER zz_b27_test_fault BEFORE INSERT ON maintenance."{evidenceTable}"
                FOR EACH ROW EXECUTE FUNCTION pg_temp.b27_fault();
            """);
        await using var insert = RecordAuditTestStore.InsertTerminal(connection, id);
        var error = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await insert.ExecuteNonQueryAsync();
            await transaction.CommitAsync();
        });
        Assert.True(error.SqlState is "23514" or "23503");
        await transaction.DisposeAsync();
        Assert.False(await store.TerminalExistsAsync(id));
        Assert.DoesNotContain(await store.ResponsibilitiesAsync(), row => row.TargetTerminalId == id);
        Assert.Equal(before, (await store.AuditsAsync()).Length);
    }

    [Fact]
    public async Task MissingActorAndForgedGucsCannotProduceNewRecordsOrReclassifyThemAsLegacy()
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await HistoryTestSupport.ExecuteAsync(connection, $"SET LOCAL mega.actor_id='{store.Session.User.Id}'; SET LOCAL mega.role='Admin'");
        var id = Guid.NewGuid();
        await using var insert = RecordAuditTestStore.InsertTerminal(connection, id);
        var error = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync());
        Assert.Equal("28000", error.SqlState);
        await transaction.RollbackAsync();
        Assert.False(await store.TerminalExistsAsync(id));
    }

    [Fact]
    public async Task SameTerminalInstallationMoveAndCloseKeepOriginalLocksIdentitySequenceAndAtomicAudit()
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        var location = Guid.NewGuid();
        await using (var connection = await store.OpenAsync())
        {
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable);
            await store.BeginActorAsync(connection);
            await HistoryTestSupport.ExecuteAsync(connection, $"""
                INSERT INTO maintenance."Locations"("Id","TerminalId","DisplayName","CreatedAtUtc")
                VALUES('{location}','{store.Installations.TerminalId}','Synthetic actual destination',clock_timestamp())
                """);
            await transaction.CommitAsync();
        }
        await using var movement = await store.OpenAsync();
        await using (var rejected = await movement.BeginTransactionAsync())
        {
            await store.BeginActorAsync(movement);
            await InstallationTestStore.AssertErrorAsync(movement, $"""
                SELECT maintenance.asset_installation_move('{store.Installations.AssetId}','{store.InstallationId}',
                    '{store.Installations.LocationId}',NULL,NULL,NULL)
                """, "23514");
            await rejected.RollbackAsync();
        }
        await using (var valid = await movement.BeginTransactionAsync())
        {
            await store.BeginActorAsync(movement);
            await HistoryTestSupport.ExecuteAsync(movement, $"""
                SELECT maintenance.asset_installation_move('{store.Installations.AssetId}','{store.InstallationId}',
                    '{location}',NULL,NULL,NULL)
                """);
            await valid.CommitAsync();
        }
        var history = await store.Installations.ReadAsync();
        Assert.Equal([1L, 2L], history.Select(row => row.InstallationNumber));
        Assert.NotNull(history[0].ClosedRecordedAtUtc);
        Assert.Null(history[1].ClosedRecordedAtUtc);
        Assert.Equal(location, history[1].LocationId);
        Assert.All(history, row => Assert.Equal(store.Installations.AssetId, row.AssetId));
        var legacy = Assert.Single(await store.ResponsibilitiesAsync(), row => row.TargetInstallationId == store.InstallationId);
        Assert.Null(legacy.CreatedByAccountId);
        Assert.Contains(await store.AuditsAsync(), row => row.TargetInstallationId == store.InstallationId
            && row.EventKind == AuditEventKind.RecordMutation && row.ActorAccountId == store.Session.User.Id);
    }
}
