using MegaMaintenance.Domain.Assets;
using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Domain.Locations;
using MegaMaintenance.Domain.Organizations;
using MegaMaintenance.Domain.Positions;
using MegaMaintenance.Domain.Terminals;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MegaMaintenance.Infrastructure.Persistence;

internal static class AuthorityConfiguration
{
    internal static void Immutable<T>(EntityTypeBuilder<T> builder) where T : class
    {
        foreach (var property in builder.Metadata.GetProperties()) property.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
    }

    internal static void Identity<T>(EntityTypeBuilder<T> builder) where T : class
    {
        builder.HasKey("Id");
        builder.Property<Guid>("Id").ValueGeneratedNever();
    }
}

internal sealed class OrganizationTerminalAssociationConfiguration : IEntityTypeConfiguration<OrganizationTerminalAssociation>
{
    public void Configure(EntityTypeBuilder<OrganizationTerminalAssociation> builder)
    {
        builder.ToTable("OrganizationTerminalAssociations", table =>
        {
            table.HasCheckConstraint("CK_Association_Id", MaintenanceConstraints.NonEmptyId);
            table.HasCheckConstraint("CK_Association_Time", "isfinite(\"ValidFromUtc\") AND isfinite(\"RecordedAtUtc\") AND (\"ValidUntilUtc\" IS NULL OR (isfinite(\"ValidUntilUtc\") AND \"ValidUntilUtc\">\"ValidFromUtc\"))");
        });
        AuthorityConfiguration.Identity(builder);
        builder.HasAlternateKey(row => new { row.Id, row.OrganizationId, row.TerminalId });
        builder.Property(row => row.ValidFromUtc).HasDefaultValueSql("statement_timestamp()");
        builder.Property(row => row.RecordedAtUtc).HasDefaultValueSql("statement_timestamp()");
        builder.HasOne<Organization>().WithMany().HasForeignKey(row => row.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Terminal>().WithMany().HasForeignKey(row => row.TerminalId).OnDelete(DeleteBehavior.Restrict);
        // Deferred audit cycle and exclusion constraint are explicit SQL in the forward migration.
        AuthorityConfiguration.Immutable(builder);
    }
}

internal sealed class AccountOrganizationMembershipConfiguration : IEntityTypeConfiguration<AccountOrganizationMembership>
{
    public void Configure(EntityTypeBuilder<AccountOrganizationMembership> builder)
    {
        builder.ToTable("AccountOrganizationMemberships", table =>
        {
            table.HasCheckConstraint("CK_Membership_Id", "\"AccountId\"<>'00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint("CK_Membership_Time", "isfinite(\"RecordedAtUtc\") AND (\"RevokedAtUtc\" IS NULL OR (isfinite(\"RevokedAtUtc\") AND \"RevokedAtUtc\">=\"RecordedAtUtc\"))");
        });
        builder.HasKey(row => row.AccountId);
        builder.Property(row => row.AccountId).ValueGeneratedNever();
        builder.Property(row => row.RecordedAtUtc).HasDefaultValueSql("statement_timestamp()");
        builder.HasOne<Organization>().WithMany().HasForeignKey(row => row.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        AuthorityConfiguration.Immutable(builder);
    }
}

internal sealed class AccountTerminalGrantConfiguration : IEntityTypeConfiguration<AccountTerminalGrant>
{
    public void Configure(EntityTypeBuilder<AccountTerminalGrant> builder)
    {
        builder.ToTable("AccountTerminalGrants", table =>
        {
            table.HasCheckConstraint("CK_TerminalGrant_Id", MaintenanceConstraints.NonEmptyId);
            table.HasCheckConstraint("CK_TerminalGrant_Role", "(\"AccountKind\"=2 AND \"RoleCode\" IN (1,2)) OR (\"AccountKind\"=1 AND \"RoleCode\" IN (3,4,5,6))");
            table.HasCheckConstraint("CK_TerminalGrant_Scope", "(\"ScopeKind\"=1 AND \"AccountKind\"=1 AND \"OrganizationId\" IS NULL AND \"AssociationId\" IS NULL) OR (\"ScopeKind\"=2 AND \"OrganizationId\" IS NOT NULL AND \"AssociationId\" IS NOT NULL)");
            table.HasCheckConstraint("CK_TerminalGrant_Mode", "(\"AccessMode\"=1 AND \"HistoryFromUtc\" IS NULL AND \"HistoryUntilUtc\" IS NULL) OR (\"AccessMode\"=2 AND \"HistoryFromUtc\" IS NOT NULL AND \"HistoryUntilUtc\" IS NOT NULL AND isfinite(\"HistoryFromUtc\") AND isfinite(\"HistoryUntilUtc\") AND \"HistoryUntilUtc\">\"HistoryFromUtc\" AND \"HistoryUntilUtc\"<=\"ValidFromUtc\")");
            table.HasCheckConstraint("CK_TerminalGrant_Time", "isfinite(\"ValidFromUtc\") AND (\"ValidUntilUtc\" IS NULL OR (isfinite(\"ValidUntilUtc\") AND \"ValidUntilUtc\">\"ValidFromUtc\")) AND (\"RevokedAtUtc\" IS NULL OR (isfinite(\"RevokedAtUtc\") AND \"RevokedAtUtc\">=\"ValidFromUtc\"))");
            table.HasCheckConstraint("CK_TerminalGrant_Source", "(\"SourceKind\"=1 AND \"AuthoritySourcePermissionGrantId\" IS NULL) OR (\"SourceKind\" IN (2,3) AND \"AuthoritySourcePermissionGrantId\" IS NOT NULL)");
        });
        AuthorityConfiguration.Identity(builder);
        builder.Property(row => row.ValidFromUtc).HasDefaultValueSql("statement_timestamp()");
        builder.HasOne<Terminal>().WithMany().HasForeignKey(row => row.TerminalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Organization>().WithMany().HasForeignKey(row => row.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<OrganizationTerminalAssociation>().WithMany().HasForeignKey(row => new { row.AssociationId, row.OrganizationId, row.TerminalId })
            .HasPrincipalKey(row => new { row.Id, row.OrganizationId, row.TerminalId }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AccountPermissionGrant>().WithMany().HasForeignKey(row => row.AuthoritySourcePermissionGrantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => row.AccountId).IsUnique().HasFilter("\"AccountKind\"=2 AND \"AccessMode\"=1 AND \"RevokedAtUtc\" IS NULL")
            .HasDatabaseName("UX_TerminalGrant_CustomerCurrent");
        builder.HasIndex(row => new { row.AccountId, row.TerminalId, row.ScopeKind, row.OrganizationId, row.AccessMode, row.AssociationId })
            .IsUnique().AreNullsDistinct(false).HasFilter("\"RevokedAtUtc\" IS NULL").HasDatabaseName("UX_TerminalGrant_LiveScope");
        builder.HasIndex(row => new { row.AccountId, row.TerminalId, row.ScopeKind, row.OrganizationId, row.AccessMode })
            .IsUnique().AreNullsDistinct(false).HasFilter("\"RevokedAtUtc\" IS NULL AND \"AccessMode\"=1").HasDatabaseName("UX_TerminalGrant_CurrentScope");
        AuthorityConfiguration.Immutable(builder);
    }
}

internal sealed class AccountPermissionGrantConfiguration : IEntityTypeConfiguration<AccountPermissionGrant>
{
    public void Configure(EntityTypeBuilder<AccountPermissionGrant> builder)
    {
        builder.ToTable("AccountPermissionGrants", table =>
        {
            table.HasCheckConstraint("CK_PermissionGrant_Id", MaintenanceConstraints.NonEmptyId);
            table.HasCheckConstraint("CK_PermissionGrant_Selector", "(\"ResourceSelectorKind\"=1 AND \"ResourceKind\" IS NULL AND \"ResourceId\" IS NULL) OR (\"ResourceSelectorKind\"=2 AND \"ResourceKind\" IS NOT NULL AND \"ResourceKind\" BETWEEN 1 AND 5 AND \"ResourceId\" IS NOT NULL AND \"ResourceId\"<>'00000000-0000-0000-0000-000000000000'::uuid)");
            table.HasCheckConstraint("CK_PermissionGrant_Source", "(\"AssignmentKind\"=1 AND \"SourcePermissionGrantId\" IS NULL AND \"DelegationAuthorityPermissionGrantId\" IS NULL) OR (\"AssignmentKind\"=2 AND \"SourcePermissionGrantId\" IS NOT NULL AND \"DelegationAuthorityPermissionGrantId\" IS NULL) OR (\"AssignmentKind\" IN (3,4) AND \"SourcePermissionGrantId\" IS NOT NULL AND \"DelegationAuthorityPermissionGrantId\" IS NOT NULL)");
            table.HasCheckConstraint("CK_PermissionGrant_NoSelfSource", "\"SourcePermissionGrantId\" IS DISTINCT FROM \"Id\" AND \"DelegationAuthorityPermissionGrantId\" IS DISTINCT FROM \"Id\"");
            table.HasCheckConstraint("CK_PermissionGrant_Time", "isfinite(\"GrantedAtUtc\") AND (\"ValidUntilUtc\" IS NULL OR (isfinite(\"ValidUntilUtc\") AND \"ValidUntilUtc\">\"GrantedAtUtc\")) AND (\"RevokedAtUtc\" IS NULL OR (isfinite(\"RevokedAtUtc\") AND \"RevokedAtUtc\">=\"GrantedAtUtc\"))");
        });
        AuthorityConfiguration.Identity(builder);
        builder.Property(row => row.OperationKey).HasMaxLength(128).IsRequired();
        builder.Property(row => row.GrantedAtUtc).HasDefaultValueSql("statement_timestamp()");
        builder.Property<Guid?>("SelectorTerminalId").HasComputedColumnSql("CASE WHEN \"ResourceKind\"=1 THEN \"ResourceId\" END", stored: true);
        builder.Property<Guid?>("SelectorLocationId").HasComputedColumnSql("CASE WHEN \"ResourceKind\"=2 THEN \"ResourceId\" END", stored: true);
        builder.Property<Guid?>("SelectorPositionId").HasComputedColumnSql("CASE WHEN \"ResourceKind\"=3 THEN \"ResourceId\" END", stored: true);
        builder.Property<Guid?>("SelectorAssetId").HasComputedColumnSql("CASE WHEN \"ResourceKind\"=4 THEN \"ResourceId\" END", stored: true);
        builder.Property<Guid?>("SelectorInstallationId").HasComputedColumnSql("CASE WHEN \"ResourceKind\"=5 THEN \"ResourceId\" END", stored: true);
        builder.HasOne<Terminal>().WithMany().HasForeignKey("SelectorTerminalId").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Location>().WithMany().HasForeignKey("SelectorLocationId").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FunctionalPosition>().WithMany().HasForeignKey("SelectorPositionId").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PhysicalAsset>().WithMany().HasForeignKey("SelectorAssetId").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AssetInstallation>().WithMany().HasForeignKey("SelectorInstallationId").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AccountTerminalGrant>().WithMany().HasForeignKey(row => row.TerminalGrantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AccountPermissionGrant>().WithMany().HasForeignKey(row => row.SourcePermissionGrantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AccountPermissionGrant>().WithMany().HasForeignKey(row => row.DelegationAuthorityPermissionGrantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.TerminalGrantId, row.OperationKey, row.ResourceSelectorKind, row.ResourceKind, row.ResourceId })
            .IsUnique().AreNullsDistinct(false).HasFilter("\"RevokedAtUtc\" IS NULL").HasDatabaseName("UX_PermissionGrant_LiveSelector");
        AuthorityConfiguration.Immutable(builder);
    }
}
