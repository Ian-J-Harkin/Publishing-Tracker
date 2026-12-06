using MediatR;
using PublishingTracker.Application.Common.Interfaces;
using PublishingTracker.Domain;

namespace PublishingTracker.Application.Auth.Sso;

/// <summary>Unlinks an external identity from the signed-in user's own account (Step 7.3).</summary>
public sealed record UnlinkExternalLoginCommand(int LinkId) : IRequest<Result>;

public sealed class UnlinkExternalLoginCommandHandler : IRequestHandler<UnlinkExternalLoginCommand, Result>
{
    private readonly IApplicationDbContext _context;
    private readonly IQueryExecutor _queries;
    private readonly ICurrentUserService _currentUserService;

    public UnlinkExternalLoginCommandHandler(
        IApplicationDbContext context, IQueryExecutor queries, ICurrentUserService currentUserService)
    {
        _context = context;
        _queries = queries;
        _currentUserService = currentUserService;
    }

    public async Task<Result> Handle(UnlinkExternalLoginCommand request, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
            return Result.Failure("Unauthorized");

        var link = await _queries.FirstOrDefaultAsync(
            _context.UserExternalLogins.Where(l => l.Id == request.LinkId), cancellationToken);
        if (link is null || link.UserId != userId.Value)
            return Result.Failure("Linked provider not found.");

        var user = await _queries.FirstOrDefaultAsync(_context.Users.Where(u => u.Id == userId.Value), cancellationToken);
        if (user is null)
            return Result.Failure("Unauthorized");

        if (!user.HasPassword)
        {
            var otherLinkCount = await _queries.ToListAsync(
                _context.UserExternalLogins.Where(l => l.UserId == userId.Value && l.Id != request.LinkId),
                cancellationToken);
            if (otherLinkCount.Count == 0)
                return Result.Failure("Cannot unlink: this is your only sign-in method. Set a password first.");
        }

        _context.Remove(link);
        await _context.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
