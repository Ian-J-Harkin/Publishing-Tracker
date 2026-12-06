using Microsoft.EntityFrameworkCore;
using PublishingTracker.Application.Books.Queries;
using PublishingTracker.Application.Common.Dtos;
using PublishingTracker.Application.Dashboard.Queries;
using PublishingTracker.Application.Interfaces;
using PublishingTracker.Application.Sales.Queries;
using PublishingTracker.Domain.Entities;
using PublishingTracker.Infrastructure.Persistence;
using PublishingTracker.Infrastructure.Persistence.Repositories;
using Xunit;

namespace PublishingTracker.Api.Tests;

// ── R-Phase 0, Epic 0.1: characterization tests for the previously-untested
// sales/reporting query handlers, so the Ledger build in R-Phase 2+ can't
// silently change the existing dashboard's behavior. ─────────────────────

public sealed class GetSalesSummaryQueryHandlerTests : IDisposable
{
    private readonly PublishingTrackerDbContext _context;

    public GetSalesSummaryQueryHandlerTests()
    {
        _context = new PublishingTrackerDbContext(
            new DbContextOptionsBuilder<PublishingTrackerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private async Task<(Book Book, Platform Platform)> SeedOwnedBookAsync(int userId)
    {
        var platform = Platform.Create("Kindle Direct", null, 0.30m);
        _context.Platforms.Add(platform);
        var book = new Book(userId, "Title", "Author");
        _context.Books.Add(book);
        await _context.SaveChangesAsync();
        return (book, platform);
    }

    [Fact]
    public async Task Handle_WithNoAuthenticatedUser_ReturnsFailure()
    {
        var handler = new GetSalesSummaryQueryHandler(_context, new QueryExecutor(), new FakeCurrentUserService { UserId = null });

        var result = await handler.Handle(new GetSalesSummaryQuery(null, null), CancellationToken.None);

        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task Handle_WithNoSales_ReturnsZeroedSummaryWithoutDivideByZero()
    {
        var (_, _) = await SeedOwnedBookAsync(userId: 1);
        var handler = new GetSalesSummaryQueryHandler(_context, new QueryExecutor(), new FakeCurrentUserService { UserId = 1 });

        var result = await handler.Handle(new GetSalesSummaryQuery(null, null), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, result.Value!.SalesCount);
        Assert.Equal(0m, result.Value.TotalRevenue);
        Assert.Equal(0m, result.Value.AverageRoyalty);
    }

    [Fact]
    public async Task Handle_AggregatesOnlyTheCallingUsersSales()
    {
        var (bookA, platform) = await SeedOwnedBookAsync(userId: 1);
        var (bookB, _) = await SeedOwnedBookAsync(userId: 2);

        _context.Sales.Add(Sale.Create(bookA.Id, platform.Id, DateTime.UtcNow, quantity: 10, unitPrice: 9.99m, royalty: 2.00m, platformCommissionRate: 0.3m));
        _context.Sales.Add(Sale.Create(bookA.Id, platform.Id, DateTime.UtcNow, quantity: 5, unitPrice: 9.99m, royalty: 3.00m, platformCommissionRate: 0.3m));
        _context.Sales.Add(Sale.Create(bookB.Id, platform.Id, DateTime.UtcNow, quantity: 100, unitPrice: 9.99m, royalty: 50.00m, platformCommissionRate: 0.3m));
        await _context.SaveChangesAsync();

        var handler = new GetSalesSummaryQueryHandler(_context, new QueryExecutor(), new FakeCurrentUserService { UserId = 1 });
        var result = await handler.Handle(new GetSalesSummaryQuery(null, null), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Value!.SalesCount);
        Assert.Equal(10 * 2.00m + 5 * 3.00m, result.Value.TotalRevenue);
        Assert.Equal(15, result.Value.TotalUnitsSold);
        // AverageRoyalty averages BaseCurrencyRoyalty (per-unit royalty x exchange rate), not revenue.
        Assert.Equal((2.00m + 3.00m) / 2, result.Value.AverageRoyalty);
    }

    [Fact]
    public async Task Handle_WithDateRange_ExcludesSalesOutsideIt()
    {
        var (book, platform) = await SeedOwnedBookAsync(userId: 1);
        _context.Sales.Add(Sale.Create(book.Id, platform.Id, new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc), quantity: 1, unitPrice: 9.99m, royalty: 2.00m, platformCommissionRate: 0.3m));
        _context.Sales.Add(Sale.Create(book.Id, platform.Id, new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc), quantity: 1, unitPrice: 9.99m, royalty: 2.00m, platformCommissionRate: 0.3m));
        await _context.SaveChangesAsync();

        var handler = new GetSalesSummaryQueryHandler(_context, new QueryExecutor(), new FakeCurrentUserService { UserId = 1 });
        var result = await handler.Handle(
            new GetSalesSummaryQuery(new DateTime(2026, 1, 1), new DateTime(2026, 2, 1)), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.Value!.SalesCount);
    }
}

public sealed class GetBookPerformanceQueryHandlerTests : IDisposable
{
    private readonly PublishingTrackerDbContext _context;
    private readonly GetBookPerformanceQueryHandler _handler;

    public GetBookPerformanceQueryHandlerTests()
    {
        _context = new PublishingTrackerDbContext(
            new DbContextOptionsBuilder<PublishingTrackerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _handler = new GetBookPerformanceQueryHandler(
            new Repository<Book>(_context), new Repository<Sale>(_context), new QueryExecutor(), new FakeCurrentUserService { UserId = 1 });
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    [Fact]
    public async Task Handle_UnknownBookId_ReturnsFailure()
    {
        var result = await _handler.Handle(new GetBookPerformanceQuery(999), CancellationToken.None);

        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task Handle_BookOwnedByAnotherUser_ReturnsFailure()
    {
        var book = new Book(userId: 2, "Someone Else's Book", "Author");
        _context.Books.Add(book);
        await _context.SaveChangesAsync();

        var result = await _handler.Handle(new GetBookPerformanceQuery(book.Id), CancellationToken.None);

        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task Handle_GroupsRevenueByPlatformAndCurrency()
    {
        var book = new Book(userId: 1, "My Book", "Author");
        var kdp = Platform.Create("Kindle Direct", null, 0.30m);
        var d2d = Platform.Create("Draft2Digital", null, 0.15m);
        _context.Books.Add(book);
        _context.Platforms.AddRange(kdp, d2d);
        await _context.SaveChangesAsync();

        _context.Sales.Add(Sale.Create(book.Id, kdp.Id, DateTime.UtcNow, quantity: 10, unitPrice: 9.99m, royalty: 2.00m, platformCommissionRate: 0.3m, currency: "USD", revenue: 20.00m));
        _context.Sales.Add(Sale.Create(book.Id, kdp.Id, DateTime.UtcNow, quantity: 5, unitPrice: 9.99m, royalty: 2.00m, platformCommissionRate: 0.3m, currency: "USD", revenue: 10.00m));
        _context.Sales.Add(Sale.Create(book.Id, d2d.Id, DateTime.UtcNow, quantity: 3, unitPrice: 9.99m, royalty: 2.00m, platformCommissionRate: 0.15m, currency: "EUR", revenue: 6.00m));
        await _context.SaveChangesAsync();

        var result = await _handler.Handle(new GetBookPerformanceQuery(book.Id), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Value!.Count);
        var kdpUsd = result.Value.Single(d => d.PlatformName == "Kindle Direct" && d.Currency == "USD");
        Assert.Equal(30.00m, kdpUsd.TotalRevenue);
        var d2dEur = result.Value.Single(d => d.PlatformName == "Draft2Digital" && d.Currency == "EUR");
        Assert.Equal(6.00m, d2dEur.TotalRevenue);
    }
}

public sealed class GetDashboardDataQueryHandlerTests : IDisposable
{
    private readonly PublishingTrackerDbContext _context;
    private readonly GetDashboardDataQueryHandler _handler;

    public GetDashboardDataQueryHandlerTests()
    {
        _context = new PublishingTrackerDbContext(
            new DbContextOptionsBuilder<PublishingTrackerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _handler = new GetDashboardDataQueryHandler(_context, new QueryExecutor());
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    [Fact]
    public async Task Handle_ScopesSummaryAndTotalsToTheRequestedUserOnly()
    {
        var kdp = Platform.Create("Kindle Direct", null, 0.30m);
        var bestSeller = new Book(userId: 1, "Best Seller", "Author A");
        var otherUsersBook = new Book(userId: 2, "Not Mine", "Author B");
        _context.Platforms.Add(kdp);
        _context.Books.AddRange(bestSeller, otherUsersBook);
        await _context.SaveChangesAsync();

        _context.Sales.Add(Sale.Create(bestSeller.Id, kdp.Id, DateTime.UtcNow, quantity: 10, unitPrice: 9.99m, royalty: 2.00m, platformCommissionRate: 0.3m, currency: "USD"));
        _context.Sales.Add(Sale.Create(otherUsersBook.Id, kdp.Id, DateTime.UtcNow, quantity: 999, unitPrice: 9.99m, royalty: 2.00m, platformCommissionRate: 0.3m, currency: "USD"));
        await _context.SaveChangesAsync();

        var result = await _handler.Handle(new GetDashboardDataQuery(1), CancellationToken.None);

        Assert.Equal(1, result.Summary.TotalBooksPublished);
        Assert.Equal(1, result.Summary.TotalSalesTransactions);
        Assert.Equal("Best Seller", result.Summary.TopPerformingBook);
        Assert.Equal("Kindle Direct", result.Summary.TopPerformingPlatform);
        Assert.Single(result.Summary.RevenueByCurrency);
        Assert.Equal("USD", result.Summary.RevenueByCurrency[0].Currency);
        Assert.Equal(20.00m, result.Summary.RevenueByCurrency[0].TotalAmount);
    }

    [Fact]
    public async Task Handle_WithNoSales_ReturnsNAForTopPerformers()
    {
        var book = new Book(userId: 1, "Unsold Book", "Author");
        _context.Books.Add(book);
        await _context.SaveChangesAsync();

        var result = await _handler.Handle(new GetDashboardDataQuery(1), CancellationToken.None);

        Assert.Equal("N/A", result.Summary.TopPerformingBook);
        Assert.Equal("N/A", result.Summary.TopPerformingPlatform);
        Assert.Equal(0, result.Summary.TotalSalesTransactions);
    }

    [Fact]
    public async Task Handle_ComputesYearOverYearRevenueGrowth()
    {
        var kdp = Platform.Create("Kindle Direct", null, 0.30m);
        var book = new Book(userId: 1, "Book", "Author");
        _context.Platforms.Add(kdp);
        _context.Books.Add(book);
        await _context.SaveChangesAsync();

        var currentYear = DateTime.UtcNow.Year;
        _context.Sales.Add(Sale.Create(book.Id, kdp.Id, new DateTime(currentYear, 3, 1, 0, 0, 0, DateTimeKind.Utc), quantity: 1, unitPrice: 9.99m, royalty: 2.00m, platformCommissionRate: 0.3m, revenue: 150.00m));
        _context.Sales.Add(Sale.Create(book.Id, kdp.Id, new DateTime(currentYear - 1, 3, 1, 0, 0, 0, DateTimeKind.Utc), quantity: 1, unitPrice: 9.99m, royalty: 2.00m, platformCommissionRate: 0.3m, revenue: 100.00m));
        await _context.SaveChangesAsync();

        var result = await _handler.Handle(new GetDashboardDataQuery(1), CancellationToken.None);

        Assert.Equal(150.00m, GetProp<decimal>(result.YoY, "currentYearRevenue"));
        Assert.Equal(100.00m, GetProp<decimal>(result.YoY, "lastYearRevenue"));
        Assert.Equal(0.5, GetProp<double>(result.YoY, "growth"));
    }

    [Fact]
    public async Task Handle_WithNoPriorYearRevenue_ReportsZeroGrowthInsteadOfDividingByZero()
    {
        var kdp = Platform.Create("Kindle Direct", null, 0.30m);
        var book = new Book(userId: 1, "Book", "Author");
        _context.Platforms.Add(kdp);
        _context.Books.Add(book);
        await _context.SaveChangesAsync();

        _context.Sales.Add(Sale.Create(book.Id, kdp.Id, DateTime.UtcNow, quantity: 1, unitPrice: 9.99m, royalty: 2.00m, platformCommissionRate: 0.3m, revenue: 150.00m));
        await _context.SaveChangesAsync();

        var result = await _handler.Handle(new GetDashboardDataQuery(1), CancellationToken.None);

        Assert.Equal(0.0, GetProp<double>(result.YoY, "growth"));
    }

    [Fact]
    public async Task Handle_GroupsSeasonalRevenueByCalendarMonth()
    {
        var kdp = Platform.Create("Kindle Direct", null, 0.30m);
        var book = new Book(userId: 1, "Book", "Author");
        _context.Platforms.Add(kdp);
        _context.Books.Add(book);
        await _context.SaveChangesAsync();

        var currentYear = DateTime.UtcNow.Year;
        _context.Sales.Add(Sale.Create(book.Id, kdp.Id, new DateTime(currentYear, 1, 10, 0, 0, 0, DateTimeKind.Utc), quantity: 1, unitPrice: 9.99m, royalty: 2.00m, platformCommissionRate: 0.3m, revenue: 40.00m));
        _context.Sales.Add(Sale.Create(book.Id, kdp.Id, new DateTime(currentYear, 1, 20, 0, 0, 0, DateTimeKind.Utc), quantity: 1, unitPrice: 9.99m, royalty: 2.00m, platformCommissionRate: 0.3m, revenue: 60.00m));
        _context.Sales.Add(Sale.Create(book.Id, kdp.Id, new DateTime(currentYear, 3, 5, 0, 0, 0, DateTimeKind.Utc), quantity: 1, unitPrice: 9.99m, royalty: 2.00m, platformCommissionRate: 0.3m, revenue: 25.00m));
        await _context.SaveChangesAsync();

        var result = await _handler.Handle(new GetDashboardDataQuery(1), CancellationToken.None);

        var seasonal = ((IEnumerable<object>)result.Seasonal).ToList();
        Assert.Equal(2, seasonal.Count);
        Assert.Equal(1, GetProp<int>(seasonal[0], "Month"));
        Assert.Equal(100.00m, GetProp<decimal>(seasonal[0], "TotalRevenue"));
        Assert.Equal(3, GetProp<int>(seasonal[1], "Month"));
        Assert.Equal(25.00m, GetProp<decimal>(seasonal[1], "TotalRevenue"));
    }

    /// <summary>
    /// The handler returns anonymous types as `dynamic`; the DLR can't bind to an internal
    /// anonymous type's members across assemblies, so reflection is used instead of `dynamic`.
    /// </summary>
    private static T GetProp<T>(object source, string propertyName) =>
        (T)source.GetType().GetProperty(propertyName)!.GetValue(source)!;
}
