using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HyperFluent.Desktop;

internal sealed record Incoming(string DeviceId, int TaskId, string Name, int Count, int Nounce, int Channel, string Files, string Icon, long? Total)
{
    internal static Incoming Parse(JsonElement task, string? sender = null)
    {
        string deviceId = task.GetProperty("deviceId").ToString();
        int taskId = task.GetProperty("taskId").GetInt32();
        int count = task.GetProperty("fileCount").GetInt32();
        if (string.IsNullOrWhiteSpace(deviceId) || taskId <= 0 || count <= 0)
            throw new InvalidDataException("收到无效的互传请求。");
        string name = task.TryGetProperty("deviceName", out var label) && !string.IsNullOrWhiteSpace(label.GetString())
            ? label.GetString()! : $"设备 {deviceId}";
        string files = task.TryGetProperty("files", out var list) && list.ValueKind == JsonValueKind.Array
            ? string.Join('\n', list.EnumerateArray().Select(file => file.GetProperty("fileName").GetString()))
            : "发送方未提供文件名。";
        return new Incoming(deviceId, taskId, sender ?? name, count, task.GetProperty("nounce").GetInt32(),
            task.GetProperty("channel").GetInt32(), files, FileArt.Receive(task), TransferFacts.Size(task));
    }

    internal object Accept() => new { deviceId = DeviceId, taskId = TaskId, fileCount = Count, nounce = Nounce, channel = Channel };
    internal object Reject() => new { deviceId = DeviceId, taskId = TaskId };
}

public sealed partial class MainWindow
{
    private readonly Dictionary<(string Device, int Task), Incoming> requests = [];

    private static string ReceiveSize(long? total) => total is long bytes ? $" · {SendSelection.Size(bytes)}" : "";

    private void UpdateTaskCount()
    {
        HomeTasks.Text = $"待接收 {requests.Count}  ·  进行中 {taskDetails.Count}";
        RefreshQuickTiles();
    }

    private void DisplayRequests()
    {
        UpdateTaskCount();
        TaskHeading.Text = Tasks.Children.Count == 0 ? "暂无传输任务" : "传输任务";
        TaskHeading.Visibility = Tasks.Children.Count == 0 && requests.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        Requests.Children.Clear();
        foreach (var (key, request) in requests)
        {
            string size = ReceiveSize(request.Total);
            string files = request.Count == 1 ? request.Files : $"{request.Count} 个文件";
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            foreach (bool accept in new[] { true, false })
            {
                string label = accept ? "接收" : "拒绝";
                var button = new Button { Content = label };
                button.Click += async (_, _) => await Execute(async () =>
                {
                    if (!await Confirm($"{label}来自 {request.Name} 的 {request.Count} 项文件{size}？", request.Files, label))
                        return;
                    await AnswerRequest(request, accept);
                    await LoadTasks();
                });
                actions.Children.Add(button);
            }
            Requests.Children.Add(Row(request.Name, $"等待接收 · {files}{size}", actions, out _, request.Icon, 32));
        }
    }
}
