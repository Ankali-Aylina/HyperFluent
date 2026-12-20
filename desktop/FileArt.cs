using System.Text.Json;

namespace HyperFluent.Desktop;

internal static class FileArt
{
    internal static string Send(string? name) => Path.GetExtension(name)?.Trim().ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp" or ".svg" or ".ico" or ".tiff" or ".tif"
            or ".raw" or ".heic" or ".heif" => "photo",
        ".avi" or ".wmv" or ".mov" or ".mkv" or ".ts" or ".mp4" or ".rmvb" or ".webm" or ".flv" or ".m4v"
            or ".3gp" or ".3gpp" or ".mpeg" => "movie",
        ".zip" or ".rar" or ".7z" or ".7zip" or ".tar" or ".gz" or ".bz2" => "archive",
        ".apk" => "apk",
        ".mp3" or ".wav" or ".wma" or ".flac" or ".voc" or ".aac" or ".m4a" or ".ogg" => "audio",
        ".exe" or ".msi" or ".com" or ".bat" or ".hta" or ".vbs" or ".scr" or ".cmd" or ".reg" or ".js" or ".ps1" => "executable",
        ".psd" => "design",
        ".pdf" => "pdf",
        ".doc" or ".docx" or ".rtf" => "document",
        ".xls" or ".xlsx" or ".csv" => "spreadsheet",
        ".ppt" or ".pptx" => "slides",
        ".txt" or ".text" or ".htm" or ".html" or ".log" or ".ini" or ".cfg" or ".json" or ".xml" or ".md" => "plainText",
        _ => "unknown"
    };

    internal static string Clipboard(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".mp4" or ".rmvb" or ".mpg" or ".mpeg" or ".rm" or ".mkv" or ".asf" or ".wmv" or ".flv" or ".avi"
            or ".mov" or ".m4v" or ".vob" => "movie",
        ".doc" or ".docx" => "document",
        ".ppt" or ".pptx" => "slides",
        ".xls" or ".xlsx" => "spreadsheet",
        ".pdf" => "pdf",
        ".txt" => "plainText",
        ".mp3" or ".wav" or ".ogg" or ".flac" => "audio",
        ".tar" or ".zip" or ".rar" or ".7z" => "archive",
        _ => "unknown"
    };

    internal static string? FirstName(JsonElement task) =>
        task.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array && files.GetArrayLength() > 0
            && files[0].TryGetProperty("fileName", out var file) ? Path.GetFileName(file.GetString()) : null;

    internal static string Receive(JsonElement task)
    {
        bool Flag(string key) => task.TryGetProperty(key, out var value) &&
            (bool.TryParse(value.ToString(), out var enabled) ? enabled : int.TryParse(value.ToString(), out int number) && number != 0);
        if (Flag("foundByLyra") || Flag("foundByLyraBroadcast") || Flag("foundByLyraService"))
        {
            int count = task.TryGetProperty("fileCount", out var total) ? total.GetInt32() : 0;
            if (count <= 0 && task.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
                count = files.GetArrayLength();
            if (count > 0) return count > 1 ? "folder" : Send(FirstName(task));
        }
        return task.TryGetProperty("deviceType", out var device) ? device.ToString() switch
        {
            "0" or "5" => "laptop",
            "2" or "4" => "tablet",
            _ => "phone"
        } : "incoming";
    }
}
