using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HyperFluent.Desktop;

public sealed partial class MainWindow
{
    private sealed record FeedbackTag(int Id, string Name, bool EnableLog);
    private sealed record FeedbackGroup(int Id, int Module, string Name, FeedbackTag[] Tags);
    private FeedbackGroup[] feedbackGroups = [];

    private async void ExpandFeedback(Expander sender, ExpanderExpandingEventArgs args)
    {
        FeedbackDate.MaxDate = DateTimeOffset.Now;
        if (feedbackGroups.Length == 0) await Execute(LoadFeedbackCategories);
        if (sender.IsExpanded && ToolPage.Visibility == Visibility.Visible) RevealSection(sender);
    }

    private async Task LoadFeedbackCategories()
    {
        var data = await manager.BusinessAsync("get_feedback_type_list", new { });
        feedbackGroups = data.EnumerateArray().GroupBy(item => item.GetProperty("wideTagId").GetInt32())
            .OrderBy(group => group.Key).Select(group =>
            {
                var first = group.First();
                var tags = group.OrderBy(item => item.GetProperty("sort").GetInt32())
                    .DistinctBy(item => item.GetProperty("tagId").GetInt32())
                    .Select(item => new FeedbackTag(item.GetProperty("tagId").GetInt32(),
                        item.GetProperty("tagContent").GetString()!, item.GetProperty("enableLog").GetBoolean())).ToArray();
                return new FeedbackGroup(group.Key, first.GetProperty("moduleId").GetInt32(),
                    first.GetProperty("wideTagContent").GetString()!, tags);
            }).ToArray();
        if (feedbackGroups.Length == 0) throw new InvalidDataException("未获取到问题类型，请重新展开意见反馈。");
        FeedbackCategory.ItemsSource = feedbackGroups.Select(group => group.Name).ToArray();
    }

    private void SetFeedbackType(bool issue)
    {
        FeedbackOccurrence.Visibility = FeedbackLog.Visibility = issue ? Visibility.Visible : Visibility.Collapsed;
        FeedbackText.PlaceholderText = issue ? "请详细描述遇到的问题" : "请详细描述您的想法和建议";
        UpdateFeedbackLog();
    }

    private void SelectFeedbackCategory()
    {
        FeedbackDetail.SelectedIndex = -1;
        FeedbackDetail.Visibility = Visibility.Visible;
        FeedbackDetail.ItemsSource = null;
        UpdateFeedbackLog();
        if (FeedbackCategory.SelectedIndex < 0) return;
        var group = feedbackGroups[FeedbackCategory.SelectedIndex];
        FeedbackDetail.ItemsSource = group.Tags.Select(tag => tag.Name).ToArray();
        int automatic = group.Name switch { "其他问题" => 24252, "使用卡顿" => 27214, _ => -1 };
        if (automatic < 0) return;
        int index = Array.FindIndex(group.Tags, tag => tag.Id == automatic);
        if (index >= 0)
        {
            FeedbackDetail.SelectedIndex = index;
            FeedbackDetail.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateFeedbackLog()
    {
        FeedbackLog.IsChecked = false;
        FeedbackLog.IsEnabled = FeedbackIssue.IsChecked == true && FeedbackCategory.SelectedIndex >= 0 &&
            FeedbackDetail.SelectedIndex >= 0 && feedbackGroups[FeedbackCategory.SelectedIndex].Tags[FeedbackDetail.SelectedIndex].EnableLog;
    }

    private async Task<XiaomiProfile?> FeedbackAccount()
    {
        await RefreshProfile();
        if (profile?.LoggedIn != true) await LoginAccount();
        if (profile?.LoggedIn != true) return null;
        if (profile.Id == null) throw new InvalidOperationException("无法确认小米账号，请刷新账号状态。");
        return profile;
    }

    private async Task CheckFeedbackAccount(XiaomiProfile account)
    {
        await RefreshProfile();
        if (profile?.Id != account.Id) throw new InvalidOperationException("小米账号已变化，请核对账号后重试。");
    }

    private async void SubmitFeedback(object sender, RoutedEventArgs args) => await Execute(SendFeedback);

    private async Task SendFeedback()
    {
        bool issue = FeedbackIssue.IsChecked == true;
        if (string.IsNullOrWhiteSpace(FeedbackText.Text)) throw new InvalidOperationException("请填写详细描述。");
        if (issue && (!FeedbackDate.Date.HasValue || !FeedbackTime.SelectedTime.HasValue))
            throw new InvalidOperationException("请选择问题发生的日期和时间。");
        if (FeedbackCategory.SelectedIndex < 0) throw new InvalidOperationException("请选择问题类型。");
        if (FeedbackDetail.SelectedIndex < 0) throw new InvalidOperationException("请选择具体类型。");
        var group = feedbackGroups[FeedbackCategory.SelectedIndex];
        var tag = group.Tags[FeedbackDetail.SelectedIndex];
        var feedback = new Dictionary<string, object>
        {
            ["problemClass"] = issue ? "1" : "2", ["content"] = FeedbackText.Text,
            ["problemType"] = group.Module, ["wideTagId"] = group.Id, ["tagId"] = tag.Id,
            ["contactInfo"] = FeedbackContact.Text, ["images"] = "[]"
        };
        bool logs = issue && tag.EnableLog && FeedbackLog.IsChecked == true;
        if (issue)
        {
            var occurred = FeedbackDate.Date!.Value.Date + FeedbackTime.SelectedTime!.Value;
            feedback["occurrenceTime"] = occurred.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            feedback["isUpLoadProblemLog"] = logs;
        }

        var account = await FeedbackAccount();
        if (account == null) return;
        string details = $"{account.Name ?? "小米账号"}  ·  {group.Name} / {tag.Name}\n\n小米将收到反馈内容、设备及软件信息";
        if (FeedbackContact.Text.Length != 0) details += "和填写的联系方式";
        details += logs ? "，并上传所选问题的诊断日志。" : "。不上传问题日志。";
        if (!await Confirm("提交反馈给小米", details, "提交", Root.XamlRoot)) return;
        await CheckFeedbackAccount(account);
        try { await manager.BusinessReplyAsync("add_feedback", feedback); }
        catch (OperationCanceledException)
        {
            Show("提交结果尚未确认，请先查看「我的反馈」，避免重复提交。", InfoBarSeverity.Warning);
            return;
        }
        FeedbackText.Text = FeedbackContact.Text = "";
        FeedbackCategory.SelectedIndex = -1;
        FeedbackDate.Date = null;
        FeedbackTime.SelectedTime = null;
        FeedbackIssue.IsChecked = true;
        Show("已提交给小米，可在「我的反馈」中查看。", InfoBarSeverity.Success);
    }

    private async void ViewFeedbackHistory(object sender, RoutedEventArgs args) => await Execute(ShowFeedbackHistory);

    private async Task ShowFeedbackHistory()
    {
        var account = await FeedbackAccount();
        if (account == null) return;
        var history = await manager.BusinessAsync("get_feedback_history_list", new { });
        if (history.GetProperty("status").GetInt32() != 1)
            throw new InvalidOperationException("无法读取反馈记录，请稍后重试。");
        await CheckFeedbackAccount(account);
        var rows = new StackPanel { Spacing = 12 };
        foreach (var item in history.GetProperty("data").EnumerateArray())
        {
            string time = item.GetProperty("inputTime").GetProperty("time").ToString();
            rows.Children.Add(new TextBlock { Text = $"反馈编号 {item.GetProperty("id")}  ·  {time}",
                Style = (Style)Root.Resources["Detail"], IsTextSelectionEnabled = true });
            rows.Children.Add(new TextBlock { Text = item.GetProperty("content").GetString(), TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true });
        }
        if (rows.Children.Count == 0) rows.Children.Add(new TextBlock { Text = "暂无反馈记录" });
        await new ContentDialog { XamlRoot = Root.XamlRoot, RequestedTheme = Root.RequestedTheme,
            Title = "我的反馈", Content = rows, CloseButtonText = "关闭" }.ShowAsync();
    }
}
