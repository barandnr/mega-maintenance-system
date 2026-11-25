using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MegaMaintenance.Infrastructure.Persistence;

internal sealed class InventoryReadAuditDetailConfiguration : IEntityTypeConfiguration<InventoryReadAuditDetail>
{
    public void Configure(EntityTypeBuilder<InventoryReadAuditDetail> builder)
    {
        builder.ToTable("InventoryReadAuditDetails");
        builder.HasKey(detail => detail.AuditEventId).HasName("PK_InventoryReadAuditDetails");
        builder.HasAlternateKey(detail => detail.ActorValidationEventId)
            .HasName("UX_InventoryReadAuditDetails_ActorValidationEventId");
        builder.HasAlternateKey(detail => detail.CorrelationId)
            .HasName("UX_InventoryReadAuditDetails_CorrelationId");
        builder.Property(detail => detail.AuditEventId).ValueGeneratedNever();
        builder.Property(detail => detail.DatabaseTransactionId).HasColumnType("xid8");
        builder.Property(detail => detail.BindingDigest).HasField("_bindingDigest")
            .IsRequired().UsePropertyAccessMode(PropertyAccessMode.Field);

        // The migration SQL owns the FK, CHECK, and trigger contracts, including deferred validation.
        foreach (var property in builder.Metadata.GetProperties())
        {
            property.SetBeforeSaveBehavior(PropertySaveBehavior.Throw);
            property.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
        }
    }
}
