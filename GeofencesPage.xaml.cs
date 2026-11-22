using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using CompassTrackerExplorer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace CompassTrackerExplorer;

/// <summary>
/// Creates, edits, and deletes named polygon geofences stored in the local
/// database, and applies one as the active database filter.
/// </summary>
public sealed partial class GeofencesPage : Page
{
    private readonly ObservableCollection<GeofenceVertexRow> _vertices = [];
    private IReadOnlyList<GeofenceSummary> _geofences = [];
    private long? _currentId;
    private bool _dialogOpen;
    private readonly bool _initialized;

    public GeofencesPage()
    {
        InitializeComponent();
        VerticesList.ItemsSource = _vertices;
        Loaded += GeofencesPage_Loaded;
        _initialized = true;
    }

    public static string FormatVertexCount(int count) =>
        count == 1 ? "1 vertex" : $"{count:N0} vertices";

    private async void GeofencesPage_Loaded(object sender, RoutedEventArgs e)
    {
        await LoadGeofencesAsync();
    }

    private async void GeofencesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized || GeofencesList.SelectedItem is not GeofenceSummary summary)
        {
            return;
        }

        try
        {
            var fence = await App.Database.GetGeofenceAsync(summary.Id);
            if (fence is null)
            {
                await LoadGeofencesAsync();
                return;
            }

            ShowEditor(fence);
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not load geofence", ex.Message);
        }
    }

    private void NewGeofence_Click(object sender, RoutedEventArgs e)
    {
        GeofencesList.SelectedItem = null;
        ShowEditor(null);
        NameBox.Focus(FocusState.Programmatic);
    }

    private async void ImportKml_Click(object sender, RoutedEventArgs e)
    {
        var windowId = ((FrameworkElement)sender).XamlRoot.ContentIslandEnvironment.AppWindowId;
        var picker = new FileOpenPicker(windowId)
        {
            Title = "Choose a KML geofence file",
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            ViewMode = PickerViewMode.List
        };
        picker.FileTypeFilter.Add(".kml");

        var file = await picker.PickSingleFileAsync();
        if (file is null || string.IsNullOrEmpty(file.Path))
        {
            return;
        }

        try
        {
            var text = await File.ReadAllTextAsync(file.Path);
            if (!KmlImportService.TryParse(text, out var vertices, out var error))
            {
                ShowStatus(InfoBarSeverity.Warning, "Could not import KML", error);
                return;
            }

            var name = KmlImportService.BuildGeofenceName(File.GetLastWriteTime(file.Path));
            var id = await App.Database.SaveGeofenceAsync(name, vertices);
            var saved = await App.Database.GetGeofenceAsync(id);
            await LoadGeofencesAsync(id);
            if (saved is not null)
            {
                ShowEditor(saved);
            }

            ShowStatus(
                InfoBarSeverity.Success,
                "Geofence imported",
                $"\"{name}\" now has {FormatVertexCount(vertices.Count)}.");
        }
        catch (GeofenceNameConflictException ex)
        {
            ShowStatus(InfoBarSeverity.Warning, "Name already used", ex.Message);
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not import KML", ex.Message);
        }
    }

    private async void SaveGeofence_Click(object sender, RoutedEventArgs e)
    {
        await SaveAsync(announce: true);
    }

    private async void ApplyGeofenceFilter_Click(object sender, RoutedEventArgs e)
    {
        var id = await SaveAsync(announce: false);
        if (id is null)
        {
            return;
        }

        try
        {
            var fence = await App.Database.GetGeofenceAsync(id.Value);
            if (fence is null)
            {
                ShowStatus(InfoBarSeverity.Error, "Geofence not found", "Save the geofence again and retry.");
                return;
            }

            // "Fence out" keeps rows outside the polygon instead of inside it.
            var filter = fence with { Exclude = FencePolarityToggle.IsOn };
            FilterState.Current = (FilterState.Current ?? new ReadingFilter()).WithSpatial(filter);
            Frame.Navigate(typeof(DatabasePage));
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not apply geofence", ex.Message);
        }
    }

    private async void ExportFenceKml_Click(object sender, RoutedEventArgs e)
    {
        if (_currentId is null)
        {
            ShowStatus(InfoBarSeverity.Warning, "No geofence selected", "Select a saved geofence to export.");
            return;
        }

        if (!TryReadEditor(out var name, out var vertices, out var error))
        {
            ShowStatus(InfoBarSeverity.Warning, "Check the geofence", error);
            return;
        }

        try
        {
            var picker = new FileSavePicker(XamlRoot.ContentIslandEnvironment.AppWindowId)
            {
                Title = "Export geofence to KML",
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = $"{SanitizeFileName(name)}-geofence"
            };
            picker.FileTypeChoices.Add("KML file", new List<string> { ".kml" });

            var file = await picker.PickSaveFileAsync();
            if (file is null || string.IsNullOrEmpty(file.Path))
            {
                return;
            }

            var kml = KmlExportService.CreateGeofenceKml(
                name,
                vertices,
                AppSettings.MarkerColor,
                AppSettings.KmlClampToGround);
            await File.WriteAllTextAsync(file.Path, kml, new UTF8Encoding(false));

            await PromptOpenGoogleEarthAsync(file.Path);
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not export geofence", ex.Message);
        }
    }

    private async Task PromptOpenGoogleEarthAsync(string path)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Geofence exported",
            Content = new TextBlock
            {
                Text = $"Wrote {Path.GetFileName(path)} with the geofence polygon and vertex markers.\n\n" +
                       "To view them in Google Earth Web, open the site, choose Projects, then Import KML file.",
                TextWrapping = TextWrapping.Wrap
            },
            PrimaryButtonText = "Open Google Earth Web",
            CloseButtonText = "Close",
            DefaultButton = ContentDialogButton.Primary
        };

        ContentDialogResult result;
        _dialogOpen = true;
        try
        {
            result = await dialog.ShowAsync();
        }
        finally
        {
            _dialogOpen = false;
        }

        if (result != ContentDialogResult.Primary)
        {
            return;
        }

        try
        {
            if (!await Windows.System.Launcher.LaunchUriAsync(new Uri("https://earth.google.com/web/")))
            {
                ShowStatus(
                    InfoBarSeverity.Warning,
                    "Could not open Google Earth Web",
                    "Open https://earth.google.com/web/ in your browser and import the KML file.");
            }
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not open Google Earth Web", ex.Message);
        }
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(name.Length);

        foreach (var character in name)
        {
            builder.Append(Array.IndexOf(invalid, character) >= 0 ? '-' : character);
        }

        var result = builder.ToString().Trim();
        return result.Length == 0 ? "geofence" : result;
    }

    private async void DeleteGeofence_Click(object sender, RoutedEventArgs e)
    {
        if (_currentId is not { } id || _dialogOpen)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Delete geofence?",
            Content = new TextBlock
            {
                Text = $"\"{NameBox.Text}\" and its vertices will be removed. This cannot be undone.",
                TextWrapping = TextWrapping.Wrap
            },
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };

        ContentDialogResult result;
        _dialogOpen = true;
        try
        {
            result = await dialog.ShowAsync();
        }
        finally
        {
            _dialogOpen = false;
        }

        if (result != ContentDialogResult.Primary)
        {
            return;
        }

        try
        {
            await App.Database.DeleteGeofenceAsync(id);
            ShowEditor(null);
            await LoadGeofencesAsync();
            ShowStatus(InfoBarSeverity.Success, "Geofence deleted", "The geofence was removed.");
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not delete geofence", ex.Message);
        }
    }

    private void ParseVertices_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(PasteBox.Text))
        {
            ShowStatus(InfoBarSeverity.Warning, "Nothing to parse", "Paste latitude, longitude pairs first.");
            return;
        }

        if (!TryParseVertices(PasteBox.Text, out var points, out var error))
        {
            ShowStatus(InfoBarSeverity.Warning, "Could not parse vertices", error);
            return;
        }

        ReplaceVertices(points);
        PasteBox.Text = string.Empty;
        ShowStatus(
            InfoBarSeverity.Success,
            "Vertices updated",
            $"Loaded {FormatVertexCount(points.Count)}. Adjust them below, then save.");
    }

    private void AddVertex_Click(object sender, RoutedEventArgs e)
    {
        _vertices.Add(new GeofenceVertexRow(double.NaN, double.NaN));
        UpdateVertexSummary();
    }

    private void MoveVertexUp_Click(object sender, RoutedEventArgs e)
    {
        if (GetRow(sender) is not { } row)
        {
            return;
        }

        var index = _vertices.IndexOf(row);
        if (index > 0)
        {
            _vertices.Move(index, index - 1);
        }
    }

    private void MoveVertexDown_Click(object sender, RoutedEventArgs e)
    {
        if (GetRow(sender) is not { } row)
        {
            return;
        }

        var index = _vertices.IndexOf(row);
        if (index >= 0 && index < _vertices.Count - 1)
        {
            _vertices.Move(index, index + 1);
        }
    }

    private void DeleteVertex_Click(object sender, RoutedEventArgs e)
    {
        if (GetRow(sender) is { } row)
        {
            _vertices.Remove(row);
            UpdateVertexSummary();
        }
    }

    private static GeofenceVertexRow? GetRow(object sender) =>
        (sender as FrameworkElement)?.DataContext as GeofenceVertexRow;

    private async Task<long?> SaveAsync(bool announce)
    {
        if (!TryReadEditor(out var name, out var vertices, out var error))
        {
            ShowStatus(InfoBarSeverity.Warning, "Check the geofence", error);
            return null;
        }

        try
        {
            var id = await App.Database.SaveGeofenceAsync(name, vertices, _currentId);
            _currentId = id;
            DeleteGeofenceButton.IsEnabled = true;
            ExportFenceKmlButton.IsEnabled = true;
            await LoadGeofencesAsync(id);

            if (announce)
            {
                ShowStatus(
                    InfoBarSeverity.Success,
                    "Geofence saved",
                    $"\"{name}\" now has {FormatVertexCount(vertices.Count)}.");
            }

            return id;
        }
        catch (GeofenceNameConflictException ex)
        {
            ShowStatus(InfoBarSeverity.Warning, "Name already used", ex.Message);
            return null;
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not save geofence", ex.Message);
            return null;
        }
    }

    private bool TryReadEditor(out string name, out List<GeoPoint> vertices, out string error)
    {
        vertices = [];
        name = NameBox.Text.Trim();

        if (name.Length == 0)
        {
            error = "Enter a name for the geofence.";
            return false;
        }

        // Accept pasted text without requiring the Parse button first.
        if (!string.IsNullOrWhiteSpace(PasteBox.Text))
        {
            if (!TryParseVertices(PasteBox.Text, out var parsed, out error))
            {
                return false;
            }

            ReplaceVertices(parsed);
            PasteBox.Text = string.Empty;
        }

        if (_vertices.Count < 3)
        {
            error = "A geofence needs at least 3 vertices.";
            return false;
        }

        for (var i = 0; i < _vertices.Count; i++)
        {
            var row = _vertices[i];

            if (double.IsNaN(row.Latitude) || row.Latitude is < -90 or > 90)
            {
                error = $"Vertex {i + 1}: latitude must be between -90 and 90.";
                return false;
            }

            if (double.IsNaN(row.Longitude) || row.Longitude is < -180 or > 180)
            {
                error = $"Vertex {i + 1}: longitude must be between -180 and 180.";
                return false;
            }

            vertices.Add(new GeoPoint(row.Latitude, row.Longitude));
        }

        error = string.Empty;
        return true;
    }

    private static bool TryParseVertices(string text, out List<GeoPoint> points, out string error)
    {
        points = [];
        error = string.Empty;

        var lines = text.Replace(';', '\n').Split('\n');
        for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            var line = lines[lineIndex].Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var parts = line.Split(
                [',', '\t', ' '],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            if (parts.Length != 2)
            {
                error = $"Line {lineIndex + 1}: expected \"latitude, longitude\".";
                points = [];
                return false;
            }

            if (!TryParseNumber(parts[0], out var latitude) || !TryParseNumber(parts[1], out var longitude))
            {
                error = $"Line {lineIndex + 1}: latitude and longitude must be numbers.";
                points = [];
                return false;
            }

            if (latitude is < -90 or > 90)
            {
                error = $"Line {lineIndex + 1}: latitude must be between -90 and 90.";
                points = [];
                return false;
            }

            if (longitude is < -180 or > 180)
            {
                error = $"Line {lineIndex + 1}: longitude must be between -180 and 180.";
                points = [];
                return false;
            }

            points.Add(new GeoPoint(latitude, longitude));
        }

        if (points.Count < 3)
        {
            error = "A geofence needs at least 3 vertices.";
            points = [];
            return false;
        }

        return true;
    }

    private static bool TryParseNumber(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
        double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value);

    private void ReplaceVertices(IReadOnlyList<GeoPoint> points)
    {
        _vertices.Clear();
        foreach (var point in points)
        {
            _vertices.Add(new GeofenceVertexRow(point.Latitude, point.Longitude));
        }

        UpdateVertexSummary();
    }

    private void ShowEditor(GeofenceFilter? fence)
    {
        _currentId = fence?.Id;
        NameBox.Text = fence?.Name ?? string.Empty;
        PasteBox.Text = string.Empty;
        DeleteGeofenceButton.IsEnabled = fence is not null;
        ExportFenceKmlButton.IsEnabled = fence is not null;

        _vertices.Clear();
        if (fence is not null)
        {
            foreach (var vertex in fence.Vertices)
            {
                _vertices.Add(new GeofenceVertexRow(vertex.Latitude, vertex.Longitude));
            }
        }

        UpdateVertexSummary();
    }

    private void UpdateVertexSummary()
    {
        VertexSummaryText.Text = _vertices.Count switch
        {
            0 => "No vertices yet.",
            1 => "1 vertex. A geofence needs at least 3.",
            2 => "2 vertices. A geofence needs at least 3.",
            _ => $"{_vertices.Count:N0} vertices. The shape closes back to the first vertex."
        };
    }

    private async Task LoadGeofencesAsync(long? selectId = null)
    {
        try
        {
            _geofences = await App.Database.GetGeofencesAsync();
            GeofencesList.ItemsSource = _geofences;

            CountText.Text = _geofences.Count == 1 ? "1 saved" : $"{_geofences.Count:N0} saved";
            NoGeofencesText.Visibility = _geofences.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            var match = selectId is { } id
                ? _geofences.FirstOrDefault(summary => summary.Id == id)
                : null;

            if (match is not null)
            {
                GeofencesList.SelectedItem = match;
            }
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not load geofences", ex.Message);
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

/// <summary>
/// One editable latitude/longitude pair in the geofence editor.
/// </summary>
public sealed class GeofenceVertexRow(double latitude, double longitude) : INotifyPropertyChanged
{
    private double _latitude = latitude;
    private double _longitude = longitude;

    public double Latitude
    {
        get => _latitude;
        set => SetField(ref _latitude, value);
    }

    public double Longitude
    {
        get => _longitude;
        set => SetField(ref _longitude, value);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void SetField(ref double field, double value, [CallerMemberName] string? propertyName = null)
    {
        if (field.Equals(value))
        {
            return;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
