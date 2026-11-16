namespace MegaMaintenance.Domain.Identity;

public enum AccountKind
{
    MegaPersonnel = 1,
    Customer = 2
}

public static class AccountKinds
{
    public static bool IsValid(AccountKind kind) => kind is AccountKind.MegaPersonnel or AccountKind.Customer;
}
