using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using Thrift;
using Thrift.Protocol;
using Thrift.Protocol.Entities;
using Thrift.Transport.Client;

namespace HyperFluent.Desktop;

internal sealed class ShareEvents : IDisposable
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int processId);

    private readonly CancellationTokenSource lifetime = new();
    internal readonly string ClientId = $"HyperFluent-{Environment.ProcessId}";
    internal readonly string Endpoint;

    internal ShareEvents(Func<int, bool> verify, Action<JsonElement> notify, Action<string> report, string? endpoint = null)
    {
        Endpoint = endpoint ?? $"hyperfluent_events_{Environment.ProcessId}_{Guid.NewGuid():N}";
        for (int index = 0; index < 4; index++)
            _ = ListenAsync(verify, notify, report, lifetime.Token);
    }

    private async Task ListenAsync(Func<int, bool> verify, Action<JsonElement> notify, Action<string> report,
        CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            bool connected = false;
            try
            {
                using var pipe = new NamedPipeServerStream(Endpoint, PipeDirection.InOut, 4,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out int id) || !verify(id))
                    continue;
                connected = true;
                using var transport = new TStreamTransport(pipe, pipe, new TConfiguration());
                using var protocol = new TBinaryProtocol(transport);
                while (await transport.PeekAsync(token))
                {
                    var header = await protocol.ReadMessageBeginAsync(token);
                    if (header.Name != "OnJsonEvent" || header.Type != TMessageType.Call)
                        throw new InvalidDataException("未知的互联回调。");
                    await protocol.ReadStructBeginAsync(token);
                    var field = await protocol.ReadFieldBeginAsync(token);
                    if (field.ID != 1 || field.Type != TType.String)
                        throw new InvalidDataException("互联事件缺少内容。");
                    var message = JsonSerializer.Deserialize<JsonElement>(await protocol.ReadStringAsync(token));
                    await protocol.ReadFieldEndAsync(token);
                    if ((await protocol.ReadFieldBeginAsync(token)).Type != TType.Stop)
                        throw new InvalidDataException("互联事件包含未知字段。");
                    await protocol.ReadStructEndAsync(token);
                    await protocol.ReadMessageEndAsync(token);
                    await protocol.WriteMessageBeginAsync(new TMessage(header.Name, TMessageType.Reply, header.SeqID), token);
                    await protocol.WriteStructBeginAsync(new TStruct("OnJsonEvent_result"), token);
                    await protocol.WriteFieldStopAsync(token);
                    await protocol.WriteStructEndAsync(token);
                    await protocol.WriteMessageEndAsync(token);
                    await transport.FlushAsync(token);
                    notify(message);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error) when (error is IOException or TException or InvalidDataException or JsonException
                or KeyNotFoundException or InvalidOperationException or UnauthorizedAccessException or FormatException or OverflowException)
            {
                if (token.IsCancellationRequested) return;
                report(error.Message);
                if (!connected) return;
            }
        }
    }

    public void Dispose()
    {
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
