using MegaMaintenance.Domain.Assets;
using MegaMaintenance.Domain.Locations;
using MegaMaintenance.Domain.Positions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MegaMaintenance.Infrastructure.Persistence;

internal sealed class AssetInstallationConfiguration : IEntityTypeConfiguration<AssetInstallation>
{
    public void Configure(EntityTypeBuilder<AssetInstallation> builder)
    {
        builder.ToTable("AssetInstallations", table =>
        {
            table.HasCheckConstraint("CK_AssetInstallations_Id", MaintenanceConstraints.NonEmptyId);
            table.HasCheckConstraint("CK_AssetInstallations_Number", "\"InstallationNumber\" > 0");
            table.HasCheckConstraint("CK_AssetInstallations_Position", "(\"FunctionalPositionId\" IS NULL AND \"PositionRevisionNumber\" IS NULL) OR " +
                "(\"FunctionalPositionId\" IS NOT NULL AND \"PositionRevisionNumber\" IS NOT NULL AND \"PositionRevisionNumber\" > 0)");
            table.HasCheckConstraint("CK_AssetInstallations_RecordingTime", "isfinite(\"OpenedRecordedAtUtc\") AND " +
                "(\"ClosedRecordedAtUtc\" IS NULL OR (isfinite(\"ClosedRecordedAtUtc\") AND \"ClosedRecordedAtUtc\" >= \"OpenedRecordedAtUtc\"))");
            table.HasCheckConstraint("CK_AssetInstallations_UnknownEffectiveTime", "\"InstalledEffectiveAtUtc\" IS NULL AND \"RemovedEffectiveAtUtc\" IS NULL");
        });
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.HasIndex(row => new { row.AssetId, row.InstallationNumber }).IsUnique();
        builder.HasIndex(row => row.AssetId).IsUnique().HasFilter("\"ClosedRecordedAtUtc\" IS NULL")
            .HasDatabaseName("UX_AssetInstallations_OneOpenPerAsset");
        builder.HasOne<PhysicalAsset>().WithMany().HasForeignKey(row => row.AssetId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Location>().WithMany().HasForeignKey(row => new { row.TerminalId, row.LocationId })
            .HasPrincipalKey(row => new { row.TerminalId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<LocationChangeSet>().WithMany().HasForeignKey(row => new { row.TerminalId, row.OpenedTreeVersion })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FunctionalPositionRevision>().WithMany()
            .HasForeignKey(row => new { row.TerminalId, row.FunctionalPositionId, row.PositionRevisionNumber })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Property(row => row.OpenedRecordedAtUtc).HasColumnType("timestamp with time zone");
        builder.Property(row => row.ClosedRecordedAtUtc).HasColumnType("timestamp with time zone");
        builder.Property(row => row.InstalledEffectiveAtUtc).HasColumnType("timestamp with time zone");
        builder.Property(row => row.RemovedEffectiveAtUtc).HasColumnType("timestamp with time zone");
        foreach (var property in builder.Metadata.GetProperties()) property.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
    }
}
