using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;

namespace LocalMediaManager.Bridge;

public sealed class CompatVideoStreamService(
    FfmpegLocator locator,
    FfmpegPluginSettingsService pluginSettings)
{
    private readonly ConcurrentDictionary<string, CancellationTokenSource> activeSessions = new(StringComparer.Ordinal);

    public static string[] BuildFfmpegArguments(string videoPath, double startSeconds, int threadCount)
    {
        if (string.IsNullOrWhiteSpace(videoPath))
            throw new ArgumentException("视频文件路径不能为空。", nameof(videoPath));

        double safeStart = double.IsFinite(startSeconds) && startSeconds > 0
            ? Math.Min(startSeconds, 86_400d)
            : 0d;
        int safeThreads = Math.Clamp(threadCount, 1, 16);

        var args = new List<string>(32);
        if (safeStart > 0.5) {
            args.Add("-ss");
            args.Add(safeStart.ToString("0.###", CultureInfo.InvariantCulture));
        }

        args.AddRange([
            "-hide_banner",
            "-loglevel", "error",
            "-fflags", "+genpts+discardcorrupt",
            "-i", videoPath,
            "-map", "0:v:0",
            "-map", "0:a:0?",
            "-sn",
            "-dn",
            "-vf", "yadif=0:-1:1,scale=trunc(iw/2)*2:trunc(ih/2)*2,format=yuv420p",
            "-fps_mode", "vfr",
            "-enc_time_base", "1/90000",
            "-video_track_timescale", "90000",
            "-c:v", "libx264",
            "-preset", "veryfast",
            "-tune", "zerolatency",
            "-bf", "0",
            "-crf", "21",
            "-g", "15",
            "-keyint_min", "15",
            "-sc_threshold", "0",
            "-threads", safeThreads.ToString(CultureInfo.InvariantCulture),
            "-c:a", "aac",
            "-ac", "2",
            "-b:a", "192k",
            "-movflags", "frag_keyframe+empty_moov+default_base_moof",
            "-f", "mp4",
            "pipe:1",
        ]);
        return [.. args];
    }

    public async Task<string?> ResolveExecutableAsync(CancellationToken token)
    {
        string? configured = null;
        try {
            FfmpegPluginSettingsDto dto = await pluginSettings.ReadAsync(token);
            configured = dto.ExecutablePath;
        } catch (OperationCanceledException) {
            throw;
        } catch {
            // Fallback cleanly to locator probe defaults if settings DB is unavailable.
        }
        FfmpegLookupResult lookup = locator.Locate(configured);
        return lookup.Found && !string.IsNullOrWhiteSpace(lookup.Path) ? lookup.Path : null;
    }

    public async Task StreamAsync(
        HttpContext context,
        string sessionKey,
        string videoPath,
        double startSeconds,
        CancellationToken requestAborted)
    {
        string? ffmpegPath = await ResolveExecutableAsync(requestAborted);
        if (ffmpegPath is null) {
            context.Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
            await context.Response.WriteAsJsonAsync(new {
                code = "FFMPEG_NOT_FOUND",
                message = "未检测到 FFmpeg，请先在「设置 → 插件」安装 FFmpeg 后再开启防抖兼容模式，或点击「外部打开」用本地播放器播放。",
            }, requestAborted);
            return;
        }

        string safeSessionKey = string.IsNullOrWhiteSpace(sessionKey) ? Guid.NewGuid().ToString("N") : sessionKey;
        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
        activeSessions.AddOrUpdate(
            safeSessionKey,
            sessionCts,
            (_, previous) => {
                try { previous.Cancel(); } catch { }
                return sessionCts;
            });

        Process? process = null;
        try {
            int threads = Math.Clamp(Math.Max(2, Environment.ProcessorCount / 2), 1, 8);
            var startInfo = new ProcessStartInfo {
                FileName = ffmpegPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (string arg in BuildFfmpegArguments(videoPath, startSeconds, threads))
                startInfo.ArgumentList.Add(arg);

            process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("未能启动 FFmpeg 兼容播放进程。");
            try { process.StandardInput.Close(); } catch { }

            Task<string> stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
            using CancellationTokenRegistration cancelReg = sessionCts.Token.Register(() => TryKillProcess(process));

            Stream stdout = process.StandardOutput.BaseStream;
            byte[] buffer = new byte[64 * 1024];
            int firstRead = await stdout.ReadAsync(buffer.AsMemory(0, buffer.Length), sessionCts.Token);
            if (firstRead == 0) {
                try { await process.WaitForExitAsync(CancellationToken.None); } catch { }
                string stderr = "";
                try { stderr = (await stderrTask).Trim(); } catch { }
                if (!context.Response.HasStarted && !sessionCts.IsCancellationRequested) {
                    context.Response.StatusCode = StatusCodes.Status502BadGateway;
                    string reason = string.IsNullOrWhiteSpace(stderr)
                        ? "防抖兼容转码未能输出视频流，请尝试使用外部播放器打开。"
                        : $"防抖兼容转码失败：{stderr.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()}";
                    await context.Response.WriteAsJsonAsync(new { code = "COMPAT_TRANSCODE_FAILED", message = reason }, CancellationToken.None);
                }
                return;
            }

            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = "video/mp4";
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers["X-LMM-Playback-Mode"] = "compat-transcode";
            context.Response.Headers["Accept-Ranges"] = "none";
            context.Response.Headers["X-Accel-Buffering"] = "no";

            await context.Response.Body.WriteAsync(buffer.AsMemory(0, firstRead), sessionCts.Token);
            await context.Response.Body.FlushAsync(sessionCts.Token);
            while (true) {
                int read = await stdout.ReadAsync(buffer.AsMemory(0, buffer.Length), sessionCts.Token);
                if (read == 0) break;
                await context.Response.Body.WriteAsync(buffer.AsMemory(0, read), sessionCts.Token);
                await context.Response.Body.FlushAsync(sessionCts.Token);
            }
        } catch (OperationCanceledException) {
            // Client aborted, seeked to a new timestamp, or switched back to original stream.
        } catch (IOException) when (sessionCts.IsCancellationRequested || requestAborted.IsCancellationRequested) {
            // Broken pipe when client closed socket.
        } finally {
            activeSessions.TryRemove(new KeyValuePair<string, CancellationTokenSource>(safeSessionKey, sessionCts));
            TryKillProcess(process);
            process?.Dispose();
        }
    }

    private static void TryKillProcess(Process? process)
    {
        if (process is null) return;
        try {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        } catch {
            // Ignore races with already-exited child processes.
        }
    }
}
