using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class AuthorityFoundationTests(IdentityDatabaseFixture database)
{
    [Fact]
    public async Task FreshMigrationCreatesFourClosedTablesAndAssociationCommitsWithExactTypedCreationAudit()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await store.BeginWriterAsync(connection);
        var id = await store.AssociationAsync(connection);
        await transaction.CommitAsync();
        await using var scope = store.Records.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        Assert.False(context.Database.HasPendingModelChanges());
        Assert.Equal([AuthorizationLockMigrationTestStore.MigrationId, InventoryReadAuditMigrationTestStore.MigrationId,
            EquipmentRegistrationCommandLedgerMigrationTests.MigrationId(context)],
            await context.Database.GetPendingMigrationsAsync());
        var association = await context.OrganizationTerminalAssociations.SingleAsync();
        Assert.Equal(id, association.Id);
        Assert.Null(association.ValidUntilUtc);
        Assert.Equal(association.ValidFromUtc, association.RecordedAtUtc);
        var audit = await context.AuditEvents.SingleAsync(row => row.Id == association.SourceEvidenceReference);
        Assert.Equal(1, audit.AuthorityTargetKind);
        Assert.Equal(id, audit.TargetAssociationId);
        Assert.Equal(MegaMaintenance.Domain.Records.AuditEventKind.AssociationChange, audit.EventKind);
        Assert.Equal(store.Records.Session.User.Id, audit.ActorAccountId);
        Assert.Equal(store.OrganizationId, audit.ScopeOrganizationId);
        Assert.Equal(store.TerminalId, audit.ScopeTerminalId);
        Assert.Equal(18, context.Model.GetEntityTypes().Count());
        Assert.Empty(await context.AccountTerminalGrants.ToArrayAsync());
        Assert.Empty(await context.AccountPermissionGrants.ToArrayAsync());
    }

    [Fact]
    public async Task PostgreSqlStaticPolicyMatchesEveryDomainEntryWithoutAnyDatabaseRoleCatalog()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync();
        foreach (var operation in StaticAuthorityPolicy.All)
        {
            await using var command = new NpgsqlCommand("SELECT kind,mode,roles,resources,delegable,manage FROM maintenance.authority_policy(@key)", connection);
            // Migration login may SET the writer; API runtime may not.
            await HistoryTestSupport.ExecuteAsync(connection, "SET ROLE mega_record_audit_writer");
            command.Parameters.AddWithValue("key", operation.Key);
            await using (var reader = await command.ExecuteReaderAsync())
            {
                Assert.True(await reader.ReadAsync());
                Assert.Equal((int)operation.AccountKind, reader.GetInt32(0));
                Assert.Equal((int)operation.AccessMode, reader.GetInt32(1));
                Assert.Equal(operation.EligibleRoles.Select(role => (int)role).Order(), reader.GetFieldValue<int[]>(2).Order());
                Assert.Equal(operation.ResourceKinds.Select(kind => (int)kind).Order(), reader.GetFieldValue<int[]>(3).Order());
                Assert.Equal(operation.Delegable, reader.GetBoolean(4));
                Assert.Equal(operation.Action == AuthorityAction.Manage, reader.GetBoolean(5));
                Assert.False(await reader.ReadAsync());
            }
            await HistoryTestSupport.ExecuteAsync(connection, "RESET ROLE");
        }
    }
}
