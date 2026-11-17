using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using CompassTrackerExplorer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CompassTrackerExplorer;

/// <summary>
/// Lists every working database (the main database plus the ten archives) with
/// its row count and local-time date range, and lets the user compact, delete
/// (clear all rows), or rename a selected database. Rename applies to archives
/// only, and the alias is shared with the Manage and Explore Databases page.
/// </summary>
public sealed partial class DbUtilitiesPage : Page
{
    private readonly ObservableCollection<DbUtilityRow> _rows = [];

    private bool _initialized;
    private bool _busy;
    private bool _dialogOpen;

    public DbUtilitiesPage()
    {
        InitializeComponent();

        _rows.Add(new DbUtilityRow(-1));
        for (var i = 0; i < DatabaseArchiveService.ArchiveCount; i++)
        {
            _rows.Add(new DbUtilityRow(i));
        }

        DbList.ItemsSource = _rows;

        _initialized = true;
        Loaded += DbUtilitiesPage_Loaded;
    }

    private async void DbUtilitiesPage_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await DatabaseArchiveService.InitializeAllAsync();
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not prepare archive databases", ex.Message);
        }

        await RefreshAllAsync();
    }

    private void DbList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized)
        {
            return;
        }

        UpdateSelectionUi();
    }

    private async void Compact_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || DbList.SelectedItem is not DbUtilityRow row)
        {
            return;
        }

        _busy = true;
        UpdateSelectionUi();

        try
        {
            await GetService(row).CompactAsync();
            ShowStatus(InfoBarSeverity.Success, "Compacted", $"\"{GetDisplayName(row)}\" was compacted.");
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Compact failed", ex.Message);
        }
        finally
        {
            _busy = false;
            UpdateSelectionUi();
        }

        await RefreshRowAsync(row);
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || DbList.SelectedItem is not DbUtilityRow row)
        {
            return;
        }

        var name = GetDisplayName(row);
        var confirmed = await ConfirmAsync(
            $"Delete all rows in \"{name}\"?",
            "This permanently removes every radiosonde row from this database. Saved geofences are kept. " +
            "This cannot be undone!",
            "Delete rows");

        if (!confirmed)
        {
            return;
        }

        _busy = true;
        UpdateSelectionUi();

        try
        {
            await GetService(row).ClearRadiosondeReadingsAsync();
            ShowStatus(InfoBarSeverity.Success, "Rows deleted", $"All radiosonde rows were removed from \"{name}\".");
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Delete failed", ex.Message);
        }
        finally
        {
            _busy = false;
            UpdateSelectionUi();
        }

        await RefreshRowAsync(row);
    }

    private async void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || DbList.SelectedItem is not DbUtilityRow row || !row.IsArchive)
        {
            return;
        }

        var text = RenameBox.Text?.Trim() ?? string.Empty;
        DatabaseArchiveService.SetAlias(row.ArchiveIndex, text);

        await RefreshRowAsync(row);
        UpdateSelectionUi();

        var name = GetDisplayName(row);
        ShowStatus(
            InfoBarSeverity.Success,
            "Renamed",
            string.IsNullOrEmpty(text)
                ? $"\"{name}\" no longer has an alias, so it shows its file name again."
                : $"\"{DatabaseArchiveService.GetPhysicalName(row.ArchiveIndex)}\" is now named \"{name}\".");
    }

    private async Task RefreshAllAsync()
    {
        foreach (var row in _rows)
        {
            await RefreshRowAsync(row);
        }
    }

    private async Task RefreshRowAsync(DbUtilityRow row)
    {
        row.DisplayName = GetDisplayName(row);

        try
        {
            var service = GetService(row);
            var count = await service.GetRadiosondeReadingCountAsync();
            var (oldest, newest) = await service.GetRadiosondeReadingTimeRangeAsync();

            row.CountText = count == 1 ? "1 row" : $"{count:N0} rows";
            row.RangeText = FormatRange(oldest, newest);
        }
        catch (Exception ex)
        {
            row.CountText = "Unavailable";
            row.RangeText = ex.Message;
        }
    }

    private void UpdateSelectionUi()
    {
        var row = DbList.SelectedItem as DbUtilityRow;
        var hasSelection = row is not null;

        SelectedNameText.Text = hasSelection ? GetDisplayName(row!) : "Select a database";

        CompactButton.IsEnabled = hasSelection && !_busy;
        DeleteButton.IsEnabled = hasSelection && !_busy;

        var canRename = hasSelection && row!.IsArchive && !_busy;
        RenameBox.IsEnabled = canRename;
        RenameButton.IsEnabled = canRename;
        RenameHint.Visibility = hasSelection && row!.IsMain ? Visibility.Visible : Visibility.Collapsed;

        RenameBox.Text = canRename
            ? DatabaseArchiveService.GetAlias(row!.ArchiveIndex) ?? string.Empty
            : string.Empty;
    }

    private static string FormatRange(DateTimeOffset? oldest, DateTimeOffset? newest)
    {
        if (oldest is null || newest is null)
        {
            return "No dated rows";
        }

        var first = oldest.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture);
        var last = newest.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture);

        return first == last
            ? $"{first} (local time)"
            : $"{first} to {last} (local time)";
    }

    private static DatabaseService GetService(DbUtilityRow row) =>
        row.IsMain ? App.Database : DatabaseArchiveService.GetService(row.ArchiveIndex);

    private static string GetDisplayName(DbUtilityRow row) =>
        row.IsMain ? "Main DB" : DatabaseArchiveService.GetDisplayName(row.ArchiveIndex);

    private async Task<bool> ConfirmAsync(string title, string message, string primaryText)
    {
        if (_dialogOpen)
        {
            return false;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = title,
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap
            },
            PrimaryButtonText = primaryText,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };

        _dialogOpen = true;
        try
        {
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        finally
        {
            _dialogOpen = false;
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
/// One database row in the DB Utilities list: the main database (index -1) or
/// one of the archives. Row count and date range update after each operation.
/// </summary>
public sealed class DbUtilityRow : INotifyPropertyChanged
{
    private string _displayName = string.Empty;
    private string _countText = "Reading...";
    private string _rangeText = string.Empty;

    public DbUtilityRow(int archiveIndex)
    {
        ArchiveIndex = archiveIndex;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public int ArchiveIndex { get; }

    public bool IsMain => ArchiveIndex < 0;

    public bool IsArchive => ArchiveIndex >= 0;

    public string DisplayName
    {
        get => _displayName;
        set => Set(ref _displayName, value);
    }

    public string CountText
    {
        get => _countText;
        set => Set(ref _countText, value);
    }

    public string RangeText
    {
        get => _rangeText;
        set => Set(ref _rangeText, value);
    }

    private void Set(ref string field, string value, [CallerMemberName] string? propertyName = null)
    {
        if (string.Equals(field, value, StringComparison.Ordinal))
        {
            return;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
