using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json;

namespace HyperFluent.Desktop;

public sealed partial class MainWindow
{
    private sealed class SendCreation(string device, string name, SendSelection selection, string? staged, string? source)
    {
        internal string Device => device;
        internal string Name => name;
        internal SendSelection Selection => selection;
        internal string? Staged => staged;
        internal string? Source => source;
        internal bool MatchesSource(string? file) => (Staged == null || string.Equals(file, Staged, StringComparison.OrdinalIgnoreCase)) &&
            (Source == null || file == null || string.Equals(Path.IsPathFullyQualified(file) ? Source : Path.GetFileName(Source),
                file, StringComparison.OrdinalIgnoreCase));
    }

    private readonly record struct SendResult(int TaskId, int Result, int FileCount, string? Device)
    {
        internal static SendResult Read(JsonElement data)
        {
            int ReadNumber(string key, int missing = 0) => data.TryGetProperty(key, out var value)
                ? int.Parse(value.ToString()) : missing;
            return new(ReadNumber("taskId"), ReadNumber("result", -1), ReadNumber("fileCount"),
                data.TryGetProperty("deviceId", out var device) ? device.ToString() : null);
        }
    }

    private volatile SendCreation? creatingSend;
    private ToastCard? sendWarning;

    private void SendStatusClosed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        sender.ActionButton = null;
        DismissToast(sendWarning);
        sendWarning = null;
    }

    private async Task WaitForCreation(SendCreation creation)
    {
        if (quickSend?.Creation != creation)
        {
            SendStatus.Severity = InfoBarSeverity.Informational;
            SendStatus.Message = $"正在为{creation.Name}创建传输任务…";
            SendStatus.IsClosable = false;
            SendStatus.IsOpen = true;
        }
        await Task.Delay(TimeSpan.FromSeconds(15));
        if (creatingSend != creation) return;
        creatingSend = null;
        string message = $"尚未确认发往{creation.Name}的任务，请在传输任务中核对，避免重复发送。";
        if (quickSend?.Creation == creation) quickSend.Finish(message);
        else ReportCreation(message, InfoBarSeverity.Warning);
    }

    private void ReportCreation(string message, InfoBarSeverity severity)
    {
        SendStatus.Message = message;
        SendStatus.Severity = severity;
        SendStatus.IsClosable = true;
        SendStatus.IsOpen = true;
        if (!AppWindow.IsVisible || AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized }
            || Share.Visibility != Visibility.Visible)
            sendWarning = ShowToast(sendWarning, "warning", "小米互传", message, 8, () =>
            {
                ShowMainWindow(false, closeQuick: quickFiles == null);
                Nav.SelectedItem = ShareNav;
                Scroll.ChangeView(null, 0, null, true);
            });
        else SendStatus.StartBringIntoView();
    }

    private void ObserveSend(string device, int taskId, string? source)
    {
        if (source != null && pendingTransfers.TryGetValue(source, out var entry) && entry.Device == device)
            pendingTransfers[source] = (device, taskId);
        if (creatingSend is not { } creation || device != creation.Device || taskId <= 0) return;
        if (!creation.MatchesSource(source)) return;
        if (quickSend?.Creation == creation) quickSend.TaskId = taskId;
        creatingSend = null;
        SendStatus.IsOpen = false;
    }

    private void ReceiveSendResult(SendCreation creation, SendResult result)
    {
        if (result.Device != null && result.Device != creation.Device) return;
        if (result.TaskId > 0 && taskDetails.ContainsKey((creation.Device, result.TaskId)) && result.Result != 0) return;
        if (result.Result == 0 && result.TaskId <= 0) return;
        creatingSend = null;
        if (result.Result == 0)
        {
            if (quickSend?.Creation == creation) quickSend.TaskId = result.TaskId;
            if (creation.Staged != null && result.TaskId > 0)
                pendingTransfers[creation.Staged] = (creation.Device, result.TaskId);
            SendStatus.IsOpen = false;
            refreshTasks = true;
            if (!changes.IsEnabled) changes.Start();
            return;
        }

        if (creation.Staged != null) RemoveStagedFile(creation.Staged);
        string reason = result.Result is 301 or 302 ? TransferFailure(result.Result) : $"请重试  ·  错误 {result.Result}";
        string files = result.FileCount > 0 ? $"{result.FileCount} 个文件" : "文件";
        string message = $"{files}未能发送至{creation.Name}，{reason}";
        if (quickSend?.Creation == creation)
        {
            quickSend.Finish(message, retry: true);
            return;
        }
        var retry = new Button { Content = "重新选择设备" };
        retry.Click += (_, _) =>
        {
            if (quickFiles != null)
            {
                quickWindow!.Activate();
                return;
            }
            ShowQuickWindow(new SendSelection(creation.Selection.Paths, creation.Selection.Png));
        };
        SendStatus.ActionButton = retry;
        ReportCreation(message, InfoBarSeverity.Error);
    }
}
