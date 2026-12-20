using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace HyperFluent.Desktop;

public sealed partial class MainWindow
{
    private ContentDialog? castPicker;
    private string? castPickerDevice;
    private TelevisionVerification? verification;

    private sealed record CastWindow(ulong Handle, uint ProcessId, string Title)
    {
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(nint window);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

        internal static IEnumerable<CastWindow> Read(JsonElement windows)
        {
            foreach (var window in windows.EnumerateArray())
            {
                var title = window.GetProperty("windowTitle").GetString();
                if (string.IsNullOrWhiteSpace(title) || title is "XiaomiPcManagerBaseWindow" or "PcClipboardMainWindow"
                    or "DragWindow" or "XiaomiPcControlCenterWindow") continue;
                if (!ulong.TryParse(window.GetProperty("hwnd").ToString(), out ulong handle) || handle == 0 ||
                    !IsWindowVisible((nint)handle) || GetWindowThreadProcessId((nint)handle, out uint process) == 0 ||
                    process == Environment.ProcessId) continue;
                yield return new CastWindow(handle, process, title);
            }
        }

        internal object Parameters(DeviceEntry device)
        {
            if (!IsWindowVisible((nint)Handle) || GetWindowThreadProcessId((nint)Handle, out uint current) == 0 ||
                current != ProcessId) throw new InvalidOperationException("所选窗口已关闭或不可用，请重新选择。");
            return device.TelevisionConnected ? new { mode = 2, selectWindow = Handle }
                : new { idhash = device.Id, mode = 2, selectWindow = Handle };
        }
    }

    private async Task<CastWindow?> SelectCastWindow(string id, string name, XamlRoot owner)
    {
        bool notify = manager.Listening;
        if (notify) await manager.InvokeAsync("miracast.windowVisibilityChange", new { visible = true, idhash = id });
        castPickerDevice = id;
        try
        {
            return await ShowCastPicker(name, owner);
        }
        finally
        {
            castPicker = null;
            castPickerDevice = null;
            if (notify && manager.Listening)
                await manager.InvokeAsync("miracast.windowVisibilityChange", new { visible = false, idhash = id });
        }
    }

    private async Task<CastWindow?> ShowCastPicker(string name, XamlRoot owner)
    {
        var list = new ListView { MaxHeight = 360 };
        var empty = new TextBlock { Text = "暂无可投屏的窗口，请打开应用后刷新。" };
        var dialog = new ContentDialog
        {
            XamlRoot = owner, RequestedTheme = Root.RequestedTheme, Title = $"选择要投到「{name}」的窗口",
            Content = new StackPanel { Children = { empty, list } },
            PrimaryButtonText = "开始投屏", SecondaryButtonText = "刷新", CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close, IsPrimaryButtonEnabled = false
        };
        list.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = list.SelectedItem != null;
        castPicker = dialog;
        while (castPicker == dialog)
        {
            var result = await manager.InvokeAsync("miracast.getWindowList", new { });
            if (castPicker != dialog) return null;
            var windows = CastWindow.Read(result.GetProperty("windows")).ToList();
            empty.Visibility = windows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            list.ItemsSource = windows.Select(window => window.Title).ToArray();
            list.SelectedIndex = -1;
            var choice = await dialog.ShowAsync();
            if (choice == ContentDialogResult.Primary && castPicker == dialog) return windows[list.SelectedIndex];
            if (choice != ContentDialogResult.Secondary) break;
        }
        return null;
    }

    private void UpdateTelevisionRequest(List<DeviceEntry> devices)
    {
        var request = pendingActions.FirstOrDefault(item => item.Value.Command.StartsWith("miracast.", StringComparison.Ordinal));
        if (request.Key == null) return;
        var target = devices.FirstOrDefault(item => !item.Offline && item.Id == request.Key && item.Find("deviceType") == "4");
        if (target == null)
        {
            pendingActions.Remove(request.Key);
            EndVerification();
            Show("电视已离线，请检查设备连接。", InfoBarSeverity.Warning);
        }
        else if (request.Value.Command == "miracast.stop" ? !target.TelevisionConnected : request.Value.CastMode == target.TelevisionMode)
        {
            pendingActions.Remove(request.Key);
            EndVerification();
        }
    }

    private static bool CanCastTo(DeviceEntry target, JsonElement devices)
    {
        var televisions = devices.EnumerateArray().Select(item => new DeviceEntry(item))
            .Where(item => item.Find("deviceType") == "4").ToList();
        return televisions.Any(item => item.Id == target.Id &&
                item.TelevisionConnected == target.TelevisionConnected && item.TelevisionMode == target.TelevisionMode)
            && !televisions.Any(item => item.Id != target.Id && item.TelevisionConnected);
    }

    private async Task CheckTelevision(DeviceEntry target)
    {
        var snapshot = await manager.InvokeAsync("deviceCenter.getDeviceList", new { });
        var devices = snapshot.GetProperty("devices");
        bool cached = snapshot.GetProperty("devicesAreCached").GetBoolean();
        if (cached || !CanCastTo(target, devices))
        {
            DisplayDevices(devices, cached);
            throw new InvalidOperationException("未能确认当前电视连接。请检查设备列表和正在使用的投屏。");
        }
        if (pendingActions.Values.Any(action => action.Command.StartsWith("miracast.", StringComparison.Ordinal)))
            throw new InvalidOperationException("正在等待电视响应，请稍后再试。");
    }

    private void ReceiveTelevisionEvent(string method, JsonElement data)
    {
        if (data.TryGetProperty("subscribed", out var subscribed) && subscribed.ValueKind == JsonValueKind.True) return;
        const string prefix = "smartshare.miracast.event.";
        string action = method[prefix.Length..];
        if (action == "hideSelectWindow")
        {
            var id = new DeviceEntry(data).Find("idhash", "deviceId");
            if (id == null || id == castPickerDevice)
            {
                castPicker?.Hide();
                castPicker = null;
            }
            return;
        }
        if (action is not ("deviceConnected" or "deviceDisconnected" or "switchModeResult" or "firstPictureEvent" or "failed"
            or "verify" or "verifyResult"))
            return;
        if (action is "failed" or "verify" or "verifyResult" or "deviceDisconnected")
        {
            var callback = new DeviceEntry(data);
            string? source = callback.Find("idhash", "idHash", "deviceId");
            if (source == null && data.TryGetProperty("device", out var nested) && nested.ValueKind == JsonValueKind.Object)
                source = new DeviceEntry(nested).Find("idhash", "idHash", "deviceId");
            var request = pendingActions.FirstOrDefault(item => item.Value.Command is "miracast.start" or "miracast.switchMode");
            if (action == "deviceDisconnected" && verification == null)
            {
                RequestDeviceCatalog();
                return;
            }
            if (request.Key == null) return;
            var target = lastDevices?.EnumerateArray().Select(item => new DeviceEntry(item))
                .FirstOrDefault(item => item.Id == request.Key);
            if (target == null || source != null && !target.Aliases.Contains(source, StringComparer.OrdinalIgnoreCase)) return;
            if (action == "verify")
            {
                if (verification == null) BeginVerification(target);
                return;
            }
            if (action == "verifyResult")
            {
                if (verification == null) return;
                if (callback.Find("result") == "1")
                {
                    verification.WrongCode();
                    return;
                }
                EndVerification();
                if (callback.Find("result") == "0")
                {
                    _ = WatchDeviceAction(request.Key, request.Value.Label, request.Value.Command, request.Value.CastMode);
                    return;
                }
            }
            EndVerification();
            pendingActions.Remove(request.Key);
            string reason = action switch
            {
                "deviceDisconnected" => "电视已断开连接",
                "verifyResult" => callback.Find("result") == "2" ? "验证已超时" : "电视验证失败",
                _ when callback.Find("reason") == "4" => "设备正忙",
                _ when callback.Find("reason") == "6" => "请在设备管理器中检查相关驱动",
                _ when callback.Find("reason") == "7" => "请先断开其他显示设备后重试",
                _ => "连接失败，请重试"
            };
            Show($"电视投屏 · {reason}", InfoBarSeverity.Warning);
            if (lastDevices.HasValue) DisplayDevices(lastDevices.Value, lastCached);
        }
        RequestDeviceCatalog();
    }
}
