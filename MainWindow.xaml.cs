using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using CompassTrackerExplorer.Services;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.Windows.Storage.Pickers;
using Windows.Graphics;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace CompassTrackerExplorer;

/// <summary>
/// The application window. Hosts the hamburger menu and a Frame that displays
/// the import, database, and settings pages.
/// </summary>
public sealed partial class MainWindow : Window
{
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        AppWindow.SetIcon("Assets/AppIcon.ico");

        // Size the window wide enough for the database filter panel and all
        // database columns (physical pixels).
        var hwnd = Win32Interop.GetWindowFromWindowId(AppWindow.Id);
        var scale = GetDpiForWindow(hwnd) / 96.0;
        AppWindow.Resize(new SizeInt32((int)(1280 * scale), (int)(720 * scale)));

        // Navigate the root frame to the main page on startup.
        RootFrame.Navigate(typeof(MainPage));
    }

    private bool _exportInProgress;
    private bool _dialogOpen;

    private async void Nav_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        try
        {
            if (args.IsSettingsInvoked)
            {
                NavigateTo(typeof(SettingsPage));
                return;
            }

            switch (args.InvokedItemContainer?.Tag as string)
            {
                case "import":
                    NavigateTo(typeof(MainPage));
                    break;
                case "database":
                    NavigateTo(typeof(DatabasePage));
                    break;
                case "geofences":
                    NavigateTo(typeof(GeofencesPage));
                    break;
                case "managedatabases":
                    NavigateTo(typeof(ManageDatabasesPage));
                    break;
                case "dbutilities":
                    NavigateTo(typeof(DbUtilitiesPage));
                    break;
                case "about":
                    NavigateTo(typeof(AboutPage));
                    break;
                case "earth":
                    await OpenGoogleEarthAsync();
                    break;
                case "sondehub":
                    await OpenSondeHubAsync();
                    break;
            }
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("Unexpected error", ex.Message);
        }
    }

    private void NavigateTo(Type pageType)
    {
        if (RootFrame.CurrentSourcePageType == pageType)
        {
            return;
        }

        if (pageType == typeof(SettingsPage))
        {
            RootFrame.Navigate(pageType, null, new SuppressNavigationTransitionInfo());
        }
        else
        {
            RootFrame.Navigate(pageType);
        }
    }

    private void RootFrame_Navigated(object sender, Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        if (e.SourcePageType == typeof(SettingsPage))
        {
            Nav.SelectedItem = Nav.SettingsItem;
            return;
        }

        var tag = e.SourcePageType == typeof(DatabasePage) ? "database"
            : e.SourcePageType == typeof(GeofencesPage) ? "geofences"
            : e.SourcePageType == typeof(ManageDatabasesPage) ? "managedatabases"
            : e.SourcePageType == typeof(DbUtilitiesPage) ? "dbutilities"
            : e.SourcePageType == typeof(AboutPage) ? "about"
            : "import";

        foreach (var item in Nav.MenuItems)
        {
            if (item is NavigationViewItem navItem && navItem.Tag as string == tag)
            {
                Nav.SelectedItem = navItem;
                return;
            }
        }

        foreach (var item in Nav.FooterMenuItems)
        {
            if (item is NavigationViewItem navItem && navItem.Tag as string == tag)
            {
                Nav.SelectedItem = navItem;
                return;
            }
        }
    }

    internal async Task ExportKmlAsync(IReadOnlyList<StoredRadiosondeReading>? colorSourceRows = null)
    {
        if (_exportInProgress)
        {
            return;
        }

        _exportInProgress = true;
        var filter = FilterState.Current;
        var colorOptions = new KmlColorOptions(
            AppSettings.KmlAutoColor,
            AppSettings.KmlColorField,
            AppSettings.EffectiveKmlColorBinCount);

        try
        {
            var rows = await App.Database.GetRadiosondeReadingsAsync(int.MaxValue, filter);
            if (rows.Count == 0)
            {
                await ShowMessageAsync(
                    "Nothing to export",
                    filter is null
                        ? "The database has no rows yet. Import a CSV first."
                        : $"No rows match the current filter ({filter.Describe()}). Widen or clear the filter and try again.");
                return;
            }

            if (filter is null && !await ConfirmExportAllAsync(rows.Count))
            {
                return;
            }

            var picker = new FileSavePicker(AppWindow.Id)
            {
                Title = "Export radiosonde landings to KML",
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = $"radiosonde-landings-{DateTime.Now:yyyyMMdd-HHmm}"
            };
            picker.FileTypeChoices.Add("KML file", new List<string> { ".kml" });

            var file = await picker.PickSaveFileAsync();
            if (file is null || string.IsNullOrEmpty(file.Path))
            {
                return;
            }

            var spatial = filter?.Spatial;
            var referenceCircle = AppSettings.KmlShowReferenceCircle && AppSettings.HasReferenceCircle
                ? new ReferenceCircle(
                    AppSettings.ReferenceLatitude!.Value,
                    AppSettings.ReferenceLongitude!.Value,
                    AppSettings.ReferenceRadiusMeters!.Value)
                : null;
            var result = KmlExportService.CreateKml(
                rows,
                AppSettings.MarkerColor,
                spatial,
                AppSettings.KmlShowGeofence,
                AppSettings.KmlShowReferenceCircle,
                referenceCircle,
                AppSettings.Units,
                colorOptions,
                colorSourceRows,
                AppSettings.KmlClampToGround,
                AppSettings.KmlMarkerScale,
                AppSettings.KmlMarkerIcon);
            await File.WriteAllTextAsync(file.Path, result.Kml, new UTF8Encoding(false));

            var message = new StringBuilder();
            message.Append($"Wrote {result.ExportedRows:N0} placemark{(result.ExportedRows == 1 ? string.Empty : "s")} to {Path.GetFileName(file.Path)}.");
            message.AppendLine();
            message.AppendLine();
            message.Append(filter is null
                ? "The export contains all stored rows."
                : filter.HasAttributes
                    ? $"The export contains only rows matching: {filter.Describe()}."
                    : $"The export contains only rows {filter.Describe()}.");
            if (result.GeofenceIncluded)
            {
                message.AppendLine();
                message.Append("The geofence outline is included so you can see the boundary.");
            }
            if (result.ReferenceCircleIncluded)
            {
                message.AppendLine();
                message.Append("The reference circle is included as an overlay; it does not filter the exported rows.");
            }
            if (result.SkippedRows > 0)
            {
                message.AppendLine();
                message.Append($"Skipped {result.SkippedRows:N0} row{(result.SkippedRows == 1 ? string.Empty : "s")} without predicted landing coordinates.");
            }
            if (colorOptions.AutoColor)
            {
                message.AppendLine();
                if (colorOptions.Field.UsesTwoColors())
                {
                    var isFavorites = colorOptions.Field == KmlColorField.Favorites;
                    message.Append($"Marker colors are binned by {DescribeKmlColorField(colorOptions.Field)} into 2 styles: " +
                        $"{(isFavorites ? "non-favorite" : "not-recovered")} rows use the base color, " +
                        $"{(isFavorites ? "favorite" : "recovered")} rows use a second color.");
                }
                else if (colorOptions.Field == KmlColorField.RecoveredBy)
                {
                    message.Append($"Marker colors are binned by RecoveredBy into up to {colorOptions.BinCount} styles; " +
                        "rows without a RecoveredBy entry use the base color.");
                }
                else
                {
                    var extreme = colorOptions.Field == KmlColorField.Received ? "newest" : "lowest";
                    message.Append($"Marker colors are binned by {DescribeKmlColorField(colorOptions.Field)} " +
                        $"into {Math.Clamp(colorOptions.BinCount, AppSettings.MinKmlColorBinCount, AppSettings.MaxKmlColorBinCount)} " +
                        $"styles; the {extreme} values use the base color.");
                }
            }

            message.AppendLine();
            message.AppendLine();
            message.Append("To view it in Google Earth Web, open earth.google.com/web, choose Projects, then Import KML file.");

            await ShowMessageAsync("KML exported", message.ToString());
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("KML export failed", ex.Message);
        }
        finally
        {
            _exportInProgress = false;
        }
    }

    internal async Task ExportCsvAsync()
    {
        if (_exportInProgress)
        {
            return;
        }

        _exportInProgress = true;
        var filter = FilterState.Current;

        try
        {
            var rows = await App.Database.GetRadiosondeReadingsAsync(int.MaxValue, filter);
            if (rows.Count == 0)
            {
                await ShowMessageAsync(
                    "Nothing to export",
                    filter is null
                        ? "The database has no rows yet. Import a CSV first."
                        : $"No rows match the current filter ({filter.Describe()}). Widen or clear the filter and try again.");
                return;
            }

            if (filter is null && !await ConfirmExportAllAsync(rows.Count))
            {
                return;
            }

            var picker = new FileSavePicker(AppWindow.Id)
            {
                Title = "Export filtered rows to CSV",
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = $"radiosonde-rows-{DateTime.Now:yyyyMMdd-HHmm}"
            };
            picker.FileTypeChoices.Add("CSV file", new List<string> { ".csv" });

            var file = await picker.PickSaveFileAsync();
            if (file is null || string.IsNullOrEmpty(file.Path))
            {
                return;
            }

            var result = CsvExportService.CreateCsv(rows);
            await File.WriteAllTextAsync(file.Path, result.Csv, new UTF8Encoding(true));

            var message = new StringBuilder();
            message.Append($"Wrote {result.ExportedRows:N0} row{(result.ExportedRows == 1 ? string.Empty : "s")} to {Path.GetFileName(file.Path)}.");
            message.AppendLine();
            message.AppendLine();
            message.Append(filter is null
                ? "The export contains all stored rows."
                : filter.HasAttributes
                    ? $"The export contains only rows matching: {filter.Describe()}."
                    : $"The export contains only rows {filter.Describe()}.");
            message.AppendLine();
            message.AppendLine();
            message.Append("The file uses the same columns as the import, so it can be imported again.");

            await ShowMessageAsync("CSV exported", message.ToString());
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("CSV export failed", ex.Message);
        }
        finally
        {
            _exportInProgress = false;
        }
    }

    private static string DescribeKmlColorField(KmlColorField field) =>
        field switch
        {
            KmlColorField.Received => "Received",
            KmlColorField.Distance => "Distance",
            KmlColorField.Alt => "Alt",
            KmlColorField.Agl => "AGL",
            KmlColorField.Recovery => "Recovery",
            KmlColorField.Favorites => "Favorites",
            KmlColorField.RecoveredBy => "RecoveredBy",
            _ => field.ToString()
        };

    private async Task<bool> ConfirmExportAllAsync(int rowCount)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = RootFrame.XamlRoot,
            Title = "No filter applied",
            Content = new TextBlock
            {
                Text = $"No filter is active, so the export will include all {rowCount:N0} stored rows. " +
                       "Apply a filter on the Database page to export fewer rows.",
                TextWrapping = TextWrapping.Wrap
            },
            PrimaryButtonText = "Export all rows",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary
        };

        return await ShowDialogAsync(dialog) == ContentDialogResult.Primary;
    }

    private async Task OpenGoogleEarthAsync()
    {
        try
        {
            if (!await Windows.System.Launcher.LaunchUriAsync(new Uri("https://earth.google.com/web/")))
            {
                await ShowMessageAsync(
                    "Could not open Google Earth Web",
                    "Open this address in your browser: https://earth.google.com/web/");
            }
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("Could not open Google Earth Web", ex.Message);
        }
    }

    private async Task OpenSondeHubAsync()
    {
        try
        {
            if (!await Windows.System.Launcher.LaunchUriAsync(new Uri("https://www.sondehub.org")))
            {
                await ShowMessageAsync(
                    "Could not open SondeHub.org",
                    "Open this address in your browser: https://www.sondehub.org");
            }
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("Could not open SondeHub.org", ex.Message);
        }
    }

    private async Task ShowMessageAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = RootFrame.XamlRoot,
            Title = title,
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap
            },
            CloseButtonText = "OK",
            DefaultButton = ContentDialogButton.Close
        };

        await ShowDialogAsync(dialog);
    }

    private async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
    {
        if (_dialogOpen)
        {
            return ContentDialogResult.None;
        }

        _dialogOpen = true;
        try
        {
            dialog.XamlRoot = RootFrame.XamlRoot;
            return await dialog.ShowAsync();
        }
        catch
        {
            return ContentDialogResult.None;
        }
        finally
        {
            _dialogOpen = false;
        }
    }
}
