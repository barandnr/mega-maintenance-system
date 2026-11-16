namespace MegaMaintenance.Application.Identity;

// Internal use cases. Session identifiers never form part of the public HTTP summary.
public interface IAuthenticationSessions
{
    Task<SessionGrant?> LoginAsync(string userName, string password, CancellationToken cancellationToken = default);
    Task<SessionUser?> ValidateAsync(Guid userId, Guid sessionId, bool userActivity,
        CancellationToken cancellationToken = default);
    Task RevokeAsync(Guid userId, Guid sessionId, bool allSessions, CancellationToken cancellationToken = default);
}

public sealed record SessionUser(Guid Id, string UserName);
public sealed record SessionGrant(Guid SessionId, SessionUser User, DateTime AbsoluteExpiresAtUtc);

public static class SessionPolicy
{
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan AbsoluteTimeout = TimeSpan.FromHours(8);
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);
    public const int FailedAttemptLimit = 5;

    public static DateTime IdleExpiry(DateTime now, DateTime absoluteExpiry) =>
        now + IdleTimeout < absoluteExpiry ? now + IdleTimeout : absoluteExpiry;
}
