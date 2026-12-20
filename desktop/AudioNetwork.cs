using System.Diagnostics;
using System.Management;
using System.Net;
using System.Net.Sockets;

namespace HyperFluent.Desktop;

internal static class AudioNetwork
{
    internal sealed record Route(string Prefix, string Name, bool Wireless, uint Metric, uint Index);

    internal sealed record Report(string Detail, bool WirelessPreferred, List<Route> Candidates);

    internal static Report Describe(IEnumerable<Route> routes)
    {
        var results = new List<string>();
        var candidates = new List<Route>();
        bool wirelessPreferred = true;
        foreach (var subnet in routes.GroupBy(route => route.Prefix))
        {
            var wifi = subnet.Where(route => route.Wireless).MinBy(route => route.Metric);
            var lan = subnet.Where(route => !route.Wireless).MinBy(route => route.Metric);
            if (wifi == null || lan == null) continue;
            wirelessPreferred &= wifi.Metric < lan.Metric;
            if (wifi.Metric >= lan.Metric) candidates.Add(wifi);
            string priority = wifi.Metric == lan.Metric ? "跃点相同，无法判断优先顺序" :
                wifi.Metric < lan.Metric ? "无线优先" : "有线优先";
            results.Add($"{subnet.Key} · {priority}\n{wifi.Name}：{wifi.Metric}，{lan.Name}：{lan.Metric}");
        }
        if (results.Count == 0) return new("未发现同时在线且 IPv4 网段相同的有线和无线网卡，无法核对双网卡优先级。", false, candidates);
        return new(string.Join("\n\n", results) + "\n\n数值为接口与路由跃点之和，越小越优先。", wirelessPreferred, candidates);
    }

    internal static Route Target(Report report, string address)
    {
        if (!IPAddress.TryParse(address, out var phone) || phone.AddressFamily != AddressFamily.InterNetwork ||
            phone.ToString() != address || phone.GetAddressBytes()[0] is 0 or 127 or >= 224)
            throw new InvalidOperationException("请输入手机 Wi-Fi 详情中的 IPv4 地址。");
        foreach (var route in report.Candidates.OrderByDescending(item => IPNetwork.Parse(item.Prefix).PrefixLength))
        {
            var network = IPNetwork.Parse(route.Prefix);
            if (!network.Contains(phone)) continue;
            uint hostMask = uint.MaxValue >> network.PrefixLength;
            uint host = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(phone.GetAddressBytes()) & hostMask;
            if (host == 0 || host == hostMask) break;
            return route;
        }
        throw new InvalidOperationException("请输入上方有线和无线共用网段中的手机地址，不能使用网络或广播地址。");
    }

    internal static async Task PreferWifi(Report report, string address)
    {
        var route = Target(report, address);
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Environment.SystemDirectory
        };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-Command");
        start.ArgumentList.Add($$"""
            $ErrorActionPreference = 'Stop'
            $phone = '{{address}}'
            $index = {{route.Index}}
            $prefix = '{{route.Prefix}}'
            $wifi = Get-NetAdapter -Physical | Where-Object { $_.ifIndex -eq $index -and $_.InterfaceType -eq 71 -and $_.Status -eq 'Up' }
            $current = Find-NetRoute -RemoteIPAddress $phone | Where-Object DestinationPrefix
            if (!$wifi -or $current.DestinationPrefix -ne $prefix -or $current.NextHop -ne '0.0.0.0') { exit 2 }
            $routes = Get-NetRoute -AddressFamily IPv4
            if (!($routes | Where-Object { $_.InterfaceIndex -eq $index -and $_.DestinationPrefix -eq $prefix -and $_.Protocol -eq 'Local' })) { exit 2 }
            if ($routes.NextHop -contains $phone -or $routes.DestinationPrefix -contains "$phone/32") { exit 3 }
            $duration = [TimeSpan]::FromMinutes(10)
            New-NetRoute -InterfaceIndex $index -DestinationPrefix "$phone/32" -NextHop 0.0.0.0 -RouteMetric 1 -PolicyStore ActiveStore -ValidLifetime $duration -PreferredLifetime $duration | Out-Null
            $selected = Find-NetRoute -RemoteIPAddress $phone | Where-Object DestinationPrefix
            if ($selected.InterfaceIndex -ne $index -or $selected.DestinationPrefix -ne "$phone/32") { exit 4 }
            """);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("未启动网络设置。");
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new InvalidOperationException(process.ExitCode switch
        {
            2 => "网络已变化或目标已有更具体的路由，未更改。",
            3 => "目标是网关或已有主机路由，未更改。",
            _ => "无法确认 Wi-Fi 优先。若已添加临时路由，将在 10 分钟后失效。"
        });
    }

    internal static Report Read()
    {
        const string scope = @"root\StandardCimv2";
        using var adapterQuery = new ManagementObjectSearcher(scope,
            "SELECT InterfaceIndex, InterfaceType FROM MSFT_NetAdapter WHERE HardwareInterface = TRUE AND InterfaceOperationalStatus = 1 AND (InterfaceType = 71 OR InterfaceType = 6)");
        using var adapters = adapterQuery.Get();
        var active = new Dictionary<uint, bool>();
        foreach (ManagementObject adapter in adapters)
        {
            using (adapter) active.Add((uint)adapter["InterfaceIndex"], (uint)adapter["InterfaceType"] == 71);
        }
        using var query = new ManagementObjectSearcher(scope,
            "SELECT InterfaceIndex, InterfaceAlias, DestinationPrefix, RouteMetric, InterfaceMetric FROM MSFT_NetRoute WHERE AddressFamily = 2 AND NextHop = '0.0.0.0'");
        using var entries = query.Get();
        var routes = new List<Route>();
        foreach (ManagementObject entry in entries)
        {
            using (entry)
            {
                if (!active.TryGetValue((uint)entry["InterfaceIndex"], out bool wireless)) continue;
                string prefix = (string)entry["DestinationPrefix"];
                if (prefix is "224.0.0.0/4" or "0.0.0.0/0" || prefix.EndsWith("/32") || prefix.StartsWith("169.254.")) continue;
                routes.Add(new Route(prefix, (string)entry["InterfaceAlias"], wireless,
                    Convert.ToUInt32(entry["RouteMetric"]) + Convert.ToUInt32(entry["InterfaceMetric"]), (uint)entry["InterfaceIndex"]));
            }
        }
        return Describe(routes);
    }
}
