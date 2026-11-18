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
    bool RadiusCircleIncluded);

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
        bool includeRadiusCircle = true)
    {
        var exported = 0;
        var skipped = 0;

        var geofence = spatial as GeofenceFilter;
        var radiusFilter = spatial as RadiusFilter;
        var drawGeofence = includeGeofence && geofence is { Vertices.Count: >= 3 };

        // What the search-radius circle shows: the exact center and radius of an
        // applied radius filter, or an estimate from the exported markers.
        var circleCenter = default(GeoPoint?);
        var circleRadiusKilometers = 0.0;
        var circleIsEstimate = false;

        if (includeRadiusCircle)
        {
            if (radiusFilter is not null)
            {
                circleCenter = new GeoPoint(radiusFilter.CenterLatitude, radiusFilter.CenterLongitude);
                circleRadiusKilometers = radiusFilter.RadiusKilometers;
            }
            else
            {
                var markers = new List<GeoPoint>();
                foreach (var row in rows)
                {
                    if (row.Lat is { } latitude && row.Lon is { } longitude)
                    {
                        markers.Add(new GeoPoint(latitude, longitude));
                    }
                }

                if (GeoMath.GetEnclosingCircle(markers) is { } enclosing)
                {
                    circleCenter = enclosing.Center;
                    circleRadiusKilometers = enclosing.RadiusKilometers;
                    circleIsEstimate = true;
                }
            }
        }

        var drawCircle = circleCenter is not null && circleRadiusKilometers > 0.0;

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

        if (drawCircle)
        {
            builder.AppendLine("    <Style id=\"radiusCircle\">");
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

            if (row.TimeReceived is { } timestamp)
            {
                builder.AppendLine("        <TimeStamp>");
                builder.AppendLine($"          <when>{timestamp.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)}</when>");
                builder.AppendLine("        </TimeStamp>");
            }

            builder.AppendLine("        <ExtendedData>");
            AppendData(builder, "RadiosondeID", row.RadiosondeId);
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

        if (drawCircle && circleCenter is { } center)
        {
            var circlePoints = GeoMath.CreateCircle(
                center.Latitude,
                center.Longitude,
                circleRadiusKilometers);

            var radiusText =
                $"{AppSettings.FromKilometers(circleRadiusKilometers):0.##} {AppSettings.UnitsLabel}";
            var circleName = circleIsEstimate
                ? $"Search radius (estimate) — {radiusText}"
                : $"Search radius — {radiusText}";
            var circleDescription = circleIsEstimate
                ? $"Approximate area covering the exported markers. Centered at " +
                  $"{FormatNumber(center.Latitude)}, {FormatNumber(center.Longitude)}; radius {radiusText}."
                : $"Radius applied to the exported rows. Centered at " +
                  $"{FormatNumber(center.Latitude)}, {FormatNumber(center.Longitude)}; radius {radiusText}.";

            builder.AppendLine("    <Folder>");
            builder.AppendLine("      <name>Search radius</name>");
            builder.AppendLine("      <Placemark>");
            builder.AppendLine($"        <name>{Escape(circleName)}</name>");
            builder.AppendLine($"        <description>{Escape(circleDescription)}</description>");
            builder.AppendLine("        <styleUrl>#radiusCircle</styleUrl>");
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

        return new KmlExportResult(builder.ToString(), exported, skipped, drawGeofence, drawCircle);
    }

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
