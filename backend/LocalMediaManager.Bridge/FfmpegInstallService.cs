using System.IO.Compression;
using System.Net.Http.Headers;

namespace LocalMediaManager.Bridge;

public sealed record FfmpegInstallResultDto(
    FfmpegToolStatusDto Status,
    FfmpegPluginSettingsDto Settings,
    string InstalledDirectory,
    string Message);

public sealed class FfmpegInstallService(
    FfmpegLocator ffmpegLocator,
    FfmpegPluginSettingsService ffmpegSettings,
    MetadataProviderSettingsService metadataSettings,
    Func<ProviderNetworkSettingsDto, HttpClient>? clientFactory = null,
    bool allowNonWindowsForTests = false)
{
    public const string OfficialWindowsEssentialsZipUrl = "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip";
    private const long MaximumArchiveBytes = 350L * 1024 * 1024;
    private readonly SemaphoreSlim installLock = new(1, 1);

    internal static bool IsRunningInContainer() =>
        File.Exists("/.dockerenv")
        || string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase);

    public async Task<FfmpegInstallResultDto> InstallWindowsAsync(
        string? downloadUrl = null,
        CancellationToken cancellationToken = default)
    {
        if (!allowNonWindowsForTests && (!OperatingSystem.IsWindows() || IsRunningInContainer()))
            throw new InvalidOperationException("仅 Windows 桌面端本机模式支持一键下载配置 FFmpeg。");

        if (!await installLock.WaitAsync(0, cancellationToken))
            throw new InvalidOperationException("FFmpeg 正在下载安装中，请稍候。");

        string targetDirectory = ffmpegLocator.ResolveWritablePluginDirectory();
        string tempZip = Path.Combine(Path.GetTempPath(), $"lmm-ffmpeg-{Guid.NewGuid():N}.zip");
        string ffmpegTemp = Path.Combine(targetDirectory, $"ffmpeg.exe.tmp-{Guid.NewGuid():N}");
        string ffprobeTemp = Path.Combine(targetDirectory, $"ffprobe.exe.tmp-{Guid.NewGuid():N}");
        try {
            ProviderNetworkSettingsDto network = ProviderNetworkSettingsDto.Default;
            try { network = await metadataSettings.ReadNetworkAsync(); }
            catch { network = ProviderNetworkSettingsDto.Default; }

            string sourceUrl = string.IsNullOrWhiteSpace(downloadUrl) ? OfficialWindowsEssentialsZipUrl : downloadUrl.Trim();
            using HttpClient client = clientFactory is not null
                ? clientFactory(network)
                : new HttpClient(ProviderHttpClients.CreateSocketsHandler(network, allowAutoRedirect: true), disposeHandler: true);
            client.Timeout = TimeSpan.FromMinutes(3);
            client.DefaultRequestHeaders.UserAgent.Clear();
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("LocalMediaManager", ProductVersion.Current));

            using (HttpResponseMessage response = await client.GetAsync(sourceUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)) {
                if (!response.IsSuccessStatusCode)
                    throw new HttpRequestException($"下载 FFmpeg 失败：HTTP {(int)response.StatusCode}");
                if (response.Content.Headers.ContentLength is long contentLength && contentLength > MaximumArchiveBytes)
                    throw new InvalidDataException("FFmpeg 安装包体积超出安全上限。");

                await using Stream remoteStream = await response.Content.ReadAsStreamAsync(cancellationToken);
                await using FileStream zipStream = new(tempZip, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                byte[] buffer = new byte[81920];
                long totalBytes = 0;
                int read;
                while ((read = await remoteStream.ReadAsync(buffer, cancellationToken)) > 0) {
                    totalBytes += read;
                    if (totalBytes > MaximumArchiveBytes)
                        throw new InvalidDataException("FFmpeg 安装包体积超出安全上限。");
                    await zipStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }
            }

            Directory.CreateDirectory(targetDirectory);
            using (ZipArchive archive = ZipFile.OpenRead(tempZip)) {
                ZipArchiveEntry? ffmpegEntry = FindExecutableEntry(archive, "ffmpeg.exe");
                if (ffmpegEntry is null)
                    throw new InvalidDataException("下载的压缩包中未找到 ffmpeg.exe。");

                await ExtractEntryToFileAsync(ffmpegEntry, ffmpegTemp, cancellationToken);
                ZipArchiveEntry? ffprobeEntry = FindExecutableEntry(archive, "ffprobe.exe");
                if (ffprobeEntry is not null)
                    await ExtractEntryToFileAsync(ffprobeEntry, ffprobeTemp, cancellationToken);
            }

            string ffmpegTarget = Path.Combine(targetDirectory, "ffmpeg.exe");
            File.Move(ffmpegTemp, ffmpegTarget, overwrite: true);
            if (File.Exists(ffprobeTemp)) {
                string ffprobeTarget = Path.Combine(targetDirectory, "ffprobe.exe");
                File.Move(ffprobeTemp, ffprobeTarget, overwrite: true);
            }

            FfmpegPluginSettingsDto current = await ffmpegSettings.ReadAsync(cancellationToken);
            string nextExe = !string.IsNullOrWhiteSpace(current.ExecutablePath) && File.Exists(current.ExecutablePath.Trim())
                ? current.ExecutablePath
                : string.Empty;
            FfmpegPluginSettingsDto saved = await ffmpegSettings.SaveAsync(
                current with { Enabled = true, ExecutablePath = nextExe },
                cancellationToken);
            FfmpegToolStatusDto status = ffmpegLocator.Status(saved.ExecutablePath);
            if (!status.Found)
                throw new InvalidOperationException("FFmpeg 已写入插件目录，但未能通过校验检测。");

            return new(status, saved, targetDirectory, "FFmpeg 下载并配置完成，已自动启用。");
        } finally {
            TryDeleteFile(tempZip);
            TryDeleteFile(ffmpegTemp);
            TryDeleteFile(ffprobeTemp);
            installLock.Release();
        }
    }

    private static ZipArchiveEntry? FindExecutableEntry(ZipArchive archive, string fileName) =>
        archive.Entries.FirstOrDefault(entry =>
            !string.IsNullOrWhiteSpace(entry.Name)
            && !entry.FullName.EndsWith('/')
            && !entry.FullName.EndsWith('\\')
            && string.Equals(Path.GetFileName(entry.FullName), fileName, StringComparison.OrdinalIgnoreCase));

    private static async Task ExtractEntryToFileAsync(ZipArchiveEntry entry, string tempOutputPath, CancellationToken cancellationToken)
    {
        await using Stream entryStream = entry.Open();
        await using FileStream output = new(tempOutputPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await entryStream.CopyToAsync(output, cancellationToken);
        await output.FlushAsync(cancellationToken);
        if (output.Length == 0)
            throw new InvalidDataException($"提取的 {entry.Name} 文件为空。");
    }

    private static void TryDeleteFile(string path)
    {
        try {
            if (File.Exists(path)) File.Delete(path);
        } catch { }
    }
}
