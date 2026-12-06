using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PublishingTracker.Domain.Entities;

namespace PublishingTracker.Infrastructure.Persistence.Configurations;

public sealed class UserExternalLoginConfiguration : IEntityTypeConfiguration<UserExternalLogin>
{
    public void Configure(EntityTypeBuilder<UserExternalLogin> builder)
    {
        builder.ToTable("UserExternalLogins");
        builder.HasKey(l => l.Id);

        builder.Property(l => l.Provider).IsRequired().HasMaxLength(64);
        builder.Property(l => l.Issuer).IsRequired().HasMaxLength(256);
        builder.Property(l => l.Subject).IsRequired().HasMaxLength(256);
        builder.Property(l => l.EmailAtLink).HasMaxLength(320);
        builder.Property(l => l.CreatedAt).IsRequired();
        builder.Property(l => l.LastLoginAt).IsRequired();

        builder.HasOne(l => l.User)
            .WithMany(u => u.ExternalLogins)
            .HasForeignKey(l => l.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(l => new { l.Issuer, l.Subject }).IsUnique();
        builder.HasIndex(l => l.UserId);
    }
}
