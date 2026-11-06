namespace LocalMediaManager.Bridge;

/// <summary>
/// Resolves resource paths written before the container media-storage mount was
/// moved. The resolver is read-only: it never rewrites database rows or moves
/// files, and only accepts a path suffix below a legacy MediaStorage directory.
/// </summary>
public static class MediaStoragePathCompatibility
{
    private const string LegacyDirectory = "/MediaStorage/";

    public static string? ResolveExistingPath(string? path, string? currentRoot = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (File.Exists(path)) return path;

        string root = currentRoot ?? Environment.GetEnvironmentVariable("LMM_IMAGE_ROOT") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(root)) return null;
        string normalized = path.Replace('\\', '/');
        int marker = normalized.IndexOf(LegacyDirectory, StringComparison.OrdinalIgnoreCase);
        if (marker < 0) return null;
        string relative = normalized[(marker + LegacyDirectory.Length)..];
        if (string.IsNullOrWhiteSpace(relative) || relative.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Any(segment => segment is "." or "..")) return null;
        try
        {
            string candidate = Path.Combine(Path.GetFullPath(root), relative.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(candidate) ? candidate : null;
        }
        catch (Exception) { return null; }
    }

    public static bool Exists(string? path, string? currentRoot = null) => ResolveExistingPath(path, currentRoot) is not null;

    public static bool ExistsWithoutNetworkAccess(string? path, string? currentRoot = null)
    {
        string? resolved = ResolveExistingPath(path, currentRoot);
        return resolved is not null && !RequiresNetworkAccess(resolved);
    }

    private static bool RequiresNetworkAccess(string path)
    {
        try
        {
            string fullPath = Path.GetFullPath(path);
            if (fullPath.StartsWith("\\\\", StringComparison.Ordinal)) return true;
            string? root = Path.GetPathRoot(fullPath);
            return !string.IsNullOrWhiteSpace(root) && new DriveInfo(root).DriveType == DriveType.Network;
        }
        catch (Exception) { return false; }
    }
}
