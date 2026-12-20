using System.IO.Compression;
using System.Security.Cryptography;

namespace HyperFluent.Desktop;

internal static class MipcPlusPackage
{
    internal const string Version = "3.0.6";
    internal static readonly string DirectoryPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs", $"MIPCPlus_v{Version}_x64");
    private const string Url = $"https://github.com/Higanoneko/MIPCPlus/releases/download/v{Version}/MIPCPlus_v{Version}_x64.zip";
    private const string ArchiveDigest = "94A6EFE43B788F199E656F4E6D89BFA658BA4D85B6BE7CCC6B956581DA8430DA";
    private const string CliDigest = "0D02C657F4D188A170F282D2C323EE0333F14F2376F6D4D79BEE59CD93B07607";
    private static readonly HttpClient Client = new();

    internal static async Task<string> PrepareAsync(IProgress<(string Label, int? Percent)> progress, CancellationToken token)
    {
        if (Directory.Exists(DirectoryPath))
        {
            progress.Report(("正在核对已下载的 MIPCPlus CLI", null));
            using var cli = File.OpenRead(Path.Combine(DirectoryPath, "MIPCPlus_CLI.exe"));
            if (Convert.ToHexString(await SHA256.HashDataAsync(cli, token)) != CliDigest)
                throw new InvalidDataException($"已有 CLI 与发布版不一致，未覆盖。请核对目录：{DirectoryPath}");
            return DirectoryPath;
        }

        progress.Report(("正在连接 GitHub Releases", null));
        using var response = await Client.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var archive = new MemoryStream();
        await InstallerPackage.CopyPackage(input, archive, 12279892, "正在下载 MIPCPlus", progress, timeout.Token);
        progress.Report(("正在校验并解压 MIPCPlus", null));
        archive.Position = 0;
        if (Convert.ToHexString(await SHA256.HashDataAsync(archive, token)) != ArchiveDigest)
            throw new InvalidDataException("MIPCPlus 下载包与发布摘要不一致，已停止解压。");
        archive.Position = 0;
        var staging = Directory.CreateDirectory(DirectoryPath + "." + Guid.NewGuid().ToString("N"));
        try
        {
            ZipFile.ExtractToDirectory(archive, staging.FullName);
            token.ThrowIfCancellationRequested();
            Directory.Move(staging.FullName, DirectoryPath);
        }
        finally
        {
            if (Directory.Exists(staging.FullName)) staging.Delete(true);
        }
        return DirectoryPath;
    }
}
