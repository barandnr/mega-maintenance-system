using MegaMaintenance.Domain.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace MegaMaintenance.Infrastructure.Identity;

public sealed class IdentityStorageContext(DbContextOptions<IdentityStorageContext> options)
    : IdentityDbContext<StoredUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<UserSession> UserSessions => Set<UserSession>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<UserSession>(session =>
        {
            session.ToTable("UserSessions", table =>
            {
                table.HasCheckConstraint("CK_Sessions_Times", "\"CreatedAtUtc\" <= \"LastActivityAtUtc\" AND \"LastActivityAtUtc\" < \"IdleExpiresAtUtc\" AND \"IdleExpiresAtUtc\" <= \"AbsoluteExpiresAtUtc\" AND \"AbsoluteExpiresAtUtc\" <= \"CreatedAtUtc\" + interval '8 hours'");
                table.HasCheckConstraint("CK_Sessions_Revocation", "(\"RevokedAtUtc\" IS NULL AND \"RevocationReason\" IS NULL) OR (\"RevokedAtUtc\" IS NOT NULL AND \"RevocationReason\" IS NOT NULL AND \"RevokedAtUtc\" >= \"CreatedAtUtc\" AND \"RevocationReason\" IN ('Logout', 'LogoutAll', 'Deactivated'))");
            });
            session.HasKey(x => x.Id);
            session.HasOne<StoredUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            session.Property(x => x.SecurityStampAtIssue).HasMaxLength(256).IsRequired();
            session.Property(x => x.RevocationReason).HasMaxLength(32);
            session.Property(x => x.ConcurrencyStamp).HasMaxLength(64).IsConcurrencyToken();
            session.HasIndex(x => new { x.UserId, x.RevokedAtUtc });
            session.HasIndex(x => x.AbsoluteExpiresAtUtc);
        });
        builder.Entity<StoredUser>(user =>
        {
            user.Property(x => x.UserName).IsRequired();
            user.Property(x => x.NormalizedUserName).IsRequired();
            user.Property(x => x.AccountKind).IsRequired().Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
            user.Property(x => x.CreatedAtUtc).Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
            user.Property(x => x.IsActive).HasDefaultValue(false);
            user.ToTable("AspNetUsers", table =>
            {
                table.HasCheckConstraint("CK_Users_AccountKind", "\"AccountKind\" IN (1, 2)");
                table.HasCheckConstraint("CK_Users_UserName", "length(btrim(\"UserName\")) > 0 AND length(btrim(\"NormalizedUserName\")) > 0");
            });
        });
    }

    private void ValidateWrites()
    {
        foreach (var entry in ChangeTracker.Entries<StoredUser>().Where(x => x.State is EntityState.Added or EntityState.Modified))
        {
            if (!AccountKinds.IsValid(entry.Entity.AccountKind))
                throw new InvalidOperationException("Invalid account kind.");
        }

        // No role assignment policy has been approved in A1, including internal roles for customers.
        if (ChangeTracker.Entries<IdentityUserRole<Guid>>().Any(x => x.State is EntityState.Added or EntityState.Modified))
            throw new InvalidOperationException("Role assignments are unavailable in A1.");
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ValidateWrites();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ValidateWrites();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }
}
