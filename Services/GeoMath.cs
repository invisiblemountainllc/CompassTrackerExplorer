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

    /// <summary>
    /// Bounds used to narrow the database query, or null when the filter cannot
    /// be narrowed by a bounding box. An inverted geofence matches everything
    /// outside the polygon, which a box cannot describe.
    /// </summary>
    public virtual (double MinLat, double MaxLat, double MinLon, double MaxLon)? GetPreFilterBounds() =>
        GetBounds();

    /// <summary>
    /// True when rows without a predicted landing position satisfy the filter.
    /// A position that is unknown can never be inside a region, so it is kept by
    /// an inverted ("fence out") filter.
    /// </summary>
    public virtual bool KeepsRowsWithoutPosition => false;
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
/// When <see cref="Exclude"/> is set the filter keeps rows outside the polygon
/// instead of inside it ("fence out").
/// </summary>
public sealed record GeofenceFilter(
    long Id,
    string Name,
    IReadOnlyList<GeoPoint> Vertices,
    bool Exclude = false) : SpatialFilter
{
    public override (double MinLat, double MaxLat, double MinLon, double MaxLon) GetBounds() =>
        Exclude ? (-90, 90, -180, 180) : GeoMath.GetPolygonBounds(Vertices);

    public override (double MinLat, double MaxLat, double MinLon, double MaxLon)? GetPreFilterBounds() =>
        Exclude ? null : GeoMath.GetPolygonBounds(Vertices);

    public override bool KeepsRowsWithoutPosition => Exclude;

    public override bool Contains(double latitude, double longitude)
    {
        var inside = GeoMath.PointInPolygon(latitude, longitude, Vertices);
        return Exclude ? !inside : inside;
    }

    public override string Describe() =>
        $"{(Exclude ? "outside" : "inside")} geofence \"{Name}\"";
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

    private static double RadiansToDegrees(double radians) => radians * 180.0 / Math.PI;

    /// <summary>
    /// Wraps a longitude into the -180..180 range used by WGS 84.
    /// </summary>
    private static double NormalizeLongitudeDegrees(double longitude) =>
        (longitude + 540.0) % 360.0 - 180.0;

    /// <summary>
    /// Points of a circle on the globe: every point sits at the same great-circle
    /// distance from the center. The first point is repeated at the end so the
    /// returned list forms a closed ring.
    /// </summary>
    public static IReadOnlyList<GeoPoint> CreateCircle(
        double centerLatitude,
        double centerLongitude,
        double radiusKilometers,
        int segments = 96)
    {
        if (segments < 8)
        {
            segments = 8;
        }

        var points = new List<GeoPoint>(segments + 1);
        var angularDistance = radiusKilometers / EarthRadiusKilometers;
        var centerLatitudeRadians = DegreesToRadians(centerLatitude);
        var centerLongitudeRadians = DegreesToRadians(centerLongitude);
        var sinCenterLatitude = Math.Sin(centerLatitudeRadians);
        var cosCenterLatitude = Math.Cos(centerLatitudeRadians);
        var sinDistance = Math.Sin(angularDistance);
        var cosDistance = Math.Cos(angularDistance);

        for (var i = 0; i <= segments; i++)
        {
            var bearing = 2 * Math.PI * i / segments;
            var pointLatitude = Math.Asin(
                sinCenterLatitude * cosDistance +
                cosCenterLatitude * sinDistance * Math.Cos(bearing));
            var pointLongitude = centerLongitudeRadians + Math.Atan2(
                Math.Sin(bearing) * sinDistance * cosCenterLatitude,
                cosDistance - sinCenterLatitude * Math.Sin(pointLatitude));

            points.Add(new GeoPoint(
                RadiansToDegrees(pointLatitude),
                NormalizeLongitudeDegrees(RadiansToDegrees(pointLongitude))));
        }

        return points;
    }

    /// <summary>
    /// A circle that encloses every supplied point: the mean position as the
    /// center and the greatest great-circle distance to any point as the radius.
    /// Returns null when the list is empty. Intended for estimating a search area
    /// from the markers themselves; longitudes are averaged directly, so a set
    /// that straddles the antimeridian is not handled specially.
    /// </summary>
    public static (GeoPoint Center, double RadiusKilometers)? GetEnclosingCircle(
        IReadOnlyList<GeoPoint> points)
    {
        if (points is null || points.Count == 0)
        {
            return null;
        }

        double latitudeSum = 0;
        double longitudeSum = 0;
        foreach (var point in points)
        {
            latitudeSum += point.Latitude;
            longitudeSum += point.Longitude;
        }

        var center = new GeoPoint(latitudeSum / points.Count, longitudeSum / points.Count);

        var radius = 0.0;
        foreach (var point in points)
        {
            radius = Math.Max(
                radius,
                DistanceKilometers(center.Latitude, center.Longitude, point.Latitude, point.Longitude));
        }

        return (center, radius);
    }
}

/// <summary>
/// The filter currently applied in the database view, shared with the KML export.
/// </summary>
public static class FilterState
{
    public static ReadingFilter? Current { get; set; }
}
