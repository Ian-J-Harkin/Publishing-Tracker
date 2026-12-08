using MediatR;
using PublishingTracker.Application.Common.Interfaces;
using PublishingTracker.Domain;
using PublishingTracker.Domain.Entities;

namespace PublishingTracker.Application.Books.Commands;

/// <summary>
/// Adds a new Edition to an already-catalogued Book (R-Phase 1 Epic 1.3h, ADR 0006). Fills the
/// gap CreateBookCommand leaves: that command only ever adds an Edition to a brand-new Book, so
/// there was previously no way to give an existing title a new format/ISBN - needed for the
/// MatchReviewQueue admin flow's "create a new one" option when the title already exists in the
/// catalogue but the specific edition reported on a statement doesn't yet.
/// </summary>
public record AddEditionToBookCommand(
    int BookId,
    EditionFormat Format,
    string? ISBN = null,
    DateTime? PublicationDate = null,
    decimal? BasePrice = null,
    int? PageCount = null,
    string? Dimensions = null,
    decimal? FileSize = null,
    string? Narrator = null,
    TimeSpan? Duration = null) : IRequest<Result<int>>;

public class AddEditionToBookCommandHandler : IRequestHandler<AddEditionToBookCommand, Result<int>>
{
    private readonly IApplicationDbContext _db;
    private readonly IQueryExecutor _queries;
    private readonly ICurrentUserService _currentUserService;

    public AddEditionToBookCommandHandler(IApplicationDbContext db, IQueryExecutor queries, ICurrentUserService currentUserService)
    {
        _db = db;
        _queries = queries;
        _currentUserService = currentUserService;
    }

    public async Task<Result<int>> Handle(AddEditionToBookCommand request, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is null)
            return Result<int>.Failure("Unauthorized");

        var book = await _queries.FirstOrDefaultAsync(_db.Books.Where(b => b.Id == request.BookId), cancellationToken);
        if (book is null)
            return Result<int>.Failure("Book not found.");

        var edition = book.AddEdition(
            request.Format,
            request.ISBN,
            request.PublicationDate,
            request.BasePrice,
            request.PageCount,
            request.Dimensions,
            request.FileSize,
            request.Narrator,
            request.Duration);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<int>.Success(edition.Id);
    }
}
