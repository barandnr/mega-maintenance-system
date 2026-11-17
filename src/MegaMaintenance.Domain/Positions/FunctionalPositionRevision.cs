namespace MegaMaintenance.Domain.Positions;

public sealed class FunctionalPositionRevision
{
    public Guid TerminalId { get; private set; }
    public Guid PositionId { get; private set; }
    public long RevisionNumber { get; private set; }
    public long? PreviousRevisionNumber { get; private set; }
    public string DisplayName { get; private set; }
    public string? TagNumber { get; private set; }
    // Assigned by PostgreSQL on INSERT, not a claimed physical event or commit time.
    public DateTime RecordedAtUtc { get; private set; }

    private FunctionalPositionRevision(Guid terminalId, Guid positionId, long revisionNumber,
        long? previousRevisionNumber, string displayName, string? tagNumber)
    {
        if (terminalId == Guid.Empty) throw new ArgumentException("A terminal identity is required.", nameof(terminalId));
        if (positionId == Guid.Empty) throw new ArgumentException("A position identity is required.", nameof(positionId));
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        if (tagNumber is not null) ArgumentException.ThrowIfNullOrWhiteSpace(tagNumber);
        TerminalId = terminalId;
        PositionId = positionId;
        RevisionNumber = revisionNumber;
        PreviousRevisionNumber = previousRevisionNumber;
        DisplayName = displayName;
        TagNumber = tagNumber;
    }

    internal static FunctionalPositionRevision Initial(Guid terminalId, Guid positionId, string displayName, string? tagNumber) =>
        new(terminalId, positionId, 1, null, displayName, tagNumber);

    // A proposal only: current predecessor, terminal membership and concurrency require DB proof.
    public static FunctionalPositionRevision Next(Guid terminalId, Guid positionId, long previousRevisionNumber,
        string displayName, string? tagNumber)
    {
        if (previousRevisionNumber <= 0 || previousRevisionNumber == long.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(previousRevisionNumber));
        return new(terminalId, positionId, previousRevisionNumber + 1, previousRevisionNumber, displayName, tagNumber);
    }
}
