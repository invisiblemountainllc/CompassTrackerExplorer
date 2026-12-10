using System.Text.Json;
using System.Text.Json.Nodes;

namespace CompassTrackerExplorer.Services;

/// <summary>
/// Simple persisted key/value settings store backed by a JSON file in LocalApplicationData.
/// This avoids dependencies on package identity and is writable in unpackaged installs.
/// </summary>
internal static class LocalSettingsStore
{
    private static readonly object Gate = new();
    private static JsonObject? _cache;

    public static string SettingsPath => Path.Combine(AppPaths.EnsureAppDataDirectory(), "settings.json");

    public static T? Get<T>(string key)
    {
        lock (Gate)
        {
            var cache = EnsureLoaded();
            if (!cache.TryGetPropertyValue(key, out var node) || node is null)
            {
                return default;
            }

            try
            {
                if (node is not JsonValue value)
                {
                    return default;
                }

                if (typeof(T) == typeof(string))
                {
                    if (value.TryGetValue<string>(out var s)) return (T?)(object?)s;
                    return (T?)(object?)value.ToString();
                }
                if (typeof(T) == typeof(bool) || typeof(T) == typeof(bool?))
                {
                    if (value.TryGetValue<bool>(out var b)) return (T)(object)b;
                }
                if (typeof(T) == typeof(int) || typeof(T) == typeof(int?))
                {
                    if (value.TryGetValue<int>(out var i)) return (T)(object)i;
                    if (value.TryGetValue<long>(out var l) && l is >= int.MinValue and <= int.MaxValue) return (T)(object)(int)l;
                }
                if (typeof(T) == typeof(double) || typeof(T) == typeof(double?))
                {
                    if (value.TryGetValue<double>(out var d)) return (T)(object)d;
                }

                return default;
            }
            catch
            {
                return default;
            }
        }
    }

    public static bool Contains(string key)
    {
        lock (Gate)
        {
            return EnsureLoaded().ContainsKey(key);
        }
    }

    public static void Set<T>(string key, T? value)
    {
        lock (Gate)
        {
            var cache = EnsureLoaded();
            if (value is null)
            {
                cache.Remove(key);
            }
            else
            {
                cache[key] = ToNode(value);
            }

            Save(cache);
        }
    }

    public static void Remove(string key)
    {
        lock (Gate)
        {
            var cache = EnsureLoaded();
            if (cache.Remove(key))
            {
                Save(cache);
            }
        }
    }

    private static JsonNode? ToNode<T>(T value) => value switch
    {
        string s => JsonValue.Create(s),
        bool b => JsonValue.Create(b),
        int i => JsonValue.Create(i),
        long l => JsonValue.Create(l),
        double d => JsonValue.Create(d),
        float f => JsonValue.Create(f),
        DateTimeOffset dto => JsonValue.Create(dto.ToString("O")),
        _ => JsonValue.Create(value?.ToString())
    };

    private static JsonObject EnsureLoaded()
    {
        if (_cache is not null)
        {
            return _cache;
        }

        var path = SettingsPath;
        if (File.Exists(path))
        {
            try
            {
                var node = JsonNode.Parse(File.ReadAllText(path));
                _cache = node as JsonObject ?? new JsonObject();
                return _cache;
            }
            catch
            {
                // Corrupt settings file; fall back to defaults.
            }
        }

        _cache = new JsonObject();
        return _cache;
    }

    private static void Save(JsonObject cache)
    {
        var path = SettingsPath;
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var temp = path + ".tmp";
        File.WriteAllText(temp, cache.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, overwrite: true);
    }
}

