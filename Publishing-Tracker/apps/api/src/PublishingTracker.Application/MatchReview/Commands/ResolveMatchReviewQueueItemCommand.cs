using MediatR;
using PublishingTracker.Application.Common.Interfaces;
using PublishingTracker.Domain;
using PublishingTracker.Domain.Exceptions;

namespace PublishingTracker.Application.MatchReview.Commands;

/// <summary>
/// Links a MatchReviewQueue item to a catalogue Edition (R-Phase 1 Epic 1.3h, ADR 0006) - the
/// admin-facing counterpart to 1.3g's automatic ISBN/title matching, for the lines it couldn't
/// confidently resolve on its own. Stamps the linked RevenueEvent's MatchedEditionId too, so a
/// manually-resolved line looks the same to any later reader as one 1.3g matched automatically.
/// </summary>
public record ResolveMatchReviewQueueItemCommand(int ItemId, int EditionId) : IRequest<Result>;

public class ResolveMatchReviewQueueItemCommandHandler : IRequestHandler<ResolveMatchReviewQueueItemCommand, Result>
{
    private readonly IApplicationDbContext _db;
    private readonly IQueryExecutor _queries;
    private readonly ICurrentUserService _currentUserService;

    public ResolveMatchReviewQueueItemCommandHandler(IApplicationDbContext db, IQueryExecutor queries, ICurrentUserService currentUserService)
    {
        _db = db;
        _queries = queries;
        _currentUserService = currentUserService;
    }

    public async Task<Result> Handle(ResolveMatchReviewQueueItemCommand request, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
            return Result.Failure("Unauthorized");

        var item = await _queries.FirstOrDefaultAsync(_db.MatchReviewQueueItems.Where(i => i.Id == request.ItemId), cancellationToken);
        if (item is null)
            return Result.Failure("Match review item not found.");

        var edition = await _queries.FirstOrDefaultAsync(_db.Editions.Where(e => e.Id == request.EditionId), cancellationToken);
        if (edition is null)
            return Result.Failure("Edition not found.");

        var revenueEvent = await _queries.FirstOrDefaultAsync(_db.RevenueEvents.Where(e => e.Id == item.RevenueEventId), cancellationToken);
        if (revenueEvent is null)
            return Result.Failure("The revenue event behind this queue item was not found.");

        try
        {
            item.ResolveToEdition(request.EditionId, userId.Value);
            revenueEvent.SetMatchedEdition(request.EditionId);
        }
        catch (InvalidDomainStateException ex)
        {
            return Result.Failure(ex.Message);
        }

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
