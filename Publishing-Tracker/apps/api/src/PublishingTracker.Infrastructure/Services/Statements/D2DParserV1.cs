using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using ExcelDataReader;
using PublishingTracker.Application.Common.Interfaces;
using PublishingTracker.Domain.Entities;
using PublishingTracker.Domain.Exceptions;

namespace PublishingTracker.Infrastructure.Services.Statements;

/// <summary>
/// Parses Draft2Digital's royalty workbook (R-Phase 1 Epic 1.3b, ADR 0006), built and tested
/// against the anonymised sample at samples/statements/d2d/.
///
/// D2D's workbook has a "Summary" tab, an annual roll-up tab (e.g. "FY2026"), and one tab per
/// month actually reported (e.g. "2026-01"). This parser reads only the monthly tabs - the
/// annual tab is a sum of them and would double-count if also parsed - and, within each
/// monthly tab, each per-retailer Units/USD column pair except the row's own "Total" pair
/// (itself a sum across retailers, same double-counting reason). D2D nets any returns into
/// those figures already, so there is no separate refunded-units column to read.
/// </summary>
public class D2DParserV1 : IStatementParser
{
    public string Source => "D2D";
    public string FormatVersion => "v1";

    private static readonly Regex MonthlySheetName = new(@"^\d{4}-\d{2}$", RegexOptions.Compiled);

    private readonly ICurrencyConverterService _currencyConverter;

    public D2DParserV1(ICurrencyConverterService currencyConverter)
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

        var monthlySheets = dataSet.Tables.Cast<DataTable>()
            .Where(t => MonthlySheetName.IsMatch(t.TableName))
            .ToList();

        if (monthlySheets.Count == 0)
            throw new StatementParseException("D2D workbook has no monthly tabs (expected sheet names like '2026-01').");

        var events = new List<RevenueEvent>();
        foreach (var sheet in monthlySheets)
            events.AddRange(ParseMonthlySheet(sheet, tenantId, importJobId));

        return Task.FromResult<IReadOnlyList<RevenueEvent>>(events);
    }

    private List<RevenueEvent> ParseMonthlySheet(DataTable sheet, int tenantId, int importJobId)
    {
        if (!DateTime.TryParseExact(sheet.TableName + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month))
            throw new StatementParseException($"D2D tab '{sheet.TableName}' name is not a valid year-month.");

        if (sheet.Rows.Count < 2)
            throw new StatementParseException($"D2D tab '{sheet.TableName}' has no retailer/column header rows.");

        var periodStart = new DateTime(month.Year, month.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var periodEnd = periodStart.AddMonths(1).AddDays(-1);

        var retailerRow = sheet.Rows[0];
        var labelRow = sheet.Rows[1];

        var titleCol = ExcelRowHelpers.FindColumn(labelRow, "Title");
        var ebookIsbnCol = ExcelRowHelpers.FindColumn(labelRow, "Ebook ISBN");
        var paperbackIsbnCol = ExcelRowHelpers.FindColumn(labelRow, "Paperback ISBN");
        var authorCol = ExcelRowHelpers.FindColumn(labelRow, "Primary Author");

        var missing = new List<string>();
        if (titleCol < 0) missing.Add("Title");
        if (ebookIsbnCol < 0) missing.Add("Ebook ISBN");
        if (paperbackIsbnCol < 0) missing.Add("Paperback ISBN");
        if (authorCol < 0) missing.Add("Primary Author");

        if (missing.Count > 0)
            throw new StatementParseException($"D2D tab '{sheet.TableName}' is missing expected column(s): {string.Join(", ", missing)}.");

        // Retailer names sit on the Units column of each (Units, USD) pair, starting after the
        // title/ISBN/author columns; detected dynamically since the retailer list (and its
        // width) varies between monthly tabs as retailers are added or dropped.
        var retailerColumns = new List<(int UnitsCol, int UsdCol, string RetailerName)>();
        for (var c = authorCol + 1; c + 1 < labelRow.Table.Columns.Count; c += 2)
        {
            var unitsLabel = ExcelRowHelpers.GetString(labelRow, c);
            var usdLabel = ExcelRowHelpers.GetString(labelRow, c + 1);
            if (!string.Equals(unitsLabel, "Units", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(usdLabel, "USD", StringComparison.OrdinalIgnoreCase))
                continue;

            var retailerName = ExcelRowHelpers.GetString(retailerRow, c);
            if (string.IsNullOrWhiteSpace(retailerName) || string.Equals(retailerName, "Total", StringComparison.OrdinalIgnoreCase))
                continue;

            retailerColumns.Add((c, c + 1, retailerName));
        }

        var events = new List<RevenueEvent>();
        for (var r = 2; r < sheet.Rows.Count; r++)
        {
            var row = sheet.Rows[r];
            var title = ExcelRowHelpers.GetString(row, titleCol);
            if (string.IsNullOrWhiteSpace(title))
                continue;

            var author = ExcelRowHelpers.GetString(row, authorCol);
            var paperbackIsbn = ExcelRowHelpers.GetString(row, paperbackIsbnCol);
            var ebookIsbn = ExcelRowHelpers.GetString(row, ebookIsbnCol);
            var identifier = !string.IsNullOrWhiteSpace(paperbackIsbn) ? paperbackIsbn : ebookIsbn;

            foreach (var (unitsCol, usdCol, retailerName) in retailerColumns)
            {
                var units = ExcelRowHelpers.GetNumeric(row, unitsCol);
                var usd = ExcelRowHelpers.GetNumeric(row, usdCol);
                if (units == 0 && usd == 0)
                    continue;

                events.Add(RevenueEvent.Create(
                    tenantId: tenantId,
                    importJobId: importJobId,
                    source: Source,
                    rawTitle: title,
                    platformName: retailerName,
                    periodStart: periodStart,
                    periodEnd: periodEnd,
                    unitsSold: (int)units,
                    unitsReturned: 0, // D2D nets returns into the Units/USD figures already (see class remarks).
                    unitsFree: 0,
                    currency: "USD",
                    netReceiptsOriginalCurrency: (decimal)usd,
                    fxRateApplied: _currencyConverter.GetExchangeRate("USD"),
                    fxSource: RevenueEvent.FxSourceEcbProvisional,
                    amountType: RevenueEvent.AmountTypeNet,
                    rawAuthor: author,
                    rawIdentifier: identifier));
            }
        }

        return events;
    }
}
