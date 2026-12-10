namespace CompassTrackerExplorer.Services;

/// <summary>
/// Centralizes writable app-data locations. Uses LocalApplicationData so the app
/// can run from non-writable install locations (for example Program Files).
/// </summary>
public static class AppPaths
{
    public static string AppDataDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CompassTrackerExplorer");

    public static string DatabaseDirectory => AppDataDirectory;

    public static string CrashLogPath => Path.Combine(AppDataDirectory, "crash.log");

    public static string EnsureAppDataDirectory()
    {
        Directory.CreateDirectory(AppDataDirectory);
        return AppDataDirectory;
    }
}
