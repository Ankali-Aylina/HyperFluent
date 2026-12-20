using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace HyperFluent.Desktop;

internal static class Art
{
    internal static string? ModuleIcon(string key) => key switch
    {
        "miDrop" => "share",
        "earphoneQuickConnect" => "headphones",
        "powerSavingMode" => "powerSaver",
        "miracast" => "tv",
        "devicePin" => "pin",
        "netCollab" => "hotspot",
        "cameraCooperation" => "camera",
        "deviceRing" => "location_ripple",
        "deviceInfo" => "devices",
        "handoff" or "autoConnectCar" or "smartDesktop" or "nfcShareOpenDesktop" or "padMirrorClone"
            or "padMirrorExtend" or "padShare" or "clipboardSync" or "connection" or "audioShare"
            or "telephoneCooperation" or "shareSearch" or "remoteFileManagement" or "lowPowerNotification" => key,
        _ => null
    };

    internal static void SettingsHeader(Expander expander, string icon)
    {
        var label = (string)expander.Header;
        AutomationProperties.SetName(expander, label);
        expander.Header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(4, 0, 0, 0),
            Spacing = 10,
            Children = { Icon(icon, 26), new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center } }
        };
    }

    internal static ImageIcon Icon(string name, double size) => new()
    {
        Width = size,
        Height = size,
        Source = new SvgImageSource(new Uri($"ms-appx:///Assets/Icons/{ModuleIcon(name) ?? name}.svg"))
    };
}
