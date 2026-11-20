using System.Globalization;
using System.Security;
using System.Text;

namespace CompassTrackerExplorer.Services;

/// <summary>
/// Result of generating a KML document.
/// </summary>
public sealed record KmlExportResult(
    string Kml,
    int ExportedRows,
    int SkippedRows,
    bool GeofenceIncluded,
    bool ReferenceCircleIncluded);

/// <summary>
/// User reference position used to draw the optional reference circle overlay.
/// Radius is stored in meters; altitude is deliberately not part of the circle.
/// </summary>
public sealed record ReferenceCircle(double Latitude, double Longitude, double RadiusMeters);

/// <summary>
/// Builds KML for Google Earth Web from stored radiosonde rows.
/// </summary>
public static class KmlExportService
{
    private const string MarkerIconUrl = "https://maps.google.com/mapfiles/kml/shapes/placemark_circle.png";

    public static KmlExportResult CreateKml(
        IReadOnlyList<StoredRadiosondeReading> rows,
        string markerColorHex,
        SpatialFilter? spatial = null,
        bool includeGeofence = true,
        bool includeReferenceCircle = false,
        ReferenceCircle? referenceCircle = null,
        DistanceUnit units = DistanceUnit.Kilometers)
    {
        var exported = 0;
        var skipped = 0;

        var geofence = spatial as GeofenceFilter;
        var drawGeofence = includeGeofence && geofence is { Vertices.Count: >= 3 };

        // The reference circle is purely an overlay: it uses the saved user
        // reference position and never affects which rows are exported.
        var drawReferenceCircle = includeReferenceCircle && referenceCircle is { } candidateCircle &&
            IsValidReferenceCircle(candidateCircle);

        var builder = new StringBuilder();

        builder.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        builder.AppendLine("<kml xmlns=\"http://www.opengis.net/kml/2.2\">");
        builder.AppendLine("  <Document>");
        builder.AppendLine("    <name>CompassTrackerExplorer radiosonde landings</name>");
        builder.AppendLine("    <Style id=\"sondeMarker\">");
        builder.AppendLine("      <IconStyle>");
        builder.AppendLine($"        <color>{ToKmlColor(markerColorHex)}</color>");
        builder.AppendLine("        <scale>0.6</scale>");
        builder.AppendLine($"        <Icon><href>{MarkerIconUrl}</href></Icon>");
        builder.AppendLine("        <hotSpot x=\"0.5\" y=\"0.5\" xunits=\"fraction\" yunits=\"fraction\" />");
        builder.AppendLine("      </IconStyle>");
        builder.AppendLine("      <LabelStyle><scale>0</scale></LabelStyle>");
        builder.AppendLine("    </Style>");

        if (drawGeofence)
        {
            builder.AppendLine("    <Style id=\"geofenceOutline\">");
            builder.AppendLine("      <LineStyle>");
            builder.AppendLine($"        <color>{ToKmlColor(markerColorHex)}</color>");
            builder.AppendLine("        <width>2</width>");
            builder.AppendLine("      </LineStyle>");
            builder.AppendLine("      <PolyStyle>");
            builder.AppendLine($"        <color>{ToTranslucentKmlColor(markerColorHex)}</color>");
            builder.AppendLine("      </PolyStyle>");
            builder.AppendLine("    </Style>");
            AppendGeofenceVertexStyle(builder, markerColorHex);
        }

        if (drawReferenceCircle)
        {
            builder.AppendLine("    <Style id=\"referenceCircle\">");
            builder.AppendLine("      <LineStyle>");
            builder.AppendLine($"        <color>{ToKmlColor(markerColorHex)}</color>");
            builder.AppendLine("        <width>2</width>");
            builder.AppendLine("      </LineStyle>");
            builder.AppendLine("    </Style>");
        }

        builder.AppendLine("    <Folder>");
        builder.AppendLine("      <name>Predicted landing positions</name>");

        foreach (var row in rows)
        {
            if (row.Lat is null || row.Lon is null)
            {
                skipped++;
                continue;
            }

            var name = row.TimeReceived is { } received
                ? $"{row.RadiosondeId} — {received.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} UTC"
                : row.RadiosondeId;

            builder.AppendLine("      <Placemark>");
            builder.AppendLine($"        <name>{Escape(name)}</name>");
            builder.AppendLine("        <styleUrl>#sondeMarker</styleUrl>");

            builder.AppendLine("        <ExtendedData>");
            AppendData(builder, "RadiosondeID", row.RadiosondeId);

            // Google Earth Web rejects <TimeStamp>, so the receive time is
            // carried as ordinary ExtendedData text instead.
            if (row.TimeReceived is { } receivedTime)
            {
                AppendData(builder, "TimeReceived",
                    receivedTime.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
            }

            AppendData(builder, "PredictedLat", FormatNumber(row.Lat));
            AppendData(builder, "PredictedLon", FormatNumber(row.Lon));
            AppendData(builder, "PredictedAlt", FormatNumber(row.Alt));
            AppendData(builder, "LosLat", FormatNumber(row.LosLat));
            AppendData(builder, "LosLon", FormatNumber(row.LosLon));
            AppendData(builder, "LosAlt", FormatNumber(row.LosAlt));
            AppendData(builder, "VelH", FormatNumber(row.VelH));
            AppendData(builder, "VelV", FormatNumber(row.VelV));
            AppendData(builder, "Type", row.Type);
            AppendData(builder, "Recovery", FormatBoolean(row.Recovery));

            if (row.Lat is { } lat && row.Lon is { } lon &&
                row.LosLat is { } losLat && row.LosLon is { } losLon)
            {
                AppendData(builder, "PredictedToLosKm",
                    GeoMath.DistanceKilometers(lat, lon, losLat, losLon)
                        .ToString("0.###", CultureInfo.InvariantCulture));
            }

            builder.AppendLine("        </ExtendedData>");
            builder.AppendLine("        <Point>");
            builder.AppendLine("          <altitudeMode>absolute</altitudeMode>");
            builder.AppendLine(
                $"          <coordinates>{FormatNumber(row.Lon)},{FormatNumber(row.Lat)},{FormatNumber(row.Alt ?? 0)}</coordinates>");
            builder.AppendLine("        </Point>");
            builder.AppendLine("      </Placemark>");
            exported++;
        }

        builder.AppendLine("    </Folder>");

        if (drawGeofence)
        {
            builder.AppendLine("    <Folder>");
            builder.AppendLine("      <name>Geofence boundary</name>");
            builder.AppendLine("      <Placemark>");
            builder.AppendLine($"        <name>{Escape(geofence!.Name)}</name>");
            builder.AppendLine("        <styleUrl>#geofenceOutline</styleUrl>");
            builder.AppendLine("        <Polygon>");
            builder.AppendLine("          <tessellate>1</tessellate>");
            builder.AppendLine("          <altitudeMode>clampToGround</altitudeMode>");
            builder.AppendLine("          <outerBoundaryIs>");
            builder.AppendLine("            <LinearRing>");
            builder.AppendLine("              <coordinates>");

            var ring = new StringBuilder();
            foreach (var vertex in geofence.Vertices)
            {
                ring.Append(FormatNumber(vertex.Longitude));
                ring.Append(',');
                ring.Append(FormatNumber(vertex.Latitude));
                ring.Append(",0 ");
            }

            // KML rings must close: repeat the first vertex.
            ring.Append(FormatNumber(geofence.Vertices[0].Longitude));
            ring.Append(',');
            ring.Append(FormatNumber(geofence.Vertices[0].Latitude));
            ring.Append(",0");

            builder.AppendLine($"                {ring}");
            builder.AppendLine("              </coordinates>");
            builder.AppendLine("            </LinearRing>");
            builder.AppendLine("          </outerBoundaryIs>");
            builder.AppendLine("        </Polygon>");
            builder.AppendLine("      </Placemark>");
            AppendGeofenceVertexMarkers(builder, geofence!.Vertices);
            builder.AppendLine("    </Folder>");
        }

        if (drawReferenceCircle && referenceCircle is { } circle)
        {
            var circlePoints = GeoMath.CreateCircle(
                circle.Latitude,
                circle.Longitude,
                circle.RadiusMeters / 1000.0);

            var radiusText = units == DistanceUnit.Miles
                ? $"{circle.RadiusMeters / 1609.344:0.##} mi"
                : $"{circle.RadiusMeters / 1000.0:0.##} km";
            var circleName = $"Reference circle — {radiusText}";
            var circleDescription =
                $"User reference position at {FormatNumber(circle.Latitude)}, {FormatNumber(circle.Longitude)}; " +
                $"radius {radiusText}. This circle is an overlay and does not filter the exported rows.";

            builder.AppendLine("    <Folder>");
            builder.AppendLine("      <name>Reference circle</name>");
            builder.AppendLine("      <Placemark>");
            builder.AppendLine($"        <name>{Escape(circleName)}</name>");
            builder.AppendLine($"        <description>{Escape(circleDescription)}</description>");
            builder.AppendLine("        <styleUrl>#referenceCircle</styleUrl>");
            builder.AppendLine("        <LineString>");
            builder.AppendLine("          <tessellate>1</tessellate>");
            builder.AppendLine("          <altitudeMode>clampToGround</altitudeMode>");
            builder.AppendLine("          <coordinates>");

            var circleRing = new StringBuilder();
            foreach (var point in circlePoints)
            {
                circleRing.Append(FormatNumber(point.Longitude));
                circleRing.Append(',');
                circleRing.Append(FormatNumber(point.Latitude));
                circleRing.Append(",0 ");
            }

            builder.AppendLine($"            {circleRing.ToString().TrimEnd()}");
            builder.AppendLine("          </coordinates>");
            builder.AppendLine("        </LineString>");
            builder.AppendLine("      </Placemark>");
            builder.AppendLine("    </Folder>");
        }

        builder.AppendLine("  </Document>");
        builder.AppendLine("</kml>");

        return new KmlExportResult(builder.ToString(), exported, skipped, drawGeofence, drawReferenceCircle);
    }

    private static bool IsValidReferenceCircle(ReferenceCircle circle) =>
        circle.Latitude is >= -90.0 and <= 90.0 &&
        circle.Longitude is >= -180.0 and <= 180.0 &&
        circle.RadiusMeters > 0.0 &&
        !double.IsNaN(circle.Latitude) &&
        !double.IsNaN(circle.Longitude) &&
        !double.IsNaN(circle.RadiusMeters) &&
        !double.IsInfinity(circle.Latitude) &&
        !double.IsInfinity(circle.Longitude) &&
        !double.IsInfinity(circle.RadiusMeters);

    /// <summary>
    /// Builds a KML document containing only one geofence polygon so the user
    /// can view and edit the boundary in Google Earth Web.
    /// </summary>
    public static string CreateGeofenceKml(
        string name,
        IReadOnlyList<GeoPoint> vertices,
        string markerColorHex)
    {
        var builder = new StringBuilder();

        builder.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        builder.AppendLine("<kml xmlns=\"http://www.opengis.net/kml/2.2\">");
        builder.AppendLine("  <Document>");
        builder.AppendLine($"    <name>{Escape(name)}</name>");
        builder.AppendLine("    <Style id=\"geofenceOutline\">");
        builder.AppendLine("      <LineStyle>");
        builder.AppendLine($"        <color>{ToKmlColor(markerColorHex)}</color>");
        builder.AppendLine("        <width>2</width>");
        builder.AppendLine("      </LineStyle>");
        builder.AppendLine("      <PolyStyle>");
        builder.AppendLine($"        <color>{ToTranslucentKmlColor(markerColorHex)}</color>");
        builder.AppendLine("      </PolyStyle>");
        builder.AppendLine("    </Style>");
        AppendGeofenceVertexStyle(builder, markerColorHex);
        builder.AppendLine("    <Folder>");
        builder.AppendLine("      <name>Geofence</name>");
        builder.AppendLine("      <Placemark>");
        builder.AppendLine($"        <name>{Escape(name)}</name>");
        builder.AppendLine("        <styleUrl>#geofenceOutline</styleUrl>");
        builder.AppendLine("        <Polygon>");
        builder.AppendLine("          <tessellate>1</tessellate>");
        builder.AppendLine("          <altitudeMode>clampToGround</altitudeMode>");
        builder.AppendLine("          <outerBoundaryIs>");
        builder.AppendLine("            <LinearRing>");
        builder.AppendLine("              <coordinates>");

        var ring = new StringBuilder();
        foreach (var vertex in vertices)
        {
            ring.Append(FormatNumber(vertex.Longitude));
            ring.Append(',');
            ring.Append(FormatNumber(vertex.Latitude));
            ring.Append(",0 ");
        }

        // KML rings must close: repeat the first vertex.
        ring.Append(FormatNumber(vertices[0].Longitude));
        ring.Append(',');
        ring.Append(FormatNumber(vertices[0].Latitude));
        ring.Append(",0");

        builder.AppendLine($"                {ring}");
        builder.AppendLine("              </coordinates>");
        builder.AppendLine("            </LinearRing>");
        builder.AppendLine("          </outerBoundaryIs>");
        builder.AppendLine("        </Polygon>");
        builder.AppendLine("      </Placemark>");
        AppendGeofenceVertexMarkers(builder, vertices);
        builder.AppendLine("    </Folder>");
        builder.AppendLine("  </Document>");
        builder.AppendLine("</kml>");

        return builder.ToString();
    }

    private static void AppendGeofenceVertexStyle(StringBuilder builder, string markerColorHex)
    {
        builder.AppendLine("    <Style id=\"geofenceVertex\">");
        builder.AppendLine("      <IconStyle>");
        builder.AppendLine($"        <color>{ToKmlColor(markerColorHex)}</color>");
        builder.AppendLine("        <scale>0.8</scale>");
        builder.AppendLine($"        <Icon><href>{MarkerIconUrl}</href></Icon>");
        builder.AppendLine("        <hotSpot x=\"0.5\" y=\"0.5\" xunits=\"fraction\" yunits=\"fraction\" />");
        builder.AppendLine("      </IconStyle>");
        builder.AppendLine("      <LabelStyle><scale>0.6</scale></LabelStyle>");
        builder.AppendLine("    </Style>");
    }

    private static void AppendGeofenceVertexMarkers(
        StringBuilder builder,
        IReadOnlyList<GeoPoint> vertices)
    {
        for (var index = 0; index < vertices.Count; index++)
        {
            var vertex = vertices[index];
            builder.AppendLine("      <Placemark>");
            builder.AppendLine($"        <name>Vertex {index + 1}</name>");
            builder.AppendLine("        <styleUrl>#geofenceVertex</styleUrl>");
            builder.AppendLine("        <Point>");
            builder.AppendLine(
                $"          <coordinates>{FormatNumber(vertex.Longitude)},{FormatNumber(vertex.Latitude)},0</coordinates>");
            builder.AppendLine("        </Point>");
            builder.AppendLine("      </Placemark>");
        }
    }

    /// <summary>
    /// Converts #RRGGBB to KML's AABBGGRR color order.
    /// </summary>
    public static string ToKmlColor(string hexRgb)
    {
        var hex = (hexRgb ?? string.Empty).TrimStart('#');
        if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
        {
            hex = AppSettings.DefaultMarkerColor.TrimStart('#');
        }

        var red = hex[..2];
        var green = hex.Substring(2, 2);
        var blue = hex.Substring(4, 2);
        return $"FF{blue}{green}{red}".ToUpperInvariant();
    }

    /// <summary>
    /// Same color with a translucent alpha, used for the geofence fill.
    /// </summary>
    public static string ToTranslucentKmlColor(string hexRgb) =>
        $"33{ToKmlColor(hexRgb)[2..]}";

    private static void AppendData(StringBuilder builder, string name, string? value)
    {
        builder.AppendLine($"          <Data name=\"{Escape(name)}\">");
        builder.AppendLine($"            <value>{Escape(value ?? string.Empty)}</value>");
        builder.AppendLine("          </Data>");
    }

    private static string FormatNumber(double? value) =>
        value?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty;

    private static string FormatBoolean(bool? value) =>
        value is null ? string.Empty : value.Value ? "true" : "false";

    private static string Escape(string value) => SecurityElement.Escape(value) ?? string.Empty;
}
