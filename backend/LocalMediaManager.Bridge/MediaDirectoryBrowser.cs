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
    private const string Root = "/media";

    public MediaDirectoryListing List(string? requestedPath)
    {
        string? path = Normalize(requestedPath);
        if (path is null)
            throw new ArgumentException("媒体目录必须位于 /media 下。", nameof(requestedPath));
        if (string.Equals(Environment.GetEnvironmentVariable("LMM_MEDIA_AUTHORIZED"), "0", StringComparison.Ordinal))
            return new(false, path, path == Root ? "媒体文件" : Path.GetFileName(path), Array.Empty<MediaDirectoryItem>(), "当前媒体目录未授权，请先在 fnOS 应用设置中授权媒体目录。");
        if (!Directory.Exists(path))
            return new(false, path, path == Root ? "媒体文件" : Path.GetFileName(path), Array.Empty<MediaDirectoryItem>(), "当前媒体存储尚未挂载，请先在 fnOS 应用设置中配置媒体目录。");

        var directories = Directory.EnumerateDirectories(path)
            .Select(directory => new MediaDirectoryItem(Path.GetFileName(directory), ToPosix(directory)))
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
}
