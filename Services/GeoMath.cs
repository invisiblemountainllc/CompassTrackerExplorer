namespace CompassTrackerExplorer.Services;

/// <summary>
/// A distance filter around a user-supplied position.
/// </summary>
public sealed record GeoFilter(double CenterLatitude, double CenterLongitude, double RadiusKilometers);

/// <summary>
/// Great-circle distance helpers.
/// </summary>
public static class GeoMath
{
    private const double EarthRadiusKilometers = 6371.0088;
    private const double KilometersPerDegreeLatitude = 111.32;

    public static double DistanceKilometers(
        double latitude1,
        double longitude1,
        double latitude2,
        double longitude2)
    {
        var lat1 = DegreesToRadians(latitude1);
        var lat2 = DegreesToRadians(latitude2);
        var deltaLat = DegreesToRadians(latitude2 - latitude1);
        var deltaLon = DegreesToRadians(longitude2 - longitude1);

        var a = Math.Pow(Math.Sin(deltaLat / 2), 2)
                + Math.Cos(lat1) * Math.Cos(lat2) * Math.Pow(Math.Sin(deltaLon / 2), 2);

        return 2 * EarthRadiusKilometers * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    /// <summary>
    /// Cheap latitude/longitude bounds used to pre-filter the database.
    /// The caller still applies the exact great-circle distance afterwards.
    /// </summary>
    public static (double MinLat, double MaxLat, double MinLon, double MaxLon) GetBoundingBox(GeoFilter filter)
    {
        var latitudeDelta = filter.RadiusKilometers / KilometersPerDegreeLatitude;
        var minLat = Math.Max(-90, filter.CenterLatitude - latitudeDelta);
        var maxLat = Math.Min(90, filter.CenterLatitude + latitudeDelta);

        var cosLatitude = Math.Max(Math.Cos(DegreesToRadians(filter.CenterLatitude)), 0.0001);
        var longitudeDelta = filter.RadiusKilometers / (KilometersPerDegreeLatitude * cosLatitude);

        // Near the antimeridian the box would wrap; skip the longitude pre-filter
        // rather than miss rows on the other side of ±180°.
        if (filter.CenterLongitude - longitudeDelta < -180 ||
            filter.CenterLongitude + longitudeDelta > 180)
        {
            return (minLat, maxLat, -180, 180);
        }

        return (minLat, maxLat, filter.CenterLongitude - longitudeDelta, filter.CenterLongitude + longitudeDelta);
    }

    private static double DegreesToRadians(double degrees) => degrees * Math.PI / 180.0;
}

/// <summary>
/// The filter currently applied in the database view, shared with the KML export.
/// </summary>
public static class FilterState
{
    public static GeoFilter? Current { get; set; }
}
