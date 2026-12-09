using System;

namespace PublishingTracker.Domain.Entities;

/// <summary>
/// A user's role within their tenant. Every tenant today has exactly one user (its founding
/// Admin); Staff exists for a future invite/membership flow and is not yet assignable.
/// </summary>
public enum TenantRole
{
    Admin,
    Staff
}

/// <summary>
/// The isolation boundary for tenant-owned data (R-Phase 1). Every user belongs to exactly
/// one tenant; a new registration creates a brand-new personal tenant for that user. Multiple
/// users sharing a tenant is schema-ready but not yet exposed by any invite/membership flow.
/// </summary>
public class Tenant : IEntity
{
    public int Id { get; private set; }
    public string Name { get; private set; } = string.Empty;

    [Auditable(isCreationTime: true)]
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;

    private Tenant() { }

    public static Tenant Create(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Tenant name is required.", nameof(name));

        return new Tenant { Name = name.Trim() };
    }
}
