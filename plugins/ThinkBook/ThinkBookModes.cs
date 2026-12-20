using System.ServiceProcess;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using HyperFluent.Hardware;

namespace HyperFluent.ThinkBook;

public sealed class ThinkBookModes : IHardwarePlugin
{
    public string Name => "性能档位";
    public string Provider => "ThinkBook 14 G6+ AHP · Lenovo ITS";
    private const string Dispatcher = "LenovoProcessManagement";
    private const string Slider = @"SYSTEM\CurrentControlSet\Services\LenovoProcessManagement\Performance\PowerSlider";

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte AcLine, BatteryFlag, Percent, Saver;
        public uint Remaining, FullLife;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemPowerStatus(out PowerStatus status);

    private static HardwareState? Read()
    {
        if (!ThinkBook21LF.IsMatch()) return null;
        using var settings = Registry.LocalMachine.OpenSubKey(Slider);
        if (settings?.GetValue("Version") is not int version || version < 8192 ||
            settings.GetValue("ITS_FN_Capability") is not int capability)
            throw new InvalidOperationException("未检测到兼容的 Lenovo Dispatcher，请检查联想电源管理组件。");
        using var service = new ServiceController(Dispatcher);
        if (service.Status != ServiceControllerStatus.Running)
            throw new InvalidOperationException("Lenovo Dispatcher 服务未运行。");
        string key = (capability & 0x10) != 0 ? "ITS_CurrentSettingV" : "ITS_CurrentSetting";
        if (settings.GetValue(key) is not int mode || mode is not (0 or 1 or 3 or 4))
            throw new InvalidDataException("联想服务未返回可识别的性能档位。");
        if (!GetSystemPowerStatus(out var power)) throw new System.ComponentModel.Win32Exception();
        List<HardwareOption> choices = [new(1, "节能"), new(0, "智能"), new(3, "性能")];
        if (power.AcLine == 1) choices.Add(new(4, "极客"));
        return new HardwareState(mode, choices);
    }

    public Task<HardwareState?> ReadAsync() => Task.Run(Read);

    public Task SetAsync(int value) => Task.Run(async () =>
    {
        var state = Read();
        if (state == null || !state.Choices.Any(option => option.Value == value))
            throw new InvalidOperationException("当前机型或供电条件不支持该档位。");
        if (value == state.Current) return;
        using var service = new ServiceController(Dispatcher);
        service.ExecuteCommand(value switch
        {
            0 => 163, 1 => 164, 3 => 165, 4 => 172,
            _ => throw new InvalidOperationException("未知的联想性能档位。")
        });
        await Task.Delay(1000);
    });
}
