namespace MegaMaintenance.Domain.Organizations;

public sealed class Organization
{
    public Guid Id { get; private set; }
    public string DisplayName { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    private Organization(Guid id, string displayName, DateTime createdAtUtc)
    {
        Id = id;
        DisplayName = displayName;
        CreatedAtUtc = createdAtUtc;
    }

    // In-process server creation, not an HTTP input contract. Time is supplied by the server.
    public static Organization Create(Guid id, string displayName, TimeProvider time)
    {
        if (id == Guid.Empty) throw new ArgumentException("An organization identity is required.", nameof(id));
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentNullException.ThrowIfNull(time);
        var now = time.GetUtcNow().UtcDateTime;
        return new Organization(id, displayName, new DateTime(now.Ticks / 10 * 10, DateTimeKind.Utc));
    }
}
