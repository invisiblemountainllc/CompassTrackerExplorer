using System.Globalization;
using System.Text;

namespace CompassTrackerExplorer.Services;

/// <summary>
/// A single name/value pair from a settings CSV file.
/// </summary>
public sealed record SettingsCsvEntry(string Name, string Value);

/// <summary>
/// Parsed contents of a settings CSV export.
/// </summary>
public sealed record SettingsCsvDocument(
    string? Version,
    IReadOnlyList<SettingsCsvEntry> Entries,
    int SkippedRows);

/// <summary>
/// Result of applying a settings CSV document.
/// </summary>
public sealed record SettingsApplyResult(
    int Applied,
    int Skipped,
    IReadOnlyList<string> Errors);

/// <summary>
/// Exports all persisted app settings to a two-column CSV and restores them
/// by name. The first row records the software version that wrote the file.
/// Distances and altitudes are written in the unit selected at export time;
/// their names include that unit so an import does not depend on the current
/// <see cref="AppSettings.Units"/> setting or on row order in the file.
/// </summary>
public static class SettingsCsvService
{
    public const string VersionSettingName = "Software version";

    private const string ReferenceAltitudeMetersName = "ReferenceAltitudeMeters";
    private const string ReferenceRadiusMilesName = "ReferenceRadiusMiles";
    private const string ReferenceRadiusKilometersName = "ReferenceRadiusKilometers";
    private const string SondeHubDistanceMilesName = "SondeHubDistanceMiles";
    private const string SondeHubDistanceKilometersName = "SondeHubDistanceKilometers";

    /// <summary>
    /// Builds a CSV whose first row is "Software version,&lt;version&gt;" followed
    /// by one row per persisted setting. Derived properties are intentionally
    /// omitted because they can be reconstructed from the exported values.
    /// </summary>
    public static string CreateSettingsCsv()
    {
        var builder = new StringBuilder();
        AppendRow(builder, VersionSettingName, AppInfo.VersionName);

        foreach (var (name, value) in GetSettings())
        {
            AppendRow(builder, name, value);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Parses a settings CSV. The first row is treated as the version record
    /// when its name is <see cref="VersionSettingName"/>; otherwise it is
    /// treated as an ordinary setting and the version is left unknown.
    /// </summary>
    public static SettingsCsvDocument ParseSettingsCsv(string csv)
    {
        var rows = ParseRows(csv ?? string.Empty);
        string? version = null;
        var entries = new List<SettingsCsvEntry>();
        var skipped = 0;

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.Count < 2)
            {
                if (row.Count > 0 && !string.IsNullOrWhiteSpace(row[0]))
                {
                    skipped++;
                }
                continue;
            }

            var name = row[0].Trim();
            var value = row[1];

            if (i == 0 && string.Equals(name, VersionSettingName, StringComparison.OrdinalIgnoreCase))
            {
                version = value.Trim();
                continue;
            }

            if (name.Length == 0)
            {
                skipped++;
                continue;
            }

            entries.Add(new SettingsCsvEntry(name, value));
        }

        return new SettingsCsvDocument(version, entries, skipped);
    }

    /// <summary>
    /// Applies each recognized setting by name. Unknown names and values that
    /// cannot be parsed are skipped and reported rather than aborting the rest.
    /// </summary>
    public static SettingsApplyResult Apply(SettingsCsvDocument document)
    {
        var applied = 0;
        var skipped = 0;
        var errors = new List<string>();

        foreach (var entry in document.Entries)
        {
            var name = entry.Name.Trim();
            if (string.Equals(name, VersionSettingName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (TryApplySetting(name, entry.Value))
            {
                applied++;
            }
            else
            {
                skipped++;
                errors.Add($"{name}: \"{entry.Value}\"");
            }
        }

        return new SettingsApplyResult(applied, skipped, errors);
    }

    private static (string Name, string Value)[] GetSettings()
    {
        var units = AppSettings.Units;
        var altitudeName = units == DistanceUnit.Miles
            ? nameof(AppSettings.ReferenceAltitudeFeet)
            : ReferenceAltitudeMetersName;
        var radiusName = units == DistanceUnit.Miles
            ? ReferenceRadiusMilesName
            : ReferenceRadiusKilometersName;
        var sondeHubDistanceName = units == DistanceUnit.Miles
            ? SondeHubDistanceMilesName
            : SondeHubDistanceKilometersName;

        return
        [
            (nameof(AppSettings.Units), units.ToString()),
            (nameof(AppSettings.MarkerColor), AppSettings.MarkerColor),
            (nameof(AppSettings.KmlShowGeofence), AppSettings.KmlShowGeofence.ToString()),
            (nameof(AppSettings.KmlShowReferenceCircle), AppSettings.KmlShowReferenceCircle.ToString()),
            (nameof(AppSettings.KmlClampToGround), AppSettings.KmlClampToGround.ToString()),
            (nameof(AppSettings.KmlAutoColor), AppSettings.KmlAutoColor.ToString()),
            (nameof(AppSettings.KmlColorField), AppSettings.KmlColorField.ToString()),
            (nameof(AppSettings.KmlColorBinCount), AppSettings.KmlColorBinCount.ToString(CultureInfo.InvariantCulture)),
            (nameof(AppSettings.KmlMarkerScale), AppSettings.KmlMarkerScale.ToString(CultureInfo.InvariantCulture)),
            (nameof(AppSettings.KmlMarkerIcon), AppSettings.KmlMarkerIcon.ToString()),
            (nameof(AppSettings.ReferenceLatitude), FormatDouble(AppSettings.ReferenceLatitude)),
            (nameof(AppSettings.ReferenceLongitude), FormatDouble(AppSettings.ReferenceLongitude)),
            (altitudeName, FormatConvertedDouble(
                AppSettings.ReferenceAltitudeFeet, feet => AppSettings.FromFeet(feet, units))),
            (radiusName, FormatConvertedDouble(
                AppSettings.ReferenceRadiusMeters, meters => AppSettings.FromReferenceMeters(meters, units))),
            (nameof(AppSettings.AlternateReferenceLatitude), FormatDouble(AppSettings.AlternateReferenceLatitude)),
            (nameof(AppSettings.AlternateReferenceLongitude), FormatDouble(AppSettings.AlternateReferenceLongitude)),
            (nameof(AppSettings.UseAlternateReference), AppSettings.UseAlternateReference.ToString()),
            (nameof(AppSettings.SondeHubLatitude), FormatDouble(AppSettings.SondeHubLatitude)),
            (nameof(AppSettings.SondeHubLongitude), FormatDouble(AppSettings.SondeHubLongitude)),
            (sondeHubDistanceName, FormatConvertedDouble(
                AppSettings.SondeHubDistanceMeters, meters => AppSettings.FromMeters(meters, units))),
            (nameof(AppSettings.SondeHubLimit), FormatInt(AppSettings.SondeHubLimit)),
            (nameof(AppSettings.SondeHubFrom), FormatDate(AppSettings.SondeHubFrom)),
            (nameof(AppSettings.SondeHubTo), FormatDate(AppSettings.SondeHubTo))
        ];
    }

    private static bool TryApplySetting(string name, string value)
    {
        switch (name)
        {
            case nameof(AppSettings.Units):
                return TryParseEnum(value, out DistanceUnit units) && Assign(() => AppSettings.Units = units);

            case nameof(AppSettings.MarkerColor):
                AppSettings.MarkerColor = value;
                return true;

            case nameof(AppSettings.KmlShowGeofence):
                return TryParseBool(value, out var showGeofence) && Assign(() => AppSettings.KmlShowGeofence = showGeofence);

            case nameof(AppSettings.KmlShowReferenceCircle):
                return TryParseBool(value, out var showCircle) && Assign(() => AppSettings.KmlShowReferenceCircle = showCircle);

            case nameof(AppSettings.KmlClampToGround):
                return TryParseBool(value, out var clamp) && Assign(() => AppSettings.KmlClampToGround = clamp);

            case nameof(AppSettings.KmlAutoColor):
                return TryParseBool(value, out var autoColor) && Assign(() => AppSettings.KmlAutoColor = autoColor);

            case nameof(AppSettings.KmlColorField):
                return TryParseEnum(value, out KmlColorField field) && Assign(() => AppSettings.KmlColorField = field);

            case nameof(AppSettings.KmlColorBinCount):
                return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var binCount) &&
                    Assign(() => AppSettings.KmlColorBinCount = binCount);

            case nameof(AppSettings.KmlMarkerScale):
                return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var markerScale) &&
                    double.IsFinite(markerScale) &&
                    Assign(() => AppSettings.KmlMarkerScale = markerScale);

            case nameof(AppSettings.KmlMarkerIcon):
                return TryParseEnum(value, out KmlMarkerIcon markerIcon) &&
                    Assign(() => AppSettings.KmlMarkerIcon = markerIcon);

            case nameof(AppSettings.ReferenceLatitude):
                return TryParseNullableDouble(value, out var refLat) && Assign(() => AppSettings.ReferenceLatitude = refLat);

            case nameof(AppSettings.ReferenceLongitude):
                return TryParseNullableDouble(value, out var refLon) && Assign(() => AppSettings.ReferenceLongitude = refLon);

            case nameof(AppSettings.ReferenceAltitudeFeet):
                return TryParseNullableDouble(value, out var refAlt) && Assign(() => AppSettings.ReferenceAltitudeFeet = refAlt);

            case ReferenceAltitudeMetersName:
                return TryParseNullableDouble(value, out var refAltMeters) &&
                    Assign(() => AppSettings.ReferenceAltitudeFeet = refAltMeters is { } meters
                        ? AppSettings.ToFeet(meters, DistanceUnit.Kilometers)
                        : null);

            // Legacy exports stored the canonical meters value under this name.
            case nameof(AppSettings.ReferenceRadiusMeters):
                return TryParseNullableDouble(value, out var refRadius) && Assign(() => AppSettings.ReferenceRadiusMeters = refRadius);

            case ReferenceRadiusMilesName:
                return TryParseNullableDouble(value, out var refRadiusMiles) &&
                    Assign(() => AppSettings.ReferenceRadiusMeters = refRadiusMiles is { } miles
                        ? AppSettings.ToReferenceMeters(miles, DistanceUnit.Miles)
                        : null);

            case ReferenceRadiusKilometersName:
                return TryParseNullableDouble(value, out var refRadiusKilometers) &&
                    Assign(() => AppSettings.ReferenceRadiusMeters = refRadiusKilometers is { } km
                        ? AppSettings.ToReferenceMeters(km, DistanceUnit.Kilometers)
                        : null);

            case nameof(AppSettings.AlternateReferenceLatitude):
                return TryParseNullableDouble(value, out var altLat) && Assign(() => AppSettings.AlternateReferenceLatitude = altLat);

            case nameof(AppSettings.AlternateReferenceLongitude):
                return TryParseNullableDouble(value, out var altLon) && Assign(() => AppSettings.AlternateReferenceLongitude = altLon);

            case nameof(AppSettings.UseAlternateReference):
                return TryParseBool(value, out var useAlternate) && Assign(() => AppSettings.UseAlternateReference = useAlternate);

            case nameof(AppSettings.SondeHubLatitude):
                return TryParseNullableDouble(value, out var hubLat) && Assign(() => AppSettings.SondeHubLatitude = hubLat);

            case nameof(AppSettings.SondeHubLongitude):
                return TryParseNullableDouble(value, out var hubLon) && Assign(() => AppSettings.SondeHubLongitude = hubLon);

            // Legacy exports stored the canonical meters value under this name.
            case nameof(AppSettings.SondeHubDistanceMeters):
                return TryParseNullableDouble(value, out var hubDistance) && Assign(() => AppSettings.SondeHubDistanceMeters = hubDistance);

            case SondeHubDistanceMilesName:
                return TryParseNullableDouble(value, out var hubDistanceMiles) &&
                    Assign(() => AppSettings.SondeHubDistanceMeters = hubDistanceMiles is { } miles
                        ? AppSettings.ToMeters(miles, DistanceUnit.Miles)
                        : null);

            case SondeHubDistanceKilometersName:
                return TryParseNullableDouble(value, out var hubDistanceKilometers) &&
                    Assign(() => AppSettings.SondeHubDistanceMeters = hubDistanceKilometers is { } km
                        ? AppSettings.ToMeters(km, DistanceUnit.Kilometers)
                        : null);

            case nameof(AppSettings.SondeHubLimit):
                return TryParseNullableInt(value, out var hubLimit) && Assign(() => AppSettings.SondeHubLimit = hubLimit);

            case nameof(AppSettings.SondeHubFrom):
                return TryParseNullableDate(value, out var hubFrom) && Assign(() => AppSettings.SondeHubFrom = hubFrom);

            case nameof(AppSettings.SondeHubTo):
                return TryParseNullableDate(value, out var hubTo) && Assign(() => AppSettings.SondeHubTo = hubTo);

            default:
                return false;
        }
    }

    private static bool Assign(Action action)
    {
        action();
        return true;
    }

    private static bool TryParseEnum<T>(string value, out T result) where T : struct, Enum =>
        Enum.TryParse(value.Trim(), ignoreCase: true, out result) && Enum.IsDefined(result);

    private static bool TryParseBool(string value, out bool result) =>
        bool.TryParse(value.Trim(), out result);

    private static bool TryParseNullableDouble(string value, out double? result)
    {
        var text = value.Trim();
        if (text.Length == 0)
        {
            result = null;
            return true;
        }

        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) &&
            !double.IsNaN(parsed) && !double.IsInfinity(parsed))
        {
            result = parsed;
            return true;
        }

        result = null;
        return false;
    }

    private static bool TryParseNullableInt(string value, out int? result)
    {
        var text = value.Trim();
        if (text.Length == 0)
        {
            result = null;
            return true;
        }

        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            result = parsed;
            return true;
        }

        result = null;
        return false;
    }

    private static bool TryParseNullableDate(string value, out DateOnly? result)
    {
        var text = value.Trim();
        if (text.Length == 0)
        {
            result = null;
            return true;
        }

        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            result = parsed;
            return true;
        }

        result = null;
        return false;
    }

    private static string FormatDouble(double? value) =>
        value?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty;

    private static string FormatConvertedDouble(double? value, Func<double, double> convert) =>
        // Ten decimal places is far finer than any setting entered in the UI,
        // and avoids noise such as 100.00000000000001 from meter conversions.
        value is { } number ? FormatDouble(Math.Round(convert(number), 10)) : string.Empty;

    private static string FormatInt(int? value) =>
        value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    private static string FormatDate(DateOnly? value) =>
        value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;

    private static void AppendRow(StringBuilder builder, string name, string value)
    {
        builder.Append(Escape(name));
        builder.Append(',');
        builder.Append(Escape(value));
        builder.AppendLine();
    }

    private static string Escape(string value)
    {
        if (value.IndexOfAny([',', '"', '\r', '\n']) < 0)
        {
            return value;
        }

        return string.Concat("\"", value.Replace("\"", "\"\""), "\"");
    }

    /// <summary>
    /// Minimal RFC 4180 reader for the two-column settings format. Handles
    /// quoted fields, doubled quotes, CRLF/LF line endings, and a leading BOM.
    /// </summary>
    private static List<List<string>> ParseRows(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;

        if (text.StartsWith('\uFEFF'))
        {
            text = text[1..];
        }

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

            switch (c)
            {
                case '"' when field.Length == 0:
                    inQuotes = true;
                    break;
                case ',':
                    row.Add(field.ToString());
                    field.Clear();
                    break;
                case '\r':
                    break;
                case '\n':
                    row.Add(field.ToString());
                    field.Clear();
                    rows.Add(row);
                    row = new List<string>();
                    break;
                default:
                    field.Append(c);
                    break;
            }
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row);
        }

        return rows;
    }
}
