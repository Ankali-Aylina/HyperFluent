using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace HyperFluent.Desktop;

internal static class ShellIntegration
{
    private const string ShortcutFileName = "小米互传 (HyperFluent).lnk";
    private const string SendArgument = "--send";
    private const string BackgroundArgument = "--background";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "HyperFluent";
    private const int ShellLinkBufferLength = 32768;
    private const uint SlgpRawPath = 0x4;
    private const uint StgmRead = 0;

    internal static bool SendToEnabled
    {
        get
        {
            string shortcutPath = GetShortcutPath();
            return File.Exists(shortcutPath) && IsCurrentTarget(ReadSendTarget(shortcutPath));
        }
        set
        {
            string shortcutPath = GetShortcutPath();
            if (!File.Exists(shortcutPath))
            {
                if (value)
                {
                    CreateShortcut(shortcutPath);
                }

                return;
            }

            if (!IsCurrentTarget(ReadSendTarget(shortcutPath)))
            {
                if (value)
                {
                    throw new InvalidOperationException(
                        $"「发送到」已有同名快捷方式，未覆盖 {ShortcutFileName}。");
                }

                return;
            }

            if (!value)
            {
                File.Delete(shortcutPath);
            }
        }
    }

    private static string? ReadStartup(RegistryKey? key)
    {
        object? entry = key?.GetValue(RunValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (entry == null) return null;
        const string suffix = "\" " + BackgroundArgument;
        if (entry is string command && key!.GetValueKind(RunValueName) == RegistryValueKind.String &&
            command.Length > suffix.Length + 1 && command.StartsWith('"') && command.EndsWith(suffix, StringComparison.Ordinal))
        {
            var target = command[1..^suffix.Length];
            if (Path.IsPathFullyQualified(target) && !target.Contains('"') &&
                string.Equals(Path.GetFileName(target), "HyperFluent.Desktop.exe", StringComparison.OrdinalIgnoreCase)) return target;
        }
        throw new InvalidOperationException("同名启动项不是标准的 HyperFluent 命令，未修改。请在 Windows 中检查。");
    }

    internal static string? StartupTarget()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
        return ReadStartup(key);
    }

    internal static void SetStartup(string? previous, bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
        if (!string.Equals(ReadStartup(key), previous, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("登录启动项已变化，请刷新设置后再试。");
        if (enabled) key.SetValue(RunValueName, StartupCommand(GetExecutablePath()), RegistryValueKind.String);
        else if (previous != null) key.DeleteValue(RunValueName);
        var target = ReadStartup(key);
        if (enabled ? !IsCurrentTarget(target) : target != null)
            throw new IOException("登录启动项读回不一致，请刷新设置。");
    }

    private static string GetShortcutPath()
    {
        string sendToPath = Environment.GetFolderPath(Environment.SpecialFolder.SendTo);
        if (string.IsNullOrEmpty(sendToPath))
        {
            throw new InvalidOperationException("The current user's SendTo folder is unavailable.");
        }

        return Path.Combine(sendToPath, ShortcutFileName);
    }

    private static string GetExecutablePath()
    {
        return Environment.ProcessPath
            ?? throw new InvalidOperationException("The current executable path is unavailable.");
    }

    private static string StartupCommand(string target) => $"\"{target}\" {BackgroundArgument}";

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2050",
        Justification = "Uses fixed Windows shell COM interfaces preserved for built-in COM interop.")]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(ShellLink))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(IShellLinkW))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(IPersistFile))]
    private static string? ReadSendTarget(string shortcutPath)
    {
        if (File.GetAttributes(shortcutPath).HasFlag(FileAttributes.ReparsePoint)) return null;
        IShellLinkW link = (IShellLinkW)new ShellLink();
        IPersistFile persistFile = (IPersistFile)link;
        Marshal.ThrowExceptionForHR(persistFile.Load(shortcutPath, StgmRead));

        var target = new StringBuilder(ShellLinkBufferLength);
        Marshal.ThrowExceptionForHR(link.GetPath(target, target.Capacity, IntPtr.Zero, SlgpRawPath));

        var arguments = new StringBuilder(ShellLinkBufferLength);
        Marshal.ThrowExceptionForHR(link.GetArguments(arguments, arguments.Capacity));

        string executable = target.ToString();
        if (arguments.ToString() != SendArgument || !Path.IsPathFullyQualified(executable)) return null;
        var directory = new StringBuilder(ShellLinkBufferLength);
        Marshal.ThrowExceptionForHR(link.GetWorkingDirectory(directory, directory.Capacity));
        return string.Equals(Path.TrimEndingDirectorySeparator(directory.ToString()),
            Path.GetDirectoryName(executable), StringComparison.OrdinalIgnoreCase) ? executable : null;
    }

    private static bool IsCurrentTarget(string? target) =>
        string.Equals(target, GetExecutablePath(), StringComparison.OrdinalIgnoreCase);

    internal static bool? CurrentSendShortcut()
    {
        string path = GetShortcutPath();
        if (!File.Exists(path)) return null;
        return IsCurrentTarget(ReadSendTarget(path));
    }

    internal static string? OtherSendTarget()
    {
        string shortcutPath = GetShortcutPath();
        if (!File.Exists(shortcutPath)) return null;
        string? target = ReadSendTarget(shortcutPath);
        return !IsCurrentTarget(target) && string.Equals(Path.GetFileName(target), "HyperFluent.Desktop.exe", StringComparison.OrdinalIgnoreCase)
            ? target : null;
    }

    internal static void UpdateSendTo(string previousExecutable)
    {
        string shortcutPath = GetShortcutPath();
        if (!string.Equals(OtherSendTarget(), previousExecutable, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("「发送到」快捷方式已变化，请重新打开设置。");
        CreateShortcut(shortcutPath);
        if (!SendToEnabled)
            throw new IOException("未读到新版「发送到」快捷方式，请在设置中重试。");
    }

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2050",
        Justification = "Uses fixed Windows shell COM interfaces preserved for built-in COM interop.")]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(ShellLink))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(IShellLinkW))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(IPersistFile))]
    private static void CreateShortcut(string shortcutPath)
    {
        IShellLinkW link = (IShellLinkW)new ShellLink();
        Marshal.ThrowExceptionForHR(link.SetPath(GetExecutablePath()));
        Marshal.ThrowExceptionForHR(link.SetWorkingDirectory(AppContext.BaseDirectory));
        Marshal.ThrowExceptionForHR(link.SetArguments(SendArgument));

        IPersistFile persistFile = (IPersistFile)link;
        Marshal.ThrowExceptionForHR(persistFile.Save(shortcutPath, true));
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink
    {
    }

    [ComImport]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        [PreserveSig]
        int GetPath(
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile,
            int cch,
            IntPtr pfd,
            uint fFlags);

        [PreserveSig]
        int GetIDList(out IntPtr ppidl);

        [PreserveSig]
        int SetIDList(IntPtr pidl);

        [PreserveSig]
        int GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);

        [PreserveSig]
        int SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);

        [PreserveSig]
        int GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);

        [PreserveSig]
        int SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);

        [PreserveSig]
        int GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);

        [PreserveSig]
        int SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);

        [PreserveSig]
        int GetHotkey(out ushort pwHotkey);

        [PreserveSig]
        int SetHotkey(ushort wHotkey);

        [PreserveSig]
        int GetShowCmd(out int piShowCmd);

        [PreserveSig]
        int SetShowCmd(int iShowCmd);

        [PreserveSig]
        int GetIconLocation(
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath,
            int cch,
            out int piIcon);

        [PreserveSig]
        int SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);

        [PreserveSig]
        int SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);

        [PreserveSig]
        int Resolve(IntPtr hwnd, uint fFlags);

        [PreserveSig]
        int SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [Guid("0000010B-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        [PreserveSig]
        int GetClassID(out Guid pClassID);

        [PreserveSig]
        int IsDirty();

        [PreserveSig]
        int Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);

        [PreserveSig]
        int Save(
            [MarshalAs(UnmanagedType.LPWStr)] string pszFileName,
            [MarshalAs(UnmanagedType.Bool)] bool fRemember);

        [PreserveSig]
        int SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);

        [PreserveSig]
        int GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }
}
