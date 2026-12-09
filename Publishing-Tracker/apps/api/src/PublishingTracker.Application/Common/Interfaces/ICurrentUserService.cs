namespace PublishingTracker.Application.Common.Interfaces;

public interface ICurrentUserService
{
    int? UserId { get; }

    /// <summary>The signed-in user's tenant (R-Phase 1), from the JWT's tenant_id claim.</summary>
    int? TenantId { get; }
}
