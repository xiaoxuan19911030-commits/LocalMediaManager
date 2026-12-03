using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record VisualDuplicateScanCommand(
    string Scope = "uncoded",
    long? LibraryId = null,
    int MaxDistance = 10);

public sealed record VisualDuplicateItemDto(
    long MovieId,
    long MediaFileId,
    string Code,
    string Title,
    string FileName,
    string FilePath,
    long FileSize,
    int ResolutionWidth,
    int ResolutionHeight,
    double DurationSeconds,
    long EstimatedBitrateKbps,
    string LibraryName,
    string SourceType,
    string? Edition,
    int Rating,
    bool Favorite,
    string Recommendation,
    IReadOnlyList<string> RecommendationReasons,
    bool HasCover = true);

public sealed record VisualDuplicateGroupDto(
    string GroupKey,
    double SimilarityPercent,
    int AverageHammingDistance,
    int Count,
    IReadOnlyList<VisualDuplicateItemDto> Items);

public sealed record VisualDuplicateStatusDto(
    string State,
    string Scope,
    long? LibraryId,
    int MaxDistance,
    int TotalCandidates,
    int Processed,
    int CachedHits,
    int NewlyExtracted,
    int FailedCount,
    bool FfmpegAvailable,
    string? ScannedAt,
    string? Error,
    IReadOnlyList<VisualDuplicateGroupDto> Groups);

public sealed record VideoVisualFingerprint(
    long MovieId,
    long MediaFileId,
    long FileSize,
    long LastWriteTicks,
    double DurationSeconds,
    IReadOnlyList<ulong> FrameHashes);

public sealed record VisualDuplicateCandidate(
    long MovieId,
    long MediaFileId,
    string Code,
    string Title,
    string FileName,
    string FilePath,
    long FileSize,
    int ResolutionWidth,
    int ResolutionHeight,
    double DurationSeconds,
    string LibraryName,
    string SourceType,
    string? Edition,
    int Rating,
    bool Favorite,
    VideoVisualFingerprint Fingerprint,
    bool HasCover = true);

public sealed class VisualDuplicateService(
    string databasePath,
    MediaStoragePathResolver mediaStorage,
    FfmpegLocator ffmpegLocator,
    FfmpegPluginSettingsService ffmpegSettings)
{
    private const int HashByteLength = 72; // 9x8 8-bit grayscale
    private readonly object stateLock = new();
    private CancellationTokenSource? activeCts;
    private Task? activeTask;
    private VisualDuplicateStatusDto latestStatus = new(
        "Idle", "uncoded", null, 10, 0, 0, 0, 0, 0, true, null, null, []);

    public VisualDuplicateStatusDto GetStatus()
    {
        lock (stateLock)
            return latestStatus;
    }

    public async Task<VisualDuplicateStatusDto> StartScanAsync(VisualDuplicateScanCommand? command, CancellationToken token)
    {
        string scope = string.Equals(command?.Scope, "all", StringComparison.OrdinalIgnoreCase) ? "all" : "uncoded";
        long? libraryId = command?.LibraryId is > 0 ? command.LibraryId : null;
        int maxDistance = Math.Clamp(command?.MaxDistance ?? 10, 2, 24);
        string? ffmpegPath = await ResolveFfmpegPathAsync(token);

        CancellationTokenSource? previousCts;
        lock (stateLock)
        {
            if (activeTask is not null && !activeTask.IsCompleted)
                return latestStatus;

            previousCts = activeCts;
            activeCts = new CancellationTokenSource();
            latestStatus = new(
                ffmpegPath is null ? "Failed" : "Running",
                scope,
                libraryId,
                maxDistance,
                0, 0, 0, 0, 0,
                ffmpegPath is not null,
                DateTimeOffset.UtcNow.ToString("O"),
                ffmpegPath is null ? "未检测到 FFmpeg，无法抽取关键帧进行视觉去重。" : null,
                []);

            if (ffmpegPath is null)
            {
                activeCts.Dispose();
                activeCts = null;
                return latestStatus;
            }

            CancellationToken scanToken = activeCts.Token;
            activeTask = Task.Run(() => RunScanAsync(scope, libraryId, maxDistance, ffmpegPath, scanToken), CancellationToken.None);
        }

        previousCts?.Dispose();
        return GetStatus();
    }

    public VisualDuplicateStatusDto Cancel()
    {
        lock (stateLock)
        {
            if (activeCts is not null && activeTask is not null && !activeTask.IsCompleted)
            {
                try { activeCts.Cancel(); } catch { }
                latestStatus = latestStatus with { State = "Cancelled", Error = "用户已取消视觉查重扫描。" };
            }
            return latestStatus;
        }
    }

    internal static (ulong Hash, bool IsFlat) ComputeDHash64(ReadOnlySpan<byte> gray9x8)
    {
        if (gray9x8.Length != HashByteLength)
            return (0UL, true);

        byte min = byte.MaxValue;
        byte max = byte.MinValue;
        for (int i = 0; i < gray9x8.Length; i++)
        {
            byte v = gray9x8[i];
            if (v < min) min = v;
            if (v > max) max = v;
        }
        if (max - min < 12)
            return (0UL, true);

        ulong hash = 0UL;
        int bit = 0;
        for (int y = 0; y < 8; y++)
        {
            int rowOffset = y * 9;
            for (int x = 0; x < 8; x++)
            {
                if (gray9x8[rowOffset + x] > gray9x8[rowOffset + x + 1])
                    hash |= 1UL << bit;
                bit++;
            }
        }
        return (hash, false);
    }

    internal static int HammingDistance(ulong a, ulong b) => BitOperations.PopCount(a ^ b);

    internal static (bool Matched, double AvgDistance) CompareFingerprints(
        VideoVisualFingerprint a,
        VideoVisualFingerprint b,
        int maxDistance)
    {
        if (a.FrameHashes.Count == 0 || b.FrameHashes.Count == 0)
            return (false, 64d);

        if (a.DurationSeconds > 0 && b.DurationSeconds > 0)
        {
            double tolerance = Math.Max(20d, Math.Max(a.DurationSeconds, b.DurationSeconds) * 0.18d);
            if (Math.Abs(a.DurationSeconds - b.DurationSeconds) > tolerance)
                return (false, 64d);
        }

        int len = Math.Min(a.FrameHashes.Count, b.FrameHashes.Count);
        int compared = 0;
        int totalDist = 0;
        for (int i = 0; i < len; i++)
        {
            ulong ha = a.FrameHashes[i];
            ulong hb = b.FrameHashes[i];
            if (ha == 0UL || hb == 0UL) continue;
            totalDist += HammingDistance(ha, hb);
            compared++;
        }

        if (compared == 0) return (false, 64d);
        int maxValidAvailable = Math.Min(
            a.FrameHashes.Count(h => h != 0UL),
            b.FrameHashes.Count(h => h != 0UL));
        if (maxValidAvailable >= 2 && compared < 2)
            return (false, 64d);

        double avg = totalDist / (double)compared;
        return (avg <= maxDistance, avg);
    }

    internal static IReadOnlyList<VisualDuplicateGroupDto> ClusterGroups(
        IReadOnlyList<VisualDuplicateCandidate> items,
        int maxDistance)
    {
        if (items.Count < 2) return [];

        int n = items.Count;
        int[] parent = new int[n];
        for (int i = 0; i < n; i++) parent[i] = i;

        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }
            return x;
        }

        void Union(int a, int b)
        {
            int ra = Find(a);
            int rb = Find(b);
            if (ra != rb) parent[rb] = ra;
        }

        var edgeDistances = new List<(int A, int B, double Dist)>();
        for (int i = 0; i < n; i++)
        {
            for (int j = i + 1; j < n; j++)
            {
                if (items[i].MovieId == items[j].MovieId) continue;
                (bool matched, double avgDist) = CompareFingerprints(
                    items[i].Fingerprint, items[j].Fingerprint, maxDistance);
                if (matched)
                {
                    Union(i, j);
                    edgeDistances.Add((i, j, avgDist));
                }
            }
        }

        var clusters = new Dictionary<int, List<int>>();
        for (int i = 0; i < n; i++)
        {
            int root = Find(i);
            if (!clusters.TryGetValue(root, out List<int>? list))
            {
                list = [];
                clusters[root] = list;
            }
            list.Add(i);
        }

        var groups = new List<VisualDuplicateGroupDto>();
        foreach (KeyValuePair<int, List<int>> entry in clusters)
        {
            if (entry.Value.Count < 2) continue;
            var memberSet = new HashSet<int>(entry.Value);
            double[] relevantDistances = edgeDistances
                .Where(e => memberSet.Contains(e.A) && memberSet.Contains(e.B))
                .Select(e => e.Dist)
                .ToArray();
            double avgDist = relevantDistances.Length > 0 ? relevantDistances.Average() : 0d;
            double similarity = Math.Round(Math.Clamp((1d - (avgDist / 64d)) * 100d, 0d, 100d), 1);

            List<VisualDuplicateCandidate> ordered = entry.Value
                .Select(idx => items[idx])
                .OrderByDescending(c => (long)Math.Max(0, c.ResolutionWidth) * Math.Max(0, c.ResolutionHeight))
                .ThenByDescending(c => EstimateBitrateKbps(c.FileSize, c.DurationSeconds))
                .ThenByDescending(c => c.FileSize)
                .ThenByDescending(c => c.Favorite ? 1 : 0)
                .ThenByDescending(c => c.Rating)
                .ThenBy(c => c.MovieId)
                .ToList();

            VisualDuplicateCandidate best = ordered[0];
            VisualDuplicateCandidate runnerUp = ordered[1];
            var reasons = BuildKeepReasons(best, runnerUp);

            var dtoItems = new List<VisualDuplicateItemDto>(ordered.Count);
            for (int i = 0; i < ordered.Count; i++)
            {
                VisualDuplicateCandidate c = ordered[i];
                dtoItems.Add(new(
                    c.MovieId,
                    c.MediaFileId,
                    c.Code,
                    c.Title,
                    c.FileName,
                    c.FilePath,
                    c.FileSize,
                    c.ResolutionWidth,
                    c.ResolutionHeight,
                    c.DurationSeconds,
                    EstimateBitrateKbps(c.FileSize, c.DurationSeconds),
                    c.LibraryName,
                    c.SourceType,
                    c.Edition,
                    c.Rating,
                    c.Favorite,
                    i == 0 ? "建议保留" : "候选清理",
                    i == 0 ? reasons : [],
                    c.HasCover));
            }

            string groupKey = $"visual-{best.MovieId}";
            groups.Add(new(groupKey, similarity, (int)Math.Round(avgDist), dtoItems.Count, dtoItems));
        }

        return groups
            .OrderByDescending(g => g.SimilarityPercent)
            .ThenByDescending(g => g.Items.Sum(i => i.FileSize))
            .ToArray();
    }

    private static IReadOnlyList<string> BuildKeepReasons(VisualDuplicateCandidate best, VisualDuplicateCandidate other)
    {
        var reasons = new List<string>();
        long bestPx = (long)Math.Max(0, best.ResolutionWidth) * Math.Max(0, best.ResolutionHeight);
        long otherPx = (long)Math.Max(0, other.ResolutionWidth) * Math.Max(0, other.ResolutionHeight);
        if (bestPx > otherPx) reasons.Add("分辨率更高");
        if (EstimateBitrateKbps(best.FileSize, best.DurationSeconds) > EstimateBitrateKbps(other.FileSize, other.DurationSeconds))
            reasons.Add("码率更高");
        if (best.FileSize > other.FileSize) reasons.Add("文件体积更完整");
        if (best.Favorite && !other.Favorite) reasons.Add("已收藏");
        if (reasons.Count == 0) reasons.Add("综合质量较优");
        return reasons;
    }

    internal static long EstimateBitrateKbps(long fileSizeBytes, double durationSeconds)
    {
        if (fileSizeBytes <= 0 || durationSeconds <= 1d) return 0;
        return (long)Math.Round((fileSizeBytes * 8d) / (durationSeconds * 1000d));
    }

    private async Task RunScanAsync(string scope, long? libraryId, int maxDistance, string ffmpegPath, CancellationToken token)
    {
        try
        {
            List<DbMovieRow> rows = await QueryCandidatesAsync(scope, libraryId, token);
            string cacheDir = await mediaStorage.ResolveVisualFingerprintCacheDirectoryAsync(token);
            string indexPath = Path.Combine(cacheDir, "index.json");
            Dictionary<string, VideoVisualFingerprint> cache = LoadIndex(indexPath);

            UpdateStatus(s => s with { TotalCandidates = rows.Count });

            var candidates = new List<VisualDuplicateCandidate>(rows.Count);
            var extractionTargets = new List<DbMovieRow>();
            int cacheHits = 0;
            int processed = 0;

            foreach (DbMovieRow row in rows)
            {
                token.ThrowIfCancellationRequested();
                var fi = new FileInfo(row.FilePath);
                if (!fi.Exists)
                {
                    processed++;
                    continue;
                }
                string key = FingerprintKey(row.MovieId, row.MediaFileId, fi.Length, fi.LastWriteTimeUtc.Ticks);
                if (cache.TryGetValue(key, out VideoVisualFingerprint? cached) && cached.FrameHashes.Count > 0)
                {
                    cacheHits++;
                    processed++;
                    candidates.Add(ToCandidate(row, cached));
                }
                else
                {
                    extractionTargets.Add(row);
                }
            }

            UpdateStatus(s => s with { Processed = processed, CachedHits = cacheHits });

            int newlyExtracted = 0;
            int failed = 0;
            using var gate = new SemaphoreSlim(2, 2);
            object mergeLock = new();

            await Parallel.ForEachAsync(extractionTargets, new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = token }, async (row, ct) =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    var fi = new FileInfo(row.FilePath);
                    if (!fi.Exists) return;
                    VideoVisualFingerprint? extracted = await ExtractFingerprintAsync(ffmpegPath, row, fi, ct);
                    lock (mergeLock)
                    {
                        processed++;
                        if (extracted is not null)
                        {
                            newlyExtracted++;
                            string key = FingerprintKey(row.MovieId, row.MediaFileId, fi.Length, fi.LastWriteTimeUtc.Ticks);
                            cache[key] = extracted;
                            candidates.Add(ToCandidate(row, extracted));
                        }
                        else
                        {
                            failed++;
                        }
                        UpdateStatus(s => s with
                        {
                            Processed = processed,
                            NewlyExtracted = newlyExtracted,
                            FailedCount = failed,
                        });
                    }
                }
                finally
                {
                    gate.Release();
                }
            });

            if (newlyExtracted > 0)
                SaveIndex(cacheDir, indexPath, cache);

            IReadOnlyList<VisualDuplicateGroupDto> groups = ClusterGroups(candidates, maxDistance);
            UpdateStatus(s => s with
            {
                State = "Completed",
                Processed = processed,
                CachedHits = cacheHits,
                NewlyExtracted = newlyExtracted,
                FailedCount = failed,
                ScannedAt = DateTimeOffset.UtcNow.ToString("O"),
                Groups = groups,
            });
        }
        catch (OperationCanceledException)
        {
            UpdateStatus(s => s with { State = "Cancelled", Error = "视觉查重扫描已取消。" });
        }
        catch (Exception error)
        {
            UpdateStatus(s => s with { State = "Failed", Error = error.Message });
        }
    }

    private void UpdateStatus(Func<VisualDuplicateStatusDto, VisualDuplicateStatusDto> updater)
    {
        lock (stateLock)
            latestStatus = updater(latestStatus);
    }

    private static VisualDuplicateCandidate ToCandidate(DbMovieRow row, VideoVisualFingerprint fp) =>
        new(
            row.MovieId,
            row.MediaFileId,
            row.Code,
            row.Title,
            row.FileName,
            row.FilePath,
            row.FileSize,
            row.ResolutionWidth,
            row.ResolutionHeight,
            row.DurationSeconds > 0 ? row.DurationSeconds : fp.DurationSeconds,
            row.LibraryName,
            row.SourceType,
            row.Edition,
            row.Rating,
            row.Favorite,
            fp,
            row.HasCover);

    private static async Task<VideoVisualFingerprint?> ExtractFingerprintAsync(
        string ffmpegPath,
        DbMovieRow row,
        FileInfo fi,
        CancellationToken token)
    {
        double duration = row.DurationSeconds;
        double[] sampleSeconds = duration > 10d
            ? [Math.Max(1d, duration * 0.20d), Math.Max(2d, duration * 0.50d), Math.Max(3d, duration * 0.80d)]
            : duration > 0.5d
                ? [Math.Max(0.1d, duration * 0.20d), Math.Max(0.2d, duration * 0.50d), Math.Max(0.3d, duration * 0.80d)]
                : [15d, 60d, 180d];

        var hashes = new List<ulong>(sampleSeconds.Length);
        int nonFlatCount = 0;
        foreach (double sec in sampleSeconds)
        {
            token.ThrowIfCancellationRequested();
            ulong hash = await SampleSingleFrameDHashAsync(ffmpegPath, row.FilePath, sec, token);
            if (hash != 0UL) nonFlatCount++;
            hashes.Add(hash);
        }
        if (nonFlatCount == 0) return null;
        return new(row.MovieId, row.MediaFileId, fi.Length, fi.LastWriteTimeUtc.Ticks, duration, hashes);
    }

    private static async Task<ulong> SampleSingleFrameDHashAsync(
        string ffmpegPath,
        string videoPath,
        double second,
        CancellationToken token)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        var startInfo = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string arg in new[]
        {
            "-hide_banner", "-loglevel", "error",
            "-ss", second.ToString("0.###", CultureInfo.InvariantCulture),
            "-i", videoPath,
            "-frames:v", "1",
            "-vf", "scale=9:8,format=gray",
            "-f", "rawvideo", "pipe:1",
        })
        {
            startInfo.ArgumentList.Add(arg);
        }

        using Process? process = Process.Start(startInfo);
        if (process is null) return 0UL;
        try { process.StandardInput.Close(); } catch { }

        byte[] buffer = new byte[HashByteLength];
        int totalRead = 0;
        Task<string> stderrTask = process.StandardError.ReadToEndAsync(cts.Token);
        try
        {
            Stream stdout = process.StandardOutput.BaseStream;
            while (totalRead < HashByteLength)
            {
                int read = await stdout.ReadAsync(buffer.AsMemory(totalRead, HashByteLength - totalRead), cts.Token);
                if (read <= 0) break;
                totalRead += read;
            }
            await process.WaitForExitAsync(cts.Token);
            _ = await stderrTask;
            if (process.ExitCode != 0 || totalRead != HashByteLength)
                return 0UL;
            (ulong hash, bool isFlat) = ComputeDHash64(buffer);
            return isFlat ? 0UL : hash;
        }
        catch
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            return 0UL;
        }
    }

    internal async Task<List<DbMovieRow>> QueryCandidatesAsync(string scope, long? libraryId, CancellationToken token)
    {
        var result = new List<DbMovieRow>();
        if (!File.Exists(databasePath)) return result;

        await using SqliteConnection connection = await SqlitePriority.OpenAsync(databasePath, SqliteOpenMode.ReadOnly, token);
        bool hasEdition = await ColumnExistsAsync(connection, "MediaFiles", "Edition", token);
        bool hasResWidth = await ColumnExistsAsync(connection, "MediaFiles", "ResolutionWidth", token);
        bool hasResHeight = await ColumnExistsAsync(connection, "MediaFiles", "ResolutionHeight", token);
        bool hasLibraryType = await ColumnExistsAsync(connection, "Libraries", "LibraryType", token);
        bool hasIsFolder = await ColumnExistsAsync(connection, "Libraries", "IsFolder", token);

        string resCols = (hasResWidth && hasResHeight) ? "COALESCE(f.ResolutionWidth,0), COALESCE(f.ResolutionHeight,0)" : "0, 0";
        string editionCol = hasEdition ? "f.Edition" : "NULL";
        string libTypeFilter = (hasLibraryType && hasIsFolder)
            ? "(trim(COALESCE(m.Code,''))='' OR l.LibraryType IN ('Local','Folder','FolderCollection') OR COALESCE(l.IsFolder,0)=1)"
            : hasLibraryType
                ? "(trim(COALESCE(m.Code,''))='' OR l.LibraryType IN ('Local','Folder','FolderCollection'))"
                : "trim(COALESCE(m.Code,''))=''";

        var whereParts = new List<string>
        {
            "f.MediaType='Video'",
            "COALESCE(f.ExistsState,'')<>'Missing'",
            "COALESCE(f.FilePath,'')<>''",
        };
        if (scope == "uncoded")
            whereParts.Add(libTypeFilter);
        if (libraryId is > 0)
            whereParts.Add("f.LibraryId=$libraryId");

        bool hasImagesTable = await TableExistsAsync(connection, "Images", token);
        string hasCoverExpr = hasImagesTable
            ? "EXISTS(SELECT 1 FROM Images i WHERE i.MovieId=m.Id AND COALESCE(i.FilePath,'')<>'')"
            : "0";

        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT m.Id,
                   f.Id,
                   COALESCE(m.Code,''),
                   COALESCE(m.Title,''),
                   COALESCE(f.FileName,''),
                   COALESCE(f.FilePath,''),
                   COALESCE(f.FileSize,0),
                   {resCols},
                   COALESCE(NULLIF(f.DurationSeconds,0), m.DurationSeconds, 0),
                   COALESCE(l.Name,''),
                   COALESCE(f.SourceType,''),
                   {editionCol},
                   CAST(ROUND(COALESCE(s.UserRating,0)) AS INTEGER),
                   COALESCE(s.IsFavorite,0),
                   {hasCoverExpr}
              FROM Movies m
              JOIN MediaFiles f ON f.MovieId=m.Id AND f.IsPrimary=1
              LEFT JOIN Libraries l ON l.Id=f.LibraryId
              LEFT JOIN UserMovieState s ON s.MovieId=m.Id
             WHERE {string.Join(" AND ", whereParts)}
             ORDER BY m.Id
            """;
        if (libraryId is > 0)
            command.Parameters.AddWithValue("$libraryId", libraryId.Value);

        await using SqliteDataReader reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token))
        {
            string filePath = reader.GetString(5);
            if (!MediaFileExtensions.IsPlayableVideoFile(filePath)) continue;
            result.Add(new(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                filePath,
                reader.GetInt64(6),
                reader.GetInt32(7),
                reader.GetInt32(8),
                Convert.ToDouble(reader.GetValue(9), CultureInfo.InvariantCulture),
                reader.GetString(10),
                reader.GetString(11),
                reader.IsDBNull(12) ? null : reader.GetString(12),
                reader.GetInt32(13),
                reader.GetInt64(14) == 1,
                Convert.ToInt64(reader.GetValue(15), CultureInfo.InvariantCulture) == 1));
        }
        return result;
    }

    private static async Task<bool> TableExistsAsync(SqliteConnection connection, string table, CancellationToken token)
    {
        await using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$name LIMIT 1";
        cmd.Parameters.AddWithValue("$name", table);
        return await cmd.ExecuteScalarAsync(token) is not null;
    }

    private static async Task<bool> ColumnExistsAsync(SqliteConnection connection, string table, string column, CancellationToken token)
    {
        await using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({table})";
        await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token))
        {
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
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
            // Ignore settings read errors and fall back to locator probes.
        }
        FfmpegLookupResult lookup = ffmpegLocator.Locate(configured);
        return lookup.Found && !string.IsNullOrWhiteSpace(lookup.Path) ? lookup.Path : null;
    }

    private static string FingerprintKey(long movieId, long mediaFileId, long fileSize, long lastWriteTicks) =>
        $"{movieId}:{mediaFileId}:{fileSize:x}:{lastWriteTicks:x}";

    private static Dictionary<string, VideoVisualFingerprint> LoadIndex(string indexPath)
    {
        try
        {
            if (!File.Exists(indexPath)) return new(StringComparer.Ordinal);
            var parsed = JsonSerializer.Deserialize<Dictionary<string, VideoVisualFingerprint>>(File.ReadAllText(indexPath));
            return parsed is null
                ? new(StringComparer.Ordinal)
                : new(parsed, StringComparer.Ordinal);
        }
        catch
        {
            return new(StringComparer.Ordinal);
        }
    }

    private static void SaveIndex(string cacheDir, string indexPath, Dictionary<string, VideoVisualFingerprint> cache)
    {
        try
        {
            Directory.CreateDirectory(cacheDir);
            string tempPath = Path.Combine(cacheDir, $"index.{Guid.NewGuid():N}.tmp");
            File.WriteAllText(tempPath, JsonSerializer.Serialize(cache));
            File.Move(tempPath, indexPath, overwrite: true);
        }
        catch
        {
            // Non-fatal: cache write failure does not fail the scan result.
        }
    }

    internal sealed record DbMovieRow(
        long MovieId,
        long MediaFileId,
        string Code,
        string Title,
        string FileName,
        string FilePath,
        long FileSize,
        int ResolutionWidth,
        int ResolutionHeight,
        double DurationSeconds,
        string LibraryName,
        string SourceType,
        string? Edition,
        int Rating,
        bool Favorite,
        bool HasCover = true);
}
