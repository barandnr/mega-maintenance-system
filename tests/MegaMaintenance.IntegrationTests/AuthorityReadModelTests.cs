using System.Text.Json;
using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Domain.Identity;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class AuthorityReadModelTests(IdentityDatabaseFixture database)
{
    [Fact]
    public async Task EfMaterializesTypedAuthorityProjectionsWithoutPersistingOrBootstrappingAnyGrant()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        await using var scope = store.Records.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        var id = Guid.NewGuid();
        var account = Guid.NewGuid();
        var terminal = Guid.NewGuid();
        var organization = Guid.NewGuid();
        var association = Guid.NewGuid();
        var source = Guid.NewGuid();
        var audit = Guid.NewGuid();
        // A SELECT-only fixture proves EF's UUID/enum/UTC precision mapping. It creates no authority row.
        var grant = await context.AccountTerminalGrants.FromSql($"""
            SELECT {id}::uuid "Id",{account}::uuid "AccountId",2 "AccountKind",2 "RoleCode",2 "ScopeKind",
                {terminal}::uuid "TerminalId",{organization}::uuid "OrganizationId",{association}::uuid "AssociationId",2 "AccessMode",
                '2026-11-19T10:00:00.123456Z'::timestamptz "ValidFromUtc",'2026-11-19T11:00:00Z'::timestamptz "ValidUntilUtc",
                '2026-11-19T10:30:00Z'::timestamptz "RevokedAtUtc",'2026-11-19T09:00:00Z'::timestamptz "HistoryFromUtc",
                '2026-11-19T09:30:00Z'::timestamptz "HistoryUntilUtc",2 "SourceKind",
                {source}::uuid "AuthoritySourcePermissionGrantId",{audit}::uuid "SourceAuditEventId"
            """).AsNoTracking().SingleAsync();
        Assert.Equal(id, grant.Id);
        Assert.Equal(account, grant.AccountId);
        Assert.Equal(AccountKind.Customer, grant.AccountKind);
        Assert.Equal(BusinessRole.CustomerTerminalEmployee, grant.RoleCode);
        Assert.Equal(AuthorityScopeKind.OrganizationTerminal, grant.ScopeKind);
        Assert.Equal((terminal, organization, association), (grant.TerminalId, grant.OrganizationId, grant.AssociationId));
        Assert.Equal(AuthorityAccessMode.Historical, grant.AccessMode);
        Assert.Equal(1234560, grant.ValidFromUtc.Ticks % TimeSpan.TicksPerSecond);
        Assert.Equal(DateTimeKind.Utc, grant.ValidFromUtc.Kind);
        Assert.True(grant.ValidUntilUtc > grant.ValidFromUtc);
        Assert.True(grant.RevokedAtUtc > grant.ValidFromUtc);
        Assert.True(grant.HistoryFromUtc < grant.HistoryUntilUtc);
        Assert.Equal(TerminalGrantSourceKind.AdministrativeAssignment, grant.SourceKind);
        Assert.Equal(source, grant.AuthoritySourcePermissionGrantId);
        Assert.Equal(audit, grant.SourceAuditEventId);
        var permission = await context.AccountPermissionGrants.FromSql($"""
            SELECT {id}::uuid "Id",{terminal}::uuid "TerminalGrantId",'customer.inventory.read'::varchar "OperationKey",
                2 "ResourceSelectorKind",2 "ResourceKind",{association}::uuid "ResourceId",false "MayDelegate",3 "AssignmentKind",
                {source}::uuid "SourcePermissionGrantId",{organization}::uuid "DelegationAuthorityPermissionGrantId",
                '2026-11-19T10:00:00.123456Z'::timestamptz "GrantedAtUtc",'2026-11-19T11:00:00Z'::timestamptz "ValidUntilUtc",
                '2026-11-19T10:30:00Z'::timestamptz "RevokedAtUtc",{audit}::uuid "GrantAuditEventId",
                NULL::uuid "SelectorTerminalId",{association}::uuid "SelectorLocationId",NULL::uuid "SelectorPositionId",
                NULL::uuid "SelectorAssetId",NULL::uuid "SelectorInstallationId"
            """).AsNoTracking().SingleAsync();
        Assert.Equal(id, permission.Id);
        Assert.Equal(terminal, permission.TerminalGrantId);
        Assert.Equal("customer.inventory.read", permission.OperationKey);
        Assert.Equal(AuthoritySelectorKind.SingleRecord, permission.ResourceSelectorKind);
        Assert.Equal(AuthorityResourceKind.Location, permission.ResourceKind);
        Assert.Equal(association, permission.ResourceId);
        Assert.False(permission.MayDelegate);
        Assert.Equal(PermissionAssignmentKind.CustomerDelegation, permission.AssignmentKind);
        Assert.Equal(source, permission.SourcePermissionGrantId);
        Assert.Equal(organization, permission.DelegationAuthorityPermissionGrantId);
        Assert.Equal(grant.ValidFromUtc, permission.GrantedAtUtc);
        Assert.Equal(grant.ValidUntilUtc, permission.ValidUntilUtc);
        Assert.Equal(grant.RevokedAtUtc, permission.RevokedAtUtc);
        Assert.Equal(audit, permission.GrantAuditEventId);
        Assert.DoesNotContain("SelectorLocationId", JsonSerializer.Serialize(permission), StringComparison.Ordinal);
        Assert.Empty(await context.AccountTerminalGrants.ToArrayAsync());
        Assert.Empty(await context.AccountPermissionGrants.ToArrayAsync());
    }
}
