using System.IO.Compression;
using System.Net;
using System.Text.Json;

namespace HyperFluent.Desktop;

internal sealed class InstallerPackage : IDisposable
{
    private static string OfficialUrl => ManagerRuntime.Version == ManagerRuntime.DefaultVersion
        ? "https://cdn.cnbj1.fds.api.mi-img.com/ota-packages/GBkP_XiaomiPCManager_main_6.0.2.47_7b3e0968.exe"
        : "https://cdn.cnbj1.fds.api.mi-img.com/website-storage/P58_P59/APP/XiaomiPCManager/XiaomiPCManager.zip";
    private const long SizeLimit = 2L * 1024 * 1024 * 1024;
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false });
    internal static string CachePath => InstallerCache.Location(ManagerRuntime.Version);

    internal string FilePath { get; }
    internal string SourcePath { get; }
    internal string Publisher { get; }
    internal string Version { get; }
    private readonly string[] models;
    internal bool SupportsModel(string model) => models.Contains(model, StringComparer.OrdinalIgnoreCase);
    private readonly DirectoryInfo? temporary;

    private InstallerPackage(string path, JsonElement report, DirectoryInfo? directory, string? archive = null)
    {
        FilePath = path;
        SourcePath = archive ?? path;
        Publisher = report.GetProperty("publisher").GetString()!;
        Version = report.GetProperty("runtime").GetString()!;
        models = report.GetProperty("models").EnumerateArray().Select(item => item.GetString()!).ToArray();
        temporary = directory;
    }

    public void Dispose()
    {
        if (temporary == null) return;
        File.Delete(FilePath);
        temporary.Delete();
    }

    internal static async Task<InstallerPackage> OpenAsync(string? source, IProgress<(string Label, int? Percent)> progress,
        CancellationToken token)
    {
        async Task<JsonElement> Inspect(string path)
        {
            token.ThrowIfCancellationRequested();
            progress.Report(("正在验证小米签名、版本和组件清单", null));
            var report = await ManagerRuntime.InspectAsync(path, token);
            string version = report.GetProperty("runtime").GetString()!;
            if (report.GetProperty("adapter").ValueKind == JsonValueKind.Null)
                throw new InvalidDataException($"已识别小米电脑管家 {version}，但尚未适配。请选择 {ManagerRuntime.Version}。未安装任何组件。");
            if (version != ManagerRuntime.Version)
                throw new InvalidDataException($"此安装包为 {version}，与当前选择的 {ManagerRuntime.Version} 不符。未安装任何组件。");
            return report;
        }

        if (source != null && Path.GetExtension(source).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            return new InstallerPackage(source, await Inspect(source), null);
        if (source != null && !Path.GetExtension(source).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请选择小米电脑管家 EXE 或 ZIP 安装包。");
        if (source == null && File.Exists(CachePath))
            throw new IOException($"下载目录中已有同名安装包，请先选择该文件，或移走后再下载。\n{CachePath}");

        token.ThrowIfCancellationRequested();
        var directory = Directory.CreateTempSubdirectory("HyperFluent-Installer-");
        string path = Path.Combine(directory.FullName, "XiaomiPCManager.exe");
        bool keepTemporary = false;
        try
        {
            bool direct = source == null && OfficialUrl.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
            using (var archive = source == null
                ? new FileStream(direct ? path : Path.Combine(directory.FullName, "download.zip"), FileMode.CreateNew, FileAccess.ReadWrite,
                    FileShare.None, 81920, direct ? FileOptions.Asynchronous : FileOptions.DeleteOnClose | FileOptions.Asynchronous)
                : File.OpenRead(source))
            {
                if (source == null)
                {
                    progress.Report(("正在连接小米官方下载服务器", null));
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeout.CancelAfter(TimeSpan.FromMinutes(15));
                    try
                    {
                        using var response = await Client.GetAsync(OfficialUrl, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                        if (response.StatusCode != HttpStatusCode.OK)
                            throw new IOException($"小米官方下载返回 HTTP {(int)response.StatusCode}，可改用本地安装包。");
                        using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
                        await CopyPackage(input, archive, response.Content.Headers.ContentLength, "正在下载小米电脑管家", progress, timeout.Token);
                    }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested)
                    {
                        throw new TimeoutException("下载小米电脑管家超时，请检查网络或选择本地安装包。");
                    }
                }
                if (!direct)
                {
                    archive.Position = 0;
                    using var zip = new ZipArchive(archive, ZipArchiveMode.Read);
                    var candidates = zip.Entries.Where(entry => entry.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                    if (candidates.Length != 1)
                        throw new InvalidDataException("ZIP 中应只有一个 EXE 安装包。请解压后选择需要的原始 EXE。");
                    using var installer = candidates[0].Open();
                    await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
                    await CopyPackage(installer, output, candidates[0].Length, "正在提取安装包", progress, token);
                }
            }
            var report = await Inspect(path);
            token.ThrowIfCancellationRequested();
            if (source == null)
            {
                InstallerCache.StoreDownload(path, ManagerRuntime.Version);
                return new InstallerPackage(CachePath, report, null);
            }
            var package = new InstallerPackage(path, report, directory, source);
            keepTemporary = true;
            return package;
        }
        finally
        {
            if (!keepTemporary)
            {
                File.Delete(path);
                directory.Delete();
            }
        }
    }

    internal static async Task CopyPackage(Stream input, Stream output, long? length, string label,
        IProgress<(string Label, int? Percent)> progress, CancellationToken token)
    {
        if (length is <= 0 or > SizeLimit) throw new InvalidDataException("安装包不能为空或超过 2 GiB。");
        var buffer = new byte[131072];
        long written = 0;
        int? previous = -1;
        int count;
        while ((count = await input.ReadAsync(buffer, token)) != 0)
        {
            written += count;
            if (written > SizeLimit || written > length) throw new InvalidDataException("安装包超过允许的大小。");
            await output.WriteAsync(buffer.AsMemory(0, count), token);
            int? percent = (int?)(written * 100 / length);
            if (percent != previous) progress.Report((label, percent));
            previous = percent;
        }
        if (length.HasValue && written != length) throw new InvalidDataException("安装包不完整，请重新获取。");
    }
}
