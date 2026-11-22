using CompassTrackerExplorer.Services;
using Microsoft.UI.Xaml.Controls;

namespace CompassTrackerExplorer;

public sealed partial class AboutPage : Page
{
    public AboutPage()
    {
        InitializeComponent();
    }

    public string VersionName => AppInfo.VersionName;

    public string VersionCodeText => AppInfo.VersionCode.ToString();
}
