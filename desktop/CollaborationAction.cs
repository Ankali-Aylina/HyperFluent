namespace HyperFluent.Desktop;

internal sealed record CollaborationAction(string Tool, string Label, string Command, object Parameters, int? CastMode = null)
{
    internal static bool Supports(DeviceEntry device, string tool) => !device.Offline && tool switch
    {
        "smartDesktop" => device.Find("deviceType") is not ("2" or "4") && device.Has("mirror", 3),
        "padShare" => device.Find("deviceType") == "2" && device.Has("padShare"),
        "padMirrorClone" or "padMirrorExtend" => device.Find("deviceType") == "2" && device.Has("padMirror"),
        "netCollab" => device.Has("hotspot", 2),
        _ => false
    };

    internal static IEnumerable<CollaborationAction> Available(DeviceEntry device, string? screen, bool mouse,
        string? pending, int? mode)
    {
        string deviceId = device.Id;
        if (pending != null)
        {
            if (pending == "desktop.open")
                yield return new("smartDesktop", "取消妙享桌面连接", "desktop.close", new { deviceId });
            if (pending == "padshare.coop.dropToPad")
                yield return new(mode == 1 ? "padMirrorExtend" : "padMirrorClone", "取消投屏连接", "padshare.coop.castExit", new { deviceId });
            yield break;
        }
        if (device.Find("deviceType") == "2")
        {
            if (screen != null)
                yield return new(screen == "屏幕扩展" ? "padMirrorExtend" : "padMirrorClone", "结束投屏", "padshare.coop.castExit", new { deviceId });
            if (mouse)
                yield return new("padShare", "结束键鼠共享", "padshare.share.exit", new { deviceId });
            if (screen != null || mouse) yield break;
            if (device.Has("padMirror"))
            {
                yield return new("padMirrorClone", "镜像屏幕到平板", "padshare.coop.dropToPad", new { deviceId, projectStatus = 0 }, 0);
                yield return new("padMirrorExtend", "扩展屏幕到平板", "padshare.coop.dropToPad", new { deviceId, projectStatus = 1 }, 1);
            }
            if (device.Has("padShare"))
                yield return new("padShare", "与平板共享键鼠", "padshare.share.start", new { deviceId, canPreemptOther = false });
        }
        else if (Supports(device, "smartDesktop"))
        {
            if (screen == null) yield return new("smartDesktop", "打开妙享桌面", "desktop.open", new { deviceId, source = 1 });
            else yield return new("smartDesktop", "关闭妙享桌面", "desktop.close", new { deviceId });
        }
    }

    internal static DeviceEntry? Target(IEnumerable<DeviceEntry> devices, string tool, Func<DeviceEntry, bool> inUse, string? remembered)
    {
        var candidates = devices.Where(device => Supports(device, tool)).ToList();
        var active = candidates.Where(inUse).ToList();
        if (active.Count != 0) candidates = active;
        if (candidates.Count == 1) return candidates[0];
        return candidates.FirstOrDefault(device => device.Aliases.Contains(remembered, StringComparer.OrdinalIgnoreCase));
    }
}
