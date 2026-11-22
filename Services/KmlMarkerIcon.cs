namespace CompassTrackerExplorer.Services;

/// <summary>
/// Available marker icons for KML placemark styles.
/// </summary>
public enum KmlMarkerIcon
{
    SmallCircle,
    ShadedDot,
    Star,
    CrossHairs,
    Target,
    Triangle
}

/// <summary>
/// Display names and icon URLs for <see cref="KmlMarkerIcon"/> values.
/// Keep these lists in sync when adding new icon choices.
/// </summary>
public static class KmlMarkerIconOptions
{
    private const string ShapeUrlPrefix = "https://maps.google.com/mapfiles/kml/shapes/";

    public static readonly KmlMarkerIcon[] All =
    [
        KmlMarkerIcon.SmallCircle,
        KmlMarkerIcon.ShadedDot,
        KmlMarkerIcon.Star,
        KmlMarkerIcon.CrossHairs,
        KmlMarkerIcon.Target,
        KmlMarkerIcon.Triangle
    ];

    public static string DisplayName(KmlMarkerIcon icon) => icon switch
    {
        KmlMarkerIcon.SmallCircle => "Small circle",
        KmlMarkerIcon.ShadedDot => "Shaded dot",
        KmlMarkerIcon.Star => "Star",
        KmlMarkerIcon.CrossHairs => "Crosshairs",
        KmlMarkerIcon.Target => "Target",
        KmlMarkerIcon.Triangle => "Triangle",
        _ => icon.ToString()
    };

    public static string IconUrl(KmlMarkerIcon icon) => icon switch
    {
        KmlMarkerIcon.SmallCircle => $"{ShapeUrlPrefix}placemark_circle.png",
        KmlMarkerIcon.ShadedDot => $"{ShapeUrlPrefix}shaded_dot.png",
        KmlMarkerIcon.Star => $"{ShapeUrlPrefix}star.png",
        KmlMarkerIcon.CrossHairs => $"{ShapeUrlPrefix}cross-hairs.png",
        KmlMarkerIcon.Target => $"{ShapeUrlPrefix}target.png",
        KmlMarkerIcon.Triangle => $"{ShapeUrlPrefix}triangle.png",
        _ => $"{ShapeUrlPrefix}placemark_circle.png"
    };
}
