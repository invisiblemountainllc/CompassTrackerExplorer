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
    private const string KmlShowReferenceCircleKey = "KmlShowReferenceCircle";
    private const string KmlClampToGroundKey = "KmlClampToGround";
    private const string KmlAutoColorKey = "KmlAutoColor";
    private const string KmlColorFieldKey = "KmlColorField";
    private const string KmlColorBinCountKey = "KmlColorBinCount";
    private const string KmlMarkerScaleKey = "KmlMarkerScale";
    private const string KmlMarkerIconKey = "KmlMarkerIcon";
    private const string ReferenceLatitudeKey = "ReferenceLatitude";
    private const string ReferenceLongitudeKey = "ReferenceLongitude";
    private const string ReferenceAltitudeKey = "ReferenceAltitudeFeet";
    private const string ReferenceRadiusKey = "ReferenceRadiusMeters";
    private const string AlternateReferenceLatitudeKey = "AlternateReferenceLatitude";
    private const string AlternateReferenceLongitudeKey = "AlternateReferenceLongitude";
    private const string UseAlternateReferenceKey = "UseAlternateReference";
    private const string SondeHubLatitudeKey = "SondeHubLatitude";
    private const string SondeHubLongitudeKey = "SondeHubLongitude";
    private const string SondeHubDistanceKey = "SondeHubDistance";
    private const string SondeHubLimitKey = "SondeHubLimit";
    private const string SondeHubFromKey = "SondeHubFrom";
    private const string SondeHubToKey = "SondeHubTo";
    private const string SondeHubQueryNoticeAcknowledgedKey = "SondeHubQueryNoticeAcknowledged";

    public const string DefaultMarkerColor = "#E81123";
    public const int MinKmlColorBinCount = 2;
    public const int MaxKmlColorBinCount = 5;
    public const int DefaultKmlColorBinCount = 3;
    public const double MinKmlMarkerScale = 0.5;
    public const double MaxKmlMarkerScale = 1.5;
    public const double DefaultKmlMarkerScale = 0.6;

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
    /// When true, the KML export draws a circle at the user reference position.
    /// The circle is an overlay only; it never filters the exported rows.
    /// </summary>
    public static bool KmlShowReferenceCircle
    {
        get => ApplicationData.Current.LocalSettings.Values[KmlShowReferenceCircleKey] as bool? ?? false;
        set => ApplicationData.Current.LocalSettings.Values[KmlShowReferenceCircleKey] = value;
    }

    /// <summary>
    /// When true, exported KML geometry includes
    /// &lt;altitudeMode&gt;clampToGround&lt;/altitudeMode&gt; so it follows the
    /// terrain. Enabled by default.
    /// </summary>
    public static bool KmlClampToGround
    {
        get => ApplicationData.Current.LocalSettings.Values[KmlClampToGroundKey] as bool? ?? true;
        set => ApplicationData.Current.LocalSettings.Values[KmlClampToGroundKey] = value;
    }

    /// <summary>
    /// When true, KML exports use multiple marker styles and assign each
    /// placemark to a color bin derived from the displayed database rows.
    /// </summary>
    public static bool KmlAutoColor
    {
        get => ApplicationData.Current.LocalSettings.Values[KmlAutoColorKey] as bool? ?? false;
        set => ApplicationData.Current.LocalSettings.Values[KmlAutoColorKey] = value;
    }

    /// <summary>
    /// Column whose displayed values determine the KML color bins.
    /// </summary>
    public static KmlColorField KmlColorField
    {
        get
        {
            var value = ApplicationData.Current.LocalSettings.Values[KmlColorFieldKey] as string;
            return Enum.TryParse<KmlColorField>(value, out var parsedField)
                ? parsedField
                : KmlColorField.Received;
        }
        set => ApplicationData.Current.LocalSettings.Values[KmlColorFieldKey] = value.ToString();
    }

    /// <summary>
    /// Number of marker color styles written to a KML document.
    /// </summary>
    public static int KmlColorBinCount
    {
        get
        {
            var value = ApplicationData.Current.LocalSettings.Values[KmlColorBinCountKey] as int?;
            return value is { } count
                ? Math.Clamp(count, MinKmlColorBinCount, MaxKmlColorBinCount)
                : DefaultKmlColorBinCount;
        }
        set => ApplicationData.Current.LocalSettings.Values[KmlColorBinCountKey] =
            Math.Clamp(value, MinKmlColorBinCount, MaxKmlColorBinCount);
    }

    /// <summary>
    /// Scale written to the KML IconStyle for exported placemarks.
    /// </summary>
    public static double KmlMarkerScale
    {
        get
        {
            var value = ApplicationData.Current.LocalSettings.Values[KmlMarkerScaleKey] as double?;
            return value is { } scale && double.IsFinite(scale)
                ? Math.Clamp(scale, MinKmlMarkerScale, MaxKmlMarkerScale)
                : DefaultKmlMarkerScale;
        }
        set => ApplicationData.Current.LocalSettings.Values[KmlMarkerScaleKey] =
            Math.Clamp(double.IsFinite(value) ? value : DefaultKmlMarkerScale,
                MinKmlMarkerScale, MaxKmlMarkerScale);
    }

    /// <summary>
    /// Icon written to the KML IconStyle for exported placemarks.
    /// </summary>
    public static KmlMarkerIcon KmlMarkerIcon
    {
        get
        {
            var value = ApplicationData.Current.LocalSettings.Values[KmlMarkerIconKey] as string;
            return Enum.TryParse<KmlMarkerIcon>(value, out var icon) && Enum.IsDefined(icon)
                ? icon
                : KmlMarkerIcon.SmallCircle;
        }
        set => ApplicationData.Current.LocalSettings.Values[KmlMarkerIconKey] = value.ToString();
    }

    /// <summary>
    /// Bin count to use for the selected color field. Recovery and Favorites
    /// are two-state fields, so they always use exactly two color styles.
    /// </summary>
    public static int EffectiveKmlColorBinCount =>
        KmlColorField.UsesTwoColors() ? MinKmlColorBinCount : KmlColorBinCount;

    /// <summary>
    /// User reference position in WGS 84 decimal degrees. Latitude/longitude and
    /// radius are required to draw the reference circle; altitude is informational
    /// and is stored in feet so it follows the app's existing altitude convention.
    /// Radius is stored in meters.
    /// </summary>
    public static double? ReferenceLatitude
    {
        get => GetDouble(ReferenceLatitudeKey);
        set => SetDouble(ReferenceLatitudeKey, value);
    }

    public static double? ReferenceLongitude
    {
        get => GetDouble(ReferenceLongitudeKey);
        set => SetDouble(ReferenceLongitudeKey, value);
    }

    public static double? ReferenceAltitudeFeet
    {
        get => GetDouble(ReferenceAltitudeKey);
        set => SetDouble(ReferenceAltitudeKey, value);
    }

    public static double? ReferenceRadiusMeters
    {
        get => GetDouble(ReferenceRadiusKey);
        set => SetDouble(ReferenceRadiusKey, value);
    }

    /// <summary>
    /// Alternate reference position entered on the Database page. Unlike the
    /// Settings reference position this one has no altitude or radius, and is
    /// used only for the Distance column when <see cref="UseAlternateReference"/>
    /// is enabled.
    /// </summary>
    public static double? AlternateReferenceLatitude
    {
        get => GetDouble(AlternateReferenceLatitudeKey);
        set => SetDouble(AlternateReferenceLatitudeKey, value);
    }

    public static double? AlternateReferenceLongitude
    {
        get => GetDouble(AlternateReferenceLongitudeKey);
        set => SetDouble(AlternateReferenceLongitudeKey, value);
    }

    /// <summary>
    /// False = use the User Reference Position from Settings. True = use the
    /// Alternate Ref Position from the Database page. Remembered across restarts.
    /// </summary>
    public static bool UseAlternateReference
    {
        get => ApplicationData.Current.LocalSettings.Values[UseAlternateReferenceKey] as bool? ?? false;
        set => ApplicationData.Current.LocalSettings.Values[UseAlternateReferenceKey] = value;
    }

    /// <summary>
    /// True when a usable Settings reference position (latitude and longitude)
    /// has been entered. Radius and altitude are not needed for distances.
    /// </summary>
    public static bool HasReferencePosition => IsValidPosition(ReferenceLatitude, ReferenceLongitude);

    public static bool HasAlternateReferencePosition =>
        IsValidPosition(AlternateReferenceLatitude, AlternateReferenceLongitude);

    /// <summary>
    /// The position used for the Database page Distance column. Selecting the
    /// alternate source never falls back to the Settings position when the
    /// alternate values are missing.
    /// </summary>
    public static GeoPoint? ActiveReferencePosition =>
        UseAlternateReference && HasAlternateReferencePosition
            ? new GeoPoint(AlternateReferenceLatitude!.Value, AlternateReferenceLongitude!.Value)
            : !UseAlternateReference && HasReferencePosition
                ? new GeoPoint(ReferenceLatitude!.Value, ReferenceLongitude!.Value)
                : null;

    /// <summary>
    /// True when the values needed to draw a reference circle are present and
    /// within range. Altitude is not required.
    /// </summary>
    public static bool HasReferenceCircle =>
        HasReferencePosition && ReferenceRadiusMeters is { } radius && radius > 0.0;

    private static bool IsValidPosition(double? latitude, double? longitude) =>
        latitude is { } lat && longitude is { } lon &&
        lat is >= -90.0 and <= 90.0 &&
        lon is >= -180.0 and <= 180.0 &&
        !double.IsNaN(lat) && !double.IsNaN(lon) &&
        !double.IsInfinity(lat) && !double.IsInfinity(lon);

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

    public static bool HasAcknowledgedSondeHubQueryNotice
    {
        get => ApplicationData.Current.LocalSettings.Values[SondeHubQueryNoticeAcknowledgedKey] as bool? ?? false;
        set => ApplicationData.Current.LocalSettings.Values[SondeHubQueryNoticeAcknowledgedKey] = value;
    }

    public static string UnitsLabel => Units == DistanceUnit.Miles ? "mi" : "km";

    /// <summary>
    /// Altitude follows the distance unit: miles use feet, kilometers use meters.
    /// Stored alt values are in feet.
    /// </summary>
    public static string AltitudeLabel => Units == DistanceUnit.Miles ? "ft" : "m";

    /// <summary>
    /// Reference radius uses kilometers/miles, like the database radius filter.
    /// Altitude keeps its own feet/meters unit (see <see cref="AltitudeLabel"/>).
    /// </summary>
    public static string ReferenceRadiusLabel => UnitsLabel;

    /// <summary>
    /// Converts a reference radius typed in the user's unit (miles or kilometers)
    /// into the meters used to store it.
    /// </summary>
    public static double ToReferenceMeters(double value) => ToMeters(value);

    /// <summary>
    /// Converts a reference radius typed in the given unit into meters. This
    /// overload is independent of the current <see cref="Units"/> setting so a
    /// value written with an explicit unit can be read back in any unit context.
    /// </summary>
    public static double ToReferenceMeters(double value, DistanceUnit units) => ToMeters(value, units);

    /// <summary>
    /// Converts a stored reference radius in meters into the user's unit
    /// (miles or kilometers).
    /// </summary>
    public static double FromReferenceMeters(double meters) => FromMeters(meters);

    /// <summary>
    /// Converts a stored reference radius in meters into the given unit.
    /// </summary>
    public static double FromReferenceMeters(double meters, DistanceUnit units) => FromMeters(meters, units);

    public static double ToKilometers(double value) =>
        Units == DistanceUnit.Miles ? value * 1.609344 : value;

    public static double FromKilometers(double kilometers) =>
        Units == DistanceUnit.Miles ? kilometers / 1.609344 : kilometers;

    /// <summary>
    /// Converts a distance typed in the user's unit (miles or kilometers) into
    /// meters, the unit the SondeHub query expects.
    /// </summary>
    public static double ToMeters(double value) => ToMeters(value, Units);

    /// <summary>
    /// Converts a distance typed in the given unit into meters.
    /// </summary>
    public static double ToMeters(double value, DistanceUnit units) =>
        units == DistanceUnit.Miles ? value * 1609.344 : value * 1000.0;

    /// <summary>
    /// Converts a distance in meters into the user's unit (miles or kilometers).
    /// </summary>
    public static double FromMeters(double meters) => FromMeters(meters, Units);

    /// <summary>
    /// Converts a distance in meters into the given unit.
    /// </summary>
    public static double FromMeters(double meters, DistanceUnit units) =>
        units == DistanceUnit.Miles ? meters / 1609.344 : meters / 1000.0;

    /// <summary>
    /// Converts a stored feet value into the altitude unit shown to the user.
    /// </summary>
    public static double FromFeet(double feet) => FromFeet(feet, Units);

    /// <summary>
    /// Converts a stored feet value into the altitude unit for the given distance unit:
    /// feet when using miles, meters when using kilometers.
    /// </summary>
    public static double FromFeet(double feet, DistanceUnit units) =>
        units == DistanceUnit.Miles ? feet : feet * 0.3048;

    /// <summary>
    /// Converts an altitude typed by the user into the feet stored in the database.
    /// </summary>
    public static double ToFeet(double value) => ToFeet(value, Units);

    /// <summary>
    /// Converts an altitude in the given unit into the stored feet value.
    /// </summary>
    public static double ToFeet(double value, DistanceUnit units) =>
        units == DistanceUnit.Miles ? value : value / 0.3048;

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
