using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record VideoSubtitleTrackDto(
    int Index,
    string Label,
    string Language,
    string Format,
    string FileName,
    string Url,
    string Source = "sidecar",
    bool Deletable = false);

public sealed record VideoSubtitleListDto(
    IReadOnlyList<VideoSubtitleTrackDto> Items);

public sealed record SubtitleAutoManageSummary(
    int Copied,
    int Moved,
    int Skipped,
    int Failed,
    IReadOnlyList<string> Warnings);

public sealed record DiscoveredSubtitleFile(
    string FilePath,
    string FileName,
    string Extension,
    string Label,
    string Language,
    int LanguagePriority,
    string Source = "sidecar",
    long LastWriteTicks = 0);

public sealed class VideoSubtitleService(
    string databasePath,
    FfmpegLocator ffmpegLocator,
    FfmpegPluginSettingsService ffmpegSettings,
    ResourceAccessTicketService tickets,
    MediaStoragePathResolver? mediaStorage = null)
{
    private const long MaxSubtitleFileBytes = 10L * 1024 * 1024;

    private static readonly HashSet<string> SupportedSubtitleExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".vtt", ".srt", ".ass", ".ssa"
    };

    private static readonly Regex LooseSubtitleCodeRegex = new(
        @"(?<![A-Za-z0-9])(?:(FC2)[\-_ ]?(?:PPV[\-_ ]?)?(\d{5,7})|([A-Za-z]{2,6})[\-_ ]?(\d{2,6})|(\d{6})([\-_])(\d{2,3}))(?![0-9])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static string ExtractLooseSubtitleCodeKey(string? stem)
    {
        if (string.IsNullOrWhiteSpace(stem)) return string.Empty;
        Match m = LooseSubtitleCodeRegex.Match(stem.Trim());
        if (!m.Success) return string.Empty;
        if (m.Groups[1].Success) return NormalizeSubtitleCodeKey($"FC2-PPV-{m.Groups[2].Value}");
        if (m.Groups[3].Success) return NormalizeSubtitleCodeKey($"{m.Groups[3].Value}-{m.Groups[4].Value}");
        if (m.Groups[5].Success) return NormalizeSubtitleCodeKey($"{m.Groups[5].Value}{m.Groups[6].Value}{m.Groups[7].Value}");
        return string.Empty;
    }

    private static string NormalizeSubtitleCodeKey(string? code) =>
        string.IsNullOrWhiteSpace(code) ? string.Empty : Regex.Replace(code, @"[^A-Za-z0-9]", "").ToUpperInvariant();

    private static readonly Regex SrtTimeRangeRegex = new(
        @"^(?<start>(?:\d{1,3}:)?\d{1,2}:\d{2}[,.]\d{1,3})\s*-->\s*(?<end>(?:\d{1,3}:)?\d{1,2}:\d{2}[,.]\d{1,3})(?<rest>.*)$",
        RegexOptions.CultureInvariant);

    private static readonly Regex AssOverrideTagRegex = new(@"\{[^}]*\}", RegexOptions.CultureInvariant);

    public async Task<VideoSubtitleListDto> ListAsync(long movieId, long? mediaFileId, CancellationToken token)
    {
        MovieVideoContext? context = await ResolveMovieVideoContextAsync(movieId, mediaFileId, token);
        if (context is null)
            return new([]);

        IReadOnlyList<DiscoveredSubtitleFile> discovered = await DiscoverAllSubtitlesAsync(movieId, context, token);
        if (discovered.Count == 0)
            return new([]);

        var ticket = tickets.Issue(movieId, "subtitle", ResourceAccessTicketService.DefaultImageLifetime, "subtitle");
        string fileQuery = context.MediaFileId > 0 ? $"mediaFileId={context.MediaFileId}&" : "";
        var items = new List<VideoSubtitleTrackDto>(discovered.Count);
        for (int i = 0; i < discovered.Count; i++)
        {
            DiscoveredSubtitleFile sub = discovered[i];
            string url = $"/api/videos/{movieId}/subtitles/{i}/content?{fileQuery}v={sub.LastWriteTicks}&ticket={Uri.EscapeDataString(ticket.Token)}";
            bool deletable = string.Equals(sub.Source, "managed", StringComparison.OrdinalIgnoreCase);
            items.Add(new(i, sub.Label, sub.Language, sub.Extension.TrimStart('.').ToUpperInvariant(), sub.FileName, url, sub.Source, deletable));
        }
        return new(items);
    }

    public async Task<string?> ReadWebVttContentAsync(
        long movieId,
        long? mediaFileId,
        int index,
        double offsetSeconds,
        CancellationToken token)
    {
        if (index < 0) return null;
        MovieVideoContext? context = await ResolveMovieVideoContextAsync(movieId, mediaFileId, token);
        if (context is null) return null;

        IReadOnlyList<DiscoveredSubtitleFile> discovered = await DiscoverAllSubtitlesAsync(movieId, context, token);
        if (index >= discovered.Count) return null;

        DiscoveredSubtitleFile track = discovered[index];
        if (!File.Exists(track.FilePath)) return null;

        double safeOffset = double.IsFinite(offsetSeconds) && offsetSeconds > 0 ? offsetSeconds : 0d;
        string? ffmpegPath = await ResolveFfmpegPathAsync(token);
        return await ReadAndConvertFileToWebVttAsync(track.FilePath, track.Extension, safeOffset, ffmpegPath, token);
    }

    public async Task<VideoSubtitleListDto> UploadManagedSubtitleAsync(
        long movieId,
        long? mediaFileId,
        string originalFileName,
        Stream content,
        long contentLength,
        CancellationToken token)
    {
        if (mediaStorage is null)
            throw new PlatformNotSupportedException("当前环境未配置媒体资源存储服务。");
        if (contentLength <= 0)
            throw new ArgumentException("字幕文件不能为空。");
        if (contentLength > MaxSubtitleFileBytes)
            throw new ArgumentException("字幕文件不能超过 10 MB。");

        string rawName = Path.GetFileName((originalFileName ?? string.Empty).Trim());
        string ext = Path.GetExtension(rawName).ToLowerInvariant();
        if (!SupportedSubtitleExtensions.Contains(ext))
            throw new ArgumentException("仅支持 .srt、.ass、.ssa、.vtt 格式的字幕文件。");

        MovieVideoContext? context = await ResolveMovieVideoContextAsync(movieId, mediaFileId, token);
        if (context is null)
            throw new KeyNotFoundException("影片不存在。");

        string stem = SanitizeSubtitleStem(Path.GetFileNameWithoutExtension(rawName));
        string targetDir = await mediaStorage.ResolveMovieSubtitleDirectoryAsync(movieId, token);
        Directory.CreateDirectory(targetDir);

        string targetPath = ResolveUniqueSubtitlePath(targetDir, stem, ext);
        string tempPath = Path.Combine(targetDir, $".{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
            {
                await content.CopyToAsync(fs, token);
            }
            if (new FileInfo(tempPath).Length == 0)
                throw new ArgumentException("字幕文件不能为空。");
            File.Move(tempPath, targetPath);
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            throw;
        }

        return await ListAsync(movieId, mediaFileId, token);
    }

    public async Task<VideoSubtitleListDto> DeleteManagedSubtitleAsync(
        long movieId,
        long? mediaFileId,
        string fileName,
        CancellationToken token)
    {
        if (mediaStorage is null)
            throw new PlatformNotSupportedException("当前环境未配置媒体资源存储服务。");

        string trimmed = (fileName ?? string.Empty).Trim();
        if (trimmed.Length == 0
            || trimmed.Contains('/')
            || trimmed.Contains('\\')
            || trimmed.Contains("..", StringComparison.Ordinal)
            || !string.Equals(trimmed, Path.GetFileName(trimmed), StringComparison.Ordinal)
            || !SupportedSubtitleExtensions.Contains(Path.GetExtension(trimmed)))
        {
            throw new ArgumentException("字幕文件名无效。");
        }

        IReadOnlyList<string> dirs = await mediaStorage.ResolveMovieSubtitleDirectoriesAsync(movieId, token);
        string? deletedPath = null;
        foreach (string dir in dirs)
        {
            if (!Directory.Exists(dir)) continue;
            string candidate = Path.Combine(dir, trimmed);
            string fullDir = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string fullCandidate = Path.GetFullPath(candidate);
            if (!fullCandidate.StartsWith(fullDir, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                continue;
            if (!File.Exists(fullCandidate)) continue;
            var info = new FileInfo(fullCandidate);
            if (info.LinkTarget is not null) continue;
            info.Delete();
            deletedPath = fullCandidate;
            break;
        }

        if (deletedPath is null)
            throw new KeyNotFoundException("未找到对应的托管字幕文件。");

        return await ListAsync(movieId, mediaFileId, token);
    }

    private async Task<IReadOnlyList<DiscoveredSubtitleFile>> DiscoverAllSubtitlesAsync(
        long movieId,
        MovieVideoContext context,
        CancellationToken token)
    {
        string videoStem = !string.IsNullOrWhiteSpace(context.FilePath)
            ? Path.GetFileNameWithoutExtension(context.FilePath)
            : MetadataNamingPolicy.NormalizeMovieNumber(context.MovieCode, movieId);

        IReadOnlyList<DiscoveredSubtitleFile> managed = await DiscoverManagedSubtitlesAsync(movieId, videoStem, token);
        IReadOnlyList<DiscoveredSubtitleFile> sidecar = !string.IsNullOrWhiteSpace(context.FilePath) && File.Exists(context.FilePath)
            ? DiscoverSidecarSubtitles(context.FilePath, context.MovieCode, context.IsInLibraryRoot)
            : [];

        if (managed.Count == 0 && sidecar.Count == 0) return [];

        var seenPaths = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var managedSignatures = new HashSet<(long Length, string Sha256)>();
        var merged = new List<DiscoveredSubtitleFile>(managed.Count + sidecar.Count);

        foreach (DiscoveredSubtitleFile item in managed)
        {
            if (seenPaths.Add(Path.GetFullPath(item.FilePath)))
            {
                merged.Add(item);
                if (TryComputeFileSignature(item.FilePath, out long length, out string hex))
                    managedSignatures.Add((length, hex));
            }
        }

        foreach (DiscoveredSubtitleFile item in sidecar)
        {
            if (!seenPaths.Add(Path.GetFullPath(item.FilePath))) continue;
            if (managedSignatures.Count > 0
                && TryComputeFileSignature(item.FilePath, out long length, out string hex)
                && managedSignatures.Contains((length, hex)))
            {
                continue;
            }
            merged.Add(item);
        }

        return merged
            .OrderBy(item => MatchesVideoStem(Path.GetFileNameWithoutExtension(item.FileName), videoStem) ? 0 : 1)
            .ThenBy(item => item.LanguagePriority)
            .ThenBy(item => string.Equals(item.Source, "managed", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(item => item.FileName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<SubtitleAutoManageSummary> AutoManageSidecarSubtitlesForLibrariesAsync(
        IReadOnlyCollection<long> libraryIds,
        CancellationToken token)
    {
        if (mediaStorage is null || libraryIds.Count == 0 || !File.Exists(databasePath))
            return new(0, 0, 0, 0, []);

        MediaStorageSettingsDto settings;
        try { settings = await mediaStorage.GetSettingsAsync(token); }
        catch (OperationCanceledException) { throw; }
        catch { return new(0, 0, 0, 0, []); }

        // Default OFF: recognize sidecar subtitles in place without moving or duplicating source files.
        // Only local non-readonly libraries that explicitly enabled "移动外挂字幕到软件目录" move subtitles into MediaStorage.
        StringComparer pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        StringComparison pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string normalizedStorageRoot = NormalizeDirectoryPath(settings.RootPath);

        var rowsByDirectory = new Dictionary<string, List<(long MovieId, string FilePath, string MovieCode, long LibraryId)>>(pathComparer);
        var libraryRoots = new List<string>();
        var moviesByCode = new Dictionary<string, List<(long MovieId, string FilePath)>>(StringComparer.OrdinalIgnoreCase);
        var effectiveMoveLibraryIds = new HashSet<long>();
        await using (SqliteConnection connection = await SqlitePriority.OpenAsync(databasePath, SqliteOpenMode.ReadOnly, token))
        {
            long[] distinctIds = libraryIds.Where(id => id > 0).Distinct().ToArray();
            if (distinctIds.Length == 0) return new(0, 0, 0, 0, []);
            HashSet<long> configuredMoveIds = await LibraryMoveExternalSubtitlesStore.ReadEnabledIdsAsync(connection, null, token);
            string placeholders = string.Join(",", distinctIds.Select((_, idx) => $"$lib{idx}"));
            bool hasReadOnlyCol = await HasColumnAsync(connection, "Libraries", "IsReadOnlySidecar", token);
            bool hasFolderCol = await HasColumnAsync(connection, "Libraries", "IsFolder", token);
            var autoRecognizeLibraryIds = new HashSet<long>();
            await using (SqliteCommand optCmd = connection.CreateCommand())
            {
                string roExpr = hasReadOnlyCol ? "COALESCE(IsReadOnlySidecar, 0)" : "0";
                string folderExpr = hasFolderCol ? "COALESCE(IsFolder, 0)" : "0";
                optCmd.CommandText = $"""
                    SELECT Id, LOWER(COALESCE(StorageType, 'local')), COALESCE(LibraryType, 'Standard'), {folderExpr}, {roExpr}
                      FROM Libraries
                     WHERE Id IN ({placeholders})
                    """;
                for (int i = 0; i < distinctIds.Length; i++)
                    optCmd.Parameters.AddWithValueSafe($"$lib{i}", distinctIds[i]);
                await using SqliteDataReader optReader = await optCmd.ExecuteReaderAsync(token);
                while (await optReader.ReadAsync(token))
                {
                    long libId = optReader.GetInt64(0);
                    string storageType = optReader.GetString(1);
                    string libTypeRaw = optReader.GetString(2);
                    bool isFolder = optReader.GetInt64(3) == 1;
                    bool isReadOnly = optReader.GetInt64(4) == 1;
                    LibraryType effectiveType = MediaLibraryType.ResolveEffectiveType(libTypeRaw, isFolder, isReadOnly);
                    // Only Standard libraries participate in scan-time sidecar subtitle auto-recognition & optional moving.
                    // Local & Folder libraries skip scan-time subtitle recognition/tagging; ReadOnly & Cloud never move.
                    if (effectiveType != LibraryType.Standard)
                        continue;
                    autoRecognizeLibraryIds.Add(libId);
                    if (string.Equals(storageType, "local", StringComparison.OrdinalIgnoreCase)
                        && !isReadOnly
                        && configuredMoveIds.Contains(libId))
                    {
                        effectiveMoveLibraryIds.Add(libId);
                    }
                }
            }
            if (autoRecognizeLibraryIds.Count == 0) return new(0, 0, 0, 0, []);
            long[] scanLibIds = autoRecognizeLibraryIds.ToArray();
            string scanPlaceholders = string.Join(",", scanLibIds.Select((_, idx) => $"$slib{idx}"));

            if (effectiveMoveLibraryIds.Count > 0)
            {
                long[] moveIdArray = effectiveMoveLibraryIds.ToArray();
                string movePlaceholders = string.Join(",", moveIdArray.Select((_, idx) => $"$mlib{idx}"));
                await using SqliteCommand libCmd = connection.CreateCommand();
                libCmd.CommandText = $"""
                    SELECT lf.FolderPath
                      FROM LibraryFolders lf
                      JOIN Libraries l ON l.Id = lf.LibraryId
                     WHERE lf.LibraryId IN ({movePlaceholders})
                       AND LOWER(COALESCE(l.StorageType, 'local')) = 'local'
                       AND COALESCE(lf.IsEnabled, 1) = 1
                       AND trim(COALESCE(lf.FolderPath, '')) <> ''
                    """;
                for (int i = 0; i < moveIdArray.Length; i++)
                    libCmd.Parameters.AddWithValueSafe($"$mlib{i}", moveIdArray[i]);
                await using SqliteDataReader libReader = await libCmd.ExecuteReaderAsync(token);
                while (await libReader.ReadAsync(token))
                {
                    string root = libReader.GetString(0);
                    if (!string.IsNullOrWhiteSpace(root))
                    {
                        string normRoot = NormalizeDirectoryPath(root);
                        if (!IsSameOrSubdirectory(normRoot, normalizedStorageRoot, pathComparison))
                            libraryRoots.Add(normRoot);
                    }
                }
            }

            await using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = $"""
                SELECT mf.MovieId, mf.FilePath, COALESCE(m.Code, ''), mf.LibraryId
                  FROM MediaFiles mf
                  JOIN Movies m ON m.Id = mf.MovieId
                 WHERE mf.LibraryId IN ({scanPlaceholders})
                   AND mf.MediaType = 'Video'
                   AND COALESCE(mf.ExistsState, 'Present') = 'Present'
                   AND trim(COALESCE(mf.FilePath, '')) <> ''
                 ORDER BY mf.MovieId, mf.Id
                """;
            for (int i = 0; i < scanLibIds.Length; i++)
                cmd.Parameters.AddWithValueSafe($"$slib{i}", scanLibIds[i]);

            await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token))
            {
                long movieId = reader.GetInt64(0);
                string filePath = reader.GetString(1);
                string movieCode = reader.GetString(2);
                long rowLibId = reader.GetInt64(3);
                string? dir = Path.GetDirectoryName(filePath);
                if (string.IsNullOrWhiteSpace(dir)) continue;
                string normalizedDir = NormalizeDirectoryPath(dir);
                if (IsSameOrSubdirectory(normalizedDir, normalizedStorageRoot, pathComparison))
                    continue;
                if (!rowsByDirectory.TryGetValue(normalizedDir, out var list))
                {
                    list = [];
                    rowsByDirectory[normalizedDir] = list;
                }
                list.Add((movieId, filePath, movieCode, rowLibId));

                if (effectiveMoveLibraryIds.Contains(rowLibId))
                {
                    string normalizedCode = NormalizeSubtitleCodeKey(movieCode);
                    if (string.IsNullOrWhiteSpace(normalizedCode))
                        normalizedCode = ExtractLooseSubtitleCodeKey(Path.GetFileNameWithoutExtension(filePath));
                    if (!string.IsNullOrWhiteSpace(normalizedCode))
                    {
                        if (!moviesByCode.TryGetValue(normalizedCode, out var codeList))
                        {
                            codeList = [];
                            moviesByCode[normalizedCode] = codeList;
                        }
                        if (!codeList.Any(item => item.MovieId == movieId))
                            codeList.Add((movieId, filePath));
                    }
                }
            }
        }

        if (rowsByDirectory.Count == 0 && libraryRoots.Count == 0)
            return new(0, 0, 0, 0, []);

        int copied = 0, moved = 0, skipped = 0, failed = 0;
        var warnings = new List<string>();
        void AddWarning(string msg)
        {
            if (warnings.Count < 20) warnings.Add(msg);
        }

        var managedCache = new Dictionary<long, List<(string Path, long Length, byte[] Hash)>>();
        var handledSubPaths = new HashSet<string>(pathComparer);
        var libraryRootSet = new HashSet<string>(libraryRoots, pathComparer);

        foreach ((string directory, List<(long MovieId, string FilePath, string MovieCode, long LibraryId)> videoRows) in rowsByDirectory)
        {
            token.ThrowIfCancellationRequested();
            if (!Directory.Exists(directory)) continue;

            FileInfo[] allFiles;
            try
            {
                allFiles = new DirectoryInfo(directory).GetFiles();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            var subtitleFiles = new List<FileInfo>();
            int playableVideoCount = 0;
            foreach (FileInfo file in allFiles)
            {
                if ((file.Attributes & FileAttributes.ReparsePoint) != 0 || file.LinkTarget is not null)
                {
                    if (MediaFileExtensions.IsPlayableVideoFile(file.FullName)) playableVideoCount++;
                    continue;
                }
                if (SupportedSubtitleExtensions.Contains(file.Extension))
                    subtitleFiles.Add(file);
                else if (MediaFileExtensions.IsPlayableVideoFile(file.FullName))
                    playableVideoCount++;
            }

            if (subtitleFiles.Count == 0) continue;

            var matchedMovieIdsBySubPath = new Dictionary<string, HashSet<long>>(pathComparer);
            var pairs = new List<(long MovieId, string SubPath, string RefVideoPath, long LibraryId)>();
            var seenPairs = new HashSet<(long MovieId, string SubPath)>(MoviePathPairComparer.Create(pathComparer));

            foreach ((long movieId, string videoPath, string movieCode, long rowLibId) in videoRows)
            {
                string videoStem = Path.GetFileNameWithoutExtension(videoPath);
                List<FileInfo> matched = subtitleFiles
                    .Where(sub =>
                    {
                        string subStem = Path.GetFileNameWithoutExtension(sub.Name);
                        return MatchesVideoStem(subStem, videoStem) || MatchesMovieCode(subStem, movieCode);
                    })
                    .ToList();

                bool isLibraryRoot = libraryRootSet.Contains(directory);
                bool isDedicatedSingleMovieDir = !isLibraryRoot
                    && (playableVideoCount <= 1
                        || (videoRows.Select(r => r.MovieId).Distinct().Count() == 1 && playableVideoCount == videoRows.Count));
                if (matched.Count == 0 && isDedicatedSingleMovieDir)
                {
                    string selfCodeKey = NormalizeSubtitleCodeKey(movieCode);
                    if (string.IsNullOrWhiteSpace(selfCodeKey))
                        selfCodeKey = ExtractLooseSubtitleCodeKey(videoStem);
                    matched = subtitleFiles
                        .Where(sub =>
                        {
                            string subStem = Path.GetFileNameWithoutExtension(sub.Name);
                            string key = ExtractLooseSubtitleCodeKey(subStem);
                            if (string.IsNullOrWhiteSpace(key)) return true;
                            // Never blindly attach a subtitle carrying a different movie's code (even if that code isn't in this library yet).
                            if (!string.IsNullOrWhiteSpace(selfCodeKey)
                                && !string.Equals(key, selfCodeKey, StringComparison.OrdinalIgnoreCase))
                                return false;
                            if (!moviesByCode.TryGetValue(key, out var owners)) return true;
                            return owners.All(o => o.MovieId == movieId);
                        })
                        .ToList();
                }

                foreach (FileInfo sub in matched)
                {
                    string fullSubPath = Path.GetFullPath(sub.FullName);
                    if (!matchedMovieIdsBySubPath.TryGetValue(fullSubPath, out var idSet))
                    {
                        idSet = [];
                        matchedMovieIdsBySubPath[fullSubPath] = idSet;
                    }
                    idSet.Add(movieId);

                    if (seenPairs.Add((movieId, fullSubPath)))
                        pairs.Add((movieId, fullSubPath, videoPath, rowLibId));
                }
            }

            foreach ((long movieId, string subPath, string refVideoPath, long rowLibId) in pairs)
            {
                token.ThrowIfCancellationRequested();
                handledSubPaths.Add(Path.GetFullPath(subPath));
                try
                {
                    if (!File.Exists(subPath))
                    {
                        skipped++;
                        continue;
                    }
                    FileInfo srcInfo = new(subPath);
                    if ((srcInfo.Attributes & FileAttributes.ReparsePoint) != 0 || srcInfo.LinkTarget is not null)
                    {
                        skipped++;
                        AddWarning($"跳过符号链接字幕：{Path.GetFileName(subPath)}");
                        continue;
                    }
                    long srcLength = srcInfo.Length;
                    if (srcLength <= 0 || srcLength > MaxSubtitleFileBytes)
                    {
                        skipped++;
                        AddWarning($"跳过空文件或超过 10 MB 的字幕：{Path.GetFileName(subPath)}");
                        continue;
                    }

                    bool moveSource = effectiveMoveLibraryIds.Contains(rowLibId);
                    if (!moveSource)
                    {
                        // Default in-place mode: recognize the sidecar subtitle and keep the 字幕 tag
                        // without moving, copying, or deleting the original subtitle file.
                        await TryEnsureSubtitleTagAsync(movieId, refVideoPath, token);
                        skipped++;
                        continue;
                    }

                    string targetDir = await mediaStorage.ResolveMovieSubtitleDirectoryAsync(movieId, token);
                    string? srcSubDir = Path.GetDirectoryName(Path.GetFullPath(subPath))?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    string normTargetDir = Path.GetFullPath(targetDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (string.Equals(srcSubDir, normTargetDir, pathComparison))
                    {
                        await TryEnsureSubtitleTagAsync(movieId, refVideoPath, token);
                        skipped++;
                        continue;
                    }

                    byte[] srcHash = ComputeFileSha256(subPath);
                    List<(string Path, long Length, byte[] Hash)> existingManaged = await GetOrLoadManagedSubtitlesAsync(movieId, managedCache, token);
                    (string Path, long Length, byte[] Hash)? identicalManaged = existingManaged
                        .Select(entry => ((string Path, long Length, byte[] Hash)?)entry)
                        .FirstOrDefault(entry => entry!.Value.Length == srcLength && CryptographicOperations.FixedTimeEquals(entry.Value.Hash, srcHash));

                    bool sharedAcrossMovies = matchedMovieIdsBySubPath.TryGetValue(subPath, out var owners) && owners.Count > 1;

                    if (identicalManaged is not null)
                    {
                        if (!moveSource || string.Equals(Path.GetFullPath(identicalManaged.Value.Path), Path.GetFullPath(subPath), pathComparison))
                        {
                            skipped++;
                            continue;
                        }
                        if (sharedAcrossMovies)
                        {
                            skipped++;
                            AddWarning($"多部影片共用同目录字幕，保留原文件：{Path.GetFileName(subPath)}");
                            continue;
                        }
                        if (!VerifyManagedCopyMatches(identicalManaged.Value.Path, srcLength, srcHash))
                        {
                            failed++;
                            AddWarning($"托管字幕校验未通过，未移除原文件：{Path.GetFileName(subPath)}");
                            continue;
                        }
                        await TryEnsureSubtitleTagAsync(movieId, refVideoPath, token);
                        try
                        {
                            File.Delete(subPath);
                            moved++;
                        }
                        catch (Exception deleteEx) when (deleteEx is IOException or UnauthorizedAccessException)
                        {
                            failed++;
                            AddWarning($"已存在托管字幕但无法移除原字幕：{Path.GetFileName(subPath)}（{deleteEx.Message}）");
                        }
                        continue;
                    }

                    Directory.CreateDirectory(targetDir);
                    string stem = SanitizeSubtitleStem(Path.GetFileNameWithoutExtension(subPath));
                    string ext = Path.GetExtension(subPath).ToLowerInvariant();
                    string targetPath = ResolveUniqueSubtitlePath(targetDir, stem, ext);
                    string tempPath = Path.Combine(targetDir, $".{Guid.NewGuid():N}.tmp");
                    try
                    {
                        await using (var srcStream = File.OpenRead(subPath))
                        await using (var tmpStream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
                        {
                            await srcStream.CopyToAsync(tmpStream, token);
                        }
                        if (!VerifyManagedCopyMatches(tempPath, srcLength, srcHash))
                            throw new IOException("字幕复制内容校验不一致。");
                        File.Move(tempPath, targetPath);
                    }
                    catch
                    {
                        try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                        throw;
                    }

                    existingManaged.Add((targetPath, srcLength, srcHash));
                    await TryEnsureSubtitleTagAsync(movieId, refVideoPath, token);

                    if (!moveSource)
                    {
                        copied++;
                    }
                    else if (sharedAcrossMovies)
                    {
                        copied++;
                        AddWarning($"多部影片共用同目录字幕，已改为复制保留原文件：{Path.GetFileName(subPath)}");
                    }
                    else if (!VerifyManagedCopyMatches(targetPath, srcLength, srcHash))
                    {
                        failed++;
                        AddWarning($"托管字幕校验失败，保留原文件：{Path.GetFileName(subPath)}");
                    }
                    else
                    {
                        try
                        {
                            File.Delete(subPath);
                            moved++;
                        }
                        catch (Exception deleteEx) when (deleteEx is IOException or UnauthorizedAccessException)
                        {
                            failed++;
                            AddWarning($"已复制托管但无法移除原字幕：{Path.GetFileName(subPath)}（{deleteEx.Message}）");
                        }
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    failed++;
                    AddWarning($"托管字幕失败：{Path.GetFileName(subPath)}（{ex.Message}）");
                }
            }
        }

        // Discover loose subtitles placed anywhere under library roots (including roots/subdirs that also contain unrelated loose videos)
        var loosePairs = new List<(long MovieId, string SubPath, string RefVideoPath)>();
        var looseSeen = new HashSet<string>(pathComparer);
        foreach (string libRoot in libraryRoots.Distinct(pathComparer))
        {
            token.ThrowIfCancellationRequested();
            if (!Directory.Exists(libRoot) || moviesByCode.Count == 0) continue;
            try
            {
                var enumOptions = new EnumerationOptions {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
                };
                foreach (string filePath in Directory.EnumerateFiles(libRoot, "*", enumOptions))
                {
                    token.ThrowIfCancellationRequested();
                    string ext = Path.GetExtension(filePath);
                    if (!SupportedSubtitleExtensions.Contains(ext)) continue;
                    string? parentDir = Path.GetDirectoryName(filePath);
                    if (string.IsNullOrWhiteSpace(parentDir)) continue;
                    string normParent = NormalizeDirectoryPath(parentDir);
                    if (IsSameOrSubdirectory(normParent, normalizedStorageRoot, pathComparison)) continue;

                    string fullSubPath = Path.GetFullPath(filePath);
                    if (handledSubPaths.Contains(fullSubPath)) continue;
                    if (!looseSeen.Add(fullSubPath)) continue;

                    string stem = Path.GetFileNameWithoutExtension(filePath);
                    string key = ExtractLooseSubtitleCodeKey(stem);
                    if (string.IsNullOrWhiteSpace(key)) continue;
                    if (!moviesByCode.TryGetValue(key, out var owners) || owners.Count != 1) continue;
                    loosePairs.Add((owners[0].MovieId, fullSubPath, owners[0].FilePath));
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        foreach ((long movieId, string subPath, string refVideoPath) in loosePairs)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (!File.Exists(subPath)) { skipped++; continue; }
                FileInfo srcInfo = new(subPath);
                if ((srcInfo.Attributes & FileAttributes.ReparsePoint) != 0 || srcInfo.LinkTarget is not null) { skipped++; continue; }
                long srcLength = srcInfo.Length;
                if (srcLength <= 0 || srcLength > MaxSubtitleFileBytes) { skipped++; continue; }

                string targetDir = await mediaStorage.ResolveMovieSubtitleDirectoryAsync(movieId, token);
                string? srcSubDir = Path.GetDirectoryName(Path.GetFullPath(subPath))?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string normTargetDir = Path.GetFullPath(targetDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.Equals(srcSubDir, normTargetDir, pathComparison))
                {
                    await TryEnsureSubtitleTagAsync(movieId, refVideoPath, token);
                    skipped++;
                    continue;
                }

                byte[] srcHash = ComputeFileSha256(subPath);
                List<(string Path, long Length, byte[] Hash)> existingManaged = await GetOrLoadManagedSubtitlesAsync(movieId, managedCache, token);
                (string Path, long Length, byte[] Hash)? identicalManaged = existingManaged
                    .Select(entry => ((string Path, long Length, byte[] Hash)?)entry)
                    .FirstOrDefault(entry => entry!.Value.Length == srcLength && CryptographicOperations.FixedTimeEquals(entry.Value.Hash, srcHash));

                if (identicalManaged is not null)
                {
                    if (!VerifyManagedCopyMatches(identicalManaged.Value.Path, srcLength, srcHash))
                    {
                        failed++;
                        continue;
                    }
                    await TryEnsureSubtitleTagAsync(movieId, refVideoPath, token);
                    try
                    {
                        File.Delete(subPath);
                        moved++;
                    }
                    catch (Exception deleteEx) when (deleteEx is IOException or UnauthorizedAccessException)
                    {
                        failed++;
                        AddWarning($"已存在托管字幕但无法移除原字幕：{Path.GetFileName(subPath)}（{deleteEx.Message}）");
                    }
                    continue;
                }

                Directory.CreateDirectory(targetDir);
                string stem = SanitizeSubtitleStem(Path.GetFileNameWithoutExtension(subPath));
                string ext = Path.GetExtension(subPath).ToLowerInvariant();
                string targetPath = ResolveUniqueSubtitlePath(targetDir, stem, ext);
                string tempPath = Path.Combine(targetDir, $".{Guid.NewGuid():N}.tmp");
                try
                {
                    await using (var srcStream = File.OpenRead(subPath))
                    await using (var tmpStream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
                    {
                        await srcStream.CopyToAsync(tmpStream, token);
                    }
                    if (!VerifyManagedCopyMatches(tempPath, srcLength, srcHash))
                        throw new IOException("字幕复制内容校验不一致。");
                    File.Move(tempPath, targetPath);
                }
                catch
                {
                    try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                    throw;
                }

                existingManaged.Add((targetPath, srcLength, srcHash));
                await TryEnsureSubtitleTagAsync(movieId, refVideoPath, token);
                if (!VerifyManagedCopyMatches(targetPath, srcLength, srcHash))
                {
                    failed++;
                    continue;
                }
                try
                {
                    File.Delete(subPath);
                    moved++;
                }
                catch (Exception deleteEx) when (deleteEx is IOException or UnauthorizedAccessException)
                {
                    failed++;
                    AddWarning($"已复制托管但无法移除原字幕：{Path.GetFileName(subPath)}（{deleteEx.Message}）");
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                failed++;
                AddWarning($"散落字幕归位失败：{Path.GetFileName(subPath)}（{ex.Message}）");
            }
        }

        return new(copied, moved, skipped, failed, warnings);
    }

    private async Task<List<(string Path, long Length, byte[] Hash)>> GetOrLoadManagedSubtitlesAsync(
        long movieId,
        Dictionary<long, List<(string Path, long Length, byte[] Hash)>> cache,
        CancellationToken token)
    {
        if (cache.TryGetValue(movieId, out var cached))
            return cached;

        var items = new List<(string Path, long Length, byte[] Hash)>();
        if (mediaStorage is not null)
        {
            IReadOnlyList<string> dirs;
            try { dirs = await mediaStorage.ResolveMovieSubtitleDirectoriesAsync(movieId, token); }
            catch (OperationCanceledException) { throw; }
            catch { dirs = []; }

            foreach (string dir in dirs)
            {
                if (!Directory.Exists(dir)) continue;
                IEnumerable<FileInfo> files;
                try { files = new DirectoryInfo(dir).EnumerateFiles(); }
                catch { continue; }
                foreach (FileInfo file in files)
                {
                    token.ThrowIfCancellationRequested();
                    if ((file.Attributes & FileAttributes.ReparsePoint) != 0 || file.LinkTarget is not null) continue;
                    if (!SupportedSubtitleExtensions.Contains(file.Extension)) continue;
                    try
                    {
                        long len = file.Length;
                        if (len <= 0 || len > MaxSubtitleFileBytes) continue;
                        items.Add((file.FullName, len, ComputeFileSha256(file.FullName)));
                    }
                    catch { }
                }
            }
        }
        cache[movieId] = items;
        return items;
    }

    private async Task TryEnsureSubtitleTagAsync(long movieId, string referenceFilePath, CancellationToken token)
    {
        try
        {
            await SqlitePriority.WaitForBackgroundTurnAsync(token);
            await SqliteBusyRetry.ExecuteAsync(async ct =>
            {
                await using SqliteConnection connection = await SqlitePriority.OpenAsync(databasePath, SqliteOpenMode.ReadWrite, ct);
                await using SqliteTransaction tx = (SqliteTransaction)await connection.BeginTransactionAsync(ct);
                await FilenameSuffixTagService.ApplyForMovieAsync(
                    connection,
                    tx,
                    movieId,
                    referenceFilePath,
                    FilenameSuffixTagService.ExtractDedicatedFolderHint(referenceFilePath),
                    ct);
                await tx.CommitAsync(ct);
            }, token, maxAttempts: 3);
        }
        catch (OperationCanceledException) { throw; }
        catch { /* Best-effort tagging must not abort subtitle management. */ }
    }

    private static bool TryComputeFileSignature(string filePath, out long length, out string hexHash)
    {
        length = 0;
        hexHash = string.Empty;
        try
        {
            FileInfo info = new(filePath);
            if (!info.Exists || info.Length <= 0 || info.Length > MaxSubtitleFileBytes) return false;
            length = info.Length;
            hexHash = Convert.ToHexString(ComputeFileSha256(filePath));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static byte[] ComputeFileSha256(string filePath)
    {
        using FileStream stream = File.OpenRead(filePath);
        return SHA256.HashData(stream);
    }

    private static bool VerifyManagedCopyMatches(string filePath, long expectedLength, byte[] expectedHash)
    {
        try
        {
            FileInfo info = new(filePath);
            if (!info.Exists || info.Length != expectedLength) return false;
            return CryptographicOperations.FixedTimeEquals(ComputeFileSha256(filePath), expectedHash);
        }
        catch
        {
            return false;
        }
    }

    private static string NormalizeDirectoryPath(string path) =>
        Path.GetFullPath(path.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static bool IsSameOrSubdirectory(string candidate, string root, StringComparison comparison) =>
        string.Equals(candidate, root, comparison) || candidate.StartsWith(root + Path.DirectorySeparatorChar, comparison);

    private sealed class MoviePathPairComparer : IEqualityComparer<(long MovieId, string SubPath)>
    {
        private readonly StringComparer _pathComparer;
        private MoviePathPairComparer(StringComparer pathComparer) => _pathComparer = pathComparer;
        public static MoviePathPairComparer Create(StringComparer pathComparer) => new(pathComparer);
        public bool Equals((long MovieId, string SubPath) x, (long MovieId, string SubPath) y) =>
            x.MovieId == y.MovieId && _pathComparer.Equals(x.SubPath, y.SubPath);
        public int GetHashCode((long MovieId, string SubPath) obj) =>
            HashCode.Combine(obj.MovieId, _pathComparer.GetHashCode(obj.SubPath));
    }

    private async Task<IReadOnlyList<DiscoveredSubtitleFile>> DiscoverManagedSubtitlesAsync(
        long movieId,
        string videoStem,
        CancellationToken token)
    {
        if (mediaStorage is null) return [];
        IReadOnlyList<string> dirs;
        try
        {
            dirs = await mediaStorage.ResolveMovieSubtitleDirectoriesAsync(movieId, token);
        }
        catch (OperationCanceledException) { throw; }
        catch { return []; }

        var result = new List<DiscoveredSubtitleFile>();
        var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (string dir in dirs)
        {
            if (!Directory.Exists(dir)) continue;
            IEnumerable<FileInfo> files;
            try
            {
                files = new DirectoryInfo(dir).EnumerateFiles();
            }
            catch
            {
                continue;
            }
            foreach (FileInfo file in files)
            {
                token.ThrowIfCancellationRequested();
                if ((file.Attributes & FileAttributes.ReparsePoint) != 0 || file.LinkTarget is not null) continue;
                if (!SupportedSubtitleExtensions.Contains(file.Extension)) continue;
                long len;
                try { len = file.Length; }
                catch { continue; }
                if (len <= 0 || len > MaxSubtitleFileBytes) continue;
                string full = Path.GetFullPath(file.FullName);
                if (!seen.Add(full)) continue;
                (string label, string lang, int priority) = DetectLanguageAndLabel(file.Name, videoStem, file.Extension, source: "managed");
                result.Add(new DiscoveredSubtitleFile(full, file.Name, file.Extension, label, lang, priority, "managed", file.LastWriteTimeUtc.Ticks));
            }
        }
        return result
            .OrderBy(item => item.LanguagePriority)
            .ThenBy(item => item.FileName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    internal static IReadOnlyList<DiscoveredSubtitleFile> DiscoverSidecarSubtitles(
        string videoPath,
        string? movieCode = null,
        bool isLibraryRoot = false)
    {
        if (string.IsNullOrWhiteSpace(videoPath)) return [];
        string? directory = Path.GetDirectoryName(videoPath);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return [];

        string videoStem = Path.GetFileNameWithoutExtension(videoPath);
        FileInfo[] allFiles;
        try
        {
            allFiles = new DirectoryInfo(directory).GetFiles();
        }
        catch
        {
            return [];
        }

        string selfCodeKey = NormalizeSubtitleCodeKey(movieCode);
        if (string.IsNullOrWhiteSpace(selfCodeKey))
            selfCodeKey = ExtractLooseSubtitleCodeKey(videoStem);

        var subtitleCandidates = new List<FileInfo>();
        int siblingVideoCount = 0;
        int foreignSiblingVideoCount = 0;
        foreach (FileInfo candidate in allFiles)
        {
            bool isReparse = (candidate.Attributes & FileAttributes.ReparsePoint) != 0 || candidate.LinkTarget is not null;
            if (isReparse)
            {
                if (MediaFileExtensions.IsPlayableVideoFile(candidate.FullName))
                {
                    siblingVideoCount++;
                    string sibCode = ExtractLooseSubtitleCodeKey(Path.GetFileNameWithoutExtension(candidate.Name));
                    if (string.IsNullOrWhiteSpace(selfCodeKey)
                        || string.IsNullOrWhiteSpace(sibCode)
                        || !string.Equals(sibCode, selfCodeKey, StringComparison.OrdinalIgnoreCase))
                        foreignSiblingVideoCount++;
                }
                continue;
            }
            if (SupportedSubtitleExtensions.Contains(candidate.Extension))
            {
                long len;
                try { len = candidate.Length; }
                catch { continue; }
                if (len <= 0 || len > MaxSubtitleFileBytes) continue;
                subtitleCandidates.Add(candidate);
            }
            else if (MediaFileExtensions.IsPlayableVideoFile(candidate.FullName))
            {
                siblingVideoCount++;
                string sibCode = ExtractLooseSubtitleCodeKey(Path.GetFileNameWithoutExtension(candidate.Name));
                if (string.IsNullOrWhiteSpace(selfCodeKey)
                    || string.IsNullOrWhiteSpace(sibCode)
                    || !string.Equals(sibCode, selfCodeKey, StringComparison.OrdinalIgnoreCase))
                    foreignSiblingVideoCount++;
            }
        }

        if (subtitleCandidates.Count == 0) return [];

        List<FileInfo> matched = subtitleCandidates
            .Where(sub =>
            {
                string subStem = Path.GetFileNameWithoutExtension(sub.Name);
                if (MatchesVideoStem(subStem, videoStem) || MatchesMovieCode(subStem, movieCode))
                    return true;
                if (string.IsNullOrWhiteSpace(movieCode) && !string.IsNullOrWhiteSpace(selfCodeKey))
                {
                    string subKey = ExtractLooseSubtitleCodeKey(subStem);
                    return !string.IsNullOrWhiteSpace(subKey)
                        && string.Equals(subKey, selfCodeKey, StringComparison.OrdinalIgnoreCase);
                }
                return false;
            })
            .ToList();

        // Only allow generic uncoded subtitles (e.g. chinese.srt) in a dedicated single-movie folder
        // (including multi-part CD1/CD2 folders where every sibling video shares this movie's code),
        // never in a library root and never for a subtitle explicitly tagged with another movie's code.
        bool isDedicatedSingleMovieDir = !isLibraryRoot
            && (siblingVideoCount <= 1 || (!string.IsNullOrWhiteSpace(selfCodeKey) && foreignSiblingVideoCount == 0));
        if (matched.Count == 0 && isDedicatedSingleMovieDir)
        {
            matched = subtitleCandidates
                .Where(sub =>
                {
                    string subStem = Path.GetFileNameWithoutExtension(sub.Name);
                    string subCodeKey = ExtractLooseSubtitleCodeKey(subStem);
                    if (string.IsNullOrWhiteSpace(subCodeKey)) return true;
                    return !string.IsNullOrWhiteSpace(selfCodeKey)
                        && string.Equals(subCodeKey, selfCodeKey, StringComparison.OrdinalIgnoreCase);
                })
                .ToList();
        }

        return matched
            .Select(info =>
            {
                string fileName = info.Name;
                string ext = info.Extension;
                long ticks = 0;
                try { ticks = info.LastWriteTimeUtc.Ticks; } catch { }
                (string label, string lang, int priority) = DetectLanguageAndLabel(fileName, videoStem, ext);
                return new DiscoveredSubtitleFile(info.FullName, fileName, ext, label, lang, priority, "sidecar", ticks);
            })
            .OrderBy(item => item.LanguagePriority)
            .ThenBy(item => item.FileName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool MatchesVideoStem(string subStem, string videoStem)
    {
        if (string.IsNullOrEmpty(videoStem)) return false;
        if (subStem.Equals(videoStem, StringComparison.OrdinalIgnoreCase)) return true;
        if (!subStem.StartsWith(videoStem, StringComparison.OrdinalIgnoreCase)) return false;
        if (subStem.Length == videoStem.Length) return true;
        char next = subStem[videoStem.Length];
        return next is '.' or '_' or '-' or ' ';
    }

    internal static bool MatchesMovieCode(string subStem, string? movieCode)
    {
        if (string.IsNullOrWhiteSpace(subStem) || string.IsNullOrWhiteSpace(movieCode)) return false;
        string normalized = MetadataNamingPolicy.NormalizeMovieNumberOrEmpty(movieCode);
        if (normalized.Length == 0) return false;
        string[] tokens = Regex.Matches(normalized, @"[A-Za-z0-9]+", RegexOptions.CultureInvariant)
            .Select(m => m.Value)
            .ToArray();
        if (tokens.Length == 0 || tokens.Sum(t => t.Length) < 3) return false;

        string inner = tokens.Length == 1
            ? Regex.Escape(tokens[0])
            : string.Join(@"[-_\s]?", tokens.Select(Regex.Escape));
        string pattern = $"(?<![A-Za-z0-9]){inner}(?![A-Za-z0-9])";
        return Regex.IsMatch(subStem, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    internal static (string Label, string Language, int Priority) DetectLanguageAndLabel(
        string fileName,
        string videoStem,
        string extension,
        string source = "sidecar")
    {
        string stem = Path.GetFileNameWithoutExtension(fileName);
        string suffix = stem.StartsWith(videoStem, StringComparison.OrdinalIgnoreCase)
            ? stem[videoStem.Length..].TrimStart('.', '_', '-', ' ')
            : stem;
        string tokenLower = suffix.ToLowerInvariant();
        string fullLower = fileName.ToLowerInvariant();
        string extUpper = extension.TrimStart('.').ToUpperInvariant();

        if (ContainsAny(fullLower, ".chs", "_chs", "-chs", ".sc", "_sc", "简体", "简中"))
            return ($"简体中文 ({extUpper})", "zh", 0);
        if (ContainsAny(fullLower, ".cht", "_cht", "-cht", ".tc", "_tc", "繁体", "繁中"))
            return ($"繁体中文 ({extUpper})", "zh", 1);
        if (ContainsAny(tokenLower, "zh", "cn", "chi", "zho", "中文", "中字")
            || ContainsAny(fullLower, ".zh.", ".cn.", ".chi.", ".zh-", "中文", "中字"))
            return ($"中文字幕 ({extUpper})", "zh", 2);
        if (ContainsAny(tokenLower, "ja", "jp", "jpn", "日文", "日字")
            || ContainsAny(fullLower, ".ja.", ".jp.", ".jpn.", "日文"))
            return ($"日文字幕 ({extUpper})", "ja", 3);
        if (ContainsAny(tokenLower, "en", "eng", "英文")
            || ContainsAny(fullLower, ".en.", ".eng."))
            return ($"英文字幕 ({extUpper})", "en", 4);

        string friendly = string.IsNullOrWhiteSpace(suffix)
            ? (string.Equals(source, "managed", StringComparison.OrdinalIgnoreCase) ? $"托管字幕 ({extUpper})" : $"外挂字幕 ({extUpper})")
            : $"{suffix} ({extUpper})";
        return (friendly, "und", 5);
    }

    private static string SanitizeSubtitleStem(string? stem)
    {
        string clean = string.Concat((stem ?? string.Empty).Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).Trim();
        while (clean.EndsWith('.') || clean.EndsWith(' ')) clean = clean[..^1];
        if (string.IsNullOrWhiteSpace(clean) || clean is "." or "..") return "subtitle";
        return clean.Length > 120 ? clean[..120].TrimEnd('.', ' ') : clean;
    }

    private static string ResolveUniqueSubtitlePath(string directory, string stem, string extension)
    {
        string candidate = Path.Combine(directory, stem + extension);
        if (!File.Exists(candidate)) return candidate;
        for (int index = 2; index < 10_000; index++)
        {
            string numbered = Path.Combine(directory, $"{stem}-{index}{extension}");
            if (!File.Exists(numbered)) return numbered;
        }
        return Path.Combine(directory, $"{stem}-{Guid.NewGuid():N}{extension}");
    }

    private static bool ContainsAny(string text, params string[] needles) =>
        needles.Any(needle => text.Contains(needle, StringComparison.OrdinalIgnoreCase));

    internal static string ConvertToWebVtt(string rawText, string extension, double offsetSeconds = 0)
    {
        string ext = (extension ?? ".srt").Trim().ToLowerInvariant();
        double safeOffset = double.IsFinite(offsetSeconds) && offsetSeconds > 0 ? offsetSeconds : 0d;

        return ext switch
        {
            ".ass" or ".ssa" => ConvertAssToWebVtt(rawText, safeOffset),
            ".vtt" => ShiftWebVtt(rawText, safeOffset),
            _ => ConvertSrtToWebVtt(rawText, safeOffset),
        };
    }

    private static string ConvertSrtToWebVtt(string rawText, double offsetSeconds)
    {
        string normalized = NormalizeLineEndings(StripBom(rawText));
        string[] blocks = Regex.Split(normalized.Trim(), @"\n\s*\n");
        var cues = new List<SubtitleCue>(blocks.Length);

        foreach (string block in blocks)
        {
            string[] lines = block.Split('\n');
            int timeLineIndex = -1;
            Match? match = null;
            for (int i = 0; i < Math.Min(lines.Length, 3); i++)
            {
                Match candidate = SrtTimeRangeRegex.Match(lines[i].Trim());
                if (candidate.Success)
                {
                    timeLineIndex = i;
                    match = candidate;
                    break;
                }
            }
            if (match is null || timeLineIndex < 0) continue;

            if (!TryParseTimestamp(match.Groups["start"].Value, out double start)
                || !TryParseTimestamp(match.Groups["end"].Value, out double end))
                continue;

            string text = string.Join("\n", lines.Skip(timeLineIndex + 1)).TrimEnd();
            if (string.IsNullOrWhiteSpace(text)) continue;

            double shiftedEnd = end - offsetSeconds;
            if (shiftedEnd <= 0.01d) continue;
            double shiftedStart = Math.Max(0d, start - offsetSeconds);
            if (shiftedEnd <= shiftedStart) continue;

            cues.Add(new(shiftedStart, shiftedEnd, text));
        }

        return FormatWebVtt(cues);
    }

    private static string ShiftWebVtt(string rawText, double offsetSeconds)
    {
        string normalized = NormalizeLineEndings(StripBom(rawText));
        if (offsetSeconds <= 0.001d)
            return normalized.StartsWith("WEBVTT", StringComparison.OrdinalIgnoreCase)
                ? normalized
                : "WEBVTT\n\n" + normalized.TrimStart();

        var output = new StringBuilder();
        output.AppendLine("WEBVTT");
        output.AppendLine();

        string[] blocks = Regex.Split(normalized.Trim(), @"\n\s*\n");
        foreach (string block in blocks)
        {
            string trimmed = block.Trim();
            if (trimmed.StartsWith("WEBVTT", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("NOTE", StringComparison.OrdinalIgnoreCase))
                continue;

            string[] lines = block.Split('\n');
            int timeIdx = -1;
            Match? match = null;
            for (int i = 0; i < Math.Min(lines.Length, 2); i++)
            {
                Match candidate = SrtTimeRangeRegex.Match(lines[i].Trim());
                if (candidate.Success)
                {
                    timeIdx = i;
                    match = candidate;
                    break;
                }
            }
            if (match is null || timeIdx < 0) continue;
            if (!TryParseTimestamp(match.Groups["start"].Value, out double start)
                || !TryParseTimestamp(match.Groups["end"].Value, out double end))
                continue;

            double shiftedEnd = end - offsetSeconds;
            if (shiftedEnd <= 0.01d) continue;
            double shiftedStart = Math.Max(0d, start - offsetSeconds);
            if (shiftedEnd <= shiftedStart) continue;

            string settings = match.Groups["rest"].Value;
            output.Append(FormatVttTimestamp(shiftedStart))
                  .Append(" --> ")
                  .Append(FormatVttTimestamp(shiftedEnd))
                  .AppendLine(settings);
            for (int i = timeIdx + 1; i < lines.Length; i++)
                output.AppendLine(lines[i]);
            output.AppendLine();
        }
        return output.ToString();
    }

    private static string ConvertAssToWebVtt(string rawText, double offsetSeconds)
    {
        string normalized = NormalizeLineEndings(StripBom(rawText));
        string[] lines = normalized.Split('\n');
        bool inEvents = false;
        string[]? formatColumns = null;
        int startIdx = -1;
        int endIdx = -1;
        int textIdx = -1;
        var cues = new List<SubtitleCue>();

        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                inEvents = line.Equals("[Events]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inEvents) continue;

            if (line.StartsWith("Format:", StringComparison.OrdinalIgnoreCase))
            {
                formatColumns = line["Format:".Length..]
                    .Split(',')
                    .Select(col => col.Trim())
                    .ToArray();
                startIdx = Array.FindIndex(formatColumns, c => c.Equals("Start", StringComparison.OrdinalIgnoreCase));
                endIdx = Array.FindIndex(formatColumns, c => c.Equals("End", StringComparison.OrdinalIgnoreCase));
                textIdx = Array.FindIndex(formatColumns, c => c.Equals("Text", StringComparison.OrdinalIgnoreCase));
                continue;
            }

            if (!line.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase))
                continue;

            if (formatColumns is null || startIdx < 0 || endIdx < 0 || textIdx < 0)
            {
                // Standard ASS/SSA dialogue column defaults
                startIdx = 1;
                endIdx = 2;
                textIdx = 9;
                formatColumns = new string[10];
            }

            int fieldCount = Math.Max(formatColumns.Length, textIdx + 1);
            string body = line["Dialogue:".Length..].TrimStart();
            string[] parts = body.Split(',', fieldCount);
            if (parts.Length <= textIdx) continue;

            if (!TryParseTimestamp(parts[startIdx].Trim(), out double start)
                || !TryParseTimestamp(parts[endIdx].Trim(), out double end))
                continue;

            string cleanedText = AssOverrideTagRegex.Replace(parts[textIdx], "")
                .Replace(@"\N", "\n", StringComparison.OrdinalIgnoreCase)
                .Replace(@"\h", " ", StringComparison.OrdinalIgnoreCase)
                .Trim();
            if (string.IsNullOrWhiteSpace(cleanedText)) continue;

            double shiftedEnd = end - offsetSeconds;
            if (shiftedEnd <= 0.01d) continue;
            double shiftedStart = Math.Max(0d, start - offsetSeconds);
            if (shiftedEnd <= shiftedStart) continue;

            cues.Add(new(shiftedStart, shiftedEnd, cleanedText));
        }

        cues.Sort((a, b) => a.Start.CompareTo(b.Start));
        return FormatWebVtt(cues);
    }

    private static string FormatWebVtt(IReadOnlyList<SubtitleCue> cues)
    {
        var sb = new StringBuilder();
        sb.AppendLine("WEBVTT");
        sb.AppendLine();
        foreach (SubtitleCue cue in cues)
        {
            sb.Append(FormatVttTimestamp(cue.Start))
              .Append(" --> ")
              .Append(FormatVttTimestamp(cue.End))
              .AppendLine(" line:92% align:center");
            sb.AppendLine(CleanSubtitleMojibake(cue.Text));
            sb.AppendLine();
        }
        return sb.ToString();
    }

    internal static string CleanSubtitleMojibake(string text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains('â')) return text;
        return text
            .Replace("â\u0099¥", "♥", StringComparison.Ordinal)
            .Replace("â¥", "♥", StringComparison.Ordinal)
            .Replace("â\u0099¡", "♡", StringComparison.Ordinal)
            .Replace("â¡", "♡", StringComparison.Ordinal)
            .Replace("â\u0099ª", "♪", StringComparison.Ordinal)
            .Replace("âª", "♪", StringComparison.Ordinal)
            .Replace("â\u0099«", "♫", StringComparison.Ordinal)
            .Replace("â\u0080¦", "…", StringComparison.Ordinal)
            .Replace("â¦", "…", StringComparison.Ordinal)
            .Replace("â\u0080\u0094", "—", StringComparison.Ordinal)
            .Replace("â\u0080\u0093", "–", StringComparison.Ordinal)
            .Replace("â\u0080\u009c", "“", StringComparison.Ordinal)
            .Replace("â\u0080\u009d", "”", StringComparison.Ordinal)
            .Replace("â\u0080\u0098", "‘", StringComparison.Ordinal)
            .Replace("â\u0080\u0099", "’", StringComparison.Ordinal);
    }

    internal static bool TryParseTimestamp(string raw, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string normalized = raw.Trim().Replace(',', '.');
        string[] segments = normalized.Split(':');
        if (segments.Length is < 2 or > 3) return false;

        int offset = segments.Length == 3 ? 0 : -1;
        int hours = 0;
        if (segments.Length == 3 && !int.TryParse(segments[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out hours))
            return false;
        if (!int.TryParse(segments[1 + offset], NumberStyles.Integer, CultureInfo.InvariantCulture, out int minutes))
            return false;

        string secPart = segments[2 + offset];
        string[] secPieces = secPart.Split('.', 2);
        if (!int.TryParse(secPieces[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int wholeSec))
            return false;

        int ms = 0;
        if (secPieces.Length == 2 && secPieces[1].Length > 0)
        {
            string frac = secPieces[1];
            if (frac.Length == 1) frac += "00";
            else if (frac.Length == 2) frac += "0";
            else if (frac.Length > 3) frac = frac[..3];
            if (!int.TryParse(frac, NumberStyles.Integer, CultureInfo.InvariantCulture, out ms))
                return false;
        }

        seconds = (hours * 3600d) + (minutes * 60d) + wholeSec + (ms / 1000d);
        return double.IsFinite(seconds) && seconds >= 0d;
    }

    internal static string FormatVttTimestamp(double seconds)
    {
        long totalMs = Math.Max(0L, (long)Math.Round(seconds * 1000d, MidpointRounding.AwayFromZero));
        long hrs = totalMs / 3_600_000L;
        long mins = (totalMs % 3_600_000L) / 60_000L;
        long secs = (totalMs % 60_000L) / 1000L;
        long ms = totalMs % 1000L;
        return $"{hrs:00}:{mins:00}:{secs:00}.{ms:000}";
    }

    private static string StripBom(string value) =>
        value.Length > 0 && value[0] == '\uFEFF' ? value[1..] : value;

    private static string NormalizeLineEndings(string value) =>
        value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private async Task<string> ReadAndConvertFileToWebVttAsync(
        string filePath,
        string extension,
        double offsetSeconds,
        string? ffmpegPath,
        CancellationToken token)
    {
        byte[] bytes = await File.ReadAllBytesAsync(filePath, token);
        string? decoded = TryDecodeUnicodeBytes(bytes);
        if (decoded is not null)
            return ConvertToWebVtt(decoded, extension, offsetSeconds);

        if (!string.IsNullOrWhiteSpace(ffmpegPath))
        {
            foreach (string charset in new[] { "GB18030", "SHIFT_JIS" })
            {
                string? vtt = await TryConvertWithFfmpegAsync(ffmpegPath!, filePath, charset, token);
                if (!string.IsNullOrWhiteSpace(vtt))
                    return offsetSeconds > 0.001d ? ShiftWebVtt(vtt, offsetSeconds) : vtt;
            }
        }

        return ConvertToWebVtt(Encoding.Latin1.GetString(bytes), extension, offsetSeconds);
    }

    private static string? TryDecodeUnicodeBytes(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static async Task<string?> TryConvertWithFfmpegAsync(
        string ffmpegPath,
        string subtitlePath,
        string charset,
        CancellationToken token)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        var startInfo = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (string arg in new[] { "-hide_banner", "-loglevel", "error", "-sub_charenc", charset, "-i", subtitlePath, "-f", "webvtt", "pipe:1" })
            startInfo.ArgumentList.Add(arg);

        using Process? process = Process.Start(startInfo);
        if (process is null) return null;
        try { process.StandardInput.Close(); } catch { }
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(cts.Token);
        Task<string> stderrTask = process.StandardError.ReadToEndAsync(cts.Token);
        try
        {
            await process.WaitForExitAsync(cts.Token);
            string output = await stdoutTask;
            _ = await stderrTask;
            return process.ExitCode == 0 && output.Contains("WEBVTT", StringComparison.OrdinalIgnoreCase) ? output : null;
        }
        catch
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            return null;
        }
    }

    private async Task<string?> ResolveFfmpegPathAsync(CancellationToken token)
    {
        string? configured = null;
        try
        {
            FfmpegPluginSettingsDto dto = await ffmpegSettings.ReadAsync(token);
            configured = dto.ExecutablePath;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Ignore settings errors and probe default locations.
        }
        FfmpegLookupResult lookup = ffmpegLocator.Locate(configured);
        return lookup.Found && !string.IsNullOrWhiteSpace(lookup.Path) ? lookup.Path : null;
    }

    private async Task<MovieVideoContext?> ResolveMovieVideoContextAsync(long movieId, long? mediaFileId, CancellationToken token)
    {
        if (!File.Exists(databasePath)) return null;
        using (SqlitePriority.EnterForeground())
        {
            await using SqliteConnection connection = await SqlitePriority.OpenAsync(databasePath, SqliteOpenMode.ReadOnly, token);
            string? movieCode = null;
            await using (SqliteCommand movieCmd = connection.CreateCommand())
            {
                movieCmd.CommandText = "SELECT COALESCE(Code,'') FROM Movies WHERE Id=$movieId LIMIT 1";
                movieCmd.Parameters.AddWithValueSafe("$movieId", movieId);
                object? rawCode = await movieCmd.ExecuteScalarAsync(token);
                if (rawCode is null) return null;
                movieCode = rawCode.ToString();
            }

            await using SqliteCommand command = connection.CreateCommand();
            if (mediaFileId is > 0)
            {
                command.CommandText = """
                    SELECT Id, COALESCE(FilePath,'')
                      FROM MediaFiles
                     WHERE Id=$fileId AND MovieId=$movieId AND MediaType='Video' AND COALESCE(ExistsState,'')<>'Missing'
                     LIMIT 1
                    """;
                command.Parameters.AddWithValueSafe("$fileId", mediaFileId.Value);
                command.Parameters.AddWithValueSafe("$movieId", movieId);
            }
            else
            {
                command.CommandText = """
                    SELECT Id, COALESCE(FilePath,'')
                      FROM MediaFiles
                     WHERE MovieId=$movieId AND MediaType='Video' AND COALESCE(ExistsState,'')<>'Missing'
                     ORDER BY IsPrimary DESC, Id
                     LIMIT 1
                    """;
                command.Parameters.AddWithValueSafe("$movieId", movieId);
            }
            await using SqliteDataReader reader = await command.ExecuteReaderAsync(token);
            if (!await reader.ReadAsync(token))
                return new(mediaFileId ?? 0, string.Empty, movieCode, false);
            long resolvedMediaFileId = reader.GetInt64(0);
            string path = reader.GetString(1);
            await reader.DisposeAsync();

            bool isInLibraryRoot = false;
            string? videoDir = string.IsNullOrWhiteSpace(path) ? null : Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(videoDir))
            {
                string normalizedVideoDir = NormalizeDirectoryPath(videoDir);
                StringComparison pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                try
                {
                    await using SqliteCommand rootCmd = connection.CreateCommand();
                    rootCmd.CommandText = "SELECT FolderPath FROM LibraryFolders WHERE COALESCE(IsEnabled,1)=1 AND trim(COALESCE(FolderPath,''))<>''";
                    await using SqliteDataReader rootReader = await rootCmd.ExecuteReaderAsync(token);
                    while (await rootReader.ReadAsync(token))
                    {
                        string rootPath = rootReader.GetString(0);
                        if (!string.IsNullOrWhiteSpace(rootPath)
                            && string.Equals(normalizedVideoDir, NormalizeDirectoryPath(rootPath), pathComparison))
                        {
                            isInLibraryRoot = true;
                            break;
                        }
                    }
                }
                catch { /* Older test fixtures without LibraryFolders table fall back safely */ }
            }
            return new(resolvedMediaFileId, path, movieCode, isInLibraryRoot);
        }
    }

    private static async Task<bool> HasColumnAsync(SqliteConnection db, string table, string column, CancellationToken token)
    {
        await using SqliteCommand cmd = db.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM pragma_table_info($table) WHERE name=$column";
        cmd.Parameters.AddWithValueSafe("$table", table);
        cmd.Parameters.AddWithValueSafe("$column", column);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(token) ?? 0L) > 0;
    }

    private sealed record MovieVideoContext(long MediaFileId, string FilePath, string? MovieCode, bool IsInLibraryRoot = false);
    private sealed record SubtitleCue(double Start, double End, string Text);
}
