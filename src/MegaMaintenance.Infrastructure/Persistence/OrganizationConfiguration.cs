using MegaMaintenance.Domain.Organizations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MegaMaintenance.Infrastructure.Persistence;

internal sealed class OrganizationConfiguration : IEntityTypeConfiguration<Organization>
{
    public void Configure(EntityTypeBuilder<Organization> builder)
    {
        builder.ToTable("Organizations", table =>
        {
            table.HasCheckConstraint("CK_Organizations_Id", MaintenanceConstraints.NonEmptyId);
            table.HasCheckConstraint("CK_Organizations_DisplayName", MaintenanceConstraints.NonBlankDisplayName);
        });
        builder.HasKey(entity => entity.Id);
        builder.Property(entity => entity.Id).ValueGeneratedNever();
        builder.Property(entity => entity.DisplayName).HasColumnType("text").IsRequired();
        builder.Property(entity => entity.CreatedAtUtc).HasColumnType("timestamp with time zone")
            .IsRequired().Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
    }
}
