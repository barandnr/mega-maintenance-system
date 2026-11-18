namespace MegaMaintenance.Domain.Assets;

// Materialized from the controlled PostgreSQL commands. Recording times describe database actions.
public sealed class AssetInstallation
{
    public Guid Id { get; private set; }
    public Guid AssetId { get; private set; }
    public Guid TerminalId { get; private set; }
    public Guid LocationId { get; private set; }
    public Guid? FunctionalPositionId { get; private set; }
    public long? PositionRevisionNumber { get; private set; }
    public long OpenedTreeVersion { get; private set; }
    public long InstallationNumber { get; private set; }
    public DateTime OpenedRecordedAtUtc { get; private set; }
    public DateTime? ClosedRecordedAtUtc { get; private set; }
    public DateTime? InstalledEffectiveAtUtc { get; private set; }
    public DateTime? RemovedEffectiveAtUtc { get; private set; }

    private AssetInstallation() { }
}
