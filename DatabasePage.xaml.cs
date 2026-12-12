using System.Globalization;
using System.IO;
using System.Text;
using CompassTrackerExplorer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;

namespace CompassTrackerExplorer;

/// <summary>
/// Shows the stored radiosonde rows in a scrollable list and filters them by
/// distance from a position, by a saved geofence, and by row details such as
/// AGL, landing altitude, max distance, received date, sonde id, favorites,
/// mark-for-deletion, and recovery state.
/// </summary>
public sealed partial class DatabasePage : Page
{
    private const int MaxRows = 1000;
    private const int ArchiveOptionStartIndex = 3;

    private enum ExportResultDestination
    {
        Csv,
        Kml,
        MainDatabase,
        Archive
    }

    private readonly bool _initialized;
    private readonly RowSorter _rowSorter = new();
    private readonly List<ComboBoxItem> _archiveExportOptions = [];
    private IReadOnlyList<GeofenceSummary> _geofences = [];
    private IReadOnlyList<StoredRadiosondeReading> _displayRows = [];
    private bool _referenceWarningShown;
    private bool _rowActionInProgress;
    private bool _hotSpotInProgress;
    private bool _exportOperationInProgress;
    private List<long>? _selectionBeforeRightClick;
    private bool _favoritesHeaderFilterActive;
    private bool _markDeleteHeaderFilterActive;
    private ReadingFilter? _filterBeforeFavoritesHeader;
    private ReadingFilter? _filterBeforeMarkDeleteHeader;

    public DatabasePage()
    {
        InitializeComponent();
        UpdateUnitLabels();
        UpdateSortHeaders();

        AutoColorKmlToggle.IsOn = AppSettings.KmlAutoColor;
        KmlColorFieldCombo.SelectedIndex = (int)AppSettings.KmlColorField;
        KmlColorBinsCombo.SelectedIndex =
            AppSettings.EffectiveKmlColorBinCount - AppSettings.MinKmlColorBinCount;

        AlternateCoordinatesBox.Text = FormatCoordinatePair(
            AppSettings.AlternateReferenceLatitude,
            AppSettings.AlternateReferenceLongitude);
        UseAlternateReferenceToggle.IsOn = AppSettings.UseAlternateReference;

        for (var i = 0; i < DatabaseArchiveService.ArchiveCount; i++)
        {
            var item = new ComboBoxItem();
            AutomationProperties.SetAutomationId(item, $"ExportArchive{i + 1}");
            ExportTargetCombo.Items.Add(item);
            _archiveExportOptions.Add(item);
        }

        RefreshArchiveExportOptions();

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

    // Altitudes are stored in feet; show them in the unit that matches the
    // Settings distance units (feet for Imperial, meters for Metric).
    public static string FormatAltitude(double? feet) =>
        feet is { } value
            ? AppSettings.FromFeet(value).ToString("0.##", CultureInfo.CurrentCulture)
            : "—";

    public static string FormatAgl(double? losAlt, double? alt) =>
        FormatAltitude(ReadingFilter.GetAgl(losAlt, alt));

    /// <summary>
    /// Blank when the row or the selected reference position is missing, so no
    /// misleading distance is shown.
    /// </summary>
    public static string FormatDistance(double? latitude, double? longitude) =>
        DistanceDisplay.Format(latitude, longitude, AppSettings.ActiveReferencePosition, AppSettings.Units);

    public static string FormatRecovery(bool? value) =>
        value is null ? "—" : value.Value ? "Yes" : "No";

    public static string FormatFavorites(bool value) => value ? "Yes" : "No";

    public static string FormatMarkDelete(bool value) => value ? "Yes" : "No";

    private void UpdateUnitLabels()
    {
        RadiusUnitText.Text = AppSettings.UnitsLabel;
        MaxAglBox.Header = $"Max AGL ({AppSettings.AltitudeLabel})";
        MaxAltBox.Header = $"Max landing alt ({AppSettings.AltitudeLabel})";
        MaxDistanceBox.Header = $"Max distance ({AppSettings.UnitsLabel})";
        UpdateSortHeaders();
    }

    private static string BaseHeaderText(DatabaseSortColumn column) =>
        column switch
        {
            DatabaseSortColumn.Id => "ID",
            DatabaseSortColumn.Sonde => "Sonde",
            DatabaseSortColumn.Received => "Received",
            DatabaseSortColumn.Latitude => "Lat",
            DatabaseSortColumn.Longitude => "Lon",
            DatabaseSortColumn.Distance => $"Distance ({AppSettings.UnitsLabel})",
            DatabaseSortColumn.Altitude => $"Alt ({AppSettings.AltitudeLabel})",
            DatabaseSortColumn.Agl => $"AGL ({AppSettings.AltitudeLabel})",
            DatabaseSortColumn.Type => "Type",
            DatabaseSortColumn.Recovery => "Recovery",
            DatabaseSortColumn.RecoveredBy => "RecoveredBy",
            DatabaseSortColumn.Favorites => "Favorites",
            DatabaseSortColumn.MarkDelete => "MarkDelete",
            _ => string.Empty
        };

    private Button GetSortHeaderButton(DatabaseSortColumn column) =>
        column switch
        {
            DatabaseSortColumn.Id => IdHeaderButton,
            DatabaseSortColumn.Sonde => SondeHeaderButton,
            DatabaseSortColumn.Received => ReceivedHeaderButton,
            DatabaseSortColumn.Latitude => LatitudeHeaderButton,
            DatabaseSortColumn.Longitude => LongitudeHeaderButton,
            DatabaseSortColumn.Distance => DistanceHeaderButton,
            DatabaseSortColumn.Altitude => AltHeaderButton,
            DatabaseSortColumn.Agl => AglHeaderButton,
            DatabaseSortColumn.Type => TypeHeaderButton,
            DatabaseSortColumn.Recovery => RecoveryHeaderButton,
            DatabaseSortColumn.RecoveredBy => RecoveredByHeaderButton,
            DatabaseSortColumn.Favorites => FavoritesHeaderButton,
            DatabaseSortColumn.MarkDelete => MarkDeleteHeaderButton,
            _ => throw new ArgumentOutOfRangeException(nameof(column))
        };

    /// <summary>
    /// Rebuilds each header caption from its base label plus the active sort
    /// arrow, then applies the direction color and priority tooltip.
    /// </summary>
    private void UpdateSortHeaders()
    {
        foreach (var column in Enum.GetValues<DatabaseSortColumn>())
        {
            var button = GetSortHeaderButton(column);
            var sort = _rowSorter.Sorts.FirstOrDefault(entry => entry.Column == column);
            var label = BaseHeaderText(column);
            var priority = _rowSorter.PriorityOf(column);
            var total = _rowSorter.Sorts.Count;
            var filterIcon = GetHeaderFilterIcon(column);

            var content = sort is null
                ? label
                : $"{label} {(sort.Direction == DatabaseSortDirection.Ascending ? "↑" : "↓")}";
            if (filterIcon is not null)
            {
                content = $"{filterIcon} {content}";
            }

            button.Content = content;
            button.Style = sort is null
                ? (Style)Resources["SortHeaderButtonStyle"]
                : (Style)Resources[sort.Direction == DatabaseSortDirection.Ascending
                    ? "SortHeaderAscendingStyle"
                    : "SortHeaderDescendingStyle"];

            if (filterIcon is not null)
            {
                ToolTipService.SetToolTip(
                    button,
                    column == DatabaseSortColumn.Favorites
                        ? "Showing favorites only. Click to restore the previous filter."
                        : "Showing rows marked for deletion only. Click to restore the previous filter.");
                continue;
            }

            if (column == DatabaseSortColumn.Favorites || column == DatabaseSortColumn.MarkDelete)
            {
                var action = sort is null
                    ? "sort descending"
                    : sort.Direction == DatabaseSortDirection.Descending
                        ? "sort ascending"
                        : "show only rows with this flag set";
                ToolTipService.SetToolTip(
                    button,
                    sort is null
                        ? $"Click to sort by {label} (descending first)."
                        : $"{label}: {(sort.Direction == DatabaseSortDirection.Ascending ? "ascending" : "descending")}, " +
                          $"priority {priority} of {total}. Click to {action}.");
                continue;
            }

            ToolTipService.SetToolTip(
                button,
                sort is null
                    ? $"Click to sort by {label} (descending first)."
                    : $"{label}: {(sort.Direction == DatabaseSortDirection.Ascending ? "ascending" : "descending")}, " +
                      $"priority {priority} of {total}. Click to " +
                      $"{(sort.Direction == DatabaseSortDirection.Descending ? "sort ascending" : "turn sorting off")}.");
        }
    }

    private string? GetHeaderFilterIcon(DatabaseSortColumn column) =>
        column == DatabaseSortColumn.Favorites && _favoritesHeaderFilterActive ? "★"
        : column == DatabaseSortColumn.MarkDelete && _markDeleteHeaderFilterActive ? "🗑"
        : null;

    private async void SortHeader_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button ||
            !Enum.TryParse(button.Tag as string, out DatabaseSortColumn column))
        {
            return;
        }

        if (column == DatabaseSortColumn.Favorites || column == DatabaseSortColumn.MarkDelete)
        {
            await HandleQuadStateHeaderClickAsync(column);
            return;
        }

        _rowSorter.Cycle(column);
        UpdateSortHeaders();
        ApplySort();
    }

    private async Task HandleQuadStateHeaderClickAsync(DatabaseSortColumn column)
    {
        var isFavorites = column == DatabaseSortColumn.Favorites;
        var isActive = isFavorites ? _favoritesHeaderFilterActive : _markDeleteHeaderFilterActive;

        if (isActive)
        {
            if (isFavorites)
            {
                _favoritesHeaderFilterActive = false;
                FilterState.Current = _filterBeforeFavoritesHeader;
                _filterBeforeFavoritesHeader = null;
            }
            else
            {
                _markDeleteHeaderFilterActive = false;
                FilterState.Current = _filterBeforeMarkDeleteHeader;
                _filterBeforeMarkDeleteHeader = null;
            }

            SyncFilterUiFromState(FilterState.Current);
            UpdateFilterSummary(FilterState.Current);
            UpdateSortHeaders();
            await LoadAsync(FilterState.Current);
            return;
        }

        var currentSort = _rowSorter.Sorts.FirstOrDefault(sort => sort.Column == column);
        if (currentSort?.Direction == DatabaseSortDirection.Ascending)
        {
            // Fourth state: filter to only rows with this flag set.
            var previousFilter = FilterState.Current;
            var baseFilter = previousFilter ?? new ReadingFilter();
            var newFilter = isFavorites
                ? baseFilter.WithFavoritesOnly(true)
                : baseFilter.WithMarkDeleteOnly(true);

            if (isFavorites)
            {
                _filterBeforeFavoritesHeader = previousFilter;
                _favoritesHeaderFilterActive = true;
            }
            else
            {
                _filterBeforeMarkDeleteHeader = previousFilter;
                _markDeleteHeaderFilterActive = true;
            }

            FilterState.Current = newFilter;
            SyncFilterUiFromState(newFilter);
            UpdateFilterSummary(newFilter);
            _rowSorter.Cycle(column); // ascending -> off
            UpdateSortHeaders();
            await LoadAsync(newFilter);
            return;
        }

        _rowSorter.Cycle(column);
        UpdateSortHeaders();
        ApplySort();
    }

    private void ApplySort()
    {
        RowsList.ItemsSource = _rowSorter.Apply(_displayRows, AppSettings.ActiveReferencePosition);
    }

    /// <summary>
    /// ListView collapses an existing multi-row selection on right-click before
    /// RightTapped fires, so remember the selection while the button is down.
    /// </summary>
    private void RowsList_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.GetCurrentPoint(RowsList).Properties.IsRightButtonPressed)
        {
            _selectionBeforeRightClick = SelectedRowIds();
        }
        else
        {
            _selectionBeforeRightClick = null;
        }
    }

    /// <summary>
    /// Right-clicking keeps an existing multi-row selection; right-clicking an
    /// unselected row selects only that row, matching the usual file-explorer
    /// convention before the context menu opens.
    /// </summary>
    private void RowsList_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (_rowActionInProgress)
        {
            return;
        }

        var previousIds = _selectionBeforeRightClick;
        _selectionBeforeRightClick = null;

        var row = FindRowFromRightTap(e);
        if (row is null)
        {
            return;
        }

        if (previousIds is not null && previousIds.Contains(row.Id))
        {
            RestoreSelection(previousIds);
        }
        else if (!RowsList.SelectedItems.OfType<StoredRadiosondeReading>().Contains(row))
        {
            RowsList.SelectedItem = row;
        }

        var count = RowsList.SelectedItems.Count;
        if (count == 0)
        {
            return;
        }

        var singleRow = SingleSelectedRow();
        var hasSingleMapRow = singleRow is not null && HasMapCoordinates(singleRow);
        OpenInGoogleEarthMenuItem.IsEnabled = hasSingleMapRow;
        OpenInSondeHubMenuItem.IsEnabled = hasSingleMapRow;

        FavoriteMenuItem.Text = count == 1
            ? "Set selected row to favorites"
            : $"Set {count:N0} selected rows to favorites";
        MarkDeleteMenuItem.Text = count == 1
            ? "Mark selected row for deletion"
            : $"Mark {count:N0} selected rows for deletion";
        DeleteMenuItem.Text = count == 1
            ? "Delete selected row directly..."
            : $"Delete {count:N0} selected rows directly...";

        if (RowContextMenu.IsOpen)
        {
            RowContextMenu.Hide();
        }

        RowContextMenu.ShowAt(RowsList, e.GetPosition(RowsList));
    }

    /// <summary>
    /// Finds the row under the pointer. The source data context is checked
    /// first, then the rendered container at the pointer position, so a tooltip
    /// or other popup element can still resolve back to its row.
    /// </summary>
    private StoredRadiosondeReading? FindRowFromRightTap(RightTappedRoutedEventArgs e)
    {
        DependencyObject? element = e.OriginalSource as DependencyObject;
        while (element is not null)
        {
            if (element is FrameworkElement frameworkElement &&
                frameworkElement.DataContext is StoredRadiosondeReading sourceRow)
            {
                return sourceRow;
            }

            element = VisualTreeHelper.GetParent(element);
        }

        var position = e.GetPosition(RowsList);
        for (var i = 0; i < RowsList.Items.Count; i++)
        {
            if (RowsList.ContainerFromIndex(i) is not FrameworkElement container ||
                container.DataContext is not StoredRadiosondeReading containerRow)
            {
                continue;
            }

            var bounds = container.TransformToVisual(RowsList).TransformBounds(
                new Windows.Foundation.Rect(0, 0, container.ActualWidth, container.ActualHeight));

            if (position.X >= bounds.X && position.X <= bounds.X + bounds.Width &&
                position.Y >= bounds.Y && position.Y <= bounds.Y + bounds.Height)
            {
                return containerRow;
            }
        }

        return null;
    }

    private void RestoreSelection(IReadOnlyCollection<long> ids)
    {
        var idSet = ids.ToHashSet();
        var rows = RowsList.Items
            .OfType<StoredRadiosondeReading>()
            .Where(row => idSet.Contains(row.Id))
            .ToList();

        RowsList.SelectedItems.Clear();
        foreach (var row in rows)
        {
            RowsList.SelectedItems.Add(row);
        }
    }

    private List<long> SelectedRowIds() =>
        RowsList.SelectedItems
            .OfType<StoredRadiosondeReading>()
            .Select(row => row.Id)
            .ToList();

    private StoredRadiosondeReading? SingleSelectedRow() =>
        RowsList.SelectedItems.Count == 1
            ? RowsList.SelectedItems.OfType<StoredRadiosondeReading>().FirstOrDefault()
            : null;

    private static bool HasMapCoordinates(StoredRadiosondeReading row) =>
        row.Lat is >= -90 and <= 90 && row.Lon is >= -180 and <= 180;

    private static Uri BuildGoogleEarthUri(StoredRadiosondeReading row)
    {
        // The bare /search/ URL makes Google Earth Web drop a placemark at the
        // coordinates; adding camera parameters suppresses the placemark.
        var lat = row.Lat!.Value.ToString("0.0000", CultureInfo.InvariantCulture);
        var lon = row.Lon!.Value.ToString("0.0000", CultureInfo.InvariantCulture);
        return new Uri($"https://earth.google.com/web/search/{lat},{lon}", UriKind.Absolute);
    }

    // SondeHub map center: midpoint of active reference position (Settings User Reference
    // Position, or Alt Ref Position when its toggle is on) and selected row.
    private static Uri BuildSondeHubUri(StoredRadiosondeReading row)
    {
        var (centerLat, centerLon) = GetSondeHubMapCenter(row);
        var lat = centerLat.ToString("0.00000", CultureInfo.InvariantCulture);
        var lon = centerLon.ToString("0.00000", CultureInfo.InvariantCulture);
        var id = Uri.EscapeDataString(row.RadiosondeId);
        return new Uri(
            $"https://www.sondehub.org/#!mt=Mapnik&mz=8&mc={lat},{lon}&f={id}&q={id}",
            UriKind.Absolute);
    }

    private static (double Latitude, double Longitude) GetSondeHubMapCenter(StoredRadiosondeReading row)
    {
        var rowLat = row.Lat!.Value;
        var rowLon = row.Lon!.Value;
        var reference = AppSettings.ActiveReferencePosition;
        if (reference is null)
        {
            return (rowLat, rowLon);
        }

        var midLat = (reference.Value.Latitude + rowLat) / 2.0;
        var lonDelta = rowLon - reference.Value.Longitude;
        if (lonDelta > 180.0) lonDelta -= 360.0;
        if (lonDelta < -180.0) lonDelta += 360.0;
        var midLon = reference.Value.Longitude + lonDelta / 2.0;
        if (midLon > 180.0) midLon -= 360.0;
        if (midLon < -180.0) midLon += 360.0;

        return (midLat, midLon);
    }

    private async void FavoriteSelectedRows_Click(object sender, RoutedEventArgs e)
    {
        var ids = SelectedRowIds();
        if (ids.Count == 0 || _rowActionInProgress)
        {
            return;
        }

        _rowActionInProgress = true;
        try
        {
            var changed = await App.Database.SetRadiosondeFavoritesAsync(ids);
            await ReloadRowsAsync();
            ShowStatus(InfoBarSeverity.Success, "Favorites updated",
                $"{changed:N0} row{(changed == 1 ? string.Empty : "s")} set as favorites.");
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not update favorites", ex.Message);
        }
        finally
        {
            _rowActionInProgress = false;
        }
    }

    private async void MarkSelectedRowsForDeletion_Click(object sender, RoutedEventArgs e)
    {
        var ids = SelectedRowIds();
        if (ids.Count == 0 || _rowActionInProgress)
        {
            return;
        }

        _rowActionInProgress = true;
        try
        {
            var changed = await App.Database.SetRadiosondeMarkDeleteAsync(ids);
            await ReloadRowsAsync();
            ShowStatus(InfoBarSeverity.Success, "Rows marked for deletion",
                $"{changed:N0} row{(changed == 1 ? string.Empty : "s")} marked for deletion.");
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not mark rows for deletion", ex.Message);
        }
        finally
        {
            _rowActionInProgress = false;
        }
    }

    private async void ClearFavoritesSelectedRows_Click(object sender, RoutedEventArgs e)
    {
        var ids = SelectedRowIds();
        if (ids.Count == 0 || _rowActionInProgress)
        {
            return;
        }

        _rowActionInProgress = true;
        try
        {
            var changed = await App.Database.ClearRadiosondeFavoritesByIdsAsync(ids);
            await ReloadRowsAsync();
            ShowStatus(InfoBarSeverity.Success, "Favorites cleared",
                $"{changed:N0} row{(changed == 1 ? string.Empty : "s")} removed from favorites.");
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not clear favorites", ex.Message);
        }
        finally
        {
            _rowActionInProgress = false;
        }
    }

    private async void ClearMarkDeleteSelectedRows_Click(object sender, RoutedEventArgs e)
    {
        var ids = SelectedRowIds();
        if (ids.Count == 0 || _rowActionInProgress)
        {
            return;
        }

        _rowActionInProgress = true;
        try
        {
            var changed = await App.Database.ClearRadiosondeMarkDeleteByIdsAsync(ids);
            await ReloadRowsAsync();
            ShowStatus(InfoBarSeverity.Success, "MarkDelete cleared",
                $"{changed:N0} row{(changed == 1 ? string.Empty : "s")} no longer marked for deletion.");
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not clear MarkDelete", ex.Message);
        }
        finally
        {
            _rowActionInProgress = false;
        }
    }

    private async void OpenSelectedRowInGoogleEarth_Click(object sender, RoutedEventArgs e)
    {
        var row = SingleSelectedRow();
        if (row is null || !HasMapCoordinates(row))
        {
            ShowStatus(
                InfoBarSeverity.Warning,
                "No coordinates to open",
                "Select one row with a valid latitude and longitude to open in Google Earth Web.");
            return;
        }

        try
        {
            var uri = BuildGoogleEarthUri(row);
            if (!await Windows.System.Launcher.LaunchUriAsync(uri))
            {
                ShowStatus(
                    InfoBarSeverity.Warning,
                    "Could not open Google Earth Web",
                    $"Open this address in your browser: {uri.OriginalString}");
            }
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not open Google Earth Web", ex.Message);
        }
    }

    private async void OpenSelectedRowInSondeHub_Click(object sender, RoutedEventArgs e)
    {
        var row = SingleSelectedRow();
        if (row is null || !HasMapCoordinates(row))
        {
            ShowStatus(
                InfoBarSeverity.Warning,
                "No coordinates to open",
                "Select one row with a valid latitude and longitude to open in SondeHub.");
            return;
        }

        try
        {
            var uri = BuildSondeHubUri(row);
            if (!await Windows.System.Launcher.LaunchUriAsync(uri))
            {
                ShowStatus(
                    InfoBarSeverity.Warning,
                    "Could not open SondeHub",
                    $"Open this address in your browser: {uri.OriginalString}");
            }
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not open SondeHub", ex.Message);
        }
    }

    private async void DeleteSelectedRows_Click(object sender, RoutedEventArgs e)
    {
        var ids = SelectedRowIds();
        if (ids.Count == 0 || _rowActionInProgress)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Delete selected rows?",
            Content = new TextBlock
            {
                Text = $"Permanently delete {ids.Count:N0} selected row{(ids.Count == 1 ? string.Empty : "s")}? " +
                       "This action cannot be undone.",
                TextWrapping = TextWrapping.Wrap
            },
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };

        _rowActionInProgress = true;
        try
        {
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }

            var deleted = await App.Database.DeleteRadiosondeReadingsByIdsAsync(ids);
            await ReloadRowsAsync();
            ShowStatus(InfoBarSeverity.Success, "Rows deleted",
                $"{deleted:N0} row{(deleted == 1 ? string.Empty : "s")} permanently deleted.");
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not delete rows", ex.Message);
        }
        finally
        {
            _rowActionInProgress = false;
        }
    }

    private async Task ReloadRowsAsync() => await LoadAsync(FilterState.Current);

    private async void DatabasePage_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateKmlBinOptions();
        await LoadGeofencesAsync();

        var filter = FilterState.Current;

        if (filter?.Spatial is GeofenceFilter geofence)
        {
            GeofenceModeRadio.IsChecked = true;
            SelectGeofence(geofence.Id);
            GeofencePolarityToggle.IsOn = geofence.Exclude;
        }
        else
        {
            RadiusModeRadio.IsChecked = true;

            if (filter?.Spatial is RadiusFilter radius)
            {
                CoordinatesBox.Text = FormatCoordinatePair(radius.CenterLatitude, radius.CenterLongitude);
                RadiusBox.Value = AppSettings.FromKilometers(radius.RadiusKilometers);
            }
        }

        RestoreAttributes(filter);
        AttributeExpander.IsExpanded = filter?.HasAttributes == true;
        UpdateModePanels();
        UpdateFilterSummary(filter);
        UpdateDistanceReferenceStatus();
        await LoadAsync(filter);
    }

    private void AlternateCoordinatesBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_initialized)
        {
            return;
        }

        if (!TryParseCoordinatePair(
                AlternateCoordinatesBox.Text,
                "Alternate Ref Position",
                allowEmpty: true,
                out var latitude,
                out var longitude,
                out var error))
        {
            ShowStatus(InfoBarSeverity.Warning, "Check the Alternate Ref Position", error);
            return;
        }

        AppSettings.AlternateReferenceLatitude = latitude;
        AppSettings.AlternateReferenceLongitude = longitude;
        AlternateCoordinatesBox.Text = FormatCoordinatePair(latitude, longitude);
        UpdateDistanceReferenceStatus();
    }

    private void UseAlternateReferenceToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_initialized)
        {
            return;
        }

        AppSettings.UseAlternateReference = UseAlternateReferenceToggle.IsOn;
        UpdateDistanceReferenceStatus();
    }

    /// <summary>
    /// Refreshes the distance caption, warning, and row bindings whenever the
    /// reference source changes. The x:Bind calls in the row template are
    /// OneTime, so the list is rebound to fresh items.
    /// </summary>
    private void UpdateDistanceReferenceStatus()
    {
        var hasReference = AppSettings.ActiveReferencePosition is not null;

        if (!hasReference)
        {
            ShowStatus(
                InfoBarSeverity.Warning,
                "Reference position required",
                AppSettings.UseAlternateReference
                    ? "Enter the Alternate Ref Position latitude and longitude to calculate distances."
                    : "A Reference Position must be entered on the Settings menu for distance calculations.");
            _referenceWarningShown = true;
        }
        else if (_referenceWarningShown)
        {
            StatusInfoBar.IsOpen = false;
            _referenceWarningShown = false;
        }

        RefreshDistanceColumn();
    }

    private void RefreshDistanceColumn()
    {
        ApplySort();
    }

    private async void ApplyFilter_Click(object sender, RoutedEventArgs e)
    {
        var (filter, error) = await BuildFilterAsync();
        if (error is not null)
        {
            ShowStatus(InfoBarSeverity.Warning, "Check the filter values", error);
            return;
        }

        if (filter is { IsEmpty: true })
        {
            filter = null;
        }

        FilterState.Current = filter;
        SyncHeaderFilterFlags(filter);
        StatusInfoBar.IsOpen = false;
        UpdateFilterSummary(filter);
        UpdateSortHeaders();
        await LoadAsync(filter);
    }

    private void ManageGeofences_Click(object sender, RoutedEventArgs e)
    {
        Frame.Navigate(typeof(GeofencesPage));
    }

    private async void ClearFilter_Click(object sender, RoutedEventArgs e)
    {
        FilterState.Current = null;
        _favoritesHeaderFilterActive = false;
        _markDeleteHeaderFilterActive = false;
        _filterBeforeFavoritesHeader = null;
        _filterBeforeMarkDeleteHeader = null;
        CoordinatesBox.Text = string.Empty;
        RadiusBox.Value = double.NaN;
        MaxAglBox.Value = double.NaN;
        MaxAltBox.Value = double.NaN;
        MaxDistanceBox.Value = double.NaN;
        StartDateBox.Text = string.Empty;
        EndDateBox.Text = string.Empty;
        SondeIdPatternBox.Text = string.Empty;
        ExcludeRecoveredCheck.IsChecked = false;
        FavoritesOnlyCheck.IsChecked = false;
        MarkDeleteOnlyCheck.IsChecked = false;
        GeofenceCombo.SelectedItem = null;
        GeofencePolarityToggle.IsOn = false;
        AttributeExpander.IsExpanded = false;
        StatusInfoBar.IsOpen = false;
        UpdateGeofenceInfo();
        UpdateFilterSummary(null);
        UpdateSortHeaders();
        await LoadAsync(null);
    }

    /// <summary>
    /// Finds the smallest circle around the requested number of rows in the
    /// current view, optionally flags only the enclosed rows as favorites,
    /// and saves the view plus circle as a KML overlay.
    /// </summary>
    private async void HotSpot_Click(object sender, RoutedEventArgs e)
    {
        if (_hotSpotInProgress)
        {
            return;
        }

        var requested = HotSpotPointCountBox.Value;
        if (!double.IsFinite(requested) || requested < 3 || Math.Abs(requested - Math.Round(requested)) > 0.000001)
        {
            ShowStatus(InfoBarSeverity.Warning, "Check point count", "Enter a whole number of at least 3 points.");
            return;
        }

        var pointCount = (int)Math.Round(requested);
        var sourceRows = _displayRows
            .Where(row => row.Lat is { } lat && row.Lon is { } lon &&
                          lat is >= -90 and <= 90 && lon is >= -180 and <= 180)
            .ToList();
        var points = sourceRows
            .Select(row => new HotSpotPoint(row.Lat!.Value, row.Lon!.Value))
            .ToList();

        if (points.Count < pointCount)
        {
            ShowStatus(
                InfoBarSeverity.Warning,
                "Not enough positions",
                $"The view has {points.Count:N0} row(s) with a predicted landing position; " +
                $"{pointCount:N0} are needed for this hot spot.");
            return;
        }

        _hotSpotInProgress = true;
        try
        {
            ShowStatus(InfoBarSeverity.Informational, "Finding hot spot", $"Searching {points.Count:N0} positions...");

            // The solver is O(n^3) in the worst case, so keep it off the UI thread.
            var circle = await Task.Run(() =>
                MinimumKCircleSolver.FindSmallestEnclosingCircle(points, pointCount));

            if (circle is null)
            {
                ShowStatus(InfoBarSeverity.Warning, "No hot spot found", "No circle could be built from these positions.");
                return;
            }

            var enclosedRowCount = circle.EnclosedIndices.Count;
            var favoriteDialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "Flag hot-spot rows as favorites?",
                Content = new TextBlock
                {
                    Text = $"Set {enclosedRowCount:N0} row{(enclosedRowCount == 1 ? string.Empty : "s")} " +
                           "inside the hot-spot circle as favorites? Choose No to leave favorites unchanged.",
                    TextWrapping = TextWrapping.Wrap
                },
                PrimaryButtonText = "Yes",
                CloseButtonText = "No",
                DefaultButton = ContentDialogButton.Close
            };

            var flagFavorites = await favoriteDialog.ShowAsync() == ContentDialogResult.Primary;
            var favoritedCount = 0;
            if (flagFavorites)
            {
                var ids = circle.EnclosedIndices
                    .Where(index => index >= 0 && index < sourceRows.Count)
                    .Select(index => sourceRows[index].Id)
                    .ToList();
                if (ids.Count > 0)
                {
                    favoritedCount = await App.Database.SetRadiosondeFavoritesAsync(ids);
                    await ReloadRowsAsync();
                }
            }

            var picker = new FileSavePicker(XamlRoot.ContentIslandEnvironment.AppWindowId)
            {
                Title = $"Export {pointCount}-point hot spot to KML",
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = $"hotspot-{pointCount}points-{DateTime.Now:yyyyMMdd-HHmm}"
            };
            picker.FileTypeChoices.Add("KML file", new List<string> { ".kml" });

            var file = await picker.PickSaveFileAsync();
            if (file is null || string.IsNullOrEmpty(file.Path))
            {
                StatusInfoBar.IsOpen = false;
                return;
            }

            var kml = HotSpotKmlExporter.GenerateKml(
                circle,
                points,
                pointCount,
                $"Hot spot — {circle.EnclosedPoints.Count} points",
                AppSettings.MarkerColor,
                clampToGround: AppSettings.KmlClampToGround,
                markerIconUrl: KmlMarkerIconOptions.IconUrl(AppSettings.KmlMarkerIcon),
                markerScale: AppSettings.KmlMarkerScale,
                sourceRows: sourceRows,
                units: AppSettings.Units);
            await File.WriteAllTextAsync(file.Path, kml, new UTF8Encoding(false));

            var radius = AppSettings.Units == DistanceUnit.Miles
                ? $"{circle.RadiusMeters / 1609.344:0.##} mi"
                : $"{circle.RadiusMeters / 1000.0:0.##} km";
            var message = $"Wrote a {radius} radius circle around {circle.EnclosedPoints.Count:N0} " +
                          $"point(s) to {Path.GetFileName(file.Path)}.";
            if (flagFavorites)
            {
                message += $" Flagged {favoritedCount:N0} row{(favoritedCount == 1 ? string.Empty : "s")} as favorites.";
            }

            ShowStatus(InfoBarSeverity.Success, "Hot spot exported", message);
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not export hot spot", ex.Message);
        }
        finally
        {
            _hotSpotInProgress = false;
        }
    }

    private async Task ExportFilteredKmlAsync()
    {
        if (Application.Current is App app && app.RootWindow is MainWindow mainWindow)
        {
            await mainWindow.ExportKmlAsync(_displayRows);
        }
    }

    private void ExportResultsFlyout_Opened(object sender, object e)
    {
        RefreshArchiveExportOptions();
        UpdateExportActionButtons();
    }

    private void RefreshArchiveExportOptions()
    {
        for (var i = 0; i < _archiveExportOptions.Count; i++)
        {
            var label = DatabaseArchiveService.GetDisplayName(i);
            var item = _archiveExportOptions[i];
            item.Content = label;
            AutomationProperties.SetName(item, label);
            ToolTipService.SetToolTip(item, DatabaseArchiveService.GetPhysicalName(i));
        }
    }

    private void ExportTargetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initialized)
        {
            UpdateExportActionButtons();
        }
    }

    private void UpdateExportActionButtons()
    {
        var appendAllowed = SelectedDestination() == ExportResultDestination.Archive;
        ExportAppendButton.IsEnabled = appendAllowed;
        ToolTipService.SetToolTip(
            ExportAppendButton,
            appendAllowed
                ? $"Append the results to {DatabaseArchiveService.GetDisplayName(SelectedArchiveIndex())}."
                : "Append is only available for archive databases.");
    }

    private ExportResultDestination SelectedDestination() =>
        ExportTargetCombo.SelectedIndex switch
        {
            0 => ExportResultDestination.Csv,
            1 => ExportResultDestination.Kml,
            2 => ExportResultDestination.MainDatabase,
            >= ArchiveOptionStartIndex and < ArchiveOptionStartIndex + DatabaseArchiveService.ArchiveCount
                => ExportResultDestination.Archive,
            _ => ExportResultDestination.Csv
        };

    private int SelectedArchiveIndex() => ExportTargetCombo.SelectedIndex - ArchiveOptionStartIndex;

    private void ExportCancelButton_Click(object sender, RoutedEventArgs e) => ExportResultsFlyout.Hide();

    private async void ExportAppendButton_Click(object sender, RoutedEventArgs e)
    {
        if (!ExportAppendButton.IsEnabled || _exportOperationInProgress)
        {
            return;
        }

        ExportResultsFlyout.Hide();
        await RunExportAsync(overwrite: false);
    }

    private async void ExportOverwriteButton_Click(object sender, RoutedEventArgs e)
    {
        if (_exportOperationInProgress)
        {
            return;
        }

        ExportResultsFlyout.Hide();
        await RunExportAsync(overwrite: true);
    }

    private async Task RunExportAsync(bool overwrite)
    {
        _exportOperationInProgress = true;
        try
        {
            switch (SelectedDestination())
            {
                case ExportResultDestination.Csv:
                    await ExportFilteredCsvAsync();
                    break;
                case ExportResultDestination.Kml:
                    await ExportFilteredKmlAsync();
                    break;
                case ExportResultDestination.MainDatabase:
                    await CopyFilteredRowsToDatabaseAsync(App.Database, "Main DB", overwrite: true);
                    break;
                case ExportResultDestination.Archive:
                    var index = SelectedArchiveIndex();
                    await CopyFilteredRowsToDatabaseAsync(
                        DatabaseArchiveService.GetService(index),
                        DatabaseArchiveService.GetDisplayName(index),
                        overwrite);
                    break;
            }
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not export results", ex.Message);
        }
        finally
        {
            _exportOperationInProgress = false;
        }
    }

    private void AutoColorKmlToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_initialized)
        {
            AppSettings.KmlAutoColor = AutoColorKmlToggle.IsOn;
        }
    }

    private void KmlColorFieldCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initialized && KmlColorFieldCombo.SelectedIndex >= 0)
        {
            UpdateKmlBinOptions();
            AppSettings.KmlColorField = (KmlColorField)KmlColorFieldCombo.SelectedIndex;
        }
    }

    /// <summary>
    /// Recovery and Favorites are two-state fields, so only the two-bin option
    /// is available while either is selected. Switching to another field
    /// re-enables all counts, including for RecoveredBy.
    /// </summary>
    private void UpdateKmlBinOptions()
    {
        var twoColorFieldSelected = SelectedKmlColorField().UsesTwoColors();
        var desiredIndex = twoColorFieldSelected
            ? 0
            : AppSettings.KmlColorBinCount - AppSettings.MinKmlColorBinCount;

        if (KmlColorBinsCombo.SelectedIndex != desiredIndex)
        {
            KmlColorBinsCombo.SelectedIndex = desiredIndex;
        }

        for (var i = 1; i < KmlColorBinsCombo.Items.Count; i++)
        {
            if (KmlColorBinsCombo.Items[i] is ComboBoxItem item)
            {
                item.IsEnabled = !twoColorFieldSelected;
            }
        }
    }

    private KmlColorField SelectedKmlColorField() =>
        KmlColorFieldCombo.SelectedIndex >= 0
            ? (KmlColorField)KmlColorFieldCombo.SelectedIndex
            : AppSettings.KmlColorField;

    private void KmlColorBinsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initialized &&
            !SelectedKmlColorField().UsesTwoColors() &&
            KmlColorBinsCombo.SelectedIndex >= 0)
        {
            AppSettings.KmlColorBinCount =
                KmlColorBinsCombo.SelectedIndex + AppSettings.MinKmlColorBinCount;
        }
    }

    private static async Task ExportFilteredCsvAsync()
    {
        if (Application.Current is App app && app.RootWindow is MainWindow mainWindow)
        {
            await mainWindow.ExportCsvAsync();
        }
    }

    private async Task CopyFilteredRowsToDatabaseAsync(
        DatabaseService destination,
        string destinationLabel,
        bool overwrite)
    {
        var filter = FilterState.Current;
        var rows = await App.Database.GetRadiosondeReadingsAsync(int.MaxValue, filter);
        if (rows.Count == 0)
        {
            ShowStatus(
                InfoBarSeverity.Warning,
                "Nothing to export",
                filter is null
                    ? "The main database has no rows to export."
                    : $"No rows match the current filter ({filter.Describe()}).");
            return;
        }

        if (overwrite)
        {
            var readings = DatabaseOperations.DedupeBySondeId(rows)
                .Select(DatabaseOperations.ToReading)
                .ToList();
            var existingCount = await destination.GetRadiosondeReadingCountAsync();
            if (!await ConfirmDatabaseOverwriteAsync(
                    destinationLabel,
                    existingCount,
                    readings.Count,
                    filter is not null,
                    ReferenceEquals(destination, App.Database)))
            {
                return;
            }

            var written = await destination.ReplaceRadiosondeReadingsAsync(readings);
            ShowStatus(
                InfoBarSeverity.Success,
                "Results exported",
                $"Replaced {existingCount:N0} row(s) in {destinationLabel} with {written:N0} " +
                $"row{(written == 1 ? string.Empty : "s")} from the current results.");
        }
        else
        {
            // Merge resolves duplicate sonde ids: latest Received wins, then
            // Recovery=true, then the filtered row wins an exact tie.
            var result = await destination.MergeRadiosondeReadingsAsync(
                rows.Select(DatabaseOperations.ToReading).ToList(),
                preferIncomingOnExactTie: true,
                collapseExistingDuplicates: true);

            var duplicateNote = result.DuplicatesRemoved > 0
                ? $" Removed {result.DuplicatesRemoved:N0} older duplicate row(s)."
                : string.Empty;
            ShowStatus(
                InfoBarSeverity.Success,
                "Results appended",
                $"Added {result.Added:N0}, updated {result.Updated:N0}, left unchanged " +
                $"{result.Unchanged:N0} row(s) in {destinationLabel}.{duplicateNote} " +
                "Duplicate sonde ids keep the most recent received time, then Recovery=true, " +
                "then the filtered row.");
        }

        if (ReferenceEquals(destination, App.Database))
        {
            await ReloadRowsAsync();
        }
    }

    private async Task<bool> ConfirmDatabaseOverwriteAsync(
        string destinationLabel,
        long existingCount,
        int incomingCount,
        bool filtered,
        bool isMainDatabase)
    {
        var warning = filtered && isMainDatabase
            ? " Rows that do not match the current filter will be removed."
            : string.Empty;

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Overwrite {destinationLabel}?",
            Content = new TextBlock
            {
                Text = $"This replaces all {existingCount:N0} row(s) in \"{destinationLabel}\" with " +
                       $"{incomingCount:N0} row(s) from the current results.{warning} " +
                       "An overwrite cannot be undone.",
                TextWrapping = TextWrapping.Wrap
            },
            PrimaryButtonText = "Overwrite",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private async void ClearDisplayedFavorites_Click(object sender, RoutedEventArgs e)
    {
        if (_rowActionInProgress)
        {
            return;
        }

        var matching = FilterState.Current is { IsEmpty: false };
        _rowActionInProgress = true;
        try
        {
            var changed = await App.Database.ClearRadiosondeFavoritesForFilterAsync(FilterState.Current);
            await ReloadRowsAsync();
            ShowStatus(InfoBarSeverity.Success, "Favorites cleared",
                $"Cleared favorites for {changed:N0} {(matching ? "matching" : "total")} " +
                $"row{(changed == 1 ? string.Empty : "s")}.");
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not clear favorites", ex.Message);
        }
        finally
        {
            _rowActionInProgress = false;
        }
    }

    private async void ClearDisplayedMarkDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_rowActionInProgress)
        {
            return;
        }

        var matching = FilterState.Current is { IsEmpty: false };
        _rowActionInProgress = true;
        try
        {
            var changed = await App.Database.ClearRadiosondeMarkDeleteForFilterAsync(FilterState.Current);
            await ReloadRowsAsync();
            ShowStatus(InfoBarSeverity.Success, "MarkDelete cleared",
                $"Cleared MarkDelete for {changed:N0} {(matching ? "matching" : "total")} " +
                $"row{(changed == 1 ? string.Empty : "s")}.");
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not clear MarkDelete", ex.Message);
        }
        finally
        {
            _rowActionInProgress = false;
        }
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

    private void UpdateFilterSummary(ReadingFilter? filter)
    {
        var hasFilter = filter is { IsEmpty: false };
        FilterSummaryText.Text = hasFilter
            ? $"Filter: {filter!.Describe()}."
            : "No filter applied.";
        AttributeHeaderText.Text = filter?.HasAttributes == true
            ? "Narrow results (active)"
            : "Narrow results (optional)";
    }

    private void SyncFilterUiFromState(ReadingFilter? filter)
    {
        RestoreAttributes(filter);
        AttributeExpander.IsExpanded = filter?.HasAttributes == true;
    }

    private void SyncHeaderFilterFlags(ReadingFilter? filter)
    {
        if (_favoritesHeaderFilterActive && filter?.FavoritesOnly != true)
        {
            _favoritesHeaderFilterActive = false;
            _filterBeforeFavoritesHeader = null;
        }

        if (_markDeleteHeaderFilterActive && filter?.MarkDeleteOnly != true)
        {
            _markDeleteHeaderFilterActive = false;
            _filterBeforeMarkDeleteHeader = null;
        }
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

    private void RestoreAttributes(ReadingFilter? filter)
    {
        MaxAglBox.Value = filter?.MaxAglFeet is { } maxAgl ? AppSettings.FromFeet(maxAgl) : double.NaN;
        MaxAltBox.Value = filter?.MaxAltFeet is { } maxAlt ? AppSettings.FromFeet(maxAlt) : double.NaN;
        MaxDistanceBox.Value = filter?.MaxDistanceKilometers is { } maxDistance
            ? AppSettings.FromKilometers(maxDistance)
            : double.NaN;
        StartDateBox.Text = filter?.StartDate is { } start
            ? start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : string.Empty;
        EndDateBox.Text = filter?.EndDate is { } end
            ? end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : string.Empty;
        SondeIdPatternBox.Text = filter?.SondeIdPattern ?? string.Empty;
        ExcludeRecoveredCheck.IsChecked = filter?.ExcludeRecovered == true;
        FavoritesOnlyCheck.IsChecked = filter?.FavoritesOnly == true;
        MarkDeleteOnlyCheck.IsChecked = filter?.MarkDeleteOnly == true;
    }

    private async Task<(ReadingFilter? Filter, string? Error)> BuildFilterAsync()
    {
        SpatialFilter? spatial;

        if (GeofenceModeRadio.IsChecked == true)
        {
            spatial = null;

            if (GeofenceCombo.SelectedItem is GeofenceSummary summary)
            {
                try
                {
                    spatial = await App.Database.GetGeofenceAsync(summary.Id);
                }
                catch (Exception ex)
                {
                    return (null, $"Could not load the geofence: {ex.Message}");
                }

                if (spatial is null)
                {
                    await LoadGeofencesAsync();
                    return (null, "That geofence was deleted. Choose another one.");
                }

                // Preserve the Fence in / Fence out choice made on this page.
                spatial = ((GeofenceFilter)spatial) with { Exclude = GeofencePolarityToggle.IsOn };
            }
        }
        else
        {
            if (!TryCreateRadiusFilter(out var radius, out var radiusError))
            {
                return (null, radiusError);
            }

            spatial = radius;
        }

        if (!TryReadAttributes(
                out var maxAglFeet,
                out var maxAltFeet,
                out var maxDistanceKilometers,
                out var maxDistanceReference,
                out var startDate,
                out var endDate,
                out var pattern,
                out var attributesError))
        {
            return (null, attributesError);
        }

        return (new ReadingFilter
        {
            Spatial = spatial,
            MaxAglFeet = maxAglFeet,
            MaxAltFeet = maxAltFeet,
            MaxDistanceKilometers = maxDistanceKilometers,
            MaxDistanceReference = maxDistanceReference,
            StartDate = startDate,
            EndDate = endDate,
            SondeIdPattern = pattern,
            ExcludeRecovered = ExcludeRecoveredCheck.IsChecked == true,
            FavoritesOnly = FavoritesOnlyCheck.IsChecked == true,
            MarkDeleteOnly = MarkDeleteOnlyCheck.IsChecked == true
        }, null);
    }

    /// <summary>
    /// Builds the radius filter. Returns a null filter (no error) when the
    /// coordinate and radius fields are empty so the row detail filters can be used alone.
    /// </summary>
    private bool TryCreateRadiusFilter(out RadiusFilter? filter, out string error)
    {
        filter = null;
        error = string.Empty;

        var radius = RadiusBox.Value;
        var hasCoordinates = !string.IsNullOrWhiteSpace(CoordinatesBox.Text);

        if (!hasCoordinates && double.IsNaN(radius))
        {
            return true;
        }

        if (!hasCoordinates)
        {
            error = "Enter Latitude,Longitude in decimal degrees, for example 43.825,-114.163.";
            return false;
        }

        if (!TryParseCoordinatePair(
                CoordinatesBox.Text,
                "Filter coordinates",
                allowEmpty: false,
                out var latitude,
                out var longitude,
                out error))
        {
            return false;
        }

        if (double.IsNaN(radius) || radius <= 0)
        {
            error = $"Enter a radius greater than 0 {AppSettings.UnitsLabel}.";
            return false;
        }

        filter = new RadiusFilter(latitude!.Value, longitude!.Value, AppSettings.ToKilometers(radius));
        return true;
    }

    private bool TryReadAttributes(
        out double? maxAglFeet,
        out double? maxAltFeet,
        out double? maxDistanceKilometers,
        out GeoPoint? maxDistanceReference,
        out DateOnly? startDate,
        out DateOnly? endDate,
        out string? pattern,
        out string error)
    {
        maxAglFeet = null;
        maxAltFeet = null;
        maxDistanceKilometers = null;
        maxDistanceReference = null;
        startDate = null;
        endDate = null;
        pattern = null;

        var maxAgl = MaxAglBox.Value;
        if (!double.IsNaN(maxAgl))
        {
            if (maxAgl < 0)
            {
                error = "Max AGL must be 0 or greater.";
                return false;
            }

            maxAglFeet = AppSettings.ToFeet(maxAgl);
        }

        var maxAlt = MaxAltBox.Value;
        if (!double.IsNaN(maxAlt))
        {
            if (maxAlt < 0)
            {
                error = "Max landing altitude must be 0 or greater.";
                return false;
            }

            maxAltFeet = AppSettings.ToFeet(maxAlt);
        }

        var maxDistance = MaxDistanceBox.Value;
        if (!double.IsNaN(maxDistance))
        {
            if (maxDistance < 0)
            {
                error = "Max distance must be 0 or greater.";
                return false;
            }

            maxDistanceReference = AppSettings.ActiveReferencePosition;
            if (maxDistanceReference is null)
            {
                error = AppSettings.UseAlternateReference
                    ? "Enter an Alternate Ref Position before using Max distance."
                    : "Set a Reference Position on the Settings page before using Max distance.";
                return false;
            }

            maxDistanceKilometers = AppSettings.ToKilometers(maxDistance);
        }

        if (!TryParseOptionalDate(StartDateBox, "Received from", out startDate, out error) ||
            !TryParseOptionalDate(EndDateBox, "Received to", out endDate, out error))
        {
            return false;
        }

        if (startDate is { } start && endDate is { } end && start > end)
        {
            error = "The Received from date must be on or before the Received to date.";
            return false;
        }

        var text = SondeIdPatternBox.Text.Trim();
        pattern = text.Length == 0 ? null : text;

        error = string.Empty;
        return true;
    }

    private static bool TryParseOptionalDate(
        TextBox box,
        string label,
        out DateOnly? date,
        out string error)
    {
        date = null;
        error = string.Empty;

        var text = box.Text.Trim();
        if (text.Length == 0)
        {
            return true;
        }

        if (!DateOnly.TryParseExact(
                text,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsed))
        {
            error = $"{label}: enter the date as YYYY-MM-DD, for example 2026-11-01.";
            return false;
        }

        date = parsed;
        return true;
    }

    /// <summary>
    /// Parses a "lat,lon" pair in WGS 84 decimal degrees. Empty input is allowed
    /// only when <paramref name="allowEmpty"/> is true (used for the optional
    /// alternate reference position).
    /// </summary>
    private static bool TryParseCoordinatePair(
        string? text,
        string label,
        bool allowEmpty,
        out double? latitude,
        out double? longitude,
        out string error)
    {
        latitude = null;
        longitude = null;
        error = string.Empty;

        var trimmed = text?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            if (allowEmpty)
            {
                return true;
            }

            error = $"{label}: enter coordinates as Latitude,Longitude (for example 43.825,-114.163).";
            return false;
        }

        var parts = trimmed.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 2 ||
            !TryParseDoubleFlexible(parts[0], out var lat) ||
            !TryParseDoubleFlexible(parts[1], out var lon))
        {
            error = $"{label}: enter coordinates as Latitude,Longitude (for example 43.825,-114.163).";
            return false;
        }

        if (double.IsNaN(lat) || double.IsInfinity(lat) || lat < -90 || lat > 90)
        {
            error = $"{label}: latitude must be between -90 and 90.";
            return false;
        }

        if (double.IsNaN(lon) || double.IsInfinity(lon) || lon < -180 || lon > 180)
        {
            error = $"{label}: longitude must be between -180 and 180.";
            return false;
        }

        latitude = lat;
        longitude = lon;
        return true;
    }

    private static string FormatCoordinatePair(double? latitude, double? longitude) =>
        latitude is { } lat && longitude is { } lon
            ? $"{lat.ToString("0.######", CultureInfo.InvariantCulture)},{lon.ToString("0.######", CultureInfo.InvariantCulture)}"
            : string.Empty;

    private static bool TryParseDoubleFlexible(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value) ||
        double.TryParse(text, NumberStyles.Float | NumberStyles.AllowLeadingSign, CultureInfo.CurrentCulture, out value);

    private async Task LoadAsync(ReadingFilter? filter)
    {
        try
        {
            var total = await App.Database.GetRadiosondeReadingCountAsync();
            var rows = await App.Database.GetRadiosondeReadingsAsync(MaxRows + 1, filter);

            var truncated = rows.Count > MaxRows;
            var display = truncated ? rows.Take(MaxRows).ToList() : rows;

            _displayRows = DisplayRowNumbers.Assign(display);
            ApplySort();
            EmptyText.Text = filter is null
                ? "No rows stored yet. Import a CSV first."
                : "No rows match this filter.";
            EmptyText.Visibility = display.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (filter is null || filter.IsEmpty)
            {
                CountText.Text = truncated
                    ? $"Latest {MaxRows:N0} of {total:N0} rows"
                    : $"{total:N0} row{(total == 1 ? string.Empty : "s")}";
            }
            else if (filter.HasAttributes)
            {
                CountText.Text = truncated
                    ? $"{MaxRows:N0}+ matching"
                    : $"{rows.Count:N0} of {total:N0} rows match";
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
        _referenceWarningShown = false;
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
