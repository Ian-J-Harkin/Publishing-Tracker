using MediatR;
using PublishingTracker.Application.Common.Interfaces;
using PublishingTracker.Domain;
using PublishingTracker.Domain.Exceptions;

namespace PublishingTracker.Application.MatchReview.Commands;

/// <summary>
/// Closes a MatchReviewQueue item with no catalogue match made (R-Phase 1 Epic 1.3h, ADR 0006) -
/// e.g. a bad statement row or a title the tenant doesn't want tracked. Leaves the linked
/// RevenueEvent's MatchedEditionId null; it stays staged but unmatched.
/// </summary>
public record DismissMatchReviewQueueItemCommand(int ItemId) : IRequest<Result>;

public class DismissMatchReviewQueueItemCommandHandler : IRequestHandler<DismissMatchReviewQueueItemCommand, Result>
{
    private readonly IApplicationDbContext _db;
    private readonly IQueryExecutor _queries;
    private readonly ICurrentUserService _currentUserService;

    public DismissMatchReviewQueueItemCommandHandler(IApplicationDbContext db, IQueryExecutor queries, ICurrentUserService currentUserService)
    {
        _db = db;
        _queries = queries;
        _currentUserService = currentUserService;
    }

    public async Task<Result> Handle(DismissMatchReviewQueueItemCommand request, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
            return Result.Failure("Unauthorized");

        var item = await _queries.FirstOrDefaultAsync(_db.MatchReviewQueueItems.Where(i => i.Id == request.ItemId), cancellationToken);
        if (item is null)
            return Result.Failure("Match review item not found.");

        try
        {
            item.Dismiss(userId.Value);
        }
        catch (InvalidDomainStateException ex)
        {
            return Result.Failure(ex.Message);
        }

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
