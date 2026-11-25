using System.Data;
using System.Data.Common;
using System.Diagnostics;
using MegaMaintenance.Application.Identity;
using MegaMaintenance.Domain.Records;
using MegaMaintenance.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit.Abstractions;
using static MegaMaintenance.IntegrationTests.ProtectedAuthorizationLockSpikeStore;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class AuthorizationLockMigrationRaceTests(IdentityDatabaseFixture database, ITestOutputHelper output)
{
    public enum ScopeChange { MembershipRevoke, AssociationEnd }
    public enum ResourceChange { InstallationClose, InstallationMove, LocationRename, PositionRevision }

    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(5);

    [Theory]
    [InlineData(ScopeChange.MembershipRevoke, true, true, IsolationLevel.ReadCommitted)]
    [InlineData(ScopeChange.MembershipRevoke, true, false, IsolationLevel.ReadCommitted)]
    [InlineData(ScopeChange.AssociationEnd, true, true, IsolationLevel.ReadCommitted)]
    [InlineData(ScopeChange.AssociationEnd, true, false, IsolationLevel.ReadCommitted)]
    [InlineData(ScopeChange.MembershipRevoke, false, false, IsolationLevel.ReadCommitted)]
    [InlineData(ScopeChange.AssociationEnd, false, false, IsolationLevel.ReadCommitted)]
    [InlineData(ScopeChange.MembershipRevoke, false, false, IsolationLevel.Serializable)]
    [InlineData(ScopeChange.AssociationEnd, false, false, IsolationLevel.Serializable)]
    public async Task RealC1aTransitionsWaitForTheMigrationShareLocksAndKeepTheirAudit(
        ScopeChange change, bool readerFirst, bool commitReader, IsolationLevel isolation)
    {
        await using var store = await CreateStoreAsync();
        await using var reader = await store.OpenReadOwnerAsync();
        await using var writer = await store.Authority.OpenAsync();
        await using var observer = await store.Authority.OpenAdminAsync();
        await using var readTransaction = await reader.BeginTransactionAsync(isolation);
        await using var writeTransaction = await writer.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var correlation = await BeginAuthorityWriterAsync(store, writer);
        if (readerFirst)
        {
            await LockScopeAsync(store, reader);
            var pending = ChangeScopeAsync(store, writer, change);
            await WaitForBlockAsync(observer, writer.ProcessID, reader.ProcessID);
            Assert.True(await ScopeIsLiveAsync(store, observer));
            Assert.Equal(0L, await CountAuditAsync(observer, correlation));
            if (commitReader)
                await readTransaction.CommitAsync();
            else
                await readTransaction.RollbackAsync();
            Assert.Equal(1, await pending);
            await writeTransaction.CommitAsync();
        }
        else
        {
            Assert.Equal(1, await ChangeScopeAsync(store, writer, change));
            var pending = LockScopeAsync(store, reader);
            await WaitForBlockAsync(observer, reader.ProcessID, writer.ProcessID);
            Assert.True(await ScopeIsLiveAsync(store, observer));
            Assert.Equal(0L, await CountAuditAsync(observer, correlation));
            await writeTransaction.CommitAsync();

            if (isolation == IsolationLevel.Serializable)
            {
                await ExpectSqlStateAsync("40001", () => pending);
                await AssertFailedTransactionAsync(reader);
                await readTransaction.RollbackAsync();
            }
            else
            {
                await pending;
                Assert.False(await ScopeIsLiveAsync(store, observer));
                await readTransaction.CommitAsync();
            }
        }

        await using var fresh = await reader.BeginTransactionAsync();
        await LockScopeAsync(store, reader);
        Assert.False(await ScopeIsLiveAsync(store, observer));
        await fresh.CommitAsync();

        Assert.Equal(1L, await ReadAsync(observer, """
            SELECT count(*) FROM maintenance."AuditEvents"
            WHERE "CorrelationId"=$1 AND "EventKind"=$2 AND "ActorAccountId"=$3
                AND "ScopeOrganizationId"=$4 AND CASE WHEN $5
                    THEN "TargetMembershipAccountId"=$3 AND "ScopeTerminalId" IS NULL
                    ELSE "TargetAssociationId"=$6 AND "ScopeTerminalId"=$7 END
            """, correlation, (int)AuditEventKind.AssociationChange, store.Account, store.Authority.OrganizationId,
            change == ScopeChange.MembershipRevoke, store.Association, store.Authority.TerminalId));
        output.WriteLine(
            $"pg_blocking_pids: {change}, reader-first={readerFirst}, reader-commit={commitReader}, isolation={isolation}. " +
            $"The C1-A writer committed its exact audit. A fresh read observed the transition{(isolation == IsolationLevel.Serializable ? " after 40001 and 25P02" : "")}.");
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task RealA2LogoutAndDeactivationSerializeWithScopeLocksInBothOrders(bool deactivate, bool readerFirst)
    {
        await using var store = await CreateStoreAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var probe = new A2WriteProbe(readerFirst ? SessionUpdatePause.None : SessionUpdatePause.After);
        await using var provider = CreateA2Provider(store, probe);
        await using var reader = await store.OpenReadOwnerAsync();
        await using var observer = await store.Authority.OpenAdminAsync();
        await using var readTransaction = await reader.BeginTransactionAsync();
        if (readerFirst)
        {
            await LockScopeAsync(store, reader);
            var mutation = RunA2MutationAsync(provider, store, deactivate, deadline.Token);
            var writerPid = await WaitForWriterPidAsync(mutation, probe.AccountLockStarted.Task);
            await WaitForBlockAsync(observer, writerPid, reader.ProcessID);
            Assert.True(await SessionIsLiveAsync(store, observer));
            await readTransaction.CommitAsync();
            await mutation;
        }
        else
        {
            var mutation = RunA2MutationAsync(provider, store, deactivate, deadline.Token);
            try
            {
                var writerPid = await WaitForWriterPidAsync(mutation, probe.SessionUpdatePaused.Task);
                var pending = LockScopeAsync(store, reader);
                await WaitForBlockAsync(observer, reader.ProcessID, writerPid);
                Assert.True(await SessionIsLiveAsync(store, observer));
                probe.ResumeSessionUpdate.SetResult();
                await mutation;
                await pending;
                Assert.False(await SessionIsLiveAsync(store, observer));
                await readTransaction.CommitAsync();
            }
            finally
            {
                probe.ResumeSessionUpdate.TrySetResult();
            }
        }

        Assert.Equal(!deactivate, await ReadAsync(observer, """
            SELECT "IsActive" FROM public."AspNetUsers" WHERE "Id"=$1
            """, store.Account));
        Assert.Equal(deactivate ? "Deactivated" : "Logout", await ReadAsync(observer, """
            SELECT "RevocationReason" FROM public."UserSessions"
            WHERE "Id"=$1 AND "UserId"=$2 AND "RevokedAtUtc" IS NOT NULL
            """, store.Session, store.Account));
        await AssertA2RejectsRevokedSessionAsync(store, provider, observer, deadline.Token);
        output.WriteLine($"pg_blocking_pids: actual A2 {(deactivate ? "deactivation" : "logout")}, reader-first={readerFirst}. Fresh A2 validation rejected the session and the B2.7 actor rejected it with 28000.");
    }

    [Fact]
    public async Task RealA2SessionUpdateWaitsOnTheSessionShareLock()
    {
        await using var store = await CreateStoreAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var probe = new A2WriteProbe(SessionUpdatePause.Before);
        await using var provider = CreateA2Provider(store, probe);
        await using var reader = await store.OpenReadOwnerAsync();
        await using var observer = await store.Authority.OpenAdminAsync();
        await using var readTransaction = await reader.BeginTransactionAsync();
        var mutation = RunA2MutationAsync(provider, store, deactivate: false, deadline.Token);
        try
        {
            var writerPid = await WaitForWriterPidAsync(mutation, probe.SessionUpdatePaused.Task);
            // A2 already owns the account lock. This single-target probe isolates the session tuple.
            await LockSessionAsync(store, reader);
            probe.ResumeSessionUpdate.SetResult();
            await WaitForBlockAsync(observer, writerPid, reader.ProcessID);
            Assert.True(await SessionIsLiveAsync(store, observer));
            await readTransaction.CommitAsync();
            await mutation;
        }
        finally
        {
            probe.ResumeSessionUpdate.TrySetResult();
        }

        Assert.False(await SessionIsLiveAsync(store, observer));
        await AssertA2RejectsRevokedSessionAsync(store, provider, observer, deadline.Token);
        output.WriteLine("pg_blocking_pids: A2 held its account lock and then waited for the migration's session FOR SHARE. Logout committed once the session lock was released.");
    }

    [Theory]
    [InlineData(false, "55P03")]
    [InlineData(true, "57014")]
    public async Task ABlockedMigrationReaderMustAbortAfterLockTimeoutOrCancellation(bool cancel, string sqlState)
    {
        await using var store = await CreateStoreAsync();
        await using var reader = await store.OpenReadOwnerAsync();
        await using var writer = await store.Authority.OpenAsync();
        await using var observer = await store.Authority.OpenAdminAsync();
        await using var readTransaction = await reader.BeginTransactionAsync();
        await using var writeTransaction = await writer.BeginTransactionAsync();
        var correlation = await BeginAuthorityWriterAsync(store, writer);
        Assert.Equal(1, await ChangeScopeAsync(store, writer, ScopeChange.MembershipRevoke));
        if (!cancel)
            await ExecuteAsync(reader, "SET LOCAL lock_timeout='3s'");

        var pending = LockScopeAsync(store, reader);
        await WaitForBlockAsync(observer, reader.ProcessID, writer.ProcessID);
        if (cancel)
            Assert.Equal(true, await ReadAsync(observer, "SELECT pg_catalog.pg_cancel_backend($1)", reader.ProcessID));

        await ExpectSqlStateAsync(sqlState, () => pending);
        await AssertFailedTransactionAsync(reader);
        await readTransaction.RollbackAsync();
        Assert.True(await ScopeIsLiveAsync(store, observer));
        Assert.Equal(0L, await CountAuditAsync(observer, correlation));
        await writeTransaction.CommitAsync();

        await using var fresh = await reader.BeginTransactionAsync();
        await LockScopeAsync(store, reader);
        Assert.False(await ScopeIsLiveAsync(store, observer));
        await fresh.CommitAsync();
        Assert.Equal(1L, await ReadAsync(observer, """
            SELECT count(*) FROM maintenance."AuditEvents"
            WHERE "CorrelationId"=$1 AND "EventKind"=$2 AND "TargetMembershipAccountId"=$3
            """, correlation, (int)AuditEventKind.AssociationChange, store.Account));
        output.WriteLine($"pg_blocking_pids: the blocked read returned {sqlState}, then 25P02. A fresh transaction saw the committed revoke.");
    }

    [Fact]
    public async Task OppositeOrderingOfTwoExistingC1aTransitionsCanDeadlockAndRollsBackTheirAudit()
    {
        await using var store = await CreateStoreAsync();
        await using var reader = await store.OpenReadOwnerAsync();
        await using var writer = await store.Authority.OpenAsync();
        await using var observer = await store.Authority.OpenAdminAsync();
        await using var readTransaction = await reader.BeginTransactionAsync();
        await using var writeTransaction = await writer.BeginTransactionAsync();
        var correlation = await BeginAuthorityWriterAsync(store, writer);

        await LockIdentityAsync(store, reader);
        await LockMembershipAsync(store, reader);
        // These are two legitimate guarded mutations, deliberately composed in reverse order.
        Assert.Equal(1, await ChangeScopeAsync(store, writer, ScopeChange.AssociationEnd));
        var read = LockAssociationAsync(store, reader);
        await WaitForBlockAsync(observer, reader.ProcessID, writer.ProcessID);
        var write = ChangeScopeAsync(store, writer, ScopeChange.MembershipRevoke);
        var states = await Task.WhenAll(GetSqlStateAsync(read), GetSqlStateAsync(write));
        Assert.Single(states, state => state is null);
        Assert.Single(states, state => state == "40P01");
        await AssertFailedTransactionAsync(states[0] == "40P01" ? reader : writer);
        await readTransaction.RollbackAsync();
        await writeTransaction.RollbackAsync();

        Assert.True(await ScopeIsLiveAsync(store, observer));
        Assert.Equal(0L, await CountAuditAsync(observer, correlation));
        await using var fresh = await reader.BeginTransactionAsync();
        await LockScopeAsync(store, reader);
        Assert.True(await ScopeIsLiveAsync(store, observer));
        await fresh.CommitAsync();
        output.WriteLine("pg_blocking_pids: reversing two C1-A mutations caused 40P01, then 25P02. Rollback left both rows live and removed the transaction's audit.");
    }

    [Theory]
    [InlineData(ResourceChange.InstallationClose)]
    [InlineData(ResourceChange.InstallationMove)]
    [InlineData(ResourceChange.LocationRename)]
    [InlineData(ResourceChange.PositionRevision)]
    public async Task CanonicalAssetHeadPositionLocksPreserveTheRealWritersAndTheirAudit(ResourceChange change)
    {
        await using var store = await CreateStoreAsync();
        var records = store.Authority.Records;
        var installations = records.Installations;
        await using var reader = await store.OpenReadOwnerAsync();
        await using var writer = await store.Authority.OpenAsync();
        await using var observer = await store.Authority.OpenAdminAsync();
        var destination = change == ResourceChange.InstallationMove ? await AddMoveDestinationAsync(store, writer) : installations.LocationId;
        var oldHead = Assert.IsType<long>(await ReadHeadAsync(store, observer));
        await using var readTransaction = await reader.BeginTransactionAsync();
        await using var writeTransaction = await writer.BeginTransactionAsync(
            change == ResourceChange.LocationRename ? IsolationLevel.Serializable : IsolationLevel.ReadCommitted);
        var correlation = await records.BeginActorAsync(writer);
        await LockScopeAsync(store, reader);
        await ExecuteAsync(reader, """
            SELECT pg_catalog.pg_advisory_xact_lock_shared(pg_catalog.hashtextextended($1::uuid::text,16026))
            """, installations.AssetId);
        Assert.Equal(store.Authority.TerminalId, await ReadAsync(reader, """
            SELECT h."TerminalId" FROM maintenance."TerminalLocationHistoryHeads" h WHERE h."TerminalId"=$1 FOR SHARE OF h
            """, store.Authority.TerminalId));
        Assert.Equal(records.PositionId, await ReadAsync(reader, """
            SELECT p."Id" FROM maintenance."FunctionalPositions" p WHERE p."Id"=$1 AND p."TerminalId"=$2 FOR SHARE OF p
            """, records.PositionId, store.Authority.TerminalId));

        await using var command = ResourceCommand(store, writer, change, destination);
        command.CommandTimeout = 12;
        var pending = command.ExecuteScalarAsync();
        await WaitForBlockAsync(observer, writer.ProcessID, reader.ProcessID);
        Assert.Equal(true, await ReadAsync(observer, """
            SELECT EXISTS (
                SELECT 1 FROM pg_catalog.pg_locks WHERE pid=$1 AND NOT granted
                    AND CASE WHEN $2 THEN locktype='advisory' AND mode='ExclusiveLock'
                        ELSE locktype IN ('transactionid','tuple') END
            )
            """, writer.ProcessID, change is ResourceChange.InstallationClose or ResourceChange.InstallationMove));
        Assert.Equal(0L, await CountAuditAsync(observer, correlation));
        await readTransaction.CommitAsync();
        var result = await pending;
        await writeTransaction.CommitAsync();

        switch (change)
        {
            case ResourceChange.InstallationClose:
            case ResourceChange.InstallationMove:
                await AssertInstallationChangeAsync(store, observer, correlation, change, destination, oldHead, result);
                break;
            case ResourceChange.LocationRename:
                Assert.Equal(oldHead + 1, await ReadHeadAsync(store, observer));
                Assert.Equal("Synthetic C2a rename", await ReadAsync(observer, """
                    SELECT "DisplayName" FROM maintenance."Locations" WHERE "Id"=$1
                    """, installations.LocationId));
                Assert.Equal(1L, await ReadAsync(observer, """
                    SELECT count(*) FROM maintenance."AuditEvents"
                    WHERE "CorrelationId"=$1 AND "EventKind"=$2 AND "TargetLocationId"=$3 AND "TargetKind"=$4
                    """, correlation, (int)AuditEventKind.RecordMutation, installations.LocationId, (int)RecordTargetKind.LocationRevision));
                break;
            case ResourceChange.PositionRevision:
                Assert.Equal(2L, await ReadAsync(observer, """
                    SELECT max("RevisionNumber") FROM maintenance."FunctionalPositionRevisions"
                    WHERE "PositionId"=$1 AND "TerminalId"=$2
                    """, records.PositionId, store.Authority.TerminalId));
                Assert.Equal(1L, await ReadAsync(observer, """
                    SELECT count(*) FROM maintenance."AuditEvents" WHERE "CorrelationId"=$1 AND "EventKind"=$2
                        AND "TargetPositionId"=$3 AND "TargetKind"=$4 AND "TargetRevisionNumber"=2
                    """, correlation, (int)AuditEventKind.RecordMutation, records.PositionId, (int)RecordTargetKind.PositionRevision));
                break;
        }
        output.WriteLine($"pg_blocking_pids: {change} waited on the migration reader's Asset advisory → head → Position sequence. The existing writer committed its mutation and B2.7 audit.");
    }

    private Task<AuthorizationLockMigrationTestStore> CreateStoreAsync() =>
        AuthorizationLockMigrationTestStore.CreateAsync(database.ConnectionString);

    private static async Task<Guid> BeginAuthorityWriterAsync(AuthorizationLockMigrationTestStore store, NpgsqlConnection writer)
    {
        var correlation = await store.Authority.Records.BeginActorAsync(writer);
        await ExecuteAsync(writer, "SET LOCAL ROLE mega_record_audit_writer");
        Assert.Equal("mega_record_audit_writer", await ReadAsync(writer, "SELECT current_user::text"));
        return correlation;
    }

    private static async Task LockScopeAsync(AuthorizationLockMigrationTestStore store, NpgsqlConnection reader)
    {
        await LockIdentityAsync(store, reader);
        await LockMembershipAsync(store, reader);
        await LockAssociationAsync(store, reader);
    }

    private static async Task LockIdentityAsync(AuthorizationLockMigrationTestStore store, NpgsqlConnection reader)
    {
        Assert.Equal(store.Account, await ReadAsync(reader, """
            SELECT u."Id" FROM public."AspNetUsers" u WHERE u."Id"=$1 FOR SHARE OF u
            """, store.Account));
        await LockSessionAsync(store, reader);
    }

    private static async Task LockSessionAsync(AuthorizationLockMigrationTestStore store, NpgsqlConnection reader)
    {
        Assert.Equal(store.Session, await ReadAsync(reader, """
            SELECT s."Id" FROM public."UserSessions" s WHERE s."Id"=$1 AND s."UserId"=$2 FOR SHARE OF s
            """, store.Session, store.Account));
    }

    private static async Task LockMembershipAsync(AuthorizationLockMigrationTestStore store, NpgsqlConnection reader)
    {
        Assert.Equal(store.Account, await ReadAsync(reader, """
            SELECT m."AccountId" FROM maintenance."AccountOrganizationMemberships" m
            WHERE m."AccountId"=$1 AND m."OrganizationId"=$2 FOR SHARE OF m
            """, store.Account, store.Authority.OrganizationId));
    }

    private static async Task LockAssociationAsync(AuthorizationLockMigrationTestStore store, NpgsqlConnection reader)
    {
        Assert.Equal(store.Association, await ReadAsync(reader, """
            SELECT a."Id" FROM maintenance."OrganizationTerminalAssociations" a
            WHERE a."Id"=$1 AND a."OrganizationId"=$2 AND a."TerminalId"=$3 FOR SHARE OF a
            """, store.Association, store.Authority.OrganizationId, store.Authority.TerminalId));
    }

    private static Task<int> ChangeScopeAsync(AuthorizationLockMigrationTestStore store, NpgsqlConnection writer, ScopeChange change) =>
        change == ScopeChange.MembershipRevoke
            ? ExecuteAsync(writer, """
                UPDATE maintenance."AccountOrganizationMemberships" SET "RevokedAtUtc"=statement_timestamp()
                WHERE "AccountId"=$1 AND "OrganizationId"=$2
                """, store.Account, store.Authority.OrganizationId)
            : ExecuteAsync(writer, """
                UPDATE maintenance."OrganizationTerminalAssociations" SET "ValidUntilUtc"=statement_timestamp()
                WHERE "Id"=$1 AND "OrganizationId"=$2 AND "TerminalId"=$3
                """, store.Association, store.Authority.OrganizationId, store.Authority.TerminalId);

    // The independent observer measures committed state while the reader holds the binding locks.
    // The read owner has no ACL on liveness columns.
    private static async Task<bool> ScopeIsLiveAsync(AuthorizationLockMigrationTestStore store, NpgsqlConnection observer) =>
        Assert.IsType<bool>(await ReadAsync(observer, """
            SELECT EXISTS (
                SELECT 1 FROM maintenance."AccountOrganizationMemberships" m
                JOIN maintenance."OrganizationTerminalAssociations" a ON a."OrganizationId"=m."OrganizationId"
                WHERE m."AccountId"=$1 AND m."OrganizationId"=$2 AND m."RevokedAtUtc" IS NULL
                    AND a."Id"=$3 AND a."TerminalId"=$4 AND a."ValidFromUtc"<=statement_timestamp()
                    AND (a."ValidUntilUtc" IS NULL OR a."ValidUntilUtc">statement_timestamp())
            )
            """, store.Account, store.Authority.OrganizationId, store.Association, store.Authority.TerminalId));

    private static async Task<bool> SessionIsLiveAsync(AuthorizationLockMigrationTestStore store, NpgsqlConnection observer) =>
        Assert.IsType<bool>(await ReadAsync(observer, """
            SELECT EXISTS (
                SELECT 1 FROM public."AspNetUsers" u JOIN public."UserSessions" s ON s."UserId"=u."Id"
                WHERE u."Id"=$1 AND s."Id"=$2 AND u."IsActive" AND NOT u."TwoFactorEnabled"
                    AND s."RevokedAtUtc" IS NULL AND s."SecurityStampAtIssue"=u."SecurityStamp"
                    AND s."IdleExpiresAtUtc">statement_timestamp() AND s."AbsoluteExpiresAtUtc">statement_timestamp()
            )
            """, store.Account, store.Session));

    private static ServiceProvider CreateA2Provider(AuthorizationLockMigrationTestStore store, A2WriteProbe probe)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddIdentityStorage(HistoryTestEnvironment.ApiRuntimeConnection(store.Authority.ConnectionString));
        services.AddDbContext<IdentityStorageContext>(options => options.AddInterceptors(probe));
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static async Task RunA2MutationAsync(
        IServiceProvider provider, AuthorizationLockMigrationTestStore store, bool deactivate, CancellationToken cancellationToken)
    {
        await using var scope = provider.CreateAsyncScope();
        if (deactivate)
        {
            var result = await scope.ServiceProvider.GetRequiredService<IAccountStorage>().DeactivateAsync(store.Account, cancellationToken);
            Assert.Equal(AccountStorageError.None, result);
        }
        else
        {
            await scope.ServiceProvider.GetRequiredService<IAuthenticationSessions>()
                .RevokeAsync(store.Account, store.Session, allSessions: false, cancellationToken);
        }
    }

    private static async Task<int> WaitForWriterPidAsync(Task mutation, Task<int> expectedCommand)
    {
        if (await Task.WhenAny(expectedCommand, mutation).WaitAsync(WaitLimit) == mutation)
        {
            await mutation;
            Assert.Fail("A2 completed without reaching its expected SQL statement.");
        }
        return await expectedCommand;
    }

    private static async Task AssertA2RejectsRevokedSessionAsync(
        AuthorizationLockMigrationTestStore store, IServiceProvider provider, NpgsqlConnection observer,
        CancellationToken cancellationToken)
    {
        const string actorEvents = """
            SELECT count(*) FROM maintenance."AuditEvents" WHERE "EventKind"=$1 AND "ActorAccountId"=$2
            """;
        var eventKind = (int)AuditEventKind.ActorValidated;
        var previouslyValidated = await ReadAsync(observer, actorEvents, eventKind, store.Account);
        await using var scope = provider.CreateAsyncScope();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<IAuthenticationSessions>()
            .ValidateAsync(store.Account, store.Session, userActivity: true, cancellationToken));
        await using var runtime = await store.OpenRuntimeAsync();
        Assert.Equal("mega_app_runtime", await ReadAsync(runtime, "SELECT current_user::text"));
        await using var transaction = await runtime.BeginTransactionAsync(cancellationToken);
        await ExpectSqlStateAsync("28000", () => store.Authority.Records.BeginActorAsync(runtime));
        await AssertFailedTransactionAsync(runtime);
        await transaction.RollbackAsync(cancellationToken);
        Assert.False(await SessionIsLiveAsync(store, observer));
        Assert.Equal(previouslyValidated, await ReadAsync(observer, actorEvents, eventKind, store.Account));
    }

    private static Task<object?> CountAuditAsync(NpgsqlConnection observer, Guid correlation) =>
        ReadAsync(observer, """SELECT count(*) FROM maintenance."AuditEvents" WHERE "CorrelationId"=$1""", correlation);

    private static Task<object?> ReadHeadAsync(AuthorizationLockMigrationTestStore store, NpgsqlConnection observer) =>
        ReadAsync(observer, """
            SELECT "LastTreeVersion" FROM maintenance."TerminalLocationHistoryHeads" WHERE "TerminalId"=$1
            """, store.Authority.TerminalId);

    private static async Task<Guid> AddMoveDestinationAsync(AuthorizationLockMigrationTestStore store, NpgsqlConnection writer)
    {
        await using var transaction = await writer.BeginTransactionAsync(IsolationLevel.Serializable);
        await store.Authority.Records.BeginActorAsync(writer);
        var destination = Guid.NewGuid();
        Assert.Equal(1, await ExecuteAsync(writer, """
            INSERT INTO maintenance."Locations"("Id","TerminalId","DisplayName","CreatedAtUtc")
            VALUES($1,$2,'Synthetic C2a destination',clock_timestamp())
            """, destination, store.Authority.TerminalId));
        await transaction.CommitAsync();
        return destination;
    }

    private static NpgsqlCommand ResourceCommand(
        AuthorizationLockMigrationTestStore store, NpgsqlConnection writer, ResourceChange change, Guid destination)
    {
        var records = store.Authority.Records;
        var installations = records.Installations;
        return change switch
        {
            ResourceChange.InstallationClose => Command(writer, """
                SELECT "Id" FROM maintenance.asset_installation_close($1,$2)
                """, installations.AssetId, records.InstallationId),
            ResourceChange.InstallationMove => Command(writer, """
                SELECT "Id" FROM maintenance.asset_installation_move($1,$2,$3,$4)
                """, installations.AssetId, records.InstallationId, destination, records.PositionId),
            ResourceChange.LocationRename => Command(writer, """
                UPDATE maintenance."Locations" SET "DisplayName"='Synthetic C2a rename' WHERE "Id"=$1 RETURNING "Id"
                """, installations.LocationId),
            ResourceChange.PositionRevision => installations.Positions.Revision(writer, records.PositionId, 2, 1, name: "Synthetic C2a revision"),
            _ => throw new ArgumentOutOfRangeException(nameof(change))
        };
    }

    private static async Task AssertInstallationChangeAsync(
        AuthorizationLockMigrationTestStore store, NpgsqlConnection observer, Guid correlation,
        ResourceChange change, Guid destination, long oldHead, object? result)
    {
        var records = store.Authority.Records;
        Assert.Equal(true, await ReadAsync(observer, """
            SELECT "ClosedRecordedAtUtc" IS NOT NULL FROM maintenance."AssetInstallations" WHERE "Id"=$1
            """, records.InstallationId));
        Assert.Equal(1L, await ReadAsync(observer, """
            SELECT count(*) FROM maintenance."AuditEvents"
            WHERE "CorrelationId"=$1 AND "EventKind"=$2 AND "TargetInstallationId"=$3
            """, correlation, (int)AuditEventKind.RecordMutation, records.InstallationId));
        if (change != ResourceChange.InstallationMove)
        {
            Assert.Equal(records.InstallationId, result);
            return;
        }

        var opened = Assert.IsType<Guid>(result);
        Assert.Equal(true, await ReadAsync(observer, """
            SELECT "LocationId"=$1 AND "OpenedTreeVersion"=$2 AND "PositionRevisionNumber"=1
                AND "FunctionalPositionId"=$3 AND "InstallationNumber"=2 AND "ClosedRecordedAtUtc" IS NULL
            FROM maintenance."AssetInstallations" WHERE "Id"=$4
            """, destination, oldHead, records.PositionId, opened));
        Assert.Equal(1L, await ReadAsync(observer, """
            SELECT count(*) FROM maintenance."AuditEvents"
            WHERE "CorrelationId"=$1 AND "EventKind"=$2 AND "TargetInstallationId"=$3
            """, correlation, (int)AuditEventKind.RecordMutation, opened));
    }

    private static Task AssertFailedTransactionAsync(NpgsqlConnection connection) =>
        ExpectSqlStateAsync("25P02", () => ReadAsync(connection, "SELECT 1"));

    private static async Task ExpectSqlStateAsync(string sqlState, Func<Task> action) =>
        Assert.Equal(sqlState, (await Assert.ThrowsAsync<PostgresException>(action)).SqlState);

    private static async Task<string?> GetSqlStateAsync(Task operation)
    {
        try
        {
            await operation;
            return null;
        }
        catch (PostgresException error)
        {
            return error.SqlState;
        }
    }

    private static async Task WaitForBlockAsync(NpgsqlConnection observer, int waitingPid, int holdingPid)
    {
        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < WaitLimit)
        {
            if (await ReadAsync(observer, "SELECT $1=ANY(pg_catalog.pg_blocking_pids($2))", holdingPid, waitingPid) is true)
                return;
            await Task.Delay(20);
        }
        Assert.Fail($"pg_blocking_pids({waitingPid}) never reported {holdingPid}.");
    }

    private enum SessionUpdatePause { None, Before, After }

    private sealed class A2WriteProbe(SessionUpdatePause pause) : DbCommandInterceptor
    {
        internal TaskCompletionSource<int> AccountLockStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<int> SessionUpdatePaused { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource ResumeSessionUpdate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FOR UPDATE", StringComparison.Ordinal))
                AccountLockStarted.TrySetResult(((NpgsqlConnection)command.Connection!).ProcessID);
            return ValueTask.FromResult(result);
        }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (pause == SessionUpdatePause.Before && IsSessionUpdate(command))
                await PauseAsync(command, cancellationToken);
            return result;
        }

        public override async ValueTask<int> NonQueryExecutedAsync(
            DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            if (pause == SessionUpdatePause.After && IsSessionUpdate(command))
                await PauseAsync(command, cancellationToken);
            return result;
        }

        private static bool IsSessionUpdate(DbCommand command) =>
            command.CommandText.Contains("UPDATE \"UserSessions\"", StringComparison.Ordinal);

        private async Task PauseAsync(DbCommand command, CancellationToken cancellationToken)
        {
            SessionUpdatePaused.TrySetResult(((NpgsqlConnection)command.Connection!).ProcessID);
            await ResumeSessionUpdate.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
        }
    }
}
