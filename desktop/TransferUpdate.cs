using System.Text.Json;

namespace HyperFluent.Desktop;

internal readonly record struct TransferProgress(long Current, long Total)
{
    internal double Fraction => (double)Current / Total;

    internal static TransferProgress? Read(JsonElement data)
    {
        long total = data.GetProperty("totalProgress").GetInt64();
        return total > 0 ? new(Math.Clamp(data.GetProperty("currentProgress").GetInt64(), 0, total), total) : null;
    }
}

internal sealed class TransferFacts
{
    private readonly Dictionary<(string Device, int Task), (int? Nonce, int? Direction, string? Name, long? Total)> entries = [];

    internal void Forget((string Device, int Task) key) => entries.Remove(key);
    internal void Clear() => entries.Clear();

    internal void Observe(string method, TransferUpdate update)
    {
        var key = (update.Device, update.TaskId);
        if (method == "smartshare.midrop.event.taskCreated") Forget(key);
        if (update.Metadata == null && update.Progress == null) return;
        Read(key, update.Nonce, update.Receiving switch { true => 1, false => 0, null => null },
            update.Metadata, update.State, update.Progress);
    }

    internal (string? Name, long? Total) Read((string Device, int Task) key, int? nonce, int? direction, JsonElement? task, int? state, TransferProgress? snapshot)
    {
        var known = entries.GetValueOrDefault(key);
        if (nonce != null && known.Nonce != null && nonce != known.Nonce ||
            direction != null && known.Direction != null && direction != known.Direction)
            known = default;
        var name = task is { } info ? FileArt.FirstName(info) : null;
        long? total = snapshot?.Total ?? known.Total;
        if (total == null && task is { } metadata && (state != 12 || !string.IsNullOrWhiteSpace(name)))
            total = Size(metadata);
        var result = (Name: string.IsNullOrWhiteSpace(name) ? known.Name : name, Total: total);
        entries[key] = (nonce ?? known.Nonce, direction ?? known.Direction, result.Name, result.Total);
        return result;
    }

    internal static long? Size(JsonElement task) =>
        task.TryGetProperty("filesTotalSize", out var total) && total.GetInt64() > 0 ? total.GetInt64() : null;
}

internal sealed record TransferUpdate(string Device, int TaskId, int? State, TransferProgress? Progress, string? SourceFile,
    bool? Receiving, string? Name, int? Count, int? Error, string? Icon)
{
    internal JsonElement? Metadata { get; private init; }
    internal int? Nonce { get; private init; }

    internal static string? SingleSource(JsonElement task) =>
        task.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array &&
        files.GetArrayLength() == 1 && files[0].TryGetProperty("fileName", out var file) ? file.GetString() : null;

    internal static TransferUpdate? Parse(string method, JsonElement parameters)
    {
        int? state;
        TransferProgress? progress = null;
        string? sourceFile = null;
        bool? receiving = null;
        int? error = null;
        switch (method)
        {
            case "smartshare.midrop.event.taskCreated":
                if (!parameters.TryGetProperty("task", out var created) || created.ValueKind != JsonValueKind.Object) return null;
                parameters = created;
                sourceFile = SingleSource(created);
                state = null;
                break;
            case "smartshare.midrop.event.taskStateChanged":
                state = parameters.GetProperty("state").GetInt32();
                if (parameters.TryGetProperty("type", out var direction)) receiving = direction.GetInt32() == 1;
                break;
            case "smartshare.midrop.event.taskFailed":
                state = 6;
                if (parameters.TryGetProperty("receive", out var receive)) receiving = receive.GetBoolean();
                if (parameters.TryGetProperty("error", out var code)) error = code.GetInt32();
                break;
            case "smartshare.midrop.event.taskSucceeded":
                state = 12;
                if (parameters.TryGetProperty("task", out var task) && task.ValueKind == JsonValueKind.Object)
                    parameters = task;
                break;
            case "smartshare.midrop.event.updateProgress":
                state = null;
                progress = TransferProgress.Read(parameters);
                break;
            default:
                return null;
        }
        if (!parameters.TryGetProperty("deviceId", out var device))
            return null;
        if (parameters.TryGetProperty("taskType", out var type) && type.GetInt32() is 0 or 1)
            receiving = type.GetInt32() == 1;
        return new(device.ToString(), parameters.GetProperty("taskId").GetInt32(), state, progress, sourceFile,
            receiving, parameters.TryGetProperty("deviceName", out var name) ? name.GetString() : null,
            parameters.TryGetProperty("fileCount", out var count) ? count.GetInt32() : null, error,
            receiving == true && method == "smartshare.midrop.event.taskCreated" ? FileArt.Receive(parameters) : null)
        {
            Metadata = method is "smartshare.midrop.event.taskCreated" or "smartshare.midrop.event.taskSucceeded" ? parameters.Clone() : null,
            Nonce = parameters.TryGetProperty("nounce", out var nonce) ? nonce.GetInt32() : null
        };
    }
}
