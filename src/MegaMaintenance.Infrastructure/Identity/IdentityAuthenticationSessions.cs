using MegaMaintenance.Application.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MegaMaintenance.Infrastructure.Identity;

internal sealed class IdentityAuthenticationSessions(IdentityStorageContext context, UserManager<StoredUser> users,
    TimeProvider time, UnknownAccountPassword unknownPassword) : IAuthenticationSessions
{
    public async Task<SessionGrant?> LoginAsync(string userName, string password, CancellationToken cancellationToken = default)
    {
        var normalized = users.NormalizeName(userName);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        // All session operations lock the account row first. PostgreSQL serializes them across instances.
        var user = await context.Users.FromSqlInterpolated(
            $"SELECT * FROM \"AspNetUsers\" WHERE \"NormalizedUserName\" = {normalized} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            unknownPassword.Verify(password);
            return null;
        }
        await context.Entry(user).ReloadAsync(cancellationToken);
        var now = time.GetUtcNow().UtcDateTime;
        if (!user.IsActive || user.TwoFactorEnabled || user.LockoutEnd > now)
        {
            unknownPassword.Verify(password);
            return null;
        }
        // Includes legacy A1 accounts whose LockoutEnabled may be false.
        if (!user.LockoutEnabled && !(await users.SetLockoutEnabledAsync(user, true)).Succeeded)
            throw new InvalidOperationException("Authentication unavailable.");
        if (!await users.CheckPasswordAsync(user, password))
        {
            if (!(await users.AccessFailedAsync(user)).Succeeded)
                throw new InvalidOperationException("Authentication unavailable.");
            if (user.AccessFailedCount == 0 && !(await users.SetLockoutEndDateAsync(user, now + SessionPolicy.LockoutDuration)).Succeeded)
                throw new InvalidOperationException("Authentication unavailable.");
            await transaction.CommitAsync(cancellationToken);
            return null;
        }
        if (!(await users.ResetAccessFailedCountAsync(user)).Succeeded)
            throw new InvalidOperationException("Authentication unavailable.");
        // Re-read immediately before issuance; no deactivation/stamp/MFA update can pass the row lock.
        await context.Entry(user).ReloadAsync(cancellationToken);
        now = time.GetUtcNow().UtcDateTime;
        if (!user.IsActive || user.TwoFactorEnabled || user.LockoutEnd > now || string.IsNullOrEmpty(user.SecurityStamp))
            return null;
        var session = new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            CreatedAtUtc = now,
            LastActivityAtUtc = now,
            IdleExpiresAtUtc = now + SessionPolicy.IdleTimeout,
            AbsoluteExpiresAtUtc = now + SessionPolicy.AbsoluteTimeout,
            SecurityStampAtIssue = user.SecurityStamp
        };
        context.UserSessions.Add(session);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new SessionGrant(session.Id, new SessionUser(user.Id, user.UserName!), session.AbsoluteExpiresAtUtc);
    }

    public async Task<SessionUser?> ValidateAsync(Guid userId, Guid sessionId, bool userActivity,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var user = await LockAccountAsync(userId, cancellationToken);
        if (user is null) return null;
        var session = await context.UserSessions.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == sessionId && x.UserId == userId, cancellationToken);
        var now = time.GetUtcNow().UtcDateTime;
        if (session is null || session.RevokedAtUtc is not null || session.IdleExpiresAtUtc <= now
            || session.AbsoluteExpiresAtUtc <= now || !user.IsActive || user.TwoFactorEnabled
            || string.IsNullOrEmpty(user.SecurityStamp) || session.SecurityStampAtIssue != user.SecurityStamp)
            return null;
        if (userActivity)
        {
            // Conditional update plus concurrency stamp: a stale refresh can never clear revocation or extend expiry.
            var activity = now > session.LastActivityAtUtc ? now : session.LastActivityAtUtc;
            var expiry = SessionPolicy.IdleExpiry(activity, session.AbsoluteExpiresAtUtc);
            var stamp = Guid.NewGuid().ToString("N");
            var changed = await context.UserSessions.Where(x => x.Id == sessionId && x.UserId == userId
                && x.ConcurrencyStamp == session.ConcurrencyStamp && x.RevokedAtUtc == null
                && x.IdleExpiresAtUtc > now && x.AbsoluteExpiresAtUtc > now)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.LastActivityAtUtc, activity)
                    .SetProperty(x => x.IdleExpiresAtUtc, expiry).SetProperty(x => x.ConcurrencyStamp, stamp), cancellationToken);
            if (changed != 1) return null;
        }
        await transaction.CommitAsync(cancellationToken);
        return new SessionUser(user.Id, user.UserName!);
    }

    public async Task RevokeAsync(Guid userId, Guid sessionId, bool allSessions, CancellationToken cancellationToken = default)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (await LockAccountAsync(userId, cancellationToken) is not null)
            await RevokeRowsAsync(context, userId, allSessions ? null : sessionId,
                time.GetUtcNow().UtcDateTime, allSessions ? "LogoutAll" : "Logout", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<StoredUser?> LockAccountAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await context.Users.FromSqlInterpolated(
            $"SELECT * FROM \"AspNetUsers\" WHERE \"Id\" = {userId} FOR UPDATE").SingleOrDefaultAsync(cancellationToken);
        if (user is not null) await context.Entry(user).ReloadAsync(cancellationToken);
        return user;
    }

    internal static Task<int> RevokeRowsAsync(IdentityStorageContext context, Guid userId, Guid? sessionId,
        DateTime now, string reason, CancellationToken cancellationToken) =>
        context.UserSessions.Where(x => x.UserId == userId && (sessionId == null || x.Id == sessionId) && x.RevokedAtUtc == null)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.RevokedAtUtc, now)
                .SetProperty(x => x.RevocationReason, reason).SetProperty(x => x.ConcurrencyStamp, Guid.NewGuid().ToString()), cancellationToken);
}

// A real Identity hash on unknown/ineligible accounts reduces the obvious missing-account timing distinction.
internal sealed class UnknownAccountPassword
{
    private readonly PasswordHasher<StoredUser> _hasher = new();
    private readonly StoredUser _dummy = new();
    private readonly string _hash;
    public UnknownAccountPassword() => _hash = _hasher.HashPassword(_dummy, Guid.NewGuid().ToString("N"));
    public void Verify(string password) => _hasher.VerifyHashedPassword(_dummy, _hash, password);
}
