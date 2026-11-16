using MegaMaintenance.Domain.Locations;
using MegaMaintenance.Domain.Terminals;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MegaMaintenance.Infrastructure.Persistence;

internal sealed class LocationConfiguration : IEntityTypeConfiguration<Location>
{
    public void Configure(EntityTypeBuilder<Location> builder)
    {
        builder.ToTable("Locations", table =>
        {
            table.HasCheckConstraint("CK_Locations_Id", MaintenanceConstraints.NonEmptyId);
            table.HasCheckConstraint("CK_Locations_TerminalId", "\"TerminalId\" <> '00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint("CK_Locations_ParentId", "\"ParentId\" IS NULL OR (\"ParentId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"ParentId\" <> \"Id\")");
            table.HasCheckConstraint("CK_Locations_DisplayName", MaintenanceConstraints.NonBlankDisplayName);
        });
        builder.HasKey(entity => entity.Id);
        builder.HasAlternateKey(entity => new { entity.TerminalId, entity.Id });
        builder.Property(entity => entity.Id).ValueGeneratedNever();
        builder.Property(entity => entity.TerminalId).Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
        builder.Property(entity => entity.CreatedAtUtc).HasColumnType("timestamp with time zone")
            .IsRequired().Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
        builder.Property(entity => entity.DisplayName).HasColumnType("text").IsRequired();
        builder.HasOne<Terminal>().WithMany().HasForeignKey(entity => entity.TerminalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Location>().WithMany().HasForeignKey(entity => new { entity.TerminalId, entity.ParentId })
            .HasPrincipalKey(entity => new { entity.TerminalId, entity.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(entity => new { entity.TerminalId, entity.ParentId });
    }
}
