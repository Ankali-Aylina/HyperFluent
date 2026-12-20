using System.Management;
using HyperFluent.Hardware;

namespace HyperFluent.Desktop;

internal sealed class PanelBrightness : IHardwarePlugin
{
    public string Name => "内屏亮度";
    public string Provider => "Windows · WMI";

    public Task<HardwareState?> ReadAsync() => Task.Run<HardwareState?>(() =>
    {
        using var query = new ManagementObjectSearcher(@"root\WMI",
            "SELECT CurrentBrightness, Level FROM WmiMonitorBrightness WHERE Active = TRUE");
        using var results = query.Get();
        if (results.Count != 1) return null;
        using var panel = results.Cast<ManagementObject>().Single();
        var levels = (byte[])panel["Level"];
        return new HardwareState((byte)panel["CurrentBrightness"],
            levels.Select(level => new HardwareOption(level, $"{level}%")).ToArray());
    });

    public Task SetAsync(int value) => Task.Run(() =>
    {
        if (value is < 0 or > 100) throw new InvalidDataException("亮度超出范围。");
        using var query = new ManagementObjectSearcher(@"root\WMI",
            "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = TRUE");
        using var results = query.Get();
        if (results.Count != 1) throw new InvalidOperationException("未找到唯一可控制的内屏。");
        using var panel = results.Cast<ManagementObject>().Single();
        panel.InvokeMethod("WmiSetBrightness", [0u, (byte)value]);
    });
}
