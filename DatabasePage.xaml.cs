using System.Globalization;
using CompassTrackerExplorer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CompassTrackerExplorer;

/// <summary>
/// Shows the stored radiosonde rows in a scrollable list and filters them by
/// distance from a user-entered predicted landing position.
/// </summary>
public sealed partial class DatabasePage : Page
{
    private const int MaxRows = 1000;

    public DatabasePage()
    {
        InitializeComponent();
        RadiusUnitText.Text = AppSettings.UnitsLabel;
        Loaded += DatabasePage_Loaded;
    }

    // x:Bind formatters for the row template.
    public static string FormatTime(DateTimeOffset? value) =>
        value?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture) ?? "—";

    public static string FormatTimeFull(DateTimeOffset? value) =>
        value?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fffffff", CultureInfo.CurrentCulture) ?? "—";

    public static string FormatCoordinate(double? value) =>
        value?.ToString("0.######", CultureInfo.CurrentCulture) ?? "—";

    public static string FormatCoordinateFull(double? value) =>
        value?.ToString("R", CultureInfo.CurrentCulture) ?? "—";

    public static string FormatAltitude(double? value) =>
        value?.ToString("0.##", CultureInfo.CurrentCulture) ?? "—";

    private async void DatabasePage_Loaded(object sender, RoutedEventArgs e)
    {
        var filter = FilterState.Current;
        if (filter is not null)
        {
            LatitudeBox.Value = filter.CenterLatitude;
            LongitudeBox.Value = filter.CenterLongitude;
            RadiusBox.Value = AppSettings.FromKilometers(filter.RadiusKilometers);
        }

        await LoadAsync(filter);
    }

    private async void ApplyFilter_Click(object sender, RoutedEventArgs e)
    {
        if (!TryCreateFilter(out var filter, out var error))
        {
            ShowStatus(InfoBarSeverity.Warning, "Check the filter values", error);
            return;
        }

        FilterState.Current = filter;
        StatusInfoBar.IsOpen = false;
        await LoadAsync(filter);
    }

    private async void ClearFilter_Click(object sender, RoutedEventArgs e)
    {
        FilterState.Current = null;
        LatitudeBox.Value = double.NaN;
        LongitudeBox.Value = double.NaN;
        RadiusBox.Value = double.NaN;
        StatusInfoBar.IsOpen = false;
        await LoadAsync(null);
    }

    private bool TryCreateFilter(out GeoFilter filter, out string error)
    {
        filter = null!;

        var latitude = LatitudeBox.Value;
        if (double.IsNaN(latitude) || latitude < -90 || latitude > 90)
        {
            error = "Enter a latitude between -90 and 90 in decimal degrees.";
            return false;
        }

        var longitude = LongitudeBox.Value;
        if (double.IsNaN(longitude) || longitude < -180 || longitude > 180)
        {
            error = "Enter a longitude between -180 and 180 in decimal degrees.";
            return false;
        }

        var radius = RadiusBox.Value;
        if (double.IsNaN(radius) || radius <= 0)
        {
            error = $"Enter a radius greater than 0 {AppSettings.UnitsLabel}.";
            return false;
        }

        filter = new GeoFilter(latitude, longitude, AppSettings.ToKilometers(radius));
        error = string.Empty;
        return true;
    }

    private async Task LoadAsync(GeoFilter? filter)
    {
        try
        {
            var total = await App.Database.GetRadiosondeReadingCountAsync();
            var rows = await App.Database.GetRadiosondeReadingsAsync(MaxRows + 1, filter);

            var truncated = rows.Count > MaxRows;
            var display = truncated ? rows.Take(MaxRows).ToList() : rows;

            RowsList.ItemsSource = display;
            EmptyText.Text = filter is null
                ? "No rows stored yet. Import a CSV first."
                : "No rows match this filter.";
            EmptyText.Visibility = display.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (filter is null)
            {
                CountText.Text = truncated
                    ? $"Latest {MaxRows:N0} of {total:N0} rows"
                    : $"{total:N0} row{(total == 1 ? string.Empty : "s")}";
            }
            else
            {
                var radius = AppSettings.FromKilometers(filter.RadiusKilometers);
                var radiusText = $"{radius:0.##} {AppSettings.UnitsLabel}";
                CountText.Text = truncated
                    ? $"{MaxRows:N0}+ matching within {radiusText}"
                    : $"{rows.Count:N0} of {total:N0} within {radiusText}";
            }
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not load database rows", ex.Message);
        }
    }

    private void ShowStatus(InfoBarSeverity severity, string title, string message)
    {
        StatusInfoBar.Severity = severity;
        StatusInfoBar.Title = title;
        StatusInfoBar.Message = message;
        StatusInfoBar.IsOpen = true;
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack)
        {
            Frame.GoBack();
        }
        else
        {
            Frame.Navigate(typeof(MainPage));
        }
    }
}
