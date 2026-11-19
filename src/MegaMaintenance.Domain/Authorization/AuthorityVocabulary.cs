using MegaMaintenance.Domain.Identity;

namespace MegaMaintenance.Domain.Authorization;

public enum BusinessRole
{
    CustomerTerminalManager = 1,
    CustomerTerminalEmployee = 2,
    MegaAdmin = 3,
    MegaTechnicalCoordinator = 4,
    MegaFieldTechnicalService = 5,
    MegaItOt = 6
}

public enum AuthorityScopeKind { Terminal = 1, OrganizationTerminal = 2 }
public enum AuthorityAccessMode { Current = 1, Historical = 2 }
public enum TerminalGrantSourceKind { OperatorBootstrap = 1, AdministrativeAssignment = 2, PersonnelDelegation = 3 }
public enum PermissionAssignmentKind { OperatorBootstrap = 1, AdministrativeAssignment = 2, CustomerDelegation = 3, PersonnelDelegation = 4 }
public enum AuthoritySelectorKind { TerminalAll = 1, SingleRecord = 2 }
public enum AuthorityResourceKind { Terminal = 1, Location = 2, FunctionalPosition = 3, PhysicalAsset = 4, AssetInstallation = 5 }
public enum AuthorityVisibility { SharedPhysical = 1, OrganizationPrivate = 2, MegaInternal = 3 }
public enum AuthorityProjection { CurrentInventory = 1, HistoricalInventorySnapshot = 2, AuthorizationControl = 3, InventoryMutation = 4 }
public enum AuthorityTargetBinding { SingleRecord = 1, ParentCreate = 2, TerminalControl = 3 }
public enum AuthorityAction { Read = 1, ReadHistory = 2, Manage = 3, Create = 4, Rename = 5, Reparent = 6, Revise = 7, Open = 8, Close = 9, Move = 10, Replace = 11 }

public static class BusinessRoles
{
    public static AccountKind? AccountKindFor(BusinessRole role) => role switch
    {
        BusinessRole.CustomerTerminalManager or BusinessRole.CustomerTerminalEmployee => AccountKind.Customer,
        BusinessRole.MegaAdmin or BusinessRole.MegaTechnicalCoordinator or BusinessRole.MegaFieldTechnicalService
            or BusinessRole.MegaItOt => AccountKind.MegaPersonnel,
        _ => null
    };

    public static string? CodeFor(BusinessRole role) => role switch
    {
        BusinessRole.CustomerTerminalManager => "Customer.TerminalManager",
        BusinessRole.CustomerTerminalEmployee => "Customer.TerminalEmployee",
        BusinessRole.MegaAdmin => "Mega.Admin",
        BusinessRole.MegaTechnicalCoordinator => "Mega.TechnicalCoordinator",
        BusinessRole.MegaFieldTechnicalService => "Mega.FieldTechnicalService",
        BusinessRole.MegaItOt => "Mega.ItOt",
        _ => null
    };
}
