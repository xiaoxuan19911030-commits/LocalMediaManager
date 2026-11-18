namespace LocalMediaManager.Bridge;

/// <summary>
/// Resolves resource paths written before the container media-storage mount was
/// moved. The resolver is read-only: it never rewrites database rows or moves
/// files, and only accepts a path suffix below a legacy MediaStorage directory.
/// </summary>
public static class MediaStoragePathCompatibility
{
    private const string LegacyDirectory = "/MediaStorage/";
    private static readonly System.Text.RegularExpressions.Regex PerMovieFile = new(
        @"^(?<code>.+?)-(?:poster|fanart|thumb|wallcrop|preview-\d+|screenshot-\d+)$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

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
            string fullRoot = Path.GetFullPath(root);
            string candidate = Path.Combine(fullRoot, relative.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate)) return candidate;
            return ResolvePerMovieLayout(fullRoot, normalized);
        }
        catch (Exception) { return null; }
    }

    // New storage writes /<root>/<movie-code>/<filename>. Old rows may still
    // point at /data/MediaStorage/Posters/<filename> or
    // /data/MediaStorage/Previews/<code>/<filename>. Derive the movie code from
    // the well-known LMM filename suffixes and look in the per-code folder.
    private static string? ResolvePerMovieLayout(string root, string legacyPath)
    {
        string file = Path.GetFileName(legacyPath);
        if (string.IsNullOrWhiteSpace(file) || file is "." or "..") return null;
        string stem = Path.GetFileNameWithoutExtension(file);
        string? code = null;
        System.Text.RegularExpressions.Match match = PerMovieFile.Match(stem);
        if (match.Success) code = match.Groups["code"].Value;
        else if (Path.GetExtension(file).Equals(".nfo", StringComparison.OrdinalIgnoreCase)) code = stem;
        if (string.IsNullOrWhiteSpace(code)
            || code.IndexOfAny(['/', '\\']) >= 0
            || code is "." or "..") return null;
        string candidate = Path.Combine(root, code, file);
        return File.Exists(candidate) ? candidate : null;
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
