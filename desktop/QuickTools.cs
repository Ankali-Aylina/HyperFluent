using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Win32;
using System.Diagnostics;
using Windows.ApplicationModel.DataTransfer;

namespace HyperFluent.Desktop;

public sealed partial class MainWindow
{
    private sealed record QuickTool(string Key, string Label, string? Program = null);

    private static readonly QuickTool[] quickCatalog =
    [
        new("share", "小米互传"),
        new("smartDesktop", "妙享桌面"),
        new("padShare", "键鼠共享"),
        new("clipboardSync", "剪贴板"),
        new("padMirrorClone", "屏幕镜像"),
        new("padMirrorExtend", "屏幕扩展"),
        new("handoff", "应用接力"),
        new("connection", "设备互联"),
        new("netCollab", "热点共享"),
        new("cameraCooperation", "摄像协同"),
        new("calculator", "计算器", "calc.exe"),
        new("notepad", "记事本", "notepad.exe"),
        new("capture", "截图", "snippingtool.exe"),
        new("taskManager", "任务管理器", "taskmgr.exe")
    ];

    private async void RunQuickTool(QuickTool tool)
    {
        if (tool.Program != null)
        {
            var window = quickWindow;
            await Execute(() =>
            {
                string path = Path.Combine(Environment.SystemDirectory, tool.Program);
                if (tool.Key == "capture" && !File.Exists(path))
                    path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "Microsoft", "WindowsApps", tool.Program);
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
                return Task.CompletedTask;
            });
            if (window == quickWindow && !quickNotice.IsOpen) window?.Close();
        }
        else if (tool.Key == "clipboardSync")
        {
            OpenClipboard();
            if (clipboard != null) quickWindow?.Close();
        }
        else OpenQuickPage(tool.Key, fromTile: true);
    }

    private StackPanel QuickTools()
    {
        const int minimum = 8;
        var saved = Registry.GetValue(Preferences, "QuickTools", null) as string[];
        var catalog = quickCatalog.ToDictionary(tool => tool.Key);
        var selected = saved != null && saved.Length >= minimum && saved.All(catalog.ContainsKey) &&
            saved.Distinct().Count() == saved.Length
            ? saved.Select(key => catalog[key]).ToList() : quickCatalog.Take(minimum).ToList();
        var panel = new StackPanel { Spacing = 6 };
        var header = new Grid();
        var edit = QuickLink("编辑", "\uE70F", BeginEdit);
        edit.HorizontalAlignment = HorizontalAlignment.Right;
        header.Children.Add(new TextBlock { Text = "快捷功能", VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0), Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        header.Children.Add(edit);
        panel.Children.Add(header);
        panel.Children.Add(Tiles(selected, false));
        return panel;

        void BeginEdit()
        {
            quickHardware.Visibility = quickDevices.Visibility = Visibility.Collapsed;
            panel.Children.Clear();
            var actions = new Grid();
            var cancel = QuickLink("取消", "\uE711", () => OpenQuickPage("home"));
            cancel.HorizontalAlignment = HorizontalAlignment.Left;
            var save = QuickLink("完成", "\uE73E", async () =>
            {
                await Execute(() =>
                {
                    Registry.SetValue(Preferences, "QuickTools", selected.Select(tool => tool.Key).ToArray());
                    return Task.CompletedTask;
                });
                if (!quickNotice.IsOpen) OpenQuickPage("home");
            });
            save.HorizontalAlignment = HorizontalAlignment.Right;
            actions.Children.Add(cancel);
            actions.Children.Add(save);
            panel.Children.Add(actions);
            panel.Children.Add(new TextBlock { Text = "拖动排序，点击调整位置或移除。至少保留 8 项。",
                Style = (Style)Root.Resources["Detail"] });
            panel.Children.Add(Tiles(selected, true));
            if (selected.Count == quickCatalog.Length) return;
            panel.Children.Add(new TextBlock { Text = "点击添加", Style = (Style)Root.Resources["Section"] });
            panel.Children.Add(Tiles(quickCatalog.Except(selected), true));
        }

        void Move(QuickTool tool, int index)
        {
            selected.Remove(tool);
            selected.Insert(index, tool);
            BeginEdit();
        }

        Grid Tiles(IEnumerable<QuickTool> tools, bool editing)
        {
            var grid = new Grid { ColumnSpacing = 4, RowSpacing = 5 };
            for (int column = 0; column < 4; column++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            foreach (var tool in tools)
            {
                int index = selected.IndexOf(tool);
                var button = QuickLink(tool.Label, Art.Icon(tool.Key, 30), () =>
                {
                    if (!editing) RunQuickTool(tool);
                    else if (index < 0)
                    {
                        selected.Add(tool);
                        BeginEdit();
                    }
                }, true);
                var menu = new MenuFlyout();
                void ActionItem(string title, Action action)
                {
                    var item = new MenuFlyoutItem { Text = title };
                    item.Click += (_, _) => action();
                    menu.Items.Add(item);
                }
                if (!editing && tool.Program == null)
                {
                    ActionItem("设置", () =>
                    {
                        Reopen([], refreshHome: false);
                        if (tool.Key == "share")
                        {
                            OpenReceiverSettings();
                            return;
                        }
                        if (tool.Key == "handoff") OpenTool(ConnectionNav, PageSection.Handoff);
                        else if (tool.Key == "netCollab") OpenTool(ConnectionNav, PageSection.Hotspot);
                        else OpenTool(FeaturesNav.MenuItems.OfType<NavigationViewItem>()
                            .First(item => (string)item.Tag == tool.Key), PageSection.Settings);
                    });
                    button.ContextFlyout = menu;
                }
                if (editing && index >= 0)
                {
                    if (index > 0) ActionItem("前移", () => Move(tool, index - 1));
                    if (index < selected.Count - 1) ActionItem("后移", () => Move(tool, index + 1));
                    if (selected.Count > minimum) ActionItem("移除", () => { selected.Remove(tool); BeginEdit(); });
                    button.Flyout = menu;
                    button.CanDrag = button.AllowDrop = true;
                    button.DragStarting += (_, args) =>
                    {
                        args.Data.RequestedOperation = DataPackageOperation.Move;
                        args.Data.Properties["HyperFluent.QuickTool"] = tool.Key;
                    };
                    button.DragOver += (_, args) =>
                    {
                        if (args.DataView.Properties.ContainsKey("HyperFluent.QuickTool"))
                            args.AcceptedOperation = DataPackageOperation.Move;
                    };
                    button.Drop += (_, args) =>
                    {
                        if (args.DataView.Properties.TryGetValue("HyperFluent.QuickTool", out var value) &&
                            value is string key && selected.Find(item => item.Key == key) is { } source && source != tool)
                            Move(source, index);
                    };
                }
                int position = grid.Children.Count;
                if (position % 4 == 0) grid.RowDefinitions.Add(new RowDefinition());
                Grid.SetRow(button, position / 4);
                Grid.SetColumn(button, position % 4);
                grid.Children.Add(button);
            }
            return grid;
        }
    }
}
