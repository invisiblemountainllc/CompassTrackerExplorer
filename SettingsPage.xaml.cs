using System.Globalization;
using CompassTrackerExplorer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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

    public SettingsPage()
    {
        InitializeComponent();

        UnitsSelector.SelectedIndex = AppSettings.Units == DistanceUnit.Miles ? 1 : 0;
        MarkerColorPicker.Color = FromHex(AppSettings.MarkerColor);
        UpdateColorText();
        GeofenceToggle.IsOn = AppSettings.KmlShowGeofence;
        ReferenceCircleToggle.IsOn = AppSettings.KmlShowReferenceCircle;
        UpdateReferenceUnitLabels();
        LoadReferenceValues();

        _initialized = true;
        UnitsSelector.SelectionChanged += UnitsSelector_SelectionChanged;
        GeofenceToggle.Toggled += GeofenceToggle_Toggled;
        ReferenceCircleToggle.Toggled += ReferenceCircleToggle_Toggled;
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
        var label = AppSettings.ReferenceRadiusLabel;
        ReferenceAltitudeBox.Header = $"Altitude ({label})";
        ReferenceRadiusBox.Header = $"Radius ({label})";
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

    private void MarkerColorPicker_ColorChanged(ColorPicker sender, ColorChangedEventArgs args)
    {
        UpdateColorText();

        if (!_initialized)
        {
            return;
        }

        AppSettings.MarkerColor = ToHex(args.NewColor);
    }

    private void UpdateColorText()
    {
        ColorHexText.Text = $"Marker color: {ToHex(MarkerColorPicker.Color)}";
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
