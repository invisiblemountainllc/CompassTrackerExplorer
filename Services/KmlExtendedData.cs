using System.Globalization;
using System.Security;
using System.Text;

namespace CompassTrackerExplorer.Services;

/// <summary>
/// Writes the radiosonde metadata carried by exported KML placemarks. Shared
/// by the full database export and the hot-spot export so both produce the
/// same ExtendedData fields.
/// </summary>
public static class KmlExtendedData
{
    public static void AppendRadiosondeData(
        StringBuilder builder,
        StoredRadiosondeReading row,
        DistanceUnit units)
    {
        AppendData(builder, "RadiosondeID", row.RadiosondeId);

        // Google Earth Web rejects <TimeStamp>, so the receive time is carried
        // as ordinary ExtendedData text instead.
        if (row.TimeReceived is { } receivedTime)
        {
            AppendData(builder, "TimeReceived",
                receivedTime.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        }

        var altitudeSuffix = units == DistanceUnit.Miles ? "Ft" : "M";
        AppendData(builder, "PredictedLat", FormatNumber(row.Lat));
        AppendData(builder, "PredictedLon", FormatNumber(row.Lon));
        AppendData(builder, $"PredictedAlt{altitudeSuffix}", FormatAltitude(row.Alt, units));
        AppendData(builder, "LosLat", FormatNumber(row.LosLat));
        AppendData(builder, "LosLon", FormatNumber(row.LosLon));
        AppendData(builder, $"LosAlt{altitudeSuffix}", FormatAltitude(row.LosAlt, units));
        AppendData(builder, "VelH", FormatOneDecimal(row.VelH));
        AppendData(builder, "VelV", FormatOneDecimal(row.VelV));
        AppendData(builder, "Type", row.Type);
        AppendData(builder, "Recovery", FormatBoolean(row.Recovery));

        if (!string.IsNullOrWhiteSpace(row.RecoveredBy))
        {
            AppendData(builder, "RecoveredBy", row.RecoveredBy);
        }

        if (!string.IsNullOrWhiteSpace(row.Notes))
        {
            AppendData(builder, "Notes", row.Notes);
        }

        if (row.Lat is { } lat && row.Lon is { } lon &&
            row.LosLat is { } losLat && row.LosLon is { } losLon)
        {
            // ExtendedData is consumed outside the app, so the field name
            // must state its unit and the value must use feet/meters rather
            // than the miles/kilometers shown elsewhere in the UI.
            var losDistanceMeters = GeoMath.DistanceKilometers(lat, lon, losLat, losLon) * 1000.0;
            var losDistanceValue = units == DistanceUnit.Miles
                ? losDistanceMeters / 0.3048
                : losDistanceMeters;
            var losDistanceName = units == DistanceUnit.Miles
                ? "PredictedToLosFt"
                : "PredictedToLosM";

            AppendData(builder, losDistanceName, FormatOneDecimal(losDistanceValue));
        }
    }

    private static void AppendData(StringBuilder builder, string name, string? value)
    {
        builder.AppendLine($"          <Data name=\"{Escape(name)}\">");
        builder.AppendLine($"            <value>{Escape(value ?? string.Empty)}</value>");
        builder.AppendLine("          </Data>");
    }

    private static string FormatNumber(double? value) =>
        value?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty;

    private static string FormatOneDecimal(double? value) =>
        value?.ToString("0.0", CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>
    /// Altitudes are stored in feet; write them in the unit named by the
    /// ExtendedData field. Imperial values are intentionally left unchanged.
    /// </summary>
    private static string FormatAltitude(double? feet, DistanceUnit units) =>
        FormatOneDecimal(feet is { } value && units == DistanceUnit.Kilometers
            ? value * 0.3048
            : feet);

    private static string FormatBoolean(bool? value) =>
        value is null ? string.Empty : value.Value ? "true" : "false";

    private static string Escape(string value) => SecurityElement.Escape(value) ?? string.Empty;
}
