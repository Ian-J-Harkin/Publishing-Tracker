using PublishingTracker.Application.Common.Interfaces;
using PublishingTracker.Domain.Exceptions;
using PublishingTracker.Infrastructure.Services;
using PublishingTracker.Infrastructure.Services.Statements;
using Xunit;

namespace PublishingTracker.Api.Tests;

/// <summary>
/// R-Phase 1 Epic 1.3b: KdpParserV1 and D2DParserV1, built and tested against the anonymised
/// sample statements under samples/statements/ (ADR 0006).
/// </summary>
public sealed class Phase13StatementParserTests
{
    private const int TenantId = 1;
    private const int ImportJobId = 1;

    private static ICurrencyConverterService CurrencyConverter => new StaticCurrencyConverterService();

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "samples", "statements")))
            dir = dir.Parent;

        if (dir is null)
            throw new InvalidOperationException("Could not locate repo root (samples/statements) from the test output directory.");

        return dir.FullName;
    }

    private static Stream OpenSample(params string[] relativePathParts)
    {
        var path = Path.Combine(FindRepoRoot(), "samples", "statements", Path.Combine(relativePathParts));
        return File.OpenRead(path);
    }

    [Fact]
    public async Task KdpParserV1_ParsesSampleStatement_IntoOneRevenueEventFromTotalEarnings()
    {
        var parser = new KdpParserV1(CurrencyConverter);
        using var stream = OpenSample("kdp", "kdp-prior-month-royalties-sample.xlsx");

        var events = await parser.ParseAsync(TenantId, ImportJobId, stream);

        var evt = Assert.Single(events);
        Assert.Equal("KDP", evt.Source);
        Assert.Equal("Trade Winds: A Caribbean Aviation Thriller", evt.RawTitle);
        Assert.Equal("Marcus  Ellery", evt.RawAuthor);
        Assert.Equal("9780000000025", evt.RawIdentifier);
        Assert.Equal("Amazon.com", evt.PlatformName);
        Assert.Equal("Standard - Paperback", evt.Format);
        Assert.Equal(1, evt.UnitsSold);
        Assert.Equal(0, evt.UnitsReturned);
        Assert.Equal("USD", evt.Currency);
        Assert.Equal(3.65m, evt.NetReceiptsOriginalCurrency);
        Assert.Equal(new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc), evt.PeriodStart);
        Assert.Equal(new DateTime(2026, 9, 30, 0, 0, 0, DateTimeKind.Utc), evt.PeriodEnd);
    }

    [Fact]
    public async Task KdpParserV1_GivenAWorkbookMissingTotalEarningsTab_FailsLoudly()
    {
        var parser = new KdpParserV1(CurrencyConverter);
        using var stream = OpenSample("d2d", "d2d-fy2026-sample.xls");

        await Assert.ThrowsAsync<StatementParseException>(() => parser.ParseAsync(TenantId, ImportJobId, stream));
    }

    [Fact]
    public async Task D2DParserV1_ParsesSampleStatement_IntoOneRevenueEventPerMonthlyTab()
    {
        var parser = new D2DParserV1(CurrencyConverter);
        using var stream = OpenSample("d2d", "d2d-fy2026-sample.xls");

        var events = await parser.ParseAsync(TenantId, ImportJobId, stream);

        Assert.Equal(2, events.Count);

        var january = Assert.Single(events, e => e.PeriodStart == new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal("D2D", january.Source);
        Assert.Equal("Trade Winds", january.RawTitle);
        Assert.Equal("Marcus Ellery", january.RawAuthor);
        Assert.Equal("9780000000025", january.RawIdentifier);
        Assert.Equal("D2D Print", january.PlatformName);
        Assert.Equal(1, january.UnitsSold);
        Assert.Equal(0, january.UnitsReturned);
        Assert.Equal("USD", january.Currency);
        Assert.Equal(2.66m, january.NetReceiptsOriginalCurrency);
        Assert.Equal(new DateTime(2026, 1, 31, 0, 0, 0, DateTimeKind.Utc), january.PeriodEnd);

        var october = Assert.Single(events, e => e.PeriodStart == new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal("D2D Print", october.PlatformName);
        Assert.Equal(2.41m, october.NetReceiptsOriginalCurrency);
    }

    [Fact]
    public async Task D2DParserV1_GivenAWorkbookWithNoMonthlyTabs_FailsLoudly()
    {
        var parser = new D2DParserV1(CurrencyConverter);
        using var stream = OpenSample("kdp", "kdp-prior-month-royalties-sample.xlsx");

        await Assert.ThrowsAsync<StatementParseException>(() => parser.ParseAsync(TenantId, ImportJobId, stream));
    }

    [Fact]
    public async Task StatementParserRegistry_WithBothParsersRegistered_ResolvesEachBySourceAndFormatVersion()
    {
        var kdp = new KdpParserV1(CurrencyConverter);
        var d2d = new D2DParserV1(CurrencyConverter);
        var registry = new StatementParserRegistry([kdp, d2d]);

        Assert.Same(kdp, registry.Resolve("KDP", "v1"));
        Assert.Same(d2d, registry.Resolve("D2D", "v1"));
        Assert.Null(registry.Resolve("KDP", "v2"));
    }
}
