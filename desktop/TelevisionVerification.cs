using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HyperFluent.Desktop;

public sealed partial class MainWindow
{
    private sealed class TelevisionVerification
    {
        internal string Device { get; }
        internal ContentDialog Dialog { get; }
        internal PasswordBox Input { get; } = new() { MaxLength = 4, Header = "电视上显示的四位数字" };
        internal TextBlock Hint { get; } = new();
        internal bool Expired { get; private set; }
        private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
        private readonly long deadline = Environment.TickCount64 + 60000;

        internal TelevisionVerification(DeviceEntry device, XamlRoot owner, ElementTheme theme)
        {
            Device = device.Id;
            Dialog = new ContentDialog
            {
                XamlRoot = owner, RequestedTheme = theme, Title = $"连接「{device.Find("name", "deviceName") ?? Device}」",
                Content = new StackPanel { Spacing = 12, Children = { Input, Hint } },
                PrimaryButtonText = "验证", CloseButtonText = "取消", IsPrimaryButtonEnabled = false,
                DefaultButton = ContentDialogButton.Primary
            };
            Input.PasswordChanged += (_, _) => Dialog.IsPrimaryButtonEnabled = HasCode;
            timer.Tick += (_, _) => UpdateTime();
            UpdateTime();
            timer.Start();
        }

        internal bool HasCode => Input.Password.Length == 4 && Input.Password.All(char.IsAsciiDigit);

        private void UpdateTime()
        {
            long seconds = (deadline - Environment.TickCount64 + 999) / 1000;
            if (seconds > 0)
            {
                Dialog.CloseButtonText = $"取消（{seconds} 秒）";
                return;
            }
            Expired = true;
            Close();
        }

        internal void WrongCode()
        {
            Input.Password = "";
            Input.IsEnabled = true;
            Hint.Text = "验证码错误，请重新输入。";
            Input.Focus(FocusState.Programmatic);
        }

        internal void Close()
        {
            timer.Stop();
            Input.Password = "";
            Dialog.Hide();
        }
    }

    private void EndVerification()
    {
        var current = verification;
        verification = null;
        current?.Close();
    }

    private async void BeginVerification(DeviceEntry target)
    {
        var current = new TelevisionVerification(target, quickWindow?.Content.XamlRoot ?? Root.XamlRoot, Root.RequestedTheme);
        verification = current;
        bool Active() => verification == current && !current.Expired;
        current.Dialog.PrimaryButtonClick += async (_, args) =>
        {
            args.Cancel = true;
            if (!Active() || !current.HasCode) return;
            string code = current.Input.Password;
            current.Input.Password = "";
            current.Input.IsEnabled = false;
            current.Hint.Text = "正在验证…";
            try
            {
                await manager.InvokeSessionAsync("miracast.inputVerifyCode", new { verifyCode = code }, Active);
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or Thrift.TException
                or OperationCanceledException or UnauthorizedAccessException or System.Text.Json.JsonException or KeyNotFoundException)
            {
                if (Active())
                {
                    Show("未能提交电视验证码，正在取消投屏。", InfoBarSeverity.Warning);
                    current.Close();
                }
            }
        };
        try
        {
            await current.Dialog.ShowAsync();
            if (verification != current) return;
            string method = current.Expired ? "verifyCodeTimeout" : "cancel";
            await manager.InvokeSessionAsync("miracast." + method, new { }, () => verification == current);
            if (current.Expired) Show("电视验证码已超时。", InfoBarSeverity.Warning);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or Thrift.TException
            or OperationCanceledException or UnauthorizedAccessException or System.Text.Json.JsonException or KeyNotFoundException
            or System.Runtime.InteropServices.COMException)
        {
            if (verification == current) Show("无法完成电视验证，请检查投屏连接。", InfoBarSeverity.Warning);
        }
        finally
        {
            if (verification == current)
            {
                pendingActions.Remove(target.Id);
                EndVerification();
                if (lastDevices.HasValue) DisplayDevices(lastDevices.Value, lastCached);
                RequestDeviceCatalog();
            }
        }
    }
}
