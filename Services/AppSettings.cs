using System.Globalization;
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
    private const string KmlShowGeofenceKey = "KmlShowGeofence";
    private const string KmlShowRadiusCircleKey = "KmlShowRadiusCircle";
    private const string SondeHubLatitudeKey = "SondeHubLatitude";
    private const string SondeHubLongitudeKey = "SondeHubLongitude";
    private const string SondeHubDistanceKey = "SondeHubDistance";
    private const string SondeHubLimitKey = "SondeHubLimit";
    private const string SondeHubFromKey = "SondeHubFrom";
    private const string SondeHubToKey = "SondeHubTo";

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

    /// <summary>
    /// When true, the KML export draws the saved geofence polygon around the
    /// exported rows (only when the export is filtered by a geofence).
    /// </summary>
    public static bool KmlShowGeofence
    {
        get => ApplicationData.Current.LocalSettings.Values[KmlShowGeofenceKey] as bool? ?? true;
        set => ApplicationData.Current.LocalSettings.Values[KmlShowGeofenceKey] = value;
    }

    /// <summary>
    /// When true, the KML export draws a circle showing the marker search range:
    /// the applied radius filter when there is one, otherwise an estimate derived
    /// from the exported markers.
    /// </summary>
    public static bool KmlShowRadiusCircle
    {
        get => ApplicationData.Current.LocalSettings.Values[KmlShowRadiusCircleKey] as bool? ?? true;
        set => ApplicationData.Current.LocalSettings.Values[KmlShowRadiusCircleKey] = value;
    }

    /// <summary>
    /// Last used SondeHub query options, restored on the import page.
    /// </summary>
    public static double? SondeHubLatitude
    {
        get => GetDouble(SondeHubLatitudeKey);
        set => SetDouble(SondeHubLatitudeKey, value);
    }

    public static double? SondeHubLongitude
    {
        get => GetDouble(SondeHubLongitudeKey);
        set => SetDouble(SondeHubLongitudeKey, value);
    }

    /// <summary>
    /// Search radius around the query location, in meters.
    /// </summary>
    public static double? SondeHubDistanceMeters
    {
        get => GetDouble(SondeHubDistanceKey);
        set => SetDouble(SondeHubDistanceKey, value);
    }

    public static int? SondeHubLimit
    {
        get => ApplicationData.Current.LocalSettings.Values[SondeHubLimitKey] as int?;
        set => SetValue(SondeHubLimitKey, value);
    }

    public static DateOnly? SondeHubFrom
    {
        get => GetDate(SondeHubFromKey);
        set => SetDate(SondeHubFromKey, value);
    }

    public static DateOnly? SondeHubTo
    {
        get => GetDate(SondeHubToKey);
        set => SetDate(SondeHubToKey, value);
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
    /// Converts a distance typed in the user's unit (miles or kilometers) into
    /// meters, the unit the SondeHub query expects.
    /// </summary>
    public static double ToMeters(double value) => ToKilometers(value) * 1000;

    /// <summary>
    /// Converts a distance in meters into the user's unit (miles or kilometers).
    /// </summary>
    public static double FromMeters(double meters) => FromKilometers(meters / 1000);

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

    private static double? GetDouble(string key) =>
        ApplicationData.Current.LocalSettings.Values[key] as double?;

    private static void SetDouble(string key, double? value) => SetValue(key, value);

    private static void SetValue(string key, object? value)
    {
        if (value is null)
        {
            ApplicationData.Current.LocalSettings.Values.Remove(key);
        }
        else
        {
            ApplicationData.Current.LocalSettings.Values[key] = value;
        }
    }

    private static DateOnly? GetDate(string key) =>
        ApplicationData.Current.LocalSettings.Values[key] is string text &&
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value)
            ? value
            : null;

    private static void SetDate(string key, DateOnly? value) =>
        SetValue(key, value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
}
