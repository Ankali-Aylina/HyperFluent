using System.Text.Json;

namespace HyperFluent.Desktop;

public sealed partial class MainWindow
{
    private ToastCard? powerNotice;
    private long powerNoticeVersion;

    private void ReceivePowerNotice(string method, JsonElement data, long version)
    {
        bool Current() => !quitting && manager.Listening && Volatile.Read(ref powerNoticeVersion) == version;
        if (!Current()) return;
        if (method == "smartshare.lowPowerNotification.event.lyraChannelDisconnected")
        {
            DismissToast(powerNotice);
            powerNotice = null;
            return;
        }

        string device = new DeviceEntry(data).Find("deviceName") ?? "手机";
        bool enable = method == "smartshare.lowPowerNotification.event.arrived";
        string title = enable ? "手机电量低" : "手机已开启省电模式";
        string detail;
        if (enable)
        {
            int level = ReadNumber("level");
            int minutes = Math.Max(0, ReadNumber("time"));
            string remaining = minutes < 60 ? $"{minutes} 分钟" : $"{minutes / 60} 小时 {minutes % 60} 分钟";
            detail = $"当前“{device}”电量低于 {level}%，建议开启省电模式，开启后可继续使用 {remaining}。";
        }
        else detail = $"当前“{device}”已开启省电模式，充电至 50% 或充满时自动退出。";

        void ChangeMode()
        {
            if (!Current()) return;
            powerNotice!.Dismissed = null;
            DismissToast(powerNotice);
            powerNotice = null;
            Send("powerSavingMode", new { activate = enable });
        }

        powerNotice = ShowToast(powerNotice, enable ? "lowPowerNotification" : "powerSaver", title, detail, 15, null,
            (enable ? "立即开启" : "立即退出", ChangeMode));
        powerNotice.Dismissed = () =>
        {
            if (!Current()) return;
            powerNotice = null;
            Send("disconnectChannel", new { });
        };

        int ReadNumber(string field) => data.TryGetProperty(field, out var value)
            && int.TryParse(value.ToString(), out int number) ? number : 0;

        void Send(string command, object parameters) => RunNoticeAction("手机省电模式操作失败", Current,
            () => manager.InvokeSessionAsync("lowPowerNotification." + command, parameters, Current));
    }
}
