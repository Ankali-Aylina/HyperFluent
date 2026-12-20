using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace HyperFluent.Desktop;

public sealed partial class MainWindow
{
    private sealed class QuickSend(SendCreation creation, HashSet<int>? existing)
    {
        internal readonly SendCreation Creation = creation;
        internal readonly HashSet<int>? Existing = existing;
        internal readonly TextBlock Status = new() { Text = "正在创建传输任务…", TextWrapping = TextWrapping.Wrap };
        internal readonly ProgressBar Progress = new() { Maximum = 1, IsIndeterminate = true };
        internal readonly TextBlock Detail = new();
        internal readonly Button Action = new() { Content = "取消传输", IsEnabled = false, HorizontalAlignment = HorizontalAlignment.Stretch };
        internal int? TaskId;
        internal int? Nonce;
        internal bool Finished;

        internal void Finish(string status, bool success = false, bool retry = false)
        {
            Finished = true;
            Status.Text = status;
            Progress.IsIndeterminate = false;
            Progress.Visibility = success ? Visibility.Visible : Visibility.Collapsed;
            Progress.Value = success ? 1 : 0;
            Detail.Text = "";
            Action.Content = retry ? "重新选择设备" : "完成";
            Action.IsEnabled = true;
        }
    }

    private void BeginQuickSend(SendCreation creation, HashSet<int>? existing)
    {
        var send = quickSend = new QuickSend(creation, existing);
        quickWindow!.Title = "小米互传 · 发送文件";
        quickScroll.ChangeView(null, 0, null, true);
        AutomationProperties.SetName(send.Progress, $"发送至 {creation.Name} 的进度");
        send.Detail.Style = (Style)Root.Resources["Detail"];
        send.Action.Click += async (_, _) =>
        {
            if (quickSend != send) return;
            if (send.Finished)
            {
                if (send.Action.Content is "重新选择设备") ShowQuickWindow(creation.Selection);
                else quickWindow!.Close();
            }
            else if (send.TaskId is int task && taskDetails.TryGetValue((creation.Device, task), out var transfer))
                await Execute(() => CancelTransfer(transfer, $"发送至 {creation.Name}", quickScroll.XamlRoot));
        };
        var view = new HyperlinkButton { Content = "查看全部任务", HorizontalAlignment = HorizontalAlignment.Center };
        view.Click += (_, _) => OpenReceivedTasks();
        quickSendArea.Content = new StackPanel
        {
            Spacing = 10,
            Children = { new TextBlock { Text = $"发送至 {creation.Name}", FontSize = 17,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap },
                send.Status, send.Progress, send.Detail, send.Action, view }
        };
    }

    private void UpdateQuickSend(TransferId id, int? state, int? error, TransferProgress? progress)
    {
        if (quickSend is not { Finished: false } send || id.Device != send.Creation.Device || id.Direction == 1 ||
            id.Task != send.TaskId || id.Nonce != null && send.Nonce != null && id.Nonce != send.Nonce) return;
        send.Nonce ??= id.Nonce;
        if (state is >= 6 and <= 12)
        {
            send.Finish(TransferLabel(state.Value, error), success: state == 12, retry: state != 12);
            return;
        }
        if (state is int current) send.Status.Text = TransferLabel(current, error);
        if (progress is { } value)
        {
            send.Progress.IsIndeterminate = false;
            send.Progress.Value = value.Fraction;
            send.Detail.Text = FormatProgress(value);
        }
        send.Action.IsEnabled = taskDetails.TryGetValue(id.Key, out var transfer) && transfer.Id.Direction == 0 &&
            transfer.Id.Nonce == send.Nonce && transfer.Cancel.IsEnabled;
    }

    private async Task FollowOfficialSend(QuickSend send)
    {
        long deadline = Environment.TickCount64 + 15000;
        while (quickSend == send && !send.Finished)
        {
            await Task.Delay(1000);
            if (quickSend != send || send.Finished) return;
            if (Busy.IsActive) continue;
            await Execute(async () =>
            {
                await LoadTasks();
                if (send.Finished) return;
                if (send.TaskId == null && Environment.TickCount64 >= deadline ||
                    send.TaskId is int task && !taskDetails.ContainsKey((send.Creation.Device, task)))
                    send.Finish("未能确认发送状态，请查看全部任务，避免重复发送。");
            }, passive: true);
            if (quickNotice.IsOpen && quickNotice.Severity == InfoBarSeverity.Error)
                send.Finish("无法刷新发送状态，请查看全部任务。");
        }
    }
}
