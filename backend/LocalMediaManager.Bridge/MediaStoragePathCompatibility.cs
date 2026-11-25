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

    public static string? ResolveExistingPath(string? path, string? currentRoot = null, bool skipOriginalPathCheck = false,
        Func<string, IReadOnlyList<string>?>? perMovieDirectoryFiles = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        string root = currentRoot ?? Environment.GetEnvironmentVariable("LMM_IMAGE_ROOT") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(root))
            return skipOriginalPathCheck || IsForeignWindowsPathOnUnix(path) ? null : File.Exists(path) ? path : null;
        string fullRoot = Path.GetFullPath(root);
        bool exists = !skipOriginalPathCheck && !IsForeignWindowsPathOnUnix(path) && File.Exists(path);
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
            return ResolvePerMovieLayout(fullRoot, normalized, perMovieDirectoryFiles) ?? (exists ? path : null);
        }
        catch (Exception) { return exists ? path : null; }
    }

    internal static (bool Found, bool NeedsExternalCheck) ResolveInInventory(
        string? path,
        string storageRoot,
        IReadOnlySet<string> allFiles,
        IReadOnlyDictionary<string, List<string>> filesByDirectory)
    {
        if (string.IsNullOrWhiteSpace(path)) return (false, false);
        string fullRoot = string.IsNullOrWhiteSpace(storageRoot)
            ? string.Empty
            : Path.GetFullPath(storageRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (!IsForeignWindowsPathOnUnix(path) && !string.IsNullOrWhiteSpace(fullRoot))
        {
            try
            {
                string full = Path.GetFullPath(path);
                if (IsUnderRoot(full, fullRoot))
                    return (allFiles.Contains(full), false);
            }
            catch (Exception) { }
        }

        string normalized = path.Replace('\\', '/');
        int marker = normalized.IndexOf(LegacyDirectory, StringComparison.OrdinalIgnoreCase);
        if (marker >= 0 && !string.IsNullOrWhiteSpace(fullRoot))
        {
            string relative = normalized[(marker + LegacyDirectory.Length)..];
            string[] segments = relative.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0 || segments.Any(segment => segment is "." or ".."))
                return (false, false);
            try
            {
                string candidate = Path.GetFullPath(Path.Combine(fullRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
                if (allFiles.Contains(candidate)) return (true, false);
                if (ResolvePerMovieLayoutInInventory(fullRoot, segments, allFiles, filesByDirectory)) return (true, false);
            }
            catch (Exception) { }
            return (false, !IsForeignWindowsPathOnUnix(path));
        }

        return (false, !IsForeignWindowsPathOnUnix(path));
    }

    private static bool ResolvePerMovieLayoutInInventory(
        string root,
        string[] segments,
        IReadOnlySet<string> allFiles,
        IReadOnlyDictionary<string, List<string>> filesByDirectory)
    {
        string file = segments[^1];
        if (string.IsNullOrWhiteSpace(file) || file is "." or "..") return false;
        string? type = TypeForDirectory(segments[0]);
        string stem = Path.GetFileNameWithoutExtension(file);
        string? code = segments.Length >= 3 && type is not null ? segments[1] : null;
        if (string.IsNullOrWhiteSpace(code))
        {
            System.Text.RegularExpressions.Match match = PerMovieFile.Match(stem);
            code = match.Success ? match.Groups["code"].Value : stem;
        }
        if (string.IsNullOrWhiteSpace(code) || code.IndexOfAny(['/', '\\']) >= 0 || code is "." or "..")
            return false;

        string directory = Path.GetFullPath(Path.Combine(root, code));
        if (!filesByDirectory.TryGetValue(directory, out List<string>? dirFiles) || dirFiles.Count == 0)
            return false;

        string exact = Path.Combine(directory, file);
        if (allFiles.Contains(exact)) return true;

        string extension = Path.GetExtension(file);
        foreach (string candidate in dirFiles)
        {
            string fileName = Path.GetFileName(candidate);
            string candExt = Path.GetExtension(fileName);
            string candStem = Path.GetFileNameWithoutExtension(fileName);
            bool matched = type switch
            {
                "Preview" when IsDigits(stem) => candStem.EndsWith($"-preview-{stem}", StringComparison.OrdinalIgnoreCase),
                "Screenshot" when IsDigits(stem) => candStem.EndsWith($"-screenshot-{stem}", StringComparison.OrdinalIgnoreCase),
                "Poster" => candStem.EndsWith("-poster", StringComparison.OrdinalIgnoreCase),
                "Fanart" => candStem.EndsWith("-fanart", StringComparison.OrdinalIgnoreCase),
                "Thumbnail" => candStem.EndsWith("-thumb", StringComparison.OrdinalIgnoreCase),
                "GeneratedCard" => candStem.EndsWith("-wallcrop", StringComparison.OrdinalIgnoreCase),
                _ => candStem.Contains(stem, StringComparison.OrdinalIgnoreCase) && candExt.Equals(extension, StringComparison.OrdinalIgnoreCase),
            };
            if (matched) return true;
        }
        return false;
    }

    private static bool IsForeignWindowsPathOnUnix(string path) =>
        !OperatingSystem.IsWindows() && path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && (path[2] == '\\' || path[2] == '/');

    // New storage writes /<root>/<movie-code>/<filename>. Old rows may still
    // point at /data/MediaStorage/Posters/<filename> or
    // /data/MediaStorage/Previews/<code>/<filename>. Derive the movie code from
    // the old path shape and find the renamed per-code file.
    private static string? ResolvePerMovieLayout(string root, string legacyPath,
        Func<string, IReadOnlyList<string>?>? perMovieDirectoryFiles = null)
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
        string exact = Path.Combine(directory, file);
        string extension = Path.GetExtension(file);

        IReadOnlyList<string>? dirFiles = perMovieDirectoryFiles is not null ? perMovieDirectoryFiles(directory) : null;
        if (perMovieDirectoryFiles is not null)
        {
            if (dirFiles is null || dirFiles.Count == 0) return null;
        }
        else
        {
            if (!Directory.Exists(directory)) return null;
            if (File.Exists(exact)) return exact;
            try
            {
                dirFiles = Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly).ToArray();
            }
            catch (Exception) { return null; }
        }

        StringComparer fileComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        string? exactMatch = dirFiles.FirstOrDefault(candidate => fileComparer.Equals(Path.GetFileName(candidate), file));
        if (exactMatch is not null) return exactMatch;

        string[] ordered = dirFiles.OrderBy(value => value, StringComparer.OrdinalIgnoreCase).ToArray();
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
            foreach (string candidate in ordered)
            {
                if (System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern, Path.GetFileName(candidate), ignoreCase: true))
                    return candidate;
            }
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
        "generatedcards" or "generatedcard" or "wallcrops" or "wallcrop" => "GeneratedCard",
        "gif" or "gifs" => "GIF",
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

    public static bool Exists(string? path, string? currentRoot = null,
        Func<string, IReadOnlyList<string>?>? perMovieDirectoryFiles = null) =>
        ResolveExistingPath(path, currentRoot, perMovieDirectoryFiles: perMovieDirectoryFiles) is not null;

    public static bool ExistsWithoutNetworkAccess(string? path, string? currentRoot = null,
        Func<string, IReadOnlyList<string>?>? perMovieDirectoryFiles = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        // Check network root BEFORE touching the filesystem!
        string root = currentRoot ?? Environment.GetEnvironmentVariable("LMM_IMAGE_ROOT") ?? string.Empty;
        bool pathIsNetwork = MetadataHealthDefinition.RequiresNetworkAccess(path);
        if (pathIsNetwork)
        {
            // If the path is a legacy /MediaStorage/ row and currentRoot is local, allow resolving under currentRoot only.
            if (string.IsNullOrWhiteSpace(root) || MetadataHealthDefinition.RequiresNetworkAccess(root)
                || path.Replace('\\', '/').IndexOf(LegacyDirectory, StringComparison.OrdinalIgnoreCase) < 0)
                return false;
        }
        string? resolved = ResolveExistingPath(path, currentRoot, skipOriginalPathCheck: pathIsNetwork, perMovieDirectoryFiles: perMovieDirectoryFiles);
        return resolved is not null && !MetadataHealthDefinition.RequiresNetworkAccess(resolved);
    }
}
