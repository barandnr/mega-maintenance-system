using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Domain.Identity;

namespace MegaMaintenance.Application.Authorization.Proof;

internal enum InventoryProofOperationCode : ushort
{
    CustomerCurrent = 1,
    CustomerHistorical = 2,
    PersonnelCurrent = 3,
    PersonnelHistorical = 4
}

internal enum InventoryProofProjection : ushort { Current = 1, Historical = 2 }

// Describes static eligibility metadata for the v1 wire format.
internal sealed class InventoryProofOperation
{
    private static readonly InventoryProofOperation CustomerCurrent = new(InventoryProofOperationCode.CustomerCurrent, "customer.inventory.read");
    private static readonly InventoryProofOperation CustomerHistorical = new(InventoryProofOperationCode.CustomerHistorical, "customer.inventory.history.read");
    private static readonly InventoryProofOperation PersonnelCurrent = new(InventoryProofOperationCode.PersonnelCurrent, "personnel.inventory.read");
    private static readonly InventoryProofOperation PersonnelHistorical = new(InventoryProofOperationCode.PersonnelHistorical, "personnel.inventory.history.read");

    private InventoryProofOperation(InventoryProofOperationCode code, string key)
    {
        var policy = StaticAuthorityPolicy.Find(key) ?? throw new InvalidOperationException("The inventory proof operation has no static policy.");
        Code = code;
        Key = policy.Key;
        PolicyVersion = StaticAuthorityPolicy.Version;
        AccountKind = policy.AccountKind;
        AccessMode = policy.AccessMode;
        Projection = policy.Projection switch
        {
            AuthorityProjection.CurrentInventory => InventoryProofProjection.Current,
            AuthorityProjection.HistoricalInventorySnapshot => InventoryProofProjection.Historical,
            _ => throw new InvalidOperationException("The inventory proof projection conflicts with the static policy.")
        };
    }

    internal InventoryProofOperationCode Code { get; }
    internal string Key { get; }
    internal uint PolicyVersion { get; }
    internal InventoryProofProjection Projection { get; }
    internal AuthorityAccessMode AccessMode { get; }
    internal AccountKind AccountKind { get; }

    internal static InventoryProofOperation Read(InventoryProofOperationCode code) => code switch
    {
        InventoryProofOperationCode.CustomerCurrent => CustomerCurrent,
        InventoryProofOperationCode.CustomerHistorical => CustomerHistorical,
        InventoryProofOperationCode.PersonnelCurrent => PersonnelCurrent,
        InventoryProofOperationCode.PersonnelHistorical => PersonnelHistorical,
        _ => throw new FormatException("Unsupported inventory proof operation.")
    };

    internal static bool Supports(InventoryReadKind kind) => kind is InventoryReadKind.List or InventoryReadKind.Count;
}

internal readonly record struct InventoryProofScope(Guid TerminalId, Guid? OrganizationId = null, Guid? AssociationId = null)
{
    internal void Validate(InventoryProofOperation operation)
    {
        var validScope = operation.AccountKind switch
        {
            AccountKind.Customer => Present(OrganizationId) && Present(AssociationId),
            AccountKind.MegaPersonnel => OrganizationId is null && AssociationId is null,
            _ => false
        };
        if (TerminalId == Guid.Empty || !validScope)
            throw new FormatException("Invalid inventory proof scope.");
    }

    private static bool Present(Guid? id) => id.HasValue && id.Value != Guid.Empty;
}
