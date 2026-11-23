using System.Data;
using MegaMaintenance.Application.Identity;
using MegaMaintenance.Domain.Records;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit.Abstractions;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class ProtectedInventoryReadAuditSpikeTests(IdentityDatabaseFixture database, ITestOutputHelper output)
{
    private const string ReadSql = "SELECT c1d_read_audit_spike.read_active_asset_ids($1,$2)";

    [Fact]
    public async Task RealInventoryReadGuardRejectsAppendDespiteValidatedTransactionActor()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString, identityFirst: true);
        await using var runtime = await store.Records.OpenApiRuntimeAsync();
        await using var writer = await store.OpenAsync();
        await using var observer = await store.OpenAdminAsync();
        const string append = """
            INSERT INTO maintenance."AuditEvents"("Id","EventKind","ActorKind","ActorAccountId","TargetKind","TargetTerminalId",
                "ScopeTerminalId","ScopeOrganizationId","ReasonCode","RecordedAtUtc","Outcome","CorrelationId","DatabaseTransactionId")
            VALUES(gen_random_uuid(),$1,2,$2,2,$3,$3,$4,0,clock_timestamp(),2,$5,pg_current_xact_id())
            """;
        var eventKind = (int)AuditEventKind.InventoryRead;
        Assert.Equal(17, eventKind);
        var actor = store.Records.Session.User.Id;

        await using (var runtimeTx = await runtime.BeginTransactionAsync())
        {
            var runtimeCorrelation = await store.Records.BeginActorAsync(runtime);
            await RejectAsync("42501", () => Execute(runtime, append, eventKind, actor, store.TerminalId, store.OrganizationId, runtimeCorrelation));
            await runtimeTx.RollbackAsync();
            Assert.Equal(0L, await RealAuditCount(observer, runtimeCorrelation));
        }

        await using var writerTx = await writer.BeginTransactionAsync();
        var writerCorrelation = await store.Records.BeginActorAsync(writer);
        await Execute(writer, "SET LOCAL ROLE mega_record_audit_writer");
        var error = await RejectAsync("23514", () => Execute(writer, append, eventKind, actor, store.TerminalId, store.OrganizationId, writerCorrelation));
        Assert.Equal("Invalid record audit context.", error.MessageText);
        await writerTx.RollbackAsync();
        Assert.Equal(0L, await RealAuditCount(observer, writerCorrelation));
        output.WriteLine("Real AuditEvents InventoryRead (17): runtime ACL 42501, existing C1 guard 23514 with validated actor and record writer.");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task SyntheticProjectionPublishesOnlyAfterCommitWithTypedJournal(int expectedCount)
    {
        await using var fixture = await CreateAsync(allowedAssetCount: expectedCount);
        await using var trusted = await fixture.OpenTrustedAsync();
        await using var observer = await fixture.Store.OpenAdminAsync();
        var publication = new Publication();

        await ReadAndPublishAsync(trusted, fixture.Store.Records.Session, fixture.Store.OrganizationId, fixture.Store.TerminalId, publication,
            async () =>
            {
                Assert.Equal(expectedCount, publication.BufferedCount);
                Assert.Null(publication.AssetIds);
                Assert.Equal(0L, await RealAuditCount(observer, publication.Correlation));
                Assert.Equal(0L, await SpikeJournalCount(observer));
            });

        Assert.Equal(fixture.AllowedAssetIds.Order(), Assert.IsType<Guid[]>(publication.AssetIds).Order());
        Assert.Equal(1L, await RealAuditCount(observer, publication.Correlation));
        Assert.True(await Scalar<bool>(observer, """
            SELECT j.actor_account_id=$2 AND j.target_terminal_id=$3 AND j.scope_organization_id=$4
                AND j.scope_association_id=$5 AND j.fixture_scope_id=$6 AND j.result_count=$7
                AND j.event_name='SpikeInventoryProjectionRead' AND j.operation_key='spike.inventory.active-asset-ids'
                AND j.projection='active-asset-ids' AND j.outcome=2 AND j.recorded_at_utc>=a."RecordedAtUtc"
                AND j.database_transaction_id=a."DatabaseTransactionId" AND j.correlation_id=a."CorrelationId"
                AND j.actor_account_id=a."ActorAccountId" AND a."EventKind"=1
            FROM c1d_read_audit_spike.read_journal j
            JOIN maintenance."AuditEvents" a ON a."Id"=j.actor_event_id
            WHERE j.correlation_id=$1
            """, publication.Correlation, fixture.Store.Records.Session.User.Id, fixture.Store.TerminalId,
                fixture.Store.OrganizationId, fixture.AssociationId, fixture.ScopeId, expectedCount));
        Assert.Equal(1L, await SpikeJournalCount(observer));
        Assert.Equal(0L, await Scalar<long>(observer, """
            SELECT (SELECT count(*) FROM maintenance."AccountTerminalGrants")
                 + (SELECT count(*) FROM maintenance."AccountPermissionGrants")
            """));
        output.WriteLine("Spike-only typed journal and ActorValidated committed together. The trusted buffer was populated before commit and published afterward.");
    }

    [Fact]
    public async Task ProjectionOverflowRollsBackWithoutPublishingPartialResults()
    {
        await using var fixture = await CreateAsync(allowedAssetCount: 3);
        await using var trusted = await fixture.OpenTrustedAsync();
        await using var observer = await fixture.Store.OpenAdminAsync();
        var publication = new Publication();
        await RejectAsync("54000", () => ReadAndPublishAsync(trusted, fixture.Store.Records.Session,
            fixture.Store.OrganizationId, fixture.Store.TerminalId, publication));
        Assert.NotEqual(Guid.Empty, publication.Correlation);
        Assert.Null(publication.BufferedCount);
        Assert.Null(publication.AssetIds);
        Assert.Equal(0L, await RealAuditCount(observer, publication.Correlation));
        Assert.Equal(0L, await SpikeJournalCount(observer));
    }

    [Theory]
    [InlineData(false, "23514", "spike_forced_immediate_failure")]
    [InlineData(true, "23503", "spike_commit_eligibility_fk")]
    public async Task JournalFailureRollsBackActorEvidenceAndSuppressesPublication(bool deferred, string state, string constraint)
    {
        await using var fixture = await CreateAsync(commitEligible: !deferred);
        await using var trusted = await fixture.OpenTrustedAsync();
        await using var observer = await fixture.Store.OpenAdminAsync();
        if (!deferred)
        {
            await Execute(observer, """
                ALTER TABLE c1d_read_audit_spike.read_journal
                ADD CONSTRAINT spike_forced_immediate_failure CHECK (false)
                """);
        }
        var publication = new Publication();
        var error = await RejectAsync(state, () => ReadAndPublishAsync(trusted, fixture.Store.Records.Session,
            fixture.Store.OrganizationId, fixture.Store.TerminalId, publication));

        Assert.Equal(constraint, error.ConstraintName);
        Assert.NotEqual(Guid.Empty, publication.Correlation);
        Assert.Equal(deferred ? 1 : (int?)null, publication.BufferedCount);
        Assert.Null(publication.AssetIds);
        Assert.Equal(0L, await RealAuditCount(observer, publication.Correlation));
        Assert.Equal(0L, await SpikeJournalCount(observer));
        output.WriteLine($"{constraint} rejected with {state}. Buffered before rejection: {deferred}. Published: false.");
    }

    [Theory]
    [InlineData("account")]
    [InlineData("organization")]
    [InlineData("terminal")]
    [InlineData("organization-and-terminal")]
    public async Task SyntheticScopeRejectsMismatchedActorOrganizationOrTerminal(string mismatch)
    {
        await using var fixture = await CreateAsync();
        await using var trusted = await fixture.OpenTrustedAsync();
        await using var observer = await fixture.Store.OpenAdminAsync();
        var grant = fixture.Store.Records.Session;
        if (mismatch == "account")
        {
            var services = fixture.Store.Records.Factory.Services;
            var other = await SessionTestAccounts.CreateAsync(services);
            grant = Assert.IsType<SessionGrant>(await SessionTestAccounts.InScope(services,
                s => s.GetRequiredService<IAuthenticationSessions>().LoginAsync(other.UserName, SessionTestAccounts.Password)));
        }
        var organization = mismatch is "organization" or "organization-and-terminal" ? fixture.OtherOrganizationId : fixture.Store.OrganizationId;
        var terminal = mismatch is "terminal" or "organization-and-terminal"
            ? fixture.Store.Records.Installations.OtherTerminalId : fixture.Store.TerminalId;
        var publication = new Publication();
        await RejectAsync("42501", () => ReadAndPublishAsync(trusted, grant, organization, terminal, publication));

        Assert.NotEqual(Guid.Empty, publication.Correlation);
        Assert.Null(publication.BufferedCount);
        Assert.Null(publication.AssetIds);
        Assert.Equal(0L, await RealAuditCount(observer, publication.Correlation));
        Assert.Equal(0L, await SpikeJournalCount(observer));
    }

    [Fact]
    public async Task A2RejectsSessionBoundToDifferentAccount()
    {
        await using var fixture = await CreateAsync();
        await using var trusted = await fixture.OpenTrustedAsync();
        await using var observer = await fixture.Store.OpenAdminAsync();
        var otherAccount = await fixture.Store.CreateAccountAsync();
        await using var transaction = await trusted.BeginTransactionAsync();
        await RejectAsync("28000", () => Scalar<Guid>(trusted, """
            SELECT maintenance.record_audit_begin_actor($1,$2)
            """, otherAccount, fixture.Store.Records.Session.SessionId));
        await transaction.RollbackAsync();

        Assert.Equal(0L, await Scalar<long>(observer, """
            SELECT count(*) FROM maintenance."AuditEvents" WHERE "ActorAccountId"=$1
            """, otherAccount));
        Assert.Equal(0L, await SpikeJournalCount(observer));
    }

    [Fact]
    public async Task ReadRejectsRevokedA2SessionBeforeBufferingAnything()
    {
        await using var fixture = await CreateAsync();
        await using var trusted = await fixture.OpenTrustedAsync();
        await using var observer = await fixture.Store.OpenAdminAsync();
        var grant = fixture.Store.Records.Session;
        await using (var services = fixture.Store.Records.Factory.Services.CreateAsyncScope())
            await services.ServiceProvider.GetRequiredService<IAuthenticationSessions>().RevokeAsync(grant.User.Id, grant.SessionId, false);

        var publication = new Publication();
        await RejectAsync("28000", () => ReadAndPublishAsync(trusted, grant, fixture.Store.OrganizationId, fixture.Store.TerminalId, publication));
        Assert.Equal(Guid.Empty, publication.Correlation);
        Assert.Null(publication.BufferedCount);
        Assert.Null(publication.AssetIds);
        Assert.Equal(0L, await SpikeJournalCount(observer));
    }

    [Fact]
    public async Task ProjectionResolvesCurrentAssociationEvenWhenSyntheticScopeStillExists()
    {
        await using var fixture = await CreateAsync();
        await using var writer = await fixture.Store.OpenAsync();
        await using (var transaction = await writer.BeginTransactionAsync())
        {
            await fixture.Store.BeginWriterAsync(writer);
            Assert.Equal(1, await Execute(writer, """
                UPDATE maintenance."OrganizationTerminalAssociations" SET "ValidUntilUtc"=statement_timestamp() WHERE "Id"=$1
                """, fixture.AssociationId));
            await transaction.CommitAsync();
        }

        await using var trusted = await fixture.OpenTrustedAsync();
        await using var observer = await fixture.Store.OpenAdminAsync();
        var publication = new Publication();
        await RejectAsync("42501", () => ReadAndPublishAsync(trusted, fixture.Store.Records.Session,
            fixture.Store.OrganizationId, fixture.Store.TerminalId, publication));
        Assert.NotEqual(Guid.Empty, publication.Correlation);
        Assert.Null(publication.BufferedCount);
        Assert.Null(publication.AssetIds);
        Assert.Equal(0L, await RealAuditCount(observer, publication.Correlation));
        Assert.Equal(0L, await SpikeJournalCount(observer));
    }

    [Fact]
    public async Task PooledConnectionRejectsActorEvidenceFromPriorTransaction()
    {
        await using var fixture = await CreateAsync();
        await using var observer = await fixture.Store.OpenAdminAsync();
        var poolSettings = new NpgsqlConnectionStringBuilder(HistoryTestEnvironment.AdminConnectionString)
        {
            Database = observer.Database,
            Pooling = true,
            MaxPoolSize = 1
        };
        await using var pool = NpgsqlDataSource.Create(poolSettings.ConnectionString);
        Guid correlation;
        int backend;
        string xid;
        await using (var first = await pool.OpenConnectionAsync())
        {
            await EnterTrustedExecutorAsync(first);
            backend = first.ProcessID;
            await using var firstTx = await first.BeginTransactionAsync();
            correlation = await fixture.Store.Records.BeginActorAsync(first);
            xid = await Scalar<string>(first, "SELECT pg_current_xact_id()::text");
            await firstTx.CommitAsync();
        }

        Assert.Equal(1L, await RealAuditCount(observer, correlation));
        Assert.Equal(0L, await SpikeJournalCount(observer));
        await using var reused = await pool.OpenConnectionAsync();
        await EnterTrustedExecutorAsync(reused);
        Assert.Equal(backend, reused.ProcessID);
        await using var secondTx = await reused.BeginTransactionAsync();
        Assert.NotEqual(xid, await Scalar<string>(reused, "SELECT pg_current_xact_id()::text"));
        await RejectAsync("28000", () => Scalar<Guid[]>(reused, ReadSql, fixture.Store.OrganizationId, fixture.Store.TerminalId));
        await secondTx.RollbackAsync();
        Assert.Equal(1L, await RealAuditCount(observer, correlation));
        Assert.Equal(0L, await SpikeJournalCount(observer));
    }

    [Fact]
    public async Task RepeatedReadInSameTransactionCannotCreateAnotherJournalEntry()
    {
        await using var fixture = await CreateAsync();
        await using var trusted = await fixture.OpenTrustedAsync();
        await using var observer = await fixture.Store.OpenAdminAsync();
        await using var transaction = await trusted.BeginTransactionAsync();
        var correlation = await fixture.Store.Records.BeginActorAsync(trusted);
        Assert.Single(await Scalar<Guid[]>(trusted, ReadSql, fixture.Store.OrganizationId, fixture.Store.TerminalId));
        await RejectAsync("23505", () => Scalar<Guid[]>(trusted, ReadSql, fixture.Store.OrganizationId, fixture.Store.TerminalId));
        await transaction.RollbackAsync();
        Assert.Equal(0L, await SpikeJournalCount(observer));
        Assert.Equal(0L, await RealAuditCount(observer, correlation));
    }

    [Fact]
    public async Task OnlyTrustedClientCanInvokeProjectionAndJournalCannotBeAppendedDirectly()
    {
        await using var fixture = await CreateAsync();
        await using var runtime = await fixture.Store.Records.OpenApiRuntimeAsync();
        await using var trusted = await fixture.OpenTrustedAsync();
        await using var observer = await fixture.Store.OpenAdminAsync();
        await RejectAsync("42501", () => Scalar<Guid[]>(runtime, ReadSql, fixture.Store.OrganizationId, fixture.Store.TerminalId));
        await RejectAsync("42501", () => Execute(runtime, "SET ROLE mega_c1d_spike_read_executor"));
        await RejectAsync("42501", () => Execute(trusted, "SET ROLE mega_c1d_spike_read_owner"));
        await RejectAsync("42501", () => Execute(trusted, "SET ROLE mega_record_audit_writer"));
        await RejectAsync("42501", () => Execute(trusted, "SET ROLE mega_tests"));
        await RejectAsync("42501", () => Execute(trusted, "SELECT maintenance.record_audit_assert_actor()"));

        foreach (var connection in new[] { runtime, trusted })
        {
            await RejectAsync("42501", () => Execute(connection, """SELECT "AssetId" FROM maintenance."AssetInstallations" """));
            await RejectAsync("42501", () => Execute(connection, "SELECT correlation_id FROM c1d_read_audit_spike.read_journal"));
            await RejectAsync("42501", () => Execute(connection, """
                INSERT INTO c1d_read_audit_spike.read_journal(correlation_id) SELECT gen_random_uuid() WHERE false
                """));
            foreach (var sql in new[]
            {
                """ SELECT "Id" FROM maintenance."AuditEvents" """,
                """ INSERT INTO maintenance."AuditEvents"("Id") SELECT gen_random_uuid() WHERE false """,
                """ UPDATE maintenance."AuditEvents" SET "Outcome"=2 WHERE false """,
                """ DELETE FROM maintenance."AuditEvents" WHERE false """
            })
                await RejectAsync("42501", () => Execute(connection, sql));
        }

        Assert.True(await Scalar<bool>(observer, """
            SELECT p.prosecdef AND r.rolname='mega_c1d_spike_read_owner'
               AND NOT (r.rolcanlogin OR r.rolsuper OR r.rolbypassrls OR r.rolinherit OR r.rolcreaterole OR r.rolcreatedb OR r.rolreplication)
               AND p.proconfig @> ARRAY['search_path=pg_catalog, pg_temp']
               AND NOT has_schema_privilege(r.oid,n.oid,'CREATE')
               AND NOT has_schema_privilege(r.oid,'maintenance','CREATE')
               AND has_function_privilege('mega_c1d_spike_read_executor',p.oid,'EXECUTE')
               AND NOT has_function_privilege('mega_app_runtime',p.oid,'EXECUTE')
               AND NOT EXISTS (SELECT 1 FROM aclexplode(p.proacl) a WHERE a.grantee=0 AND a.privilege_type='EXECUTE')
               AND NOT has_any_column_privilege(r.oid,'maintenance."AuditEvents"','SELECT,INSERT,UPDATE')
               AND NOT has_table_privilege(r.oid,'c1d_read_audit_spike.read_journal','UPDATE,DELETE,TRUNCATE')
               AND NOT has_any_column_privilege(r.oid,'maintenance."AssetInstallations"','INSERT,UPDATE')
            FROM pg_proc p JOIN pg_roles r ON r.oid=p.proowner JOIN pg_namespace n ON n.oid=p.pronamespace
            WHERE p.oid='c1d_read_audit_spike.read_active_asset_ids(uuid,uuid)'::regprocedure
            """));
        Assert.Equal(0L, await SpikeJournalCount(observer));
    }

    private static async Task EnterTrustedExecutorAsync(NpgsqlConnection connection)
    {
        // Isolated-cluster harness uses admin authentication only to enter a NOLOGIN executor.
        await Execute(connection, "SET SESSION AUTHORIZATION mega_c1d_spike_read_executor");
        Assert.True(await Scalar<bool>(connection, """
            SELECT current_user='mega_c1d_spike_read_executor' AND session_user='mega_c1d_spike_read_executor'
                AND NOT (r.rolcanlogin OR r.rolsuper OR r.rolbypassrls OR r.rolinherit OR r.rolcreaterole OR r.rolcreatedb OR r.rolreplication)
                AND NOT EXISTS (SELECT 1 FROM pg_auth_members m WHERE m.roleid=r.oid OR m.member=r.oid)
            FROM pg_roles r WHERE r.rolname=session_user
            """));
    }

    private static async Task ReadAndPublishAsync(NpgsqlConnection trusted, SessionGrant actor, Guid organization, Guid terminal,
        Publication publication, Func<Task>? beforeCommit = null)
    {
        // Fixture UOW. The callback and buffer count are test instrumentation. Only the trusted caller owns the transaction.
        await using var transaction = await trusted.BeginTransactionAsync();
        publication.Correlation = await Scalar<Guid>(trusted, "SELECT maintenance.record_audit_begin_actor($1,$2)", actor.User.Id, actor.SessionId);
        var buffer = await Scalar<Guid[]>(trusted, ReadSql, organization, terminal);
        publication.BufferedCount = buffer.Length;
        if (beforeCommit is not null) await beforeCommit();
        await transaction.CommitAsync();
        publication.AssetIds = buffer;
    }

    private async Task<Fixture> CreateAsync(bool commitEligible = true, int allowedAssetCount = 1)
    {
        var store = await AuthorityTestStore.CreateAsync(database.ConnectionString, identityFirst: true);
        try
        {
            var otherOrganization = Guid.NewGuid();
            Guid association;
            var installations = store.Records.Installations;
            var allowedAssets = new List<Guid> { installations.AssetId };
            await using (var seed = await store.OpenAsync())
            await using (var transaction = await seed.BeginTransactionAsync(IsolationLevel.ReadCommitted))
            {
                await store.Records.BeginActorAsync(seed);
                await Execute(seed, """
                    INSERT INTO maintenance."Organizations"("Id","DisplayName","CreatedAtUtc")
                    VALUES($1,'Synthetic other read scope',clock_timestamp())
                    """, otherOrganization);
                while (allowedAssets.Count < allowedAssetCount)
                    allowedAssets.Add(await SeedInstallationAsync(seed, installations, installations.TerminalId, installations.LocationId));
                await SeedInstallationAsync(seed, installations, installations.OtherTerminalId, installations.OtherLocationId);
                await Execute(seed, "SET LOCAL ROLE mega_record_audit_writer");
                await AuthorityTestStore.MembershipAsync(seed, store.Records.Session.User.Id, store.OrganizationId);
                association = await store.AssociationAsync(seed);
                await store.AssociationAsync(seed, otherOrganization, installations.TerminalId);
                await store.AssociationAsync(seed, store.OrganizationId, installations.OtherTerminalId);
                await store.AssociationAsync(seed, otherOrganization, installations.OtherTerminalId);
                await transaction.CommitAsync();
            }

            var scope = Guid.NewGuid();
            await using var admin = await store.OpenAdminAsync();
            await using var setup = await admin.BeginTransactionAsync();
            await Execute(admin, ProtectedInventoryReadAuditSpikeSql.Setup);
            await Execute(admin, """
                INSERT INTO c1d_read_audit_spike.read_scopes(id,account_id,organization_id,terminal_id,association_id)
                VALUES($1,$2,$3,$4,$5)
                """, scope, store.Records.Session.User.Id, store.OrganizationId, store.TerminalId, association);
            if (commitEligible)
                await Execute(admin, "INSERT INTO c1d_read_audit_spike.commit_eligibility(scope_id) VALUES($1)", scope);
            await setup.CommitAsync();
            return new Fixture(store, otherOrganization, scope, association, allowedAssets);
        }
        catch
        {
            await store.DisposeAsync();
            throw;
        }
    }

    private static async Task<Guid> SeedInstallationAsync(NpgsqlConnection seed, InstallationTestStore store, Guid terminal, Guid location)
    {
        var id = Guid.NewGuid();
        await using (var asset = AssetTestStore.InsertCommand(seed, id))
            await asset.ExecuteNonQueryAsync();
        await using var installation = store.OpenCommand(seed, asset: id, terminal: terminal, location: location);
        Assert.IsType<Guid>(await installation.ExecuteScalarAsync());
        return id;
    }

    private static Task<long> RealAuditCount(NpgsqlConnection observer, Guid correlation) =>
        Scalar<long>(observer, """SELECT count(*) FROM maintenance."AuditEvents" WHERE "CorrelationId"=$1""", correlation);

    private static Task<long> SpikeJournalCount(NpgsqlConnection observer) =>
        Scalar<long>(observer, "SELECT count(*) FROM c1d_read_audit_spike.read_journal");

    private static async Task<PostgresException> RejectAsync(string sqlState, Func<Task> command)
    {
        var error = await Assert.ThrowsAsync<PostgresException>(command);
        Assert.Equal(sqlState, error.SqlState);
        return error;
    }

    private static NpgsqlCommand Command(NpgsqlConnection connection, string sql, params object[] parameters)
    {
        var command = new NpgsqlCommand(sql, connection);
        foreach (var value in parameters) command.Parameters.Add(new NpgsqlParameter { Value = value });
        return command;
    }

    private static async Task<int> Execute(NpgsqlConnection connection, string sql, params object[] parameters)
    {
        await using var command = Command(connection, sql, parameters);
        return await command.ExecuteNonQueryAsync();
    }

    private static async Task<T> Scalar<T>(NpgsqlConnection connection, string sql, params object[] parameters)
    {
        await using var command = Command(connection, sql, parameters);
        return Assert.IsType<T>(await command.ExecuteScalarAsync());
    }

    private sealed class Publication
    {
        public Guid Correlation { get; set; }
        public int? BufferedCount { get; set; }
        public Guid[]? AssetIds { get; set; }
    }

    private sealed record Fixture(AuthorityTestStore Store, Guid OtherOrganizationId, Guid ScopeId, Guid AssociationId,
        IReadOnlyList<Guid> AllowedAssetIds) : IAsyncDisposable
    {
        internal async Task<NpgsqlConnection> OpenTrustedAsync()
        {
            var connection = await Store.OpenAdminAsync();
            try
            {
                await EnterTrustedExecutorAsync(connection);
                return connection;
            }
            catch
            {
                await connection.DisposeAsync();
                throw;
            }
        }

        public ValueTask DisposeAsync() => Store.DisposeAsync();
    }
}
