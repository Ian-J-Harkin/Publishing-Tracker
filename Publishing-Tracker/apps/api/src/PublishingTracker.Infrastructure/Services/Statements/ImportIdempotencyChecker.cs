using PublishingTracker.Application.Common.Interfaces;

namespace PublishingTracker.Infrastructure.Services.Statements;

public class ImportIdempotencyChecker : IImportIdempotencyChecker
{
    private readonly IApplicationDbContext _db;
    private readonly IQueryExecutor _queries;

    public ImportIdempotencyChecker(IApplicationDbContext db, IQueryExecutor queries)
    {
        _db = db;
        _queries = queries;
    }

    public Task<bool> IsDuplicateContentAsync(
        int tenantId,
        string source,
        string contentHash,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(contentHash))
            return Task.FromResult(false);

        var normalizedSource = source.Trim().ToUpperInvariant();

        var query =
            from file in _db.RawStatementFiles
            join job in _db.ImportJobs on file.ImportJobId equals job.Id
            where file.TenantId == tenantId
                  && file.ContentHash == contentHash
                  && job.Source != null
                  && job.Source.ToUpper() == normalizedSource
            select file.Id;

        return _queries.AnyAsync(query, cancellationToken);
    }

    public Task<bool> HasOverlappingPeriodAsync(
        int tenantId,
        string source,
        DateTime periodStart,
        DateTime periodEnd,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(source))
            return Task.FromResult(false);

        var normalizedSource = source.Trim().ToUpperInvariant();

        var query = _db.RevenueEvents.Where(e =>
            e.TenantId == tenantId
            && e.Source.ToUpper() == normalizedSource
            && e.PeriodStart <= periodEnd
            && e.PeriodEnd >= periodStart);

        return _queries.AnyAsync(query, cancellationToken);
    }
}
