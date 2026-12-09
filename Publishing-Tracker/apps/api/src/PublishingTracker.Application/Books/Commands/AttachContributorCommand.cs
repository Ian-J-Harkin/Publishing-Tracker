using MediatR;
using PublishingTracker.Application.Common.Interfaces;
using PublishingTracker.Domain.Entities;

namespace PublishingTracker.Application.Books.Commands;

public record AttachContributorCommand(int BookId, string ContributorName, string Role) : IRequest<Result<ContributorAttachedDto>>;

public sealed record ContributorAttachedDto(int BookContributorId, int ContributorId, string ContributorName, string Role);

public class AttachContributorCommandHandler : IRequestHandler<AttachContributorCommand, Result<ContributorAttachedDto>>
{
    private readonly IApplicationDbContext _db;
    private readonly IQueryExecutor _queries;

    public AttachContributorCommandHandler(IApplicationDbContext db, IQueryExecutor queries)
    {
        _db = db;
        _queries = queries;
    }

    public async Task<Result<ContributorAttachedDto>> Handle(AttachContributorCommand request, CancellationToken cancellationToken)
    {
        var trimmedName = request.ContributorName?.Trim() ?? string.Empty;
        if (trimmedName.Length == 0)
            return Result<ContributorAttachedDto>.Failure("INVALID_ARGUMENT: Contributor name is required.");

        var roleName = Enum.GetNames<ContributorRole>()
            .FirstOrDefault(n => n.Equals(request.Role?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (roleName is null)
        {
            return Result<ContributorAttachedDto>.Failure(
                $"INVALID_ARGUMENT: Unsupported role '{request.Role}'. Allowed values: {string.Join(", ", Enum.GetNames<ContributorRole>())}.");
        }
        var role = Enum.Parse<ContributorRole>(roleName);

        // Isolation comes from the DbContext's global TenantId query filter - this runs inside
        // an authenticated HTTP request, so the filter is always in effect here.
        var book = await _queries.FirstOrDefaultAsync(_db.Books.Where(b => b.Id == request.BookId), cancellationToken);
        if (book is null)
            return Result<ContributorAttachedDto>.Failure("NOT_FOUND_OR_UNAUTHORIZED: Title was not found or is not accessible.");

        var contributor = await _queries.FirstOrDefaultAsync(
            _db.Contributors.Where(c => c.Name == trimmedName), cancellationToken);
        if (contributor is null)
        {
            contributor = Contributor.Create(book.TenantId, trimmedName);
            _db.Add(contributor);
            await _db.SaveChangesAsync(cancellationToken); // need its Id before the BookContributor FK can reference it
        }

        var alreadyAttached = await _queries.AnyAsync(
            _db.BookContributors.Where(bc => bc.BookId == book.Id && bc.ContributorId == contributor.Id && bc.Role == role),
            cancellationToken);
        if (alreadyAttached)
            return Result<ContributorAttachedDto>.Failure($"INVALID_ARGUMENT: '{contributor.Name}' is already attached to this title as {role}.");

        var bookContributor = book.AddContributor(contributor.Id, role);
        _db.Add(bookContributor);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<ContributorAttachedDto>.Success(
            new ContributorAttachedDto(bookContributor.Id, contributor.Id, contributor.Name, role.ToString()));
    }
}
