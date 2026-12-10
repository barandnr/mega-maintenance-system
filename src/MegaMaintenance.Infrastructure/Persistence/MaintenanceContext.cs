using MegaMaintenance.Domain.Assets;
using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Domain.Locations;
using MegaMaintenance.Domain.Organizations;
using MegaMaintenance.Domain.Positions;
using MegaMaintenance.Domain.Terminals;
using Microsoft.EntityFrameworkCore;

namespace MegaMaintenance.Infrastructure.Persistence;

public sealed class MaintenanceContext(DbContextOptions<MaintenanceContext> options) : DbContext(options)
{
    public DbSet<OrganizationTerminalAssociation> OrganizationTerminalAssociations => Set<OrganizationTerminalAssociation>();
    public DbSet<AccountOrganizationMembership> AccountOrganizationMemberships => Set<AccountOrganizationMembership>();
    public DbSet<AccountTerminalGrant> AccountTerminalGrants => Set<AccountTerminalGrant>();
    public DbSet<AccountPermissionGrant> AccountPermissionGrants => Set<AccountPermissionGrant>();
    public DbSet<RecordResponsibility> RecordResponsibilities => Set<RecordResponsibility>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<InventoryReadAuditDetail> InventoryReadAuditDetails => Set<InventoryReadAuditDetail>();
    public DbSet<PhysicalAsset> PhysicalAssets => Set<PhysicalAsset>();
    public DbSet<AssetInstallation> AssetInstallations => Set<AssetInstallation>();
    internal DbSet<EquipmentRegistrationCommand> EquipmentRegistrationCommands => Set<EquipmentRegistrationCommand>();
    public DbSet<FunctionalPosition> FunctionalPositions => Set<FunctionalPosition>();
    public DbSet<FunctionalPositionRevision> FunctionalPositionRevisions => Set<FunctionalPositionRevision>();
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<Terminal> Terminals => Set<Terminal>();
    public DbSet<Location> Locations => Set<Location>();
    public DbSet<TerminalLocationHistoryHead> TerminalLocationHistoryHeads => Set<TerminalLocationHistoryHead>();
    public DbSet<LocationChangeSet> LocationChangeSets => Set<LocationChangeSet>();
    public DbSet<LocationRevision> LocationRevisions => Set<LocationRevision>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("maintenance");
        modelBuilder.ApplyConfiguration(new OrganizationTerminalAssociationConfiguration());
        modelBuilder.ApplyConfiguration(new AccountOrganizationMembershipConfiguration());
        modelBuilder.ApplyConfiguration(new AccountTerminalGrantConfiguration());
        modelBuilder.ApplyConfiguration(new AccountPermissionGrantConfiguration());
        modelBuilder.ApplyConfiguration(new RecordResponsibilityConfiguration());
        modelBuilder.ApplyConfiguration(new AuditEventConfiguration());
        modelBuilder.ApplyConfiguration(new InventoryReadAuditDetailConfiguration());
        modelBuilder.ApplyConfiguration(new PhysicalAssetConfiguration());
        modelBuilder.ApplyConfiguration(new AssetInstallationConfiguration());
        modelBuilder.ApplyConfiguration(new EquipmentRegistrationCommandConfiguration());
        modelBuilder.ApplyConfiguration(new FunctionalPositionConfiguration());
        modelBuilder.ApplyConfiguration(new FunctionalPositionRevisionConfiguration());
        modelBuilder.ApplyConfiguration(new OrganizationConfiguration());
        modelBuilder.ApplyConfiguration(new TerminalConfiguration());
        modelBuilder.ApplyConfiguration(new LocationConfiguration());
        modelBuilder.ApplyConfiguration(new HistoryHeadConfiguration());
        modelBuilder.ApplyConfiguration(new HistoryChangeSetConfiguration());
        modelBuilder.ApplyConfiguration(new HistoryRevisionConfiguration());
    }
}
