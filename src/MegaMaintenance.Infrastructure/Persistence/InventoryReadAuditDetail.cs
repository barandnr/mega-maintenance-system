namespace MegaMaintenance.Infrastructure.Persistence;

// DB-owned evidence, materialized by EF for inspection only.
public sealed class InventoryReadAuditDetail
{
    private byte[] _bindingDigest = [];

    private InventoryReadAuditDetail() { }

    public Guid AuditEventId { get; private set; }
    public Guid ActorValidationEventId { get; private set; }
    public Guid ActorAccountId { get; private set; }
    public ulong DatabaseTransactionId { get; private set; }
    public Guid CorrelationId { get; private set; }
    public short OperationCode { get; private set; }
    public int PolicyVersion { get; private set; }
    public short ProjectionCode { get; private set; }
    public short AccessMode { get; private set; }
    public short ReadKind { get; private set; }
    public Guid ScopeTerminalId { get; private set; }
    public Guid? ScopeOrganizationId { get; private set; }
    public Guid? ScopeAssociationId { get; private set; }
    public DateTime? AsOfUtc { get; private set; }
    public short TargetKind { get; private set; }
    public Guid? TargetResourceId { get; private set; }
    public long ResultCount { get; private set; }
    public DateTime ObservedAtUtc { get; private set; }
    public byte[] BindingDigest => (byte[])_bindingDigest.Clone();
}
