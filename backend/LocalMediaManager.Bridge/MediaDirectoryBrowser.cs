using System.Text.Json;

namespace LocalMediaManager.Bridge;

public sealed record MediaDirectoryItem(string Name, string Path);

public sealed record MediaDirectoryListing(
    bool Available,
    string Path,
    string Name,
    IReadOnlyList<MediaDirectoryItem> Directories,
    string? Message);

public sealed class MediaDirectoryBrowser
{
    private const string Root = "/media-roots";
    private readonly IReadOnlyDictionary<string, string> rootLabels;

    public MediaDirectoryBrowser(string? configuredMediaMounts = null)
    {
        try
        {
            rootLabels = JsonSerializer.Deserialize<Dictionary<string, string>>(configuredMediaMounts ?? "")
                ?.ToDictionary(item => item.Value, item => FriendlyRoot(item.Key), StringComparer.Ordinal)
                ?? new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch { rootLabels = new Dictionary<string, string>(StringComparer.Ordinal); }
    }

    public MediaDirectoryListing List(string? requestedPath)
    {
        string? path = Normalize(requestedPath);
        if (path is null)
            throw new ArgumentException("媒体目录必须位于 /media-roots 下。", nameof(requestedPath));
        // The environment flag is a runtime hint written into Compose. It can
        // briefly lag behind the fnOS managed authorization mount after an
        // install, restart, or lifecycle reconcile. The authoritative local
        // state for this browser is the validated host-to-container mapping
        // plus the actual directory mount. Do not hide an already authorized
        // folder merely because the stale flag still says "0".
        if (rootLabels.Count == 0)
            return new(false, path, path == Root ? "媒体文件" : Path.GetFileName(path), Array.Empty<MediaDirectoryItem>(), "当前媒体目录未授权，请先在 fnOS 应用设置中授权媒体目录。");
        if (!Directory.Exists(path))
            return new(false, path, path == Root ? "媒体文件" : Path.GetFileName(path), Array.Empty<MediaDirectoryItem>(), "当前媒体存储尚未挂载，请先在 fnOS 应用设置中配置媒体目录。");

        var directories = Directory.EnumerateDirectories(path)
            .Select(directory => new MediaDirectoryItem(
                path == Root && rootLabels.TryGetValue(ToPosix(directory), out string? label) ? label : Path.GetFileName(directory),
                ToPosix(directory)))
            .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        return new(true, path, path == Root ? "媒体文件" : Path.GetFileName(path), directories, null);
    }

    internal static string? Normalize(string? value)
    {
        string input = string.IsNullOrWhiteSpace(value) ? Root : value.Trim().Replace('\\', '/');
        if (!input.StartsWith('/') || input.Split('/', StringSplitOptions.RemoveEmptyEntries).Any(segment => segment is "." or "..")) return null;
        string path = "/" + string.Join('/', input.Split('/', StringSplitOptions.RemoveEmptyEntries));
        return path == Root || path.StartsWith(Root + "/", StringComparison.Ordinal) ? path : null;
    }

    private static string ToPosix(string path) => path.Replace('\\', '/');

    private static string FriendlyRoot(string hostPath)
    {
        string[] parts = hostPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string leaf = parts.LastOrDefault() ?? "媒体目录";
        if (parts.FirstOrDefault() is string volume && volume.StartsWith("vol", StringComparison.OrdinalIgnoreCase)
            && volume.Length > 3 && volume[3..].All(char.IsDigit))
            return parts.Length == 2
                ? $"存储空间 {volume[3..]} 根目录"
                : $"存储空间 {volume[3..]} · {leaf}";
        return leaf;
    }
}
