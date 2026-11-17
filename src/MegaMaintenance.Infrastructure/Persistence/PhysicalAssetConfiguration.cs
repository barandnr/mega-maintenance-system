using MegaMaintenance.Domain.Assets;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MegaMaintenance.Infrastructure.Persistence;

internal sealed class PhysicalAssetConfiguration : IEntityTypeConfiguration<PhysicalAsset>
{
    public void Configure(EntityTypeBuilder<PhysicalAsset> builder)
    {
        builder.ToTable("PhysicalAssets", table =>
        {
            table.HasCheckConstraint("CK_PhysicalAssets_Id", MaintenanceConstraints.NonEmptyId);
            table.HasCheckConstraint("CK_PhysicalAssets_DisplayName", MaintenanceConstraints.NonBlankDisplayName);
            table.HasCheckConstraint("CK_PhysicalAssets_Manufacturer", "\"Manufacturer\" IS NULL OR (" + NonBlank("Manufacturer") + ")");
            table.HasCheckConstraint("CK_PhysicalAssets_Model", "\"Model\" IS NULL OR (" + NonBlank("Model") + ")");
            table.HasCheckConstraint("CK_PhysicalAssets_SerialNumberPresence", "\"SerialNumberPresence\" IN (0,1,2)");
            table.HasCheckConstraint("CK_PhysicalAssets_SerialNumber", "(\"SerialNumberPresence\" = 1 AND \"SerialNumber\" IS NOT NULL AND ("
                + NonBlank("SerialNumber") + ")) OR (\"SerialNumberPresence\" IN (0,2) AND \"SerialNumber\" IS NULL)");
        });
        builder.HasKey(asset => asset.Id);
        builder.Property(asset => asset.Id).ValueGeneratedNever();
        builder.Property(asset => asset.DisplayName).HasColumnType("text").IsRequired();
        builder.Property(asset => asset.Manufacturer).HasColumnType("text");
        builder.Property(asset => asset.Model).HasColumnType("text");
        builder.Property(asset => asset.SerialNumber).HasColumnType("text");
        builder.Property(asset => asset.SerialNumberPresence).HasConversion<short>().HasColumnType("smallint").IsRequired();
        builder.Property(asset => asset.CreatedAtUtc).HasColumnType("timestamp with time zone").IsRequired();
        foreach (var property in builder.Metadata.GetProperties())
            property.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
    }

    private static string NonBlank(string column) =>
        MaintenanceConstraints.NonBlankDisplayName.Replace("DisplayName", column, StringComparison.Ordinal);
}
