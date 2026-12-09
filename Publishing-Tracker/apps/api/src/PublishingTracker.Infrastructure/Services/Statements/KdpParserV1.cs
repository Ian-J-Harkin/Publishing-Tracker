using System.Data;
using System.Globalization;
using ExcelDataReader;
using PublishingTracker.Application.Common.Interfaces;
using PublishingTracker.Domain.Entities;
using PublishingTracker.Domain.Exceptions;

namespace PublishingTracker.Infrastructure.Services.Statements;

/// <summary>
/// Parses Amazon KDP's "Prior Month Royalties" workbook (R-Phase 1 Epic 1.3b, ADR 0006), built
/// and tested against the anonymised sample at samples/statements/kdp/.
///
/// KDP's real workbook has one tab per format (eBook Royalty, KENP, Paperback Royalty,
/// Hardcover Royalty) plus a "Total Earnings" tab that rolls every format up into one
/// consistent schema for the period. This parser reads only "Total Earnings": it is the one
/// tab guaranteed to cover every format with a single column layout, and parsing the
/// per-format tabs *as well* would double-count the same sales already present there.
/// </summary>
public class KdpParserV1 : IStatementParser
{
    public string Source => "KDP";
    public string FormatVersion => "v1";

    private const string TotalEarningsSheetName = "Total Earnings";

    private readonly ICurrencyConverterService _currencyConverter;

    public KdpParserV1(ICurrencyConverterService currencyConverter)
    {
        _currencyConverter = currencyConverter;
    }

    public Task<IReadOnlyList<RevenueEvent>> ParseAsync(
        int tenantId,
        int importJobId,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        ExcelRowHelpers.EnsureCodePagesRegistered();
        using var reader = ExcelReaderFactory.CreateReader(content);
        var dataSet = reader.AsDataSet();

        DataTable? sheet = null;
        foreach (DataTable table in dataSet.Tables)
        {
            if (string.Equals(table.TableName, TotalEarningsSheetName, StringComparison.OrdinalIgnoreCase))
            {
                sheet = table;
                break;
            }
        }

        if (sheet is null)
            throw new StatementParseException($"KDP workbook has no '{TotalEarningsSheetName}' tab.");

        if (sheet.Rows.Count < 2)
            throw new StatementParseException($"KDP '{TotalEarningsSheetName}' tab has no header/period rows.");

        var periodRow = sheet.Rows[0];
        var periodLabel = ExcelRowHelpers.GetString(periodRow, 0);
        if (!periodLabel.Contains("Sales Period", StringComparison.OrdinalIgnoreCase))
            throw new StatementParseException($"KDP '{TotalEarningsSheetName}' tab's first row is not the expected 'Sales Period' row.");

        var periodValue = ExcelRowHelpers.GetString(periodRow, 1);
        if (!DateTime.TryParseExact(periodValue, "MMMM yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var periodMonth))
            throw new StatementParseException($"Could not parse KDP sales period '{periodValue}' (expected e.g. 'September 2026').");

        var periodStart = new DateTime(periodMonth.Year, periodMonth.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var periodEnd = periodStart.AddMonths(1).AddDays(-1);

        var headerRow = sheet.Rows[1];
        var titleCol = ExcelRowHelpers.FindColumn(headerRow, "Title");
        var authorCol = ExcelRowHelpers.FindColumn(headerRow, "Author");
        var identifierCol = ExcelRowHelpers.FindColumn(headerRow, "ASIN/ISBN", "ASIN", "ISBN");
        var marketplaceCol = ExcelRowHelpers.FindColumn(headerRow, "Marketplace");
        var unitsSoldCol = ExcelRowHelpers.FindColumn(headerRow, "Units Sold");
        var unitsRefundedCol = ExcelRowHelpers.FindColumn(headerRow, "Units Refunded");
        var currencyCol = ExcelRowHelpers.FindColumn(headerRow, "Currency");
        var earningsCol = ExcelRowHelpers.FindColumn(headerRow, "Earnings");
        var formatCol = ExcelRowHelpers.FindColumn(headerRow, "Payout Plan");

        var missing = new List<string>();
        if (titleCol < 0) missing.Add("Title");
        if (authorCol < 0) missing.Add("Author");
        if (identifierCol < 0) missing.Add("ASIN/ISBN");
        if (marketplaceCol < 0) missing.Add("Marketplace");
        if (unitsSoldCol < 0) missing.Add("Units Sold");
        if (unitsRefundedCol < 0) missing.Add("Units Refunded");
        if (currencyCol < 0) missing.Add("Currency");
        if (earningsCol < 0) missing.Add("Earnings");

        if (missing.Count > 0)
            throw new StatementParseException($"KDP '{TotalEarningsSheetName}' tab is missing expected column(s): {string.Join(", ", missing)}.");

        var events = new List<RevenueEvent>();
        for (var r = 2; r < sheet.Rows.Count; r++)
        {
            var row = sheet.Rows[r];
            var title = ExcelRowHelpers.GetString(row, titleCol);
            if (string.IsNullOrWhiteSpace(title))
                continue;

            var currency = ExcelRowHelpers.GetString(row, currencyCol);

            events.Add(RevenueEvent.Create(
                tenantId: tenantId,
                importJobId: importJobId,
                source: Source,
                rawTitle: title,
                platformName: ExcelRowHelpers.GetString(row, marketplaceCol),
                periodStart: periodStart,
                periodEnd: periodEnd,
                unitsSold: (int)ExcelRowHelpers.GetNumeric(row, unitsSoldCol),
                unitsReturned: (int)ExcelRowHelpers.GetNumeric(row, unitsRefundedCol),
                unitsFree: 0, // KDP's Total Earnings tab reports no separate free/promotional unit count.
                currency: currency,
                netReceiptsOriginalCurrency: (decimal)ExcelRowHelpers.GetNumeric(row, earningsCol),
                fxRateApplied: _currencyConverter.GetExchangeRate(currency),
                fxSource: RevenueEvent.FxSourceEcbProvisional,
                amountType: RevenueEvent.AmountTypeNet,
                rawAuthor: ExcelRowHelpers.GetString(row, authorCol),
                rawIdentifier: ExcelRowHelpers.GetString(row, identifierCol),
                format: formatCol >= 0 ? ExcelRowHelpers.GetString(row, formatCol) : null));
        }

        return Task.FromResult<IReadOnlyList<RevenueEvent>>(events);
    }
}
