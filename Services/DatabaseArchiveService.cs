using System.IO;
using Windows.Storage;

namespace CompassTrackerExplorer.Services;

/// <summary>
/// Manages the ten fixed archive databases (archive1.db ... archive10.db) that
/// live next to the main database. The physical file names never change; users
/// may give each archive an alias, which is stored in the app's local settings.
/// The databases always exist, but they may be empty.
/// </summary>
public static class DatabaseArchiveService
{
    public const int ArchiveCount = 10;

    private static readonly DatabaseService?[] Services = new DatabaseService?[ArchiveCount];
    private static readonly object Gate = new();

    /// <summary>
    /// Physical file name of an archive, for example "archive1.db". Index is
    /// zero-based, so index 0 is archive1.db.
    /// </summary>
    public static string GetPhysicalName(int index)
    {
        ValidateIndex(index);
        return $"archive{index + 1}.db";
    }

    /// <summary>
    /// Full path of an archive database inside the app's local folder.
    /// </summary>
    public static string GetPath(int index) =>
        Path.Combine(ApplicationData.Current.LocalFolder.Path, GetPhysicalName(index));

    /// <summary>
    /// The shared database service for an archive, created on first use.
    /// </summary>
    public static DatabaseService GetService(int index)
    {
        ValidateIndex(index);
        lock (Gate)
        {
            return Services[index] ??= new DatabaseService(GetPath(index));
        }
    }

    /// <summary>
    /// Creates every archive database and its schema if it does not exist yet.
    /// Safe to call more than once.
    /// </summary>
    public static async Task InitializeAllAsync()
    {
        for (var i = 0; i < ArchiveCount; i++)
        {
            await GetService(i).InitializeAsync();
        }
    }

    /// <summary>
    /// The user-defined alias for an archive, or null when none is set.
    /// </summary>
    public static string? GetAlias(int index)
    {
        ValidateIndex(index);
        return ApplicationData.Current.LocalSettings.Values[AliasKey(index)] as string;
    }

    /// <summary>
    /// Sets or clears an archive's alias. Blank values clear the alias.
    /// </summary>
    public static void SetAlias(int index, string? alias)
    {
        ValidateIndex(index);
        var key = AliasKey(index);
        var trimmed = alias?.Trim();

        if (string.IsNullOrEmpty(trimmed))
        {
            ApplicationData.Current.LocalSettings.Values.Remove(key);
        }
        else
        {
            ApplicationData.Current.LocalSettings.Values[key] = trimmed;
        }
    }

    /// <summary>
    /// The name shown to the user: the alias when one is set, otherwise the
    /// physical file name.
    /// </summary>
    public static string GetDisplayName(int index) =>
        GetAlias(index) is { Length: > 0 } alias ? alias : GetPhysicalName(index);

    private static string AliasKey(int index) => $"ArchiveAlias{index + 1}";

    private static void ValidateIndex(int index)
    {
        if (index < 0 || index >= ArchiveCount)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }
    }
}
