using MegaMaintenance.Domain.Terminals;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MegaMaintenance.Infrastructure.Persistence;

internal sealed class TerminalConfiguration : IEntityTypeConfiguration<Terminal>
{
    public void Configure(EntityTypeBuilder<Terminal> builder)
    {
        builder.ToTable("Terminals", table =>
        {
            table.HasCheckConstraint("CK_Terminals_Id", MaintenanceConstraints.NonEmptyId);
            table.HasCheckConstraint("CK_Terminals_DisplayName", MaintenanceConstraints.NonBlankDisplayName);
        });
        builder.HasKey(entity => entity.Id);
        builder.Property(entity => entity.Id).ValueGeneratedNever();
        builder.Property(entity => entity.DisplayName).HasColumnType("text").IsRequired();
        builder.Property(entity => entity.CreatedAtUtc).HasColumnType("timestamp with time zone")
            .IsRequired().Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
    }
}
