using System.IO;
using CompassTrackerExplorer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace CompassTrackerExplorer;

/// <summary>
/// The main content page displayed inside the application window.
/// Lets the user pick a radiosonde CSV export and import it into SQLite.
/// </summary>
public sealed partial class MainPage : Page
{
    public MainPage()
    {
        InitializeComponent();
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

        SetBusy(true);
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
            SetBusy(false);
        }
    }

    private async Task RefreshTotalAsync()
    {
        var total = await App.Database.GetRadiosondeReadingCountAsync();
        TotalRowsText.Text = total.ToString("N0");
    }

    private void SetBusy(bool busy)
    {
        ImportButton.IsEnabled = !busy;
        ImportProgress.IsActive = busy;
    }

    private void ShowStatus(InfoBarSeverity severity, string title, string message)
    {
        StatusInfoBar.Severity = severity;
        StatusInfoBar.Title = title;
        StatusInfoBar.Message = message;
        StatusInfoBar.IsOpen = true;
    }
}
