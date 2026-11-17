namespace MegaMaintenance.Domain.Positions;

public sealed class FunctionalPosition
{
    private readonly List<FunctionalPositionRevision> _revisions = [];
    public Guid Id { get; private set; }
    public Guid TerminalId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public IReadOnlyCollection<FunctionalPositionRevision> Revisions => _revisions.AsReadOnly();

    private FunctionalPosition(Guid id, Guid terminalId, DateTime createdAtUtc)
    {
        Id = id;
        TerminalId = terminalId;
        CreatedAtUtc = createdAtUtc;
    }

    public static FunctionalPosition Create(Guid id, Guid terminalId, string displayName, string? tagNumber, TimeProvider time)
    {
        if (id == Guid.Empty) throw new ArgumentException("A position identity is required.", nameof(id));
        if (terminalId == Guid.Empty) throw new ArgumentException("A terminal identity is required.", nameof(terminalId));
        ArgumentNullException.ThrowIfNull(time);
        var now = time.GetUtcNow().UtcDateTime;
        var position = new FunctionalPosition(id, terminalId, new DateTime(now.Ticks / 10 * 10, DateTimeKind.Utc));
        position._revisions.Add(FunctionalPositionRevision.Initial(terminalId, id, displayName, tagNumber));
        return position;
    }
}
