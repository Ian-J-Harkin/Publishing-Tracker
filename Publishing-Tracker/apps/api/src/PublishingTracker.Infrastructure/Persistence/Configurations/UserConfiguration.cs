using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PublishingTracker.Domain.Entities;

namespace PublishingTracker.Infrastructure.Persistence.Configurations;

public sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.Property(u => u.Email).IsRequired().HasMaxLength(320);

        // Exactly one user per (normalized) email - see docs/Phase-7-SSO-Federated-Login.md §2.
        builder.HasIndex(u => u.Email).IsUnique();

        // R-Phase 1: every user belongs to exactly one tenant - see docs/R-Phase-1-Tenancy-Foundation.md.
        builder.HasOne(u => u.Tenant)
            .WithMany()
            .HasForeignKey(u => u.TenantId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(u => u.TenantId);

        builder.Property(u => u.TenantRole)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(20);
    }
}
