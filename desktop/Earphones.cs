using Microsoft.UI.Xaml.Controls;
using System.Text.Json;

namespace HyperFluent.Desktop;

public sealed partial class MainWindow
{
    private enum EarphoneState { Disconnected, HoldCase, Connecting, CloudConnecting, Connected, Failed }

    private sealed class Earphone(int localId)
    {
        internal readonly int Id = localId;
        internal string Name = "小米耳机";
        internal EarphoneState State;
        internal bool SameAccount;
        internal bool Busy;
        internal int Revision;
        internal int Mode;
        internal int ModeVersion;
        internal bool? AutoConnect;
        internal string Left = "--", Right = "--", Case = "--";
        internal string Battery => $"左 {Left}   右 {Right}   盒 {Case}";
        internal bool Connected => State == EarphoneState.Connected;
        internal bool Connecting => State is EarphoneState.HoldCase or EarphoneState.Connecting or EarphoneState.CloudConnecting;
        internal string Status => State switch
        {
            EarphoneState.Connected => "已连接",
            EarphoneState.Connecting => "连接中…",
            EarphoneState.CloudConnecting => "小米云连接中",
            EarphoneState.HoldCase => "请按下充电盒按钮",
            EarphoneState.Failed => "连接失败",
            _ => "未连接"
        };
    }

    private readonly Dictionary<int, Earphone> earphones = [];
    private Earphone? popupEarphone;
    private ToastCard? earphoneNotice;
    private Earphone? selectedEarphone;
    private bool EarphoneBusy => earphones.Values.Any(item => item.Busy) || popupEarphone is { Connecting: true };
    private bool HasEarphone(Earphone device) => manager.Listening && !quitting && earphones.GetValueOrDefault(device.Id) == device;

    private void ClearEarphones()
    {
        DismissToast(earphoneNotice);
        earphones.Clear();
        if (selectedEarphone != null && !quitting) RenderEarphoneSettings();
    }

    private Earphone GetEarphone(int localId)
    {
        if (!earphones.TryGetValue(localId, out var device)) earphones.Add(localId, device = new Earphone(localId));
        return device;
    }

    private void ReadEarphoneSnapshot(JsonElement item)
    {
        var source = new DeviceEntry(item);
        if (source.EarphoneId is not int localId) return;
        var device = GetEarphone(localId);
        device.Name = source.Find("name", "deviceName", "modelName") ?? device.Name;
        static string Battery(string? value) => int.TryParse(value, out int amount) && amount is > 0 and <= 100 ? $"{amount}%" : "--";
        if (item.TryGetProperty("leftBattery", out _)) device.Left = Battery(source.Find("leftBattery"));
        if (item.TryGetProperty("rightBattery", out _)) device.Right = Battery(source.Find("rightBattery"));
        if (item.TryGetProperty("boxBattery", out _)) device.Case = Battery(source.Find("boxBattery"));
        if (int.TryParse(source.Find("mod", "mode"), out int mode) && mode is >= 0 and <= 2)
        {
            device.Mode = mode;
            device.ModeVersion++;
        }
        if (item.TryGetProperty("connectStatus", out _) || item.TryGetProperty("connectedDevice", out _))
        {
            var state = source.Find("connectStatus") switch
            {
                "1" => EarphoneState.HoldCase,
                "2" or "3" => EarphoneState.Connected,
                _ => EventFlag(item, "connectedDevice") ? EarphoneState.Connected : EarphoneState.Disconnected
            };
            if (state != device.State) ChangeEarphoneState(device, state);
        }
        UpdateEarphoneViews(device);
    }

    private static void ChangeEarphoneState(Earphone device, EarphoneState state)
    {
        device.Revision++;
        device.State = state;
        device.Busy = false;
        if (!device.Connected) device.AutoConnect = null;
    }

    private void ReceiveEarphone(string operation, JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object) return;
        if (operation == "deviceAdded")
        {
            if (data.TryGetProperty("device", out var added) && added.ValueKind == JsonValueKind.Object) ReadEarphoneSnapshot(added);
            RequestDeviceCatalog();
            return;
        }
        var source = new DeviceEntry(data);
        string idField = operation.StartsWith("popup.", StringComparison.Ordinal) || operation.StartsWith("info.", StringComparison.Ordinal) ? "id" : "localId";
        if (!int.TryParse(source.Find(idField), out int id) || id <= 0) return;
        if (operation == "deviceRemove")
        {
            if (earphones.Remove(id, out var removed))
            {
                if (removed == popupEarphone) DismissToast(earphoneNotice);
                if (removed == selectedEarphone) RenderEarphoneSettings();
            }
            RequestDeviceCatalog();
            return;
        }
        if (operation == "popup.received") popupEarphone = GetEarphone(id);
        if (!earphones.TryGetValue(id, out var device)) return;
        if (operation.StartsWith("popup.", StringComparison.Ordinal) && popupEarphone != device) return;
        switch (operation)
        {
            case "popup.received":
                device.Name = source.Find("name") ?? device.Name;
                device.SameAccount = EventFlag(data, "sameAccountDevice");
                goto case "popup.connectState";
            case "popup.connectState":
                ChangeEarphoneState(device, source.Find("connectState")?.ToLowerInvariant() switch
                {
                    "connected" => EarphoneState.Connected,
                    "connecting" => EarphoneState.Connecting,
                    "cloudconnecting" => EarphoneState.CloudConnecting,
                    "requestconnect" => EarphoneState.HoldCase,
                    "failed" => EarphoneState.Failed,
                    _ => EarphoneState.Disconnected
                });
                break;
            case "connectState":
                if (!int.TryParse(source.Find("state"), out int state) || state is < 0 or > 5) return;
                ChangeEarphoneState(device, state switch
                {
                    1 => EarphoneState.HoldCase, 2 => EarphoneState.Connecting,
                    3 => EarphoneState.Connected, 4 => EarphoneState.Failed,
                    _ => EarphoneState.Disconnected
                });
                break;
            case "popup.close":
                DismissToast(earphoneNotice);
                return;
            case "popup.earphoneName":
            case "earphoneName":
                device.Name = source.Find("name") ?? device.Name;
                break;
            case "popup.sameAccountDevice":
            case "sameAccountDevice":
                device.SameAccount = EventFlag(data, operation == "sameAccountDevice" ? "isSameAccount" : "sameAccountDevice");
                break;
            case "info.mode":
                if (!int.TryParse(source.Find("mode"), out int mode) || mode is < 0 or > 2) return;
                device.Mode = mode;
                device.ModeVersion++;
                break;
            case "info.wearError":
                if (selectedEarphone == device && source.Find("errorCode") is "pods_not_wearing" or "pods_not_single_wearing")
                    Show("请双耳佩戴耳机后使用。", InfoBarSeverity.Warning);
                return;
            default:
                return;
        }
        UpdateEarphoneViews(device, operation == "popup.received");
        if (lastDevices is { } devices) DisplayDevices(devices, lastCached);
    }

    private void UpdateEarphoneViews(Earphone device, bool resetTimer = false)
    {
        if (selectedEarphone == device) RenderEarphoneSettings();
        if (popupEarphone != device) return;
        string label = device.Status + (device.SameAccount ? "  ·  同账号设备" : "");
        if (device.Connected && device.Battery.Contains('%')) label += "\n" + device.Battery;
        (string Label, Action Invoke)[] buttons = device.State switch
        {
            EarphoneState.Connected => [("设置", () => OpenEarphoneSettings(device)),
                ("断开连接", () => EarphoneAction(device, "disconnect", true))],
            EarphoneState.Failed => [("重试", () => ConnectEarphone(device, true))],
            EarphoneState.Disconnected => [("连接", () => ConnectEarphone(device, true)),
                ("取消配对", () => EarphoneAction(device, "unpair", true))],
            _ => []
        };
        int remaining = resetTimer ? 30 : earphoneNotice!.Remaining;
        earphoneNotice = ShowToast(earphoneNotice, "headphones", device.Name, label, remaining, null, buttons);
        earphoneNotice.Enabled = !device.Busy;
        earphoneNotice.Dismissed = () =>
        {
            earphoneNotice = null;
            popupEarphone = null;
        };
    }

    private void ConnectEarphone(Earphone device, bool fromPopup = false)
    {
        if (device.State is EarphoneState.Disconnected or EarphoneState.Failed)
            EarphoneAction(device, device.State == EarphoneState.Failed ? "retry" : "connect", fromPopup);
    }

    private void EarphoneAction(Earphone device, string command, bool fromPopup)
    {
        int revision = device.Revision;
        bool Active() => HasEarphone(device) && revision == device.Revision;
        bool Current() => Active() && (!fromPopup || popupEarphone == device);
        if (!Current() || device.Busy) return;
        device.Busy = true;
        RunNoticeAction("耳机操作失败", Current, async () =>
        {
            bool connecting = command is "connect" or "retry";
            try
            {
                if (command == "unpair")
                {
                    if (quickWindow == null) ShowMainWindow(false, false);
                    if (!await Confirm("取消配对", $"要取消与「{device.Name}」的配对吗？", "取消配对") || !Current()) return;
                }
                if (connecting) device.State = EarphoneState.Connecting;
                UpdateEarphoneViews(device);
                await manager.InvokeSessionAsync("earphone.devices." + command, new { localId = device.Id }, Current);
                if (!Active()) return;
                if (command == "disconnect") device.State = EarphoneState.Disconnected;
                if (command == "unpair")
                {
                    if (popupEarphone == device) DismissToast(earphoneNotice);
                    earphones.Remove(device.Id);
                    RequestDeviceCatalog();
                }
            }
            catch (Exception error) when (IsOperationError(error))
            {
                if (connecting && Active()) device.State = EarphoneState.Failed;
                throw;
            }
            finally
            {
                if (Active())
                {
                    device.Busy = false;
                    UpdateEarphoneViews(device);
                    if (lastDevices is { } devices) DisplayDevices(devices, lastCached);
                }
            }
        });
    }
}
