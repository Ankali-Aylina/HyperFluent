using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Win32;
using Windows.Graphics;

namespace HyperFluent.Desktop;

public sealed partial class MainWindow
{
    private Window? exitPrompt;
    private static bool ConfirmTrayExit => Registry.GetValue(Preferences, "ConfirmTrayExit", null) is null or 1;

    private async void RequestTrayExit()
    {
        if (closingTools) return;
        if (exitPrompt != null)
        {
            exitPrompt.Activate();
            return;
        }
        if (!ConfirmTrayExit)
        {
            await ExitFromTray();
            return;
        }

        var cancel = new Button { Content = "取消", HorizontalAlignment = HorizontalAlignment.Stretch };
        var confirm = new Button { Content = "退出", HorizontalAlignment = HorizontalAlignment.Stretch,
            Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var buttons = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(cancel, 1);
        buttons.Children.Add(confirm);
        buttons.Children.Add(cancel);
        var remember = new CheckBox { Content = "不再提示" };
        var content = new StackPanel { Spacing = 12, Padding = new Thickness(24, 18, 24, 24) };
        content.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10,
            Children = { Art.Icon("exit", 36), new TextBlock { Text = "退出 HyperFluent？",
                Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"], VerticalAlignment = VerticalAlignment.Center } }
        });
        content.Children.Add(new TextBlock { Text = manager.Listening
            ? $"退出后，{Environment.MachineName} 将停止独立互联，正在进行的传输和设备协作可能中断。"
            : "退出后将关闭 HyperFluent 及其托盘入口。", TextWrapping = TextWrapping.Wrap });
        content.Children.Add(remember);
        content.Children.Add(buttons);
        var root = new ScrollViewer { RequestedTheme = Root.RequestedTheme, Content = content };
        var window = new Window { Title = "HyperFluent · 退出", SystemBackdrop = new MicaBackdrop(), Content = root };
        exitPrompt = window;
        App.SetWindowIcon(window);
        var app = window.AppWindow;
        app.TitleBar.PreferredTheme = AppWindow.TitleBar.PreferredTheme;
        var presenter = (OverlappedPresenter)app.Presenter;
        presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
        var cursor = System.Windows.Forms.Cursor.Position;
        var work = DisplayArea.GetFromPoint(new PointInt32(cursor.X, cursor.Y), DisplayAreaFallback.Primary).WorkArea;
        app.Move(new PointInt32(work.X, work.Y));
        double scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(window)) / 96d;
        int width = Math.Min((int)(420 * scale), work.Width - 40);
        void FitWindow(double height)
        {
            int pixels = Math.Min((int)Math.Ceiling(height * scale), work.Height - (int)(64 * scale));
            app.ResizeClient(new SizeInt32(width, pixels));
            app.Move(new PointInt32(work.X + (work.Width - app.Size.Width) / 2, work.Y + (work.Height - app.Size.Height) / 2));
        }
        FitWindow(224);
        content.Loaded += (_, _) => FitWindow(content.ActualHeight);
        cancel.Click += (_, _) => window.Close();
        root.KeyDown += (_, args) =>
        {
            if (args.Key != Windows.System.VirtualKey.Escape) return;
            args.Handled = true;
            window.Close();
        };
        window.Closed += (_, _) => exitPrompt = null;
        confirm.Click += async (_, _) =>
        {
            if (remember.IsChecked == true)
            {
                try { Registry.SetValue(Preferences, "ConfirmTrayExit", 0); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    remember.IsChecked = false;
                    remember.Content = "无法保存偏好，请再次点击退出";
                    return;
                }
            }
            await ExitFromTray();
        };
        window.Activate();
        cancel.Focus(FocusState.Programmatic);
    }

    private async Task ExitFromTray()
    {
        quitting = true;
        await StopToolDownloads();
        Close();
    }
}
