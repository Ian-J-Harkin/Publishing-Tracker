using PublishingTracker.Application.Common.Interfaces;
using PublishingTracker.Domain.Entities;
using PublishingTracker.Domain.Exceptions;
using PublishingTracker.Infrastructure.Services;
using Xunit;

namespace PublishingTracker.Api.Tests;

/// <summary>
/// R-Phase 1 Epic 1.3a: scaffolding for the versioned ingestion pipeline (ADR 0006) - the
/// RevenueEvent staging entity and the IStatementParser registry, with no real parsers
/// registered yet. Nothing here touches the existing generic CSV import path.
/// </summary>
public sealed class Phase13StatementParserScaffoldingTests
{
    [Fact]
    public void RevenueEvent_Create_WithValidData_PopulatesFields()
    {
        var periodStart = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var periodEnd = new DateTime(2026, 1, 31, 0, 0, 0, DateTimeKind.Utc);

        var evt = RevenueEvent.Create(
            tenantId: 1,
            importJobId: 42,
            source: "KDP",
            rawTitle: "Trade Winds",
            platformName: "Amazon.com",
            periodStart: periodStart,
            periodEnd: periodEnd,
            unitsSold: 1,
            unitsReturned: 0,
            unitsFree: 0,
            currency: "USD",
            netReceiptsOriginalCurrency: 3.65m,
            fxRateApplied: 1.0m,
            fxSource: RevenueEvent.FxSourceEcbProvisional,
            amountType: RevenueEvent.AmountTypeNet,
            rawAuthor: "Marcus Ellery",
            rawIdentifier: "9780000000025",
            format: "Paperback");

        Assert.Equal(1, evt.TenantId);
        Assert.Equal(42, evt.ImportJobId);
        Assert.Equal("KDP", evt.Source);
        Assert.Equal("Trade Winds", evt.RawTitle);
        Assert.Equal("Amazon.com", evt.PlatformName);
        Assert.Equal("USD", evt.Currency);
        Assert.Equal(3.65m, evt.NetReceiptsOriginalCurrency);
        Assert.Equal("Marcus Ellery", evt.RawAuthor);
        Assert.Equal("9780000000025", evt.RawIdentifier);
        Assert.Equal("Paperback", evt.Format);
    }

    [Theory]
    [InlineData("", "T", "P", "USD")]
    [InlineData("KDP", "", "P", "USD")]
    [InlineData("KDP", "T", "", "USD")]
    [InlineData("KDP", "T", "P", "")]
    public void RevenueEvent_Create_WithMissingRequiredField_Throws(string source, string title, string platform, string currency)
    {
        var start = DateTime.UtcNow;

        Assert.Throws<ArgumentException>(() => RevenueEvent.Create(
            tenantId: 1,
            importJobId: 1,
            source: source,
            rawTitle: title,
            platformName: platform,
            periodStart: start,
            periodEnd: start,
            unitsSold: 0,
            unitsReturned: 0,
            unitsFree: 0,
            currency: currency,
            netReceiptsOriginalCurrency: 0m,
            fxRateApplied: 1.0m,
            fxSource: RevenueEvent.FxSourceEcbProvisional,
            amountType: RevenueEvent.AmountTypeNet));
    }

    [Fact]
    public void RevenueEvent_Create_WithPeriodEndBeforePeriodStart_Throws()
    {
        var start = DateTime.UtcNow;
        var end = start.AddDays(-1);

        Assert.Throws<ArgumentException>(() => RevenueEvent.Create(
            tenantId: 1,
            importJobId: 1,
            source: "KDP",
            rawTitle: "T",
            platformName: "P",
            periodStart: start,
            periodEnd: end,
            unitsSold: 0,
            unitsReturned: 0,
            unitsFree: 0,
            currency: "USD",
            netReceiptsOriginalCurrency: 0m,
            fxRateApplied: 1.0m,
            fxSource: RevenueEvent.FxSourceEcbProvisional,
            amountType: RevenueEvent.AmountTypeNet));
    }

    [Fact]
    public void ImportJob_DeclareFormat_SetsSourceAndFormatVersion()
    {
        var job = ImportJob.Create(userId: 1, fileName: "statement.xlsx");

        job.DeclareFormat("KDP", "v1");

        Assert.Equal("KDP", job.Source);
        Assert.Equal("v1", job.FormatVersion);
    }

    [Fact]
    public void ImportJob_DeclareFormat_CalledTwice_Throws()
    {
        var job = ImportJob.Create(userId: 1, fileName: "statement.xlsx");
        job.DeclareFormat("KDP", "v1");

        Assert.Throws<InvalidDomainStateException>(() => job.DeclareFormat("D2D", "v1"));
    }

    private sealed class FakeParser : IStatementParser
    {
        public FakeParser(string source, string formatVersion)
        {
            Source = source;
            FormatVersion = formatVersion;
        }

        public string Source { get; }
        public string FormatVersion { get; }

        public Task<IReadOnlyList<RevenueEvent>> ParseAsync(int tenantId, int importJobId, Stream content, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RevenueEvent>>([]);
    }

    [Fact]
    public void StatementParserRegistry_Resolve_FindsRegisteredParser_CaseInsensitively()
    {
        var kdp = new FakeParser("KDP", "v1");
        var d2d = new FakeParser("D2D", "v1");
        var registry = new StatementParserRegistry([kdp, d2d]);

        Assert.Same(kdp, registry.Resolve("kdp", "V1"));
        Assert.Same(d2d, registry.Resolve("D2D", "v1"));
    }

    [Fact]
    public void StatementParserRegistry_Resolve_WithNoMatchingParser_ReturnsNull()
    {
        var registry = new StatementParserRegistry([new FakeParser("KDP", "v1")]);

        Assert.Null(registry.Resolve("KDP", "v2"));
        Assert.Null(registry.Resolve("UNKNOWN_SOURCE", "v1"));
    }
}
