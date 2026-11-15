namespace CompassTrackerExplorer.Services;

/// <summary>
/// A WGS 84 position in decimal degrees.
/// </summary>
public readonly record struct GeoPoint(double Latitude, double Longitude);

/// <summary>
/// A filter over predicted landing positions. Implementations provide cheap
/// latitude/longitude bounds for the SQL pre-filter and an exact containment test.
/// </summary>
public abstract record SpatialFilter
{
    /// <summary>
    /// Bounds used to narrow the database query. The caller still applies
    /// <see cref="Contains"/> to every candidate row.
    /// </summary>
    public abstract (double MinLat, double MaxLat, double MinLon, double MaxLon) GetBounds();

    /// <summary>
    /// Returns true when the position is inside the filter.
    /// </summary>
    public abstract bool Contains(double latitude, double longitude);

    /// <summary>
    /// Short phrase used in status and export text, for example
    /// "within 50 km of 43.8, -114.2" or "inside geofence \"Home\"".
    /// </summary>
    public abstract string Describe();
}

/// <summary>
/// A great-circle radius around a user-supplied position.
/// </summary>
public sealed record RadiusFilter(
    double CenterLatitude,
    double CenterLongitude,
    double RadiusKilometers) : SpatialFilter
{
    public override (double MinLat, double MaxLat, double MinLon, double MaxLon) GetBounds() =>
        GeoMath.GetBoundingBox(CenterLatitude, CenterLongitude, RadiusKilometers);

    public override bool Contains(double latitude, double longitude) =>
        GeoMath.DistanceKilometers(CenterLatitude, CenterLongitude, latitude, longitude) <= RadiusKilometers;

    public override string Describe() =>
        $"within {AppSettings.FromKilometers(RadiusKilometers):0.##} {AppSettings.UnitsLabel} " +
        $"of {CenterLatitude:0.#####}, {CenterLongitude:0.#####}";
}

/// <summary>
/// A closed polygon saved by the user. The last vertex connects back to the first.
/// </summary>
public sealed record GeofenceFilter(
    long Id,
    string Name,
    IReadOnlyList<GeoPoint> Vertices) : SpatialFilter
{
    public override (double MinLat, double MaxLat, double MinLon, double MaxLon) GetBounds() =>
        GeoMath.GetPolygonBounds(Vertices);

    public override bool Contains(double latitude, double longitude) =>
        GeoMath.PointInPolygon(latitude, longitude, Vertices);

    public override string Describe() => $"inside geofence \"{Name}\"";
}

/// <summary>
/// Great-circle distance and polygon helpers.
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
    public static (double MinLat, double MaxLat, double MinLon, double MaxLon) GetBoundingBox(
        double centerLatitude,
        double centerLongitude,
        double radiusKilometers)
    {
        var latitudeDelta = radiusKilometers / KilometersPerDegreeLatitude;
        var minLat = Math.Max(-90, centerLatitude - latitudeDelta);
        var maxLat = Math.Min(90, centerLatitude + latitudeDelta);

        var cosLatitude = Math.Max(Math.Cos(DegreesToRadians(centerLatitude)), 0.0001);
        var longitudeDelta = radiusKilometers / (KilometersPerDegreeLatitude * cosLatitude);

        // Near the antimeridian the box would wrap; skip the longitude pre-filter
        // rather than miss rows on the other side of ±180°.
        if (centerLongitude - longitudeDelta < -180 ||
            centerLongitude + longitudeDelta > 180)
        {
            return (minLat, maxLat, -180, 180);
        }

        return (minLat, maxLat, centerLongitude - longitudeDelta, centerLongitude + longitudeDelta);
    }

    /// <summary>
    /// Bounds for a polygon. When the polygon spans more than 180° of longitude it
    /// is assumed to cross the antimeridian, so the longitude pre-filter is skipped.
    /// </summary>
    public static (double MinLat, double MaxLat, double MinLon, double MaxLon) GetPolygonBounds(
        IReadOnlyList<GeoPoint> vertices)
    {
        if (vertices is null || vertices.Count == 0)
        {
            return (-90, 90, -180, 180);
        }

        var minLat = double.MaxValue;
        var maxLat = double.MinValue;
        var minLon = double.MaxValue;
        var maxLon = double.MinValue;

        foreach (var vertex in vertices)
        {
            minLat = Math.Min(minLat, vertex.Latitude);
            maxLat = Math.Max(maxLat, vertex.Latitude);
            minLon = Math.Min(minLon, vertex.Longitude);
            maxLon = Math.Max(maxLon, vertex.Longitude);
        }

        if (maxLon - minLon > 180)
        {
            return (minLat, maxLat, -180, 180);
        }

        return (minLat, maxLat, minLon, maxLon);
    }

    /// <summary>
    /// Point-in-polygon test using ray casting on the latitude/longitude plane.
    /// Points exactly on an edge may fall either way. Polygons that cross the
    /// antimeridian are normalized by shifting negative longitudes by +360°.
    /// </summary>
    public static bool PointInPolygon(
        double latitude,
        double longitude,
        IReadOnlyList<GeoPoint> vertices)
    {
        if (vertices is null || vertices.Count < 3)
        {
            return false;
        }

        if (double.IsNaN(latitude) || double.IsNaN(longitude))
        {
            return false;
        }

        var bounds = GetPolygonBounds(vertices);
        if (latitude < bounds.MinLat || latitude > bounds.MaxLat)
        {
            return false;
        }

        // A raw longitude span above 180° means the ring wraps across ±180°.
        var crossesAntimeridian = vertices.Max(v => v.Longitude) - vertices.Min(v => v.Longitude) > 180;

        var pointLongitude = crossesAntimeridian && longitude < 0 ? longitude + 360 : longitude;
        var inside = false;

        for (int i = 0, j = vertices.Count - 1; i < vertices.Count; j = i++)
        {
            var latitudeI = vertices[i].Latitude;
            var longitudeI = NormalizeLongitude(vertices[i].Longitude, crossesAntimeridian);
            var latitudeJ = vertices[j].Latitude;
            var longitudeJ = NormalizeLongitude(vertices[j].Longitude, crossesAntimeridian);

            if ((latitudeI > latitude) == (latitudeJ > latitude))
            {
                continue;
            }

            var intersectionLongitude =
                (longitudeJ - longitudeI) * (latitude - latitudeI) / (latitudeJ - latitudeI) + longitudeI;

            if (pointLongitude < intersectionLongitude)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    private static double NormalizeLongitude(double longitude, bool crossesAntimeridian) =>
        crossesAntimeridian && longitude < 0 ? longitude + 360 : longitude;

    private static double DegreesToRadians(double degrees) => degrees * Math.PI / 180.0;
}

/// <summary>
/// The filter currently applied in the database view, shared with the KML export.
/// </summary>
public static class FilterState
{
    public static ReadingFilter? Current { get; set; }
}
