using System.Text.Json;
using System.Text.RegularExpressions;
using HyperFluent.Hardware;
using Microsoft.Win32;

namespace HyperFluent.Desktop;

internal sealed class XiaomiModes(ManagerRuntime manager) : IHardwarePlugin
{
    public string Name => "性能档位";
    public string Provider => $"小米电脑管家 · {ManagerRuntime.Version}";

    private static bool Flag(JsonElement field) => field.ToString() switch
    {
        "True" or "1" => true,
        "False" or "0" => false,
        _ => throw new InvalidDataException("原厂业务宿主返回了未知的开关状态。")
    };

    internal static string? DetectModel()
    {
        using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
        return new[] { "BaseBoardProduct", "SystemSKU", "SystemProductName" }
            .Select(key => bios?.GetValue(key)).OfType<string>()
            .Select(value => Regex.Match(value.ToUpperInvariant(), @"(?<![A-Z0-9])TM\d{4}(?![A-Z0-9])").Value)
            .FirstOrDefault(code => code.Length != 0);
    }

    internal static async Task<int> ReadModeAsync(ManagerRuntime manager)
    {
        if (!manager.Ready) await manager.ConnectAsync();
        if (manager.ManagedRuntime && manager.Services["MiDeviceService"] is not ("running" or "external"))
            throw new InvalidOperationException("请在「组件 → 系统服务」中启用小米设备服务（MiDeviceService），再使用性能档位。");
        return int.Parse((await manager.BusinessAsync("get_workLoad_mode", new { })).GetProperty("mode").ToString());
    }

    public async Task<HardwareState?> ReadAsync()
    {
        var model = DetectModel();
        if (model == null) return null;
        Task<JsonElement> Read(string method) => manager.BusinessAsync(method, new { });
        var mode = await ReadModeAsync(manager);
        bool ac = !Flag((await Read("get_ac_power_status")).GetProperty("ac_power_status"));
        bool modern = Flag((await Read("is_support_longbatterylife_and_intelligent")).GetProperty("result"));
        bool rated = ac && model is not ("TM2429" or "TM2430") &&
            Flag((await Read("get_workLoad_mode_decepticon_enable")).GetProperty("enable"));
        return new HardwareState(mode, Options(model, modern, ac, rated));
    }

    internal static HardwareOption[] Options(string model, bool modern, bool ac, bool rated)
    {
        HardwareOption quiet = new(0, "安静"), balance = new(1, "均衡"), speed = new(2, "极速"),
            turbo = new(3, "狂暴"), smart = new(10, "智能"), saver = new(11, "长续航");
        if (model is "TM2429" or "TM2430") return [ac ? quiet : saver, smart, speed];
        bool full = rated && ac;
        if (modern || model is "TM2409" or "TM2411" or "TM2424" or "TM2425" or "TM2426" or "TM2427" or "TM2428" or "TM2431")
            return [full ? quiet : saver, smart, full ? turbo : speed];
        if (model is "TM2420" or "TM2421") return [full ? quiet : saver, balance, speed];
        if (model is "TM2422" or "TM2423") return [full ? quiet : saver, smart, speed];
        return model == "TM2417" || !full ? [quiet, balance, speed] : [quiet, balance, speed, turbo];
    }

    public async Task SetAsync(int value)
    {
        var state = await ReadAsync();
        if (state == null || !state.Choices.Any(option => option.Value == value))
            throw new InvalidOperationException("当前机型或供电条件不支持该档位。");
        var result = await manager.BusinessAsync("set_workLoad_mode", new { mode = value });
        if (!Flag(result.GetProperty("result"))) throw new InvalidOperationException("原厂服务拒绝切换性能档位。");
    }
}
