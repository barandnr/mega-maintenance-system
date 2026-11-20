namespace MegaMaintenance.Domain.Authorization;

public readonly record struct AuthorityPeriod(DateTimeOffset FromUtc, DateTimeOffset? UntilUtc)
{
    public bool IsValid => FromUtc != default && (UntilUtc is null || FromUtc < UntilUtc);
    public bool Contains(DateTimeOffset instant) => IsValid && FromUtc <= instant && (UntilUtc is null || instant < UntilUtc);
}

public abstract record AuthorityScopeReference
{
    private AuthorityScopeReference() { }
    public abstract Guid TerminalId { get; }
    public abstract bool IsValid { get; }

    public sealed record Terminal(Guid Id) : AuthorityScopeReference
    {
        public override Guid TerminalId => Id;
        public override bool IsValid => Id != Guid.Empty;
    }

    public sealed record OrganizationTerminal(Guid OrganizationId, Guid Id, Guid AssociationId) : AuthorityScopeReference
    {
        public override Guid TerminalId => Id;
        public override bool IsValid => OrganizationId != Guid.Empty && Id != Guid.Empty && AssociationId != Guid.Empty;
    }
}

public abstract record PermissionSelector
{
    private PermissionSelector() { }
    public sealed record TerminalAll : PermissionSelector;
    public sealed record SingleRecord(ResourceReference Resource) : PermissionSelector;
}
