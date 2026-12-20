using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace HyperFluent.Desktop;

public sealed partial class MainWindow
{
    private static readonly (string Key, string Name)[] SetupModules =
    [
        ("miDrop", "小米互传"), ("clipboardSync", "跨设备剪贴板"),
        ("padShare", "键鼠共享"), ("cameraCooperation", "摄像头协同"),
        ("padMirrorClone", "屏幕镜像"), ("padMirrorExtend", "屏幕扩展"),
        ("smartDesktop", "妙享桌面"), ("handoff", "应用接力"),
        ("connection", "设备连接"), ("deviceInfo", "设备信息"),
        ("devicePin", "设备置顶"), ("deviceRing", "查找设备"),
        ("netCollab", "网络协同"), ("autoConnectCar", "自动连接汽车网络"),
        ("powerSavingMode", "互联节能模式"), ("lowPowerNotification", "跨设备低电量通知"),
        ("shareSearch", "文件搜索"), ("remoteFileManagement", "远程文件管理"),
        ("earphoneQuickConnect", "耳机快连"), ("audioShare", "音频共享"),
        ("telephoneCooperation", "电话协同"), ("nfcShareOpenDesktop", "贴贴功能开关"),
        ("miracast", "电视投屏")
    ];

    private static CheckBox ModuleCheck(string key, string name, bool? enabled)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        if (Art.ModuleIcon(key) is { } icon) content.Children.Add(Art.Icon(icon, 22));
        content.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
        var check = new CheckBox { Content = content, IsChecked = enabled, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(check, name);
        return check;
    }

    private string ModulePlanSummary()
    {
        int selected = SetupModules.Count(item => setup.Planned(item.Key) == true);
        int retained = SetupModules.Count(item => setup.Planned(item.Key) == null);
        if (retained == SetupModules.Length) return "全部沿用原开关";
        return retained == 0 ? $"已选 {selected} / {SetupModules.Length} 项" : $"已选 {selected} 项，沿用原开关 {retained} 项";
    }

    private void AddSetupModules()
    {
        var preset = new ComboBox { Header = "功能预设", ItemsSource = Presets, SelectedIndex = setup.Preset,
            HorizontalAlignment = HorizontalAlignment.Stretch };
        var hint = new TextBlock { Style = (Style)Root.Resources["Detail"] };
        var list = new Grid { ColumnSpacing = 12, RowSpacing = 4 };
        var picker = new Expander { HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = list };
        var drivers = Row("驱动依赖", "", new TextBlock(), out var detail, "drivers");
        void RefreshPlan()
        {
            picker.Header = $"逐项选择 · {ModulePlanSummary()}";
            detail.Text = DriverSummary(setup.Planned);
            hint.Text = (setup.Preset switch
            {
                1 => "选择全部可用模块。",
                2 => "优先启用设备协作、投屏和剪贴板。",
                3 => "只保留小米互传，关闭其他互联模块。",
                _ => "勾选为开启，空框为关闭，横线表示沿用原开关。"
            }) + "连接后核对实际可用的模块，确认后才会更改开关。";
        }
        foreach (var (key, name) in SetupModules)
        {
            var check = ModuleCheck(key, name, setup.Planned(key));
            check.Click += (_, _) =>
            {
                if (setup.Preset != 0 || setup.Selection != null)
                {
                    foreach (var item in SetupModules) setup.Choices[item.Key] = setup.Planned(item.Key)!.Value;
                    setup.Selection = null;
                    setup.Preset = 0;
                    preset.SelectedIndex = 0;
                }
                if (check.IsChecked is bool enabled) setup.Choices[key] = enabled;
                else setup.Choices.Remove(key);
                RefreshPlan();
                SaveSetup();
            };
            list.Children.Add(check);
        }
        list.SizeChanged += ArrangeTwoColumns;
        void LoadChoices()
        {
            bool retain = SetupModules.Any(item => setup.Planned(item.Key) == null);
            for (int index = 0; index < SetupModules.Length; index++)
            {
                var check = (CheckBox)list.Children[index];
                check.IsThreeState = retain;
                check.IsChecked = setup.Planned(SetupModules[index].Key);
            }
            RefreshPlan();
        }
        preset.SelectionChanged += (_, _) =>
        {
            if (setup.Preset == preset.SelectedIndex) return;
            setup.Preset = preset.SelectedIndex;
            setup.Selection = null;
            setup.Choices.Clear();
            LoadChoices();
            SaveSetup();
        };
        LoadChoices();
        SetupCards.Children.Add(preset);
        SetupCards.Children.Add(hint);
        SetupCards.Children.Add(drivers);
        SetupCards.Children.Add(picker);
    }
}
