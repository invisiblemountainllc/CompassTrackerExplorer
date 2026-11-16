using System.Globalization;
using System.IO;
using CompassTrackerExplorer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace CompassTrackerExplorer;

/// <summary>
/// The main content page displayed inside the application window.
/// Loads radiosonde data into SQLite from a CSV export or a SondeHub query.
/// </summary>
public sealed partial class MainPage : Page
{
    /// <summary>
    /// SondeHub rejects a limit greater than 200.
    /// </summary>
    private const int MaxSondeHubLimit = 200;

    public MainPage()
    {
        InitializeComponent();
        LoadQuerySettings();
        Loaded += MainPage_Loaded;
    }

    private async void MainPage_Loaded(object sender, RoutedEventArgs e)
    {
        await RefreshTotalAsync();
    }

    private void ViewDatabaseButton_Click(object sender, RoutedEventArgs e)
    {
        Frame.Navigate(typeof(DatabasePage));
    }

    private async void ImportButton_Click(object sender, RoutedEventArgs e)
    {
        var windowId = ((FrameworkElement)sender).XamlRoot.ContentIslandEnvironment.AppWindowId;

        var picker = new FileOpenPicker(windowId)
        {
            Title = "Choose a radiosonde CSV file",
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            ViewMode = PickerViewMode.List
        };
        picker.FileTypeFilter.Add(".csv");

        var file = await picker.PickSingleFileAsync();
        if (file is null)
        {
            return;
        }

        SetImportBusy(true);
        try
        {
            var text = await File.ReadAllTextAsync(file.Path);
            var parsed = RadiosondeCsvParser.Parse(text);

            if (parsed.Readings.Count == 0)
            {
                var details = parsed.Errors.Count > 0
                    ? string.Join(" ", parsed.Errors.Take(3))
                    : "No data rows were found in the file.";
                ShowStatus(InfoBarSeverity.Warning, "Nothing imported", details);
                return;
            }

            await App.Database.AddRadiosondeReadingsAsync(parsed.Readings);
            await RefreshTotalAsync();

            var message =
                $"Imported {parsed.Readings.Count:N0} rows from {Path.GetFileName(file.Path)}.";
            if (parsed.SkippedRows > 0)
            {
                message += $" Skipped {parsed.SkippedRows:N0} invalid rows. {string.Join(" ", parsed.Errors.Take(3))}";
            }

            ShowStatus(
                parsed.SkippedRows > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success,
                "Import complete",
                message);
            LastImportText.Text = $"{DateTimeOffset.Now:G} — {message}";
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Import failed", ex.Message);
        }
        finally
        {
            SetImportBusy(false);
        }
    }

    private async void QuerySondeHubButton_Click(object sender, RoutedEventArgs e)
    {
        var query = BuildQuery();
        if (query is null)
        {
            return;
        }

        SetQueryBusy(true);
        try
        {
            var result = await SondeHubService.QueryAsync(query);

            if (result.Readings.Count == 0)
            {
                var details = result.Errors.Count > 0
                    ? string.Join(" ", result.Errors.Take(3))
                    : "No radiosondes matched the query.";
                ShowStatus(InfoBarSeverity.Warning, "Nothing imported", details);
                return;
            }

            var replace = QueryModeSelector.SelectedIndex == 1;
            if (replace)
            {
                await App.Database.ReplaceRadiosondeReadingsAsync(result.Readings);
            }
            else
            {
                await App.Database.AddRadiosondeReadingsAsync(result.Readings);
            }

            await RefreshTotalAsync();
            SaveQuerySettings();

            var message =
                $"{(replace ? "Replaced the database with" : "Imported")} {result.Readings.Count:N0} radiosonde rows from SondeHub.";
            if (result.SkippedSondes > 0)
            {
                message += $" Skipped {result.SkippedSondes:N0} radiosondes. {string.Join(" ", result.Errors.Take(3))}";
            }

            ShowStatus(
                result.SkippedSondes > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success,
                "SondeHub query complete",
                message);
            LastImportText.Text = $"{DateTimeOffset.Now:G} — {message}";
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "SondeHub query failed", ex.Message);
        }
        finally
        {
            SetQueryBusy(false);
        }
    }

    /// <summary>
    /// Reads the query form, validating the combinations SondeHub rejects.
    /// Returns null (after showing a message) when the form is inconsistent.
    /// </summary>
    private SondeHubQuery? BuildQuery()
    {
        var latitude = ReadNumber(QueryLatitudeBox);
        var longitude = ReadNumber(QueryLongitudeBox);

        if ((latitude is null) != (longitude is null))
        {
            ShowStatus(
                InfoBarSeverity.Warning,
                "Check the query",
                "Enter both a latitude and a longitude, or leave both empty.");
            return null;
        }

        var distance = ReadNumber(QueryDistanceBox);
        if (distance is not null && latitude is null)
        {
            ShowStatus(
                InfoBarSeverity.Warning,
                "Check the query",
                "A search distance needs a latitude and longitude to search around.");
            return null;
        }

        var from = ToUtcStartOfDay(ReadDate(QueryFromDatePicker));
        var to = ToUtcDateAtCurrentTime(ReadDate(QueryToDatePicker));
        if (from > to)
        {
            ShowStatus(
                InfoBarSeverity.Warning,
                "Check the query",
                "\"Received from\" must be earlier than \"Received to\".");
            return null;
        }

        return new SondeHubQuery
        {
            Latitude = latitude,
            Longitude = longitude,
            DistanceMeters = distance is { } radius ? Math.Round(AppSettings.ToMeters(radius)) : null,
            Limit = ReadNumber(QueryLimitBox) is { } limit ? Math.Clamp((int)Math.Round(limit), 1, MaxSondeHubLimit) : null,
            From = from,
            To = to,
            PredictionsOnly = true
        };
    }

    private void LoadQuerySettings()
    {
        QueryLatitudeBox.Value = AppSettings.SondeHubLatitude ?? double.NaN;
        QueryLongitudeBox.Value = AppSettings.SondeHubLongitude ?? double.NaN;
        QueryDistanceBox.Value = AppSettings.SondeHubDistanceMeters is { } meters
            ? AppSettings.FromMeters(meters)
            : double.NaN;
        QueryLimitBox.Value = AppSettings.SondeHubLimit ?? double.NaN;

        var today = DateOnly.FromDateTime(DateTime.Now);
        QueryFromDatePicker.Date = ToPickerDate(AppSettings.SondeHubFrom ?? today.AddDays(-1));
        QueryToDatePicker.Date = ToPickerDate(AppSettings.SondeHubTo ?? today);

        QueryDistanceBox.Header = $"Distance ({AppSettings.UnitsLabel})";
        QueryDistanceBox.PlaceholderText = AppSettings.Units == DistanceUnit.Miles ? "50" : "80";
    }

    private void SaveQuerySettings()
    {
        AppSettings.SondeHubLatitude = ReadNumber(QueryLatitudeBox);
        AppSettings.SondeHubLongitude = ReadNumber(QueryLongitudeBox);
        AppSettings.SondeHubDistanceMeters = ReadNumber(QueryDistanceBox) is { } distance
            ? AppSettings.ToMeters(distance)
            : null;
        AppSettings.SondeHubLimit = ReadNumber(QueryLimitBox) is { } limit
            ? Math.Clamp((int)Math.Round(limit), 1, MaxSondeHubLimit)
            : null;
        AppSettings.SondeHubFrom = ReadDate(QueryFromDatePicker);
        AppSettings.SondeHubTo = ReadDate(QueryToDatePicker);
    }

    private static double? ReadNumber(NumberBox box) =>
        double.IsNaN(box.Value) ? null : box.Value;

    private static DateOnly ReadDate(DatePicker datePicker) =>
        DateOnly.FromDateTime(datePicker.Date.Date);

    /// <summary>
    /// Presents a date in the picker without shifting it across time zones.
    /// </summary>
    private static DateTimeOffset ToPickerDate(DateOnly date)
    {
        var local = date.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
    }

    /// <summary>
    /// The start of the chosen day in UTC, used as the query's "from" value.
    /// </summary>
    private static DateTimeOffset ToUtcStartOfDay(DateOnly date) =>
        new(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    /// <summary>
    /// The chosen day at the current UTC clock time, used as the query's "to"
    /// value so the range runs up to now.
    /// </summary>
    private static DateTimeOffset ToUtcDateAtCurrentTime(DateOnly date)
    {
        var now = DateTimeOffset.UtcNow;
        return new DateTimeOffset(
            date.ToDateTime(new TimeOnly(now.Hour, now.Minute, now.Second)),
            TimeSpan.Zero);
    }

    private async Task RefreshTotalAsync()
    {
        var total = await App.Database.GetRadiosondeReadingCountAsync();
        TotalRowsText.Text = total.ToString("N0", CultureInfo.CurrentCulture);

        var (oldest, newest) = await App.Database.GetRadiosondeReadingTimeRangeAsync();
        DateRangeText.Text = oldest is null || newest is null
            ? "No data"
            : $"{FormatReceivedTime(oldest.Value)} – {FormatReceivedTime(newest.Value)}";
    }

    /// <summary>
    /// Formats a stored (UTC) received time in the local time zone, matching the
    /// database page.
    /// </summary>
    private static string FormatReceivedTime(DateTimeOffset value) =>
        value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture);

    private void SetImportBusy(bool busy)
    {
        ImportButton.IsEnabled = !busy;
        QuerySondeHubButton.IsEnabled = !busy;
        ImportProgress.IsActive = busy;
    }

    private void SetQueryBusy(bool busy)
    {
        ImportButton.IsEnabled = !busy;
        QuerySondeHubButton.IsEnabled = !busy;
        QueryProgress.IsActive = busy;
    }

    private void ShowStatus(InfoBarSeverity severity, string title, string message)
    {
        StatusInfoBar.Severity = severity;
        StatusInfoBar.Title = title;
        StatusInfoBar.Message = message;
        StatusInfoBar.IsOpen = true;
    }
}
