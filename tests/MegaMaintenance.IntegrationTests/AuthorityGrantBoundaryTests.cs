using MegaMaintenance.Domain.Identity;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class AuthorityGrantBoundaryTests(IdentityDatabaseFixture database)
{
    [Fact]
    public async Task RealGrantIngressRejectsForeignBindingsMissingMembershipAndHistoryOutsideTheRecordedPeriodBeforeSourceTrust()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        var customer = await store.CreateAccountAsync();
        var noMembership = await store.CreateAccountAsync();
        var personnel = await store.CreateAccountAsync(AccountKind.MegaPersonnel);
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await store.BeginWriterAsync(connection);
        var association = await store.AssociationAsync(connection);
        await AuthorityTestStore.MembershipAsync(connection, customer, store.OrganizationId);
        string Insert(Guid account, int kind = 2, int role = 2, int scope = 2, Guid? terminal = null, Guid? organization = null,
            int mode = 1, string from = "NULL", string until = "NULL") => $"""
            INSERT INTO maintenance."AccountTerminalGrants"("Id","AccountId","AccountKind","RoleCode","ScopeKind","TerminalId","OrganizationId","AssociationId",
                "AccessMode","HistoryFromUtc","HistoryUntilUtc","SourceKind","AuthoritySourcePermissionGrantId","SourceAuditEventId")
            VALUES(gen_random_uuid(),'{account}',{kind},{role},{scope},'{terminal ?? store.TerminalId}','{organization ?? store.OrganizationId}','{association}',
                {mode},{from},{until},2,gen_random_uuid(),gen_random_uuid())
            """;
        await AuthorityTestStore.RejectAsync(connection, Insert(customer, kind: 1, role: 5), "23514");
        await AuthorityTestStore.RejectAsync(connection, Insert(personnel), "23514");
        await AuthorityTestStore.RejectAsync(connection, Insert(customer, terminal: Guid.Empty), "23514");
        await AuthorityTestStore.RejectAsync(connection, Insert(customer, terminal: store.Records.Installations.OtherTerminalId), "23514");
        await AuthorityTestStore.RejectAsync(connection, Insert(customer, organization: Guid.NewGuid()), "23514");
        await AuthorityTestStore.RejectAsync(connection, Insert(noMembership), "23514");
        await AuthorityTestStore.RejectAsync(connection, Insert(customer, scope: 1), "23514");
        await AuthorityTestStore.RejectAsync(connection, Insert(customer, mode: 2,
            from: "statement_timestamp()-interval '1 hour'", until: "statement_timestamp()-interval '1 minute'"), "23514");
        await HistoryTestSupport.ExecuteAsync(connection, $"UPDATE maintenance.\"OrganizationTerminalAssociations\" SET \"ValidUntilUtc\"=statement_timestamp() WHERE \"Id\"='{association}'");
        await AuthorityTestStore.RejectAsync(connection, Insert(customer), "23514");
        await HistoryTestSupport.ExecuteAsync(connection, $"UPDATE maintenance.\"AccountOrganizationMemberships\" SET \"RevokedAtUtc\"=statement_timestamp() WHERE \"AccountId\"='{customer}'");
        await AuthorityTestStore.RejectAsync(connection, Insert(customer), "23514");
        await transaction.CommitAsync();
    }

    [Fact]
    public async Task MissingSourceCannotBeConvertedIntoLiveAuthorityAndUnknownKeysHaveNoSqlPolicy()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync();
        await HistoryTestSupport.ExecuteAsync(connection, "SET ROLE mega_record_audit_writer");
        await using var query = new NpgsqlCommand("SELECT maintenance.authority_permission_live(NULL),maintenance.authority_permission_live(gen_random_uuid()),(SELECT count(*) FROM maintenance.authority_policy('personnel.inventory.write')),(SELECT count(*) FROM maintenance.authority_policy('*'))", connection);
        await using var reader = await query.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.False(reader.GetBoolean(0));
        Assert.False(reader.GetBoolean(1));
        Assert.Equal(0L, reader.GetInt64(2));
        Assert.Equal(0L, reader.GetInt64(3));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AuditFailureDuringAssociationCloseOrMembershipRevokeLeavesOriginalAuthorityRecordUnchanged(bool membership)
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        var account = await store.CreateAccountAsync();
        await using var connection = await store.OpenAsync();
        Guid association;
        await using (var creation = await connection.BeginTransactionAsync())
        {
            await store.BeginWriterAsync(connection);
            association = await store.AssociationAsync(connection);
            await AuthorityTestStore.MembershipAsync(connection, account, store.OrganizationId);
            await creation.CommitAsync();
        }
        await HistoryTestSupport.ExecuteAsync(connection, $$"""
            CREATE FUNCTION maintenance.c1_revoke_fault() RETURNS trigger LANGUAGE plpgsql AS $fault$
            BEGIN IF NEW."AuthorityTargetKind"={{(membership ? 4 : 1)}} THEN RAISE EXCEPTION 'Synthetic revoke audit failure' USING ERRCODE='23514'; END IF; RETURN NEW; END;
            $fault$;
            CREATE TRIGGER zz_c1_revoke_fault BEFORE INSERT ON maintenance."AuditEvents" FOR EACH ROW EXECUTE FUNCTION maintenance.c1_revoke_fault();
            """);
        await using (var revocation = await connection.BeginTransactionAsync())
        {
            await store.BeginWriterAsync(connection);
            var sql = membership
                ? $"UPDATE maintenance.\"AccountOrganizationMemberships\" SET \"RevokedAtUtc\"=statement_timestamp() WHERE \"AccountId\"='{account}'"
                : $"UPDATE maintenance.\"OrganizationTerminalAssociations\" SET \"ValidUntilUtc\"=statement_timestamp() WHERE \"Id\"='{association}'";
            var error = await Assert.ThrowsAsync<PostgresException>(() => HistoryTestSupport.ExecuteAsync(connection, sql));
            Assert.Equal("23514", error.SqlState);
            await revocation.RollbackAsync();
        }
        await using var check = new NpgsqlCommand($"""
            SELECT (SELECT "ValidUntilUtc" IS NULL FROM maintenance."OrganizationTerminalAssociations" WHERE "Id"='{association}')
                AND (SELECT "RevokedAtUtc" IS NULL FROM maintenance."AccountOrganizationMemberships" WHERE "AccountId"='{account}')
            """, connection);
        Assert.Equal(true, await check.ExecuteScalarAsync());
    }

    [Fact]
    public async Task CorruptedNonAdminSourceCycleAndMissingEdgeFailClosedWithoutAnyBootstrapFixture()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        var coordinator = await store.CreateAccountAsync(AccountKind.MegaPersonnel);
        var field = await store.CreateAccountAsync(AccountKind.MegaPersonnel);
        var firstGrant = Guid.NewGuid();
        var secondGrant = Guid.NewGuid();
        var firstPermission = Guid.NewGuid();
        var secondPermission = Guid.NewGuid();
        await using var admin = await store.OpenAdminAsync();
        await using var transaction = await admin.BeginTransactionAsync();
        // Privileged corruption injection in an always-rolled-back isolated test transaction.
        // No Admin, OperatorBootstrap, successful authority mutation or committed grant is used.
        await HistoryTestSupport.ExecuteAsync(admin, $"""
            SET LOCAL session_replication_role=replica;
            INSERT INTO maintenance."AccountTerminalGrants"("Id","AccountId","AccountKind","RoleCode","ScopeKind","TerminalId","AccessMode","SourceKind","AuthoritySourcePermissionGrantId","SourceAuditEventId")
            VALUES('{firstGrant}','{coordinator}',1,4,1,'{store.TerminalId}',1,2,'{secondPermission}',gen_random_uuid()),
                  ('{secondGrant}','{field}',1,5,1,'{store.TerminalId}',1,2,'{firstPermission}',gen_random_uuid());
            INSERT INTO maintenance."AccountPermissionGrants"("Id","TerminalGrantId","OperationKey","ResourceSelectorKind","ResourceKind","ResourceId","MayDelegate","AssignmentKind","SourcePermissionGrantId","GrantAuditEventId")
            VALUES('{firstPermission}','{firstGrant}','personnel.inventory.read',2,2,'{store.Records.Installations.LocationId}',true,2,'{secondPermission}',gen_random_uuid()),
                  ('{secondPermission}','{secondGrant}','personnel.inventory.read',1,NULL,NULL,false,2,'{firstPermission}',gen_random_uuid());
            SET LOCAL session_replication_role=origin;
            """);
        await using var cycle = new NpgsqlCommand($"SELECT maintenance.authority_permission_live('{firstPermission}')", admin);
        Assert.Equal(false, await cycle.ExecuteScalarAsync());
        await HistoryTestSupport.ExecuteAsync(admin, "SAVEPOINT missing_source_probe");
        await HistoryTestSupport.ExecuteAsync(admin, $"SET LOCAL session_replication_role=replica; DELETE FROM maintenance.\"AccountPermissionGrants\" WHERE \"Id\"='{secondPermission}'; SET LOCAL session_replication_role=origin");
        Assert.Equal(false, await cycle.ExecuteScalarAsync());
        await HistoryTestSupport.ExecuteAsync(admin, "ROLLBACK TO SAVEPOINT missing_source_probe; RELEASE SAVEPOINT missing_source_probe");
        await store.BeginWriterAsync(admin);
        await HistoryTestSupport.ExecuteAsync(admin, $"UPDATE maintenance.\"AccountPermissionGrants\" SET \"RevokedAtUtc\"=statement_timestamp() WHERE \"Id\"='{firstPermission}'");
        await using var cascade = new NpgsqlCommand("""
            SELECT (SELECT count(*) FROM maintenance."AccountPermissionGrants" WHERE "RevokedAtUtc" IS NOT NULL),
                (SELECT count(*) FROM maintenance."AccountTerminalGrants" WHERE "RevokedAtUtc" IS NOT NULL),
                (SELECT count(*) FROM maintenance."AuditEvents" WHERE "EventKind"=11),
                (SELECT count(*) FROM maintenance."AuditEvents" WHERE "EventKind"=13)
            """, admin);
        await using (var revoked = await cascade.ExecuteReaderAsync())
        {
            Assert.True(await revoked.ReadAsync());
            for (var column = 0; column < 4; column++) Assert.Equal(2L, revoked.GetInt64(column));
        }
        await transaction.RollbackAsync();
        await using var count = new NpgsqlCommand("SELECT (SELECT count(*) FROM maintenance.\"AccountTerminalGrants\")+(SELECT count(*) FROM maintenance.\"AccountPermissionGrants\")", admin);
        Assert.Equal(0L, await count.ExecuteScalarAsync());
    }
}
