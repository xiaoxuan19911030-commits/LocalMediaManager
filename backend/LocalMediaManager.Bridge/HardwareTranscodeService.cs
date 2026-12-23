using System.Collections.Concurrent;
using System.Diagnostics;

namespace LocalMediaManager.Bridge;

public sealed record HardwareTranscodeStatusDto(
    bool Available,
    string Backend,
    string? DevicePath,
    string Mode,
    string Summary);

/// <summary>
/// Detects Linux VAAPI (Intel / AMD iGPU) hardware H.264 transcoding readiness via real FFmpeg probe.
/// Never fails on machines without /dev/dri: gracefully degrades to CPU software transcoding.
/// </summary>
public sealed class HardwareTranscodeService(
    FfmpegLocator locator,
    FfmpegPluginSettingsService pluginSettings,
    PlaybackSettingsService? playbackSettings = null)
{
    private sealed record CachedProbe(bool Available, string? DevicePath, string Detail, DateTimeOffset CheckedAtUtc);

    private readonly ConcurrentDictionary<string, CachedProbe> probeCache = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim probeGate = new(1, 1);
    private static readonly TimeSpan FailureRetryTtl = TimeSpan.FromMinutes(3);

    public async Task<string?> ResolveActiveVaapiDeviceAsync(string? ffmpegPath, CancellationToken token = default)
    {
        string mode = await ReadModeAsync(token).ConfigureAwait(false);
        if (string.Equals(mode, "off", StringComparison.OrdinalIgnoreCase))
            return null;
        if (!OperatingSystem.IsLinux())
            return null;
        if (string.IsNullOrWhiteSpace(ffmpegPath))
            ffmpegPath = await ResolveFfmpegPathAsync(token).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(ffmpegPath))
            return null;

        CachedProbe probe = await ProbeLinuxVaapiAsync(ffmpegPath, token).ConfigureAwait(false);
        return probe.Available ? probe.DevicePath : null;
    }

    public async Task<HardwareTranscodeStatusDto> GetStatusAsync(CancellationToken token = default)
    {
        string mode = await ReadModeAsync(token).ConfigureAwait(false);
        if (string.Equals(mode, "off", StringComparison.OrdinalIgnoreCase))
            return new(false, "software", null, "off", "已在播放器设置中手动关闭硬件加速（仅使用 CPU 软解转码）");

        if (!OperatingSystem.IsLinux())
            return new(false, "software", null, "auto", "当前非 Linux/NAS 容器环境，兼容转码自动使用 CPU 软解");

        string? ffmpegPath = await ResolveFfmpegPathAsync(token).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(ffmpegPath))
            return new(false, "software", null, "auto", "未检测到 FFmpeg，暂无法探测 VAAPI 核显加速");

        CachedProbe probe = await ProbeLinuxVaapiAsync(ffmpegPath, token).ConfigureAwait(false);
        return new(
            probe.Available,
            probe.Available ? "vaapi" : "software",
            probe.DevicePath,
            "auto",
            probe.Detail);
    }

    public void InvalidateCache() => probeCache.Clear();

    private async Task<string> ReadModeAsync(CancellationToken token)
    {
        if (playbackSettings is null) return "auto";
        try {
            PlaybackSettingsDto dto = await playbackSettings.ReadAsync(token).ConfigureAwait(false);
            return NormalizeMode(dto.HardwareTranscodeMode);
        } catch (OperationCanceledException) {
            throw;
        } catch {
            return "auto";
        }
    }

    private async Task<string?> ResolveFfmpegPathAsync(CancellationToken token)
    {
        string? configured = null;
        try {
            FfmpegPluginSettingsDto dto = await pluginSettings.ReadAsync(token).ConfigureAwait(false);
            configured = dto.ExecutablePath;
        } catch (OperationCanceledException) {
            throw;
        } catch {
            // Fall back to default locator discovery.
        }
        FfmpegLookupResult lookup = locator.Locate(configured);
        return lookup.Found && !string.IsNullOrWhiteSpace(lookup.Path) ? lookup.Path : null;
    }

    private async Task<CachedProbe> ProbeLinuxVaapiAsync(string ffmpegPath, CancellationToken token)
    {
        string? device = DiscoverRenderDevice();
        string cacheKey = $"{ffmpegPath}|{device ?? "none"}";
        if (probeCache.TryGetValue(cacheKey, out CachedProbe? hit)
            && (hit.Available || DateTimeOffset.UtcNow - hit.CheckedAtUtc < FailureRetryTtl))
            return hit;

        await probeGate.WaitAsync(token).ConfigureAwait(false);
        try {
            if (probeCache.TryGetValue(cacheKey, out CachedProbe? secondHit)
                && (secondHit.Available || DateTimeOffset.UtcNow - secondHit.CheckedAtUtc < FailureRetryTtl))
                return secondHit;

            CachedProbe measured = await RunRealVaapiProbeAsync(ffmpegPath, device, token).ConfigureAwait(false);
            probeCache[cacheKey] = measured;
            return measured;
        } finally {
            probeGate.Release();
        }
    }

    internal static string? DiscoverRenderDevice(string? driRoot = null)
    {
        string? envOverride = Environment.GetEnvironmentVariable("LMM_VAAPI_DEVICE")?.Trim();
        if (!string.IsNullOrWhiteSpace(envOverride) && File.Exists(envOverride))
            return envOverride;

        string root = string.IsNullOrWhiteSpace(driRoot) ? "/dev/dri" : driRoot;
        if (!Directory.Exists(root))
            return null;

        try {
            return Directory.EnumerateFileSystemEntries(root, "renderD*")
                .OrderBy(path => path, StringComparer.Ordinal)
                .FirstOrDefault();
        } catch {
            return null;
        }
    }

    private static async Task<CachedProbe> RunRealVaapiProbeAsync(string ffmpegPath, string? device, CancellationToken token)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (string.IsNullOrWhiteSpace(device))
            return new(false, null, "未检测到 /dev/dri 核显渲染节点，自动使用 CPU 软解转码", now);

        try {
            using FileStream _ = new(device, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        } catch (UnauthorizedAccessException) {
            return new(false, device, $"检测到 {device} 但容器缺少读写权限，已自动回退 CPU 软解", now);
        } catch (Exception ex) when (ex is IOException) {
            return new(false, device, $"无法打开核显节点 {device}（{ex.Message}），已自动回退 CPU 软解", now);
        }

        // Run a fast 128x128 0.1s h264_vaapi encode smoke probe to guarantee driver + hardware support.
        var psi = new ProcessStartInfo {
            FileName = ffmpegPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string arg in BuildVaapiProbeArguments(device))
            psi.ArgumentList.Add(arg);

        try {
            using Process? proc = Process.Start(psi);
            if (proc is null)
                return new(false, device, "无法启动 FFmpeg 进行 VAAPI 探测，已自动回退 CPU 软解", now);
            try { proc.StandardInput.Close(); } catch { }
            Task<string> stderrTask = proc.StandardError.ReadToEndAsync(CancellationToken.None);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(6));
            try {
                await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            } catch (OperationCanceledException) when (!token.IsCancellationRequested) {
                TryKillProcess(proc);
                await DrainTaskQuietlyAsync(stderrTask).ConfigureAwait(false);
                return new(false, device, $"VAAPI 核显探测超时（{device}），已自动回退 CPU 软解", now);
            } catch (OperationCanceledException) {
                TryKillProcess(proc);
                await DrainTaskQuietlyAsync(stderrTask).ConfigureAwait(false);
                throw;
            }
            string err = await DrainTaskQuietlyAsync(stderrTask).ConfigureAwait(false);
            if (proc.ExitCode == 0)
                return new(true, device, $"VAAPI 核显硬编已启用（{device}，Intel / AMD 硬件加速）", now);

            string firstLine = err.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? $"exit {proc.ExitCode}";
            if (firstLine.Length > 100) firstLine = firstLine[..100] + "…";
            return new(false, device, $"检测到 {device} 但 VAAPI 驱动探测未通过（{firstLine}），已自动回退 CPU 软解", now);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            return new(false, device, $"VAAPI 探测异常（{ex.Message}），已自动回退 CPU 软解", now);
        }
    }

    private static void TryKillProcess(Process proc)
    {
        try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
    }

    private static async Task<string> DrainTaskQuietlyAsync(Task<string> task)
    {
        try {
            return (await task.WaitAsync(TimeSpan.FromSeconds(1), CancellationToken.None).ConfigureAwait(false)).Trim();
        } catch {
            return "";
        }
    }

    internal static string[] BuildVaapiProbeArguments(string device) =>
    [
        "-hide_banner",
        "-loglevel", "error",
        "-init_hw_device", $"vaapi=va:{device}",
        "-filter_hw_device", "va",
        "-f", "lavfi",
        "-i", "color=c=black:s=128x128:d=0.1",
        "-vf", "format=nv12,hwupload",
        "-c:v", "h264_vaapi",
        "-f", "null",
        "-",
    ];

    public async Task<bool> ShouldCapSoftwareTo720pAsync(CancellationToken token = default)
    {
        if (playbackSettings is null) return false;
        try {
            PlaybackSettingsDto dto = await playbackSettings.ReadAsync(token).ConfigureAwait(false);
            return string.Equals(NormalizeSoftwareResolution(dto.SoftwareTranscodeResolution), "720p", StringComparison.Ordinal);
        } catch (OperationCanceledException) {
            throw;
        } catch {
            return false;
        }
    }

    public static string NormalizeMode(string? mode) =>
        string.Equals(mode?.Trim(), "off", StringComparison.OrdinalIgnoreCase) ? "off" : "auto";

    public static string NormalizeSoftwareResolution(string? resolution) =>
        string.Equals(resolution?.Trim(), "720p", StringComparison.OrdinalIgnoreCase) ? "720p" : "original";
}
