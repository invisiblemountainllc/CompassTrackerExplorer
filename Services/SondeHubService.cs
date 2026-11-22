using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace CompassTrackerExplorer.Services;

/// <summary>
/// Options for a SondeHub <c>/sondes/summary</c> query. Values left unset are
/// omitted from the request so the server defaults apply.
/// </summary>
public sealed record SondeHubQuery
{
    public double? Latitude { get; init; }

    public double? Longitude { get; init; }

    /// <summary>
    /// Search radius around the latitude/longitude, in meters.
    /// </summary>
    public double? DistanceMeters { get; init; }

    public int? Limit { get; init; }

    public DateTimeOffset? From { get; init; }

    public DateTimeOffset? To { get; init; }

    public bool PredictionsOnly { get; init; }

    /// <summary>
    /// Builds the request URI, escaping each parameter the way the SondeHub
    /// web UI does.
    /// </summary>
    public Uri BuildUri()
    {
        var query = new StringBuilder();

        Append(query, "limit", Limit?.ToString(CultureInfo.InvariantCulture));
        Append(query, "lat", Latitude?.ToString("R", CultureInfo.InvariantCulture));
        Append(query, "lon", Longitude?.ToString("R", CultureInfo.InvariantCulture));
        // SondeHub rejects a fractional distance, so always send whole meters.
        Append(query, "distance", DistanceMeters?.ToString("0", CultureInfo.InvariantCulture));
        Append(query, "from", From?.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture));
        Append(query, "to", To?.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture));

        if (PredictionsOnly)
        {
            Append(query, "predictions_only", "true");
        }

        return new Uri(SondeHubService.Endpoint + query);
    }

    private static void Append(StringBuilder builder, string name, string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        builder.Append(builder.Length == 0 ? '?' : '&');
        builder.Append(name).Append('=').Append(Uri.EscapeDataString(value));
    }
}

/// <summary>
/// Result of querying SondeHub and mapping the response to database rows.
/// </summary>
public sealed record SondeHubImportResult(
    IReadOnlyList<RadiosondeReading> Readings,
    int RadiosondeCount,
    int SkippedSondes,
    IReadOnlyList<string> Errors);

/// <summary>
/// Queries the SondeHub v2 summary API and maps each radiosonde to a single
/// database row: the predicted landing position becomes the row's Lat/Lon/Alt
/// and the most recent summary entry supplies the line-of-sight position, time,
/// velocity, and type.
/// </summary>
public sealed class SondeHubService
{
    public const string Endpoint = "https://api.v2.sondehub.org/sondes/summary";

    private const int MaxReportedErrors = 10;

    private static readonly HttpClient Http = CreateHttpClient();

    /// <summary>
    /// Requests the summary for the given query and maps the response.
    /// </summary>
    public static async Task<SondeHubImportResult> QueryAsync(
        SondeHubQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        using var response = await Http.GetAsync(
            query.BuildUri(),
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"SondeHub returned {(int)response.StatusCode} {response.ReasonPhrase}. {DescribeError(body)}".Trim());
        }

        return Parse(body);
    }

    /// <summary>
    /// Maps a SondeHub summary response. One row is produced per radiosonde.
    /// </summary>
    public static SondeHubImportResult Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("radiosondes", out var radiosondes) ||
            radiosondes.ValueKind != JsonValueKind.Object)
        {
            return new SondeHubImportResult([], 0, 0, []);
        }

        var readings = new List<RadiosondeReading>();
        var errors = new List<string>();
        var radiosondeCount = 0;
        var skipped = 0;

        foreach (var sonde in radiosondes.EnumerateObject())
        {
            radiosondeCount++;

            RadiosondeReading? reading;
            try
            {
                reading = MapReading(sonde.Name, sonde.Value);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                reading = null;
                AddError(errors, $"\"{sonde.Name}\": {ex.Message}");
                skipped++;
                continue;
            }

            if (reading is null)
            {
                AddError(errors, $"\"{sonde.Name}\": missing landing prediction or summary data.");
                skipped++;
                continue;
            }

            readings.Add(reading);
        }

        return new SondeHubImportResult(readings, radiosondeCount, skipped, errors);
    }

    private static RadiosondeReading? MapReading(string id, JsonElement sonde)
    {
        if (sonde.ValueKind != JsonValueKind.Object ||
            !sonde.TryGetProperty("predicted_landing", out var landing) ||
            landing.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var lat = GetDouble(landing, "lat");
        var lon = GetDouble(landing, "lon");
        if (lat is null || lon is null)
        {
            return null;
        }

        var last = GetLastSummaryEntry(sonde);
        if (last is null)
        {
            return null;
        }

        var entry = last.Value;

        var recovered = GetRecovered(sonde);
        var recoveredBy = recovered == true ? GetRecoveryString(sonde, "recovered_by") : null;
        var notes = recovered == true ? GetRecoveryString(sonde, "description") : null;

        return new RadiosondeReading(
            id,
            recovered,
            lat,
            lon,
            ToFeet(GetDouble(landing, "alt")),
            GetTimestamp(entry, "datetime"),
            GetDouble(entry, "lat"),
            GetDouble(entry, "lon"),
            ToFeet(GetDouble(entry, "alt")),
            ToVelocityUnit(GetDouble(entry, "vel_h")),
            ToVelocityUnit(GetDouble(entry, "vel_v")),
            GetString(entry, "type"),
            recoveredBy,
            notes,
            false,
            false);
    }

    /// <summary>
    /// SondeHub reports altitude in meters, while the database stores altitude
    /// in feet (see <see cref="AppSettings"/>). Convert on the way in so the
    /// altitude and AGL filters keep working; the UI converts back to meters for
    /// display when the user's distance unit is kilometers.
    /// </summary>
    private static double? ToFeet(double? meters) => meters is { } value ? value / 0.3048 : null;

    /// <summary>
    /// SondeHub reports velocity in meters/second. When the app is set to
    /// Imperial units, store velocity as feet/minute to stay consistent with the
    /// selected unit system; Metric keeps meters/second.
    /// </summary>
    private static double? ToVelocityUnit(double? metersPerSecond)
    {
        if (metersPerSecond is not { } value)
        {
            return null;
        }

        return AppSettings.Units == DistanceUnit.Miles
            ? value * (60.0 / 0.3048)
            : value;
    }

    /// <summary>
    /// Returns the most recent summary entry. SondeHub returns the entries as an
    /// array ordered oldest to newest, but some schemas describe the collection
    /// as an object keyed by <c>additionalProp1</c>, <c>additionalProp2</c>, and
    /// so on, so both shapes are handled and the last entry wins.
    /// </summary>
    private static JsonElement? GetLastSummaryEntry(JsonElement sonde)
    {
        if (!sonde.TryGetProperty("summary", out var summary))
        {
            return null;
        }

        if (summary.ValueKind == JsonValueKind.Array)
        {
            JsonElement? last = null;
            foreach (var entry in summary.EnumerateArray())
            {
                if (entry.ValueKind == JsonValueKind.Object)
                {
                    last = entry;
                }
            }

            return last;
        }

        if (summary.ValueKind == JsonValueKind.Object)
        {
            JsonElement? last = null;
            foreach (var property in summary.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.Object)
                {
                    last = property.Value;
                }
            }

            return last;
        }

        return null;
    }

    private static void AddError(List<string> errors, string message)
    {
        if (errors.Count < MaxReportedErrors)
        {
            errors.Add(message);
        }
    }

    private static string DescribeError(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("detail", out var detail))
            {
                return detail.ValueKind == JsonValueKind.String
                    ? detail.GetString() ?? string.Empty
                    : detail.ToString();
            }
        }
        catch (JsonException)
        {
            // Fall through to the raw body.
        }

        body = body.Trim();
        return body.Length > 300 ? body[..300] : body;
    }

    private static double? GetDouble(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetDouble(out var number) => number,
            JsonValueKind.String when double.TryParse(
                value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null
        };
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool? GetBool(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };
    }

    private static bool? GetRecovered(JsonElement sonde)
    {
        if (!sonde.TryGetProperty("recovery", out var recovery))
        {
            return null;
        }

        if (recovery.ValueKind == JsonValueKind.Object)
        {
            return GetBool(recovery, "recovered");
        }

        return recovery.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };
    }

    private static string? GetRecoveryString(JsonElement sonde, string name)
    {
        if (!sonde.TryGetProperty("recovery", out var recovery) ||
            recovery.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return GetString(recovery, name);
    }

    private static DateTimeOffset? GetTimestamp(JsonElement element, string name)
    {
        var text = GetString(element, name);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return DateTimeOffset.TryParse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var result)
            ? result
            : null;
    }

    private static HttpClient CreateHttpClient()
    {
        // SondeHub gzips its responses, so decompress them transparently.
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All
        };

        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(30)
        };

        client.DefaultRequestHeaders.UserAgent.ParseAdd("CompassTrackerExplorer/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return client;
    }
}
