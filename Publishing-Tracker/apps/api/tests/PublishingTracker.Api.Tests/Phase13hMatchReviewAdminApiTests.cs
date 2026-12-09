using Microsoft.EntityFrameworkCore;
using Moq;
using PublishingTracker.Application.Books.Commands;
using PublishingTracker.Application.Common.Interfaces;
using PublishingTracker.Application.MatchReview.Commands;
using PublishingTracker.Application.MatchReview.Queries;
using PublishingTracker.Domain.Entities;
using PublishingTracker.Infrastructure.Persistence;
using PublishingTracker.Infrastructure.Services;
using Xunit;

namespace PublishingTracker.Api.Tests;

/// <summary>
/// R-Phase 1 Epic 1.3h: the MatchReviewQueue admin API (list/resolve/dismiss) and the
/// AddEditionToBookCommand that fills the "create a new edition on an existing Book" gap the
/// epic's AC calls for.
/// </summary>
public sealed class Phase13hMatchReviewAdminApiTests : IDisposable
{
    private readonly PublishingTrackerDbContext _context;
    private readonly IQueryExecutor _queries;
    private readonly Mock<ICurrentUserService> _currentUser;

    private const int UserId = 7;

    public Phase13hMatchReviewAdminApiTests()
    {
        var options = new DbContextOptionsBuilder<PublishingTrackerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        _currentUser = new Mock<ICurrentUserService>();
        _currentUser.SetupGet(x => x.UserId).Returns(UserId);
        _context = new PublishingTrackerDbContext(options, _currentUser.Object);
        _queries = new QueryExecutor();
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private async Task<(ImportJob Job, RevenueEvent Event, MatchReviewQueueItem Item)> SeedPendingItemAsync(int tenantId = 1)
    {
        var job = ImportJob.Create(1, "statement.xlsx");
        job.AssignTenant(tenantId);
        job.DeclareFormat("KDP", "v1");
        _context.Add(job);
        await _context.SaveChangesAsync();

        var evt = RevenueEvent.Create(
            tenantId, job.Id, "KDP", "Trade Winds", "Amazon.com",
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 9, 30, 0, 0, 0, DateTimeKind.Utc),
            1, 0, 0, "USD", 3.65m, 1.0m, RevenueEvent.FxSourceEcbProvisional, RevenueEvent.AmountTypeNet,
            rawAuthor: "Marcus Ellery", rawIdentifier: "9780000000025");
        _context.Add(evt);
        await _context.SaveChangesAsync();

        var item = MatchReviewQueueItem.Create(tenantId, evt.Id);
        _context.Add(item);
        await _context.SaveChangesAsync();

        return (job, evt, item);
    }

    // ── GetMatchReviewQueueQuery ─────────────────────────────────────

    [Fact]
    public async Task GetMatchReviewQueueQuery_ReturnsPendingItemsWithRevenueEventDetails()
    {
        var (_, evt, item) = await SeedPendingItemAsync();

        var handler = new GetMatchReviewQueueQueryHandler(_context, _queries, _currentUser.Object);
        var result = await handler.Handle(new GetMatchReviewQueueQuery(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.Value!.TotalCount);
        var dto = Assert.Single(result.Value.Items);
        Assert.Equal(item.Id, dto.Id);
        Assert.Equal(evt.Id, dto.RevenueEventId);
        Assert.Equal("Trade Winds", dto.RawTitle);
        Assert.Equal("Marcus Ellery", dto.RawAuthor);
        Assert.Equal("9780000000025", dto.RawIdentifier);
        Assert.Equal(3.65m, dto.NetReceiptsOriginalCurrency);
    }

    [Fact]
    public async Task GetMatchReviewQueueQuery_ExcludesResolvedAndDismissedItems()
    {
        var (_, _, item) = await SeedPendingItemAsync();
        item.Dismiss(UserId);
        await _context.SaveChangesAsync();

        var handler = new GetMatchReviewQueueQueryHandler(_context, _queries, _currentUser.Object);
        var result = await handler.Handle(new GetMatchReviewQueueQuery(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, result.Value!.TotalCount);
    }

    [Fact]
    public async Task GetMatchReviewQueueQuery_WithUnauthenticatedUser_ReturnsFailure()
    {
        _currentUser.SetupGet(x => x.UserId).Returns((int?)null);
        var handler = new GetMatchReviewQueueQueryHandler(_context, _queries, _currentUser.Object);

        var result = await handler.Handle(new GetMatchReviewQueueQuery(), CancellationToken.None);

        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task GetMatchReviewQueueQuery_WithInvalidPageSize_ReturnsFailure()
    {
        var handler = new GetMatchReviewQueueQueryHandler(_context, _queries, _currentUser.Object);

        var result = await handler.Handle(new GetMatchReviewQueueQuery(Page: 1, PageSize: 0), CancellationToken.None);

        Assert.False(result.IsSuccess);
    }

    // ── ResolveMatchReviewQueueItemCommand ───────────────────────────

    [Fact]
    public async Task ResolveMatchReviewQueueItemCommand_LinksItemAndStampsRevenueEvent()
    {
        var (_, evt, item) = await SeedPendingItemAsync();

        var book = new Book(1, "Trade Winds", "Marcus Ellery");
        book.AssignTenant(1);
        var edition = book.AddEdition(EditionFormat.Paperback, isbn: "9780000000025");
        _context.Add(book);
        await _context.SaveChangesAsync();

        var handler = new ResolveMatchReviewQueueItemCommandHandler(_context, _queries, _currentUser.Object);
        var result = await handler.Handle(new ResolveMatchReviewQueueItemCommand(item.Id, edition.Id), CancellationToken.None);

        Assert.True(result.IsSuccess);

        var reloadedItem = await _context.MatchReviewQueueItems.SingleAsync();
        Assert.Equal(MatchReviewQueueItem.StatusResolved, reloadedItem.Status);
        Assert.Equal(edition.Id, reloadedItem.ResolvedEditionId);
        Assert.Equal(UserId, reloadedItem.ResolvedByUserId);

        var reloadedEvent = await _context.RevenueEvents.SingleAsync(e => e.Id == evt.Id);
        Assert.Equal(edition.Id, reloadedEvent.MatchedEditionId);
    }

    [Fact]
    public async Task ResolveMatchReviewQueueItemCommand_WithUnknownItem_ReturnsFailure()
    {
        var handler = new ResolveMatchReviewQueueItemCommandHandler(_context, _queries, _currentUser.Object);

        var result = await handler.Handle(new ResolveMatchReviewQueueItemCommand(999, 1), CancellationToken.None);

        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task ResolveMatchReviewQueueItemCommand_WithUnknownEdition_ReturnsFailure()
    {
        var (_, _, item) = await SeedPendingItemAsync();
        var handler = new ResolveMatchReviewQueueItemCommandHandler(_context, _queries, _currentUser.Object);

        var result = await handler.Handle(new ResolveMatchReviewQueueItemCommand(item.Id, 999), CancellationToken.None);

        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task ResolveMatchReviewQueueItemCommand_WhenAlreadyResolved_ReturnsFailure_NotException()
    {
        var (_, _, item) = await SeedPendingItemAsync();

        var book = new Book(1, "Trade Winds", "Marcus Ellery");
        book.AssignTenant(1);
        var edition = book.AddEdition(EditionFormat.Paperback, isbn: "9780000000025");
        _context.Add(book);
        await _context.SaveChangesAsync();

        var handler = new ResolveMatchReviewQueueItemCommandHandler(_context, _queries, _currentUser.Object);
        var first = await handler.Handle(new ResolveMatchReviewQueueItemCommand(item.Id, edition.Id), CancellationToken.None);
        Assert.True(first.IsSuccess);

        var second = await handler.Handle(new ResolveMatchReviewQueueItemCommand(item.Id, edition.Id), CancellationToken.None);
        Assert.False(second.IsSuccess);
    }

    // ── DismissMatchReviewQueueItemCommand ───────────────────────────

    [Fact]
    public async Task DismissMatchReviewQueueItemCommand_ClosesItemWithNoMatch()
    {
        var (_, evt, item) = await SeedPendingItemAsync();
        var handler = new DismissMatchReviewQueueItemCommandHandler(_context, _queries, _currentUser.Object);

        var result = await handler.Handle(new DismissMatchReviewQueueItemCommand(item.Id), CancellationToken.None);

        Assert.True(result.IsSuccess);
        var reloadedItem = await _context.MatchReviewQueueItems.SingleAsync();
        Assert.Equal(MatchReviewQueueItem.StatusDismissed, reloadedItem.Status);
        Assert.Equal(UserId, reloadedItem.ResolvedByUserId);

        var reloadedEvent = await _context.RevenueEvents.SingleAsync(e => e.Id == evt.Id);
        Assert.Null(reloadedEvent.MatchedEditionId);
    }

    [Fact]
    public async Task DismissMatchReviewQueueItemCommand_WhenAlreadyDismissed_ReturnsFailure_NotException()
    {
        var (_, _, item) = await SeedPendingItemAsync();
        var handler = new DismissMatchReviewQueueItemCommandHandler(_context, _queries, _currentUser.Object);

        var first = await handler.Handle(new DismissMatchReviewQueueItemCommand(item.Id), CancellationToken.None);
        Assert.True(first.IsSuccess);

        var second = await handler.Handle(new DismissMatchReviewQueueItemCommand(item.Id), CancellationToken.None);
        Assert.False(second.IsSuccess);
    }

    // ── AddEditionToBookCommand ──────────────────────────────────────

    [Fact]
    public async Task AddEditionToBookCommand_AddsEditionToExistingBook()
    {
        var book = new Book(1, "Trade Winds", "Marcus Ellery");
        book.AssignTenant(1);
        _context.Add(book);
        await _context.SaveChangesAsync();

        var handler = new AddEditionToBookCommandHandler(_context, _queries, _currentUser.Object);
        var result = await handler.Handle(new AddEditionToBookCommand(book.Id, EditionFormat.Hardcover, ISBN: "9780000000099"), CancellationToken.None);

        Assert.True(result.IsSuccess);
        var edition = await _context.Editions.SingleAsync();
        Assert.Equal(book.Id, edition.BookId);
        Assert.Equal(EditionFormat.Hardcover, edition.Format);
        Assert.Equal("9780000000099", edition.ISBN);
        Assert.Equal(result.Value, edition.Id);
    }

    [Fact]
    public async Task AddEditionToBookCommand_WithUnknownBook_ReturnsFailure()
    {
        var handler = new AddEditionToBookCommandHandler(_context, _queries, _currentUser.Object);

        var result = await handler.Handle(new AddEditionToBookCommand(999, EditionFormat.Ebook), CancellationToken.None);

        Assert.False(result.IsSuccess);
    }
}
