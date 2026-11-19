using System.Data;
using System.Data.Common;
using MegaMaintenance.Application.Identity;
using MegaMaintenance.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class RecordAuditRaceTests(IdentityDatabaseFixture database)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConcurrentResponsibilityCannotDuplicateCommittedCreationOrOutliveRolledBackRecord(bool recordCommits)
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        await using var creator = await store.OpenAsync();
        await using var contender = await store.OpenAsync();
        await using var a = await creator.BeginTransactionAsync();
        await using var b = await contender.BeginTransactionAsync();
        await store.BeginActorAsync(creator);
        var correlation = await store.BeginActorAsync(contender);
        var id = Guid.NewGuid();
        await using var insert = RecordAuditTestStore.InsertTerminal(creator, id);
        await insert.ExecuteNonQueryAsync();
        await HistoryTestSupport.ExecuteAsync(contender, "SET LOCAL ROLE mega_record_audit_writer");
        await using var sourceAudit = new NpgsqlCommand($"SELECT \"CreationAuditEventId\" FROM maintenance.\"RecordResponsibilities\" WHERE \"TargetKind\"=2 AND \"TargetTerminalId\"='{id}'", creator);
        var aid = Assert.IsType<Guid>(await sourceAudit.ExecuteScalarAsync());
        await using var responsibility = new NpgsqlCommand($"""
            INSERT INTO maintenance."RecordResponsibilities"("Id","TargetKind","TargetTerminalId","CreatedByAccountId",
                "CreatedRecordedAtUtc","ObservedAtUtc","OriginKind","CreationAuditEventId")
            VALUES(gen_random_uuid(),2,'{id}','{store.Session.User.Id}',clock_timestamp(),clock_timestamp(),2,'{aid}')
            """, contender);
        // Unique index insertion waits for the creating transaction before checking the target FKs.
        var pending = responsibility.ExecuteNonQueryAsync();
        await InstallationProtocolProofTests.WaitForLockAsync(store.ConnectionString, contender.ProcessID);
        if (recordCommits) await a.CommitAsync();
        else await a.RollbackAsync();
        var error = await Assert.ThrowsAsync<PostgresException>(() => pending);
        Assert.Equal(recordCommits ? "23505" : "23503", error.SqlState);
        await b.RollbackAsync();
        Assert.Equal(recordCommits, await store.TerminalExistsAsync(id));
        Assert.Equal(recordCommits ? 1 : 0, (await store.ResponsibilitiesAsync()).Count(row => row.TargetTerminalId == id));
        Assert.DoesNotContain(await store.AuditsAsync(), row => row.CorrelationId == correlation);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RealA2DeactivationAndMutationSerializeInBothCommitOrders(bool mutationFirst)
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        var barrier = new DeactivationBarrier(!mutationFirst);
        await using var factory = new AuthApiFactory(store.ConnectionString).WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddDbContext<IdentityStorageContext>(options => options.AddInterceptors(barrier))));
        await using var scope = factory.Services.CreateAsyncScope();
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var id = Guid.NewGuid();
        if (mutationFirst)
        {
            await store.BeginActorAsync(connection);
            await using var insert = RecordAuditTestStore.InsertTerminal(connection, id);
            await insert.ExecuteNonQueryAsync();
        }
        var deactivation = scope.ServiceProvider.GetRequiredService<IAccountStorage>().DeactivateAsync(store.Session.User.Id);
        var pid = await barrier.Started.Task.WaitAsync(TimeSpan.FromSeconds(15));
        if (mutationFirst)
        {
            // pg_stat_activity hides other roles' wait details from the migration login.
            // Observe with the existing isolated test admin, never broaden runtime/migration privileges.
            await InstallationProtocolProofTests.WaitForLockAsync(HistoryTestEnvironment.AdminConnectionString, pid);
            Assert.False(deactivation.IsCompleted);
            await transaction.CommitAsync();
        }
        else
        {
            await barrier.Held.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var waiting = store.BeginActorAsync(connection);
            await InstallationProtocolProofTests.WaitForLockAsync(HistoryTestEnvironment.AdminConnectionString, connection.ProcessID);
            barrier.Release.SetResult();
            Assert.Equal(AccountStorageError.None, await deactivation);
            var error = await Assert.ThrowsAsync<PostgresException>(() => waiting);
            Assert.Equal("28000", error.SqlState);
            await transaction.RollbackAsync();
        }
        Assert.Equal(AccountStorageError.None, await deactivation);
        Assert.Equal(mutationFirst, await store.TerminalExistsAsync(id));
        await using var after = await connection.BeginTransactionAsync();
        var denied = await Assert.ThrowsAsync<PostgresException>(() => store.BeginActorAsync(connection));
        Assert.Equal("28000", denied.SqlState);
        await after.RollbackAsync();
        if (mutationFirst) Assert.Contains(await store.ResponsibilitiesAsync(), row => row.TargetTerminalId == id && row.CreatedByAccountId == store.Session.User.Id);
    }

    [Fact]
    public async Task AuditFailureRollsBackPendingMutationAndWaitingCreatorCanCommitWithoutOrphanEvidence()
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        await using var first = await store.OpenAsync();
        await using var second = await store.OpenAsync();
        var rolledBackId = Guid.NewGuid();
        // Install conditional fault injection before either transaction takes audit table locks.
        await HistoryTestSupport.ExecuteAsync(first, $"""
            CREATE FUNCTION maintenance.b27_synthetic_audit_failure() RETURNS trigger LANGUAGE plpgsql AS $fault$
            BEGIN
                IF NEW."TargetTerminalId"='{rolledBackId}'::uuid THEN
                    RAISE EXCEPTION 'Synthetic audit failure' USING ERRCODE='23514';
                END IF;
                RETURN NEW;
            END; $fault$;
            CREATE TRIGGER zz_b27_failure BEFORE INSERT ON maintenance."AuditEvents"
                FOR EACH ROW EXECUTE FUNCTION maintenance.b27_synthetic_audit_failure();
            """);
        await using var a = await first.BeginTransactionAsync();
        await using var b = await second.BeginTransactionAsync();
        var failedCorrelation = await store.BeginActorAsync(first);
        var successfulCorrelation = await store.BeginActorAsync(second);
        var id = Guid.NewGuid();
        await using var pendingRecord = RecordAuditTestStore.InsertTerminal(first, id);
        await pendingRecord.ExecuteNonQueryAsync();
        await using var replacement = RecordAuditTestStore.InsertTerminal(second, id);
        var waiting = replacement.ExecuteNonQueryAsync();
        await InstallationProtocolProofTests.WaitForLockAsync(store.ConnectionString, second.ProcessID);
        await using var failed = RecordAuditTestStore.InsertTerminal(first, rolledBackId);
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => failed.ExecuteNonQueryAsync())).SqlState);
        await a.RollbackAsync();
        await waiting;
        await b.CommitAsync();
        Assert.True(await store.TerminalExistsAsync(id));
        Assert.False(await store.TerminalExistsAsync(rolledBackId));
        Assert.Single(await store.ResponsibilitiesAsync(), row => row.TargetTerminalId == id);
        Assert.DoesNotContain(await store.AuditsAsync(), row => row.CorrelationId == failedCorrelation);
        Assert.Equal(3, (await store.AuditsAsync()).Count(row => row.CorrelationId == successfulCorrelation));
    }

    [Fact]
    public async Task ActualDeadlockRollsBackVictimAuditAndKeepsOnlyTheCommittingMutation()
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        await using var left = await store.OpenAsync();
        await using var right = await store.OpenAsync();
        await using var a = await left.BeginTransactionAsync();
        await using var b = await right.BeginTransactionAsync();
        var leftCorrelation = await store.BeginActorAsync(left);
        var rightCorrelation = await store.BeginActorAsync(right);
        var one = store.Installations.TerminalId;
        var two = store.Installations.OtherTerminalId;
        await HistoryTestSupport.ExecuteAsync(left, $"UPDATE maintenance.\"Terminals\" SET \"DisplayName\"='Synthetic left' WHERE \"Id\"='{one}'");
        await HistoryTestSupport.ExecuteAsync(right, $"UPDATE maintenance.\"Terminals\" SET \"DisplayName\"='Synthetic right' WHERE \"Id\"='{two}'");
        var first = CompleteAsync(left, a, two);
        await InstallationProtocolProofTests.WaitForLockAsync(store.ConnectionString, left.ProcessID);
        var second = CompleteAsync(right, b, one);
        var results = await Task.WhenAll(first, second);
        Assert.Single(results, state => state == "40P01");
        Assert.Single(results, state => state == "commit");
        var failed = results[0] == "40P01" ? leftCorrelation : rightCorrelation;
        var successful = results[0] == "commit" ? leftCorrelation : rightCorrelation;
        Assert.DoesNotContain(await store.AuditsAsync(), row => row.CorrelationId == failed);
        Assert.Equal(3, (await store.AuditsAsync()).Count(row => row.CorrelationId == successful));

        static async Task<string> CompleteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid terminal)
        {
            try
            {
                await HistoryTestSupport.ExecuteAsync(connection, $"UPDATE maintenance.\"Terminals\" SET \"DisplayName\"='Synthetic cross update' WHERE \"Id\"='{terminal}'");
                await transaction.CommitAsync();
                return "commit";
            }
            catch (PostgresException error)
            {
                await transaction.DisposeAsync();
                return error.SqlState;
            }
        }
    }

    [Fact]
    public async Task SerializableOldSnapshotCannotValidateAnAccountChangedAfterItsSnapshot()
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable);
        await HistoryTestSupport.ExecuteAsync(connection, "SELECT count(*) FROM maintenance.\"Terminals\"");
        await using (var scope = store.Factory.Services.CreateAsyncScope())
            Assert.Equal(AccountStorageError.None, await scope.ServiceProvider.GetRequiredService<IAccountStorage>().DeactivateAsync(store.Session.User.Id));
        var error = await Assert.ThrowsAsync<PostgresException>(() => store.BeginActorAsync(connection));
        Assert.Equal("40001", error.SqlState);
        await transaction.RollbackAsync();
        Assert.DoesNotContain(await store.AuditsAsync(), row => row.EventKind == MegaMaintenance.Domain.Records.AuditEventKind.ActorValidated);
    }

    private sealed class DeactivationBarrier(bool hold) : DbCommandInterceptor
    {
        internal TaskCompletionSource<int> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Held { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FOR UPDATE", StringComparison.Ordinal)) Started.TrySetResult(((NpgsqlConnection)command.Connection!).ProcessID);
            return ValueTask.FromResult(result);
        }
        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (hold && command.CommandText.Contains("FOR UPDATE", StringComparison.Ordinal))
            {
                Held.TrySetResult();
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            }
            return result;
        }
    }
}
