using System.Data;
using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class AuthoritySecurityTests(IdentityDatabaseFixture database)
{
    [Fact]
    public async Task ActualApiLoginCannotReadWriteTruncateDelegateOrExecuteAuthorityAndAuditInternals()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        await using var api = await store.Records.OpenApiRuntimeAsync();
        Assert.Equal("mega_app_runtime", api.UserName);
        foreach (var table in new[] { "OrganizationTerminalAssociations", "AccountOrganizationMemberships", "AccountTerminalGrants", "AccountPermissionGrants", "AuditEvents", "RecordResponsibilities" })
            foreach (var sql in new[] { $"SELECT * FROM maintenance.\"{table}\"", $"INSERT INTO maintenance.\"{table}\" DEFAULT VALUES", $"DELETE FROM maintenance.\"{table}\" WHERE false", $"TRUNCATE maintenance.\"{table}\" CASCADE" })
            {
                var error = await Assert.ThrowsAsync<PostgresException>(() => HistoryTestSupport.ExecuteAsync(api, sql));
                Assert.Equal("42501", error.SqlState);
            }
        foreach (var role in new[] { "mega_record_audit_writer", "mega_tests", "mega_record_audit_runtime" })
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => HistoryTestSupport.ExecuteAsync(api, "SET ROLE " + role));
            Assert.Equal("42501", error.SqlState);
        }
        foreach (var sql in new[] { "SELECT * FROM maintenance.authority_policy('customer.inventory.read')", "SELECT maintenance.authority_permission_live(gen_random_uuid())", "GRANT mega_record_audit_writer TO mega_app_runtime" })
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => HistoryTestSupport.ExecuteAsync(api, sql));
            Assert.Equal("42501", error.SqlState);
        }
        await using var owner = await store.OpenAsync();
        foreach (var table in new[] { "OrganizationTerminalAssociations", "AccountOrganizationMemberships", "AccountTerminalGrants", "AccountPermissionGrants" })
            foreach (var operation in new[] { $"DELETE FROM maintenance.\"{table}\" WHERE false", $"TRUNCATE maintenance.\"{table}\" CASCADE" })
            {
                var error = await Assert.ThrowsAsync<PostgresException>(() => HistoryTestSupport.ExecuteAsync(owner, operation));
                Assert.Equal("42501", error.SqlState);
            }
    }

    [Fact]
    public async Task OperatorPrerequisiteIsMandatoryAndFailedMigrationLeavesNoAuthorityObjectsOrAuditColumns()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString, migrate: false);
        var error = await Assert.ThrowsAsync<PostgresException>(() => store.MigrateAsync());
        Assert.Equal("23514", error.SqlState);
        await using var connection = await store.OpenAsync();
        await using var check = new NpgsqlCommand("""
            SELECT to_regclass('maintenance."OrganizationTerminalAssociations"') IS NULL
                AND NOT EXISTS(SELECT 1 FROM information_schema.columns WHERE table_schema='maintenance' AND table_name='AuditEvents' AND column_name='AuthorityTargetKind')
                AND NOT EXISTS(SELECT 1 FROM maintenance."__EFMigrationsHistory" WHERE "MigrationId"='20261119105238_AddAuthorityFoundation')
            """, connection);
        Assert.Equal(true, await check.ExecuteScalarAsync());
        await store.PrepareExtensionAsync();
        await store.PrepareExtensionAsync();
        await store.MigrateAsync();
        await store.MigrateAsync();
        await using var scope = store.Records.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        Assert.Equal(10, (await context.Database.GetAppliedMigrationsAsync()).Count());
        Assert.Throws<NotSupportedException>(() => context.GetService<IMigrator>().GenerateScript(AuthorityTestStore.Migration, RecordAuditTestStore.MembershipMigration));
    }

    [Theory]
    [InlineData("GRANT SELECT ON TABLES TO PUBLIC")]
    [InlineData("GRANT INSERT ON TABLES TO mega_app_runtime")]
    [InlineData("GRANT EXECUTE ON FUNCTIONS TO mega_app_runtime")]
    public async Task UnsafeDefaultAclRollsBackTheEntireMigrationWithoutSilentlyRepairingDefaults(string grant)
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString, migrate: false);
        await store.PrepareExtensionAsync();
        await using var connection = await store.OpenAsync();
        await HistoryTestSupport.ExecuteAsync(connection, "ALTER DEFAULT PRIVILEGES IN SCHEMA maintenance " + grant);
        var error = await Assert.ThrowsAsync<PostgresException>(() => store.MigrateAsync());
        Assert.Equal("42501", error.SqlState);
        await using var check = new NpgsqlCommand("SELECT to_regclass('maintenance.\"AccountTerminalGrants\"') IS NULL", connection);
        Assert.Equal(true, await check.ExecuteScalarAsync());
        await HistoryTestSupport.ExecuteAsync(connection, "ALTER DEFAULT PRIVILEGES IN SCHEMA maintenance " + grant.Replace("GRANT", "REVOKE", StringComparison.Ordinal).Replace(" TO ", " FROM ", StringComparison.Ordinal));
        await store.MigrateAsync();
    }

    [Fact]
    public async Task StorageRequiresValidatedActorAndClosedBootstrapCannotBeOpenedByCallerSelectedSourceOrAudit()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        var customer = await store.CreateAccountAsync();
        var personnel = await store.CreateAccountAsync(MegaMaintenance.Domain.Identity.AccountKind.MegaPersonnel);
        await using var connection = await store.OpenAsync();
        await using (var unauthenticated = await connection.BeginTransactionAsync())
        {
            await HistoryTestSupport.ExecuteAsync(connection, "SET LOCAL ROLE mega_record_audit_writer");
            var error = await Assert.ThrowsAsync<PostgresException>(() => store.AssociationAsync(connection));
            Assert.Equal("28000", error.SqlState);
            await unauthenticated.RollbackAsync();
        }
        await using var transaction = await connection.BeginTransactionAsync();
        await store.BeginWriterAsync(connection);
        var association = await store.AssociationAsync(connection);
        await AuthorityTestStore.MembershipAsync(connection, customer, store.OrganizationId);
        foreach (var source in new[] { 1, 2, 3, 99 })
        {
            await AuthorityTestStore.RejectAsync(connection, $"""
                INSERT INTO maintenance."AccountTerminalGrants"("Id","AccountId","AccountKind","RoleCode","ScopeKind","TerminalId","OrganizationId","AssociationId","AccessMode","SourceKind","AuthoritySourcePermissionGrantId","SourceAuditEventId")
                VALUES(gen_random_uuid(),'{customer}',2,2,2,'{store.TerminalId}','{store.OrganizationId}','{association}',1,{source},{(source == 1 ? "NULL" : "gen_random_uuid()")},gen_random_uuid())
                """, source == 1 ? "42501" : "23514");
        }
        await AuthorityTestStore.RejectAsync(connection, $"""
            INSERT INTO maintenance."AccountTerminalGrants"("Id","AccountId","AccountKind","RoleCode","ScopeKind","TerminalId","AccessMode","SourceKind","SourceAuditEventId")
            VALUES(gen_random_uuid(),'{personnel}',1,3,1,'{store.TerminalId}',1,1,gen_random_uuid())
            """, "42501");
        await AuthorityTestStore.RejectAsync(connection, """
            INSERT INTO maintenance."AccountPermissionGrants"("Id","TerminalGrantId","OperationKey","ResourceSelectorKind","MayDelegate","AssignmentKind","GrantAuditEventId")
            VALUES(gen_random_uuid(),gen_random_uuid(),'personnel.inventory.write',1,false,1,gen_random_uuid())
            """, "23503");
        await transaction.CommitAsync();
        await using var scope = store.Records.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        Assert.Empty(await context.AccountTerminalGrants.ToArrayAsync());
        Assert.Empty(await context.AccountPermissionGrants.ToArrayAsync());
        Assert.DoesNotContain(await context.AuditEvents.ToArrayAsync(), row => row.AuthorityTargetKind is 2 or 3);
    }

    [Theory]
    [InlineData(IsolationLevel.RepeatableRead)]
    [InlineData(IsolationLevel.Serializable)]
    public async Task AuthorityWritesRejectStaleSnapshotIsolationInsteadOfUsingLockOnlySerialization(IsolationLevel isolation)
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(isolation);
        await store.BeginWriterAsync(connection);
        var error = await Assert.ThrowsAsync<PostgresException>(() => store.AssociationAsync(connection));
        Assert.Equal("25001", error.SqlState);
        await transaction.RollbackAsync();
    }
}
