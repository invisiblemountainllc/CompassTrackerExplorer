using System.Globalization;
using System.Security;
using System.Text;

namespace CompassTrackerExplorer.Services;

/// <summary>
/// A WGS 84 position used by the hot-spot solver. This is separate from
/// <see cref="GeoPoint"/> so the solver and its KML writer stay independent of
/// the database and settings layers.
/// </summary>
public readonly record struct HotSpotPoint(double Latitude, double Longitude);

/// <summary>
/// The smallest circle found that encloses at least the requested number of
/// points, together with every input point inside that circle.
/// </summary>
public sealed record HotSpotCircle(
    HotSpotPoint Center,
    double RadiusMeters,
    IReadOnlyList<HotSpotPoint> EnclosedPoints,
    IReadOnlyList<int> EnclosedIndices);

/// <summary>
/// Finds the exact smallest circle on a map that encloses at least K points.
/// Points are projected to a local planar coordinate system in metres, then
/// every circle defined by two boundary points (diameter) or three boundary
/// points (circumcircle) is tested. Intended for the viewable set of rows.
/// </summary>
public static class MinimumKCircleSolver
{
    private const double EarthRadiusMeters = 6371000.0;
    private const double Epsilon = 1e-7;

    private readonly record struct Point2D(double X, double Y, HotSpotPoint Original, int OriginalIndex);

    /// <summary>
    /// Returns null when there are fewer than K usable points. Coordinates must
    /// be finite WGS 84 decimal degrees; the UI filters out rows without a
    /// predicted landing position before calling this method.
    /// </summary>
    public static HotSpotCircle? FindSmallestEnclosingCircle(
        IReadOnlyList<HotSpotPoint> points,
        int k)
    {
        if (points is null || k <= 0 || points.Count < k)
        {
            return null;
        }

        if (k == 1)
        {
            return new HotSpotCircle(points[0], 0, new[] { points[0] }, new[] { 0 });
        }

        var indexedPoints = points
            .Select((point, index) => (Point: point, Index: index))
            .Where(item => IsFinite(item.Point.Latitude) && IsFinite(item.Point.Longitude))
            .ToList();
        if (indexedPoints.Count < k)
        {
            return null;
        }

        // Project relative to the middle of the data set. Over the area covered
        // by a typical radiosonde view this local tangent plane is accurate to
        // well below the spacing of the points.
        var refLat = indexedPoints.Average(item => item.Point.Latitude);
        var refLon = indexedPoints.Average(item => item.Point.Longitude);
        var cosRefLat = Math.Cos(DegreesToRadians(refLat));
        if (Math.Abs(cosRefLat) < 1e-12)
        {
            cosRefLat = 1e-12;
        }

        var planarPoints = indexedPoints
            .Select(item => new Point2D(
                DegreesToRadians(item.Point.Longitude - refLon) * EarthRadiusMeters * cosRefLat,
                DegreesToRadians(item.Point.Latitude - refLat) * EarthRadiusMeters,
                item.Point,
                item.Index))
            .OrderBy(p => p.X)
            .ThenBy(p => p.Y)
            .ToList();

        var bestRadiusSq = double.MaxValue;
        var bestCenterX = 0.0;
        var bestCenterY = 0.0;
        var n = planarPoints.Count;

        // Seed with a valid circle around each point using its (k-1) nearest
        // neighbours. A tight upper bound up front makes the pruning below much more
        // effective for large K.
        foreach (var point in planarPoints)
        {
            var kthDistanceSq = planarPoints
                .Select(other => DistanceSquared(point.X, point.Y, other.X, other.Y))
                .OrderBy(distance => distance)
                .ElementAt(k - 1);

            if (kthDistanceSq < bestRadiusSq)
            {
                bestRadiusSq = kthDistanceSq;
                bestCenterX = point.X;
                bestCenterY = point.Y;
            }
        }

        // 1. Circles with two boundary points as the diameter.
        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                var cx = (planarPoints[i].X + planarPoints[j].X) / 2.0;
                var cy = (planarPoints[i].Y + planarPoints[j].Y) / 2.0;
                var rSq = DistanceSquared(cx, cy, planarPoints[i].X, planarPoints[i].Y);

                if (rSq < bestRadiusSq && CountPointsInside(planarPoints, cx, cy, rSq, k) >= k)
                {
                    bestRadiusSq = rSq;
                    bestCenterX = cx;
                    bestCenterY = cy;
                }
            }
        }

        // 2. Circles through three boundary points. A smaller circle cannot have
        // two boundary points farther apart than twice the current best radius,
        // so the X-sorted points let us stop early.
        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                var dxIJ = planarPoints[j].X - planarPoints[i].X;
                if (dxIJ * dxIJ > 4.0 * bestRadiusSq)
                {
                    break;
                }

                var distIjSq = DistanceSquared(
                    planarPoints[i].X, planarPoints[i].Y, planarPoints[j].X, planarPoints[j].Y);
                if (distIjSq > 4.0 * bestRadiusSq)
                {
                    continue;
                }

                for (var m = j + 1; m < n; m++)
                {
                    var dxIM = planarPoints[m].X - planarPoints[i].X;
                    if (dxIM * dxIM > 4.0 * bestRadiusSq)
                    {
                        break;
                    }

                    if (TryGetCircumcircle(
                            planarPoints[i], planarPoints[j], planarPoints[m],
                            out var cx, out var cy, out var rSq) &&
                        rSq < bestRadiusSq &&
                        CountPointsInside(planarPoints, cx, cy, rSq, k) >= k)
                    {
                        bestRadiusSq = rSq;
                        bestCenterX = cx;
                        bestCenterY = cy;
                    }
                }
            }
        }

        if (!IsFinite(bestRadiusSq))
        {
            return null;
        }

        var enclosedPlanar = planarPoints
            .Where(p => DistanceSquared(bestCenterX, bestCenterY, p.X, p.Y) <= bestRadiusSq + Epsilon)
            .ToList();
        var enclosed = enclosedPlanar.Select(p => p.Original).ToList();
        var enclosedIndices = enclosedPlanar.Select(p => p.OriginalIndex).ToList();

        var finalLat = Math.Clamp(refLat + RadiansToDegrees(bestCenterY / EarthRadiusMeters), -90.0, 90.0);
        var finalLon = NormalizeLongitude(
            refLon + RadiansToDegrees(bestCenterX / (EarthRadiusMeters * cosRefLat)));

        return new HotSpotCircle(
            new HotSpotPoint(finalLat, finalLon),
            Math.Sqrt(bestRadiusSq),
            enclosed,
            enclosedIndices);
    }

    private static int CountPointsInside(
        IReadOnlyList<Point2D> points,
        double cx,
        double cy,
        double rSq,
        int targetK)
    {
        var count = 0;
        var remaining = points.Count;

        for (var i = 0; i < points.Count; i++)
        {
            if (DistanceSquared(cx, cy, points[i].X, points[i].Y) <= rSq + Epsilon)
            {
                count++;
                if (count >= targetK)
                {
                    return count;
                }
            }

            remaining--;
            if (count + remaining < targetK)
            {
                return count;
            }
        }

        return count;
    }

    private static bool TryGetCircumcircle(
        Point2D a,
        Point2D b,
        Point2D c,
        out double cx,
        out double cy,
        out double rSq)
    {
        var d = 2 * (a.X * (b.Y - c.Y) + b.X * (c.Y - a.Y) + c.X * (a.Y - b.Y));

        // Collinear points cannot define a circle.
        if (Math.Abs(d) < 1e-9)
        {
            cx = cy = rSq = 0;
            return false;
        }

        var aSq = a.X * a.X + a.Y * a.Y;
        var bSq = b.X * b.X + b.Y * b.Y;
        var cSq = c.X * c.X + c.Y * c.Y;

        cx = (aSq * (b.Y - c.Y) + bSq * (c.Y - a.Y) + cSq * (a.Y - b.Y)) / d;
        cy = (aSq * (c.X - b.X) + bSq * (a.X - c.X) + cSq * (b.X - a.X)) / d;
        rSq = DistanceSquared(cx, cy, a.X, a.Y);
        return IsFinite(rSq);
    }

    private static double DistanceSquared(double x1, double y1, double x2, double y2)
    {
        var dx = x1 - x2;
        var dy = y1 - y2;
        return dx * dx + dy * dy;
    }

    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

    private static double NormalizeLongitude(double longitude) =>
        (longitude + 540.0) % 360.0 - 180.0;

    private static double DegreesToRadians(double degrees) => degrees * (Math.PI / 180.0);

    private static double RadiansToDegrees(double radians) => radians * (180.0 / Math.PI);
}

/// <summary>
/// Writes the current database points and the hot-spot circle as KML for
/// Google Earth Web/Desktop.
/// </summary>
public static class HotSpotKmlExporter
{
    private const double EarthRadiusMeters = 6371000.0;
    private const string DefaultMarkerColor = "#E81123";
    private const string KmlNamespace = "http://www.opengis.net/kml/2.2";
    private const string MarkerIconUrl =
        "https://maps.google.com/mapfiles/kml/shapes/placemark_circle.png";

    /// <summary>
    /// Generates a KML document containing every point in the current view,
    /// with the smallest circle around the requested number of points drawn
    /// on top as a translucent overlay. When sourceRows is supplied, points
    /// inside the circle carry the same ExtendedData as a filtered KML export.
    /// </summary>
    public static string GenerateKml(
        HotSpotCircle circle,
        IReadOnlyList<HotSpotPoint> allPoints,
        int requestedPoints,
        string clusterName,
        string markerColorHex,
        bool clampToGround = true,
        int segments = 72,
        string markerIconUrl = MarkerIconUrl,
        double markerScale = 0.8,
        IReadOnlyList<StoredRadiosondeReading>? sourceRows = null,
        DistanceUnit units = DistanceUnit.Kilometers)
    {
        ArgumentNullException.ThrowIfNull(circle);
        ArgumentNullException.ThrowIfNull(allPoints);
        if (sourceRows is not null && sourceRows.Count != allPoints.Count)
        {
            throw new ArgumentException("sourceRows must be parallel to allPoints.", nameof(sourceRows));
        }

        if (segments < 8)
        {
            segments = 8;
        }

        var outlineColor = ToKmlColor(markerColorHex);
        var fillColor = $"40{outlineColor[2..]}";
        var name = string.IsNullOrWhiteSpace(clusterName) ? "Hot spot" : clusterName;
        var radiusText = units == DistanceUnit.Miles
            ? $"{circle.RadiusMeters / 1609.344:0.#} mi"
            : $"{circle.RadiusMeters / 1000.0:0.#} km";
        var description =
            $"Smallest circle enclosing at least {requestedPoints} of the viewable points. " +
            $"Encloses {circle.EnclosedPoints.Count} point(s) with a radius of {radiusText}. " +
            $"Center: {circle.Center.Latitude:F6}, {circle.Center.Longitude:F6}.";

        var builder = new StringBuilder();
        builder.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        builder.AppendLine($"<kml xmlns=\"{KmlNamespace}\">");
        builder.AppendLine("  <Document>");
        builder.AppendLine($"    <name>{Escape(name)}</name>");
        builder.AppendLine("    <Style id=\"hotSpotCircle\">");
        builder.AppendLine("      <LineStyle>");
        builder.AppendLine($"        <color>{outlineColor}</color>");
        builder.AppendLine("        <width>2.5</width>");
        builder.AppendLine("      </LineStyle>");
        builder.AppendLine("      <PolyStyle>");
        builder.AppendLine($"        <color>{fillColor}</color>");
        builder.AppendLine("      </PolyStyle>");
        builder.AppendLine("    </Style>");
        builder.AppendLine("    <Style id=\"hotSpotMarker\">");
        builder.AppendLine("      <IconStyle>");
        builder.AppendLine($"        <color>{outlineColor}</color>");
        builder.AppendLine($"        <scale>{FormatMarkerScale(markerScale)}</scale>");
        builder.AppendLine($"        <Icon><href>{Escape(markerIconUrl)}</href></Icon>");
        builder.AppendLine("        <hotSpot x=\"0.5\" y=\"0.5\" xunits=\"fraction\" yunits=\"fraction\" />");
        builder.AppendLine("      </IconStyle>");
        builder.AppendLine("      <LabelStyle><scale>0</scale></LabelStyle>");
        builder.AppendLine("    </Style>");

        if (allPoints.Count > 0)
        {
            AppendDatabasePoints(
                builder,
                allPoints,
                circle.EnclosedIndices.ToHashSet(),
                sourceRows,
                units,
                clampToGround);
        }

        // Written last so the translucent circle overlays the point markers.
        builder.AppendLine("    <Placemark>");
        builder.AppendLine($"      <name>{Escape(name)}</name>");
        builder.AppendLine($"      <description>{Escape(description)}</description>");
        builder.AppendLine("      <styleUrl>#hotSpotCircle</styleUrl>");
        builder.AppendLine("      <Polygon>");
        builder.AppendLine("        <tessellate>1</tessellate>");
        if (clampToGround)
        {
            builder.AppendLine("        <altitudeMode>clampToGround</altitudeMode>");
        }
        builder.AppendLine("        <outerBoundaryIs>");
        builder.AppendLine("          <LinearRing>");
        builder.AppendLine("            <coordinates>");

        foreach (var point in GenerateCircleCoordinates(circle.Center, circle.RadiusMeters, segments))
        {
            // KML always uses Longitude,Latitude,Altitude with invariant decimals.
            builder.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "              {0:F7},{1:F7},0",
                point.Longitude,
                point.Latitude));
        }

        builder.AppendLine("            </coordinates>");
        builder.AppendLine("          </LinearRing>");
        builder.AppendLine("        </outerBoundaryIs>");
        builder.AppendLine("      </Polygon>");
        builder.AppendLine("    </Placemark>");
        builder.AppendLine("  </Document>");
        builder.AppendLine("</kml>");

        return builder.ToString();
    }

    private static void AppendDatabasePoints(
        StringBuilder builder,
        IReadOnlyList<HotSpotPoint> points,
        IReadOnlySet<int> enclosedIndices,
        IReadOnlyList<StoredRadiosondeReading>? sourceRows,
        DistanceUnit units,
        bool clampToGround)
    {
        builder.AppendLine("    <Folder>");
        builder.AppendLine($"      <name>Database points ({points.Count.ToString(CultureInfo.InvariantCulture)})</name>");

        for (var index = 0; index < points.Count; index++)
        {
            var point = points[index];
            var isEnclosed = enclosedIndices.Contains(index);
            var name = string.Format(
                CultureInfo.InvariantCulture,
                "Point {0} — {1:F6}, {2:F6}",
                index + 1,
                point.Latitude,
                point.Longitude);

            builder.AppendLine("      <Placemark>");
            builder.AppendLine($"        <name>{Escape(name)}</name>");
            builder.AppendLine(isEnclosed
                ? "        <description>Inside the hot-spot circle.</description>"
                : "        <description>Current database view position.</description>");
            builder.AppendLine("        <styleUrl>#hotSpotMarker</styleUrl>");
            if (isEnclosed && sourceRows is not null && index < sourceRows.Count)
            {
                builder.AppendLine("        <ExtendedData>");
                KmlExtendedData.AppendRadiosondeData(builder, sourceRows[index], units);
                builder.AppendLine("        </ExtendedData>");
            }

            builder.AppendLine("        <Point>");
            if (clampToGround)
            {
                builder.AppendLine("          <altitudeMode>clampToGround</altitudeMode>");
            }

            builder.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "          <coordinates>{0:F7},{1:F7},0</coordinates>",
                point.Longitude,
                point.Latitude));
            builder.AppendLine("        </Point>");
            builder.AppendLine("      </Placemark>");
        }

        builder.AppendLine("    </Folder>");
    }

    private static string FormatMarkerScale(double scale)
    {
        var value = double.IsFinite(scale)
            ? Math.Clamp(scale, 0.1, 4.0)
            : 0.8;
        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private static IReadOnlyList<HotSpotPoint> GenerateCircleCoordinates(
        HotSpotPoint center,
        double radiusMeters,
        int segments)
    {
        var coords = new List<HotSpotPoint>(segments + 1);
        var lat1 = center.Latitude * (Math.PI / 180.0);
        var lon1 = center.Longitude * (Math.PI / 180.0);
        var angularDistance = radiusMeters / EarthRadiusMeters;

        for (var i = 0; i <= segments; i++)
        {
            // Repeating i == 0 at the end closes the LinearRing.
            var bearing = (i % segments) * (2.0 * Math.PI / segments);

            var lat2 = Math.Asin(
                Math.Sin(lat1) * Math.Cos(angularDistance) +
                Math.Cos(lat1) * Math.Sin(angularDistance) * Math.Cos(bearing));

            var lon2 = lon1 + Math.Atan2(
                Math.Sin(bearing) * Math.Sin(angularDistance) * Math.Cos(lat1),
                Math.Cos(angularDistance) - Math.Sin(lat1) * Math.Sin(lat2));

            coords.Add(new HotSpotPoint(
                lat2 * (180.0 / Math.PI),
                (lon2 * (180.0 / Math.PI) + 540.0) % 360.0 - 180.0));
        }

        return coords;
    }

    /// <summary>Converts #RRGGBB to KML's AABBGGRR color order.</summary>
    private static string ToKmlColor(string hexRgb)
    {
        var hex = (hexRgb ?? string.Empty).TrimStart('#');
        if (hex.Length != 6 ||
            !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
        {
            hex = DefaultMarkerColor.TrimStart('#');
        }

        return $"FF{hex[4..6]}{hex[2..4]}{hex[0..2]}".ToUpperInvariant();
    }

    private static string Escape(string value) => SecurityElement.Escape(value) ?? string.Empty;
}
