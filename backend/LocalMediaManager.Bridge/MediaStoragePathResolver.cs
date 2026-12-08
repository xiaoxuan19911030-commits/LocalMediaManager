using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record MediaStorageMovie(long Id, string Code, string? Title);
public sealed record MediaStorageResourcePath(string ResourceType, string Directory, string MovieFolder, string FileName, string FullPath);
public sealed record MediaStorageAvailability(string RootPath, bool Available, string? Error);

public static class MetadataNamingPolicy
{
    public const string Current = UpperCaseMovieNumber;
    public const string UpperCaseMovieNumber = nameof(UpperCaseMovieNumber);

    public static string NormalizeMovieNumber(string? value, long movieId)
    {
        string number = string.IsNullOrWhiteSpace(value) ? $"movie-{movieId}" : value.Trim();
        return number.ToUpperInvariant();
    }

    public static string NormalizeMovieNumberOrEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : NormalizeMovieNumber(value, 0);
}

public sealed class MediaStoragePathResolver(string databasePath, string installRoot, string? runtimeRootOverride = null)
{
    internal string DatabasePath => databasePath;
    public async Task<MediaStorageResourcePath> ResolveForLocalMovieAsync(
        long movieId,
        string resourceType,
        string extension,
        int? index = null,
        CancellationToken cancellationToken = default)
    {
        string normalizedType = NormalizeResourceType(resourceType);
        if (normalizedType is not ("Poster" or "Screenshot"))
            throw new ArgumentException("Local media resources currently support Poster and Screenshot only.", nameof(resourceType));
        MediaStorageSettingsDto settings = await GetSettingsAsync(cancellationToken);
        string stableId = movieId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string normalizedExtension = NormalizeExtension(extension);
        string movieFolder = stableId;
        string fileName = ResourceFileName(normalizedType, stableId, normalizedExtension, index, null);
        string fullPath = Path.Combine(settings.RootPath, movieFolder, fileName);
        return new(normalizedType, movieFolder, movieFolder, fileName, fullPath);
    }

    public async Task<MediaStorageAvailability> AvailabilityAsync(CancellationToken token = default)
    {
        MediaStorageSettingsDto settings = await GetSettingsAsync(token);
        try { string root = Path.GetFullPath(settings.RootPath); bool available = Directory.Exists(root); return new(root, available, available ? null : "Configured media storage directory is unavailable."); }
        catch (Exception error) { return new(settings.RootPath, false, error.Message); }
    }
    public async Task<MediaStorageResourcePath> ResolveForMovieAsync(
        long movieId,
        string resourceType,
        string extension,
        int? index = null,
        string? uniqueSuffix = null,
        CancellationToken cancellationToken = default)
    {
        MediaStorageMovie movie = await ReadMovieAsync(movieId, cancellationToken);
        return await ResolveForMovieAsync(movie, resourceType, extension, index, uniqueSuffix, cancellationToken);
    }

    public async Task<MediaStorageResourcePath> ResolveForMovieAsync(
        MediaStorageMovie movie,
        string resourceType,
        string extension,
        int? index = null,
        string? uniqueSuffix = null,
        CancellationToken cancellationToken = default)
    {
        MediaStorageSettingsDto settings = await GetSettingsAsync(cancellationToken);
        return ResolveForMovie(settings, movie, resourceType, extension, index, uniqueSuffix);
    }

    public MediaStorageResourcePath ResolveForMovie(
        MediaStorageSettingsDto settings,
        MediaStorageMovie movie,
        string resourceType,
        string extension,
        int? index = null,
        string? uniqueSuffix = null)
    {
        string normalizedType = NormalizeResourceType(resourceType);
        string movieNumber = SafePathSegment(MetadataNamingPolicy.NormalizeMovieNumber(movie.Code, movie.Id));
        string normalizedExtension = NormalizeExtension(extension);
        string movieFolder = movieNumber;
        string fileName = ResourceFileName(normalizedType, movieNumber, normalizedExtension, index, uniqueSuffix);
        string fullPath = Path.Combine(settings.RootPath, movieFolder, fileName);
        return new(normalizedType, movieFolder, movieFolder, fileName, fullPath);
    }

    public async Task<MediaStorageResourcePath> ResolveForActorAvatarAsync(
        long actorId,
        string actorName,
        string extension,
        string? uniqueSuffix = null,
        CancellationToken cancellationToken = default)
    {
        MediaStorageSettingsDto settings = await GetSettingsAsync(cancellationToken);
        string safeName = SafePathSegment(actorName);
        string suffix = string.IsNullOrWhiteSpace(uniqueSuffix) ? "" : "-" + SafePathSegment(uniqueSuffix);
        string fileName = $"{actorId}_{safeName}{suffix}{NormalizeExtension(extension)}";
        string fullPath = Path.Combine(settings.RootPath, "Actresses", fileName);
        return new("ActorAvatar", "Actresses", "Actresses", fileName, fullPath);
    }

    public void EnsureDirectoryForWrite(string resourcePath)
    {
        string? directory = Path.GetDirectoryName(resourcePath);
        if (string.IsNullOrWhiteSpace(directory)) throw new ArgumentException("Media resource target directory is invalid.", nameof(resourcePath));
        Directory.CreateDirectory(directory);
    }

    public async Task<string> TemporaryRootAsync(CancellationToken cancellationToken = default)
    {
        MediaStorageSettingsDto settings = await GetSettingsAsync(cancellationToken);
        string path = Path.Combine(settings.RootPath, ".lmm-temp", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    public async Task<string> ResolveSeekPreviewCacheDirectoryAsync(CancellationToken cancellationToken = default)
    {
        MediaStorageSettingsDto settings = await GetSettingsAsync(cancellationToken);
        return Path.Combine(settings.RootPath, ".lmm-cache", "seek-previews");
    }

    public async Task<string> ResolveVisualFingerprintCacheDirectoryAsync(CancellationToken cancellationToken = default)
    {
        MediaStorageSettingsDto settings = await GetSettingsAsync(cancellationToken);
        return Path.Combine(settings.RootPath, ".lmm-cache", "visual-fingerprints");
    }

    public async Task<string> ResolveMovieSubtitleDirectoryAsync(long movieId, CancellationToken cancellationToken = default)
    {
        MediaStorageMovie movie = await ReadMovieAsync(movieId, cancellationToken);
        MediaStorageSettingsDto settings = await GetSettingsAsync(cancellationToken);
        string movieFolder = SafePathSegment(MetadataNamingPolicy.NormalizeMovieNumber(movie.Code, movie.Id));
        return Path.Combine(settings.RootPath, movieFolder, "subtitles");
    }

    public async Task<IReadOnlyList<string>> ResolveMovieSubtitleDirectoriesAsync(long movieId, CancellationToken cancellationToken = default)
    {
        MediaStorageMovie movie = await ReadMovieAsync(movieId, cancellationToken);
        MediaStorageSettingsDto settings = await GetSettingsAsync(cancellationToken);
        string primaryFolder = SafePathSegment(MetadataNamingPolicy.NormalizeMovieNumber(movie.Code, movie.Id));
        string primaryDir = Path.Combine(settings.RootPath, primaryFolder, "subtitles");
        string fallbackDir = Path.Combine(settings.RootPath, $"MOVIE-{movieId}", "subtitles");
        var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var dirs = new List<string>(2);
        if (seen.Add(Path.GetFullPath(primaryDir))) dirs.Add(primaryDir);
        if (seen.Add(Path.GetFullPath(fallbackDir))) dirs.Add(fallbackDir);
        return dirs;
    }

    public async Task<bool> IsInsideMediaStorageAsync(string path, CancellationToken cancellationToken = default)
    {
        MediaStorageSettingsDto settings = await GetSettingsAsync(cancellationToken);
        string fullPath = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string root = Path.GetFullPath(settings.RootPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return fullPath.Equals(root, StringComparison.OrdinalIgnoreCase)
            || fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<MediaStorageMovie> ReadMovieAsync(long movieId, CancellationToken token)
    {
        await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadOnly, token);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT Id,COALESCE(Code,''),Title FROM Movies WHERE Id=$id";
        command.Parameters.AddWithValue("$id", movieId);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) throw new KeyNotFoundException("Movie does not exist.");
        return new(reader.GetInt64(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2));
    }

    private readonly object settingsCacheLock = new();
    private string? cachedSettingsStamp;
    private MediaStorageSettingsDto? cachedSettings;

    public async Task<MediaStorageSettingsDto> GetSettingsAsync(CancellationToken token = default)
    {
        string stamp = SqlitePriority.ComputeDatabaseFileStamp(databasePath);
        lock (settingsCacheLock)
        {
            if (cachedSettings is not null && string.Equals(cachedSettingsStamp, stamp, StringComparison.Ordinal))
                return cachedSettings;
        }
        MediaStorageSettingsDto defaults = SettingsDefaults.MediaStorageForEnvironment(installRoot, databasePath);
        await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadOnly, token);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT Key,ValueJson FROM AppSettings WHERE Key LIKE 'mediaStorage.%'";
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) values[reader.GetString(0)] = reader.GetString(1);
        string root = !string.IsNullOrWhiteSpace(runtimeRootOverride)
            ? Path.GetFullPath(runtimeRootOverride)
            : TextSetting(values, "mediaStorage.rootPath", "");
        if (string.IsNullOrWhiteSpace(root)) root = defaults.RootPath;
        var resolved = new MediaStorageSettingsDto(
            root,
            TextSetting(values, "mediaStorage.directory.posters", defaults.PostersDirectory),
            TextSetting(values, "mediaStorage.directory.thumbnails", defaults.ThumbnailsDirectory),
            TextSetting(values, "mediaStorage.directory.fanart", defaults.FanartDirectory),
            TextSetting(values, "mediaStorage.directory.previews", defaults.PreviewsDirectory),
            TextSetting(values, "mediaStorage.directory.screenshots", defaults.ScreenshotsDirectory),
            TextSetting(values, "mediaStorage.directory.wallCrops", defaults.WallCropsDirectory),
            TextSetting(values, "mediaStorage.directory.gif", defaults.GifDirectory),
            TextSetting(values, "mediaStorage.directory.nfo", defaults.NfoDirectory),
            TextSetting(values, "mediaStorage.template.movieFolder", defaults.MovieFolderTemplate),
            TextSetting(values, "mediaStorage.template.fileName", defaults.FileNameTemplate),
            SubtitleAutoManageEnabled: BoolSetting(values, "mediaStorage.subtitleAutoManage.enabled", false),
            SubtitleAutoManageMode: SettingsSaveCoordinator.NormalizeSubtitleAutoManageMode(TextSetting(values, "mediaStorage.subtitleAutoManage.mode", "copy")));
        string afterStamp = SqlitePriority.ComputeDatabaseFileStamp(databasePath);
        lock (settingsCacheLock)
        {
            cachedSettingsStamp = afterStamp;
            cachedSettings = resolved;
        }
        return resolved;
    }

    private static string ResourceDirectory(MediaStorageSettingsDto settings, string resourceType) => resourceType switch
    {
        "Thumbnail" => settings.ThumbnailsDirectory,
        "Fanart" => settings.FanartDirectory,
        "Preview" => settings.PreviewsDirectory,
        "Screenshot" => settings.ScreenshotsDirectory,
        "GeneratedCard" => settings.WallCropsDirectory,
        "GIF" => settings.GifDirectory,
        "NFO" => settings.NfoDirectory,
        _ => settings.PostersDirectory,
    };

    public static string NormalizeResourceType(string type) => (type ?? "").Trim().ToLowerInvariant() switch
    {
        "thumb" or "thumbnail" or "smallpic" => "Thumbnail",
        "bigpic" or "fanart" or "background" => "Fanart",
        "extrapic" or "preview" => "Preview",
        "generatedcard" or "cardcover" or "cardcovers" or "wallcrop" or "wallcrops" => "GeneratedCard",
        "gif" => "GIF",
        "nfo" => "NFO",
        "screenshot" or "screen" => "Screenshot",
        _ => "Poster",
    };

    private static string ResourceFileName(
        string resourceType,
        string movieNumber,
        string extension,
        int? index,
        string? uniqueSuffix)
    {
        string suffix = string.IsNullOrWhiteSpace(uniqueSuffix) ? "" : "-" + SafePathSegment(uniqueSuffix);
        return resourceType switch
        {
            "Poster" => movieNumber + "-poster" + suffix + extension,
            "Thumbnail" => movieNumber + "-thumb" + suffix + extension,
            "Fanart" => movieNumber + "-fanart" + suffix + extension,
            "GeneratedCard" => movieNumber + "-wallcrop" + suffix + extension,
            "NFO" => movieNumber + ".nfo",
            "GIF" => movieNumber + suffix + ".gif",
            "Preview" => movieNumber + "-preview-" + Math.Max(1, index ?? 1).ToString("00") + suffix + extension,
            "Screenshot" => movieNumber + "-screenshot-" + Math.Max(1, index ?? 1).ToString("00") + suffix + extension,
            _ => movieNumber + suffix + extension,
        };
    }

    private static string SafePathSegment(string value)
    {
        string clean = string.Concat((value ?? "").Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).Trim();
        while (clean.EndsWith('.') || clean.EndsWith(' ')) clean = clean[..^1];
        return string.IsNullOrWhiteSpace(clean) ? "unknown" : clean;
    }

    private static string NormalizeExtension(string extension)
    {
        string clean = string.IsNullOrWhiteSpace(extension) ? ".jpg" : extension.Trim();
        return clean.StartsWith('.') ? clean : "." + clean;
    }

    private Task<SqliteConnection> OpenAsync(SqliteOpenMode mode, CancellationToken token) =>
        SqlitePriority.OpenAsync(databasePath, mode, token);

    private static string TextSetting(IReadOnlyDictionary<string, string> values, string key, string fallback)
    {
        if (!values.TryGetValue(key, out string? raw)) return fallback;
        try { return JsonSerializer.Deserialize<string>(raw) ?? fallback; }
        catch (JsonException) { return fallback; }
    }

    private static bool BoolSetting(IReadOnlyDictionary<string, string> values, string key, bool fallback)
    {
        if (!values.TryGetValue(key, out string? raw)) return fallback;
        try { return JsonSerializer.Deserialize<bool>(raw); }
        catch (JsonException) { return fallback; }
    }
}
