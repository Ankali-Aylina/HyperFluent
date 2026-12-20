using System.ComponentModel;
using System.Text.Json;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace HyperFluent.Desktop;

public sealed partial class MainWindow
{
    private sealed class EdgePanel(bool teaching, int direction, int position)
    {
        internal readonly Window Popup = new() { Title = "键鼠共享 · 屏幕边缘" };
        internal readonly StackPanel Items = new() { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        internal readonly Dictionary<string, DeviceEntry> Devices = new(StringComparer.OrdinalIgnoreCase);
        internal readonly bool Teaching = teaching;
        internal string? Selected;
        internal bool Starting;

        internal void Place()
        {
            var cursor = System.Windows.Forms.Cursor.Position;
            int monitorX = direction == 0 || Teaching ? position : position - 1;
            var area = DisplayArea.GetFromPoint(new PointInt32(monitorX, cursor.Y), DisplayAreaFallback.Nearest).WorkArea;
            var app = Popup.AppWindow;
            if (!app.IsVisible) app.Move(new PointInt32(area.X, area.Y));
            double scale = GetDpiForWindow(Win32Interop.GetWindowFromWindowId(app.Id)) / 96d;
            int padding = (int)(56 * scale);
            int width = Math.Min(area.Width, (int)Math.Round((Teaching ? 210 : Selected == null && Devices.Count > 0 ? 74 : 30) * scale));
            int height = Teaching ? Math.Min(area.Height, (int)(95 * scale)) : Math.Max(1, area.Height - 2 * padding);
            int inset = Teaching ? (int)(44 * scale) : 0;
            int left = direction == 0 ? position + inset : position + 1 - width - inset;
            int top = Teaching ? cursor.Y - height / 2 : area.Y + padding;
            app.MoveAndResize(new RectInt32(Math.Clamp(left, area.X, area.X + area.Width - width),
                Math.Clamp(top, area.Y, area.Y + area.Height - height), width, height));
        }
    }

    private EdgePanel? edgePanel;

    private void DismissEdge(bool notify = true)
    {
        var panel = edgePanel;
        if (panel == null) return;
        edgePanel = null;
        panel.Popup.Close();
        if (notify && !panel.Teaching && manager.Listening)
            _ = SendEdgeCommand("mouseTrigger.triggerWindowStatus", new { show = false }, () => edgePanel == null);
    }

    private async Task<bool> SendEdgeCommand(string method, object parameters, Func<bool> current)
    {
        try
        {
            await manager.InvokeSessionAsync("padshare." + method, parameters, current);
            return true;
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or Thrift.TException
            or UnauthorizedAccessException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidDataException)
        {
            if (current()) Show($"屏幕边缘快捷连接失败。{error.Message}", InfoBarSeverity.Warning);
            return false;
        }
    }

    private void DrawEdge(EdgePanel panel)
    {
        panel.Items.Children.Clear();
        if (panel.Teaching)
            panel.Items.Children.Add(new TextBlock { Text = "将鼠标移到屏幕边缘，连接附近的平板。", Margin = new Thickness(14),
                TextWrapping = TextWrapping.Wrap });
        else if (panel.Selected != null || panel.Devices.Count == 0)
            panel.Items.Children.Add(new ProgressRing { IsActive = true, Width = 22, Height = 22 });
        else foreach (var device in panel.Devices.Values)
        {
            var label = device.Find("name", "deviceName", "modelName") ?? device.Id;
            var content = new StackPanel { Spacing = 4 };
            content.Children.Add(Art.Icon("tablet", 28));
            content.Children.Add(new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 64 });
            var button = new Button { Content = content, Padding = new Thickness(4, 8, 4, 8), HorizontalAlignment = HorizontalAlignment.Stretch };
            ToolTipService.SetToolTip(button, label);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, label);
            button.Click += (_, _) => ConfirmEdge(panel, device.Id);
            panel.Items.Children.Add(button);
        }
        panel.Place();
    }

    private async void ConfirmEdge(EdgePanel panel, string deviceId)
    {
        if (panel != edgePanel || panel.Selected != null || !panel.Devices.ContainsKey(deviceId)) return;
        panel.Selected = deviceId;
        DrawEdge(panel);
        if (!await SendEdgeCommand("mouseTrigger.confirmShare", new { deviceId }, () => edgePanel == panel)
            && edgePanel == panel) DismissEdge();
    }

    private async void ShowEdge(bool teaching, JsonElement data)
    {
        if (teaching && edgePanel is { Teaching: false }) return;
        DismissEdge(false);
        var panel = new EdgePanel(teaching, data.GetProperty("direction").GetInt32(), data.GetProperty("posX").GetInt32());
        if (!teaching && data.TryGetProperty("devices", out var devices))
            foreach (var device in devices.EnumerateArray().Select(item => new DeviceEntry(item)))
                panel.Devices[device.Id] = device;
        edgePanel = panel;
        var popup = panel.Popup;
        var presenter = (OverlappedPresenter)popup.AppWindow.Presenter;
        presenter.IsAlwaysOnTop = true;
        presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
        presenter.SetBorderAndTitleBar(false, false);
        popup.AppWindow.IsShownInSwitchers = false;
        try
        {
            var windowHandle = Win32Interop.GetWindowFromWindowId(popup.AppWindow.Id);
            ClipboardWindow.PreventActivation(windowHandle);
            ClipboardWindow.SetPopupStyle(windowHandle);
        }
        catch (Win32Exception error)
        {
            DismissEdge();
            Show(error.Message, InfoBarSeverity.Warning);
            return;
        }
        var body = new Grid { RequestedTheme = Root.RequestedTheme,
            Background = (Brush)Application.Current.Resources["LayerFillColorDefaultBrush"] };
        body.Children.Add(panel.Items);
        if (!teaching) body.PointerExited += (_, _) =>
        {
            if (edgePanel == panel && panel.Selected == null) DismissEdge();
        };
        popup.Content = body;
        DrawEdge(panel);
        popup.AppWindow.Show(false);
        if (teaching)
        {
            await Task.Delay(TimeSpan.FromSeconds(3));
            if (panel == edgePanel) DismissEdge();
        }
        else if (panel.Devices.Count == 1) ConfirmEdge(panel, panel.Devices.Keys.Single());
    }

    private async void ReceiveEdgeEvent(string action, JsonElement data)
    {
        var panel = edgePanel;
        switch (action)
        {
            case "promptWindowShow": ShowEdge(true, data); return;
            case "triggerWindowShow": ShowEdge(false, data); return;
            case "triggerWindowClose": DismissEdge(); return;
            case "connectResult":
                await SendEdgeCommand("mouseTrigger.padShareStatus", new { on = data.GetProperty("success").GetBoolean() },
                    () => panel == edgePanel);
                if (panel == edgePanel) DismissEdge();
                return;
        }
        if (panel == null || panel.Teaching) return;
        var source = new DeviceEntry(data.TryGetProperty("device", out var nested) ? nested : data);
        string? id = source.Find("deviceId", "devId", "idhash", "idHash", "id");
        if (action == "deviceAdd" && id != null)
        {
            panel.Devices[id] = source;
            if (panel.Selected == null) DrawEdge(panel);
        }
        else if (action == "deviceLost" && id != null && panel.Devices.Remove(id))
        {
            if (panel.Selected == id) DismissEdge();
            else if (panel.Selected == null) DrawEdge(panel);
        }
        else if (action == "confirmResult" && panel.Selected != null && !panel.Starting)
        {
            if (id != null && !string.Equals(id, panel.Selected, StringComparison.OrdinalIgnoreCase)) return;
            if (id == null || !data.GetProperty("canStart").GetBoolean())
            {
                DismissEdge();
                Show("暂时无法与平板建立直连，请检查两台设备的无线网络。", InfoBarSeverity.Warning);
                return;
            }
            panel.Starting = true;
            if (!await SendEdgeCommand("share.start", new { deviceId = id, canPreemptOther = false }, () => panel == edgePanel)
                && panel == edgePanel) DismissEdge();
        }
    }
}
