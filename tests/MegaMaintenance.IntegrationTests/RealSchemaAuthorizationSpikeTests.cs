using System.Data;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Application.Identity;
using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Domain.Identity;
using MegaMaintenance.Domain.Records;
using MegaMaintenance.Infrastructure.Authorization;
using MegaMaintenance.Infrastructure.Identity;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit.Abstractions;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class RealSchemaAuthorizationSpikeTests(IdentityDatabaseFixture database, ITestOutputHelper output)
{
    private const string ActiveMembership = """
        SELECT "AccountId" FROM maintenance."AccountOrganizationMemberships"
        WHERE "AccountId"=$1 AND "RevokedAtUtc" IS NULL FOR SHARE
        """;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IdentityAndMaintenanceShareActualConnectionTransactionAndActorEvidence(bool commit)
    {
        await using var store = await CreateAsync();
        var session = store.Records.Session;
        await using var scope = store.Records.Factory.Services.CreateAsyncScope();
        var sessions = scope.ServiceProvider.GetRequiredService<IAuthenticationSessions>();
        Assert.NotNull(await sessions.ValidateAsync(session.User.Id, session.SessionId, false));

        // Transport feasibility under the fixture migration login. This is not a runtime read facade.
        await using var connection = await store.OpenAsync();
        await using var observer = await store.OpenAdminAsync();
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        await using var sharedScope = store.Records.Factory.Services.CreateAsyncScope();
        var identity = sharedScope.ServiceProvider.GetRequiredService<IdentityStorageContext>();
        var inventory = sharedScope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        identity.Database.SetDbConnection(connection);
        inventory.Database.SetDbConnection(connection);
        await identity.Database.UseTransactionAsync(transaction);
        await inventory.Database.UseTransactionAsync(transaction);

        Assert.Same(connection, identity.Database.GetDbConnection());
        Assert.Same(connection, inventory.Database.GetDbConnection());
        Assert.Contains("20261116074553_AddUserSessions", await identity.Database.GetAppliedMigrationsAsync());
        Assert.Contains(AuthorityTestStore.Migration, await inventory.Database.GetAppliedMigrationsAsync());
        Assert.Equal(2L, await Scalar<long>(connection, """
            SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
            WHERE c.relname='__EFMigrationsHistory' AND n.nspname IN ('public','maintenance')
            """));

        var correlation = await store.Records.BeginActorAsync(connection);
        var identityStamp = await ReadTransactionAsync(identity);
        var maintenanceStamp = await ReadTransactionAsync(inventory);
        Assert.Equal(identityStamp, maintenanceStamp);
        Assert.Equal(AccountKind.Customer, await identity.Users.Where(u => u.Id == session.User.Id).Select(u => u.AccountKind).SingleAsync());
        Assert.True(await identity.UserSessions.AnyAsync(s => s.Id == session.SessionId && s.UserId == session.User.Id && s.RevokedAtUtc == null));
        var asset = store.Records.Installations.AssetId;
        var installation = await inventory.AssetInstallations.AsNoTracking()
            .SingleAsync(i => i.AssetId == asset && i.ClosedRecordedAtUtc == null);
        Assert.Equal(store.Records.InstallationId, installation.Id);
        Assert.Equal(store.TerminalId, installation.TerminalId);
        Assert.Equal(store.Records.Installations.LocationId, installation.LocationId);

        Assert.Single(await inventory.AuditEvents.Where(e => e.CorrelationId == correlation && e.EventKind == AuditEventKind.ActorValidated).ToArrayAsync());
        Assert.Equal(0L, await AuditCount(observer, correlation));
        if (commit) await transaction.CommitAsync();
        else await transaction.RollbackAsync();
        Assert.Equal(commit ? 1L : 0L, await AuditCount(observer, correlation));
        output.WriteLine($"Shared backend/XID verified, separate migration histories, actor audit visible only after commit: {commit}.");

        static Task<string> ReadTransactionAsync(DbContext context) =>
            context.Database.SqlQueryRaw<string>("SELECT pg_backend_pid()::text||':'||pg_current_xact_id()::text AS \"Value\"").SingleAsync();
    }

    [Fact]
    public async Task RuntimeAclAndRealWriterRolesExposeTheRemainingLockLimitations()
    {
        await using var store = await CreateAsync();
        await using var runtime = await store.Records.OpenApiRuntimeAsync();
        Assert.Equal("mega_app_runtime", await Scalar<string>(runtime, "SELECT current_user"));
        foreach (var (table, column) in new[]
        {
            ("AccountOrganizationMemberships", "AccountId"),
            ("OrganizationTerminalAssociations", "Id"),
            ("AccountTerminalGrants", "Id"),
            ("AccountPermissionGrants", "Id"),
            ("TerminalLocationHistoryHeads", "TerminalId"),
            ("FunctionalPositions", "Id")
        })
            await Refused("42501", () => HistoryTestSupport.ExecuteAsync(runtime, $"""
                SELECT "{column}" FROM maintenance."{table}" WHERE false FOR SHARE
                """));

        foreach (var role in new[] { "mega_tests", "mega_record_audit_writer", "mega_location_history_writer", "mega_asset_installation_writer", "mega_record_audit_runtime" })
            await Refused("42501", () => HistoryTestSupport.ExecuteAsync(runtime, "SET ROLE " + role));
        Assert.True(await Scalar<bool>(runtime, """
            SELECT has_function_privilege(current_user,'maintenance.record_audit_begin_actor(uuid,uuid)','EXECUTE')
                AND NOT has_function_privilege(current_user,'maintenance.authority_permission_live(uuid)','EXECUTE')
                AND NOT has_schema_privilege(current_user,'maintenance','CREATE')
            """));
        await using (var runtimeTx = await runtime.BeginTransactionAsync())
        {
            Assert.NotEqual(Guid.Empty, await store.Records.BeginActorAsync(runtime));
            await runtimeTx.RollbackAsync();
        }

        await using var admin = await store.OpenAdminAsync();
        Assert.True(await Scalar<bool>(admin, """
            SELECT count(*)=8 AND bool_and(
                NOT has_table_privilege('mega_app_runtime',c.oid,'SELECT,INSERT,UPDATE,DELETE,TRUNCATE')
                AND NOT has_any_column_privilege('mega_app_runtime',c.oid,'SELECT,INSERT,UPDATE'))
            FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
            WHERE n.nspname='maintenance' AND c.relname IN ('AccountOrganizationMemberships',
                'OrganizationTerminalAssociations','AccountTerminalGrants','AccountPermissionGrants',
                'TerminalLocationHistoryHeads','FunctionalPositions','AuditEvents','AssetInstallations')
            """));
        Assert.True(await Scalar<bool>(admin, """
            SELECT p.prosecdef AND p.proowner<>c.relowner
                AND pg_get_userbyid(p.proowner)='mega_record_audit_writer'
                AND p.proconfig @> ARRAY['search_path=pg_catalog, pg_temp']
                AND NOT EXISTS(SELECT 1 FROM aclexplode(coalesce(p.proacl,acldefault('f',p.proowner))) a
                    WHERE a.grantee=0 AND a.privilege_type='EXECUTE')
                AND NOT EXISTS(SELECT 1 FROM pg_default_acl d
                    CROSS JOIN LATERAL aclexplode(d.defaclacl) a
                    WHERE d.defaclnamespace=(SELECT oid FROM pg_namespace WHERE nspname='maintenance')
                      AND a.grantee IN (0,(SELECT oid FROM pg_roles WHERE rolname='mega_app_runtime')))
            FROM pg_proc p, pg_class c
            WHERE p.oid='maintenance.record_audit_begin_actor(uuid,uuid)'::regprocedure
                AND c.oid='maintenance."AuditEvents"'::regclass
            """));

        await using var owner = await store.OpenAsync();
        await using var tx = await owner.BeginTransactionAsync();
        await store.BeginWriterAsync(owner);
        var customer = store.Records.Session.User.Id;
        Assert.Equal(customer, await Scalar<Guid>(owner, """
            SELECT "Id" FROM public."AspNetUsers" WHERE "Id"=$1 FOR SHARE
            """, customer));
        Assert.Equal(store.Records.Session.SessionId, await Scalar<Guid>(owner, """
            SELECT "Id" FROM public."UserSessions" WHERE "Id"=$1 FOR SHARE
            """, store.Records.Session.SessionId));
        // The fixture administrator supplies the unchanged value. The writer cannot read this column.
        await AuthorityTestStore.RejectAsync(owner, """
            UPDATE public."AspNetUsers" SET "ConcurrencyStamp"="ConcurrencyStamp" WHERE false
            """, "42501");
        var accountStamp = await Scalar<string>(admin, """
            SELECT "ConcurrencyStamp" FROM public."AspNetUsers" WHERE "Id"=$1
            """, customer);
        Assert.Equal(1, await Execute(owner, """
            UPDATE public."AspNetUsers" SET "ConcurrencyStamp"=$1 WHERE "Id"=$2
            """, accountStamp, customer));
        var sessionStamp = await Scalar<string>(admin, """
            SELECT "ConcurrencyStamp" FROM public."UserSessions" WHERE "Id"=$1
            """, store.Records.Session.SessionId);
        Assert.Equal(1, await Execute(owner, """
            UPDATE public."UserSessions" SET "ConcurrencyStamp"=$1 WHERE "Id"=$2
            """, sessionStamp, store.Records.Session.SessionId));
        await AuthorityTestStore.RejectAsync(owner, """
            UPDATE public."AspNetUsers" SET "IsActive"="IsActive" WHERE false
            """, "42501");
        await AuthorityTestStore.RejectAsync(owner, """
            UPDATE public."UserSessions" SET "RevokedAtUtc"="RevokedAtUtc" WHERE false
            """, "42501");

        await AuthorityTestStore.MembershipAsync(owner, customer, store.OrganizationId);
        var association = await store.AssociationAsync(owner);
        Assert.Equal(customer, await Scalar<Guid>(owner, ActiveMembership, customer));
        await AuthorityTestStore.RejectAsync(owner, $"""
            UPDATE maintenance."AccountOrganizationMemberships" SET "RevokedAtUtc"="RevokedAtUtc" WHERE "AccountId"='{customer}'
            """, "23514");
        await AuthorityTestStore.RejectAsync(owner, $"""
            UPDATE maintenance."OrganizationTerminalAssociations" SET "ValidUntilUtc"="ValidUntilUtc" WHERE "Id"='{association}'
            """, "23514");
        Assert.Equal(store.Records.PositionId, await Scalar<Guid>(owner, """
            SELECT "Id" FROM maintenance."FunctionalPositions" WHERE "Id"=$1
            """, store.Records.PositionId));
        await AuthorityTestStore.RejectAsync(owner, """
            SELECT "Id" FROM maintenance."FunctionalPositions" WHERE false FOR SHARE
            """, "42501");
        await tx.RollbackAsync();

        await using var head = await owner.BeginTransactionAsync();
        await HistoryTestSupport.ExecuteAsync(owner, "SET LOCAL ROLE mega_location_history_writer");
        Assert.Equal(store.TerminalId, await Scalar<Guid>(owner, """
            SELECT "TerminalId" FROM maintenance."TerminalLocationHistoryHeads" WHERE "TerminalId"=$1 FOR SHARE
            """, store.TerminalId));
        await AuthorityTestStore.RejectAsync(owner, $"""
            UPDATE maintenance."TerminalLocationHistoryHeads"
            SET "LastTreeVersion"="LastTreeVersion" WHERE "TerminalId"='{store.TerminalId}'
            """, "23514");
        await head.RollbackAsync();
        output.WriteLine("Runtime/role/business-column denials: 42501. Authority and history-head no-op: 23514. Existing A2 stamp no-op: 1 row each, rolled back.");
    }

    [Theory]
    [InlineData(true, IsolationLevel.ReadCommitted)]
    [InlineData(false, IsolationLevel.ReadCommitted)]
    [InlineData(false, IsolationLevel.Serializable)]
    public async Task MembershipRevokeWaitsForRealShareLockAndNeverReturnsTheStaleMembership(bool readFirst, IsolationLevel isolation)
    {
        await using var store = await CreateAsync();
        var account = await AddMembershipAsync(store);
        await using var reader = await store.OpenAsync();
        await using var revoker = await store.OpenAsync();
        await using var observer = await store.OpenAdminAsync();
        await using var readTx = await reader.BeginTransactionAsync(isolation);
        await using var revokeTx = await revoker.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var correlation = await store.Records.BeginActorAsync(reader);
        await HistoryTestSupport.ExecuteAsync(reader, "SET LOCAL ROLE mega_record_audit_writer; SET LOCAL statement_timeout='10s'");
        await store.BeginWriterAsync(revoker);
        if (readFirst)
        {
            Assert.Equal(account, await Scalar<Guid>(reader, ActiveMembership, account));
            var pending = RevokeMembershipAsync(revoker, account);
            await WaitForBlock(observer, revoker, reader);
            Assert.False(pending.IsCompleted);
            await readTx.CommitAsync();
            Assert.Equal(1, await pending);
            await revokeTx.CommitAsync();
            Assert.Equal(1L, await AuditCount(observer, correlation));
        }
        else
        {
            Assert.Equal(1, await RevokeMembershipAsync(revoker, account));
            await using var select = Command(reader, ActiveMembership, account);
            var pending = select.ExecuteScalarAsync();
            await WaitForBlock(observer, reader, revoker);
            await revokeTx.CommitAsync();
            if (isolation == IsolationLevel.Serializable)
                await Refused("40001", () => pending);
            else
                Assert.Null(await pending);
            await readTx.RollbackAsync();
            Assert.Equal(0L, await AuditCount(observer, correlation));
        }

        await using var fresh = await reader.BeginTransactionAsync();
        await HistoryTestSupport.ExecuteAsync(reader, "SET LOCAL ROLE mega_record_audit_writer");
        await using var current = Command(reader, ActiveMembership, account);
        Assert.Null(await current.ExecuteScalarAsync());
        await fresh.RollbackAsync();
        output.WriteLine($"pg_blocking_pids verified membership ordering, reader-first={readFirst}, isolation={isolation}; observer never reused an old allow.");
    }

    [Fact]
    public async Task ActualMembershipLockTimeoutRollsBackTheInFlightActorRecord()
    {
        await using var store = await CreateAsync();
        var account = await AddMembershipAsync(store);
        await using var holder = await store.OpenAsync();
        await using var contender = await store.OpenAsync();
        await using var observer = await store.OpenAdminAsync();
        await using var first = await holder.BeginTransactionAsync();
        await using var pending = await contender.BeginTransactionAsync();
        await store.BeginWriterAsync(holder);
        var correlation = await store.Records.BeginActorAsync(contender);
        await HistoryTestSupport.ExecuteAsync(contender, "SET LOCAL ROLE mega_record_audit_writer; SET LOCAL lock_timeout='300ms'");
        Assert.Equal(1, await RevokeMembershipAsync(holder, account));
        await Refused("55P03", () => Scalar<Guid>(contender, ActiveMembership, account));
        await pending.RollbackAsync();
        await first.RollbackAsync();
        Assert.Equal(0L, await AuditCount(observer, correlation));
        output.WriteLine("Actual membership lock timeout: SQLSTATE 55P03; pending actor evidence rolled back.");
    }

    [Fact]
    public async Task B2AndB3RejectAnExistingTransactionAndReadAuditRequiresAnApprovedWriterContract()
    {
        await using var store = await CreateAsync();
        await using var scope = store.Records.Factory.Services.CreateAsyncScope();
        var originalAuthorizer = scope.ServiceProvider.GetRequiredService<IOperationAuthorizer>();
        var session = store.Records.Session;
        var asset = store.Records.Installations.AssetId;
        await using var owner = await store.OpenAsync();
        await using var observer = await store.OpenAdminAsync();
        await using var tx = await owner.BeginTransactionAsync();
        await using var context = new MaintenanceContext(new DbContextOptionsBuilder<MaintenanceContext>().UseNpgsql(owner).Options);
        await context.Database.UseTransactionAsync(tx);
        var resolution = await new PostgresResourceResolver(context).ResolveAsync(
            new(new AuthorizationTarget.Current(new ResourceReference.PhysicalAsset(asset)), ExpectedTerminalId: store.TerminalId));
        Assert.IsType<ResourceResolution.Unavailable>(resolution);
        var query = await new PostgresScopedInventoryQueries(context, Assert.IsAssignableFrom<IInventoryQueryPlanner>(originalAuthorizer))
            .ReadAsync(new(new(session.User.Id, AccountKind.Customer, true, true), session.SessionId,
                new("customer.inventory.read"), InventoryReadKind.Detail, new(AssetId: asset)));
        Assert.Equal(InventoryReadOutcome.Unavailable, query.Outcome);
        Assert.Empty(query.Items);
        Assert.Equal(0L, await Scalar<long>(owner, """
            SELECT (SELECT count(*) FROM maintenance."AccountTerminalGrants")
                 + (SELECT count(*) FROM maintenance."AccountPermissionGrants")
            """));

        // Existing B2.7 actor scope never substitutes for a protected inventory-read audit contract.
        var correlation = await store.Records.BeginActorAsync(owner);
        await HistoryTestSupport.ExecuteAsync(owner, "SET LOCAL ROLE mega_record_audit_writer");
        await Refused("23514", () => Execute(owner, """
            INSERT INTO maintenance."AuditEvents"("Id","EventKind","ActorKind","ActorAccountId","TargetKind",
                "ReasonCode","RecordedAtUtc","Outcome","CorrelationId","DatabaseTransactionId")
            VALUES(gen_random_uuid(),17,2,$1,0,0,clock_timestamp(),2,$2,pg_current_xact_id())
            """, session.User.Id, correlation));
        await tx.RollbackAsync();
        Assert.Equal(0L, await AuditCount(observer, correlation));
        output.WriteLine("Existing B.2/B.3 returned Unavailable in a shared transaction. InventoryRead append rejected: SQLSTATE 23514.");
    }

    private Task<AuthorityTestStore> CreateAsync() => AuthorityTestStore.CreateAsync(database.ConnectionString, identityFirst: true);

    private static async Task<Guid> AddMembershipAsync(AuthorityTestStore store)
    {
        var account = store.Records.Session.User.Id;
        await using var connection = await store.OpenAsync();
        await using var tx = await connection.BeginTransactionAsync();
        await store.BeginWriterAsync(connection);
        await AuthorityTestStore.MembershipAsync(connection, account, store.OrganizationId);
        await tx.CommitAsync();
        return account;
    }

    private static Task<int> RevokeMembershipAsync(NpgsqlConnection connection, Guid account) =>
        Execute(connection, """
            UPDATE maintenance."AccountOrganizationMemberships" SET "RevokedAtUtc"=statement_timestamp() WHERE "AccountId"=$1
            """, account);

    private static async Task WaitForBlock(NpgsqlConnection observer, NpgsqlConnection waiting, NpgsqlConnection holder)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!timeout.IsCancellationRequested)
        {
            if (await Scalar<bool>(observer, "SELECT $1=ANY(pg_blocking_pids($2))", holder.ProcessID, waiting.ProcessID))
                return;
            await Task.Delay(20, timeout.Token);
        }
        throw new InvalidOperationException("Expected PostgreSQL blocker did not appear.");
    }

    private static Task<long> AuditCount(NpgsqlConnection observer, Guid correlation) =>
        Scalar<long>(observer, """
            SELECT count(*) FROM maintenance."AuditEvents" WHERE "CorrelationId"=$1
            """, correlation);

    private static async Task Refused(string sqlState, Func<Task> action) =>
        Assert.Equal(sqlState, (await Assert.ThrowsAsync<PostgresException>(action)).SqlState);

    private static NpgsqlCommand Command(NpgsqlConnection connection, string sql, params object[] values)
    {
        var command = new NpgsqlCommand(sql, connection);
        foreach (var value in values) command.Parameters.Add(new NpgsqlParameter { Value = value });
        return command;
    }

    private static async Task<int> Execute(NpgsqlConnection connection, string sql, params object[] values)
    {
        await using var command = Command(connection, sql, values);
        return await command.ExecuteNonQueryAsync();
    }

    private static async Task<T> Scalar<T>(NpgsqlConnection connection, string sql, params object[] values)
    {
        await using var command = Command(connection, sql, values);
        return Assert.IsType<T>(await command.ExecuteScalarAsync());
    }
}
