namespace CompassTrackerExplorer.Services;

/// <summary>
/// Database column used to assign KML placemarks to color bins.
/// </summary>
public enum KmlColorField
{
    Received,
    Distance,
    Alt,
    Agl,
    Recovery,
    Favorites,
    RecoveredBy
}

/// <summary>
/// Helpers shared by the Database UI and the KML exporter. Keep the enum order
/// in sync with KmlColorFieldCombo, which stores the selection as an index.
/// </summary>
public static class KmlColorFieldExtensions
{
    /// <summary>
    /// Recovery and Favorites are both two-state columns, so they always use
    /// exactly two marker colors regardless of the configured bin count.
    /// </summary>
    public static bool UsesTwoColors(this KmlColorField field) =>
        field is KmlColorField.Recovery or KmlColorField.Favorites;
}
