namespace MegaMaintenance.Domain.Terminals;

public sealed class Terminal
{
    public Guid Id { get; private set; }
    public string DisplayName { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    private Terminal(Guid id, string displayName, DateTime createdAtUtc)
    {
        Id = id;
        DisplayName = displayName;
        CreatedAtUtc = createdAtUtc;
    }

    // A physical terminal identity does not identify an organization or confer access.
    public static Terminal Create(Guid id, string displayName, TimeProvider time)
    {
        if (id == Guid.Empty) throw new ArgumentException("A terminal identity is required.", nameof(id));
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentNullException.ThrowIfNull(time);
        var now = time.GetUtcNow().UtcDateTime;
        return new Terminal(id, displayName, new DateTime(now.Ticks / 10 * 10, DateTimeKind.Utc));
    }
}
