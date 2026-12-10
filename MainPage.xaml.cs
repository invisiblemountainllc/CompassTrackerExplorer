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

    private enum CsvImportMode
    {
        Append,
        Overwrite
    }

    private readonly DatePartsInput _fromDate;
    private readonly DatePartsInput _toDate;
    private bool _dialogOpen;

    public MainPage()
    {
        InitializeComponent();
        _fromDate = new DatePartsInput(FromMonthBox, FromDayBox, FromYearBox);
        _toDate = new DatePartsInput(ToMonthBox, ToDayBox, ToYearBox);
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

            var fileName = Path.GetFileName(file.Path);
            var mode = await PromptImportModeAsync(fileName, parsed.Readings.Count);
            if (mode is null)
            {
                return;
            }

            RadiosondeMergeResult? merge = null;
            if (mode == CsvImportMode.Overwrite)
            {
                await App.Database.ReplaceRadiosondeReadingsAsync(parsed.Readings);
            }
            else
            {
                // Append resolves duplicate radiosonde IDs before writing: the
                // most recent Received time wins, Recovery=true breaks ties, and
                // an existing row wins when both are recovered.
                merge = await App.Database.MergeRadiosondeReadingsAsync(parsed.Readings);
            }

            await RefreshTotalAsync();

            static string Count(int value, string singular, string plural) =>
                $"{value:N0} {(value == 1 ? singular : plural)}";

            var message = mode == CsvImportMode.Overwrite
                ? $"Replaced the main database with {Count(parsed.Readings.Count, "row", "rows")} from {fileName}."
                : $"{Count(merge!.Added, "new unique entry added", "new unique entries added")} from {fileName}.";
            if (merge is { } summary)
            {
                var details = new List<string>();
                if (summary.Updated > 0)
                {
                    details.Add($"{Count(summary.Updated, "existing entry updated", "existing entries updated")} with newer data");
                }
                if (summary.Unchanged > 0)
                {
                    details.Add(Count(summary.Unchanged, "duplicate or older entry skipped", "duplicate or older entries skipped"));
                }
                if (details.Count > 0)
                {
                    message += $" {string.Join(", ", details)}.";
                }
            }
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
        if (!await EnsureSondeHubQueryNoticeAcknowledgedAsync())
        {
            return;
        }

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
            RadiosondeMergeResult? merge = null;
            if (replace)
            {
                await App.Database.ReplaceRadiosondeReadingsAsync(result.Readings);
            }
            else
            {
                merge = await App.Database.MergeRadiosondeReadingsAsync(result.Readings);
            }

            await RefreshTotalAsync();
            SaveQuerySettings();

            static string Count(int value, string singular, string plural) =>
                $"{value:N0} {(value == 1 ? singular : plural)}";

            var message = replace
                ? $"Replaced the database with {Count(result.Readings.Count, "radiosonde row", "radiosonde rows")} from SondeHub."
                : $"{Count(merge!.Added, "new unique entry added", "new unique entries added")} to the database from SondeHub.";
            if (merge is { } summary)
            {
                var details = new List<string>();
                if (summary.Updated > 0)
                {
                    details.Add($"{Count(summary.Updated, "existing entry updated", "existing entries updated")} with newer data");
                }
                if (summary.Unchanged > 0)
                {
                    details.Add(Count(summary.Unchanged, "duplicate or older entry skipped", "duplicate or older entries skipped"));
                }
                if (details.Count > 0)
                {
                    message += $" {string.Join(", ", details)}.";
                }
            }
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

    private void FromDatePart_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) =>
        _fromDate.UpdateDayMaximum(sender, args.NewValue);

    private void ToDatePart_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) =>
        _toDate.UpdateDayMaximum(sender, args.NewValue);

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

        var from = ToUtcStartOfDay(_fromDate.Read());
        var to = ToUtcDateAtCurrentTime(_toDate.Read());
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
        _fromDate.Set(AppSettings.SondeHubFrom ?? today.AddDays(-1));
        _toDate.Set(AppSettings.SondeHubTo ?? today);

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
        AppSettings.SondeHubFrom = _fromDate.Read();
        AppSettings.SondeHubTo = _toDate.Read();
    }

    private static double? ReadNumber(NumberBox box) =>
        double.IsNaN(box.Value) ? null : box.Value;

    /// <summary>
    /// A date entered as separate month, day, and year fields. Each field can be
    /// scrolled or typed; the day limit follows the chosen month and year so
    /// February honors leap years.
    /// </summary>
    private sealed class DatePartsInput
    {
        private readonly NumberBox _month;
        private readonly NumberBox _day;
        private readonly NumberBox _year;
        private bool _updating;

        public DatePartsInput(NumberBox month, NumberBox day, NumberBox year)
        {
            _month = month;
            _day = day;
            _year = year;
        }

        public DateOnly Read()
        {
            var year = ReadInt(_year, DateTime.Now.Year);
            var month = ReadInt(_month, 1);
            var day = Math.Min(ReadInt(_day, 1), DateTime.DaysInMonth(year, month));
            return new DateOnly(year, month, day);
        }

        public void Set(DateOnly date)
        {
            _updating = true;
            try
            {
                _year.Value = date.Year;
                _month.Value = date.Month;
                ApplyDayMaximum(date.Year, date.Month);
                _day.Value = date.Day;
            }
            finally
            {
                _updating = false;
            }
        }

        public void UpdateDayMaximum(NumberBox sender, double newValue)
        {
            if (_updating || double.IsNaN(newValue))
            {
                return;
            }

            if (ReferenceEquals(sender, _year))
            {
                ApplyDayMaximum(ClampToInt(newValue, _year), ReadInt(_month, 1));
            }
            else if (ReferenceEquals(sender, _month))
            {
                ApplyDayMaximum(ReadInt(_year, DateTime.Now.Year), ClampToInt(newValue, _month));
            }
        }

        private void ApplyDayMaximum(int year, int month)
        {
            var maxDay = DateTime.DaysInMonth(year, month);
            _day.Maximum = maxDay;

            if (ReadInt(_day, 1) > maxDay)
            {
                _day.Value = maxDay;
            }
        }
    }

    /// <summary>
    /// Reads a whole number from either the text currently typed into the box or
    /// its evaluated value, clamped to the box's allowed range.
    /// </summary>
    private static int ReadInt(NumberBox box, int fallback)
    {
        var value = int.TryParse(box.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var typed)
            ? typed
            : double.IsNaN(box.Value) ? fallback : (int)Math.Round(box.Value);
        return Math.Clamp(value, (int)box.Minimum, (int)box.Maximum);
    }

    private static int ClampToInt(double value, NumberBox box) =>
        Math.Clamp((int)Math.Round(value), (int)box.Minimum, (int)box.Maximum);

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

    /// <summary>
    /// Shows a one-time notice before the user's first SondeHub query.
    /// Returns false when the notice was not acknowledged, so the query does not run.
    /// </summary>
    private async Task<bool> EnsureSondeHubQueryNoticeAcknowledgedAsync()
    {
        if (AppSettings.HasAcknowledgedSondeHubQueryNotice)
        {
            return true;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Welcome to your first SondeHub query!",
            Content = new TextBlock
            {
                Text =
                    "Welcome to your first SondeHub query! Please refrain from repeatedly querying the same data, as there are ample tools in this App to save, overwrite or append all your data. In any case, your query results are limited to 200 radiosondes at a time, so if your search criteria returns exactly 200 entries, you are missing some data and will have to narrow down your search criteria",
                TextWrapping = TextWrapping.Wrap
            },
            PrimaryButtonText = "Acknowledge",
            DefaultButton = ContentDialogButton.Primary
        };

        var result = await ShowDialogAsync(dialog);
        if (result != ContentDialogResult.Primary)
        {
            return false;
        }

        AppSettings.HasAcknowledgedSondeHubQueryNotice = true;
        return true;
    }

    /// <summary>
    /// Asks how the CSV should be written to the main database. Returns null
    /// when the user cancels, so no changes are made in that case.
    /// </summary>
    private async Task<CsvImportMode?> PromptImportModeAsync(string fileName, int rowCount)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Import CSV into the main database",
            Content = new TextBlock
            {
                Text =
                    $"How should {rowCount:N0} row(s) from \"{fileName}\" be imported into the main database?\n\n" +
                    "Append adds new radiosonde IDs. If an ID already exists, the row with the most recent " +
                    "Received time is kept and the older one is removed. When the Received times are the same, " +
                    "Recovery = true wins; if both rows are recovered, the existing database row is kept.\n\n" +
                    "Overwrite deletes all existing rows in the main database and replaces them with the rows " +
                    "from this file. An overwrite cannot be undone!",
                TextWrapping = TextWrapping.Wrap
            },
            PrimaryButtonText = "Append",
            SecondaryButtonText = "Overwrite",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary
        };

        return await ShowDialogAsync(dialog) switch
        {
            ContentDialogResult.Primary => CsvImportMode.Append,
            ContentDialogResult.Secondary => CsvImportMode.Overwrite,
            _ => null
        };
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
