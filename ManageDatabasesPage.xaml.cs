using System.Globalization;
using System.IO;
using CompassTrackerExplorer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace CompassTrackerExplorer;

/// <summary>
/// Copies, compares, and merges radiosonde rows between the main database and
/// the ten fixed archive databases, and lets the user rename the archives.
/// </summary>
public sealed partial class ManageDatabasesPage : Page
{
    private readonly bool _initialized;
    private readonly List<ArchiveAliasRow> _aliasRows = [];

    private bool _refreshing;
    private bool _busy;
    private bool _dialogOpen;

    private SondeComparison? _comparison;
    private DatabaseOption? _comparedA;
    private DatabaseOption? _comparedB;

    public ManageDatabasesPage()
    {
        InitializeComponent();

        for (var i = 0; i < DatabaseArchiveService.ArchiveCount; i++)
        {
            _aliasRows.Add(new ArchiveAliasRow(i));
        }

        AliasList.ItemsSource = _aliasRows;
        InitializeSelectors();

        _initialized = true;
        Loaded += ManageDatabasesPage_Loaded;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        PerformButton.IsEnabled = !busy;
        CommitMergeButton.IsEnabled = !busy;
        CreateBackupButton.IsEnabled = !busy;
        RestoreBackupButton.IsEnabled = !busy;
    }

    private DatabaseOperation CurrentOperation =>
        (DatabaseOperation)Math.Max(0, OperationCombo.SelectedIndex);

    private void UpdateModeWarning()
    {
        // Exchanging the selections never copies or overwrites a database.
        OverwriteWarning.IsOpen = ModeToggle.IsOn &&
            CurrentOperation != DatabaseOperation.Exchange;
    }

    // x:Bind formatters for the comparison lists.
    public static string FormatTime(DateTimeOffset? value) =>
        value?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture) ?? "-";

    public static string FormatCoordinate(double? value) =>
        value?.ToString("0.####", CultureInfo.CurrentCulture) ?? "-";

    // Altitudes are stored in feet; show them in the unit that matches the
    // Settings distance units (feet for Imperial, meters for Metric).
    public static string FormatAltitude(double? feet) =>
        feet is { } value
            ? $"{AppSettings.FromFeet(value).ToString("N0", CultureInfo.CurrentCulture)} {AppSettings.AltitudeLabel}"
            : "-";

    private async void ManageDatabasesPage_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await DatabaseArchiveService.InitializeAllAsync();
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not prepare archive databases", ex.Message);
        }

        await UpdateCountsAsync();
    }

    private void InitializeSelectors()
    {
        _refreshing = true;

        var all = BuildAllOptions();
        ACombo.ItemsSource = all;
        ACombo.SelectedItem = all.First(option => option.IsMain);

        var bItems = all.Where(option => !option.IsMain).ToList();
        BCombo.ItemsSource = bItems;
        BCombo.SelectedItem = PickDefaultB(bItems);

        _refreshing = false;
    }

    private void ACombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized || _refreshing)
        {
            return;
        }

        RebuildB();
        ClearComparison();
        _ = UpdateCountsAsync();
    }

    private void BCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized || _refreshing)
        {
            return;
        }

        ClearComparison();
        _ = UpdateCountsAsync();
    }

    private void OperationCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized || _refreshing)
        {
            return;
        }

        ClearComparison();
        UpdateModeWarning();
    }

    private void ModeToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_initialized)
        {
            return;
        }

        UpdateModeWarning();
    }

    private void AliasBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_initialized)
        {
            return;
        }

        if ((sender as FrameworkElement)?.DataContext is not ArchiveAliasRow row)
        {
            return;
        }

        var text = ((TextBox)sender).Text ?? string.Empty;
        if (string.Equals(row.Alias, text, StringComparison.Ordinal))
        {
            return;
        }

        row.Alias = text;
        DatabaseArchiveService.SetAlias(row.Index, text);
        RefreshOptionNames();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        _refreshing = true;

        var all = BuildAllOptions();
        ACombo.ItemsSource = all;
        ACombo.SelectedItem = all.First(option => option.IsMain);

        var bItems = all.Where(option => !option.IsMain).ToList();
        BCombo.ItemsSource = bItems;
        BCombo.SelectedItem = PickDefaultB(bItems);

        OperationCombo.SelectedIndex = 0;
        ModeToggle.IsOn = false;
        UpdateModeWarning();

        _refreshing = false;

        ClearComparison();
        _ = UpdateCountsAsync();
        ShowStatus(InfoBarSeverity.Informational, "Reset", "Selections returned to their defaults.");
    }

    private async void PerformOperation_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        if (ACombo.SelectedItem is not DatabaseOption a || BCombo.SelectedItem is not DatabaseOption b)
        {
            return;
        }

        var operation = CurrentOperation;

        if (operation is DatabaseOperation.CheckDuplicatesA or DatabaseOperation.CheckDuplicatesB)
        {
            await RunDuplicateCheckAsync(operation == DatabaseOperation.CheckDuplicatesA ? a : b);
            return;
        }

        if (a.ArchiveIndex == b.ArchiveIndex)
        {
            ShowStatus(InfoBarSeverity.Warning, "Choose different databases", "A and B must be different.");
            return;
        }

        if (operation == DatabaseOperation.Exchange)
        {
            await RunExchangeAsync(a, b);
            return;
        }

        try
        {
            switch (operation)
            {
                case DatabaseOperation.Compare:
                    await RunCompareAsync(a, b);
                    break;
                case DatabaseOperation.CopyAToB:
                    await RunCopyAsync(a, b);
                    break;
                case DatabaseOperation.CopyBToA:
                    await RunCopyAsync(b, a);
                    break;
            }
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Operation failed", ex.Message);
        }
    }

    private async Task RunExchangeAsync(DatabaseOption a, DatabaseOption b)
    {
        SetBusy(true);

        try
        {
            var aLabel = GetLabel(a);
            var bLabel = GetLabel(b);
            var serviceA = GetService(a);
            var serviceB = GetService(b);
            var aCount = await serviceA.GetRadiosondeReadingCountAsync();
            var bCount = await serviceB.GetRadiosondeReadingCountAsync();

            var confirmed = await ConfirmAsync(
                $"Exchange {aLabel} and {bLabel}?",
                $"This swaps the contents of \"{aLabel}\" ({aCount:N0} row(s)) with " +
                $"\"{bLabel}\" ({bCount:N0} row(s)). Both databases will be replaced " +
                "with the other's rows. This cannot be undone!",
                "Exchange");

            if (!confirmed)
            {
                return;
            }

            var counts = await DatabaseService.ExchangeRadiosondeReadingsAsync(serviceA, serviceB);

            ClearComparison();
            await UpdateCountsAsync();
            ShowStatus(
                InfoBarSeverity.Success,
                "Exchange complete",
                $"Moved {counts.FirstCount:N0} row(s) from \"{aLabel}\" to \"{bLabel}\" and " +
                $"{counts.SecondCount:N0} row(s) from \"{bLabel}\" to \"{aLabel}\".");
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Exchange failed", ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task RunCopyAsync(DatabaseOption source, DatabaseOption destination)
    {
        SetBusy(true);

        try
        {
            var overwrite = ModeToggle.IsOn;
            var sourceLabel = GetLabel(source);
            var destinationLabel = GetLabel(destination);

            var sourceRows = await GetService(source).GetRadiosondeReadingsAsync(int.MaxValue);
            var deduped = DatabaseOperations.DedupeBySondeId(sourceRows);

            if (overwrite)
            {
                var destinationCount = await GetService(destination).GetRadiosondeReadingCountAsync();
                var confirmed = await ConfirmAsync(
                    $"Overwrite {destinationLabel}?",
                    $"This replaces all {destinationCount:N0} row(s) in \"{destinationLabel}\" with " +
                    $"{deduped.Count:N0} row(s) from \"{sourceLabel}\". " +
                    "An overwrite of the destination database cannot be undone!",
                    "Overwrite");

                if (!confirmed)
                {
                    return;
                }

                await GetService(destination).ReplaceRadiosondeReadingsAsync(
                    deduped.Select(DatabaseOperations.ToReading).ToList());

                ShowStatus(
                    InfoBarSeverity.Success,
                    "Copy complete",
                    $"Replaced \"{destinationLabel}\" with {deduped.Count:N0} row(s) from \"{sourceLabel}\".");
            }
            else
            {
                var existingIds = await GetService(destination).GetRadiosondeIdsAsync();
                var toAdd = DatabaseOperations.SelectNewRows(deduped, existingIds);
                var skipped = deduped.Count - toAdd.Count;

                if (toAdd.Count > 0)
                {
                    await GetService(destination).AddRadiosondeReadingsAsync(
                        toAdd.Select(DatabaseOperations.ToReading).ToList());
                }

                ShowStatus(
                    InfoBarSeverity.Success,
                    "Copy complete",
                    $"Added {toAdd.Count:N0} row(s) to \"{destinationLabel}\" from \"{sourceLabel}\". " +
                    $"Skipped {skipped:N0} sonde id(s) already present.");
            }

            ClearComparison();
            await UpdateCountsAsync();
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task RunCompareAsync(DatabaseOption a, DatabaseOption b)
    {
        SetBusy(true);

        try
        {
            var aRows = await GetService(a).GetRadiosondeReadingsAsync(int.MaxValue);
            var bRows = await GetService(b).GetRadiosondeReadingsAsync(int.MaxValue);
            var comparison = DatabaseOperations.Compare(aRows, bRows);

            _comparison = comparison;
            _comparedA = a;
            _comparedB = b;

            UniqueAList.ItemsSource = comparison.UniqueToA;
            UniqueBList.ItemsSource = comparison.UniqueToB;
            UpdateComparisonHeaders();
            ComparisonSummary.Text =
                $"{comparison.CommonCount:N0} sonde id(s) appear in both databases. " +
                $"{comparison.UniqueToA.Count:N0} unique to A, {comparison.UniqueToB.Count:N0} unique to B.";
            ResultsCard.Visibility = Visibility.Visible;

            ShowStatus(
                InfoBarSeverity.Informational,
                "Comparison ready",
                "Review the unique rows, choose a merge action, then commit.");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task RunDuplicateCheckAsync(DatabaseOption option)
    {
        SetBusy(true);

        try
        {
            var label = GetLabel(option);
            var rows = await GetService(option).GetRadiosondeReadingsAsync(int.MaxValue);
            var duplicates = DatabaseOperations.FindDuplicateRows(rows);
            var count = duplicates.DuplicateRowCount;
            var idCount = duplicates.DuplicateSondeIdCount;

            if (count == 0)
            {
                ShowStatus(
                    InfoBarSeverity.Success,
                    "No duplicates found",
                    $"\"{label}\" has no duplicate sonde ids.");
                return;
            }

            var entryWord = count == 1 ? "entry" : "entries";
            var idWord = idCount == 1 ? "id" : "ids";
            var confirmed = await ConfirmAsync(
                "Delete duplicate entries?",
                $"Found {count:N0} duplicate {entryWord} across {idCount:N0} sonde {idWord} " +
                $"in \"{label}\". The entry with the latest received time will be kept; " +
                "if times match, the latest row is kept. " +
                $"Delete the other {count:N0} row(s)? This cannot be undone.",
                "Delete duplicates");

            if (!confirmed)
            {
                ShowStatus(
                    InfoBarSeverity.Informational,
                    "Duplicate check complete",
                    $"Found {count:N0} duplicate {entryWord} in \"{label}\". No rows were deleted.");
                return;
            }

            var deleted = await GetService(option).DeleteRadiosondeReadingsByIdsAsync(
                duplicates.RowsToDelete.Select(row => row.Id).ToList());

            ClearComparison();
            await UpdateCountsAsync();
            ShowStatus(
                InfoBarSeverity.Success,
                "Duplicates removed",
                $"Deleted {deleted:N0} duplicate row(s) from \"{label}\"; " +
                "kept the newest row for each sonde id.");
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Duplicate check failed", ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void CommitMerge_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        if (_comparison is not { } comparison || _comparedA is null || _comparedB is null)
        {
            ShowStatus(InfoBarSeverity.Warning, "Nothing to commit", "Run Compare A and B first.");
            return;
        }

        var action = (MergeAction)Math.Max(0, MergeCombo.SelectedIndex);
        var aLabel = GetLabel(_comparedA);
        var bLabel = GetLabel(_comparedB);
        var changed = false;

        try
        {
            SetBusy(true);

            switch (action)
            {
                case MergeAction.MergeIntoA:
                {
                    var added = await AppendRowsAsync(_comparedA, comparison.UniqueToB);
                    ShowStatus(
                        InfoBarSeverity.Success,
                        "Merged into A",
                        $"Added {added:N0} row(s) from \"{bLabel}\" to \"{aLabel}\".");
                    changed = true;
                    break;
                }

                case MergeAction.MergeIntoB:
                {
                    var added = await AppendRowsAsync(_comparedB, comparison.UniqueToA);
                    ShowStatus(
                        InfoBarSeverity.Success,
                        "Merged into B",
                        $"Added {added:N0} row(s) from \"{aLabel}\" to \"{bLabel}\".");
                    changed = true;
                    break;
                }

                case MergeAction.ExcludeFromA:
                {
                    if (!await ConfirmAsync(
                        "Exclude uniques from A?",
                        $"This deletes {comparison.UniqueToA.Count:N0} row(s) unique to \"{aLabel}\". " +
                        "This cannot be undone.",
                        "Delete"))
                    {
                        return;
                    }

                    var removed = await GetService(_comparedA).DeleteRadiosondeReadingsBySondeIdsAsync(
                        comparison.UniqueToA.Select(row => row.RadiosondeId).ToList());

                    ShowStatus(
                        InfoBarSeverity.Success,
                        "Excluded from A",
                        $"Removed {removed:N0} row(s) unique to \"{aLabel}\".");
                    changed = true;
                    break;
                }

                case MergeAction.ExcludeFromB:
                {
                    if (!await ConfirmAsync(
                        "Exclude uniques from B?",
                        $"This deletes {comparison.UniqueToB.Count:N0} row(s) unique to \"{bLabel}\". " +
                        "This cannot be undone.",
                        "Delete"))
                    {
                        return;
                    }

                    var removed = await GetService(_comparedB).DeleteRadiosondeReadingsBySondeIdsAsync(
                        comparison.UniqueToB.Select(row => row.RadiosondeId).ToList());

                    ShowStatus(
                        InfoBarSeverity.Success,
                        "Excluded from B",
                        $"Removed {removed:N0} row(s) unique to \"{bLabel}\".");
                    changed = true;
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Merge failed", ex.Message);
        }
        finally
        {
            SetBusy(false);
        }

        if (changed && _comparedA is not null && _comparedB is not null)
        {
            await RunCompareAsync(_comparedA, _comparedB);
            await UpdateCountsAsync();
        }
    }

    private async Task<int> AppendRowsAsync(
        DatabaseOption destination,
        IReadOnlyList<StoredRadiosondeReading> rows)
    {
        if (rows.Count == 0)
        {
            return 0;
        }

        var existingIds = await GetService(destination).GetRadiosondeIdsAsync();
        var toAdd = DatabaseOperations.SelectNewRows(rows, existingIds);

        if (toAdd.Count > 0)
        {
            await GetService(destination).AddRadiosondeReadingsAsync(
                toAdd.Select(DatabaseOperations.ToReading).ToList());
        }

        return toAdd.Count;
    }

    private void RebuildB()
    {
        var aIndex = (ACombo.SelectedItem as DatabaseOption)?.ArchiveIndex ?? -1;
        var previousB = (BCombo.SelectedItem as DatabaseOption)?.ArchiveIndex;

        _refreshing = true;

        var all = BuildAllOptions();
        var bItems = all.Where(option => option.ArchiveIndex != aIndex).ToList();
        BCombo.ItemsSource = bItems;
        BCombo.SelectedItem =
            (previousB is { } index ? bItems.FirstOrDefault(option => option.ArchiveIndex == index) : null)
            ?? PickDefaultB(bItems);

        _refreshing = false;
    }

    private void RefreshOptionNames()
    {
        var aIndex = (ACombo.SelectedItem as DatabaseOption)?.ArchiveIndex ?? -1;
        var bIndex = (BCombo.SelectedItem as DatabaseOption)?.ArchiveIndex;

        _refreshing = true;

        var all = BuildAllOptions();
        ACombo.ItemsSource = all;
        ACombo.SelectedItem = all.First(option => option.ArchiveIndex == aIndex);

        var bItems = all.Where(option => option.ArchiveIndex != aIndex).ToList();
        BCombo.ItemsSource = bItems;
        BCombo.SelectedItem =
            (bIndex is { } index ? bItems.FirstOrDefault(option => option.ArchiveIndex == index) : null)
            ?? PickDefaultB(bItems);

        _refreshing = false;

        UpdateComparisonHeaders();
        _ = UpdateCountsAsync();
    }

    private void UpdateComparisonHeaders()
    {
        if (_comparedA is null || _comparedB is null)
        {
            return;
        }

        var aCount = _comparison?.UniqueToA.Count ?? 0;
        var bCount = _comparison?.UniqueToB.Count ?? 0;
        UniqueAHeader.Text = $"Unique to A - {GetLabel(_comparedA)} ({aCount:N0})";
        UniqueBHeader.Text = $"Unique to B - {GetLabel(_comparedB)} ({bCount:N0})";
    }

    private void ClearComparison()
    {
        _comparison = null;
        _comparedA = null;
        _comparedB = null;

        UniqueAList.ItemsSource = null;
        UniqueBList.ItemsSource = null;
        ComparisonSummary.Text = string.Empty;
        ResultsCard.Visibility = Visibility.Collapsed;
    }

    private async Task UpdateCountsAsync()
    {
        if (ACombo.SelectedItem is not DatabaseOption a || BCombo.SelectedItem is not DatabaseOption b)
        {
            CountsText.Text = string.Empty;
            return;
        }

        try
        {
            var aCount = await GetService(a).GetRadiosondeReadingCountAsync();
            var bCount = await GetService(b).GetRadiosondeReadingCountAsync();
            CountsText.Text = $"{GetLabel(a)}: {aCount:N0} row(s)     {GetLabel(b)}: {bCount:N0} row(s)";
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not read row counts", ex.Message);
        }
    }

    private async void CreateBackup_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        try
        {
            var zipPath = await PickBackupSaveFileAsync();
            if (zipPath is null)
            {
                return;
            }

            SetBusy(true);
            await App.Database.InitializeAsync();
            await DatabaseArchiveService.InitializeAllAsync();

            var archivePaths = Enumerable
                .Range(0, DatabaseArchiveService.ArchiveCount)
                .Select(DatabaseArchiveService.GetPath)
                .ToList();
            var entries = DatabaseBackupService.BuildEntries(App.Database.DatabasePath, archivePaths);

            await DatabaseBackupService.CreateAsync(zipPath, entries);
            ShowStatus(
                InfoBarSeverity.Success,
                "Backup created",
                $"Saved {entries.Count} databases, including empty ones, to \"{Path.GetFileName(zipPath)}\".");
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Could not create backup", ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        try
        {
            var zipPath = await PickBackupZipAsync();
            if (zipPath is null)
            {
                return;
            }

            SetBusy(true);
            await App.Database.InitializeAsync();
            await DatabaseArchiveService.InitializeAllAsync();

            var available = await DatabaseBackupService.InspectAsync(zipPath);
            if (available.Count == 0)
            {
                ShowStatus(
                    InfoBarSeverity.Warning,
                    "No databases found",
                    "The selected zip does not contain the main database or any archive1.db through archive10.db files.");
                return;
            }

            var selected = await PickRestoreDatabasesAsync(available);
            if (selected is null || selected.Count == 0)
            {
                ShowStatus(
                    InfoBarSeverity.Informational,
                    "Restore canceled",
                    "No databases were selected.");
                return;
            }

            var overwrite = ModeToggle.IsOn;
            var tempRoot = Path.Combine(
                Path.GetTempPath(),
                "CompassTrackerExplorer",
                $"restore-{Guid.NewGuid():N}");
            var plans = new List<DatabaseRestorePlan>();

            try
            {
                foreach (var archiveIndex in selected.OrderBy(index => index))
                {
                    var backupRows = await DatabaseBackupService.ReadRadiosondeRowsAsync(
                        zipPath,
                        archiveIndex,
                        tempRoot);
                    var plan = await DatabaseBackupService.PrepareRestorePlanAsync(
                        GetService(archiveIndex),
                        backupRows,
                        archiveIndex,
                        overwrite);
                    plans.Add(plan);
                }
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }

            if (!await ConfirmRestoreAsync(plans, overwrite))
            {
                ShowStatus(
                    InfoBarSeverity.Informational,
                    "Restore canceled",
                    "No databases were changed.");
                return;
            }

            var details = new List<string>();
            foreach (var plan in plans)
            {
                var written = await DatabaseBackupService.ApplyRestorePlanAsync(
                    GetService(plan.ArchiveIndex),
                    plan);
                details.Add($"{GetDatabaseLabel(plan.ArchiveIndex)}: {written:N0} row(s)");
            }

            ClearComparison();
            await UpdateCountsAsync();
            ShowStatus(
                InfoBarSeverity.Success,
                "Restore complete",
                $"Updated {plans.Count} database(s). {string.Join("; ", details)}.");
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "Restore failed", ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task<string?> PickBackupSaveFileAsync()
    {
        var picker = new FileSavePicker(XamlRoot.ContentIslandEnvironment.AppWindowId)
        {
            Title = "Create database backup",
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = $"compass-tracker-databases-{DateTime.Now:yyyyMMdd-HHmm}"
        };
        picker.FileTypeChoices.Add("Zip archive", new List<string> { ".zip" });

        var file = await picker.PickSaveFileAsync();
        return file is null || string.IsNullOrEmpty(file.Path) ? null : file.Path;
    }

    private async Task<string?> PickBackupZipAsync()
    {
        var picker = new FileOpenPicker(XamlRoot.ContentIslandEnvironment.AppWindowId)
        {
            Title = "Choose a database backup zip file",
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            ViewMode = PickerViewMode.List
        };
        picker.FileTypeFilter.Add(".zip");

        var file = await picker.PickSingleFileAsync();
        return file is null || string.IsNullOrEmpty(file.Path) ? null : file.Path;
    }

    private async Task<IReadOnlyList<int>?> PickRestoreDatabasesAsync(IReadOnlySet<int> available)
    {
        var choices = new List<(int ArchiveIndex, CheckBox Box)>();

        for (var archiveIndex = DatabaseBackupService.MainArchiveIndex;
             archiveIndex < DatabaseBackupService.ArchiveCount;
             archiveIndex++)
        {
            var present = available.Contains(archiveIndex);
            var checkBox = new CheckBox
            {
                Content = present
                    ? GetDatabaseLabel(archiveIndex)
                    : $"{GetDatabaseLabel(archiveIndex)} (not in backup)",
                IsChecked = present,
                IsEnabled = present
            };
            AutomationProperties.SetAutomationId(
                checkBox,
                archiveIndex == DatabaseBackupService.MainArchiveIndex
                    ? "RestoreSelectMain"
                    : $"RestoreSelectArchive{archiveIndex + 1}");
            AutomationProperties.SetName(checkBox, $"Restore {GetDatabaseLabel(archiveIndex)}");
            choices.Add((archiveIndex, checkBox));
        }

        var choicePanel = new StackPanel { Spacing = 8 };
        foreach (var choice in choices)
        {
            choicePanel.Children.Add(choice.Box);
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Select databases to restore",
            Content = new ScrollViewer
            {
                Content = choicePanel,
                MaxHeight = 340,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            },
            PrimaryButtonText = "Continue",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };

        return await ShowDialogAsync(dialog) == ContentDialogResult.Primary
            ? choices
                .Where(choice => choice.Box.IsChecked == true)
                .Select(choice => choice.ArchiveIndex)
                .ToList()
            : null;
    }

    private async Task<bool> ConfirmRestoreAsync(
        IReadOnlyList<DatabaseRestorePlan> plans,
        bool overwrite)
    {
        var lines = plans.Select(plan =>
        {
            var label = GetDatabaseLabel(plan.ArchiveIndex);
            return overwrite
                ? $"{label}: overwrite with {plan.RowsToWrite:N0} row(s) from the backup."
                : $"{label}: add {plan.RowsToWrite:N0} row(s); skip " +
                  $"{plan.SkippedDuplicateCount:N0} duplicate sonde id(s).";
        });

        var message =
            string.Join(Environment.NewLine, lines) +
            Environment.NewLine + Environment.NewLine +
            "This import cannot be undone.";

        return await ConfirmAsync(
            overwrite ? "Overwrite and restore databases?" : "Restore databases?",
            message,
            overwrite ? "Overwrite and restore" : "Restore");
    }

    private static string GetDatabaseLabel(int archiveIndex)
    {
        if (archiveIndex == DatabaseBackupService.MainArchiveIndex)
        {
            return $"Main DB ({DatabaseService.DatabaseFileName})";
        }

        var physicalName = DatabaseArchiveService.GetPhysicalName(archiveIndex);
        var alias = DatabaseArchiveService.GetAlias(archiveIndex);
        return string.IsNullOrWhiteSpace(alias)
            ? physicalName
            : $"{physicalName} ({alias})";
    }

    private async Task<bool> ConfirmAsync(string title, string message, string primaryText)
    {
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

        return await ShowDialogAsync(dialog) == ContentDialogResult.Primary;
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

    private static DatabaseService GetService(DatabaseOption option) =>
        GetService(option.ArchiveIndex);

    private static DatabaseService GetService(int archiveIndex) =>
        archiveIndex == DatabaseBackupService.MainArchiveIndex
            ? App.Database
            : DatabaseArchiveService.GetService(archiveIndex);

    private static string GetLabel(DatabaseOption option) =>
        option.IsMain ? "Main DB" : DatabaseArchiveService.GetDisplayName(option.ArchiveIndex);

    private static List<DatabaseOption> BuildAllOptions()
    {
        var options = new List<DatabaseOption> { new(-1, "Main DB") };
        for (var i = 0; i < DatabaseArchiveService.ArchiveCount; i++)
        {
            options.Add(new DatabaseOption(i, DatabaseArchiveService.GetDisplayName(i)));
        }

        return options;
    }

    private static DatabaseOption PickDefaultB(List<DatabaseOption> items) =>
        items.FirstOrDefault(option => option.ArchiveIndex == 0)
        ?? items.FirstOrDefault(option => option.IsMain)
        ?? items[0];

    private enum DatabaseOperation
    {
        CopyAToB,
        CopyBToA,
        Exchange,
        Compare,
        CheckDuplicatesA,
        CheckDuplicatesB
    }

    private enum MergeAction
    {
        MergeIntoA,
        MergeIntoB,
        ExcludeFromA,
        ExcludeFromB
    }
}

/// <summary>
/// One entry in the A or B picker: the main database (index -1) or an archive.
/// </summary>
public sealed record DatabaseOption(int ArchiveIndex, string DisplayName)
{
    public bool IsMain => ArchiveIndex < 0;
}

/// <summary>
/// One editable archive name row in the "Archive names" list.
/// </summary>
public sealed class ArchiveAliasRow
{
    public ArchiveAliasRow(int index)
    {
        Index = index;
        PhysicalName = DatabaseArchiveService.GetPhysicalName(index);
        Alias = DatabaseArchiveService.GetAlias(index) ?? string.Empty;
    }

    public int Index { get; }

    public string PhysicalName { get; }

    public string Alias { get; set; }
}
