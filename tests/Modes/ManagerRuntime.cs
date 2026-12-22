using System.Text.Json;

namespace HyperFluent.Desktop;

internal sealed class ManagerRuntime
{
    internal static string DefaultVersion => RuntimeProfile.Primary.Version;

    internal static string Version { get; set; } = DefaultVersion;

    internal bool Ready { get; set; } = true;

    internal bool ManagedRuntime { get; set; }

    internal Dictionary<string, string> Services { get; } = new(StringComparer.Ordinal)
    {
        ["MiDeviceService"] = "running"
    };

    internal bool ConnectRequested { get; private set; }

    internal List<string> Calls { get; } = [];

    private readonly Dictionary<string, string> replies = new(StringComparer.Ordinal);

    internal void Reply(string method, string data) => replies[method] = data;

    internal Task ConnectAsync()
    {
        ConnectRequested = true;
        Ready = true;
        return Task.CompletedTask;
    }

    internal Task<JsonElement> BusinessAsync(string method, object parameters)
    {
        Calls.Add(method);
        if (!replies.TryGetValue(method, out string? data))
            throw new InvalidOperationException($"测试未提供 {method} 的模拟响应。");
        using JsonDocument document = JsonDocument.Parse(data);
        return Task.FromResult(document.RootElement.Clone());
    }
}
