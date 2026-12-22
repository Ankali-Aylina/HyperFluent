using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HyperFluent.Desktop;

public sealed partial class MainWindow
{
    private const string ReleaseApi = "https://api.github.com/repos/xiaobaiwud12/HyperFluent/releases/";
    private static readonly HttpClient UpdateClient = new()
    {
        Timeout = TimeSpan.FromSeconds(12),
        DefaultRequestHeaders = { UserAgent = { new("HyperFluent", typeof(App).Assembly.GetName().Version!.ToString(3)) } }
    };
    private static bool InstalledApp => string.Equals(Environment.ProcessPath,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "HyperFluent", "App", "HyperFluent.Desktop.exe"),
        StringComparison.OrdinalIgnoreCase);
    private sealed record UpdateAsset(string Name, long Id, long Size, string Digest);
    private UpdateAsset? availableUpdate;
    private CancellationTokenSource? updateDownload;
    private Task updateTask = Task.CompletedTask;
    private string? downloadedUpdate;

    private async void CheckUpdateClick(object sender, RoutedEventArgs args) =>
        await CheckForUpdatesAsync(automatic: false);

    private async Task CheckForUpdatesAsync(bool automatic)
    {
        CheckUpdateButton.IsEnabled = false;
        UpdateDetails.Visibility = RevealUpdate.Visibility = Visibility.Collapsed;
        availableUpdate = null;
        downloadedUpdate = null;
        UpdateStatus.Text = "正在检查 GitHub 最新正式版…";
        try
        {
            using var response = await UpdateClient.GetAsync(ReleaseApi + "latest");
            response.EnsureSuccessStatusCode();
            using var release = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = release.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("tag_name", out var name) ||
                name.ValueKind != JsonValueKind.String || name.GetString() is not { } tag ||
                !tag.StartsWith('v') || !Version.TryParse(tag[1..], out var latest) || latest.Build < 0)
                throw new JsonException("无法识别正式版版本号。");

            if (latest <= DesktopVersion)
            {
                UpdateStatus.Text = $"暂无可用更新。GitHub 最新正式版为 {tag}。";
                return;
            }
            string format = InstalledApp ? "msi" : "zip";
            string file = $"HyperFluent-{latest}-win-x64.{format}";
            UpdateNotes.Text = root.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String
                ? body.GetString() : "";
            UpdateNotes.Visibility = string.IsNullOrWhiteSpace(UpdateNotes.Text) ? Visibility.Collapsed : Visibility.Visible;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    if (asset.ValueKind != JsonValueKind.Object || !asset.TryGetProperty("name", out var filename) ||
                        filename.ValueKind != JsonValueKind.String || !filename.ValueEquals(file) ||
                        !asset.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number ||
                        !id.TryGetInt64(out long assetId) || assetId <= 0 || !asset.TryGetProperty("size", out var size) ||
                        size.ValueKind != JsonValueKind.Number || !size.TryGetInt64(out long bytes) || bytes <= 0 ||
                        !asset.TryGetProperty("digest", out var digest) || digest.ValueKind != JsonValueKind.String ||
                        digest.GetString() is not { Length: 71 } hash || !hash.StartsWith("sha256:", StringComparison.Ordinal) ||
                        hash.AsSpan(7).ContainsAnyExcept("0123456789ABCDEFabcdef")) continue;
                    availableUpdate = new(file, assetId, bytes, hash[7..]);
                    break;
                }
            }
            UpdateVersion.Text = $"HyperFluent {tag} · 更新说明";
            UpdateDetails.Visibility = Visibility.Visible;
            DownloadUpdate.Visibility = availableUpdate == null ? Visibility.Collapsed : Visibility.Visible;
            DownloadUpdate.Content = InstalledApp ? "下载并安装" : "下载 ZIP";
            UpdateStatus.Text = availableUpdate == null ? $"未找到可校验的 {format.ToUpperInvariant()} 包，请查看「发行说明与下载」。"
                : $"发现新版本 {tag} · {format.ToUpperInvariant()} · {availableUpdate.Size / 1048576d:F1} MB";
            if (!automatic && Settings.Visibility == Visibility.Visible) RevealSection(AboutHeading);
            if (automatic && CheckUpdatesOnStart.IsOn && !quitting)
                ShowToast(null, "runtime", $"HyperFluent {tag} 已发布", "点击查看更新与下载入口。", 8, () =>
                {
                    Reopen([], false);
                    OpenSection((NavigationViewItem)Nav.SettingsItem, PageSection.About);
                });
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException)
        {
            UpdateStatus.Text = "无法连接 GitHub，请稍后重试或打开「发行说明与下载」。";
        }
        catch (JsonException)
        {
            UpdateStatus.Text = "无法识别 GitHub 发布信息，请打开「发行说明与下载」查看。";
        }
        finally { CheckUpdateButton.IsEnabled = true; }
    }

    private static async Task VerifyUpdateAsync(string path, UpdateAsset asset, CancellationToken token)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, true);
        if (file.Length != asset.Size || !Convert.ToHexString(await SHA256.HashDataAsync(file, token))
            .Equals(asset.Digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Path.GetFileName(path) == asset.Name
                ? $"已有文件校验失败，请移走同名文件后重试：{path}" : "下载文件校验失败，请重新下载。");
    }

    private async Task<string> DownloadUpdateAsync(UpdateAsset asset, CancellationToken token)
    {
        string folder = DownloadsFolder();
        string path = Path.Combine(folder, asset.Name);
        if (File.Exists(path))
        {
            UpdateStatus.Text = "正在校验下载目录中的同名文件…";
            await VerifyUpdateAsync(path, asset, token);
            return path;
        }
        using var request = new HttpRequestMessage(HttpMethod.Get, ReleaseApi + "assets/" + asset.Id);
        request.Headers.Accept.ParseAdd("application/octet-stream");
        using var response = await UpdateClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(token);
        var progress = new Progress<(string Label, int? Percent)>(step =>
        {
            if (updateDownload?.Token != token) return;
            UpdateProgress.Value = step.Percent!.Value;
            UpdateStatus.Text = $"{step.Label} · {step.Percent}%";
        });
        string partial = path + $".{Guid.NewGuid():N}.partial";
        try
        {
            await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true))
                await InstallerPackage.CopyPackage(input, output, asset.Size, "正在下载更新", progress, token);
            UpdateStatus.Text = "正在校验下载文件…";
            await VerifyUpdateAsync(partial, asset, token);
            token.ThrowIfCancellationRequested();
            File.Move(partial, path);
            return path;
        }
        finally { File.Delete(partial); }
    }

    private void CancelUpdateClick(object sender, RoutedEventArgs args) => updateDownload?.Cancel();

    private void RevealUpdateClick(object sender, RoutedEventArgs args) => _ = Execute(() =>
    {
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
            { Arguments = $"/select,\"{downloadedUpdate}\"" });
        return Task.CompletedTask;
    });

    private void DownloadUpdateClick(object sender, RoutedEventArgs args)
    {
        if (!closingTools && availableUpdate is { } asset) updateTask = RunUpdateAsync(asset);
    }

    private async Task RunUpdateAsync(UpdateAsset asset)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        using var download = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        updateDownload = download;
        DownloadUpdate.IsEnabled = CheckUpdateButton.IsEnabled = false;
        UpdateProgress.Value = 0;
        UpdateProgress.Visibility = CancelUpdate.Visibility = Visibility.Visible;
        RevealUpdate.Visibility = Visibility.Collapsed;
        UpdateStatus.Text = "正在连接 GitHub…";
        CancelUpdate.StartBringIntoView();
        try
        {
            downloadedUpdate = await DownloadUpdateAsync(asset, download.Token);
            download.Token.ThrowIfCancellationRequested();
            RevealUpdate.Visibility = Visibility.Visible;
            if (!InstalledApp)
            {
                UpdateStatus.Text = "ZIP 已保存到下载目录。请退出后解压到新目录，保留原有自定义插件。";
                DownloadUpdate.Visibility = Visibility.Collapsed;
                return;
            }
            CancelUpdate.Visibility = Visibility.Collapsed;
            DownloadUpdate.Content = "启动安装向导";
            if (manager.Listening) await RequireIdleShare();
            if (quitting || closingTools) return;
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"))
            {
                UseShellExecute = true, ArgumentList = { "/i", downloadedUpdate, "/norestart" }
            });
            UpdateStatus.Text = "已打开安装向导，开始升级时将自动退出 HyperFluent。";
        }
        catch (OperationCanceledException)
        {
            UpdateStatus.Text = download.IsCancellationRequested && !timeout.IsCancellationRequested ? "下载已取消。" : "请求超时，请重试。";
            DownloadUpdate.Content = "重新下载";
        }
        catch (HttpRequestException error)
        {
            UpdateStatus.Text = error.StatusCode is { } status ? $"下载失败（HTTP {(int)status}），请重试。" : "无法下载更新，请检查网络后重试。";
            DownloadUpdate.Content = "重新下载";
        }
        catch (Exception error) when (IsOperationError(error))
        {
            UpdateStatus.Text = error.Message;
            if (RevealUpdate.Visibility != Visibility.Visible) DownloadUpdate.Content = "重新下载";
        }
        finally
        {
            updateDownload = null;
            UpdateProgress.Visibility = CancelUpdate.Visibility = Visibility.Collapsed;
            DownloadUpdate.IsEnabled = CheckUpdateButton.IsEnabled = true;
        }
    }
}
