using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PublishingTracker.Domain.Entities;

namespace PublishingTracker.Infrastructure.Persistence.Configurations;

public sealed class RawStatementFileConfiguration : IEntityTypeConfiguration<RawStatementFile>
{
    public void Configure(EntityTypeBuilder<RawStatementFile> builder)
    {
        builder.Property(f => f.FileName).IsRequired().HasMaxLength(255);
        builder.Property(f => f.StorageKey).IsRequired().HasMaxLength(512);
        builder.Property(f => f.ContentHash).IsRequired().HasMaxLength(64);

        builder.HasOne(f => f.Tenant)
            .WithMany()
            .HasForeignKey(f => f.TenantId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(f => f.ImportJob)
            .WithMany()
            .HasForeignKey(f => f.ImportJobId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(f => f.TenantId);
        builder.HasIndex(f => f.ImportJobId);
        builder.HasIndex(f => f.ContentHash);
    }
}
