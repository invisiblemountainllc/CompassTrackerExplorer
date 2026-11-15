using System.Globalization;
using CompassTrackerExplorer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CompassTrackerExplorer;

/// <summary>
/// Shows the stored radiosonde rows in a scrollable list and filters them by
/// distance from a position or by a saved geofence (predicted landing position).
/// </summary>
public sealed partial class DatabasePage : Page
{
    private const int MaxRows = 1000;

    private readonly bool _initialized;
    private IReadOnlyList<GeofenceSummary> _geofences = [];

    public DatabasePage()
    {
        InitializeComponent();
        RadiusUnitText.Text = AppSettings.UnitsLabel;
        Loaded += DatabasePage_Loaded;
        _initialized = true;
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
        await LoadGeofencesAsync();

        var filter = FilterState.Current;

        if (filter is GeofenceFilter geofence)
        {
            GeofenceModeRadio.IsChecked = true;
            SelectGeofence(geofence.Id);
        }
        else
        {
            RadiusModeRadio.IsChecked = true;

            if (filter is RadiusFilter radius)
            {
                LatitudeBox.Value = radius.CenterLatitude;
                LongitudeBox.Value = radius.CenterLongitude;
                RadiusBox.Value = AppSettings.FromKilometers(radius.RadiusKilometers);
            }
        }

        UpdateModePanels();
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

    private async void ApplyGeofence_Click(object sender, RoutedEventArgs e)
    {
        if (GeofenceCombo.SelectedItem is not GeofenceSummary summary)
        {
            ShowStatus(InfoBarSeverity.Warning, "Choose a geofence", "Select a saved geofence, or use Manage... to create one.");
            return;
        }

        try
        {
            var filter = await App.Database.GetGeofenceAsync(summary.Id);
            if (filter is null)
            {
                ShowStatus(InfoBarSeverity.Warning, "Geofence not found", "That geofence was deleted. Choose another one.");
                await LoadGeofencesAsync();
                return;
            }

            FilterState.Current = filter;
            StatusInfoBar.IsOpen = false;
            await LoadAsync(filter);
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not apply geofence", ex.Message);
        }
    }

    private void ManageGeofences_Click(object sender, RoutedEventArgs e)
    {
        Frame.Navigate(typeof(GeofencesPage));
    }

    private async void ClearFilter_Click(object sender, RoutedEventArgs e)
    {
        FilterState.Current = null;
        LatitudeBox.Value = double.NaN;
        LongitudeBox.Value = double.NaN;
        RadiusBox.Value = double.NaN;
        GeofenceCombo.SelectedItem = null;
        StatusInfoBar.IsOpen = false;
        UpdateGeofenceInfo();
        await LoadAsync(null);
    }

    private void FilterMode_Changed(object sender, RoutedEventArgs e)
    {
        if (_initialized)
        {
            UpdateModePanels();
        }
    }

    private void GeofenceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateGeofenceInfo();
    }

    private void UpdateModePanels()
    {
        var radiusMode = RadiusModeRadio.IsChecked != false;
        RadiusPanel.Visibility = radiusMode ? Visibility.Visible : Visibility.Collapsed;
        GeofencePanel.Visibility = radiusMode ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateGeofenceInfo()
    {
        if (_geofences.Count == 0)
        {
            GeofenceInfoText.Text = "No geofences saved yet. Use Manage... to create one.";
            return;
        }

        GeofenceInfoText.Text = GeofenceCombo.SelectedItem is GeofenceSummary summary
            ? $"{summary.VertexCount:N0} vertices"
            : $"{_geofences.Count:N0} saved";
    }

    private async Task LoadGeofencesAsync()
    {
        try
        {
            _geofences = await App.Database.GetGeofencesAsync();
            GeofenceCombo.ItemsSource = _geofences;
            UpdateGeofenceInfo();
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not load geofences", ex.Message);
        }
    }

    private void SelectGeofence(long id)
    {
        GeofenceCombo.SelectedItem = _geofences.FirstOrDefault(summary => summary.Id == id);
    }

    private bool TryCreateFilter(out RadiusFilter filter, out string error)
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

        filter = new RadiusFilter(latitude, longitude, AppSettings.ToKilometers(radius));
        error = string.Empty;
        return true;
    }

    private async Task LoadAsync(SpatialFilter? filter)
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
                var description = filter.Describe();
                CountText.Text = truncated
                    ? $"{MaxRows:N0}+ matching {description}"
                    : $"{rows.Count:N0} of {total:N0} {description}";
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
