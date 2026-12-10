using MegaMaintenance.Domain.Assets;
using MegaMaintenance.Domain.Locations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MegaMaintenance.Infrastructure.Persistence;

internal sealed class EquipmentRegistrationCommandConfiguration : IEntityTypeConfiguration<EquipmentRegistrationCommand>
{
    public void Configure(EntityTypeBuilder<EquipmentRegistrationCommand> builder)
    {
        builder.ToTable("EquipmentRegistrationCommands", table =>
        {
            table.HasCheckConstraint("CK_EquipmentCommands_Identity", """
                '00000000-0000-0000-0000-000000000000'::uuid NOT IN
                    ("CommandId", "AccountId", "TerminalId", "LocationId", "OriginalSessionId", "CorrelationId", "ActorAuditId")
                """);
            table.HasCheckConstraint("CK_EquipmentCommands_Versions", """
                "KeyContractVersion" = 1 AND "CanonicalPayloadVersion" = 1
                """);
            table.HasCheckConstraint("CK_EquipmentCommands_Operation", """
                "OperationIdentifier" = 'personnel.asset.create-and-install'
                """);
            table.HasCheckConstraint("CK_EquipmentCommands_Digests", """
                octet_length("KeyDigest") = 32 AND octet_length("CanonicalPayloadDigest") = 32
                """);
            table.HasCheckConstraint("CK_EquipmentCommands_Completion", """
                num_nonnulls("AssetId", "InstallationId", "CompletedAtUtc") IN (0, 3)
                """);
            table.HasCheckConstraint("CK_EquipmentCommands_Time", """
                isfinite("CreatedAtUtc") AND ("CompletedAtUtc" IS NULL
                    OR (isfinite("CompletedAtUtc") AND "CompletedAtUtc" >= "CreatedAtUtc"))
                """);
        });
        builder.HasKey(row => row.CommandId);
        builder.HasAlternateKey(row => new { row.AccountId, row.KeyDigest });
        builder.HasIndex(row => row.DatabaseTransactionId).IsUnique();
        builder.Property(row => row.CommandId).HasDefaultValueSql("pg_catalog.gen_random_uuid()");
        builder.Property(row => row.KeyDigest).HasColumnType("bytea").HasMaxLength(32);
        builder.Property(row => row.CanonicalPayloadDigest).HasColumnType("bytea").HasMaxLength(32);
        builder.Property(row => row.OperationIdentifier).HasMaxLength(128).UseCollation("C");
        builder.Property(row => row.DatabaseTransactionId).HasColumnType("xid8").HasDefaultValueSql("pg_catalog.pg_current_xact_id()");
        builder.Property(row => row.CreatedAtUtc).HasPrecision(6).HasDefaultValueSql("pg_catalog.clock_timestamp()");
        builder.Property(row => row.CompletedAtUtc).HasPrecision(6).ValueGeneratedOnAddOrUpdate();
        builder.HasOne<Location>().WithMany().HasForeignKey(row => new { row.TerminalId, row.LocationId })
            .HasPrincipalKey(row => new { row.TerminalId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PhysicalAsset>().WithMany().HasForeignKey(row => row.AssetId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AssetInstallation>().WithMany().HasForeignKey(row => row.InstallationId).OnDelete(DeleteBehavior.Restrict);

        // Creation evidence is checked against the existing append-only audit catalog at commit.
        // Account and session identifiers are references, with no new identity retention policy.
        foreach (var property in builder.Metadata.GetProperties()) property.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
    }
}
