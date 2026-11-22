using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CompassTrackerExplorer.Services;

/// <summary>
/// The complete filter applied in the database view and used by the KML export:
/// an optional spatial filter (radius or geofence) plus optional row detail
/// filters. Altitude thresholds are stored in feet and distances in kilometers
/// so they survive a change of the user-facing units.
/// </summary>
public sealed class ReadingFilter
{
    public SpatialFilter? Spatial { get; init; }

    /// <summary>
    /// Keeps rows whose AGL (LOS_Alt - Alt) is at or below this value, in feet.
    /// Rows without both altitudes are excluded when this is set.
    /// </summary>
    public double? MaxAglFeet { get; init; }

    /// <summary>
    /// Keeps rows whose predicted landing altitude is at or below this value,
    /// in feet. Rows without an altitude are excluded when this is set.
    /// </summary>
    public double? MaxAltFeet { get; init; }

    public DateOnly? StartDate { get; init; }

    public DateOnly? EndDate { get; init; }

    /// <summary>
    /// Wildcard pattern for the sonde id. <c>*</c> matches any run of
    /// characters, <c>?</c> one character, and <c>#</c> one digit.
    /// </summary>
    public string? SondeIdPattern { get; init; }

    public bool ExcludeRecovered { get; init; }

    /// <summary>
    /// Keeps only rows flagged as favorites.
    /// </summary>
    public bool FavoritesOnly { get; init; }

    /// <summary>
    /// Keeps only rows flagged for deletion.
    /// </summary>
    public bool MarkDeleteOnly { get; init; }

    /// <summary>
    /// Keeps rows at or below this great-circle distance from
    /// <see cref="MaxDistanceReference"/>, in kilometers. Rows without a
    /// position are excluded when this is set.
    /// </summary>
    public double? MaxDistanceKilometers { get; init; }

    /// <summary>
    /// The position used by <see cref="MaxDistanceKilometers"/>, captured when
    /// the filter is applied so later changes to the Settings or alternate
    /// reference position do not change the filtered results.
    /// </summary>
    public GeoPoint? MaxDistanceReference { get; init; }

    private Regex? _sondePatternRegex;

    public bool HasSpatial => Spatial is not null;

    public bool HasAttributes =>
        MaxAglFeet is not null ||
        MaxAltFeet is not null ||
        MaxDistanceKilometers is not null ||
        StartDate is not null ||
        EndDate is not null ||
        !string.IsNullOrWhiteSpace(SondeIdPattern) ||
        ExcludeRecovered ||
        FavoritesOnly ||
        MarkDeleteOnly;

    public bool IsEmpty => !HasSpatial && !HasAttributes;

    /// <summary>
    /// Start of the start date in local time, expressed in UTC. Comparison is
    /// inclusive.
    /// </summary>
    public DateTimeOffset? StartUtc => StartDate is { } date ? ToUtcStartOfLocalDay(date) : null;

    /// <summary>
    /// Start of the day after the end date in local time, expressed in UTC.
    /// Comparison is exclusive so the whole end date is included.
    /// </summary>
    public DateTimeOffset? EndUtcExclusive => EndDate is { } date ? ToUtcStartOfLocalDay(date.AddDays(1)) : null;

    /// <summary>
    /// Cheap bounds used to pre-filter the database by max distance, or null
    /// when no usable distance reference is available.
    /// </summary>
    public (double MinLat, double MaxLat, double MinLon, double MaxLon)? GetMaxDistanceBounds() =>
        MaxDistanceKilometers is { } kilometers && MaxDistanceReference is { } reference
            ? GeoMath.GetBoundingBox(reference.Latitude, reference.Longitude, kilometers)
            : null;

    /// <summary>
    /// AGL in stored units (feet), or null when either altitude is missing.
    /// </summary>
    public static double? GetAgl(double? losAlt, double? alt) =>
        losAlt is { } los && alt is { } landing ? los - landing : null;

    /// <summary>
    /// Exact containment test applied after the database pre-filter. The
    /// numeric, flag, and date criteria are already enforced by SQL, so only
    /// the exact distance, spatial test, and sonde id pattern are repeated here.
    /// </summary>
    public bool Matches(StoredRadiosondeReading row) =>
        Matches(row.RadiosondeId, row.Lat, row.Lon);

    /// <summary>
    /// Exact test for the criteria that cannot be fully enforced in SQL. Used
    /// both for loaded rows and for bulk updates that only need a row's
    /// identity and position.
    /// </summary>
    public bool Matches(string sondeId, double? latitude, double? longitude)
    {
        if (Spatial is not null)
        {
            if (latitude is not { } lat || longitude is not { } lon)
            {
                // An unknown position can never be inside the filter region, so a
                // "fence out" filter keeps it.
                return Spatial.KeepsRowsWithoutPosition;
            }

            if (!Spatial.Contains(lat, lon))
            {
                return false;
            }
        }

        if (MaxDistanceKilometers is { } maxDistance)
        {
            var distance = DistanceDisplay.DistanceKilometers(latitude, longitude, MaxDistanceReference);
            if (distance is null || distance > maxDistance)
            {
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(SondeIdPattern))
        {
            _sondePatternRegex ??= SondeIdPatternMatcher.CreateRegex(SondeIdPattern);
            if (!_sondePatternRegex.IsMatch(sondeId))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Returns a copy with a different spatial filter, keeping the row filters.
    /// </summary>
    public ReadingFilter WithSpatial(SpatialFilter? spatial) => new()
    {
        Spatial = spatial,
        MaxAglFeet = MaxAglFeet,
        MaxAltFeet = MaxAltFeet,
        StartDate = StartDate,
        EndDate = EndDate,
        SondeIdPattern = SondeIdPattern,
        ExcludeRecovered = ExcludeRecovered,
        FavoritesOnly = FavoritesOnly,
        MarkDeleteOnly = MarkDeleteOnly,
        MaxDistanceKilometers = MaxDistanceKilometers,
        MaxDistanceReference = MaxDistanceReference
    };

    public ReadingFilter WithFavoritesOnly(bool value) => new()
    {
        Spatial = Spatial,
        MaxAglFeet = MaxAglFeet,
        MaxAltFeet = MaxAltFeet,
        StartDate = StartDate,
        EndDate = EndDate,
        SondeIdPattern = SondeIdPattern,
        ExcludeRecovered = ExcludeRecovered,
        FavoritesOnly = value,
        MarkDeleteOnly = MarkDeleteOnly,
        MaxDistanceKilometers = MaxDistanceKilometers,
        MaxDistanceReference = MaxDistanceReference
    };

    public ReadingFilter WithMarkDeleteOnly(bool value) => new()
    {
        Spatial = Spatial,
        MaxAglFeet = MaxAglFeet,
        MaxAltFeet = MaxAltFeet,
        StartDate = StartDate,
        EndDate = EndDate,
        SondeIdPattern = SondeIdPattern,
        ExcludeRecovered = ExcludeRecovered,
        FavoritesOnly = FavoritesOnly,
        MarkDeleteOnly = value,
        MaxDistanceKilometers = MaxDistanceKilometers,
        MaxDistanceReference = MaxDistanceReference
    };

    /// <summary>
    /// Human-readable summary used in status text and export messages.
    /// </summary>
    public string Describe()
    {
        if (IsEmpty)
        {
            return "all rows";
        }

        var parts = new List<string>();

        if (Spatial is not null)
        {
            parts.Add(Spatial.Describe());
        }

        if (MaxAglFeet is { } maxAgl)
        {
            parts.Add($"AGL at or below {FormatAltitude(maxAgl)}");
        }

        if (MaxAltFeet is { } maxAlt)
        {
            parts.Add($"landing altitude at or below {FormatAltitude(maxAlt)}");
        }

        if (MaxDistanceKilometers is { } maxDistance)
        {
            parts.Add($"distance at or below {FormatDistance(maxDistance)}");
        }

        if (StartDate is { } start && EndDate is { } end)
        {
            parts.Add($"received {FormatDate(start)} to {FormatDate(end)} local time");
        }
        else if (StartDate is { } onlyStart)
        {
            parts.Add($"received on or after {FormatDate(onlyStart)} local time");
        }
        else if (EndDate is { } onlyEnd)
        {
            parts.Add($"received on or before {FormatDate(onlyEnd)} local time");
        }

        if (!string.IsNullOrWhiteSpace(SondeIdPattern))
        {
            parts.Add($"sonde ID like \"{SondeIdPattern}\"");
        }

        if (ExcludeRecovered)
        {
            parts.Add("recovered sondes excluded");
        }

        if (FavoritesOnly)
        {
            parts.Add("favorites only");
        }

        if (MarkDeleteOnly)
        {
            parts.Add("marked for deletion only");
        }

        return string.Join(", ", parts);
    }

    private static string FormatAltitude(double feet) =>
        $"{AppSettings.FromFeet(feet).ToString("0.##", CultureInfo.CurrentCulture)} {AppSettings.AltitudeLabel}";

    private static string FormatDistance(double kilometers) =>
        $"{AppSettings.FromKilometers(kilometers).ToString("0.##", CultureInfo.CurrentCulture)} {AppSettings.UnitsLabel}";

    private static string FormatDate(DateOnly date) =>
        date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateTimeOffset ToUtcStartOfLocalDay(DateOnly date)
    {
        var local = DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MinValue), DateTimeKind.Local);
        return new DateTimeOffset(local.ToUniversalTime(), TimeSpan.Zero);
    }
}

/// <summary>
/// Translates the <c>*</c>, <c>?</c>, and <c>#</c> wildcard pattern used for
/// sonde ids into a SQL LIKE pre-filter and an exact regular expression.
/// </summary>
public static class SondeIdPatternMatcher
{
    /// <summary>
    /// LIKE pattern used only to narrow the query. <c>#</c> becomes <c>_</c>
    /// because LIKE cannot express "digit", so the exact regex still runs.
    /// </summary>
    public static string ToSqlLikePattern(string pattern)
    {
        var builder = new StringBuilder(pattern.Length + 8);

        foreach (var character in pattern)
        {
            switch (character)
            {
                case '*':
                    builder.Append('%');
                    break;
                case '?':
                case '#':
                    builder.Append('_');
                    break;
                case '%':
                case '_':
                case '\\':
                    builder.Append('\\').Append(character);
                    break;
                default:
                    builder.Append(character);
                    break;
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// Case-insensitive exact matcher for the wildcard pattern.
    /// </summary>
    public static Regex CreateRegex(string pattern)
    {
        var builder = new StringBuilder("^");

        foreach (var character in pattern)
        {
            switch (character)
            {
                case '*':
                    builder.Append(".*");
                    break;
                case '?':
                    builder.Append('.');
                    break;
                case '#':
                    builder.Append("[0-9]");
                    break;
                default:
                    builder.Append(Regex.Escape(character.ToString()));
                    break;
            }
        }

        builder.Append('$');
        return new Regex(
            builder.ToString(),
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));
    }
}
