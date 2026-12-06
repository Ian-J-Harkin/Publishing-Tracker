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
    }
}
