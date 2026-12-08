using System.Data;
using System.Globalization;
using System.Text;

namespace PublishingTracker.Infrastructure.Services.Statements;

/// <summary>Small helpers for reading <see cref="DataRow"/> cells from an ExcelDataReader DataTable.</summary>
internal static class ExcelRowHelpers
{
    private static bool _codePagesRegistered;

    /// <summary>
    /// Legacy .xls files can use codepage-compressed strings that ExcelDataReader needs this
    /// provider for; our own anonymised samples are Unicode already, but a real customer's .xls
    /// may not be. Must be called before <c>ExcelReaderFactory.CreateReader</c> - triggering it
    /// via a static constructor isn't enough, since nothing else in this class is touched first.
    /// </summary>
    public static void EnsureCodePagesRegistered()
    {
        if (_codePagesRegistered)
            return;

        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }
        catch (InvalidOperationException)
        {
        }

        _codePagesRegistered = true;
    }

    public static string GetString(DataRow row, int columnIndex)
    {
        if (columnIndex < 0 || columnIndex >= row.Table.Columns.Count)
            return string.Empty;

        var value = row[columnIndex];
        return value is null or DBNull ? string.Empty : value.ToString()?.Trim() ?? string.Empty;
    }

    public static double GetNumeric(DataRow row, int columnIndex)
    {
        if (columnIndex < 0 || columnIndex >= row.Table.Columns.Count)
            return 0;

        var value = row[columnIndex];
        if (value is null or DBNull)
            return 0;
        if (value is double d)
            return d;

        return double.TryParse(value.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
    }

    /// <summary>Finds a header row's column index by exact (trimmed, case-insensitive) name, or -1.</summary>
    public static int FindColumn(DataRow headerRow, string columnName)
    {
        for (var c = 0; c < headerRow.Table.Columns.Count; c++)
        {
            if (string.Equals(GetString(headerRow, c), columnName, StringComparison.OrdinalIgnoreCase))
                return c;
        }

        return -1;
    }

    /// <summary>Finds a header row's column index matching the first of several candidate names, or -1.</summary>
    public static int FindColumn(DataRow headerRow, params string[] candidateNames)
    {
        foreach (var name in candidateNames)
        {
            var index = FindColumn(headerRow, name);
            if (index >= 0)
                return index;
        }

        return -1;
    }
}
