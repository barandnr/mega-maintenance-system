namespace MegaMaintenance.Domain.Assets;

public sealed class PhysicalAsset
{
    public Guid Id { get; private set; }
    public string DisplayName { get; private set; }
    public string? Manufacturer { get; private set; }
    public string? Model { get; private set; }
    public string? SerialNumber { get; private set; }
    public SerialNumberPresence SerialNumberPresence { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    private PhysicalAsset(Guid id, string displayName, string? manufacturer, string? model,
        string? serialNumber, SerialNumberPresence serialNumberPresence, DateTime createdAtUtc)
    {
        Id = id;
        DisplayName = displayName;
        Manufacturer = manufacturer;
        Model = model;
        SerialNumber = serialNumber;
        SerialNumberPresence = serialNumberPresence;
        CreatedAtUtc = createdAtUtc;
    }

    // Server-only registration time; this is not manufacture, purchase or installation time.
    public static PhysicalAsset Create(Guid id, string displayName, string? manufacturer, string? model,
        string? serialNumber, SerialNumberPresence serialNumberPresence, TimeProvider time)
    {
        if (id == Guid.Empty) throw new ArgumentException("An asset identity is required.", nameof(id));
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        if (manufacturer is not null) ArgumentException.ThrowIfNullOrWhiteSpace(manufacturer);
        if (model is not null) ArgumentException.ThrowIfNullOrWhiteSpace(model);
        if (!Enum.IsDefined(serialNumberPresence)) throw new ArgumentOutOfRangeException(nameof(serialNumberPresence));
        if (serialNumberPresence == SerialNumberPresence.Provided)
            ArgumentException.ThrowIfNullOrWhiteSpace(serialNumber);
        else if (serialNumber is not null)
            throw new ArgumentException("Unknown or absent serial numbers must be null.", nameof(serialNumber));
        ArgumentNullException.ThrowIfNull(time);
        var now = time.GetUtcNow().UtcDateTime;
        return new PhysicalAsset(id, displayName, manufacturer, model, serialNumber, serialNumberPresence,
            new DateTime(now.Ticks / 10 * 10, DateTimeKind.Utc));
    }
}
