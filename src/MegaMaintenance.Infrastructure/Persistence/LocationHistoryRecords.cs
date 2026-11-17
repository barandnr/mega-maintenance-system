namespace MegaMaintenance.Infrastructure.Persistence;

// DB-owned records. There are deliberately no application construction or mutation methods.
public sealed class TerminalLocationHistoryHead
{
    public Guid TerminalId { get; private set; }
    public long LastTreeVersion { get; private set; }
    public Guid RecordingGenerationId { get; private set; }
    private TerminalLocationHistoryHead() { }
}

public sealed class LocationChangeSet
{
    public Guid TerminalId { get; private set; }
    public long TreeVersion { get; private set; }
    public Guid RecordingGenerationId { get; private set; }
    public ulong DatabaseTransactionId { get; private set; }
    public DateTime FirstRecordedAtUtc { get; private set; }
    public short OriginKind { get; private set; }
    private LocationChangeSet() { }
}

public sealed class LocationRevision
{
    public Guid TerminalId { get; private set; }
    public Guid LocationId { get; private set; }
    public long RevisionNumber { get; private set; }
    public long? PreviousRevisionNumber { get; private set; }
    public long TreeVersion { get; private set; }
    public long CaptureOrdinal { get; private set; }
    public string DisplayName { get; private set; } = string.Empty;
    public Guid? ParentId { get; private set; }
    public DateTime RecordedAtUtc { get; private set; }
    public short ChangeKind { get; private set; }
    public Guid? ActorUserId { get; private set; }
    public DateTime? EffectiveAtUtc { get; private set; }
    private LocationRevision() { }
}
