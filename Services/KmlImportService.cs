using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace CompassTrackerExplorer.Services;

/// <summary>
/// Extracts geofence vertices from a KML document. KML coordinates are written
/// as longitude, latitude[, altitude]; the first polygon ring or path with at
/// least three distinct points wins, otherwise all point placemarks are used.
/// </summary>
public static class KmlImportService
{
    /// <summary>
    /// Builds the name used for an imported geofence from the chosen file's
    /// local last-modified time, for example <c>ImportedKML20261117-173434</c>.
    /// </summary>
    public static string BuildGeofenceName(DateTime fileTimestamp) =>
        "ImportedKML" + fileTimestamp.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

    /// <summary>
    /// Reads geofence vertices from KML text.
    /// </summary>
    public static bool TryParse(string kml, out List<GeoPoint> vertices, out string error)
    {
        vertices = [];
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(kml))
        {
            error = "The KML file is empty.";
            return false;
        }

        XDocument document;
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreWhitespace = true
            };
            using var reader = XmlReader.Create(new StringReader(kml), settings);
            document = XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            error = $"The selected file is not valid XML: {ex.Message}";
            return false;
        }

        var groups = new List<List<GeoPoint>>();
        foreach (var element in document.Descendants().Where(e => e.Name.LocalName == "coordinates"))
        {
            if (!TryParseCoordinates(element.Value, out var points, out error))
            {
                vertices = [];
                return false;
            }

            if (points.Count > 0)
            {
                groups.Add(points);
            }
        }

        if (groups.Count == 0)
        {
            error = "No coordinates were found in the KML file.";
            return false;
        }

        // A polygon or path already has the vertices in order. Prefer it over
        // merging separate point placemarks, which may belong to other features.
        var geometry = groups.FirstOrDefault(points => points.Count >= 3);
        if (geometry is not null)
        {
            vertices = geometry;
        }
        else
        {
            var seen = new HashSet<(double Latitude, double Longitude)>();
            foreach (var point in groups.SelectMany(points => points))
            {
                if (seen.Add((point.Latitude, point.Longitude)))
                {
                    vertices.Add(point);
                }
            }
        }

        if (vertices.Count < 3)
        {
            error = "A geofence needs at least 3 distinct coordinates in the KML file.";
            vertices = [];
            return false;
        }

        return true;
    }

    private static bool TryParseCoordinates(
        string text,
        out List<GeoPoint> points,
        out string error)
    {
        points = [];
        error = string.Empty;
        var seen = new HashSet<(double Latitude, double Longitude)>();

        var tuples = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        foreach (var tuple in tuples)
        {
            var parts = tuple.Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length < 2)
            {
                error = $"KML coordinate \"{tuple}\" needs longitude and latitude.";
                points = [];
                return false;
            }

            if (!TryParseNumber(parts[0], out var longitude) ||
                !TryParseNumber(parts[1], out var latitude))
            {
                error = $"KML coordinate \"{tuple}\" has invalid longitude or latitude.";
                points = [];
                return false;
            }

            if (latitude is < -90 or > 90)
            {
                error = $"KML latitude {latitude} is outside -90 to 90.";
                points = [];
                return false;
            }

            if (longitude is < -180 or > 180)
            {
                error = $"KML longitude {longitude} is outside -180 to 180.";
                points = [];
                return false;
            }

            if (seen.Add((latitude, longitude)))
            {
                points.Add(new GeoPoint(latitude, longitude));
            }
        }

        return true;
    }

    private static bool TryParseNumber(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}
