namespace PublishingTracker.Application.Common.Interfaces;

/// <summary>
/// Guards against re-ingesting the same statement data twice (R-Phase 1 Epic 1.3c, ADR 0006).
/// Two independent checks, since they catch different mistakes: re-uploading the exact same
/// file (content-hash dedup against <see cref="PublishingTracker.Domain.Entities.RawStatementFile.ContentHash"/>),
/// and uploading a different file that still restates a period already ingested for the same
/// tenant+source (period-overlap, against already-staged <see cref="PublishingTracker.Domain.Entities.RevenueEvent"/> rows).
/// Both are scoped to tenant+source: the same content hash or period from a different source
/// (e.g. KDP and D2D both reporting October) is not a duplicate.
/// </summary>
public interface IImportIdempotencyChecker
{
    /// <summary>True if this tenant already has a retained raw file with this hash for this source.</summary>
    Task<bool> IsDuplicateContentAsync(
        int tenantId,
        string source,
        string contentHash,
        CancellationToken cancellationToken = default);

    /// <summary>True if this tenant already has staged revenue events for this source whose period overlaps the given range.</summary>
    Task<bool> HasOverlappingPeriodAsync(
        int tenantId,
        string source,
        DateTime periodStart,
        DateTime periodEnd,
        CancellationToken cancellationToken = default);
}
