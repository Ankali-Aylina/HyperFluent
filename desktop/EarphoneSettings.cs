using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json;

namespace HyperFluent.Desktop;

public sealed partial class MainWindow
{
    private void OpenEarphoneSettings(Earphone device)
    {
        if (!HasEarphone(device) || !device.Connected) return;
        if (Busy.IsActive || quickFiles != null)
        {
            ShowToast(null, "headphones", "耳机设置", "请先完成当前操作。", 5, null);
            return;
        }
        if (popupEarphone == device) DismissToast(earphoneNotice);
        selectedEarphone = device;
        ShowQuickWindow(null, "earphone");
    }

    private bool ViewingEarphone(Earphone device) => quickWindow != null && quickFiles == null &&
        quickPage == "earphone" && selectedEarphone == device;

    private async Task LoadEarphoneSettings()
    {
        RenderEarphoneSettings();
        if (selectedEarphone is not { Connected: true } device || !HasEarphone(device)) return;
        int revision = device.Revision;
        bool Current() => ViewingEarphone(device) && HasEarphone(device) && device.Revision == revision;
        if (signedIn == null) await ReadAccountDevices();
        if (!Current()) return;
        var request = new { localId = device.Id };
        var support = await manager.InvokeSessionAsync("earphone.devices.isSupportAutoFlowPod", request, Current);
        if (!Current()) return;
        device.AutoConnect = null;
        if (ReadAutoFlow(support, "support"))
        {
            var result = await manager.InvokeSessionAsync("earphone.devices.isEnableAutoFlow", request, Current);
            if (!Current()) return;
            device.AutoConnect = ReadAutoFlow(result, "enable");
        }
        RenderEarphoneSettings();
    }

    private static bool ReadAutoFlow(JsonElement data, string key)
    {
        var value = data.GetProperty(key).ToString();
        if (bool.TryParse(value, out bool flag)) return flag;
        if (int.TryParse(value, out int number)) return number != 0;
        throw new InvalidDataException("耳机自动连接状态无法识别。");
    }

    private void RenderEarphoneSettings()
    {
        if (selectedEarphone is not { } device || !ViewingEarphone(device)) return;
        quickSettings.Children.Clear();
        if (!HasEarphone(device) || !device.Connected)
        {
            quickSettings.Children.Add(new TextBlock { Text = "耳机已断开连接。" });
            return;
        }
        int revision = device.Revision;
        bool Current() => HasEarphone(device) && ViewingEarphone(device) && device.Revision == revision;
        var body = new StackPanel { Spacing = 10 };
        var card = new Grid { Style = (Style)Root.Resources["Panel"], Padding = new Thickness(12), Children = { body } };
        body.Children.Add(Art.Icon("headphones", 58));
        body.Children.Add(new TextBlock { Text = device.Name, TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        var battery = new Grid { ColumnSpacing = 4 };
        foreach (var (name, value) in new[] { ("左耳", device.Left), ("右耳", device.Right), ("充电盒", device.Case) })
        {
            var cell = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Spacing = 2 };
            cell.Children.Add(new TextBlock { Text = name, Style = (Style)Root.Resources["Detail"], TextAlignment = TextAlignment.Center });
            cell.Children.Add(new TextBlock { Text = value, TextAlignment = TextAlignment.Center });
            Grid.SetColumn(cell, battery.ColumnDefinitions.Count);
            battery.ColumnDefinitions.Add(new ColumnDefinition());
            battery.Children.Add(cell);
        }
        body.Children.Add(battery);
        var modes = new RadioButtons { Header = "噪声控制", MaxColumns = 3 };
        foreach (string label in new[] { "关闭", "降噪", "通透" })
            modes.Items.Add(new RadioButton { Content = label, MinWidth = 74 });
        modes.SelectedIndex = device.Mode;
        modes.SelectionChanged += async (_, _) =>
        {
            int requested = modes.SelectedIndex;
            if (!modes.IsLoaded || !Current() || requested < 0 || requested == device.Mode) return;
            int version = device.ModeVersion;
            await Execute(async () =>
            {
                string method = requested switch { 1 => "setReduceNoiseMode", 2 => "setTransMode", _ => "setCloseMode" };
                await manager.InvokeSessionAsync("earphone.info." + method, new { id = device.Id }, Current);
                if (!Current() || version != device.ModeVersion) return;
                device.Mode = requested;
                if (!quickSettings.Children.Contains(card)) RenderEarphoneSettings();
            });
            if (Current()) modes.SelectedIndex = device.Mode;
        };
        body.Children.Add(modes);
        if (device.AutoConnect is bool enabled)
        {
            var autoConnect = SwitchRow("自动连接", signedIn == true ? "自动连接本机，或开启该功能的同账号设备。" : "请先登录小米账号。",
                enabled, async enable =>
                {
                    bool CanWrite() => Current() && signedIn == true;
                    if (!CanWrite()) throw new InvalidOperationException("请重新打开耳机设置并检查登录状态。");
                    int localId = device.Id;
                    await manager.InvokeSessionAsync("earphone.devices.enableAutoFlow", new { localId, enable }, CanWrite);
                    var result = await manager.InvokeSessionAsync("earphone.devices.isEnableAutoFlow", new { localId }, CanWrite);
                    bool actual = ReadAutoFlow(result, "enable");
                    if (CanWrite())
                    {
                        device.AutoConnect = actual;
                        if (!quickSettings.Children.Contains(card)) RenderEarphoneSettings();
                    }
                    return actual;
                });
            ((ToggleSwitch)autoConnect.Children[^1]).IsEnabled = signedIn == true;
            body.Children.Add(autoConnect);
        }
        var disconnect = new Button { Content = "断开连接", HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = !device.Busy };
        disconnect.Click += (_, _) => { if (Current()) EarphoneAction(device, "disconnect", false); };
        body.Children.Add(disconnect);
        quickSettings.Children.Add(card);
    }
}
