using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PublishingTracker.Domain.Entities;

namespace PublishingTracker.Infrastructure.Persistence.Configurations;

public sealed class RevenueEventConfiguration : IEntityTypeConfiguration<RevenueEvent>
{
    public void Configure(EntityTypeBuilder<RevenueEvent> builder)
    {
        builder.Property(e => e.UnitsFree).HasDefaultValue(0);
        builder.Property(e => e.Source).IsRequired().HasMaxLength(50);
        builder.Property(e => e.RawTitle).IsRequired().HasMaxLength(500);
        builder.Property(e => e.RawAuthor).HasMaxLength(500);
        builder.Property(e => e.RawIdentifier).HasMaxLength(50);
        builder.Property(e => e.PlatformName).IsRequired().HasMaxLength(255);
        builder.Property(e => e.Format).HasMaxLength(50);
        builder.Property(e => e.Currency).IsRequired().HasMaxLength(3);
        builder.Property(e => e.NetReceiptsOriginalCurrency).HasColumnType("numeric(18,4)");
        builder.Property(e => e.FxRateApplied).HasColumnType("numeric(18,6)").HasDefaultValue(1.0m);
        builder.Property(e => e.FxSource).IsRequired().HasMaxLength(20).HasDefaultValue(RevenueEvent.FxSourceEcbProvisional);
        builder.Property(e => e.AmountType).IsRequired().HasMaxLength(10).HasDefaultValue(RevenueEvent.AmountTypeNet);

        builder.HasOne(e => e.Tenant)
            .WithMany()
            .HasForeignKey(e => e.TenantId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.ImportJob)
            .WithMany()
            .HasForeignKey(e => e.ImportJobId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.MatchedEdition)
            .WithMany()
            .HasForeignKey(e => e.MatchedEditionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(e => e.TenantId);
        builder.HasIndex(e => e.ImportJobId);
        builder.HasIndex(e => e.MatchedEditionId);
        builder.HasIndex(e => new { e.TenantId, e.Source, e.PeriodStart, e.PeriodEnd });
    }
}
