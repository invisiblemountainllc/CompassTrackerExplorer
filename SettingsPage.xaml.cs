using System.Globalization;
using CompassTrackerExplorer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.UI;

namespace CompassTrackerExplorer;

/// <summary>
/// App settings: distance units and the KML marker color.
/// </summary>
public sealed partial class SettingsPage : Page
{
    private bool _initialized;

    public SettingsPage()
    {
        InitializeComponent();

        UnitsSelector.SelectedIndex = AppSettings.Units == DistanceUnit.Miles ? 1 : 0;
        MarkerColorPicker.Color = FromHex(AppSettings.MarkerColor);
        UpdateColorText();

        _initialized = true;
        UnitsSelector.SelectionChanged += UnitsSelector_SelectionChanged;
    }

    private void UnitsSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized)
        {
            return;
        }

        AppSettings.Units = UnitsSelector.SelectedIndex == 1
            ? DistanceUnit.Miles
            : DistanceUnit.Kilometers;
    }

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
