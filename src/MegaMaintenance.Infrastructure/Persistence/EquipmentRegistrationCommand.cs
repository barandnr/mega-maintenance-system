namespace MegaMaintenance.Infrastructure.Persistence;

internal sealed class EquipmentRegistrationCommand
{
    public Guid CommandId { get; private set; }
    public Guid AccountId { get; private set; }
    public short KeyContractVersion { get; private set; }
    public byte[] KeyDigest { get; private set; } = [];
    public string OperationIdentifier { get; private set; } = null!;
    public Guid TerminalId { get; private set; }
    public Guid LocationId { get; private set; }
    public short CanonicalPayloadVersion { get; private set; }
    public byte[] CanonicalPayloadDigest { get; private set; } = [];
    public Guid OriginalSessionId { get; private set; }
    public ulong DatabaseTransactionId { get; private set; }
    public Guid CorrelationId { get; private set; }
    public Guid ActorAuditId { get; private set; }
    public Guid? AssetId { get; private set; }
    public Guid? InstallationId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }
}
