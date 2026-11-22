using System.Globalization;
using System.Text;

namespace CompassTrackerExplorer.Services;

/// <summary>
/// Result of parsing a radiosonde CSV export.
/// </summary>
public sealed record CsvParseResult(
    IReadOnlyList<RadiosondeReading> Readings,
    int SkippedRows,
    IReadOnlyList<string> Errors);

/// <summary>
/// Parses comma-separated radiosonde exports, including optional quoted
/// fields and RFC 4180 escaped quotes.
/// </summary>
public static class RadiosondeCsvParser
{
    private const char Delimiter = ',';
    private const int MaxReportedErrors = 10;

    public static CsvParseResult Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        text = text.TrimStart('\uFEFF');
        if (string.IsNullOrWhiteSpace(text))
        {
            return new CsvParseResult([], 0, []);
        }

        var rows = ParseRows(text);
        if (rows.Count == 0)
        {
            return new CsvParseResult([], 0, []);
        }

        var header = rows[0].Select(NormalizeHeader).ToList();

        var idIndex = FindColumn(header, "radiosondeid", "sondeid", "id");
        if (idIndex < 0)
        {
            if (rows[0].Count == 1 && rows[0][0].Contains('\t'))
            {
                throw new InvalidDataException(
                    "The file appears to be tab-separated. Export it as a comma-separated CSV and try again.");
            }

            throw new InvalidDataException(
                "The file is missing the required 'RadiosondeID' column in its header row.");
        }

        var recoveryIndex = FindColumn(header, "recovery");
        var latIndex = FindColumn(header, "lat", "latitude");
        var lonIndex = FindColumn(header, "lon", "longitude");
        var altIndex = FindColumn(header, "alt", "altitude");
        var timeIndex = FindColumn(header, "timereceived", "time", "timestamp");
        var losLatIndex = FindColumn(header, "loslat");
        var losLonIndex = FindColumn(header, "loslon");
        var losAltIndex = FindColumn(header, "losalt");
        var velHIndex = FindColumn(header, "velh");
        var velVIndex = FindColumn(header, "velv");
        var typeIndex = FindColumn(header, "type");
        var recoveredByIndex = FindColumn(header, "recoveredby");
        var notesIndex = FindColumn(header, "notes", "description");
        var favoritesIndex = FindColumn(header, "favorites");
        var markDeleteIndex = FindColumn(header, "markdelete");

        var readings = new List<RadiosondeReading>(rows.Count - 1);
        var errors = new List<string>();
        var skippedRows = 0;

        for (var rowIndex = 1; rowIndex < rows.Count; rowIndex++)
        {
            var row = rows[rowIndex];
            try
            {
                if (row.Count != header.Count)
                {
                    throw new FormatException(
                        $"expected {header.Count} columns but found {row.Count}.");
                }

                var id = Get(row, idIndex)?.Trim();
                if (string.IsNullOrEmpty(id))
                {
                    throw new FormatException("RadiosondeID is empty.");
                }

                readings.Add(new RadiosondeReading(
                    id,
                    ParseNullableBoolean(Get(row, recoveryIndex)),
                    ParseNullableDouble(Get(row, latIndex), "Lat"),
                    ParseNullableDouble(Get(row, lonIndex), "Lon"),
                    ParseNullableDouble(Get(row, altIndex), "Alt"),
                    ParseNullableTimestamp(Get(row, timeIndex), "TimeReceived"),
                    ParseNullableDouble(Get(row, losLatIndex), "LOS_Lat"),
                    ParseNullableDouble(Get(row, losLonIndex), "LOS_Lon"),
                    ParseNullableDouble(Get(row, losAltIndex), "LOS_Alt"),
                    ParseNullableDouble(Get(row, velHIndex), "Vel_H"),
                    ParseNullableDouble(Get(row, velVIndex), "Vel_V"),
                    NullIfEmpty(Get(row, typeIndex)),
                    NullIfEmpty(Get(row, recoveredByIndex)),
                    NullIfEmpty(Get(row, notesIndex)),
                    ParseBoolean(Get(row, favoritesIndex)),
                    ParseBoolean(Get(row, markDeleteIndex))));
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                skippedRows++;
                if (errors.Count < MaxReportedErrors)
                {
                    errors.Add($"Row {rowIndex + 1}: {ex.Message}");
                }
            }
        }

        return new CsvParseResult(readings, skippedRows, errors);
    }

    private static List<List<string>> ParseRows(string text)
    {
        var rows = new List<List<string>>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];

            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(c);
                }

                continue;
            }

            if (c == '"')
            {
                inQuotes = true;
            }
            else if (c == Delimiter)
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else if (c == '\n')
            {
                fields.Add(field.ToString());
                field.Clear();
                rows.Add(fields);
                fields = [];
            }
            else if (c != '\r')
            {
                field.Append(c);
            }
        }

        if (field.Length > 0 || fields.Count > 0)
        {
            fields.Add(field.ToString());
            rows.Add(fields);
        }

        rows.RemoveAll(row => row.All(string.IsNullOrWhiteSpace));
        return rows;
    }

    private static string NormalizeHeader(string value) =>
        new string(value.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    private static int FindColumn(List<string> header, params string[] names)
    {
        foreach (var name in names)
        {
            var index = header.IndexOf(name);
            if (index >= 0)
            {
                return index;
            }
        }

        return -1;
    }

    private static string? Get(List<string> row, int index) =>
        index >= 0 && index < row.Count ? row[index].Trim() : null;

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) || value.Equals("null", StringComparison.OrdinalIgnoreCase)
            ? null
            : value;

    private static bool ParseBoolean(string? value) => ParseNullableBoolean(value) ?? false;

    private static bool? ParseNullableBoolean(string? value)
    {
        value = NullIfEmpty(value);
        if (value is null)
        {
            return null;
        }

        if (bool.TryParse(value, out var result))
        {
            return result;
        }

        return value switch
        {
            "1" => true,
            "0" => false,
            _ => throw new FormatException($"'{value}' is not a valid boolean value.")
        };
    }

    private static double? ParseNullableDouble(string? value, string column)
    {
        value = NullIfEmpty(value);
        if (value is null)
        {
            return null;
        }

        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result))
        {
            return result;
        }

        throw new FormatException($"'{value}' is not a valid number for {column}.");
    }

    private static DateTimeOffset? ParseNullableTimestamp(string? value, string column)
    {
        value = NullIfEmpty(value);
        if (value is null)
        {
            return null;
        }

        if (DateTimeOffset.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var result))
        {
            return result;
        }

        throw new FormatException($"'{value}' is not a valid timestamp for {column}.");
    }
}
