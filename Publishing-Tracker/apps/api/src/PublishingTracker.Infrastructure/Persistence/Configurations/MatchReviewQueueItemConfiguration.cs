using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PublishingTracker.Domain.Entities;

namespace PublishingTracker.Infrastructure.Persistence.Configurations;

public sealed class MatchReviewQueueItemConfiguration : IEntityTypeConfiguration<MatchReviewQueueItem>
{
    public void Configure(EntityTypeBuilder<MatchReviewQueueItem> builder)
    {
        builder.Property(i => i.Status).IsRequired().HasMaxLength(20);

        builder.HasOne(i => i.Tenant)
            .WithMany()
            .HasForeignKey(i => i.TenantId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(i => i.RevenueEvent)
            .WithMany()
            .HasForeignKey(i => i.RevenueEventId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(i => i.ResolvedEdition)
            .WithMany()
            .HasForeignKey(i => i.ResolvedEditionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(i => i.ResolvedByUser)
            .WithMany()
            .HasForeignKey(i => i.ResolvedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(i => i.TenantId);
        builder.HasIndex(i => i.RevenueEventId).IsUnique();
        builder.HasIndex(i => new { i.TenantId, i.Status });
    }
}
