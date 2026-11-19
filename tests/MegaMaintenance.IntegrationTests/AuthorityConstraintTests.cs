using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class AuthorityConstraintTests(IdentityDatabaseFixture database)
{
    // Detached copies exercise the database's actual CHECK/index definitions without creating a bootstrap,
    // seeding an Admin, or representing an unaudited row as real authority. These are shape tests only.
    [Fact]
    public async Task PostgreSqlGrantChecksAndPartialIndexesEnforceTaggedModesRolesAndNullScopeUniqueness()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await HistoryTestSupport.ExecuteAsync(connection, "CREATE TEMP TABLE c1_terminal_probe (LIKE maintenance.\"AccountTerminalGrants\" INCLUDING ALL)");
        var account = Guid.NewGuid();
        var terminal = Guid.NewGuid();
        var organization = Guid.NewGuid();
        var association = Guid.NewGuid();
        string Shape(Guid user, string changes = "") => $"""
            INSERT INTO c1_terminal_probe("Id","AccountId","AccountKind","RoleCode","ScopeKind","TerminalId","OrganizationId","AssociationId","AccessMode","ValidFromUtc","SourceKind","AuthoritySourcePermissionGrantId","SourceAuditEventId")
            VALUES(gen_random_uuid(),'{user}',2,2,2,'{terminal}','{organization}','{association}',1,statement_timestamp(),2,gen_random_uuid(),gen_random_uuid()) {changes}
            """;
        await HistoryTestSupport.ExecuteAsync(connection, Shape(account));
        await AuthorityTestStore.RejectAsync(connection, Shape(account).Replace($"'{terminal}'", "gen_random_uuid()", StringComparison.Ordinal), "23505");
        foreach (var sql in new[]
        {
            Shape(Guid.NewGuid()).Replace(",2,2,2,", ",1,2,2,", StringComparison.Ordinal),
            Shape(Guid.NewGuid()).Replace(",2,2,2,", ",2,3,2,", StringComparison.Ordinal),
            Shape(Guid.NewGuid()).Replace(",2,2,2,", ",2,2,1,", StringComparison.Ordinal),
            Shape(Guid.NewGuid()).Replace(",1,statement_timestamp()", ",2,statement_timestamp()", StringComparison.Ordinal),
            Shape(Guid.NewGuid()).Replace(",1,statement_timestamp()", ",99,statement_timestamp()", StringComparison.Ordinal),
            Shape(Guid.NewGuid()).Replace("statement_timestamp(),2,gen_random_uuid()", "'infinity'::timestamptz,2,gen_random_uuid()", StringComparison.Ordinal),
            Shape(Guid.NewGuid()).Replace("statement_timestamp(),2,gen_random_uuid()", "statement_timestamp(),2,NULL", StringComparison.Ordinal),
            Shape(Guid.NewGuid()).Replace("statement_timestamp(),2,gen_random_uuid()", "statement_timestamp(),99,gen_random_uuid()", StringComparison.Ordinal)
        }) await AuthorityTestStore.RejectAsync(connection, sql, "23514");
        var personnel = Guid.NewGuid();
        var personnelShape = Shape(personnel).Replace(",2,2,2,", ",1,5,1,", StringComparison.Ordinal)
            .Replace($"'{organization}','{association}'", "NULL,NULL", StringComparison.Ordinal);
        await HistoryTestSupport.ExecuteAsync(connection, personnelShape);
        await AuthorityTestStore.RejectAsync(connection, personnelShape, "23505");
        await HistoryTestSupport.ExecuteAsync(connection, personnelShape.Replace($"'{terminal}'", "gen_random_uuid()", StringComparison.Ordinal));
        var currentOrganizationScope = Shape(Guid.NewGuid()).Replace(",2,2,2,", ",1,5,2,", StringComparison.Ordinal);
        await HistoryTestSupport.ExecuteAsync(connection, currentOrganizationScope);
        await AuthorityTestStore.RejectAsync(connection, currentOrganizationScope.Replace($"'{association}'", "gen_random_uuid()", StringComparison.Ordinal), "23505");
        var expired = Guid.NewGuid();
        await HistoryTestSupport.ExecuteAsync(connection, Shape(expired));
        await HistoryTestSupport.ExecuteAsync(connection, $"UPDATE c1_terminal_probe SET \"ValidFromUtc\"=statement_timestamp()-interval '2 hours',\"ValidUntilUtc\"=statement_timestamp()-interval '1 hour' WHERE \"AccountId\"='{expired}'");
        await AuthorityTestStore.RejectAsync(connection, Shape(expired), "23505");
        await HistoryTestSupport.ExecuteAsync(connection, $"UPDATE c1_terminal_probe SET \"RevokedAtUtc\"=statement_timestamp() WHERE \"AccountId\"='{expired}'");
        await HistoryTestSupport.ExecuteAsync(connection, Shape(expired));
        var historical = Guid.NewGuid();
        var historyShape = Shape(historical).Replace("\"SourceAuditEventId\")", "\"SourceAuditEventId\",\"HistoryFromUtc\",\"HistoryUntilUtc\")", StringComparison.Ordinal)
            .Replace(",1,statement_timestamp()", ",2,statement_timestamp()", StringComparison.Ordinal)
            .Replace("gen_random_uuid())", "gen_random_uuid(),statement_timestamp()-interval '2 hours',statement_timestamp()-interval '1 hour')", StringComparison.Ordinal);
        await HistoryTestSupport.ExecuteAsync(connection, historyShape);
        await AuthorityTestStore.RejectAsync(connection, historyShape, "23505");
        await AuthorityTestStore.RejectAsync(connection, historyShape.Replace($"'{historical}'", $"'{Guid.NewGuid()}'", StringComparison.Ordinal)
            .Replace("statement_timestamp()-interval '1 hour'", "statement_timestamp()+interval '1 hour'", StringComparison.Ordinal), "23514");
        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task PermissionChecksEnforceSelectorSourceTagsTimeAndOneSourceWithNullsNotDistinct()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await HistoryTestSupport.ExecuteAsync(connection, "CREATE TEMP TABLE c1_permission_probe (LIKE maintenance.\"AccountPermissionGrants\" INCLUDING ALL)");
        var parent = Guid.NewGuid();
        string Shape(string selector = "1,NULL,NULL", string assignment = "2,gen_random_uuid(),NULL") => $"""
            INSERT INTO c1_permission_probe("Id","TerminalGrantId","OperationKey","ResourceSelectorKind","ResourceKind","ResourceId","MayDelegate","AssignmentKind","SourcePermissionGrantId","DelegationAuthorityPermissionGrantId","GrantAuditEventId")
            VALUES(gen_random_uuid(),'{parent}','customer.inventory.read',{selector},false,{assignment},gen_random_uuid())
            """;
        await HistoryTestSupport.ExecuteAsync(connection, Shape());
        await AuthorityTestStore.RejectAsync(connection, Shape(), "23505");
        foreach (var selector in new[] { "0,NULL,NULL", "3,NULL,NULL", "1,1,gen_random_uuid()", "2,NULL,gen_random_uuid()", "2,1,NULL", "2,6,gen_random_uuid()", "2,1,'00000000-0000-0000-0000-000000000000'::uuid" })
            await AuthorityTestStore.RejectAsync(connection, Shape(selector), "23514");
        foreach (var assignment in new[] { "0,NULL,NULL", "1,gen_random_uuid(),NULL", "2,NULL,NULL", "2,gen_random_uuid(),gen_random_uuid()", "3,gen_random_uuid(),NULL", "4,NULL,gen_random_uuid()" })
            await AuthorityTestStore.RejectAsync(connection, Shape(assignment: assignment), "23514");
        var record = Guid.NewGuid();
        await HistoryTestSupport.ExecuteAsync(connection, Shape($"2,2,'{record}'"));
        await AuthorityTestStore.RejectAsync(connection, Shape($"2,2,'{record}'"), "23505");
        var self = Guid.NewGuid();
        await AuthorityTestStore.RejectAsync(connection, Shape().Replace("VALUES(gen_random_uuid()", $"VALUES('{self}'", StringComparison.Ordinal)
            .Replace("false,2,gen_random_uuid()", $"false,2,'{self}'", StringComparison.Ordinal), "23514");
        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task ProductionTablesHaveRealRestrictAccountSourceSelectorAndDeferredTypedAuditForeignKeys()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync();
        await using var query = new NpgsqlCommand("""
            SELECT conname,confdeltype,condeferrable,condeferred FROM pg_constraint
            WHERE connamespace='maintenance'::regnamespace AND contype='f' AND conname IN (
                'FK_Membership_Account','FK_TerminalGrant_Account','FK_Association_CreationAudit','FK_TerminalGrant_CreationAudit',
                'FK_PermissionGrant_CreationAudit','FK_Audit_Association','FK_Audit_Membership','FK_Audit_TerminalGrant','FK_Audit_PermissionGrant')
            """, connection);
        await using var reader = await query.ExecuteReaderAsync();
        var count = 0;
        while (await reader.ReadAsync())
        {
            count++;
            Assert.Equal('r', reader.GetChar(1));
            var deferred = !reader.GetString(0).EndsWith("_Account", StringComparison.Ordinal);
            Assert.Equal(deferred, reader.GetBoolean(2));
            Assert.Equal(deferred, reader.GetBoolean(3));
        }
        Assert.Equal(9, count);
        await reader.DisposeAsync();
        await using var selectors = new NpgsqlCommand("""
            SELECT count(*) FROM pg_constraint WHERE conrelid='maintenance."AccountPermissionGrants"'::regclass
                AND contype='f' AND confdeltype='r' AND pg_get_constraintdef(oid) LIKE '%Selector%'
            """, connection);
        Assert.Equal(5L, await selectors.ExecuteScalarAsync());
    }
}
