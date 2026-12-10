using CompassTrackerExplorer.Services;
using Microsoft.UI.Xaml;
using System.Text;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace CompassTrackerExplorer;

/// <summary>
/// Provides application-specific behavior to supplement the default Application class.
/// </summary>
public partial class App : Application
{
    private Window? _window;

    /// <summary>
    /// Shared local SQLite database used by the app.
    /// </summary>
    public static DatabaseService Database { get; } = new();

    /// <summary>
    /// The main application window. Pages use it for window-scoped pickers.
    /// </summary>
    public Window? RootWindow => _window;

    /// <summary>
    /// Initializes the singleton application object.  This is the first line of authored code
    /// executed, and as such is the logical equivalent of main() or WinMain().
    /// </summary>
    public App()
    {
        InitializeComponent();
        UnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    /// <summary>
    /// Invoked when the application is launched.
    /// </summary>
    /// <param name="args">Details about the launch request and process.</param>
    protected override async void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        try
        {
            await Database.InitializeAsync();
            await DatabaseArchiveService.InitializeAllAsync();
        }
        catch (Exception ex)
        {
            LogCrash(ex, "Database initialization failed");
            System.Diagnostics.Debug.WriteLine($"Database initialization failed: {ex}");
        }

        try
        {
            _window = new MainWindow();
            _window.Activate();
        }
        catch (Exception ex)
        {
            LogCrash(ex, "Main window creation/activation failed");
            throw;
        }
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        LogCrash(e.Exception, "Application.UnhandledException");
    }

    private static void OnAppDomainUnhandledException(object? sender, System.UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            LogCrash(ex, "AppDomain.CurrentDomain.UnhandledException");
        }
        else
        {
            LogCrash(new Exception(e.ExceptionObject?.ToString() ?? "Unknown AppDomain unhandled exception"),
                "AppDomain.CurrentDomain.UnhandledException");
        }
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        LogCrash(e.Exception, "TaskScheduler.UnobservedTaskException");
    }

    internal static void LogCrash(Exception exception, string context)
    {
        try
        {
            var directory = AppPaths.EnsureAppDataDirectory();
            var path = Path.Combine(directory, "crash.log");
            var builder = new StringBuilder();
            builder.AppendLine("==== CompassTrackerExplorer crash ====");
            builder.AppendLine($"UTC: {DateTimeOffset.UtcNow:O}");
            builder.AppendLine($"Local: {DateTimeOffset.Now:O}");
            builder.AppendLine($"Version: {AppInfo.VersionName} ({AppInfo.VersionCode})");
            builder.AppendLine($"OS: {Environment.OSVersion}");
            builder.AppendLine($".NET: {Environment.Version}");
            builder.AppendLine($"ProcessPath: {Environment.ProcessPath}");
            builder.AppendLine($"BaseDirectory: {AppContext.BaseDirectory}");
            builder.AppendLine($"CurrentDirectory: {Environment.CurrentDirectory}");
            builder.AppendLine($"Context: {context}");
            builder.AppendLine();
            AppendException(builder, exception, "Exception");
            builder.AppendLine();

            File.AppendAllText(path, builder.ToString());
        }
        catch
        {
            // Never throw from crash logging.
        }
    }

    private static void AppendException(StringBuilder builder, Exception? exception, string label, int depth = 0)
    {
        if (exception is null)
        {
            builder.AppendLine($"{label}: <null>");
            return;
        }

        var indent = new string(' ', depth * 2);
        builder.AppendLine($"{indent}{label}: {exception.GetType().FullName}");
        builder.AppendLine($"{indent}Message: {exception.Message}");
        builder.AppendLine($"{indent}HResult: 0x{exception.HResult:X8}");
        builder.AppendLine($"{indent}StackTrace:");
        builder.AppendLine(exception.StackTrace ?? "<no stack trace>");

        if (exception is AggregateException aggregate)
        {
            var i = 0;
            foreach (var inner in aggregate.InnerExceptions)
            {
                AppendException(builder, inner, $"{label}.Inner[{i}]", depth + 1);
                i++;
            }
        }
        else if (exception.InnerException is not null)
        {
            AppendException(builder, exception.InnerException, $"{label}.InnerException", depth + 1);
        }
    }
}
