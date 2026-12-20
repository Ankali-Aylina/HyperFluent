using System.Management;
using System.Text;

namespace HyperFluent.Desktop;

internal enum LoginSignal { Unknown, SignedOut, Ready, Stalled }

internal static class ContinuityLogin
{
    internal static LoginSignal Observe(LoginSignal previous, string line)
    {
        if (line.Contains("MiAccountBase::OnAccountLogout")) return LoginSignal.SignedOut;
        if (line.Contains("MiAccountBase::OnAccountLogin")) return LoginSignal.Ready;
        if (previous == LoginSignal.SignedOut) return previous;

        const string marker = "set account_id=";
        int index = line.IndexOf(marker, StringComparison.Ordinal);
        if (index >= 0 && line.Contains("SetAdvertisingConfig"))
        {
            var value = line.AsSpan(index + marker.Length).TrimStart();
            int count = 0;
            while (count < value.Length && char.IsAsciiDigit(value[count])) count++;
            if (count > 0 && (count == value.Length || " \t,;])".Contains(value[count])))
                return value[..count].ContainsAnyExcept('0') ? LoginSignal.Ready : LoginSignal.Stalled;
        }
        if (previous == LoginSignal.Unknown &&
            (line.Contains("this_account_id=[0000]") ||
             line.Contains("RefreshAccountRegion") && line.Contains("get account region timeout") ||
             line.Contains("UserInfo::GetRegionCode") && line.Contains("can not get user token")))
            return LoginSignal.Stalled;
        return previous;
    }

    private static (uint Pid, DateTime Started) Current()
    {
        using var service = new ManagementObject("Win32_Service.Name='micont_service'");
        uint pid = (uint)service["ProcessId"];
        if (pid == 0) throw new InvalidOperationException("互联服务未运行，请检查组件。");
        using var process = new ManagementObject($"Win32_Process.Handle='{pid}'");
        return (pid, ManagementDateTimeConverter.ToDateTime((string)process["CreationDate"]).ToUniversalTime());
    }

    internal static LoginSignal ReadLogs(DirectoryInfo logs, uint pid, DateTime started)
    {
        if (!logs.Exists) return LoginSignal.Unknown;
        var files = logs.EnumerateFiles($"micont_service_micont_*_{pid:D6}_*.log")
            .Where(file => file.CreationTimeUtc >= started)
            .OrderByDescending(file => file.CreationTimeUtc).ThenByDescending(file => file.Name);
        var selected = new Stack<byte[]>();
        long remaining = 16 * 1024 * 1024;
        foreach (var file in files)
        {
            if (file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return LoginSignal.Unknown;
            using var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long length = stream.Length;
            if (length > remaining) break;
            byte[] bytes = new byte[length];
            stream.ReadExactly(bytes);
            if (stream.Length != length) return LoginSignal.Unknown;
            selected.Push(bytes);
            remaining -= length;
            if (bytes.AsSpan().IndexOf("MiAccountBase::OnAccountLogin"u8) >= 0 ||
                bytes.AsSpan().IndexOf("MiAccountBase::OnAccountLogout"u8) >= 0) break;
        }

        LoginSignal signal = LoginSignal.Unknown;
        foreach (var bytes in selected)
        {
            using var reader = new StreamReader(new MemoryStream(bytes), Encoding.ASCII, false);
            while (reader.ReadLine() is string line) signal = Observe(signal, line);
        }
        return signal;
    }

    internal static (uint Pid, LoginSignal Signal) Check()
    {
        var service = Current();
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"MI\Lyra\Log");
        var signal = ReadLogs(new DirectoryInfo(path), service.Pid, service.Started);
        if (Current() != service) throw new InvalidOperationException("自检期间互联服务已重启，请重新检查。");
        return (service.Pid, signal);
    }
}
