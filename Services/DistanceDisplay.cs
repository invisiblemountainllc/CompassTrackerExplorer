using System.Globalization;

namespace CompassTrackerExplorer.Services;

/// <summary>
/// Formats the distance from a reference position for display in a table row.
/// Kept independent of <see cref="AppSettings"/> so it can be tested without
/// package identity; the caller supplies the active reference and distance unit.
/// </summary>
public static class DistanceDisplay
{
    /// <summary>
    /// Returns the great-circle distance in kilometers, or null when either
    /// position is unusable. Kept separate from formatting so sorting can use
    /// the same distance value shown in the column.
    /// </summary>
    public static double? DistanceKilometers(
        double? latitude,
        double? longitude,
        GeoPoint? reference)
    {
        if (latitude is not { } lat ||
            longitude is not { } lon ||
            reference is not { } center ||
            double.IsNaN(lat) || double.IsNaN(lon) ||
            double.IsInfinity(lat) || double.IsInfinity(lon))
        {
            return null;
        }

        return GeoMath.DistanceKilometers(center.Latitude, center.Longitude, lat, lon);
    }

    /// <summary>
    /// Returns an empty string when either position is unknown, so the requested
    /// blank column is shown instead of a misleading distance value.
    /// </summary>
    public static string Format(
        double? latitude,
        double? longitude,
        GeoPoint? reference,
        DistanceUnit units)
    {
        var kilometers = DistanceKilometers(latitude, longitude, reference);
        if (kilometers is not { } distance)
        {
            return string.Empty;
        }

        var value = units == DistanceUnit.Miles ? distance / 1.609344 : distance;
        var label = units == DistanceUnit.Miles ? "mi" : "km";
        return $"{value:0.##} {label}";
    }
}
