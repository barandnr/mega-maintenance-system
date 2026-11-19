using MegaMaintenance.Domain.Assets;
using MegaMaintenance.Domain.Locations;
using MegaMaintenance.Domain.Organizations;
using MegaMaintenance.Domain.Positions;
using MegaMaintenance.Domain.Terminals;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MegaMaintenance.Infrastructure.Persistence;

internal static class RecordTargetConfiguration
{
    internal const string TargetCheck = """
        ("TargetKind"=0 AND num_nonnulls("TargetOrganizationId","TargetTerminalId","TargetLocationId","TargetPositionId","TargetAssetId","TargetInstallationId","TargetRevisionNumber")=0)
        OR ("TargetKind"=1 AND "TargetOrganizationId" IS NOT NULL AND num_nonnulls("TargetOrganizationId","TargetTerminalId","TargetLocationId","TargetPositionId","TargetAssetId","TargetInstallationId","TargetRevisionNumber")=1)
        OR ("TargetKind"=2 AND "TargetTerminalId" IS NOT NULL AND num_nonnulls("TargetOrganizationId","TargetTerminalId","TargetLocationId","TargetPositionId","TargetAssetId","TargetInstallationId","TargetRevisionNumber")=1)
        OR ("TargetKind" IN (3,4) AND "TargetTerminalId" IS NOT NULL AND "TargetLocationId" IS NOT NULL AND "TargetOrganizationId" IS NULL AND "TargetPositionId" IS NULL AND "TargetAssetId" IS NULL AND "TargetInstallationId" IS NULL AND (("TargetKind"=3 AND "TargetRevisionNumber" IS NULL) OR ("TargetKind"=4 AND "TargetRevisionNumber" IS NOT NULL AND "TargetRevisionNumber">0)))
        OR ("TargetKind" IN (5,6) AND "TargetTerminalId" IS NOT NULL AND "TargetPositionId" IS NOT NULL AND "TargetOrganizationId" IS NULL AND "TargetLocationId" IS NULL AND "TargetAssetId" IS NULL AND "TargetInstallationId" IS NULL AND (("TargetKind"=5 AND "TargetRevisionNumber" IS NULL) OR ("TargetKind"=6 AND "TargetRevisionNumber" IS NOT NULL AND "TargetRevisionNumber">0)))
        OR ("TargetKind"=7 AND "TargetAssetId" IS NOT NULL AND num_nonnulls("TargetOrganizationId","TargetTerminalId","TargetLocationId","TargetPositionId","TargetAssetId","TargetInstallationId","TargetRevisionNumber")=1)
        OR ("TargetKind"=8 AND "TargetInstallationId" IS NOT NULL AND num_nonnulls("TargetOrganizationId","TargetTerminalId","TargetLocationId","TargetPositionId","TargetAssetId","TargetInstallationId","TargetRevisionNumber")=1)
        """;

    internal static void Configure<T>(EntityTypeBuilder<T> builder) where T : class
    {
        builder.HasKey("Id");
        builder.Property<Guid>("Id").ValueGeneratedNever();
        builder.HasOne<Organization>().WithMany().HasForeignKey("TargetOrganizationId").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Terminal>().WithMany().HasForeignKey("TargetTerminalId").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Location>().WithMany().HasForeignKey("TargetTerminalId", "TargetLocationId")
            .HasPrincipalKey(row => new { row.TerminalId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<LocationRevision>().WithMany().HasForeignKey("TargetTerminalId", "TargetLocationId", "TargetRevisionNumber").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FunctionalPosition>().WithMany().HasForeignKey("TargetTerminalId", "TargetPositionId")
            .HasPrincipalKey(row => new { row.TerminalId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FunctionalPositionRevision>().WithMany().HasForeignKey("TargetTerminalId", "TargetPositionId", "TargetRevisionNumber").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PhysicalAsset>().WithMany().HasForeignKey("TargetAssetId").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AssetInstallation>().WithMany().HasForeignKey("TargetInstallationId").OnDelete(DeleteBehavior.Restrict);
        foreach (var property in builder.Metadata.GetProperties()) property.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
    }
}

internal sealed class RecordResponsibilityConfiguration : IEntityTypeConfiguration<RecordResponsibility>
{
    public void Configure(EntityTypeBuilder<RecordResponsibility> builder)
    {
        builder.ToTable("RecordResponsibilities", table =>
        {
            table.HasCheckConstraint("CK_Responsibilities_Id", MaintenanceConstraints.NonEmptyId);
            table.HasCheckConstraint("CK_Responsibilities_Target", "\"TargetKind\" BETWEEN 1 AND 8 AND (" + RecordTargetConfiguration.TargetCheck + ")");
            table.HasCheckConstraint("CK_Responsibilities_Origin", "(\"OriginKind\"=1 AND \"CreatedByAccountId\" IS NULL) OR (\"OriginKind\"=2 AND \"CreatedByAccountId\" IS NOT NULL AND \"CreatedRecordedAtUtc\" IS NOT NULL)");
            table.HasCheckConstraint("CK_Responsibilities_Time", "isfinite(\"ObservedAtUtc\") AND (\"CreatedRecordedAtUtc\" IS NULL OR isfinite(\"CreatedRecordedAtUtc\"))");
            table.HasCheckConstraint("CK_Responsibilities_NoAssociation", "\"WorkAssociationId\" IS NULL");
        });
        RecordTargetConfiguration.Configure(builder);
        builder.HasIndex(row => new
        {
            row.TargetKind,
            row.TargetOrganizationId,
            row.TargetTerminalId,
            row.TargetLocationId,
            row.TargetPositionId,
            row.TargetAssetId,
            row.TargetInstallationId,
            row.TargetRevisionNumber
        }).IsUnique().AreNullsDistinct(false)
            .HasDatabaseName("UX_Responsibilities_Target");
        builder.HasOne<Terminal>().WithMany().HasForeignKey(row => row.WorkTerminalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Organization>().WithMany().HasForeignKey(row => row.WorkOrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AuditEvent>().WithMany().HasForeignKey(row => row.CreationAuditEventId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AuditEventConfiguration : IEntityTypeConfiguration<AuditEvent>
{
    public void Configure(EntityTypeBuilder<AuditEvent> builder)
    {
        builder.ToTable("AuditEvents", table =>
        {
            table.HasCheckConstraint("CK_Audit_Id", MaintenanceConstraints.NonEmptyId);
            table.HasCheckConstraint("CK_Audit_Target", RecordTargetConfiguration.TargetCheck);
            table.HasCheckConstraint("CK_Audit_Kind", "\"EventKind\" IN (1,2,3,10,11,12,13,14,15,16,17,18,19,20)");
            table.HasCheckConstraint("CK_Audit_Actor", "(\"ActorKind\"=1 AND \"ActorAccountId\" IS NULL) OR (\"ActorKind\"=2 AND \"ActorAccountId\" IS NOT NULL)");
            table.HasCheckConstraint("CK_Audit_Outcome", "\"Outcome\" BETWEEN 1 AND 4 AND \"ReasonCode\" BETWEEN 0 AND 5");
            table.HasCheckConstraint("CK_Audit_Time", "isfinite(\"RecordedAtUtc\") AND (\"ActorValidUntilUtc\" IS NULL OR isfinite(\"ActorValidUntilUtc\"))");
            table.HasCheckConstraint("CK_Audit_Correlation", "\"CorrelationId\" <> '00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint("CK_Audit_NoGrant", "\"RelatedGrantId\" IS NULL");
            table.HasCheckConstraint("CK_Audit_AuthorityTarget", """
                ("AuthorityTargetKind"=0 AND num_nonnulls("TargetAssociationId","TargetMembershipAccountId","TargetTerminalGrantId","TargetPermissionGrantId","AuthorityOperationCode","AuthoritySourcePermissionGrantId","DelegationAuthorityPermissionGrantId")=0)
                OR ("TargetKind"=0 AND "RelatedResponsibilityId" IS NULL AND "ActorKind"=2 AND "Outcome"=2 AND "ReasonCode"=0 AND "ScopeTerminalId" IS NOT NULL
                    AND (("AuthorityTargetKind"=1 AND "EventKind"=15 AND "TargetAssociationId" IS NOT NULL AND "ScopeOrganizationId" IS NOT NULL AND num_nonnulls("TargetAssociationId","TargetMembershipAccountId","TargetTerminalGrantId","TargetPermissionGrantId")=1 AND "AuthorityOperationCode" IS NULL)
                      OR ("AuthorityTargetKind"=2 AND "EventKind" IN (12,13) AND "TargetTerminalGrantId" IS NOT NULL AND num_nonnulls("TargetAssociationId","TargetMembershipAccountId","TargetTerminalGrantId","TargetPermissionGrantId")=1 AND "AuthorityOperationCode" IS NULL)
                      OR ("AuthorityTargetKind"=3 AND "EventKind" IN (10,11) AND "TargetPermissionGrantId" IS NOT NULL AND num_nonnulls("TargetAssociationId","TargetMembershipAccountId","TargetTerminalGrantId","TargetPermissionGrantId")=1 AND "AuthorityOperationCode" IS NOT NULL AND "AuthorityOperationCode" BETWEEN 1 AND 16)))
                OR ("AuthorityTargetKind"=4 AND "EventKind"=15 AND "TargetKind"=0 AND "RelatedResponsibilityId" IS NULL AND "ActorKind"=2 AND "Outcome"=2 AND "ReasonCode"=0 AND "ScopeOrganizationId" IS NOT NULL AND "ScopeTerminalId" IS NULL AND "TargetMembershipAccountId" IS NOT NULL AND num_nonnulls("TargetAssociationId","TargetMembershipAccountId","TargetTerminalGrantId","TargetPermissionGrantId","AuthorityOperationCode","AuthoritySourcePermissionGrantId","DelegationAuthorityPermissionGrantId")=1)
                """);
            table.HasCheckConstraint("CK_Audit_ActorContext", "(\"EventKind\"=1 AND \"ActorKind\"=2 AND \"TargetKind\"=0 AND \"ActorValidUntilUtc\" IS NOT NULL AND \"ActorValidUntilUtc\">\"RecordedAtUtc\" AND \"Outcome\"=2 AND \"ReasonCode\"=0 AND \"RelatedResponsibilityId\" IS NULL) OR (\"EventKind\"<>1 AND \"ActorValidUntilUtc\" IS NULL)");
        });
        RecordTargetConfiguration.Configure(builder);
        builder.Property(row => row.DatabaseTransactionId).HasColumnType("xid8");
        builder.Property(row => row.AuthorityTargetKind).HasDefaultValue(0);
        builder.HasIndex(row => row.DatabaseTransactionId).IsUnique().HasFilter("\"EventKind\"=1").HasDatabaseName("UX_Audit_ActorTransaction");
        builder.HasIndex(row => row.CorrelationId);
        builder.HasOne<Terminal>().WithMany().HasForeignKey(row => row.ScopeTerminalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Organization>().WithMany().HasForeignKey(row => row.ScopeOrganizationId).OnDelete(DeleteBehavior.Restrict);
        // Cross-context account FKs and the deferred audit/responsibility cycle are explicit migration SQL.
    }
}
