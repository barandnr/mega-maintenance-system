using System.Collections.Frozen;
using MegaMaintenance.Domain.Identity;

namespace MegaMaintenance.Domain.Authorization;

// Storage eligibility only. This is deliberately not the production IOperationCatalog.
public sealed record AuthorityOperation(
    string Key, AccountKind AccountKind, AuthorityAccessMode AccessMode, AuthorityVisibility Visibility,
    AuthorityProjection Projection, AuthorityTargetBinding TargetBinding, AuthorityAction Action,
    IReadOnlySet<AuthorityResourceKind> ResourceKinds, IReadOnlySet<BusinessRole> EligibleRoles,
    IReadOnlySet<AuthoritySelectorKind> Selectors, bool Delegable);

public static class StaticAuthorityPolicy
{
    public const int Version = 1;
    private static readonly FrozenSet<BusinessRole> CustomerRoles =
        new[] { BusinessRole.CustomerTerminalManager, BusinessRole.CustomerTerminalEmployee }.ToFrozenSet();
    private static readonly FrozenSet<BusinessRole> PersonnelRoles =
        new[] { BusinessRole.MegaAdmin, BusinessRole.MegaTechnicalCoordinator, BusinessRole.MegaFieldTechnicalService, BusinessRole.MegaItOt }.ToFrozenSet();
    private static readonly FrozenSet<AuthorityResourceKind> InventoryResources = Enum.GetValues<AuthorityResourceKind>().ToFrozenSet();
    private static readonly FrozenSet<AuthorityResourceKind> CurrentInventoryResources = new[]
    {
        AuthorityResourceKind.Terminal, AuthorityResourceKind.Location, AuthorityResourceKind.FunctionalPosition, AuthorityResourceKind.PhysicalAsset
    }.ToFrozenSet();
    private static readonly FrozenSet<AuthoritySelectorKind> DataSelectors = Enum.GetValues<AuthoritySelectorKind>().ToFrozenSet();
    private static readonly FrozenDictionary<string, AuthorityOperation> Operations = CreateOperations();

    public static IReadOnlyCollection<AuthorityOperation> All => Operations.Values;
    public static AuthorityOperation? Find(string? key) => key is not null && Operations.TryGetValue(key, out var operation) ? operation : null;

    public static bool IsEligible(BusinessRole role, string? key) => Find(key)?.EligibleRoles.Contains(role) == true;

    // A role transition is only an upper bound. Live source, account, selector, scope and audit proof are separate requirements.
    public static bool IsTerminalRoleTransitionAllowed(BusinessRole issuer, BusinessRole target, TerminalGrantSourceKind source) =>
        source switch
        {
            TerminalGrantSourceKind.AdministrativeAssignment => issuer == BusinessRole.MegaAdmin
                && target is BusinessRole.CustomerTerminalManager or BusinessRole.CustomerTerminalEmployee
                    or BusinessRole.MegaTechnicalCoordinator or BusinessRole.MegaFieldTechnicalService or BusinessRole.MegaItOt,
            TerminalGrantSourceKind.PersonnelDelegation => issuer == BusinessRole.MegaTechnicalCoordinator
                && target is BusinessRole.MegaFieldTechnicalService or BusinessRole.MegaItOt,
            _ => false // Operator bootstrap has no runtime assignment path.
        };

    public static bool IsPermissionRoleTransitionAllowed(BusinessRole issuer, BusinessRole target, string? key,
        PermissionAssignmentKind assignment)
    {
        if (!IsEligible(target, key)) return false;
        return assignment switch
        {
            PermissionAssignmentKind.AdministrativeAssignment => IsTerminalRoleTransitionAllowed(issuer, target,
                TerminalGrantSourceKind.AdministrativeAssignment),
            PermissionAssignmentKind.CustomerDelegation => issuer == BusinessRole.CustomerTerminalManager
                && target == BusinessRole.CustomerTerminalEmployee && key == "customer.inventory.read",
            PermissionAssignmentKind.PersonnelDelegation => IsTerminalRoleTransitionAllowed(issuer, target,
                TerminalGrantSourceKind.PersonnelDelegation) && IsEligible(issuer, key) && Find(key)!.Delegable,
            _ => false
        };
    }

    private static FrozenDictionary<string, AuthorityOperation> CreateOperations()
    {
        List<AuthorityOperation> entries =
        [
            Read("customer.inventory.read", AccountKind.Customer, AuthorityAccessMode.Current, true),
            Read("customer.inventory.history.read", AccountKind.Customer, AuthorityAccessMode.Historical, false),
            Read("personnel.inventory.read", AccountKind.MegaPersonnel, AuthorityAccessMode.Current, true),
            Read("personnel.inventory.history.read", AccountKind.MegaPersonnel, AuthorityAccessMode.Historical, true),
            Manage("customer.employee.permissions.manage", AccountKind.Customer, [BusinessRole.CustomerTerminalManager]),
            Manage("personnel.authorization.manage", AccountKind.MegaPersonnel, [BusinessRole.MegaAdmin, BusinessRole.MegaTechnicalCoordinator]),
            Mutation("personnel.location.create", AuthorityResourceKind.Terminal, AuthorityAction.Create, AuthorityTargetBinding.ParentCreate),
            Mutation("personnel.location.rename", AuthorityResourceKind.Location, AuthorityAction.Rename),
            Mutation("personnel.location.reparent", AuthorityResourceKind.Location, AuthorityAction.Reparent),
            Mutation("personnel.position.create", AuthorityResourceKind.FunctionalPosition, AuthorityAction.Create),
            Mutation("personnel.position.revise", AuthorityResourceKind.FunctionalPosition, AuthorityAction.Revise),
            Mutation("personnel.asset.create-and-install", AuthorityResourceKind.Location, AuthorityAction.Create, AuthorityTargetBinding.ParentCreate),
            Mutation("personnel.installation.open", AuthorityResourceKind.PhysicalAsset, AuthorityAction.Open),
            Mutation("personnel.installation.close", AuthorityResourceKind.AssetInstallation, AuthorityAction.Close),
            Mutation("personnel.installation.move", AuthorityResourceKind.AssetInstallation, AuthorityAction.Move),
            Mutation("personnel.installation.replace", AuthorityResourceKind.AssetInstallation, AuthorityAction.Replace)
        ];
        return entries.ToFrozenDictionary(entry => entry.Key, StringComparer.Ordinal);
    }

    private static AuthorityOperation Read(string key, AccountKind kind, AuthorityAccessMode mode, bool delegable) =>
        new(key, kind, mode, AuthorityVisibility.SharedPhysical,
            mode == AuthorityAccessMode.Current ? AuthorityProjection.CurrentInventory : AuthorityProjection.HistoricalInventorySnapshot,
            AuthorityTargetBinding.SingleRecord, mode == AuthorityAccessMode.Current ? AuthorityAction.Read : AuthorityAction.ReadHistory,
            mode == AuthorityAccessMode.Current ? CurrentInventoryResources : InventoryResources,
            kind == AccountKind.Customer ? CustomerRoles : PersonnelRoles, DataSelectors, delegable);

    private static AuthorityOperation Manage(string key, AccountKind kind, BusinessRole[] roles) =>
        new(key, kind, AuthorityAccessMode.Current,
            kind == AccountKind.Customer ? AuthorityVisibility.OrganizationPrivate : AuthorityVisibility.MegaInternal,
            AuthorityProjection.AuthorizationControl, AuthorityTargetBinding.TerminalControl, AuthorityAction.Manage,
            new[] { AuthorityResourceKind.Terminal }.ToFrozenSet(), roles.ToFrozenSet(),
            new[] { AuthoritySelectorKind.TerminalAll }.ToFrozenSet(), false);

    private static AuthorityOperation Mutation(string key, AuthorityResourceKind resource, AuthorityAction action,
        AuthorityTargetBinding binding = AuthorityTargetBinding.SingleRecord) =>
        new(key, AccountKind.MegaPersonnel, AuthorityAccessMode.Current, AuthorityVisibility.SharedPhysical,
            AuthorityProjection.InventoryMutation, binding, action, new[] { resource }.ToFrozenSet(), PersonnelRoles, DataSelectors, true);
}
