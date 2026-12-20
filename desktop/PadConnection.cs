using System.Management;
using Microsoft.Win32;

namespace HyperFluent.Desktop;

internal sealed record PadConnection(int? MonitorCount, string? Issue)
{
    internal string? Warning(bool cast)
    {
        if (!cast || MonitorCount is not > 1) return Issue;
        string message = $"检测到 {MonitorCount} 台显示器。原厂投屏要求只连接一台，未启用的显示器也可能计入。请断开多余显示器后重试。";
        return Issue == null ? message : message + "\n" + Issue;
    }

    internal static async Task<PadConnection> ReadAsync()
    {
        try
        {
            return await Task.Run(Read);
        }
        catch (Exception error) when (error is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            return new PadConnection(null, $"无法检查本机连接条件。{error.Message}");
        }
    }

    private static PadConnection Read()
    {
        using var query = new ManagementObjectSearcher(
            "SELECT PNPClass, HardwareID, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE Present = TRUE " +
            "AND (PNPClass = 'Monitor' OR PNPClass = 'SoftwareDevice' OR Service = 'XiaomiBusEnumerator')");
        using var devices = query.Get();
        int monitors = 0;
        uint? problem = null;
        foreach (ManagementObject device in devices)
        {
            using (device)
            {
                string? hardware = (device["HardwareID"] as string[])?.FirstOrDefault();
                if (device["PNPClass"] as string == "Monitor" && hardware?.Contains("MIV2022", StringComparison.Ordinal) != true)
                    monitors++;
                if (string.Equals(hardware, @"Root\XiaomiBusEnumerator", StringComparison.OrdinalIgnoreCase))
                    problem = (uint)device["ConfigManagerErrorCode"];
            }
        }
        string? issue = problem switch
        {
            0 => null,
            null when Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\XiaomiBusEnumerator",
                "DeleteFlag", null) is 1 => "Windows 正在清理小米虚拟总线。请在方便时重启电脑，再检查驱动。",
            null => "未检测到小米虚拟总线，请检查驱动。",
            _ => $"小米虚拟总线异常，设备管理器问题代码 {problem}。请检查驱动。"
        };
        return new PadConnection(monitors, issue);
    }
}
