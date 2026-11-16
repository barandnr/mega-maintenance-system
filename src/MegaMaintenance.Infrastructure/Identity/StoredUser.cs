using MegaMaintenance.Domain.Identity;
using Microsoft.AspNetCore.Identity;

namespace MegaMaintenance.Infrastructure.Identity;

public sealed class StoredUser : IdentityUser<Guid>
{
    public AccountKind AccountKind { get; private set; }
    public bool IsActive { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? DeactivatedAtUtc { get; private set; }

    internal static StoredUser Create(string userName, AccountKind kind, string? email) => new()
    {
        Id = Guid.NewGuid(),
        UserName = userName,
        AccountKind = kind,
        Email = email,
        CreatedAtUtc = UtcNowAtDatabasePrecision(),
        IsActive = false
    };

    internal void Deactivate()
    {
        IsActive = false;
        DeactivatedAtUtc ??= UtcNowAtDatabasePrecision();
    }

    private static DateTime UtcNowAtDatabasePrecision() => new(DateTime.UtcNow.Ticks / 10 * 10, DateTimeKind.Utc);
}
