using MegaMaintenance.Application.Identity;

namespace MegaMaintenance.UnitTests;

public sealed class SessionPolicyTests
{
    [Fact]
    public void IdleExpiryIsBoundedByAbsoluteExpiry()
    {
        var now = new DateTime(2026, 11, 16, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(now.AddMinutes(30), SessionPolicy.IdleExpiry(now, now.AddHours(8)));
        Assert.Equal(now.AddMinutes(5), SessionPolicy.IdleExpiry(now, now.AddMinutes(5)));
    }
}
