using PublishingTracker.Domain.Exceptions;

namespace PublishingTracker.Domain.Entities;

/// <summary>
/// One row of the MatchReviewQueue (R-Phase 1 Epic 1.3d, ADR 0006): a <see cref="RevenueEvent"/>
/// that could not be matched to an existing catalogue <see cref="Edition"/> and is queued for a
/// publisher admin to resolve by hand - the queue is the deliberate alternative to silently
/// auto-creating a placeholder Book/Edition ("Unknown Author") from unmatched statement data.
/// </summary>
public class MatchReviewQueueItem : IEntity
{
    public int Id { get; private set; }
    public int TenantId { get; private set; }
    public Tenant? Tenant { get; private set; }
    public int RevenueEventId { get; private set; }
    public RevenueEvent? RevenueEvent { get; private set; }

    public string Status { get; private set; } = string.Empty;

    /// <summary>The Edition this line was matched to once resolved. Null while <see cref="Status"/> is Pending, or if dismissed.</summary>
    public int? ResolvedEditionId { get; private set; }
    public Edition? ResolvedEdition { get; private set; }

    public int? ResolvedByUserId { get; private set; }
    public User? ResolvedByUser { get; private set; }
    public DateTime? ResolvedAt { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public const string StatusPending = "Pending";
    public const string StatusResolved = "Resolved";
    public const string StatusDismissed = "Dismissed";

    public static MatchReviewQueueItem Create(int tenantId, int revenueEventId)
    {
        return new MatchReviewQueueItem
        {
            TenantId = tenantId,
            RevenueEventId = revenueEventId,
            Status = StatusPending,
            CreatedAt = DateTime.UtcNow
        };
    }

    /// <summary>Links this line to an existing (or just-created) catalogue Edition.</summary>
    public void ResolveToEdition(int editionId, int resolvedByUserId)
    {
        EnsurePending();
        ResolvedEditionId = editionId;
        ResolvedByUserId = resolvedByUserId;
        ResolvedAt = DateTime.UtcNow;
        Status = StatusResolved;
    }

    /// <summary>Marks this line as reviewed with no catalogue match made (e.g. a bad or test statement row).</summary>
    public void Dismiss(int resolvedByUserId)
    {
        EnsurePending();
        ResolvedByUserId = resolvedByUserId;
        ResolvedAt = DateTime.UtcNow;
        Status = StatusDismissed;
    }

    private void EnsurePending()
    {
        if (Status != StatusPending)
            throw new InvalidDomainStateException($"MatchReviewQueueItem is already {Status}.");
    }

    private MatchReviewQueueItem() { }
}
