using System.Text.Json;
using Microsoft.UI.Xaml.Controls;

namespace HyperFluent.Desktop;

public sealed partial class MainWindow
{
    private readonly Dictionary<string, ToastCard> desktopNotices = [];

    private void ClearDesktopNotices()
    {
        foreach (var toast in desktopNotices.Values.ToArray()) DismissToast(toast);
        desktopNotices.Clear();
    }

    private void DesktopEvent(string method, JsonElement data)
    {
        const string closed = "手机未开启妙享桌面";
        const string guide = "请前往手机的设置 > 设备互联，打开妙享桌面开关";
        const string busy = "设备正忙，请稍后再试";
        string key = method;
        string title = "妙享桌面";
        string detail;
        switch (method)
        {
            case "showRemoteSwitchOffWindow":
            case "showPhoneSettingClosedTip":
                title = closed;
                detail = guide;
                break;
            case "phoneAppUninstalled":
                detail = "应用已卸载";
                break;
            case "maxScreenWarning":
                detail = "窗口数量超过限制，请先关闭开启的窗口后再尝试打开新的应用";
                break;
            case "unSupportScreenShare":
                detail = "当前设备不支持";
                break;
            case "screenShareConflict":
                detail = busy;
                break;
            case "screenSharePermission":
                string? name = data.ValueKind == JsonValueKind.Object ? new DeviceEntry(data).Find("deviceName") : null;
                title = "请前往互联设备开启权限";
                string target = name == null ? "手机" : $"“{name}”";
                detail = $"请前往{target}的设置 > 隐私与安全 > 互联权限，授权屏幕权限后使用";
                break;
            case "showAPUsedWindow":
            case "showApUsedWindow":
                key = "showAPUsedWindow";
                detail = "设备热点已开启，请关闭热点重试";
                break;
            case "showRunPinAppTips":
                if (data.ValueKind != JsonValueKind.Object || !int.TryParse(new DeviceEntry(data).Find("type"), out int type)
                    || type is < 0 or > 3) return;
                key = $"showRunPinAppTips:{type}";
                (title, detail) = type switch
                {
                    0 => ("当前手机无法连接", "请保持手机和电脑的Wi-Fi、蓝牙打开并登录同一小米账号"),
                    1 => (title, busy),
                    2 => ("非同账号手机不支持添加到桌面", "请确保手机和电脑登录同一小米账号"),
                    _ => (title, "当前应用已添加")
                };
                break;
            default:
                return;
        }

        bool timed = method == "showPhoneSettingClosedTip";
        if (desktopNotices.TryGetValue(key, out var previous) && toasts.Remove(previous))
        {
            previous.Detail.Text = detail;
            ToolTipService.SetToolTip(previous.Detail, detail);
            if (timed) previous.Remaining = 10;
            toasts.Insert(0, previous);
            LayoutToasts();
            return;
        }
        var toast = timed || method == "screenSharePermission"
            ? ShowToast(null, "smartDesktop", title, detail, timed ? 10 : null, null)
            : ShowToast(null, "smartDesktop", title, detail, null, null, ("知道了", () => DismissToast(desktopNotices[key])));
        toast.PauseOnHover = false;
        toast.Dismissed = () => desktopNotices.Remove(key);
        desktopNotices[key] = toast;
    }
}
