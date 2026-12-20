using Microsoft.Win32;

namespace HyperFluent.Desktop;

internal static class InterconnectRegion
{
    private const string Geo = @"HKEY_CURRENT_USER\Control Panel\International\Geo";
    private const string Micont = @"HKEY_CURRENT_USER\Software\MI\micont";
    private const string User = Micont + @"\GeoOverride";
    private const string Service = @"HKEY_USERS\S-1-5-18\Software\MI\micont\GeoOverride";

    private static bool Valid(object? value) => value is string code && code.Trim().Length == 2 &&
        code.Trim().All(char.IsAsciiLetter);

    private static string Label(object? value) => value == null ? "未设置" :
        Valid(value) ? ((string)value).Trim().ToUpperInvariant() : "格式异常";

    private static string Record(object? value, object? record)
    {
        if (record == null) return "无还原记录";
        if (record is not string text || text.Split('|', 3) is not ["v1", var last, ..] || !Valid(last))
            return "还原记录格式异常";
        return last == value as string ? "与还原记录一致" : "与还原记录不符，请用原工具核对";
    }

    internal static string Read()
    {
        var windows = Registry.GetValue(Geo, "Name", null);
        var user = Registry.GetValue(User, "Name", null);
        var service = Registry.GetValue(Service, "Name", null);
        var userRecord = Registry.GetValue(User, "MiPCMPatch.Name.State", null);
        var serviceRecord = Registry.GetValue(Service, "MiPCMPatch.Name.State", null);
        var legacy = Registry.GetValue(Geo, "XCN", null);
        var legacyRecord = Registry.GetValue(Micont, "MiPCMPatch.XCN.State", null);
        string state = user == null && service == null ? "未设置地区覆盖" :
            Valid(user) && Equals(user, service) ? "两处地区覆盖值一致" : "地区覆盖值不完整、格式异常或不一致";
        string detail = $"Windows 所在地区：{Label(windows)}\n\n小米电脑管家 6.0：{state}\n" +
            $"当前用户：{Label(user)}（{Record(user, userRecord)}）\n" +
            $"系统服务：{Label(service)}（{Record(service, serviceRecord)}）";
        if (legacy != null || legacyRecord != null)
            detail += $"\n\n旧版 XCN：{Label(legacy)}（{Record(legacy, legacyRecord)}），不计入 6.0 配置。";
        return detail + "\n\n这里只核对本机配置，不代表账号地区或补丁生效状态。";
    }
}
