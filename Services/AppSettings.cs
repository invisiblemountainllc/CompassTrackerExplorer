using Windows.Storage;

namespace CompassTrackerExplorer.Services;

public enum DistanceUnit
{
    Kilometers,
    Miles
}

/// <summary>
/// App-wide user preferences, persisted in the app's local settings.
/// </summary>
public static class AppSettings
{
    private const string UnitsKey = "DistanceUnit";
    private const string MarkerColorKey = "MarkerColor";

    public const string DefaultMarkerColor = "#E81123";

    public static DistanceUnit Units
    {
        get
        {
            var value = ApplicationData.Current.LocalSettings.Values[UnitsKey] as string;
            return Enum.TryParse<DistanceUnit>(value, out var unit) ? unit : DistanceUnit.Kilometers;
        }
        set => ApplicationData.Current.LocalSettings.Values[UnitsKey] = value.ToString();
    }

    /// <summary>
    /// Marker color as a #RRGGBB string, used by the KML export.
    /// </summary>
    public static string MarkerColor
    {
        get => ApplicationData.Current.LocalSettings.Values[MarkerColorKey] as string ?? DefaultMarkerColor;
        set => ApplicationData.Current.LocalSettings.Values[MarkerColorKey] = value;
    }

    public static string UnitsLabel => Units == DistanceUnit.Miles ? "mi" : "km";

    public static double ToKilometers(double value) =>
        Units == DistanceUnit.Miles ? value * 1.609344 : value;

    public static double FromKilometers(double kilometers) =>
        Units == DistanceUnit.Miles ? kilometers / 1.609344 : kilometers;
}
