using System.Security.Cryptography;
using System.Text.Json;

namespace HyperFluent.Desktop;

internal sealed class ToolDownload(string method, IProgress<int> progress)
{
    private readonly TaskCompletionSource finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal string Token { get; } = RandomNumberGenerator.GetHexString(64, true);
    internal Task Completion => finished.Task;

    internal void Fail(string reason) => finished.TrySetException(new InvalidDataException(reason));

    internal void Receive(JsonElement message)
    {
        if (!message.TryGetProperty("callbackToken", out var token) || token.GetString() != Token ||
            message.GetProperty("method").GetString() != method) return;
        Accept(message.GetProperty("response"));
    }

    internal void Accept(JsonElement reply)
    {
        if (finished.Task.IsCompleted) return;
        if (reply.GetProperty("code").ToString() != "0")
        {
            Fail($"下载失败，原厂业务宿主返回 {reply.GetProperty("code")}。");
            return;
        }
        var data = reply.GetProperty("data");
        if (!data.EnumerateObject().Any()) return;
        var stage = data.GetProperty("stage");
        switch (stage.GetInt32())
        {
            case 0: progress.Report(data.GetProperty("progress").GetInt32()); break;
            case 1: finished.TrySetResult(); break;
            case 2: Fail("下载已取消。"); break;
            case 3: Fail("下载失败，请检查网络后重试。"); break;
            default: Fail($"无法识别下载阶段 {stage}。"); break;
        }
    }
}
