using MegaMaintenance.Application.Identity;
using MegaMaintenance.Domain.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MegaMaintenance.Infrastructure.Identity;

internal sealed class IdentityAccountStorage(UserManager<StoredUser> users, IdentityStorageContext context, TimeProvider time) : IAccountStorage
{
    public async Task<AccountCreationResult> CreateAsync(string userName, string password, AccountKind kind,
        string? email = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!AccountKinds.IsValid(kind) || string.IsNullOrWhiteSpace(userName))
            return AccountCreationResult.Rejected(AccountStorageError.InvalidAccount);
        if (string.IsNullOrEmpty(password))
            return AccountCreationResult.Rejected(AccountStorageError.InvalidPassword);
        var user = StoredUser.Create(userName, kind, email);
        try
        {
            var result = await users.CreateAsync(user, password);
            if (result.Succeeded) return AccountCreationResult.Created(Summarize(user));
            var error = result.Errors.Any(x => x.Code == nameof(IdentityErrorDescriber.DuplicateUserName))
                ? AccountStorageError.DuplicateUserName
                : result.Errors.Any(x => x.Code.StartsWith("Password", StringComparison.Ordinal))
                    ? AccountStorageError.InvalidPassword : AccountStorageError.InvalidAccount;
            return AccountCreationResult.Rejected(error);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "UserNameIndex" })
        {
            context.Entry(user).State = EntityState.Detached;
            return AccountCreationResult.Rejected(AccountStorageError.DuplicateUserName);
        }
    }

    public async Task<AccountSummary?> FindAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var user = await context.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        return user is null ? null : Summarize(user);
    }

    public async Task<AccountStorageError> DeactivateAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var user = await context.Users.FromSqlInterpolated(
            $"SELECT * FROM \"AspNetUsers\" WHERE \"Id\" = {id} FOR UPDATE").SingleOrDefaultAsync(cancellationToken);
        if (user is null) return AccountStorageError.NotFound;
        user.Deactivate();
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        var result = await users.UpdateAsync(user);
        if (!result.Succeeded) return AccountStorageError.Conflict;
        await IdentityAuthenticationSessions.RevokeRowsAsync(context, id, null,
            time.GetUtcNow().UtcDateTime, "Deactivated", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return AccountStorageError.None;
    }

    public async Task<bool> VerifyPasswordAsync(Guid id, string password, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await context.Users.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        // Hash verification only: no active-account, lockout, MFA or session decision is made here.
        return user is not null && await users.CheckPasswordAsync(user, password);
    }

    private static AccountSummary Summarize(StoredUser user) => new(user.Id, user.UserName!, user.AccountKind,
        user.IsActive, user.CreatedAtUtc, user.DeactivatedAtUtc);
}
