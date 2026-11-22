using System.Globalization;
using CompassTrackerExplorer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace CompassTrackerExplorer;

/// <summary>
/// App settings: distance units, the user reference position, the KML marker
/// color, and KML export overlays.
/// </summary>
public sealed partial class SettingsPage : Page
{
    private bool _initialized;
    private bool _syncingReferenceBoxes;
    private bool _revertingReferenceToggle;
    private bool _dialogOpen;

    public SettingsPage()
    {
        InitializeComponent();

        UnitsSelector.SelectedIndex = AppSettings.Units == DistanceUnit.Miles ? 1 : 0;
        UpdateColorPreview(FromHex(AppSettings.MarkerColor));
        GeofenceToggle.IsOn = AppSettings.KmlShowGeofence;
        ReferenceCircleToggle.IsOn = AppSettings.KmlShowReferenceCircle;
        ClampToGroundToggle.IsOn = AppSettings.KmlClampToGround;
        UpdateReferenceUnitLabels();
        LoadReferenceValues();

        _initialized = true;
        UnitsSelector.SelectionChanged += UnitsSelector_SelectionChanged;
        GeofenceToggle.Toggled += GeofenceToggle_Toggled;
        ReferenceCircleToggle.Toggled += ReferenceCircleToggle_Toggled;
        ClampToGroundToggle.Toggled += ClampToGroundToggle_Toggled;
    }

    private void UnitsSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized)
        {
            return;
        }

        var units = UnitsSelector.SelectedIndex == 1
            ? DistanceUnit.Miles
            : DistanceUnit.Kilometers;
        if (units == AppSettings.Units)
        {
            return;
        }

        // Keep the physical reference values unchanged while redisplaying them
        // in the newly selected units.
        var altitudeFeet = AppSettings.ReferenceAltitudeFeet;
        var radiusMeters = AppSettings.ReferenceRadiusMeters;

        AppSettings.Units = units;
        UpdateReferenceUnitLabels();
        SetReferenceBoxes(
            AppSettings.ReferenceLatitude ?? double.NaN,
            AppSettings.ReferenceLongitude ?? double.NaN,
            altitudeFeet is { } feet ? AppSettings.FromFeet(feet) : double.NaN,
            radiusMeters is { } meters ? AppSettings.FromReferenceMeters(meters) : double.NaN);
    }

    private void GeofenceToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_initialized)
        {
            return;
        }

        AppSettings.KmlShowGeofence = GeofenceToggle.IsOn;
    }

    private void ClampToGroundToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_initialized)
        {
            return;
        }

        AppSettings.KmlClampToGround = ClampToGroundToggle.IsOn;
    }

    private void ReferenceCircleToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_initialized || _revertingReferenceToggle)
        {
            return;
        }

        if (ReferenceCircleToggle.IsOn && !AppSettings.HasReferenceCircle)
        {
            _revertingReferenceToggle = true;
            ReferenceCircleToggle.IsOn = false;
            _revertingReferenceToggle = false;

            ReferenceInfoBar.Severity = InfoBarSeverity.Warning;
            ReferenceInfoBar.Title = "Reference position required";
            ReferenceInfoBar.Message =
                "Set the reference latitude, longitude, and radius before turning on Include Reference Circle.";
            ReferenceInfoBar.IsOpen = true;
        }

        AppSettings.KmlShowReferenceCircle = ReferenceCircleToggle.IsOn;
    }

    private void ReferenceLatitudeBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_initialized || _syncingReferenceBoxes)
        {
            return;
        }

        AppSettings.ReferenceLatitude = NullableValue(args.NewValue);
    }

    private void ReferenceLongitudeBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_initialized || _syncingReferenceBoxes)
        {
            return;
        }

        AppSettings.ReferenceLongitude = NullableValue(args.NewValue);
    }

    private void ReferenceAltitudeBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_initialized || _syncingReferenceBoxes)
        {
            return;
        }

        AppSettings.ReferenceAltitudeFeet = NullableValue(args.NewValue) is { } value
            ? AppSettings.ToFeet(value)
            : null;
    }

    private void ReferenceRadiusBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_initialized || _syncingReferenceBoxes)
        {
            return;
        }

        AppSettings.ReferenceRadiusMeters = NullableValue(args.NewValue) is { } value
            ? AppSettings.ToReferenceMeters(value)
            : null;
    }

    private void LoadReferenceValues()
    {
        SetReferenceBoxes(
            AppSettings.ReferenceLatitude ?? double.NaN,
            AppSettings.ReferenceLongitude ?? double.NaN,
            AppSettings.ReferenceAltitudeFeet is { } feet ? AppSettings.FromFeet(feet) : double.NaN,
            AppSettings.ReferenceRadiusMeters is { } meters ? AppSettings.FromReferenceMeters(meters) : double.NaN);
    }

    private void UpdateReferenceUnitLabels()
    {
        ReferenceAltitudeBox.Header = $"Altitude ({AppSettings.AltitudeLabel})";
        ReferenceRadiusBox.Header = $"Radius ({AppSettings.ReferenceRadiusLabel})";
    }

    private void SetReferenceBoxes(double latitude, double longitude, double altitude, double radius)
    {
        _syncingReferenceBoxes = true;
        try
        {
            ReferenceLatitudeBox.Value = latitude;
            ReferenceLongitudeBox.Value = longitude;
            ReferenceAltitudeBox.Value = altitude;
            ReferenceRadiusBox.Value = radius;
        }
        finally
        {
            _syncingReferenceBoxes = false;
        }
    }

    private static double? NullableValue(double value) => double.IsNaN(value) ? null : value;

    /// <summary>
    /// Opens the color picker in a dialog when the current color swatch is
    /// clicked. The selection is previewed live and saved only when Done is
    /// clicked, so Cancel leaves the stored color untouched.
    /// </summary>
    private async void MarkerColorButton_Click(object sender, RoutedEventArgs e)
    {
        if (_dialogOpen)
        {
            return;
        }

        _dialogOpen = true;
        try
        {
            var picker = new ColorPicker
            {
                Color = FromHex(AppSettings.MarkerColor),
                IsAlphaEnabled = false,
                IsAlphaSliderVisible = false,
                IsColorChannelTextInputVisible = true,
                IsColorPreviewVisible = true,
                IsColorSliderVisible = true,
                IsHexInputVisible = true
            };
            picker.ColorChanged += (_, args) => UpdateColorPreview(args.NewColor);

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "Choose KML marker color",
                Content = picker,
                PrimaryButtonText = "Done",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary
            };

            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                AppSettings.MarkerColor = ToHex(picker.Color);
                UpdateColorPreview(picker.Color);
            }
            else
            {
                UpdateColorPreview(FromHex(AppSettings.MarkerColor));
            }
        }
        catch
        {
            UpdateColorPreview(FromHex(AppSettings.MarkerColor));
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private void UpdateColorPreview(Color color)
    {
        var hex = ToHex(color);
        MarkerColorCircle.Fill = new SolidColorBrush(color);
        ColorHexText.Text = $"Marker color: {hex}";
        AutomationProperties.SetHelpText(
            MarkerColorButton,
            $"Current color {hex}. Activate to choose a different color.");
    }

    private static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    private static Color FromHex(string hex)
    {
        var value = (hex ?? string.Empty).TrimStart('#');
        if (value.Length != 6 ||
            !byte.TryParse(value.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var red) ||
            !byte.TryParse(value.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var green) ||
            !byte.TryParse(value.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var blue))
        {
            value = AppSettings.DefaultMarkerColor.TrimStart('#');
            red = byte.Parse(value.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            green = byte.Parse(value.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            blue = byte.Parse(value.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }

        return Color.FromArgb(255, red, green, blue);
    }
}
