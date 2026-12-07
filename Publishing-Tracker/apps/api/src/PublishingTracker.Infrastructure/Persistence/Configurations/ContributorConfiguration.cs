using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PublishingTracker.Domain.Entities;

namespace PublishingTracker.Infrastructure.Persistence.Configurations;

public sealed class ContributorConfiguration : IEntityTypeConfiguration<Contributor>
{
    public void Configure(EntityTypeBuilder<Contributor> builder)
    {
        builder.Property(c => c.Name).IsRequired().HasMaxLength(255);

        builder.HasOne(c => c.Tenant)
            .WithMany()
            .HasForeignKey(c => c.TenantId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(c => c.TenantId);
        builder.HasIndex(c => new { c.TenantId, c.Name });
    }
}

public sealed class BookContributorConfiguration : IEntityTypeConfiguration<BookContributor>
{
    public void Configure(EntityTypeBuilder<BookContributor> builder)
    {
        builder.Property(bc => bc.Role)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.HasOne(bc => bc.Book)
            .WithMany(b => b.Contributors)
            .HasForeignKey(bc => bc.BookId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(bc => bc.Contributor)
            .WithMany(c => c.BookContributors)
            .HasForeignKey(bc => bc.ContributorId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(bc => bc.TenantId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(bc => bc.TenantId);
        builder.HasIndex(bc => bc.BookId);
        builder.HasIndex(bc => new { bc.BookId, bc.ContributorId, bc.Role }).IsUnique();
    }
}
