using Microsoft.UI.Xaml.Controls;

namespace HyperFluent.Desktop;

public sealed partial class MainWindow
{
    private enum RingState { Starting, Active, Stopping, Unconfirmed }

    private readonly Dictionary<string, (RingState State, Task? Deadline)> rings = new(StringComparer.OrdinalIgnoreCase);

    private string RingDetail(string id) => !rings.TryGetValue(id, out var ring) ? "" : ring.State switch
    {
        RingState.Starting => "  ·  正在请求响铃…",
        RingState.Active => "  ·  正在响铃",
        RingState.Stopping => "  ·  正在停止响铃…",
        _ => "  ·  响铃状态未确认"
    };

    private async Task RequestRing(string id, string command, object parameters)
    {
        bool stop = command == "deviceRing.stopRingingDevice";
        if (!manager.Listening)
        {
            await manager.InvokeAsync(command, parameters);
            if (stop) rings.Remove(id);
            else rings[id] = (RingState.Unconfirmed, null);
            if (lastDevices.HasValue) DisplayDevices(lastDevices.Value, lastCached);
            Show("已提交请求，请在设备上确认响铃状态。");
            return;
        }
        var deadline = BeginRing(id, stop ? RingState.Stopping : RingState.Starting);
        if (lastDevices.HasValue) DisplayDevices(lastDevices.Value, lastCached);
        try
        {
            await manager.InvokeAsync(command, parameters);
        }
        catch
        {
            if (rings.TryGetValue(id, out var current) && current.Deadline == deadline)
            {
                if (stop) rings[id] = (RingState.Unconfirmed, null);
                else rings.Remove(id);
                if (lastDevices.HasValue) DisplayDevices(lastDevices.Value, lastCached);
            }
            throw;
        }
    }

    private Task BeginRing(string id, RingState state)
    {
        if (rings.TryGetValue(id, out var current) && current.Deadline != null &&
            (current.State == state || current.State == RingState.Stopping))
            return current.Deadline;
        var deadline = Task.Delay(TimeSpan.FromSeconds(15));
        rings[id] = (state, deadline);
        _ = WatchRing(id, deadline);
        return deadline;
    }

    private async Task WatchRing(string id, Task deadline)
    {
        await deadline;
        if (!rings.TryGetValue(id, out var current) || current.Deadline != deadline) return;
        RingFailed(id, null, timeout: true);
        if (lastDevices.HasValue) DisplayDevices(lastDevices.Value, lastCached);
    }

    private void RingFailed(string id, string? error, bool timeout = false)
    {
        bool stopping = rings.TryGetValue(id, out var current) && current.State == RingState.Stopping;
        if (stopping) rings[id] = (RingState.Unconfirmed, null);
        else rings.Remove(id);
        string action = stopping ? "停止响铃" : "响铃查找";
        string reason = timeout ? "15 秒内未收到设备确认" : error == null ? "操作失败" : $"操作失败（{error}）";
        Show($"{action} · {reason}，请检查设备连接后重试。", InfoBarSeverity.Warning);
    }
}
