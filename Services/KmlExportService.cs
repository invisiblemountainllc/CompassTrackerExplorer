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
/// Marker color binning requested for a KML export.
/// </summary>
public sealed record KmlColorOptions(
    bool AutoColor,
    KmlColorField Field = KmlColorField.Received,
    int BinCount = AppSettings.DefaultKmlColorBinCount);

/// <summary>
/// Builds KML for Google Earth Web from stored radiosonde rows.
/// </summary>
public static class KmlExportService
{
    private const string MarkerIconUrl = "https://maps.google.com/mapfiles/kml/shapes/placemark_circle.png";

    private sealed record KmlColorPalette(
        KmlColorField Field,
        IReadOnlyList<string> Colors,
        IReadOnlyList<double> UpperBounds);

    public static KmlExportResult CreateKml(
        IReadOnlyList<StoredRadiosondeReading> rows,
        string markerColorHex,
        SpatialFilter? spatial = null,
        bool includeGeofence = true,
        bool includeReferenceCircle = false,
        ReferenceCircle? referenceCircle = null,
        DistanceUnit units = DistanceUnit.Kilometers,
        KmlColorOptions? colorOptions = null,
        IReadOnlyList<StoredRadiosondeReading>? colorSourceRows = null,
        bool clampToGround = true,
        double markerScale = AppSettings.DefaultKmlMarkerScale,
        KmlMarkerIcon markerIcon = KmlMarkerIcon.SmallCircle)
    {
        var exported = 0;
        var skipped = 0;
        var palette = BuildColorPalette(colorOptions, colorSourceRows ?? rows, markerColorHex);
        var altitudeSuffix = units == DistanceUnit.Miles ? "Ft" : "M";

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
        AppendMarkerStyles(builder, markerColorHex, palette, markerScale, markerIcon);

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

            var styleId = palette is null
                ? "sondeMarker"
                : $"sondeMarker{ColorBinIndex(palette, row)}";
            builder.AppendLine("      <Placemark>");
            builder.AppendLine($"        <name>{Escape(name)}</name>");
            builder.AppendLine($"        <styleUrl>#{styleId}</styleUrl>");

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

                AppendData(builder, losDistanceName,
                    FormatOneDecimal(losDistanceValue));
            }

            builder.AppendLine("        </ExtendedData>");
            builder.AppendLine("        <Point>");
            AppendClampToGround(builder, clampToGround);
            // When clamp-to-ground is off, plot the last observed position
            // instead of the predicted landing point. Fall back to predicted
            // values when LOS coordinates are unavailable.
            var useLos = !clampToGround && row.LosLat is not null && row.LosLon is not null;
            var pointLat = useLos ? row.LosLat : row.Lat;
            var pointLon = useLos ? row.LosLon : row.Lon;
            var pointAlt = useLos ? row.LosAlt : row.Alt;
            // KML coordinates always use meters for altitude, regardless of the
            // units displayed in ExtendedData. Stored altitudes are in feet.
            builder.AppendLine(
                $"          <coordinates>{FormatNumber(pointLon)},{FormatNumber(pointLat)},{FormatAltitudeMeters(pointAlt)}</coordinates>");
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
            AppendClampToGround(builder, clampToGround);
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
            AppendClampToGround(builder, clampToGround);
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

    private static KmlColorPalette? BuildColorPalette(
        KmlColorOptions? options,
        IReadOnlyList<StoredRadiosondeReading> sourceRows,
        string markerColorHex)
    {
        if (options is not { AutoColor: true })
        {
            return null;
        }

        var recoveryField = options.Field == KmlColorField.Recovery;
        var binCount = recoveryField
            ? AppSettings.MinKmlColorBinCount
            : Math.Clamp(
                options.BinCount,
                AppSettings.MinKmlColorBinCount,
                AppSettings.MaxKmlColorBinCount);

        var values = sourceRows
            .Select(row => ColorValue(row, options.Field))
            .Where(value => value.HasValue)
            .Select(value => value!.Value)
            .ToList();

        var upperBounds = new List<double>();
        if (recoveryField)
        {
            // A fixed split keeps the two styles distinct even when every
            // source row has the same recovery state, which would otherwise
            // produce no upper bound at all.
            upperBounds.Add(0.5);
        }
        else if (values.Count > 0)
        {
            var min = values.Min();
            var span = values.Max() - min;
            if (span > 0)
            {
                for (var i = 1; i < binCount; i++)
                {
                    upperBounds.Add(min + span * i / binCount);
                }
            }
        }

        var colors = new List<string>(binCount);
        for (var i = 0; i < binCount; i++)
        {
            // The first style is the exact base color from Settings. Later
            // styles are evenly spaced hue shifts of that color.
            colors.Add(i == 0 ? markerColorHex : ShiftHue(markerColorHex, i * 360.0 / binCount));
        }

        return new KmlColorPalette(options.Field, colors, upperBounds);
    }

    private static int ColorBinIndex(KmlColorPalette palette, StoredRadiosondeReading row)
    {
        var value = ColorValue(row, palette.Field);
        if (value is null)
        {
            return 0;
        }

        for (var i = 0; i < palette.UpperBounds.Count; i++)
        {
            if (value.Value < palette.UpperBounds[i])
            {
                return i;
            }
        }

        return palette.Colors.Count - 1;
    }

    private static double? ColorValue(StoredRadiosondeReading row, KmlColorField field)
    {
        var value = field switch
        {
            // Negating the timestamp makes the newest row the lowest value, so
            // it receives bin zero (the base color).
            KmlColorField.Received => row.TimeReceived is { } received
                ? -received.ToUnixTimeMilliseconds()
                : null,
            KmlColorField.Distance => DistanceDisplay.DistanceKilometers(
                row.Lat, row.Lon, AppSettings.ActiveReferencePosition),
            KmlColorField.Alt => row.Alt,
            KmlColorField.Agl => ReadingFilter.GetAgl(row.LosAlt, row.Alt),
            // Null means the recovery state is unknown; treat it as not
            // recovered so recovered sondes are the only ones in the second bin.
            KmlColorField.Recovery => row.Recovery == true ? 1.0 : 0.0,
            _ => null
        };

        return value is { } number && double.IsFinite(number) ? number : null;
    }

    private static void AppendMarkerStyles(
        StringBuilder builder,
        string markerColorHex,
        KmlColorPalette? palette,
        double markerScale,
        KmlMarkerIcon markerIcon)
    {
        if (palette is null)
        {
            AppendMarkerStyle(builder, "sondeMarker", markerColorHex, markerScale, markerIcon);
            return;
        }

        for (var i = 0; i < palette.Colors.Count; i++)
        {
            AppendMarkerStyle(builder, $"sondeMarker{i}", palette.Colors[i], markerScale, markerIcon);
        }
    }

    private static void AppendMarkerStyle(
        StringBuilder builder,
        string styleId,
        string colorHex,
        double markerScale,
        KmlMarkerIcon markerIcon)
    {
        builder.AppendLine($"    <Style id=\"{styleId}\">");
        builder.AppendLine("      <IconStyle>");
        builder.AppendLine($"        <color>{ToKmlColor(colorHex)}</color>");
        builder.AppendLine($"        <scale>{FormatMarkerScale(markerScale)}</scale>");
        builder.AppendLine($"        <Icon><href>{KmlMarkerIconOptions.IconUrl(markerIcon)}</href></Icon>");
        builder.AppendLine("        <hotSpot x=\"0.5\" y=\"0.5\" xunits=\"fraction\" yunits=\"fraction\" />");
        builder.AppendLine("      </IconStyle>");
        builder.AppendLine("      <LabelStyle><scale>0</scale></LabelStyle>");
        builder.AppendLine("    </Style>");
    }

    private static string FormatMarkerScale(double scale)
    {
        var value = double.IsFinite(scale)
            ? Math.Clamp(scale, AppSettings.MinKmlMarkerScale, AppSettings.MaxKmlMarkerScale)
            : AppSettings.DefaultKmlMarkerScale;
        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private static string ShiftHue(string hexRgb, double degrees)
    {
        var (red, green, blue) = ParseHexColor(hexRgb);
        var (hue, saturation, value) = RgbToHsv(red, green, blue);

        // A nearly gray or dark base color has no visible hue to rotate, so
        // keep enough saturation and brightness for the bins to be distinct.
        saturation = Math.Max(saturation, 0.5);
        value = Math.Max(value, 0.5);

        var (r, g, b) = HsvToRgb(hue + degrees, saturation, value);
        return $"#{r:X2}{g:X2}{b:X2}";
    }

    private static (int Red, int Green, int Blue) ParseHexColor(string hexRgb)
    {
        var hex = (hexRgb ?? string.Empty).TrimStart('#');
        if (hex.Length != 6 ||
            !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
        {
            hex = AppSettings.DefaultMarkerColor.TrimStart('#');
        }

        return (
            int.Parse(hex[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            int.Parse(hex.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            int.Parse(hex.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    }

    private static (double Hue, double Saturation, double Value) RgbToHsv(int red, int green, int blue)
    {
        double r = red / 255.0;
        double g = green / 255.0;
        double b = blue / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;

        double hue = 0;
        if (delta > 0)
        {
            if (max == r)
            {
                hue = 60 * (((g - b) / delta) % 6);
            }
            else if (max == g)
            {
                hue = 60 * ((b - r) / delta + 2);
            }
            else
            {
                hue = 60 * ((r - g) / delta + 4);
            }

            if (hue < 0)
            {
                hue += 360;
            }
        }

        return (hue, max == 0 ? 0 : delta / max, max);
    }

    private static (int Red, int Green, int Blue) HsvToRgb(double hue, double saturation, double value)
    {
        hue = ((hue % 360) + 360) % 360;
        var chroma = value * saturation;
        var x = chroma * (1 - Math.Abs((hue / 60) % 2 - 1));
        var m = value - chroma;

        double r = 0;
        double g = 0;
        double b = 0;
        switch ((int)Math.Floor(hue / 60))
        {
            case 0:
                r = chroma;
                g = x;
                break;
            case 1:
                r = x;
                g = chroma;
                break;
            case 2:
                g = chroma;
                b = x;
                break;
            case 3:
                g = x;
                b = chroma;
                break;
            case 4:
                r = x;
                b = chroma;
                break;
            default:
                r = chroma;
                b = x;
                break;
        }

        return (ToByte(r + m), ToByte(g + m), ToByte(b + m));
    }

    private static int ToByte(double value) =>
        (int)Math.Round(Math.Clamp(value, 0, 1) * 255);

    /// <summary>
    /// Builds a KML document containing only one geofence polygon so the user
    /// can view and edit the boundary in Google Earth Web.
    /// </summary>
    public static string CreateGeofenceKml(
        string name,
        IReadOnlyList<GeoPoint> vertices,
        string markerColorHex,
        bool clampToGround = true)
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
        AppendClampToGround(builder, clampToGround);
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

    /// <summary>
    /// Writes the terrain-clamping altitude mode for a geometry when the KML
    /// clamp-to-ground setting is enabled.
    /// </summary>
    private static void AppendClampToGround(StringBuilder builder, bool clampToGround)
    {
        if (clampToGround)
        {
            builder.AppendLine("          <altitudeMode>clampToGround</altitudeMode>");
        }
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

    /// <summary>
    /// KML coordinates always require meters. Stored altitudes are in feet, so
    /// convert them even when the user has selected Imperial units.
    /// </summary>
    private static string FormatAltitudeMeters(double? feet) =>
        FormatOneDecimal(feet is { } value ? value * 0.3048 : 0);

    private static string FormatBoolean(bool? value) =>
        value is null ? string.Empty : value.Value ? "true" : "false";

    private static string Escape(string value) => SecurityElement.Escape(value) ?? string.Empty;
}
