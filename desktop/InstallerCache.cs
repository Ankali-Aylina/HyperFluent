using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace HyperFluent.Desktop;

internal static class InstallerCache
{
    private const string Records = @"Software\HyperFluent\Downloads";
    internal static string Location(string version) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HyperFluent", "Packages", $"XiaomiPCManager_{version}.exe");

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        internal FileAttributes Attributes;
        internal FILETIME Created, Accessed, Written;
        internal uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation info);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, FileShare share, nint security,
        FileMode mode, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind, in byte data, uint length);

    private static string Identity(SafeFileHandle file)
    {
        if (!GetFileInformationByHandle(file, out var info)) throw new Win32Exception();
        if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.Links != 1)
            throw new InvalidOperationException("安装包是链接或存在多个文件名，已保留。");
        return $"{info.Volume:X8}:{info.IndexHigh:X8}{info.IndexLow:X8}:{info.Created.dwHighDateTime:X8}{info.Created.dwLowDateTime:X8}:" +
            $"{info.Written.dwHighDateTime:X8}{info.Written.dwLowDateTime:X8}:{info.SizeHigh:X8}{info.SizeLow:X8}";
    }

    internal static void StoreDownload(string source, string version)
    {
        string path = Location(version);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = File.OpenHandle(source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        string identity = Identity(file);
        File.Move(source, path);
        using var records = Registry.CurrentUser.CreateSubKey(Records);
        records.SetValue(version, identity);
    }

    internal static string? OwnedDownload(string version)
    {
        using var records = Registry.CurrentUser.OpenSubKey(Records);
        if (records?.GetValue(version) is not string recorded) return null;
        using var file = File.OpenHandle(Location(version), FileMode.Open, FileAccess.Read, FileShare.Read);
        return Identity(file) == recorded ? recorded : null;
    }

    internal static void RemoveDownload(string version, string expected, bool pendingRemoval = false)
    {
        const uint delete = 0x10000, readAttributes = 0x80, openReparsePoint = 0x200000;
        const int dispositionInfo = 4;
        using var records = Registry.CurrentUser.OpenSubKey(Records, writable: true);
        if (records?.GetValue(version) as string != expected || !pendingRemoval && Directory.Exists(ManagerRuntime.ManagedPath(version)))
            throw new InvalidOperationException("下载记录或运行时状态已变化，已保留安装包。");
        using (var file = CreateFileW(Location(version), delete | readAttributes, FileShare.Read, 0, FileMode.Open, openReparsePoint, 0))
        {
            if (file.IsInvalid) throw new Win32Exception();
            if (Identity(file) != expected) throw new InvalidOperationException("缓存安装包已变化，已保留。");
            byte remove = 1;
            if (!SetFileInformationByHandle(file, dispositionInfo, in remove, 1)) throw new Win32Exception();
        }
        records.DeleteValue(version);
    }
}
