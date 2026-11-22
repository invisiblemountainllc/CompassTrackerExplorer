using System.Globalization;
using System.Text;

namespace CompassTrackerExplorer.Services;

/// <summary>
/// Result of generating a CSV document.
/// </summary>
public sealed record CsvExportResult(string Csv, int ExportedRows);

/// <summary>
/// Writes stored radiosonde rows as a comma-separated file using the same
/// columns the importer reads, so an exported file can be imported again.
/// </summary>
public static class CsvExportService
{
    /// <summary>
    /// Column order used by the importer, including the optional detail columns.
    /// </summary>
    private static readonly string[] Headers =
    [
        "RadiosondeID",
        "Recovery",
        "Lat",
        "Lon",
        "Alt",
        "TimeReceived",
        "LOS_Lat",
        "LOS_Lon",
        "LOS_Alt",
        "Vel_H",
        "Vel_V",
        "Type",
        "RecoveredBy",
        "Notes",
        "Favorites",
        "MarkDelete"
    ];

    public static CsvExportResult CreateCsv(IReadOnlyList<StoredRadiosondeReading> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var builder = new StringBuilder();
        builder.AppendLine(string.Join(',', Headers));

        foreach (var row in rows)
        {
            builder
                .Append(Escape(row.RadiosondeId)).Append(',')
                .Append(FormatBoolean(row.Recovery)).Append(',')
                .Append(FormatDouble(row.Lat)).Append(',')
                .Append(FormatDouble(row.Lon)).Append(',')
                .Append(FormatDouble(row.Alt)).Append(',')
                .Append(FormatTimestamp(row.TimeReceived)).Append(',')
                .Append(FormatDouble(row.LosLat)).Append(',')
                .Append(FormatDouble(row.LosLon)).Append(',')
                .Append(FormatDouble(row.LosAlt)).Append(',')
                .Append(FormatDouble(row.VelH)).Append(',')
                .Append(FormatDouble(row.VelV)).Append(',')
                .Append(Escape(row.Type ?? string.Empty)).Append(',')
                .Append(Escape(row.RecoveredBy ?? string.Empty)).Append(',')
                .Append(Escape(row.Notes ?? string.Empty)).Append(',')
                .Append(FormatBoolean(row.Favorites)).Append(',')
                .Append(FormatBoolean(row.MarkDelete))
                .AppendLine();
        }

        return new CsvExportResult(builder.ToString(), rows.Count);
    }

    private static string FormatDouble(double? value) =>
        value?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty;

    private static string FormatTimestamp(DateTimeOffset? value) =>
        value?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty;

    private static string FormatBoolean(bool? value) =>
        value is null ? string.Empty : value.Value ? "True" : "False";

    /// <summary>
    /// Quotes a field when it contains a comma, quote, or line break, using the
    /// RFC 4180 convention the importer understands.
    /// </summary>
    private static string Escape(string value)
    {
        if (value.IndexOfAny([',', '"', '\r', '\n']) < 0)
        {
            return value;
        }

        return string.Concat("\"", value.Replace("\"", "\"\""), "\"");
    }
}
