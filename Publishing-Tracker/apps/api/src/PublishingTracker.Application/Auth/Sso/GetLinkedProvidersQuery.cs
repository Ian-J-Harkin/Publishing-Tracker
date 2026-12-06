using MediatR;
using PublishingTracker.Application.Common.Interfaces;
using PublishingTracker.Domain;

namespace PublishingTracker.Application.Auth.Sso;

public sealed record LinkedProviderDto(int Id, string Provider, string? EmailAtLink, DateTime CreatedAt, DateTime LastLoginAt);

public sealed record LinkedProvidersResponseDto(bool HasPassword, List<LinkedProviderDto> Providers);

public sealed record GetLinkedProvidersQuery : IRequest<Result<LinkedProvidersResponseDto>>;

public sealed class GetLinkedProvidersQueryHandler : IRequestHandler<GetLinkedProvidersQuery, Result<LinkedProvidersResponseDto>>
{
    private readonly IApplicationDbContext _context;
    private readonly IQueryExecutor _queries;
    private readonly ICurrentUserService _currentUserService;

    public GetLinkedProvidersQueryHandler(
        IApplicationDbContext context, IQueryExecutor queries, ICurrentUserService currentUserService)
    {
        _context = context;
        _queries = queries;
        _currentUserService = currentUserService;
    }

    public async Task<Result<LinkedProvidersResponseDto>> Handle(GetLinkedProvidersQuery request, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
            return Result<LinkedProvidersResponseDto>.Failure("Unauthorized");

        var user = await _queries.FirstOrDefaultAsync(_context.Users.Where(u => u.Id == userId.Value), cancellationToken);
        if (user is null)
            return Result<LinkedProvidersResponseDto>.Failure("User not found");

        var links = await _queries.ToListAsync(
            _context.UserExternalLogins
                .Where(l => l.UserId == userId.Value)
                .OrderBy(l => l.Provider),
            cancellationToken);

        var dto = new LinkedProvidersResponseDto(
            user.HasPassword,
            links.Select(l => new LinkedProviderDto(l.Id, l.Provider, l.EmailAtLink, l.CreatedAt, l.LastLoginAt)).ToList());

        return Result<LinkedProvidersResponseDto>.Success(dto);
    }
}
