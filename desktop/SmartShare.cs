using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using Thrift;
using Thrift.Protocol;
using Thrift.Protocol.Entities;
using Thrift.Transport.Client;

namespace HyperFluent.Desktop;

internal static class SmartShare
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int processId);

    internal static async Task<JsonElement> InvokeAsync(string method, object parameters, Func<int, bool> verifyHost)
    {
        string json = JsonSerializer.Serialize(new { jsonrpc = "2.0", method, @params = parameters, id = 1 });
        int timeout = method switch
        {
            "smartshare.power.setBatteryPowerSaveMode" => 2,
            "smartshare.hwRadio.getState" => 3,
            "smartshare.hwRadio.repair" => 10,
            _ => 15
        };
        var reply = await CallAsync("xpm2_mi_smart_share_host_thrift_v1", "Invoke", json, verifyHost, timeout);
        if (reply.TryGetProperty("error", out var error))
            throw new InvalidOperationException($"{method} · {error.GetProperty("message")}");
        return reply.GetProperty("result");
    }

    internal static async Task<JsonElement> CallAsync(string pipeName, string method, string json,
        Func<int, bool> verifyHost, int timeoutSeconds)
    {
        var result = await RequestAsync(pipeName, "InvokeJson", [("method", method), ("requestJson", json)], verifyHost, timeoutSeconds);
        return result;
    }

    internal static Task RegisterBusinessAsync(string pipeName, string clientId, string endpoint,
        string subscriptions, Func<int, bool> verifyHost) =>
        RequestAsync(pipeName, "RegisterClientCallback", [("clientId", clientId), ("endpoint", endpoint),
            ("subscriptionsJson", subscriptions)], verifyHost, 5);

    internal static Task UnregisterBusinessAsync(string pipeName, string clientId, Func<int, bool> verifyHost) =>
        RequestAsync(pipeName, "UnregisterClientCallback", [("clientId", clientId)], verifyHost, 3);

    private static async Task<JsonElement> RequestAsync(string pipeName, string operation,
        (string Name, string Value)[] fields, Func<int, bool> verifyHost, int timeoutSeconds)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        var token = timeout.Token;
        using var pipe = new NamedPipeClientStream(".", pipeName,
            PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        await pipe.ConnectAsync(token);
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out int server) || !verifyHost(server))
            throw new InvalidOperationException("管道不属于已验证的运行时。");

        using var transport = new TStreamTransport(pipe, pipe, new TConfiguration());
        using var protocol = new TBinaryProtocol(transport);
        await protocol.WriteMessageBeginAsync(new TMessage(operation, TMessageType.Call, 1), token);
        await protocol.WriteStructBeginAsync(new TStruct(operation + "_args"), token);
        for (short index = 0; index < fields.Length; index++)
            await WriteString((short)(index + 1), fields[index].Name, fields[index].Value);
        await protocol.WriteFieldStopAsync(token);
        await protocol.WriteStructEndAsync(token);
        await protocol.WriteMessageEndAsync(token);
        await transport.FlushAsync(token);

        var header = await protocol.ReadMessageBeginAsync(token);
        if (header.Type != TMessageType.Reply || header.Name != operation || header.SeqID != 1)
            throw new InvalidDataException("互联宿主未返回预期的响应。");
        await protocol.ReadStructBeginAsync(token);
        var field = await protocol.ReadFieldBeginAsync(token);
        JsonElement reply = default;
        if (operation == "InvokeJson")
        {
            if (field.ID != 0 || field.Type != TType.String)
                throw new InvalidDataException("互联响应缺少结果字段。");
            reply = JsonSerializer.Deserialize<JsonElement>(await protocol.ReadStringAsync(token));
            await protocol.ReadFieldEndAsync(token);
            field = await protocol.ReadFieldBeginAsync(token);
        }
        if (field.Type != TType.Stop)
            throw new InvalidDataException("互联响应包含未知字段。");
        await protocol.ReadStructEndAsync(token);
        await protocol.ReadMessageEndAsync(token);
        return reply;

        async Task WriteString(short id, string name, string value)
        {
            await protocol.WriteFieldBeginAsync(new TField(name, TType.String, id), token);
            await protocol.WriteStringAsync(value, token);
            await protocol.WriteFieldEndAsync(token);
        }
    }
}
