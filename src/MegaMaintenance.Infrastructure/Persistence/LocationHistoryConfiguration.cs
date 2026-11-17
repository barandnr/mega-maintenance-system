using MegaMaintenance.Domain.Locations;
using MegaMaintenance.Domain.Terminals;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MegaMaintenance.Infrastructure.Persistence;

internal sealed class HistoryHeadConfiguration : IEntityTypeConfiguration<TerminalLocationHistoryHead>
{
    public void Configure(EntityTypeBuilder<TerminalLocationHistoryHead> builder)
    {
        builder.ToTable("TerminalLocationHistoryHeads", table =>
        {
            table.HasCheckConstraint("CK_HistoryHeads_Version", "\"LastTreeVersion\" >= 0");
            table.HasCheckConstraint("CK_HistoryHeads_Generation", "\"RecordingGenerationId\" <> '00000000-0000-0000-0000-000000000000'::uuid");
        });
        builder.HasKey(row => row.TerminalId);
        builder.Property(row => row.TerminalId).ValueGeneratedNever();
        builder.HasOne<Terminal>().WithMany().HasForeignKey(row => row.TerminalId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(row => row.RecordingGenerationId).Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
    }
}

internal sealed class HistoryChangeSetConfiguration : IEntityTypeConfiguration<LocationChangeSet>
{
    public void Configure(EntityTypeBuilder<LocationChangeSet> builder)
    {
        builder.ToTable("LocationChangeSets", table =>
        {
            table.HasCheckConstraint("CK_ChangeSets_Version", "\"TreeVersion\" > 0");
            table.HasCheckConstraint("CK_ChangeSets_Generation", "\"RecordingGenerationId\" <> '00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint("CK_ChangeSets_Origin", "\"OriginKind\" IN (1, 2)");
        });
        builder.HasKey(row => new { row.TerminalId, row.TreeVersion });
        builder.HasIndex(row => new { row.TerminalId, row.RecordingGenerationId, row.DatabaseTransactionId }).IsUnique();
        builder.Property(row => row.DatabaseTransactionId).HasColumnType("xid8");
        builder.Property(row => row.FirstRecordedAtUtc).HasColumnType("timestamp with time zone");
        builder.HasOne<TerminalLocationHistoryHead>().WithMany().HasForeignKey(row => row.TerminalId).OnDelete(DeleteBehavior.Restrict);
        foreach (var property in builder.Metadata.GetProperties()) property.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
    }
}

internal sealed class HistoryRevisionConfiguration : IEntityTypeConfiguration<LocationRevision>
{
    public void Configure(EntityTypeBuilder<LocationRevision> builder)
    {
        builder.ToTable("LocationRevisions", table =>
        {
            table.HasCheckConstraint("CK_Revisions_Sequence",
                "(\"RevisionNumber\" = 1 AND \"PreviousRevisionNumber\" IS NULL) OR (\"RevisionNumber\" > 1 AND \"PreviousRevisionNumber\" = \"RevisionNumber\" - 1 AND \"PreviousRevisionNumber\" IS NOT NULL)");
            table.HasCheckConstraint("CK_Revisions_Capture", "\"CaptureOrdinal\" > 0");
            table.HasCheckConstraint("CK_Revisions_Kind", "(\"RevisionNumber\" = 1 AND \"ChangeKind\" IN (1,2)) OR (\"RevisionNumber\" > 1 AND \"ChangeKind\" IN (3,4,5))");
            table.HasCheckConstraint("CK_Revisions_UnknownActor", "\"ActorUserId\" IS NULL");
            table.HasCheckConstraint("CK_Revisions_UnknownEffectiveTime", "\"EffectiveAtUtc\" IS NULL");
            table.HasCheckConstraint("CK_Revisions_DisplayName", MaintenanceConstraints.NonBlankDisplayName);
            table.HasCheckConstraint("CK_Revisions_Parent", "\"ParentId\" IS NULL OR (\"ParentId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"ParentId\" <> \"LocationId\")");
        });
        builder.HasKey(row => new { row.TerminalId, row.LocationId, row.RevisionNumber });
        builder.HasOne<Location>().WithMany().HasForeignKey(row => new { row.TerminalId, row.LocationId })
            .HasPrincipalKey(row => new { row.TerminalId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Location>().WithMany().HasForeignKey(row => new { row.TerminalId, row.ParentId })
            .HasPrincipalKey(row => new { row.TerminalId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<LocationChangeSet>().WithMany().HasForeignKey(row => new { row.TerminalId, row.TreeVersion }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<LocationRevision>().WithMany().HasForeignKey(row => new { row.TerminalId, row.LocationId, row.PreviousRevisionNumber })
            .HasPrincipalKey(row => new { row.TerminalId, row.LocationId, row.RevisionNumber }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.TerminalId, row.LocationId, row.TreeVersion, row.RevisionNumber }).IsDescending(false, false, true, true);
        builder.HasIndex(row => new { row.TerminalId, row.TreeVersion, row.CaptureOrdinal, row.LocationId });
        builder.Property(row => row.DisplayName).HasColumnType("text").IsRequired();
        builder.Property(row => row.RecordedAtUtc).HasColumnType("timestamp with time zone");
        builder.Property(row => row.EffectiveAtUtc).HasColumnType("timestamp with time zone");
        foreach (var property in builder.Metadata.GetProperties()) property.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
    }
}
