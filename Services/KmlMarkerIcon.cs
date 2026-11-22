namespace CompassTrackerExplorer.Services;

/// <summary>
/// Available marker icons for KML placemark styles.
/// </summary>
public enum KmlMarkerIcon
{
    SmallCircle
}

/// <summary>
/// Display names and icon URLs for <see cref="KmlMarkerIcon"/> values.
/// Keep these lists in sync when adding new icon choices.
/// </summary>
public static class KmlMarkerIconOptions
{
    public static readonly KmlMarkerIcon[] All = [KmlMarkerIcon.SmallCircle];

    public static string DisplayName(KmlMarkerIcon icon) => icon switch
    {
        KmlMarkerIcon.SmallCircle => "Small circle",
        _ => icon.ToString()
    };

    public static string IconUrl(KmlMarkerIcon icon) => icon switch
    {
        KmlMarkerIcon.SmallCircle => "https://maps.google.com/mapfiles/kml/shapes/placemark_circle.png",
        _ => "https://maps.google.com/mapfiles/kml/shapes/placemark_circle.png"
    };
}
