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

    /// <summary>
    /// Altitude follows the distance unit: miles use feet, kilometers use meters.
    /// Stored alt values are in feet.
    /// </summary>
    public static string AltitudeLabel => Units == DistanceUnit.Miles ? "ft" : "m";

    public static double ToKilometers(double value) =>
        Units == DistanceUnit.Miles ? value * 1.609344 : value;

    public static double FromKilometers(double kilometers) =>
        Units == DistanceUnit.Miles ? kilometers / 1.609344 : kilometers;

    /// <summary>
    /// Converts a stored feet value into the altitude unit shown to the user.
    /// </summary>
    public static double FromFeet(double feet) =>
        Units == DistanceUnit.Miles ? feet : feet * 0.3048;

    /// <summary>
    /// Converts an altitude typed by the user into the feet stored in the database.
    /// </summary>
    public static double ToFeet(double value) =>
        Units == DistanceUnit.Miles ? value : value / 0.3048;
}
