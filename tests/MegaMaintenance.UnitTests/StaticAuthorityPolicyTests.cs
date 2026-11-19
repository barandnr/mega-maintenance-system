using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Domain.Identity;
using MegaMaintenance.Infrastructure.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace MegaMaintenance.UnitTests;

public sealed class StaticAuthorityPolicyTests
{
    [Theory]
    [InlineData(BusinessRole.CustomerTerminalManager, AccountKind.Customer, "Customer.TerminalManager")]
    [InlineData(BusinessRole.CustomerTerminalEmployee, AccountKind.Customer, "Customer.TerminalEmployee")]
    [InlineData(BusinessRole.MegaAdmin, AccountKind.MegaPersonnel, "Mega.Admin")]
    [InlineData(BusinessRole.MegaTechnicalCoordinator, AccountKind.MegaPersonnel, "Mega.TechnicalCoordinator")]
    [InlineData(BusinessRole.MegaFieldTechnicalService, AccountKind.MegaPersonnel, "Mega.FieldTechnicalService")]
    [InlineData(BusinessRole.MegaItOt, AccountKind.MegaPersonnel, "Mega.ItOt")]
    public void RolesHaveExactlyTheApprovedAccountClassAndStableCode(BusinessRole role, AccountKind kind, string code)
    {
        Assert.Equal(kind, BusinessRoles.AccountKindFor(role));
        Assert.Equal(code, BusinessRoles.CodeFor(role));
        Assert.Equal(6, Enum.GetValues<BusinessRole>().Length);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(-1)]
    public void UnknownRolesCannotBecomeAnAccountClassOrEligibleRole(int value)
    {
        var role = (BusinessRole)value;
        Assert.Null(BusinessRoles.AccountKindFor(role));
        Assert.Null(BusinessRoles.CodeFor(role));
        Assert.All(StaticAuthorityPolicy.All, operation => Assert.False(StaticAuthorityPolicy.IsEligible(role, operation.Key)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("*")]
    [InlineData("personnel.inventory.write")]
    [InlineData("personnel.internal-notes.read")]
    [InlineData("personnel.internal-notes.write")]
    [InlineData("customer.records.history.read")]
    [InlineData("personnel.asset.delete")]
    [InlineData("personnel.installation.transfer")]
    [InlineData("personnel.root")]
    [InlineData("personnel.override")]
    [InlineData("Customer.Inventory.Read")]
    public void UnknownBroadAndUnimplementedModuleKeysRemainClosed(string? key)
    {
        Assert.Null(StaticAuthorityPolicy.Find(key));
        Assert.All(Enum.GetValues<BusinessRole>(), role => Assert.False(StaticAuthorityPolicy.IsEligible(role, key)));
    }

    [Fact]
    public void RoleEligibilityNeverCrossesAccountClassesAndCustomersCannotReceiveInternalOperations()
    {
        Assert.Equal(1, StaticAuthorityPolicy.Version);
        Assert.Equal(16, StaticAuthorityPolicy.All.Count);
        Assert.Equal(16, StaticAuthorityPolicy.All.Select(operation => operation.Key).Distinct(StringComparer.Ordinal).Count());
        foreach (var operation in StaticAuthorityPolicy.All)
        {
            Assert.True(new OperationKey(operation.Key).IsValid);
            Assert.Same(operation, StaticAuthorityPolicy.Find(operation.Key));
            Assert.NotEmpty(operation.ResourceKinds);
            Assert.NotEmpty(operation.Selectors);
            foreach (var role in Enum.GetValues<BusinessRole>())
            {
                var eligible = StaticAuthorityPolicy.IsEligible(role, operation.Key);
                Assert.Equal(operation.EligibleRoles.Contains(role), eligible);
                if (eligible) Assert.Equal(operation.AccountKind, BusinessRoles.AccountKindFor(role));
                if (BusinessRoles.AccountKindFor(role) == AccountKind.Customer && operation.Visibility == AuthorityVisibility.MegaInternal)
                    Assert.False(eligible);
            }
        }
    }

    [Theory]
    [InlineData("customer.inventory.read", AuthorityAccessMode.Current, AuthorityProjection.CurrentInventory, true)]
    [InlineData("customer.inventory.history.read", AuthorityAccessMode.Historical, AuthorityProjection.HistoricalInventorySnapshot, false)]
    [InlineData("personnel.inventory.read", AuthorityAccessMode.Current, AuthorityProjection.CurrentInventory, true)]
    [InlineData("personnel.inventory.history.read", AuthorityAccessMode.Historical, AuthorityProjection.HistoricalInventorySnapshot, true)]
    public void CurrentAndHistoryHaveSeparateOperationsAndProjectionContracts(string key, AuthorityAccessMode mode,
        AuthorityProjection projection, bool delegable)
    {
        var operation = Assert.IsType<AuthorityOperation>(StaticAuthorityPolicy.Find(key));
        Assert.Equal(mode, operation.AccessMode);
        Assert.Equal(projection, operation.Projection);
        Assert.Equal(delegable, operation.Delegable);
        Assert.Equal(AuthorityVisibility.SharedPhysical, operation.Visibility);
        Assert.Equal(mode == AuthorityAccessMode.Current ? 4 : 5, operation.ResourceKinds.Count);
        Assert.Equal(2, operation.Selectors.Count);
    }

    [Theory]
    [InlineData("customer.employee.permissions.manage", BusinessRole.CustomerTerminalManager)]
    [InlineData("personnel.authorization.manage", BusinessRole.MegaAdmin)]
    [InlineData("personnel.authorization.manage", BusinessRole.MegaTechnicalCoordinator)]
    public void ManagementRequiresItsOwnOperationAndCannotBeDelegated(string key, BusinessRole eligibleRole)
    {
        var operation = Assert.IsType<AuthorityOperation>(StaticAuthorityPolicy.Find(key));
        Assert.True(StaticAuthorityPolicy.IsEligible(eligibleRole, key));
        Assert.False(StaticAuthorityPolicy.IsEligible(BusinessRole.CustomerTerminalEmployee, key));
        Assert.False(StaticAuthorityPolicy.IsEligible(BusinessRole.MegaFieldTechnicalService, key));
        Assert.False(StaticAuthorityPolicy.IsEligible(BusinessRole.MegaItOt, key));
        Assert.False(operation.Delegable);
        Assert.Equal(AuthorityAccessMode.Current, operation.AccessMode);
        Assert.Equal(AuthorityProjection.AuthorizationControl, operation.Projection);
        Assert.Equal(AuthorityTargetBinding.TerminalControl, operation.TargetBinding);
        Assert.Equal(AuthoritySelectorKind.TerminalAll, Assert.Single(operation.Selectors));
        Assert.Equal(AuthorityResourceKind.Terminal, Assert.Single(operation.ResourceKinds));
    }

    [Theory]
    [InlineData("personnel.location.create", AuthorityResourceKind.Terminal, AuthorityAction.Create, AuthorityTargetBinding.ParentCreate)]
    [InlineData("personnel.location.rename", AuthorityResourceKind.Location, AuthorityAction.Rename, AuthorityTargetBinding.SingleRecord)]
    [InlineData("personnel.location.reparent", AuthorityResourceKind.Location, AuthorityAction.Reparent, AuthorityTargetBinding.SingleRecord)]
    [InlineData("personnel.position.create", AuthorityResourceKind.FunctionalPosition, AuthorityAction.Create, AuthorityTargetBinding.SingleRecord)]
    [InlineData("personnel.position.revise", AuthorityResourceKind.FunctionalPosition, AuthorityAction.Revise, AuthorityTargetBinding.SingleRecord)]
    [InlineData("personnel.asset.create-and-install", AuthorityResourceKind.Location, AuthorityAction.Create, AuthorityTargetBinding.ParentCreate)]
    [InlineData("personnel.installation.open", AuthorityResourceKind.PhysicalAsset, AuthorityAction.Open, AuthorityTargetBinding.SingleRecord)]
    [InlineData("personnel.installation.close", AuthorityResourceKind.AssetInstallation, AuthorityAction.Close, AuthorityTargetBinding.SingleRecord)]
    [InlineData("personnel.installation.move", AuthorityResourceKind.AssetInstallation, AuthorityAction.Move, AuthorityTargetBinding.SingleRecord)]
    [InlineData("personnel.installation.replace", AuthorityResourceKind.AssetInstallation, AuthorityAction.Replace, AuthorityTargetBinding.SingleRecord)]
    public void EachInventoryMutationHasAnExplicitCurrentOperation(string key, AuthorityResourceKind resource,
        AuthorityAction action, AuthorityTargetBinding binding)
    {
        var operation = Assert.IsType<AuthorityOperation>(StaticAuthorityPolicy.Find(key));
        Assert.Equal(AuthorityAccessMode.Current, operation.AccessMode);
        Assert.Equal(AuthorityVisibility.SharedPhysical, operation.Visibility);
        Assert.Equal(AuthorityProjection.InventoryMutation, operation.Projection);
        Assert.Equal(resource, Assert.Single(operation.ResourceKinds));
        Assert.Equal(action, operation.Action);
        Assert.Equal(binding, operation.TargetBinding);
        Assert.Equal(4, operation.EligibleRoles.Count);
    }

    [Theory]
    [InlineData(AccountKind.Customer)]
    [InlineData(AccountKind.MegaPersonnel)]
    public async Task EveryStaticPolicyEntryStillDeniesThroughProductionRegistration(AccountKind kind)
    {
        var services = new ServiceCollection();
        services.AddClosedOperationAuthorization();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var catalog = scope.ServiceProvider.GetRequiredService<IOperationCatalog>();
        var reader = scope.ServiceProvider.GetRequiredService<IAuthorizationEvidenceReader>();
        var authorizer = scope.ServiceProvider.GetRequiredService<IOperationAuthorizer>();
        var account = new AccountSecurityContext(Guid.NewGuid(), kind, true, true);
        Assert.Null(await reader.ReadAsync(account.UserId, Guid.NewGuid()));
        foreach (var operation in StaticAuthorityPolicy.All)
        {
            var key = new OperationKey(operation.Key);
            Assert.Null(await catalog.FindAsync(key));
            var result = await authorizer.AuthorizeAsync(new AuthorizationRequest(account, key, Guid.NewGuid()));
            Assert.False(result.IsAllowed);
            Assert.Equal(AuthorizationOutcome.Deny, result.Outcome);
            Assert.Equal(AuthorizationReason.UnknownOperation, result.Reason);
        }
    }

    [Fact]
    public void RoleTransitionsEnforceAdminManagerAndCoordinatorBoundariesWithoutEnablingBootstrap()
    {
        foreach (var issuer in Enum.GetValues<BusinessRole>())
            foreach (var target in Enum.GetValues<BusinessRole>())
            {
                var adminAssignment = issuer == BusinessRole.MegaAdmin && target != BusinessRole.MegaAdmin;
                var coordinatorAssignment = issuer == BusinessRole.MegaTechnicalCoordinator
                    && target is BusinessRole.MegaFieldTechnicalService or BusinessRole.MegaItOt;
                Assert.Equal(adminAssignment, StaticAuthorityPolicy.IsTerminalRoleTransitionAllowed(issuer, target,
                    TerminalGrantSourceKind.AdministrativeAssignment));
                Assert.Equal(coordinatorAssignment, StaticAuthorityPolicy.IsTerminalRoleTransitionAllowed(issuer, target,
                    TerminalGrantSourceKind.PersonnelDelegation));
                Assert.False(StaticAuthorityPolicy.IsTerminalRoleTransitionAllowed(issuer, target, TerminalGrantSourceKind.OperatorBootstrap));
                Assert.False(StaticAuthorityPolicy.IsTerminalRoleTransitionAllowed(issuer, target, (TerminalGrantSourceKind)99));
                foreach (var operation in StaticAuthorityPolicy.All)
                {
                    var targetEligible = operation.EligibleRoles.Contains(target);
                    Assert.Equal(adminAssignment && targetEligible, StaticAuthorityPolicy.IsPermissionRoleTransitionAllowed(
                        issuer, target, operation.Key, PermissionAssignmentKind.AdministrativeAssignment));
                    Assert.Equal(coordinatorAssignment && targetEligible && operation.EligibleRoles.Contains(issuer) && operation.Delegable,
                        StaticAuthorityPolicy.IsPermissionRoleTransitionAllowed(issuer, target, operation.Key, PermissionAssignmentKind.PersonnelDelegation));
                    Assert.Equal(issuer == BusinessRole.CustomerTerminalManager && target == BusinessRole.CustomerTerminalEmployee
                        && operation.Key == "customer.inventory.read", StaticAuthorityPolicy.IsPermissionRoleTransitionAllowed(
                            issuer, target, operation.Key, PermissionAssignmentKind.CustomerDelegation));
                    Assert.False(StaticAuthorityPolicy.IsPermissionRoleTransitionAllowed(issuer, target, operation.Key, PermissionAssignmentKind.OperatorBootstrap));
                    Assert.False(StaticAuthorityPolicy.IsPermissionRoleTransitionAllowed(issuer, target, operation.Key, (PermissionAssignmentKind)99));
                }
                Assert.False(StaticAuthorityPolicy.IsPermissionRoleTransitionAllowed(issuer, target, "*", PermissionAssignmentKind.AdministrativeAssignment));
                Assert.False(StaticAuthorityPolicy.IsTerminalRoleTransitionAllowed(issuer, (BusinessRole)99, TerminalGrantSourceKind.AdministrativeAssignment));
            }
    }

    [Fact]
    public void AuthorityRecordsExposeNoPublicAssignmentOrRevocationPath()
    {
        Type[] records = [typeof(OrganizationTerminalAssociation), typeof(AccountOrganizationMembership), typeof(AccountTerminalGrant), typeof(AccountPermissionGrant)];
        foreach (var record in records)
        {
            Assert.Empty(record.GetConstructors());
            Assert.All(record.GetProperties(), property => Assert.False(property.SetMethod?.IsPublic));
        }
    }
}
