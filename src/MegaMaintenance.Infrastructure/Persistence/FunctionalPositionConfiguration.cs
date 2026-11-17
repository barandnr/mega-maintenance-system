using MegaMaintenance.Domain.Positions;
using MegaMaintenance.Domain.Terminals;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MegaMaintenance.Infrastructure.Persistence;

internal sealed class FunctionalPositionConfiguration : IEntityTypeConfiguration<FunctionalPosition>
{
    public void Configure(EntityTypeBuilder<FunctionalPosition> builder)
    {
        builder.ToTable("FunctionalPositions", table =>
        {
            table.HasCheckConstraint("CK_FunctionalPositions_Id", MaintenanceConstraints.NonEmptyId);
            table.HasCheckConstraint("CK_FunctionalPositions_TerminalId", "\"TerminalId\" <> '00000000-0000-0000-0000-000000000000'::uuid");
        });
        builder.HasKey(position => position.Id);
        builder.HasAlternateKey(position => new { position.TerminalId, position.Id });
        builder.Property(position => position.Id).ValueGeneratedNever();
        builder.Property(position => position.CreatedAtUtc).HasColumnType("timestamp with time zone").IsRequired();
        builder.HasOne<Terminal>().WithMany().HasForeignKey(position => position.TerminalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(position => position.Revisions).WithOne()
            .HasForeignKey(revision => new { revision.TerminalId, revision.PositionId })
            .HasPrincipalKey(position => new { position.TerminalId, position.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(position => position.Revisions).HasField("_revisions").UsePropertyAccessMode(PropertyAccessMode.Field);
        foreach (var property in builder.Metadata.GetProperties()) property.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
    }
}

internal sealed class FunctionalPositionRevisionConfiguration : IEntityTypeConfiguration<FunctionalPositionRevision>
{
    public void Configure(EntityTypeBuilder<FunctionalPositionRevision> builder)
    {
        builder.ToTable("FunctionalPositionRevisions", table =>
        {
            table.HasCheckConstraint("CK_PositionRevisions_DisplayName", MaintenanceConstraints.NonBlankDisplayName);
            table.HasCheckConstraint("CK_PositionRevisions_TagNumber", "\"TagNumber\" IS NULL OR (" +
                MaintenanceConstraints.NonBlankDisplayName.Replace("DisplayName", "TagNumber", StringComparison.Ordinal) + ")");
            table.HasCheckConstraint("CK_PositionRevisions_Sequence", "(\"RevisionNumber\" = 1 AND \"PreviousRevisionNumber\" IS NULL) OR " +
                "(\"RevisionNumber\" > 1 AND \"PreviousRevisionNumber\" IS NOT NULL AND \"PreviousRevisionNumber\" = \"RevisionNumber\" - 1)");
        });
        builder.HasKey(revision => new { revision.TerminalId, revision.PositionId, revision.RevisionNumber });
        builder.Property(revision => revision.RevisionNumber).ValueGeneratedNever();
        builder.Property(revision => revision.DisplayName).HasColumnType("text").IsRequired();
        builder.Property(revision => revision.TagNumber).HasColumnType("text");
        builder.Property(revision => revision.RecordedAtUtc).HasColumnType("timestamp with time zone")
            .HasDefaultValueSql("clock_timestamp()").ValueGeneratedOnAdd().Metadata.SetBeforeSaveBehavior(PropertySaveBehavior.Ignore);
        builder.HasOne<FunctionalPositionRevision>().WithMany()
            .HasForeignKey(revision => new { revision.TerminalId, revision.PositionId, revision.PreviousRevisionNumber })
            .OnDelete(DeleteBehavior.Restrict);
        foreach (var property in builder.Metadata.GetProperties()) property.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
    }
}
