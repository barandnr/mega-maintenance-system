namespace MegaMaintenance.Domain.Authorization;

// Identity only: these values do not establish a database row's existence or scope.
public abstract record ResourceReference
{
    private ResourceReference() { }
    public abstract AuthorityResourceKind Kind { get; }
    public abstract Guid Id { get; }
    public abstract bool IsValid { get; }

    public sealed record Terminal(Guid TerminalId) : ResourceReference
    {
        public override AuthorityResourceKind Kind => AuthorityResourceKind.Terminal;
        public override Guid Id => TerminalId;
        public override bool IsValid => Id != Guid.Empty;
    }

    public sealed record Location(Guid LocationId) : ResourceReference
    {
        public override AuthorityResourceKind Kind => AuthorityResourceKind.Location;
        public override Guid Id => LocationId;
        public override bool IsValid => Id != Guid.Empty;
    }

    public sealed record FunctionalPosition(Guid PositionId) : ResourceReference
    {
        public override AuthorityResourceKind Kind => AuthorityResourceKind.FunctionalPosition;
        public override Guid Id => PositionId;
        public override bool IsValid => Id != Guid.Empty;
    }

    public sealed record PhysicalAsset(Guid AssetId) : ResourceReference
    {
        public override AuthorityResourceKind Kind => AuthorityResourceKind.PhysicalAsset;
        public override Guid Id => AssetId;
        public override bool IsValid => Id != Guid.Empty;
    }

    public sealed record AssetInstallation(Guid InstallationId) : ResourceReference
    {
        public override AuthorityResourceKind Kind => AuthorityResourceKind.AssetInstallation;
        public override Guid Id => InstallationId;
        public override bool IsValid => Id != Guid.Empty;
    }

    public sealed record LocationRevision(Guid TerminalId, Guid LocationId, long RevisionNumber) : ResourceReference
    {
        public override AuthorityResourceKind Kind => AuthorityResourceKind.Location;
        public override Guid Id => LocationId;
        public override bool IsValid => TerminalId != Guid.Empty && Id != Guid.Empty && RevisionNumber > 0;
    }

    public sealed record PositionRevision(Guid TerminalId, Guid PositionId, long RevisionNumber) : ResourceReference
    {
        public override AuthorityResourceKind Kind => AuthorityResourceKind.FunctionalPosition;
        public override Guid Id => PositionId;
        public override bool IsValid => TerminalId != Guid.Empty && Id != Guid.Empty && RevisionNumber > 0;
    }
}
