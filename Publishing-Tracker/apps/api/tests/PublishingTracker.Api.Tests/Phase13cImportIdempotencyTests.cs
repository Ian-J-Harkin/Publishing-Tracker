using Microsoft.EntityFrameworkCore;
using Moq;
using PublishingTracker.Application.Common.Interfaces;
using PublishingTracker.Domain.Entities;
using PublishingTracker.Infrastructure.Persistence;
using PublishingTracker.Infrastructure.Services;
using PublishingTracker.Infrastructure.Services.Statements;
using Xunit;

namespace PublishingTracker.Api.Tests;

/// <summary>
/// R-Phase 1 Epic 1.3c: duplicate-content and period-overlap guards, scoped per tenant+source
/// (ADR 0006). Both checks are read-only lookups against already-persisted RawStatementFile /
/// RevenueEvent rows - nothing here is wired into the live upload path yet.
/// </summary>
public sealed class Phase13cImportIdempotencyTests : IDisposable
{
    private readonly PublishingTrackerDbContext _context;
    private readonly ImportIdempotencyChecker _checker;

    private const int TenantId = 1;
    private const int OtherTenantId = 2;

    public Phase13cImportIdempotencyTests()
    {
        var options = new DbContextOptionsBuilder<PublishingTrackerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        var currentUser = new Mock<ICurrentUserService>();
        _context = new PublishingTrackerDbContext(options, currentUser.Object);
        _checker = new ImportIdempotencyChecker(_context, new QueryExecutor());
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private async Task<int> SeedRawFileAsync(int tenantId, string source, string contentHash)
    {
        var job = ImportJob.Create(1, "statement.xlsx");
        job.AssignTenant(tenantId);
        job.DeclareFormat(source, "v1");
        _context.Add(job);
        await _context.SaveChangesAsync();

        var rawFile = RawStatementFile.Create(tenantId, job.Id, "statement.xlsx", $"key-{Guid.NewGuid()}", contentHash, 1024);
        _context.Add(rawFile);
        await _context.SaveChangesAsync();

        return job.Id;
    }

    [Fact]
    public async Task IsDuplicateContentAsync_GivenMatchingHashSameTenantAndSource_ReturnsTrue()
    {
        await SeedRawFileAsync(TenantId, "KDP", "hash-abc");

        var result = await _checker.IsDuplicateContentAsync(TenantId, "KDP", "hash-abc");

        Assert.True(result);
    }

    [Fact]
    public async Task IsDuplicateContentAsync_IsCaseInsensitiveOnSource()
    {
        await SeedRawFileAsync(TenantId, "KDP", "hash-abc");

        var result = await _checker.IsDuplicateContentAsync(TenantId, "kdp", "hash-abc");

        Assert.True(result);
    }

    [Fact]
    public async Task IsDuplicateContentAsync_GivenMatchingHashButDifferentSource_ReturnsFalse()
    {
        await SeedRawFileAsync(TenantId, "KDP", "hash-abc");

        var result = await _checker.IsDuplicateContentAsync(TenantId, "D2D", "hash-abc");

        Assert.False(result);
    }

    [Fact]
    public async Task IsDuplicateContentAsync_GivenMatchingHashButDifferentTenant_ReturnsFalse()
    {
        await SeedRawFileAsync(TenantId, "KDP", "hash-abc");

        var result = await _checker.IsDuplicateContentAsync(OtherTenantId, "KDP", "hash-abc");

        Assert.False(result);
    }

    [Fact]
    public async Task IsDuplicateContentAsync_GivenNoMatchingHash_ReturnsFalse()
    {
        await SeedRawFileAsync(TenantId, "KDP", "hash-abc");

        var result = await _checker.IsDuplicateContentAsync(TenantId, "KDP", "hash-xyz");

        Assert.False(result);
    }

    private async Task SeedRevenueEventAsync(int tenantId, string source, DateTime periodStart, DateTime periodEnd)
    {
        var job = ImportJob.Create(1, "statement.xlsx");
        job.AssignTenant(tenantId);
        _context.Add(job);
        await _context.SaveChangesAsync();

        var revenueEvent = RevenueEvent.Create(
            tenantId: tenantId,
            importJobId: job.Id,
            source: source,
            rawTitle: "Some Title",
            platformName: "Amazon.com",
            periodStart: periodStart,
            periodEnd: periodEnd,
            unitsSold: 1,
            unitsReturned: 0,
            unitsFree: 0,
            currency: "USD",
            netReceiptsOriginalCurrency: 1.00m,
            fxRateApplied: 1.0m,
            fxSource: RevenueEvent.FxSourceEcbProvisional,
            amountType: RevenueEvent.AmountTypeNet);
        _context.Add(revenueEvent);
        await _context.SaveChangesAsync();
    }

    [Fact]
    public async Task HasOverlappingPeriodAsync_GivenAnOverlappingRange_ReturnsTrue()
    {
        await SeedRevenueEventAsync(TenantId, "KDP",
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 9, 30, 0, 0, 0, DateTimeKind.Utc));

        var result = await _checker.HasOverlappingPeriodAsync(TenantId, "KDP",
            new DateTime(2026, 9, 15, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 10, 15, 0, 0, 0, DateTimeKind.Utc));

        Assert.True(result);
    }

    [Fact]
    public async Task HasOverlappingPeriodAsync_GivenANonOverlappingRange_ReturnsFalse()
    {
        await SeedRevenueEventAsync(TenantId, "KDP",
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 9, 30, 0, 0, 0, DateTimeKind.Utc));

        var result = await _checker.HasOverlappingPeriodAsync(TenantId, "KDP",
            new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 10, 31, 0, 0, 0, DateTimeKind.Utc));

        Assert.False(result);
    }

    [Fact]
    public async Task HasOverlappingPeriodAsync_GivenOverlappingRangeButDifferentSource_ReturnsFalse()
    {
        await SeedRevenueEventAsync(TenantId, "KDP",
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 9, 30, 0, 0, 0, DateTimeKind.Utc));

        var result = await _checker.HasOverlappingPeriodAsync(TenantId, "D2D",
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 9, 30, 0, 0, 0, DateTimeKind.Utc));

        Assert.False(result);
    }

    [Fact]
    public async Task HasOverlappingPeriodAsync_GivenOverlappingRangeButDifferentTenant_ReturnsFalse()
    {
        await SeedRevenueEventAsync(TenantId, "KDP",
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 9, 30, 0, 0, 0, DateTimeKind.Utc));

        var result = await _checker.HasOverlappingPeriodAsync(OtherTenantId, "KDP",
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 9, 30, 0, 0, 0, DateTimeKind.Utc));

        Assert.False(result);
    }
}
