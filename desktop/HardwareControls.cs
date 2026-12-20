using HyperFluent.Hardware;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace HyperFluent.Desktop;

public sealed partial class MainWindow
{
    private readonly IHardwarePlugin[] hardware;
    private readonly StackPanel quickHardware = new() { Spacing = 8 };

    private async Task<List<(IHardwarePlugin Plugin, HardwareState? State, string? Error)>> ReadHardware(IHardwarePlugin? changed = null)
    {
        var states = new List<(IHardwarePlugin Plugin, HardwareState? State, string? Error)>();
        foreach (var plugin in hardware)
        {
            if ((Configuring || localView) && plugin is XiaomiModes) continue;
            if (!Configuring && !plugin.ShowInOverview && HardwareRows.Visibility != Visibility.Visible && quickPage == "home" && plugin != changed)
                continue;
            try
            {
                if (await plugin.ReadAsync() is { } state) states.Add((plugin, state, null));
            }
            catch (Exception error) when (error is InvalidOperationException or IOException or InvalidDataException
                or System.ComponentModel.Win32Exception or System.Management.ManagementException or UnauthorizedAccessException
                or Thrift.TException or OperationCanceledException or System.Text.Json.JsonException or KeyNotFoundException
                or FormatException or OverflowException or TimeoutException)
            {
                states.Add((plugin, null, error.Message));
            }
        }
        return states;
    }

    private async Task LoadHardware(IHardwarePlugin? changed = null, int? requested = null)
    {
        var states = await ReadHardware(changed);
        if (states.FirstOrDefault(item => item.Plugin is XiaomiModes).State is { } xiaomi)
            UpdateShareMode(xiaomi.Current);
        void Populate(StackPanel panel, bool overview)
        {
            panel.Children.Clear();
            foreach (var (plugin, state, error) in states)
            {
                if (overview && (!plugin.ShowInOverview || state?.Choices.Count > 5)) continue;
                var card = new Grid { Style = (Style)Root.Resources["Panel"], Padding = new Thickness(12, 8, 12, 12) };
                var body = new StackPanel { Spacing = 6 };
                card.Children.Add(body);
                var title = plugin.Name + (state == null ? " · 不可用" : $"  ·  {state.Label}");
                if (overview) body.Children.Add(QuickLink(title, Art.Icon("hardware", 22), () => OpenQuickPage("hardware")));
                else
                {
                    body.Children.Add(new TextBlock { Text = title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
                    body.Children.Add(new TextBlock { Text = plugin.Provider, Style = (Style)Root.Resources["Detail"] });
                }
                if (state != null) body.Children.Add(HardwareSelector(plugin, state));
                else body.Children.Add(new TextBlock { Text = error, TextWrapping = TextWrapping.Wrap });
                panel.Children.Add(card);
            }
            if (panel.Children.Count == 0)
                panel.Children.Add(overview ? QuickLink("性能与硬件", Art.Icon("hardware", 22), () => OpenQuickPage("hardware"))
                    : new TextBlock { Text = "未检测到适用的硬件插件。" });
        }
        if (HardwareRows.Visibility == Visibility.Visible) Populate(HardwareRows, false);
        if (quickWindow != null && quickFiles == null) Populate(quickHardware, quickPage == "home");
        if (changed != null && states.FirstOrDefault(item => item.Plugin == changed).State?.Current != requested)
            Show($"{changed.Name}未切换到所选值，请检查供电和厂商服务。", InfoBarSeverity.Warning);
    }

    private Grid HardwareSelector(IHardwarePlugin plugin, HardwareState state)
    {
        var grid = new Grid { ColumnSpacing = 6 };
        async void Apply(int value) => await Execute(async () =>
        {
            try
            {
                await plugin.SetAsync(value);
            }
            finally
            {
                await LoadHardware(plugin, value);
            }
        });
        if (state.Choices.Count > 5)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var slider = new Slider { Maximum = state.Choices.Count - 1, StepFrequency = 1, IsThumbToolTipEnabled = false,
                Value = state.Choices.ToList().FindIndex(option => option.Value == state.Current) };
            AutomationProperties.SetName(slider, plugin.Name);
            var save = new Button { Content = $"应用 {state.Label}", IsEnabled = false, MinWidth = 96 };
            slider.ValueChanged += (_, args) =>
            {
                var choice = state.Choices[(int)args.NewValue];
                save.Content = $"应用 {choice.Label}";
                save.IsEnabled = choice.Value != state.Current;
            };
            save.Click += (_, _) => Apply(state.Choices[(int)slider.Value].Value);
            Grid.SetColumn(save, 1);
            grid.Children.Add(slider);
            grid.Children.Add(save);
        }
        else foreach (var choice in state.Choices)
        {
            var button = new Button { Content = choice.Label, HorizontalAlignment = HorizontalAlignment.Stretch };
            if (choice.Value == state.Current)
                button.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            button.Click += (_, _) => Apply(choice.Value);
            Grid.SetColumn(button, grid.ColumnDefinitions.Count);
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.Children.Add(button);
        }
        return grid;
    }
}
