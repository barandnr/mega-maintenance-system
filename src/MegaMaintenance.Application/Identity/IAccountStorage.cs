using MegaMaintenance.Domain.Identity;

namespace MegaMaintenance.Application.Identity;

// Internal application contract, not an authorization boundary or a login service.
public interface IAccountStorage
{
    Task<AccountCreationResult> CreateAsync(string userName, string password, AccountKind kind,
        string? email = null, CancellationToken cancellationToken = default);
    Task<AccountSummary?> FindAsync(Guid id, CancellationToken cancellationToken = default);
    Task<AccountStorageError> DeactivateAsync(Guid id, CancellationToken cancellationToken = default);
    Task<bool> VerifyPasswordAsync(Guid id, string password, CancellationToken cancellationToken = default);
}

public enum AccountStorageError
{
    None,
    InvalidAccount,
    InvalidPassword,
    DuplicateUserName,
    NotFound,
    Conflict
}

public sealed record AccountSummary(Guid Id, string UserName, AccountKind AccountKind,
    bool IsActive, DateTime CreatedAtUtc, DateTime? DeactivatedAtUtc);

public sealed record AccountCreationResult(AccountSummary? Account, AccountStorageError Error)
{
    public static AccountCreationResult Created(AccountSummary account) => new(account, AccountStorageError.None);
    public static AccountCreationResult Rejected(AccountStorageError error) => new(null, error);
}
