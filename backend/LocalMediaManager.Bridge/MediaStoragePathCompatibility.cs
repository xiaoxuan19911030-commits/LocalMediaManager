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

        string root = currentRoot ?? Environment.GetEnvironmentVariable("LMM_IMAGE_ROOT") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(root)) return File.Exists(path) ? path : null;
        string fullRoot = Path.GetFullPath(root);
        bool exists = File.Exists(path);
        if (exists && IsUnderRoot(path, fullRoot)) return path;

        string normalized = path.Replace('\\', '/');
        int marker = normalized.IndexOf(LegacyDirectory, StringComparison.OrdinalIgnoreCase);
        // Existing external paths that are not legacy MediaStorage rows stay
        // readable (older installations can point at another mounted root).
        if (marker < 0) return exists ? path : null;
        string relative = normalized[(marker + LegacyDirectory.Length)..];
        if (string.IsNullOrWhiteSpace(relative) || relative.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Any(segment => segment is "." or "..")) return null;
        try
        {
            // A legacy row may still have a file at its old location, but the
            // canonical file now lives in the per-movie layout. Prefer the new
            // layout; keep the old path as a last-resort fallback when it
            // genuinely exists (external/legacy roots).
            string candidate = Path.Combine(fullRoot, relative.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate)) return candidate;
            return ResolvePerMovieLayout(fullRoot, normalized) ?? (exists ? path : null);
        }
        catch (Exception) { return exists ? path : null; }
    }

    // New storage writes /<root>/<movie-code>/<filename>. Old rows may still
    // point at /data/MediaStorage/Posters/<filename> or
    // /data/MediaStorage/Previews/<code>/<filename>. Derive the movie code from
    // the old path shape and find the renamed per-code file.
    private static string? ResolvePerMovieLayout(string root, string legacyPath)
    {
        int marker = legacyPath.IndexOf(LegacyDirectory, StringComparison.OrdinalIgnoreCase);
        if (marker < 0) return null;
        string[] segments = legacyPath[(marker + LegacyDirectory.Length)..]
            .Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0) return null;
        string file = segments[^1];
        if (string.IsNullOrWhiteSpace(file) || file is "." or "..") return null;

        string? type = TypeForDirectory(segments[0]);
        string stem = Path.GetFileNameWithoutExtension(file);
        string? code = segments.Length >= 3 && type is not null
            ? segments[1]
            : null;
        if (string.IsNullOrWhiteSpace(code))
        {
            System.Text.RegularExpressions.Match match = PerMovieFile.Match(stem);
            code = match.Success ? match.Groups["code"].Value : stem;
        }
        if (string.IsNullOrWhiteSpace(code)
            || code.IndexOfAny(['/', '\\']) >= 0
            || code is "." or "..") return null;

        string directory = Path.Combine(root, code);
        if (!Directory.Exists(directory)) return null;
        string exact = Path.Combine(directory, file);
        if (File.Exists(exact)) return exact;

        string extension = Path.GetExtension(file);
        string[] patterns = type switch
        {
            "Preview" when IsDigits(stem) => [$"*-preview-{stem}{extension}", $"*-preview-{stem}.*"],
            "Screenshot" when IsDigits(stem) => [$"*-screenshot-{stem}{extension}", $"*-screenshot-{stem}.*"],
            "Poster" => [$"*-poster{extension}", "*-poster.*"],
            "Fanart" => [$"*-fanart{extension}", "*-fanart.*"],
            "Thumbnail" => [$"*-thumb{extension}", "*-thumb.*"],
            "GeneratedCard" => [$"*-wallcrop{extension}", "*-wallcrop.*"],
            _ => [$"*{stem}*{extension}"]
        };
        foreach (string pattern in patterns)
        {
            try
            {
                string? match = Directory.EnumerateFiles(directory, pattern, SearchOption.TopDirectoryOnly)
                    .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
                if (match is not null) return match;
            }
            catch (Exception) { return null; }
        }
        return null;
    }

    private static bool IsDigits(string value) => value.Length > 0 && value.All(char.IsAsciiDigit);

    private static string? TypeForDirectory(string directory) => directory.ToLowerInvariant() switch
    {
        "posters" or "poster" => "Poster",
        "fanart" or "fanarts" or "bigpic" => "Fanart",
        "previews" or "preview" or "extrapic" => "Preview",
        "screenshots" or "screenshot" => "Screenshot",
        "nfo" => "NFO",
        "thumbnails" or "thumbnail" or "thumbs" => "Thumbnail",
        "generatedcards" or "generatedcard" => "GeneratedCard",
        _ => null
    };

    private static bool IsUnderRoot(string path, string root)
    {
        try
        {
            string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string normalizedRoot = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return full.StartsWith(normalizedRoot + Path.DirectorySeparatorChar,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch (Exception) { return false; }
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
