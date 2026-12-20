using Microsoft.Win32;
using System.Diagnostics;

namespace HyperFluent.Desktop;

internal static class ManagedUserData
{
    internal static void Remove(string runtime, string version, bool ownsAccount)
    {
        var installed = new DirectoryInfo(runtime).CreationTimeUtc;
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        RemoveCache(Path.Combine(roaming, "MI"), installed);
        using var privacy = Registry.CurrentUser.OpenSubKey(@"Software\MI\Privacy", writable: true);
        if (privacy == null) return;
        RemoveConsent(privacy, "XiaomiPCManager", "35", version, installed);
        if (ownsAccount)
        {
            var service = Path.Combine(runtime, "MiService", "MiService.exe");
            var info = FileVersionInfo.GetVersionInfo(service);
            var serviceVersion = new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart).ToString();
            RemoveConsent(privacy, "MiService", "2", serviceVersion, installed);
        }
    }

    internal static void RemoveConsent(RegistryKey privacy, string product, string appId, string version, DateTime installed)
    {
        using var key = privacy.OpenSubKey(product, writable: true);
        if (key == null || key.GetValue("AppId") as string != appId ||
            key.GetValue("OperateVersion") as string != version ||
            !long.TryParse(key.GetValue("TimeStamp") as string, out long accepted) ||
            accepted < new DateTimeOffset(installed).ToUnixTimeSeconds()) return;
        foreach (string name in new[] { "AppId", "OperateVersion", "AcceptPrivacyVersion", "LatestPrivacyVersion", "TimeStamp", "IsRedDotShowed" })
            key.DeleteValue(name, throwOnMissingValue: false);
    }

    internal static void RemoveCache(string root, DateTime installed)
    {
        var directory = new DirectoryInfo(root);
        if (!directory.Exists || directory.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
        var share = new DirectoryInfo(Path.Combine(root, "MiSmartShare"));
        if (!share.Exists || share.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
        foreach (string folder in new[] { "clipboard_file", "db" })
        {
            var cache = new DirectoryInfo(Path.Combine(share.FullName, folder));
            if (!cache.Exists || cache.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            foreach (var file in cache.EnumerateFiles())
            {
                if (file.CreationTimeUtc < installed || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                if (folder == "db" ? file.Name is "mismartshare.db" or "mismartshare.db-wal" or "mismartshare.db-shm"
                    : file.Extension == ".bmp" && file.Name.Length == 17 && Path.GetFileNameWithoutExtension(file.Name).All(char.IsAsciiDigit))
                    file.Delete();
            }
        }
    }
}
