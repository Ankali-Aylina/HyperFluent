using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace HyperFluent.Desktop;

public sealed partial class MainWindow
{
    private readonly record struct TransferId(string Device, int Task, int? Direction, int? Nonce)
    {
        internal (string Device, int Task) Key => (Device, Task);
    }

    private sealed record ActiveTransfer(TransferId Id, Button Cancel, Action<TransferProgress> Update);
    private Dictionary<(string Device, int Task), ActiveTransfer> taskDetails = [];
    private readonly Dictionary<(string Device, int Task), TransferId> removedTransfers = [];
    private readonly TransferFacts transferFacts = new();

    private async Task LoadTasks()
    {
        var result = await manager.InvokeAsync("midrop.task.status.get", new { });
        var statuses = result.GetProperty("statuses").EnumerateArray()
            .Where(item => !item.TryGetProperty("event", out var source) || source.GetString() != "taskArrived").ToArray();
        static (string Device, int Task) Key(JsonElement item) =>
            (uint.Parse(item.GetProperty("deviceId").ToString()).ToString(), item.GetProperty("taskId").GetInt32());
        Dictionary<(string Device, int Task), JsonElement> snapshots = [];
        if (statuses.Any(item => item.GetProperty("state").GetInt32() is >= 0 and <= 5 or 12))
        {
            var progress = await manager.InvokeAsync("midrop.task.progress.get", new { });
            snapshots = progress.GetProperty("progresses").EnumerateArray().ToDictionary(Key);
        }
        var previous = taskDetails;
        taskDetails = [];
        Tasks.Children.Clear();
        foreach (var removed in removedTransfers.Keys.Except(statuses.Select(Key)).ToArray()) removedTransfers.Remove(removed);
        foreach (var item in statuses)
        {
            var key = Key(item);
            int state = item.GetProperty("state").GetInt32();
            bool hasTask = item.TryGetProperty("task", out var task) && task.ValueKind == JsonValueKind.Object;
            int? direction = item.TryGetProperty("type", out var kind) ? kind.GetInt32() :
                hasTask && task.TryGetProperty("taskType", out var type) ? type.GetInt32() : null;
            var id = new TransferId(key.Device, key.Task, direction,
                hasTask && task.TryGetProperty("nounce", out var nonce) ? nonce.GetInt32() : null);
            if (quickSend is { Finished: false, Existing: { } existing, TaskId: null } send &&
                direction == 0 && key.Device == send.Creation.Device && !existing.Contains(key.Task) &&
                (!hasTask || send.Creation.MatchesSource(TransferUpdate.SingleSource(task))))
                send.TaskId = key.Task;
            if (direction == 0 && hasTask && TransferUpdate.SingleSource(task) is { } source &&
                (pendingTransfers.ContainsKey(source) || state is >= 0 and <= 5 && previous.GetValueOrDefault(key)?.Id != id))
                ObserveSend(key.Device, key.Task, source);
            if (state == 2)
            {
                if (!receipts.ContainsKey(key) && hasTask && direction == 1) requests.TryAdd(key, Incoming.Parse(task));
                if (requests.ContainsKey(key)) continue;
            }
            else requests.Remove(key);
            if (state is >= 6 and <= 12)
            {
                if (direction != 1) FinishStagedFile(key.Device, key.Task);
                if (removedTransfers.GetValueOrDefault(key) == id) continue;
            }
            removedTransfers.Remove(key);
            var snapshot = snapshots.TryGetValue(key, out var data) ? TransferProgress.Read(data) : null;
            AddTransferRow(id, state, item, hasTask ? task : null, snapshot);
        }
        DisplayRequests();
    }

    private static string TransferLabel(int state, int? error)
    {
        string[] labels = ["排队中", "正在创建热点", "等待接收", "正在连接", "正在接收", "正在发送",
            "传输失败", "连接超时", "已取消", "对方已取消接收", "传输中止", "对方已拒绝", "传输完成"];
        if (state == 6 && error is int code) return TransferFailure(code);
        return state is >= 0 and <= 12 ? labels[state] : $"未知状态 {state}";
    }

    private static string FormatProgress(TransferProgress progress) =>
        $"{progress.Fraction:P0}  ·  {SendSelection.Size(progress.Current)} / {SendSelection.Size(progress.Total)}";

    private void AddTransferRow(TransferId id, int state, JsonElement item, JsonElement? task, TransferProgress? snapshot)
    {
        int? error = state == 6 && item.TryGetProperty("error", out var code) ? code.GetInt32() : null;
        string status = TransferLabel(state, error);
        string device = $"设备 {id.Device}";
        var facts = transferFacts.Read(id.Key, id.Nonce, id.Direction, task, state, snapshot);
        string size = facts.Total is long total ? $"  ·  {SendSelection.Size(total)}" : "";
        string? files = facts.Name;
        string icon = id.Direction == 1 ? "incoming" : "share";
        if (task is { } info)
        {
            if (info.TryGetProperty("deviceName", out var name) && !string.IsNullOrWhiteSpace(name.GetString()))
                device = name.GetString()!;
            if (info.TryGetProperty("fileCount", out var count) && count.GetInt32() > 0)
            {
                files = $"{count.GetInt32()} 个文件";
                string? first = facts.Name;
                if (count.GetInt32() == 1 && !string.IsNullOrWhiteSpace(first)) files = first;
                if (id.Direction == 0) icon = FileArt.Send(first);
            }
            if (id.Direction == 1) icon = FileArt.Receive(info);
        }
        string direction = id.Direction switch { 0 => $"发送至 {device}", 1 => $"来自 {device}", _ => device };
        string title = files == null ? direction : $"{files}  ·  {direction}";
        bool active = state is >= 0 and <= 5;
        if (state is 6 or 7 or 10) icon = "warning";
        var button = new Button { Content = active ? "取消" : "移除" };
        var row = Row(title, $"{status}{size}  ·  任务 {id.Task}", button, out var detail, icon, 32);
        Tasks.Children.Add(row);
        if (active)
        {
            var bar = new ProgressBar { Maximum = 1, IsIndeterminate = true,
                Visibility = state is 4 or 5 ? Visibility.Visible : Visibility.Collapsed };
            AutomationProperties.SetName(bar, $"{title} · 传输进度");
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(bar, 1);
            Grid.SetColumn(bar, 1);
            row.Children.Add(bar);
            void Update(TransferProgress progress)
            {
                bar.Visibility = Visibility.Visible;
                bar.IsIndeterminate = false;
                bar.Value = progress.Fraction;
                detail.Text = $"{status}  ·  {FormatProgress(progress)}  ·  任务 {id.Task}";
            }
            if (snapshot is { } progress) Update(progress);
            var transfer = new ActiveTransfer(id, button, Update);
            taskDetails.Add(id.Key, transfer);
            button.IsEnabled = id.Task > 0 && receipts.GetValueOrDefault(id.Key) is not ({ Cancelling: true } or { AwaitingCreation: true } or { Finished: true });
            button.Click += async (_, _) => await Execute(() => CancelTransfer(transfer, title));
        }
        else if (state is >= 6 and <= 12)
        {
            ToolTipService.SetToolTip(button, "仅移除本次记录，不删除文件");
            button.Click += (_, _) =>
            {
                if (!Tasks.Children.Remove(row)) return;
                removedTransfers[id.Key] = id;
                transferFacts.Forget(id.Key);
                DisplayRequests();
            };
        }
        else button.Visibility = Visibility.Collapsed;
        UpdateQuickSend(id, state, error, snapshot);
    }

    private async Task CancelTransfer(ActiveTransfer transfer, string title, XamlRoot? owner = null)
    {
        var id = transfer.Id;
        if (!await Confirm("取消传输？", $"{title}\n将停止传输任务 {id.Task}。", "取消传输", owner ?? Root.XamlRoot)) return;
        if (taskDetails.GetValueOrDefault(id.Key) != transfer || !transfer.Cancel.IsEnabled) return;
        await LoadTasks();
        if (!transfer.Cancel.IsEnabled || !taskDetails.TryGetValue(id.Key, out var latest) || latest.Id != id || !latest.Cancel.IsEnabled)
        {
            Show("任务已结束或发生变化，未发送取消请求。", InfoBarSeverity.Informational);
            return;
        }
        if (receipts.TryGetValue(id.Key, out var receipt)) await CancelReceipt(receipt);
        else
        {
            var parameters = new { deviceId = id.Device, taskId = id.Task, allTask = false };
            if (manager.Listening)
                await manager.InvokeSessionAsync("midrop.cancelTask", parameters, () => taskDetails.GetValueOrDefault(id.Key) == latest);
            else await manager.InvokeAsync("midrop.cancelTask", parameters);
        }
        await LoadTasks();
    }
}
