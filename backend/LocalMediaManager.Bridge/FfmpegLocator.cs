using System.Diagnostics;

namespace LocalMediaManager.Bridge;

public sealed record FfmpegLookupResult(bool Found, string? Path, string Source, string Message);
public sealed record FfmpegToolStatusDto(bool Found, string? Path, string? ProbePath, string Source,
    string? Version, string? ProbeVersion, string PluginDirectory, string Message);

public sealed class FfmpegLocator
{
    private readonly string appRoot;
    private readonly string? dataPluginDirectory;
    private readonly bool searchEnvironmentPath;

    public FfmpegLocator(string databasePath, string appRoot)
        : this(databasePath, appRoot, searchEnvironmentPath: true)
    {
    }

    internal FfmpegLocator(string databasePath, string appRoot, bool searchEnvironmentPath)
    {
        this.appRoot = appRoot;
        this.searchEnvironmentPath = searchEnvironmentPath;
        dataPluginDirectory = ResolveDataPluginDirectory(databasePath);
    }

    public string PluginDirectory => Path.Combine(ResolveInstallRoot(appRoot), "plugins", "ffmpeg");

    public string ResolveWritablePluginDirectory()
    {
        if (TryEnsureWritableDirectory(PluginDirectory))
            return PluginDirectory;
        if (!string.IsNullOrWhiteSpace(dataPluginDirectory) && TryEnsureWritableDirectory(dataPluginDirectory))
            return dataPluginDirectory;
        return PluginDirectory;
    }

    private static bool TryEnsureWritableDirectory(string directory)
    {
        try {
            Directory.CreateDirectory(directory);
            string probe = Path.Combine(directory, $".lmm-write-probe-{Guid.NewGuid():N}");
            using (FileStream fs = File.Create(probe)) { fs.WriteByte(1); }
            File.Delete(probe);
            return true;
        } catch {
            return false;
        }
    }

    public FfmpegLookupResult Locate(string? configuredExecutablePath = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredExecutablePath)) {
            string configured = configuredExecutablePath.Trim();
            if (File.Exists(configured))
                return new(true, configured, "插件设置", "使用插件设置中指定的 FFmpeg。");
        }
        foreach ((string source, string? candidate) in Candidates()) {
            if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate))
                return new(true, candidate, source, $"FFmpeg 已找到：{source}");
        }
        return new(false, null, "Missing", "未检测到 FFmpeg。视频自动截图与预览图功能已默认关闭；如需启用，请下载 ffmpeg.exe 和 ffprobe.exe 放入 plugins\\ffmpeg，或在设置中指定 ffmpeg.exe 路径后重新检测。");
    }

    public string? LocateProbe(string? configuredExecutablePath = null)
    {
        string probeExecutable = OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe";
        if (!string.IsNullOrWhiteSpace(configuredExecutablePath)) {
            string? directory = Path.GetDirectoryName(configuredExecutablePath.Trim());
            if (!string.IsNullOrWhiteSpace(directory)) {
                string siblingProbe = Path.Combine(directory, probeExecutable);
                if (File.Exists(siblingProbe))
                    return siblingProbe;
            }
        }
        return Candidates(probeExecutable)
            .Select(item => item.Path)
            .FirstOrDefault(path => !string.IsNullOrWhiteSpace(path) && File.Exists(path));
    }

    public FfmpegToolStatusDto Status(string? configuredExecutablePath = null)
    {
        try { Directory.CreateDirectory(PluginDirectory); } catch { }
        FfmpegLookupResult ffmpeg = Locate(configuredExecutablePath);
        string? probe = LocateProbe(configuredExecutablePath);
        string message = !ffmpeg.Found
            ? ffmpeg.Message
            : probe is not null
                ? "FFmpeg 截图工具已就绪。"
                : "已检测到 FFmpeg，但未找到 ffprobe（视频时长读取将降级）。";
        return new(
            ffmpeg.Found,
            ffmpeg.Path,
            probe,
            ffmpeg.Source,
            ffmpeg.Found && ffmpeg.Path is not null ? ReadVersion(ffmpeg.Path) : null,
            probe is not null ? ReadVersion(probe) : null,
            PluginDirectory,
            message);
    }

    private IEnumerable<(string Source, string? Path)> Candidates() => Candidates(OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg");

    private IEnumerable<(string Source, string? Path)> Candidates(string executable)
    {
        yield return ("插件目录", Path.Combine(PluginDirectory, executable));
        if (!string.IsNullOrWhiteSpace(dataPluginDirectory)
            && !string.Equals(dataPluginDirectory, PluginDirectory, StringComparison.OrdinalIgnoreCase))
            yield return ("数据插件目录", Path.Combine(dataPluginDirectory, executable));
        if (!searchEnvironmentPath) yield break;
        foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)) {
            if (!string.IsNullOrWhiteSpace(folder))
                yield return ("PATH", Path.Combine(folder.Trim(), executable));
        }
    }

    private static string? ResolveDataPluginDirectory(string databasePath)
    {
        if (string.IsNullOrWhiteSpace(databasePath)) return null;
        try {
            string fullDb = Path.GetFullPath(databasePath);
            DirectoryInfo? dbDir = Directory.GetParent(fullDb);
            if (dbDir is null) return null;
            string root = dbDir.Name.Equals("data", StringComparison.OrdinalIgnoreCase) && dbDir.Parent is not null
                ? dbDir.Parent.FullName
                : dbDir.FullName;
            return Path.Combine(root, "plugins", "ffmpeg");
        } catch {
            return null;
        }
    }

    private static string ResolveInstallRoot(string baseDirectory)
    {
        string current = Path.GetFullPath(baseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        DirectoryInfo? directory = new(current);
        if (directory.Name.Equals("bridge", StringComparison.OrdinalIgnoreCase)
            && directory.Parent?.Name.Equals("resources", StringComparison.OrdinalIgnoreCase) == true
            && directory.Parent.Parent is not null)
            return directory.Parent.Parent.FullName;
        if (directory.Name.Equals("resources", StringComparison.OrdinalIgnoreCase) && directory.Parent is not null)
            return directory.Parent.FullName;
        return current;
    }

    private static string? ReadVersion(string executable)
    {
        try {
            using var process = Process.Start(new ProcessStartInfo {
                FileName = executable,
                ArgumentList = { "-version" },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (process is null) return null;
            string line = process.StandardOutput.ReadLine() ?? process.StandardError.ReadLine() ?? "";
            if (!process.WaitForExit(2000)) {
                try { process.Kill(); } catch { }
            }
            return string.IsNullOrWhiteSpace(line) ? null : line.Trim();
        }
        catch {
            return null;
        }
    }
}
