using MediatR;
using PublishingTracker.Application.Common.Interfaces;
using PublishingTracker.Domain;
using PublishingTracker.Domain.Entities;

namespace PublishingTracker.Application.MatchReview.Queries;

public sealed record MatchReviewQueueItemDto(
    int Id,
    string Status,
    DateTime CreatedAt,
    int RevenueEventId,
    string Source,
    string RawTitle,
    string? RawAuthor,
    string? RawIdentifier,
    string PlatformName,
    DateTime PeriodStart,
    DateTime PeriodEnd,
    decimal NetReceiptsOriginalCurrency,
    string Currency);

public sealed record MatchReviewQueuePageDto(
    int Page,
    int PageSize,
    int TotalCount,
    bool HasMore,
    IReadOnlyList<MatchReviewQueueItemDto> Items);

/// <summary>
/// Lists pending MatchReviewQueue items for the caller's tenant (R-Phase 1 Epic 1.3h, ADR 0006),
/// joined with the RevenueEvent each one is about - an admin resolving a line needs to see what
/// it says, not just its id. Isolation comes from the DbContext's global TenantId query filter on
/// both MatchReviewQueueItem and RevenueEvent, same as the rest of this codebase's queries.
/// </summary>
public record GetMatchReviewQueueQuery(int Page = 1, int PageSize = 20) : IRequest<Result<MatchReviewQueuePageDto>>;

public class GetMatchReviewQueueQueryHandler : IRequestHandler<GetMatchReviewQueueQuery, Result<MatchReviewQueuePageDto>>
{
    private const int MaxPageSize = 50;

    private readonly IApplicationDbContext _db;
    private readonly IQueryExecutor _queries;
    private readonly ICurrentUserService _currentUserService;

    public GetMatchReviewQueueQueryHandler(IApplicationDbContext db, IQueryExecutor queries, ICurrentUserService currentUserService)
    {
        _db = db;
        _queries = queries;
        _currentUserService = currentUserService;
    }

    public async Task<Result<MatchReviewQueuePageDto>> Handle(GetMatchReviewQueueQuery request, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is null)
            return Result<MatchReviewQueuePageDto>.Failure("Unauthorized");

        if (request.Page < 1)
            return Result<MatchReviewQueuePageDto>.Failure("Page must be greater than or equal to 1.");

        if (request.PageSize < 1 || request.PageSize > MaxPageSize)
            return Result<MatchReviewQueuePageDto>.Failure($"PageSize must be between 1 and {MaxPageSize}.");

        var joined = from item in _db.MatchReviewQueueItems
                     where item.Status == MatchReviewQueueItem.StatusPending
                     join evt in _db.RevenueEvents on item.RevenueEventId equals evt.Id
                     orderby item.CreatedAt
                     select new MatchReviewQueueItemDto(
                         item.Id,
                         item.Status,
                         item.CreatedAt,
                         evt.Id,
                         evt.Source,
                         evt.RawTitle,
                         evt.RawAuthor,
                         evt.RawIdentifier,
                         evt.PlatformName,
                         evt.PeriodStart,
                         evt.PeriodEnd,
                         evt.NetReceiptsOriginalCurrency,
                         evt.Currency);

        var all = await _queries.ToListAsync(joined, cancellationToken);
        var totalCount = all.Count;
        var skip = (long)(request.Page - 1) * request.PageSize;
        var items = skip >= totalCount
            ? []
            : all.Skip((int)skip).Take(request.PageSize).ToList();

        return Result<MatchReviewQueuePageDto>.Success(new MatchReviewQueuePageDto(
            request.Page,
            request.PageSize,
            totalCount,
            HasMore: skip + request.PageSize < totalCount,
            items));
    }
}
