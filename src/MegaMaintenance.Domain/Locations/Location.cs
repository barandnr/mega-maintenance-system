namespace MegaMaintenance.Domain.Locations;

public sealed class Location
{
    public Guid Id { get; private set; }
    public Guid TerminalId { get; private set; }
    public Guid? ParentId { get; private set; }
    public string DisplayName { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    private Location(Guid id, Guid terminalId, Guid? parentId, string displayName, DateTime createdAtUtc)
    {
        Id = id;
        TerminalId = terminalId;
        ParentId = parentId;
        DisplayName = displayName;
        CreatedAtUtc = createdAtUtc;
    }

    // Server-only construction. Parent existence, terminal membership and cycles require DB proof.
    public static Location Create(Guid id, Guid terminalId, Guid? parentId, string displayName, TimeProvider time)
    {
        if (id == Guid.Empty) throw new ArgumentException("A location identity is required.", nameof(id));
        if (terminalId == Guid.Empty) throw new ArgumentException("A terminal identity is required.", nameof(terminalId));
        if (parentId == Guid.Empty || parentId == id) throw new ArgumentException("Invalid parent identity.", nameof(parentId));
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentNullException.ThrowIfNull(time);
        var now = time.GetUtcNow().UtcDateTime;
        return new Location(id, terminalId, parentId, displayName, new DateTime(now.Ticks / 10 * 10, DateTimeKind.Utc));
    }
}
