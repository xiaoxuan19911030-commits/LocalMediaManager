using System.Security.Cryptography;
using System.Text;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.Data.Sqlite;
using SkiaSharp;

namespace LocalMediaManager.Bridge;

public sealed record ImageValidationResult(bool Valid, string Status, string? ContentType, int Width, int Height,
    long FileSize, string? Sha256, string? Error);

public sealed class ImageValidationMemo
{
    private readonly object gate = new();
    private readonly Dictionary<string,(ImageValidationResult Value,long Expires)> values = new(StringComparer.OrdinalIgnoreCase);
    private readonly int capacity; private readonly long lifetimeMs;
    public ImageValidationMemo(int capacity = 512, TimeSpan? lifetime = null) { this.capacity=Math.Max(1,capacity); lifetimeMs=(long)(lifetime??TimeSpan.FromSeconds(2)).TotalMilliseconds; }
    public bool TryGet(string path,string? declaredContentType,out ImageValidationResult result) { var key=ImageFileValidator.Identity(path,declaredContentType); lock(gate) { if(values.TryGetValue(key,out var item)&&item.Expires>Environment.TickCount64){result=item.Value;return true;} values.Remove(key); result=null!; return false; } }
    public void Set(string path,string? declaredContentType,ImageValidationResult result) { if(!result.Valid)return; var key=ImageFileValidator.Identity(path,declaredContentType); lock(gate){long now=Environment.TickCount64;if(!values.ContainsKey(key)&&values.Count>=capacity){foreach(var expired in values.Where(x=>x.Value.Expires<=now).Select(x=>x.Key).ToArray())values.Remove(expired);if(values.Count>=capacity)values.Remove(values.MinBy(x=>x.Value.Expires).Key);}values[key]=(result,now+lifetimeMs);} }
}

public sealed record ImageAssetDto(long Id, string Type, string? Url, string Ownership, bool Locked, bool Derived,
    bool Primary, string ValidationStatus, int Width, int Height, long FileSize, string? Provider, string? DownloadedAt, string? Directory);

public sealed record ImageAssetContent(string Path, string ContentType);
public sealed record ImageAssetStatusDto(long Id, string Type, string Status, string CacheStatus, string? Url, string? Message);
public sealed record ImageCenterStatusDto(long MovieId, long TotalImages, long NormalImages, long MissingImages,
    long InvalidCacheEntries, long FailedImages, IReadOnlyList<ImageAssetStatusDto> Assets);
public sealed record ImageLockCommand(bool Locked);
public sealed record ImageMutationResult(bool Changed, string Message);
public sealed record ImageCachePreview(long Entries, long ExistingEntries, long MissingEntries, long Bytes,
    string ConfirmationToken, IReadOnlyList<string> Warnings);
public sealed record ImageCacheCleanupCommand(string ConfirmationToken);
public sealed record ImageCacheCleanupResult(long DeletedEntries, long DeletedBytes, long FailedEntries, string Message);
public sealed record ImageCacheRebuildLaunchResult(long TaskId, string Status, long TotalItems, string Message);

public static class ImageFileValidator
{
    private static long validationCount;
    private static long hashCount;
    private const long MaximumBytes = 64L * 1024 * 1024;
    private static readonly HashSet<string> AllowedDeclaredTypes = new(StringComparer.OrdinalIgnoreCase) {
        "image/jpeg", "image/png", "image/webp", "image/gif"
    };

    public static long ValidationCount => Interlocked.Read(ref validationCount);
    public static long HashCount => Interlocked.Read(ref hashCount);
    public static void ResetCounters() { Interlocked.Exchange(ref validationCount, 0); Interlocked.Exchange(ref hashCount, 0); }

    public static async Task<ImageValidationResult> ValidateAsync(string path, string? declaredContentType = null,
        CancellationToken cancellationToken = default, ImageValidationMemo? memo = null)
    {
        if (memo is not null && memo.TryGet(path, declaredContentType, out ImageValidationResult cached)) {
            PerformanceDiagnosticsRuntime.Service?.Record("Image", "Validate", "IMAGE_VALIDATION_MEMO_HIT", 0, "Reused");
            return cached;
        }
        Interlocked.Increment(ref validationCount);
        long sourceBytes = 0;
        try { sourceBytes = new FileInfo(path).Length; } catch { }
        using IDisposable diagnostics = PerformanceDiagnosticsRuntime.BeginSpan("Image", "Validate", "IMAGE_FILE_CHECK", null,
            new Dictionary<string, object?> { ["pathKey"] = DiagnosticPathKey(path), ["sourceBytes"] = sourceBytes });
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return Store(new(false, "Missing", null, 0, 0, 0, null, "图片文件不存在。"));

        var file = new FileInfo(path);
        if (file.Length < 32)
            return Store(new(false, "Corrupt", null, 0, 0, file.Length, null, "图片文件过小。"));
        if (file.Length > MaximumBytes)
            return Store(new(false, "Unsupported", null, 0, 0, file.Length, null, "图片超过 64 MB 安全限制。"));

        string? normalizedDeclared = declaredContentType?.Split(';', 2)[0].Trim();
        if (!string.IsNullOrWhiteSpace(normalizedDeclared) && !AllowedDeclaredTypes.Contains(normalizedDeclared))
            return Store(new(false, "Unsupported", normalizedDeclared, 0, 0, file.Length, null,
                $"服务器返回的 MIME 不是图片：{normalizedDeclared}"));

        await using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using SKCodec? codec = SKCodec.Create(stream);
        if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0)
            return Store(new(false, "Corrupt", normalizedDeclared, 0, 0, file.Length, null,
                "文件头无法识别为有效图片，可能是 HTML 错误页或损坏文件。"));

        string? detected = codec.EncodedFormat switch {
            SKEncodedImageFormat.Jpeg => "image/jpeg",
            SKEncodedImageFormat.Png => "image/png",
            SKEncodedImageFormat.Webp => "image/webp",
            SKEncodedImageFormat.Gif => "image/gif",
            _ => null,
        };
        if (detected is null)
            return Store(new(false, "Unsupported", normalizedDeclared, codec.Info.Width, codec.Info.Height, file.Length, null,
                $"不支持的图片格式：{codec.EncodedFormat}"));
        if (!string.IsNullOrWhiteSpace(normalizedDeclared) && !string.Equals(normalizedDeclared, detected, StringComparison.OrdinalIgnoreCase))
            return Store(new(false, "Corrupt", normalizedDeclared, codec.Info.Width, codec.Info.Height, file.Length, null,
                $"MIME 与文件头不一致：{normalizedDeclared} / {detected}"));

        stream.Position = 0;
        Interlocked.Increment(ref hashCount);
        string hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken)).ToLowerInvariant();
        return Store(new(true, "Valid", detected, codec.Info.Width, codec.Info.Height, file.Length, hash, null));

        ImageValidationResult Store(ImageValidationResult value) { memo?.Set(path, declaredContentType, value); return value; }
    }

    internal static string Identity(string path, string? declaredContentType)
    {
        string full = Path.GetFullPath(path ?? string.Empty);
        try { FileInfo file = new(full); return $"{full}|{file.Length}|{file.LastWriteTimeUtc.Ticks}|{declaredContentType}"; }
        catch { return $"{full}|missing|{declaredContentType}"; }
    }

    internal static string DiagnosticPathKey(string path)
    {
        string full = Path.GetFullPath(path ?? string.Empty);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full))).ToLowerInvariant()[..16];
    }
}

public sealed class ImageAssetService(string databasePath, string imageRoot, CoverResolver? coverResolver = null, MainWriter? mainWriter = null) : IAsyncDisposable
{
    private const int ReadOnlyOpenTimeoutSeconds = 2;
    private readonly ImageValidationMemo readValidationMemo = new(capacity: 4096, lifetime: TimeSpan.FromMinutes(5));

    private readonly CoverResolver coverResolver = coverResolver ?? new CoverResolver(databasePath);
    private readonly MainWriter mainWriter = mainWriter ?? new MainWriter();
    private readonly ConcurrentDictionary<string, ThumbnailFlight> thumbnailFlights = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (long RetryAfter, string Reason)> thumbnailFailures = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, long> thumbnailIssueLogThrottle = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan ThumbnailFailureCooldown = TimeSpan.FromSeconds(30);
    private readonly ConcurrentDictionary<string, Func<CancellationToken, Task>> pendingMetadataWrites = new(StringComparer.OrdinalIgnoreCase);
    private readonly Channel<string> metadataWriteQueue = Channel.CreateBounded<string>(new BoundedChannelOptions(1024) {
        FullMode = BoundedChannelFullMode.Wait, SingleReader = true, SingleWriter = false,
    });
    private readonly object metadataWorkerGate = new();
    private Task? metadataWriteWorker;
    private readonly Channel<CacheRecord> cacheRecordQueue = Channel.CreateBounded<CacheRecord>(new BoundedChannelOptions(1024) {
        FullMode = BoundedChannelFullMode.Wait, SingleReader = true, SingleWriter = false,
    });
    private readonly ConcurrentDictionary<string, byte> pendingCacheRecords = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, int> cacheRecordAttempts = new(StringComparer.OrdinalIgnoreCase);
    private readonly object cacheWriterGate = new();
    private Task? cacheRecordWorker;
    private long cacheRecordTransactions;
    private long cacheRecordLost;
    private long cacheRecordErrors;
    private sealed record CacheRecord(long MovieId, string SourcePath, string Target, ImageValidationResult Result, IDisposable DeletePermit);
    private sealed class ThumbnailFlight(Func<CancellationToken, Task<ImageAssetContent>> factory)
    {
        private readonly object gate = new();
        private readonly CancellationTokenSource cancellation = new();
        private Task<ImageAssetContent>? task;
        private int waiters;
        private bool retired;
        private bool cancellationDisposed;

        public bool TryAcquire() { lock (gate) { if (retired) return false; waiters++; return true; } }
        public Task<ImageAssetContent> GetTask() { lock (gate) return task ??= factory(cancellation.Token); }
        public bool Release() { lock (gate) { if (--waiters != 0) return false; retired = true; return true; } }
        public void CancelWhenUnobserved()
        {
            try { cancellation.Cancel(); } catch (ObjectDisposedException) { }
            Task<ImageAssetContent>? current;
            lock (gate) current = task;
            if (current is null || current.IsCompleted) DisposeCancellation();
            else _ = current.ContinueWith(_ => cancellation.Dispose(), CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        public void DisposeIfCompleted() { lock (gate) if (task?.IsCompleted == true) DisposeCancellation(); }

        private void DisposeCancellation()
        {
            lock (gate) {
                if (cancellationDisposed) return;
                cancellationDisposed = true;
            }
            cancellation.Dispose();
        }
    }
    private sealed class ImageSourceVersionChangedException : IOException { }
    private string CacheRoot => Path.GetFullPath(Path.Combine(imageRoot, ".lmm-cache", "thumbnails"));
    private const string CardThumbnailCacheKind = "CardThumbnailV5";
    private const int CardThumbnailWidth = 400;
    private const string ActiveImagePredicate = "COALESCE(SourceProvider,'')<>'LegacyFile' AND NOT (COALESCE(FilePath,'') LIKE '%JVDIO%' OR COALESCE(FilePath,'') LIKE '%Jvedio%' OR COALESCE(FilePath,'') LIKE '%BigPic%' OR COALESCE(FilePath,'') LIKE '%SmallPic%' OR COALESCE(FilePath,'') LIKE '%ExtraPic%')";
    // Historical image rows remain valid display sources when their files are
    // present. The active predicate is reserved for health/cleanup statistics.
    private const string DisplayImagePredicate = "FilePath IS NOT NULL AND trim(FilePath)<>''";
    private const string ActiveActorImagePredicate = "NOT (COALESCE(FilePath,'') LIKE '%JVDIO%' OR COALESCE(FilePath,'') LIKE '%Jvedio%' OR COALESCE(FilePath,'') LIKE '%BigPic%' OR COALESCE(FilePath,'') LIKE '%SmallPic%' OR COALESCE(FilePath,'') LIKE '%ExtraPic%')";
    private const string ActiveCachePredicate = "NOT (COALESCE(SourceImagePath,'') LIKE '%JVDIO%' OR COALESCE(SourceImagePath,'') LIKE '%Jvedio%' OR COALESCE(SourceImagePath,'') LIKE '%BigPic%' OR COALESCE(SourceImagePath,'') LIKE '%SmallPic%' OR COALESCE(SourceImagePath,'') LIKE '%ExtraPic%')";

    public async Task<IReadOnlyList<ImageAssetDto>> ReadMovieAssetsAsync(long movieId, string bridgeUrl,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadOnly, cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT Id,ImageType,Ownership,IsLocked,IsDerived,IsPrimary,ValidationStatus,
                   COALESCE(Width,0),COALESCE(Height,0),COALESCE(FileSize,0),SourceProvider,DownloadedAt
                   ,FilePath
              FROM Images
             WHERE MovieId=$movie AND {DisplayImagePredicate}
             ORDER BY IsLocked DESC,IsPrimary DESC,Id
            """;
        command.Parameters.AddWithValue("$movie", movieId);
        var items = new List<ImageAssetDto>();
        var assetFiles = new List<(string Type, string? FilePath, string? Provider)>();
        await using (SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken)) {
            while (await reader.ReadAsync(cancellationToken)) {
                long id = reader.GetInt64(0);
                string type = reader.GetString(1);
                string? filePath = reader.IsDBNull(12) ? null : reader.GetString(12);
                string? provider = reader.IsDBNull(10) ? null : reader.GetString(10);
                assetFiles.Add((type, filePath, provider));
                items.Add(new(id, type, $"{bridgeUrl}/api/image-assets/{id}/content",
                    reader.GetString(2), reader.GetInt64(3) == 1, reader.GetInt64(4) == 1, reader.GetInt64(5) == 1,
                    reader.GetString(6), reader.GetInt32(7), reader.GetInt32(8), reader.GetInt64(9),
                    provider, reader.IsDBNull(11) ? null : reader.GetString(11),
                    filePath is null ? null : Path.GetDirectoryName(filePath)));
            }
        }
        // Validate current files only after closing the reader: a NAS/bind
        // mount probe must not hold a SQLite read snapshot across file IO.
        var usableCurrentTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach ((string type, string? filePath, string? provider) in assetFiles)
            if (filePath is not null
                && !string.Equals(provider, "LegacyFile", StringComparison.OrdinalIgnoreCase)
                && MediaStoragePathCompatibility.Exists(filePath, imageRoot))
                usableCurrentTypes.Add(type);
        var legacyTypes = items
            .Where(item => string.Equals(item.Provider, "LegacyFile", StringComparison.OrdinalIgnoreCase))
            .Select(item => item.Type)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return items.Where(item => {
            bool legacy = string.Equals(item.Provider, "LegacyFile", StringComparison.OrdinalIgnoreCase);
            if (legacy) return !usableCurrentTypes.Contains(item.Type);
            // A broken current-provider row must not shadow a usable historical
            // file in the display list. If there is no legacy fallback, keep it
            // visible so the user can still inspect or replace it.
            return usableCurrentTypes.Contains(item.Type) || !legacyTypes.Contains(item.Type);
        }).ToArray();
    }

    public async Task<ImageCenterStatusDto> ReadMovieStatusAsync(long movieId, string bridgeUrl,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadOnly, cancellationToken);
        var assets = new List<ImageAssetStatusDto>();
        await using (SqliteCommand command = connection.CreateCommand()) {
            command.CommandText = $"""
                SELECT Id,ImageType,FilePath,ValidationStatus
                  FROM Images
                 WHERE MovieId=$movie AND {ActiveImagePredicate}
                 ORDER BY IsLocked DESC,IsPrimary DESC,Id
                """;
            command.Parameters.AddWithValue("$movie", movieId);
            await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) {
                long id = reader.GetInt64(0);
                string type = reader.GetString(1);
                string? path = reader.IsDBNull(2) ? null : reader.GetString(2);
                string validation = reader.GetString(3);
                bool exists = MediaStoragePathCompatibility.Exists(path, imageRoot);
                string status = !exists ? "Missing" : validation is "Corrupt" or "Unsupported" ? "Failed" : "Normal";
                assets.Add(new(id, type, status, "Unknown", $"{bridgeUrl}/api/image-assets/{id}/content",
                    status == "Normal" ? null : exists ? validation : "图片文件缺失"));
            }
        }
        long invalidCache = 0;
        await using (SqliteCommand cache = connection.CreateCommand()) {
            cache.CommandText = $"SELECT CachePath FROM ImageCacheEntries WHERE MovieId=$movie AND {ActiveCachePredicate}";
            cache.Parameters.AddWithValue("$movie", movieId);
            await using SqliteDataReader reader = await cache.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) {
                string path = reader.GetString(0);
                if (!IsInsideCache(path) || !File.Exists(path)) invalidCache++;
            }
        }
        string cacheStatus = invalidCache > 0 ? "Invalid" : "Valid";
        assets = assets.Select(item => item with { CacheStatus = item.Type is "Poster" or "Thumbnail" or "GeneratedCard" ? cacheStatus : "NotCached" }).ToList();
        return new(movieId, assets.Count, assets.LongCount(item => item.Status == "Normal"),
            assets.LongCount(item => item.Status == "Missing"), invalidCache,
            assets.LongCount(item => item.Status == "Failed"), assets);
    }

    public Task<ImageAssetContent?> ResolveMovieAsync(long movieId, string variant, CancellationToken cancellationToken = default) =>
        ResolveMovieAsync(movieId, variant, null, cancellationToken);

    public async Task<ImageAssetContent?> ResolveMovieAsync(long movieId, string variant, string? source,
        CancellationToken cancellationToken = default)
    {
        ImageValidationMemo validationMemo = readValidationMemo;
        string normalized = variant.Equals("thumbnail", StringComparison.OrdinalIgnoreCase) ? "thumbnail" : "original";
        string normalizedSource = NormalizeSource(source);
        if (normalizedSource != "fanart") {
            ResolvedCover? resolved = await coverResolver.ResolveAsync(movieId, cancellationToken, validationMemo,
                includeThumbnailCache: normalized == "thumbnail");
            if (resolved is not null) {
                string? resolvedPath = MediaStoragePathCompatibility.ResolveExistingPath(resolved.Path, imageRoot);
                if (resolvedPath is null) return null;
                if (normalized == "original" || resolved.ImageId is null) return new(resolvedPath, resolved.ContentType!);
                ImageValidationResult resolvedValidation = await ImageFileValidator.ValidateAsync(resolvedPath, resolved.ContentType, cancellationToken, validationMemo);
                if (!resolvedValidation.Valid) return null;
                string sourceFingerprint = resolved.SourceFingerprint ?? resolvedValidation.Sha256 ?? string.Empty;
                ImageAssetContent? cached;
                try { cached = await ReadCachedAsync(movieId, resolved, cancellationToken, sourceFingerprint); }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception error) when (error is not OutOfMemoryException) {
                    RecordThumbnailIssue(movieId, error.GetType().Name, "source-fallback", "cache-lookup");
                    return await ResolveCurrentSourceFallbackAsync(resolvedPath, cancellationToken);
                }
                if (cached is not null) return cached;
                return await CreateThumbnailOrFallbackAsync(movieId, resolvedPath, sourceFingerprint, cancellationToken);
            }
        }
        (long Id, string Path, string? ContentType)? image;
        await using (SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadOnly, cancellationToken))
            image = await ReadBestSourceAsync(connection, movieId, normalized, normalizedSource, cancellationToken);
        if (image is null) return null;
        string? imagePath = MediaStoragePathCompatibility.ResolveExistingPath(image.Value.Path, imageRoot);
        if (imagePath is null) return null;
        ImageValidationResult validation = await ImageFileValidator.ValidateAsync(imagePath, null, cancellationToken, validationMemo);
        QueueValidationWrite(image.Value.Id, validation);
        if (!validation.Valid) return null;
        if (normalized == "original") return new(imagePath, validation.ContentType!);
        return await CreateThumbnailOrFallbackAsync(movieId, imagePath,
            validation.Sha256 ?? string.Empty, cancellationToken);
    }

    public async Task<ImageAssetContent?> ResolveAssetAsync(long imageId, CancellationToken cancellationToken = default)
    {
        string? path = null;
        string? provider = null;
        string? currentPaths = null;
        string currentPredicate = DisplayImagePredicate.Replace("FilePath", "current.FilePath", StringComparison.Ordinal);
        await using (SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadOnly, cancellationToken))
        await using (SqliteCommand command = connection.CreateCommand()) {
            command.CommandText = $"""
                SELECT i.FilePath, COALESCE(i.SourceProvider,''),
                       (SELECT group_concat(current.FilePath, char(31))
                          FROM Images current
                         WHERE current.MovieId=i.MovieId AND current.ImageType=i.ImageType
                           AND COALESCE(current.SourceProvider,'')<>'LegacyFile'
                           AND {currentPredicate}) AS CurrentPaths
                  FROM Images i
                 WHERE i.Id=$id AND {DisplayImagePredicate}
                """;
            command.Parameters.AddWithValue("$id", imageId);
            await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken)) {
                path = reader.IsDBNull(0) ? null : reader.GetString(0);
                provider = reader.IsDBNull(1) ? null : reader.GetString(1);
                currentPaths = reader.IsDBNull(2) ? null : reader.GetString(2);
            }
        }
        // A historical row is only a display fallback when no current-provider
        // row has a usable file. The row alone is not enough: the current file
        // may have been deleted while the legacy file is still readable.
        if (string.Equals(provider, "LegacyFile", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(currentPaths)
            && currentPaths.Split((char)31, StringSplitOptions.RemoveEmptyEntries)
                .Any(current => MediaStoragePathCompatibility.ResolveExistingPath(current, imageRoot) is not null))
            return null;
        path = MediaStoragePathCompatibility.ResolveExistingPath(path, imageRoot);
        if (string.IsNullOrWhiteSpace(path)) return null;
        ImageValidationResult validation = await ImageFileValidator.ValidateAsync(path, null, cancellationToken, readValidationMemo);
        QueueValidationWrite(imageId, validation);
        return validation.Valid ? new(path, validation.ContentType!) : null;
    }

    public async Task<ImageAssetContent?> ResolveActorAsync(long actorId, CancellationToken cancellationToken = default)
    {
        // Retry only the database snapshot. Readers/connections are disposed before
        // backoff; filesystem validation and queued writes run once after recovery.
        var row = await SqliteBusyRetry.ExecuteAsync(async token => {
            using var diagnostics = SqliteLockDiagnostics.Begin("ImageAssetService", nameof(ResolveActorAsync), connectionRole: "read");
            try {
                await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadOnly, token);
                await using SqliteCommand command = connection.CreateCommand();
                bool hasImageType = await HasColumnAsync(connection, "Images", "ImageType", token);
                string typePredicate = hasImageType ? "ImageType='ActorAvatar'" : "1=1";
                command.CommandText = $"SELECT Id,FilePath FROM Images WHERE ActorId=$id AND {typePredicate} AND FilePath IS NOT NULL AND {ActiveActorImagePredicate} ORDER BY IsLocked DESC,IsPrimary DESC,Id LIMIT 1";
                command.Parameters.AddWithValue("$id", actorId);
                await using SqliteDataReader reader = await command.ExecuteReaderAsync(token);
                (long Id, string Path)? result = await reader.ReadAsync(token) ? (reader.GetInt64(0), reader.GetString(1)) : null;
                diagnostics?.Complete("success");
                return result;
            } catch (Exception error) {
                SqliteLockDiagnostics.ObserveException(error, "actor image query");
                diagnostics?.Complete(error is OperationCanceledException ? "cancelled" : "failed");
                throw;
            }
        }, cancellationToken);
        if (row is null) return null;
        (long imageId, string path) = row.Value;
        path = MediaStoragePathCompatibility.ResolveExistingPath(path, imageRoot) ?? string.Empty;
        if (path.Length == 0) return null;
        ImageValidationResult validation = await ImageFileValidator.ValidateAsync(path, null, cancellationToken, readValidationMemo);
        QueueValidationWrite(imageId, validation);
        return validation.Valid ? new(path, validation.ContentType!) : null;
    }

    public async Task<ImageMutationResult> SetLockAsync(long imageId, bool locked, CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadWrite, cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "UPDATE Images SET IsLocked=$locked,Ownership=CASE WHEN $locked=1 THEN 'User' ELSE Ownership END,UpdatedAt=$at WHERE Id=$id";
        command.Parameters.AddWithValue("$locked", locked ? 1 : 0);
        command.Parameters.AddWithValue("$at", Now());
        command.Parameters.AddWithValue("$id", imageId);
        int changed = await command.ExecuteNonQueryAsync(cancellationToken);
        if (changed == 0) throw new KeyNotFoundException("图片不存在。");
        return new(true, locked ? "已锁定用户图片，自动同步和缓存重建不会覆盖。" : "已解除图片锁定。");
    }

    public async Task<ImageCachePreview> PreviewCacheCleanupAsync(CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadOnly, cancellationToken);
        var rows = new List<(long Id, string Path, long Size)>();
        await using (SqliteCommand command = connection.CreateCommand()) {
            command.CommandText = "SELECT Id,CachePath,FileSize FROM ImageCacheEntries ORDER BY Id";
            await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) rows.Add((reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }
        long existing = rows.LongCount(row => IsInsideCache(row.Path) && File.Exists(row.Path));
        long bytes = rows.Where(row => IsInsideCache(row.Path) && File.Exists(row.Path)).Sum(row => new FileInfo(row.Path).Length);
        string token = CacheToken(rows);
        return new(rows.Count, existing, rows.Count - existing, bytes, token,
            ["仅删除 .lmm-cache 中可重建的缩略缓存，不删除源图、用户图片或智能卡图。"]);
    }

    public async Task<ImageCacheCleanupResult> CleanupCacheAsync(string confirmationToken,
        CancellationToken cancellationToken = default)
    {
        ImageCachePreview preview = await PreviewCacheCleanupAsync(cancellationToken);
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(preview.ConfirmationToken), Encoding.UTF8.GetBytes(confirmationToken ?? "")))
            throw new UnauthorizedAccessException("缓存内容已变化，请重新预览后确认。");

        await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadWrite, cancellationToken);
        var rows = new List<(long Id, string Path)>();
        await using (SqliteCommand command = connection.CreateCommand()) {
            command.CommandText = "SELECT Id,CachePath FROM ImageCacheEntries ORDER BY Id";
            await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) rows.Add((reader.GetInt64(0), reader.GetString(1)));
        }
        long deleted = 0, bytes = 0, failed = 0;
        foreach ((long id, string path) in rows) {
            cancellationToken.ThrowIfCancellationRequested();
            try {
                using var deletePermit = await MediaMutationGuard.EnterAsync(databasePath, null, [path], cancellationToken);
                if (!IsInsideCache(path)) throw new InvalidOperationException("缓存记录超出受控目录。");
                if (File.Exists(path)) { bytes += new FileInfo(path).Length; File.Delete(path); }
                await DeleteCacheRowAsync(connection, id, cancellationToken); deleted++;
            } catch { failed++; }
        }
        return new(deleted, bytes, failed, failed == 0 ? "派生图片缓存已清理。" : "部分缓存未能清理，源图片未受影响。");
    }

    public async Task<IReadOnlyList<long>> ReadThumbnailCandidatesAsync(CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadOnly, cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"SELECT DISTINCT MovieId FROM Images WHERE MovieId IS NOT NULL AND IsDerived=0 AND FilePath IS NOT NULL AND {ActiveImagePredicate} ORDER BY MovieId";
        var result = new List<long>();
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(reader.GetInt64(0));
        return result;
    }

    public async Task<bool> RebuildThumbnailAsync(long movieId, CancellationToken cancellationToken = default)
    {
        await using (SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadWrite, cancellationToken)) {
            var rows = new List<(long Id, string Path)>();
            await using (SqliteCommand command = connection.CreateCommand()) {
                command.CommandText = "SELECT Id,CachePath FROM ImageCacheEntries WHERE MovieId=$movie AND CacheKind=$kind";
                command.Parameters.AddWithValue("$movie", movieId);
                command.Parameters.AddWithValue("$kind", CardThumbnailCacheKind);
                await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken)) rows.Add((reader.GetInt64(0), reader.GetString(1)));
            }
            foreach ((long id, string path) in rows) {
                using var deletePermit = await MediaMutationGuard.EnterAsync(databasePath, movieId, [path], cancellationToken);
                if (IsInsideCache(path) && File.Exists(path)) File.Delete(path);
                await DeleteCacheRowAsync(connection, id, cancellationToken);
            }
        }
        return await ResolveMovieAsync(movieId, "thumbnail", cancellationToken) is not null;
    }

    public async Task<long> ImportLegacyActorAssetsAsync(CancellationToken cancellationToken = default)
    {
        string folder = Path.Combine(imageRoot, "Actresses");
        if (!Directory.Exists(folder)) return 0;
        var files = Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly)
            .Where(path => new[] { ".jpg", ".jpeg", ".png", ".webp", ".gif" }
                .Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .ToDictionary(path => Path.GetFileNameWithoutExtension(path), path => path, StringComparer.OrdinalIgnoreCase);
        await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadWrite, cancellationToken);
        await using SqliteCommand query = connection.CreateCommand();
        query.CommandText = "SELECT Id,Name,LegacyId FROM Actors ORDER BY Id";
        var actors = new List<(long Id, string Name, long? LegacyId)>();
        await using (SqliteDataReader reader = await query.ExecuteReaderAsync(cancellationToken)) {
            while (await reader.ReadAsync(cancellationToken))
                actors.Add((reader.GetInt64(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetInt64(2)));
        }
        long imported = 0;
        foreach ((long actorId, string name, long? legacyId) in actors) {
            cancellationToken.ThrowIfCancellationRequested();
            string? path = null;
            if (legacyId.HasValue) files.TryGetValue($"{legacyId.Value}_{name}", out path);
            if (path is null) files.TryGetValue(name, out path);
            if (path is null) continue;
            ImageValidationResult validation = await ImageFileValidator.ValidateAsync(path, null, cancellationToken, readValidationMemo);
            if (!validation.Valid) continue;
            await using SqliteCommand insert = connection.CreateCommand();
            insert.CommandText = """
                INSERT OR IGNORE INTO Images(MovieId,ActorId,ImageType,FilePath,Width,Height,FileSize,FileHash,IsPrimary,SourceProvider,Ownership,IsLocked,IsDerived,ContentType,ValidationStatus,ValidatedAt,CreatedAt,UpdatedAt)
                VALUES(NULL,$actor,'ActorAvatar',$path,$width,$height,$size,$hash,1,'LegacyFile','Legacy',0,0,$content,'Valid',$at,$at,$at)
                """;
            insert.Parameters.AddWithValue("$actor", actorId); insert.Parameters.AddWithValue("$path", path);
            insert.Parameters.AddWithValue("$width", validation.Width); insert.Parameters.AddWithValue("$height", validation.Height);
            insert.Parameters.AddWithValue("$size", validation.FileSize); insert.Parameters.AddWithValue("$hash", validation.Sha256 ?? "");
            insert.Parameters.AddWithValue("$content", validation.ContentType ?? "application/octet-stream"); insert.Parameters.AddWithValue("$at", Now());
            imported += await insert.ExecuteNonQueryAsync(cancellationToken);
        }
        return imported;
    }

    internal Task<ImageAssetContent?> ReadCachedAsync(long movieId, ResolvedCover resolved, CancellationToken token = default,
        string? expectedSourceFingerprint = null) =>
        SqliteBusyRetry.ExecuteAsync(async retryToken => {
            using var scope = SqliteLockDiagnostics.Begin("ImageAssetService", nameof(ReadCachedAsync), movieId: movieId, connectionRole: "read");
            try { var result = await ReadCachedCoreAsync(movieId, resolved, retryToken, expectedSourceFingerprint); scope?.Complete("success"); return result; }
            catch (Exception error) { SqliteLockDiagnostics.ObserveException(error, "image cache query"); scope?.Complete(error is OperationCanceledException ? "cancelled" : "failed"); throw; }
        }, token);

    private async Task<ImageAssetContent?> ReadCachedCoreAsync(long movieId, ResolvedCover resolved, CancellationToken token,
        string? expectedSourceFingerprint)
    {
        long id;
        string path;
        if (resolved.CacheLookupIncluded) {
            if (resolved.CachedThumbnail is not { } cache) return null;
            (id, path) = cache;
        } else {
            using (PerformanceDiagnosticsRuntime.BeginSpan("Image", "Database", "IMAGE_DB_READ", null,
                new Dictionary<string, object?> { ["query"] = "cache-lookup" }))
            await using (SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadOnly, token)) {
                await using SqliteCommand command = connection.CreateCommand();
                command.CommandText = "SELECT Id,CachePath FROM ImageCacheEntries WHERE MovieId=$movie AND CacheKind=$kind AND SourceImagePath=$source ORDER BY Id DESC LIMIT 1";
                command.Parameters.AddWithValue("$movie", movieId);
                command.Parameters.AddWithValue("$kind", CardThumbnailCacheKind);
                command.Parameters.AddWithValue("$source", resolved.Path);
                await using SqliteDataReader reader = await command.ExecuteReaderAsync(token);
                if (!await reader.ReadAsync(token)) return null;
                id = reader.GetInt64(0); path = reader.GetString(1);
            }
        }

        using (PerformanceDiagnosticsRuntime.BeginSpan("Image", "Cache", "IMAGE_CACHE_LOOKUP", null,
            new Dictionary<string, object?> { ["pathKey"] = ImageFileValidator.DiagnosticPathKey(path) })) {
            if (!string.IsNullOrWhiteSpace(expectedSourceFingerprint)
                && !IsThumbnailForSource(movieId, path, expectedSourceFingerprint)) {
                await RemoveCacheReferenceAsync(id, path, movieId, "source-version-mismatch", token);
                return null;
            }
            if (!IsInsideCache(path) || !File.Exists(path)) {
                await RemoveCacheReferenceAsync(id, path, movieId, File.Exists(path) ? "outside-cache-root" : "missing-file", token);
                return null;
            }
            ImageValidationResult validation;
            try { validation = await ImageFileValidator.ValidateAsync(path, null, token, readValidationMemo); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception error) when (error is not OutOfMemoryException) {
                await RemoveCacheReferenceAsync(id, path, movieId, error.GetType().Name, token);
                return null;
            }
            if (!validation.Valid) {
                await RemoveCacheReferenceAsync(id, path, movieId, "invalid-image", token);
                return null;
            }
            // Access statistics are intentionally not updated on this hot path.
            // The cache file is already valid, so no write is required to serve it.
            PerformanceDiagnosticsRuntime.Service?.Record("Image", "Cache", "IMAGE_ACCESS_TOUCH_QUEUE", 0,
                "Skipped", null, new Dictionary<string, object?> { ["reason"] = "cache-hit-no-write", ["cacheStatus"] = "server-hit" });
            return new(path, validation.ContentType!);
        }
    }

    private static async Task<(long Id, string Path, string? ContentType)?> ReadBestSourceAsync(SqliteConnection connection,
        long movieId, string variant, string source, CancellationToken token)
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT Id,FilePath,ContentType FROM Images
             WHERE MovieId=$movie AND FilePath IS NOT NULL
               AND {ActiveImagePredicate}
               AND (IsDerived=0 OR ($variant='thumbnail' AND ImageType='GeneratedCard')
                    OR (ImageType='Screenshot' AND IsPrimary=1))
               AND ($source<>'fanart' OR ImageType IN ('Fanart','BigPic'))
               AND ($source<>'poster' OR ImageType IN ('Poster','GeneratedCard','Thumbnail','Preview')
                    OR (ImageType='Screenshot' AND IsPrimary=1))
             ORDER BY
               CASE WHEN $source='thumbnail' THEN
                  CASE WHEN ImageType='Screenshot' AND IsPrimary=1 THEN 0
                       WHEN ImageType='Poster' THEN 1
                       WHEN ImageType='GeneratedCard' THEN 2
                       WHEN ImageType='Thumbnail' THEN 3
                       WHEN ImageType='Fanart' THEN 4
                       ELSE 9 END
               WHEN $source='fanart' THEN
                 CASE ImageType WHEN 'Fanart' THEN 0 WHEN 'BigPic' THEN 1 ELSE 9 END
               ELSE
                 CASE WHEN $variant='thumbnail' THEN
                   CASE ImageType WHEN 'GeneratedCard' THEN 0 WHEN 'Poster' THEN 1 WHEN 'Thumbnail' THEN 2 WHEN 'Preview' THEN 3 WHEN 'Screenshot' THEN 4 ELSE 9 END
                 ELSE
                   CASE ImageType WHEN 'Poster' THEN 0 WHEN 'GeneratedCard' THEN 1 WHEN 'Thumbnail' THEN 2 WHEN 'Preview' THEN 3 WHEN 'Screenshot' THEN 4 ELSE 9 END
                 END
               END, IsLocked DESC,IsPrimary DESC, Id LIMIT 1
            """;
        command.Parameters.AddWithValue("$movie", movieId); command.Parameters.AddWithValue("$variant", variant); command.Parameters.AddWithValue("$source", source);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) return null;
        return (reader.GetInt64(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2));
    }

    private static string NormalizeSource(string? source) => source?.Trim().ToLowerInvariant() switch {
        "thumbnail" => "thumbnail",
        "fanart" or "background" or "backdrop" => "fanart",
        _ => "poster"
    };

    private async Task<ImageAssetContent> CreateThumbnailAsync(long movieId,
        string sourcePath, string sourceFingerprint, CancellationToken token)
    {
        Directory.CreateDirectory(CacheRoot);
        string target = ThumbnailPath(movieId, sourceFingerprint);
        if (File.Exists(target)) {
            ImageValidationResult existing = await ImageFileValidator.ValidateAsync(target, "image/jpeg", token, readValidationMemo);
            if (existing.Valid) return await RecordThumbnailAsync(movieId, sourcePath, target, sourceFingerprint, token, existing);
            // A damaged cache is never overwritten in place: readers may still
            // hold it and its database reference may belong to another request.
            target = ThumbnailRepairPath(movieId, sourceFingerprint);
            RecordThumbnailIssue(movieId, "invalid-unindexed-cache", "repair-scheduled", "thumbnail-target-check");
        } else if (Directory.Exists(target)) {
            target = ThumbnailRepairPath(movieId, sourceFingerprint);
            RecordThumbnailIssue(movieId, "cache-path-is-directory", "repair-scheduled", "thumbnail-target-check");
        }

        // Only cache misses enter this key-scoped flight. A slow encode for one
        // movie cannot serialize unrelated poster requests.
        ThumbnailFlight flight;
        bool joinedExistingFlight;
        while (true) {
            ThumbnailFlight candidate = new(sharedToken => GenerateThumbnailAsync(movieId, sourcePath, target, sourceFingerprint, sharedToken));
            flight = thumbnailFlights.GetOrAdd(target, candidate);
            joinedExistingFlight = !ReferenceEquals(flight, candidate);
            if (flight.TryAcquire()) break;
            thumbnailFlights.TryRemove(new KeyValuePair<string, ThumbnailFlight>(target, flight));
        }
        Task<ImageAssetContent> generation = flight.GetTask();
        Stopwatch? waitTimer = joinedExistingFlight ? Stopwatch.StartNew() : null;
        try {
            return await generation.WaitAsync(token);
        } finally {
            if (waitTimer is not null)
                PerformanceDiagnosticsRuntime.Service?.Record("Image", "Thumbnail", "IMAGE_THUMBNAIL_WAIT",
                    waitTimer.Elapsed.TotalMilliseconds, generation.IsCompletedSuccessfully ? "Success" : "Cancelled", null,
                    new Dictionary<string, object?> { ["pathKey"] = ImageFileValidator.DiagnosticPathKey(target), ["sharedFlight"] = true });
            if (flight.Release()) {
                thumbnailFlights.TryRemove(new KeyValuePair<string, ThumbnailFlight>(target, flight));
                flight.CancelWhenUnobserved();
            } else flight.DisposeIfCompleted();
        }
    }

    private async Task<ImageAssetContent?> CreateThumbnailOrFallbackAsync(long movieId,
        string sourcePath, string sourceFingerprint, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(sourceFingerprint))
            return await ResolveCurrentSourceFallbackAsync(sourcePath, token);

        string failureKey = ThumbnailPath(movieId, sourceFingerprint);
        long now = Environment.TickCount64;
        if (thumbnailFailures.TryGetValue(failureKey, out var failure)) {
            if (failure.RetryAfter > now) {
                RecordThumbnailIssue(movieId, failure.Reason, "retry-suppressed", "thumbnail-rebuild");
                return await ResolveCurrentSourceFallbackAsync(sourcePath, token);
            }
            thumbnailFailures.TryRemove(new KeyValuePair<string, (long RetryAfter, string Reason)>(failureKey, failure));
        }

        try {
            return await CreateThumbnailAsync(movieId, sourcePath, sourceFingerprint, token);
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
            RecordThumbnailIssue(movieId, "request-cancelled", "cancelled", "thumbnail-rebuild");
            throw;
        } catch (ImageSourceVersionChangedException) {
            RecordThumbnailIssue(movieId, "source-version-changed", "re-resolve-source", "thumbnail-rebuild");
            return await ResolveCurrentSourceFallbackAsync(sourcePath, token);
        } catch (Exception error) when (error is not OutOfMemoryException) {
            RememberThumbnailFailure(failureKey, error.GetType().Name);
            RecordThumbnailIssue(movieId, error.GetType().Name, "source-fallback", "thumbnail-rebuild");
            return await ResolveCurrentSourceFallbackAsync(sourcePath, token);
        }
    }

    private static async Task<ImageAssetContent?> ResolveCurrentSourceFallbackAsync(string sourcePath, CancellationToken token)
    {
        try {
            ImageValidationResult current = await ImageFileValidator.ValidateAsync(sourcePath, cancellationToken: token);
            return current.Valid ? new(sourcePath, current.ContentType!) : null;
        } catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is not OutOfMemoryException) { return null; }
    }

    private string ThumbnailPath(long movieId, string sourceFingerprint) =>
        Path.Combine(CacheRoot, $"{movieId}-{sourceFingerprint[..Math.Min(sourceFingerprint.Length, 16)]}-card-v5-w{CardThumbnailWidth}.jpg");

    private string ThumbnailRepairPath(long movieId, string sourceFingerprint) =>
        Path.Combine(CacheRoot, $"{Path.GetFileNameWithoutExtension(ThumbnailPath(movieId, sourceFingerprint))}-repair-{Guid.NewGuid():N}.jpg");

    private bool IsThumbnailForSource(long movieId, string path, string sourceFingerprint)
    {
        string expected = Path.GetFileName(ThumbnailPath(movieId, sourceFingerprint));
        string actual = Path.GetFileName(path);
        return string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)
            || actual.StartsWith(Path.GetFileNameWithoutExtension(expected) + "-repair-", StringComparison.OrdinalIgnoreCase)
                && actual.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase);
    }

    private void RememberThumbnailFailure(string key, string reason)
    {
        if (thumbnailFailures.Count >= 256) {
            long now = Environment.TickCount64;
            foreach (var entry in thumbnailFailures)
                if (entry.Value.RetryAfter <= now) thumbnailFailures.TryRemove(entry.Key, out _);
            foreach (string stale in thumbnailFailures.Keys.Take(Math.Max(0, thumbnailFailures.Count - 255)))
                thumbnailFailures.TryRemove(stale, out _);
        }
        thumbnailFailures[key] = (Environment.TickCount64 + (long)ThumbnailFailureCooldown.TotalMilliseconds, reason);
    }

    private void RecordThumbnailIssue(long movieId, string reason, string fallback, string stage)
    {
        string key = $"{movieId}:{stage}:{reason}:{fallback}";
        long now = Environment.TickCount64;
        long until = now + 15_000;
        while (true) {
            if (thumbnailIssueLogThrottle.TryGetValue(key, out long existing)) {
                if (existing > now) return;
                if (thumbnailIssueLogThrottle.TryUpdate(key, until, existing)) break;
            } else if (thumbnailIssueLogThrottle.TryAdd(key, until)) break;
        }
        if (thumbnailIssueLogThrottle.Count > 512) {
            foreach (var entry in thumbnailIssueLogThrottle)
                if (entry.Value <= now) thumbnailIssueLogThrottle.TryRemove(entry.Key, out _);
        }
        PerformanceDiagnosticsRuntime.Service?.Record("Image", "Thumbnail", "IMAGE_THUMBNAIL_RECOVERY", 0,
            fallback, null, new Dictionary<string, object?> {
                ["movieId"] = movieId, ["cacheKind"] = CardThumbnailCacheKind,
                ["stage"] = stage, ["reason"] = reason, ["fallback"] = fallback,
                ["logCooldownMs"] = 15_000, ["affectsOtherRequests"] = false,
            });
    }

    private Task RemoveCacheReferenceAsync(long id, string path, long movieId, string reason, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string key = $"cache-invalidate:{id}:{ImageFileValidator.DiagnosticPathKey(path)}";
        QueueMetadataWrite(key, async workerToken => {
            await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadWrite, workerToken);
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "DELETE FROM ImageCacheEntries WHERE Id=$id AND MovieId=$movie AND CachePath=$path";
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$movie", movieId);
            command.Parameters.AddWithValue("$path", path);
            await command.ExecuteNonQueryAsync(workerToken);
        });
        RecordThumbnailIssue(movieId, reason, "cache-reference-invalidated-rebuild-scheduled", "cache-validation");
        // Keep the file until reference ownership is certain; the next generated
        // version uses a distinct immutable path and cannot publish over it.
        return Task.CompletedTask;
    }

    private async Task<ImageAssetContent> GenerateThumbnailAsync(long movieId, string sourcePath, string target,
        string sourceFingerprint, CancellationToken token)
    {
        using var deletePermit = await MediaMutationGuard.EnterAsync(databasePath, movieId, [sourcePath, target], token);
        string temporary = target + $".{Guid.NewGuid():N}.part";
        using IDisposable diagnostics = PerformanceDiagnosticsRuntime.BeginSpan("Image", "Thumbnail", "IMAGE_THUMBNAIL_GENERATE", null,
            new Dictionary<string, object?> { ["pathKey"] = ImageFileValidator.DiagnosticPathKey(target) });
        try {
            string sourceIdentityBefore = ImageFileValidator.Identity(sourcePath, null);
            ImageValidationResult before = await ImageFileValidator.ValidateAsync(sourcePath, cancellationToken: token, memo: readValidationMemo);
            if (!before.Valid) throw new InvalidDataException(before.Error ?? "源图不可用。");
            if (!string.Equals(before.Sha256, sourceFingerprint, StringComparison.OrdinalIgnoreCase))
                throw new ImageSourceVersionChangedException();
            using SKBitmap? bitmap = SKBitmap.Decode(sourcePath);
            if (bitmap is null) throw new InvalidDataException("源图无法解码。");
            SKRectI sourceRect = TrimSolidBlackBottom(bitmap);
            int width = Math.Min(CardThumbnailWidth, sourceRect.Width);
            int height = Math.Max(1, (int)Math.Round(sourceRect.Height * (width / (double)sourceRect.Width)));
            using var resized = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
            using (var canvas = new SKCanvas(resized)) {
                canvas.Clear(SKColors.Transparent);
                canvas.DrawBitmap(bitmap, new SKRect(sourceRect.Left, sourceRect.Top, sourceRect.Right, sourceRect.Bottom), new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear));
            }
            using SKImage image = SKImage.FromBitmap(resized);
            using SKData data = image.Encode(SKEncodedImageFormat.Jpeg, 88);
            await using (FileStream output = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                data.SaveTo(output);
                await output.FlushAsync(token);
            }
            if (!string.Equals(ImageFileValidator.Identity(sourcePath, null), sourceIdentityBefore, StringComparison.Ordinal)) {
                ImageValidationResult currentSource = await ImageFileValidator.ValidateAsync(sourcePath, cancellationToken: token);
                if (!currentSource.Valid || !string.Equals(currentSource.Sha256, sourceFingerprint, StringComparison.OrdinalIgnoreCase))
                    throw new ImageSourceVersionChangedException();
            }
            ImageValidationResult validation = await ImageFileValidator.ValidateAsync(temporary, "image/jpeg", token);
            if (!validation.Valid) throw new InvalidDataException(validation.Error);
            bool movedOwnTarget = true;
            try {
                File.Move(temporary, target, false);
            } catch (IOException) when (File.Exists(target)) {
                // Another process may have completed the same cache key while
                // this worker was encoding. Its result is safe to reuse.
                movedOwnTarget = false;
                try { File.Delete(temporary); } catch { }
            }
            if (movedOwnTarget) {
                readValidationMemo.Set(target, null, validation);
                readValidationMemo.Set(target, "image/jpeg", validation);
            }
            return await RecordThumbnailAsync(movieId, sourcePath, target, sourceFingerprint, token, movedOwnTarget ? validation : null, sourceIdentityBefore);
        } catch {
            try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
            throw;
        }
    }

    private async Task<ImageAssetContent> RecordThumbnailAsync(long movieId, string sourcePath, string target,
        string sourceFingerprint, CancellationToken token, ImageValidationResult? validatedTarget = null, string? verifiedSourceIdentity = null)
    {
        using var deletePermit = await MediaMutationGuard.EnterAsync(databasePath, movieId, [sourcePath, target], token);
        if (verifiedSourceIdentity is null || !string.Equals(ImageFileValidator.Identity(sourcePath, null), verifiedSourceIdentity, StringComparison.Ordinal)) {
            ImageValidationResult currentSource = await ImageFileValidator.ValidateAsync(sourcePath, cancellationToken: token, memo: readValidationMemo);
            if (!currentSource.Valid || !string.Equals(currentSource.Sha256, sourceFingerprint, StringComparison.OrdinalIgnoreCase))
                throw new ImageSourceVersionChangedException();
        }
        ImageValidationResult result = validatedTarget ?? await ImageFileValidator.ValidateAsync(target, "image/jpeg", token, readValidationMemo);
        if (!result.Valid || !File.Exists(target)) throw new InvalidDataException(result.Error ?? "缩略图不可用。");
        readValidationMemo.Set(target, null, result);
        await QueueCacheRecordWriteAsync(movieId, sourcePath, target, result, token);
        return new(target, "image/jpeg");
    }

    private void QueueValidationWrite(long imageId, ImageValidationResult result)
    {
        string key = $"validation:{imageId}:{result.Sha256}:{result.Status}";
        QueueMetadataWrite(key, async token => {
            await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadWrite, token);
            await UpdateValidationAsync(connection, imageId, result, token);
        });
    }

    private async Task QueueCacheRecordWriteAsync(long movieId, string sourcePath, string target, ImageValidationResult result, CancellationToken token)
    {
        // Transfer the shared permit to the background queue: the image keeps
        // its existing fast-return behavior, while deletion drains registration.
        var permit = await MediaMutationGuard.EnterAsync(databasePath, movieId, [sourcePath, target], token);
        if (!pendingCacheRecords.TryAdd(target, 0)) { permit.Dispose(); return; }
        EnsureCacheRecordWorker();
        try { await cacheRecordQueue.Writer.WriteAsync(new CacheRecord(movieId, sourcePath, target, result, permit), token); }
        catch { permit.Dispose(); pendingCacheRecords.TryRemove(target, out _); Interlocked.Increment(ref cacheRecordLost); throw; }
        PerformanceDiagnosticsRuntime.Service?.Record("Image", "Database", "THUMBNAIL_CACHE_RECORD_QUEUE", cacheRecordQueue.Reader.Count, "Queued");
    }

    private void EnsureCacheRecordWorker() { lock (cacheWriterGate) cacheRecordWorker ??= Task.Run(ProcessCacheRecordsAsync); }

    private async Task ProcessCacheRecordsAsync()
    {
        await foreach (CacheRecord first in cacheRecordQueue.Reader.ReadAllAsync()) {
            var batch = new List<CacheRecord> { first };
            using CancellationTokenSource window = new(TimeSpan.FromMilliseconds(10));
            try {
                while (batch.Count < 16 && await cacheRecordQueue.Reader.WaitToReadAsync(window.Token))
                    while (batch.Count < 16 && cacheRecordQueue.Reader.TryRead(out CacheRecord? next)) batch.Add(next);
            } catch (OperationCanceledException) { }
            try {
                await mainWriter.ExecuteBackgroundAsync(async token => {
                    await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadWrite, token);
                    await using SqliteTransaction transaction = (SqliteTransaction)await connection.BeginTransactionAsync(token);
                    using var lockDiagnostics = SqliteLockDiagnostics.Begin("ImageCache", "PersistBatch", transaction: transaction);
                    foreach (CacheRecord item in batch) {
                        await using SqliteCommand insert = connection.CreateCommand(); insert.Transaction = transaction;
                        insert.CommandText = """
                            INSERT INTO ImageCacheEntries(MovieId,ActorId,SourceImagePath,CachePath,CacheKind,Width,Height,FileSize,FileHash,CreatedAt,LastAccessedAt)
                            VALUES($movie,NULL,$source,$path,$kind,$width,$height,$size,$hash,$at,$at)
                            ON CONFLICT(CachePath) DO UPDATE SET LastAccessedAt=excluded.LastAccessedAt
                            """;
                        insert.Parameters.AddWithValue("$movie", item.MovieId); insert.Parameters.AddWithValue("$source", item.SourcePath);
                        insert.Parameters.AddWithValue("$kind", CardThumbnailCacheKind); insert.Parameters.AddWithValue("$path", item.Target);
                        insert.Parameters.AddWithValue("$width", item.Result.Width); insert.Parameters.AddWithValue("$height", item.Result.Height);
                        insert.Parameters.AddWithValue("$size", item.Result.FileSize); insert.Parameters.AddWithValue("$hash", item.Result.Sha256 ?? "");
                        insert.Parameters.AddWithValue("$at", Now()); await insert.ExecuteNonQueryAsync(token);
                    }
                    await transaction.CommitAsync(token);
                    lockDiagnostics?.Complete("commit");
                }, CancellationToken.None);
                Interlocked.Increment(ref cacheRecordTransactions);
                PerformanceDiagnosticsRuntime.Service?.Record("Image", "Database", "THUMBNAIL_CACHE_RECORD_BATCH_COMMIT", 0, "Success", null,
                    new Dictionary<string, object?> { ["batchSize"] = batch.Count, ["queueDepth"] = cacheRecordQueue.Reader.Count });
            } catch {
                Interlocked.Increment(ref cacheRecordErrors);
                foreach (CacheRecord item in batch) {
                    int attempt = cacheRecordAttempts.AddOrUpdate(item.Target, 1, (_, value) => value + 1);
                    if (attempt <= 5 && cacheRecordQueue.Writer.TryWrite(item)) continue;
                    cacheRecordAttempts.TryRemove(item.Target, out _);
                    Interlocked.Increment(ref cacheRecordLost);
                    pendingCacheRecords.TryRemove(item.Target, out _);
                    item.DeletePermit.Dispose();
                }
                continue;
            }
            finally {
                // Successful records release their mutation permit; failed records
                // are retained above for bounded retry and remain protected.
                if (!cacheRecordQueue.Reader.Completion.IsCompleted)
                    foreach (CacheRecord item in batch) {
                        if (cacheRecordAttempts.TryRemove(item.Target, out _)) continue;
                        pendingCacheRecords.TryRemove(item.Target, out _); item.DeletePermit.Dispose();
                    }
            }
        }
    }

    public (int QueueDepth, long Transactions, long Errors, long Lost, int Pending) GetCacheWriterDiagnostics() =>
        (cacheRecordQueue.Reader.Count, Interlocked.Read(ref cacheRecordTransactions), Interlocked.Read(ref cacheRecordErrors),
            Interlocked.Read(ref cacheRecordLost), pendingCacheRecords.Count);

    public async ValueTask DisposeAsync()
    {
        cacheRecordQueue.Writer.TryComplete();
        Task? worker = cacheRecordWorker;
        if (worker is not null) { try { await worker.ConfigureAwait(false); } catch { } }
    }

    private void QueueMetadataWrite(string key, Func<CancellationToken, Task> operation)
    {
        if (!pendingMetadataWrites.TryAdd(key, operation)) return;
        lock (metadataWorkerGate) metadataWriteWorker ??= Task.Run(ProcessMetadataWritesAsync);
        if (!metadataWriteQueue.Writer.TryWrite(key)) pendingMetadataWrites.TryRemove(key, out _);
        bool cacheRecord = key.StartsWith("cache:", StringComparison.Ordinal);
        PerformanceDiagnosticsRuntime.Service?.Record("Image", "Database",
            cacheRecord ? "THUMBNAIL_CACHE_RECORD_QUEUE" : "ACTOR_IMAGE_DB_WRITE_QUEUE",
            metadataWriteQueue.Reader.Count, "Queued");
    }

    private async Task ProcessMetadataWritesAsync()
    {
        await foreach (string key in metadataWriteQueue.Reader.ReadAllAsync()) {
            if (!pendingMetadataWrites.TryGetValue(key, out Func<CancellationToken, Task>? operation)) continue;
            try {
                for (int attempt = 0; attempt < 3; attempt++) {
                    try {
                        await mainWriter.ExecuteBackgroundAsync(operation, CancellationToken.None);
                        if (key.StartsWith("cache:", StringComparison.Ordinal))
                            PerformanceDiagnosticsRuntime.Service?.Record("Image", "Database", "THUMBNAIL_CACHE_RECORD_WRITE", 0, "Success");
                        break;
                    } catch when (attempt < 2) { await Task.Delay(TimeSpan.FromMilliseconds(250 * (attempt + 1))); }
                }
            } catch { }
            finally { pendingMetadataWrites.TryRemove(key, out _); }
        }
    }

    private static SKRectI TrimSolidBlackBottom(SKBitmap bitmap)
    {
        int bottom = bitmap.Height - 1;
        while (bottom >= 0 && IsNearlyBlackRow(bitmap, bottom)) bottom--;
        int removed = bitmap.Height - bottom - 1;
        return removed >= bitmap.Height / 8 && bottom >= bitmap.Height / 3
            ? new SKRectI(0, 0, bitmap.Width, bottom + 1)
            : new SKRectI(0, 0, bitmap.Width, bitmap.Height);
    }

    private static bool IsNearlyBlackRow(SKBitmap bitmap, int y)
    {
        int samples = 0;
        int black = 0;
        for (int x = 0; x < bitmap.Width; x += Math.Max(1, bitmap.Width / 96)) {
            SKColor pixel = bitmap.GetPixel(x, y);
            samples++;
            if (pixel.Red <= 12 && pixel.Green <= 12 && pixel.Blue <= 12) black++;
        }
        return samples > 0 && black >= samples * .98;
    }

    private static async Task UpdateValidationAsync(SqliteConnection connection, long id, ImageValidationResult result, CancellationToken token)
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            UPDATE Images SET Width=$width,Height=$height,FileSize=$size,FileHash=$hash,ContentType=$content,
                   ValidationStatus=$status,ValidatedAt=$at,LastAccessedAt=CASE WHEN $valid=1 THEN $at ELSE LastAccessedAt END,UpdatedAt=$at
             WHERE Id=$id
            """;
        command.Parameters.AddWithValue("$width", result.Width); command.Parameters.AddWithValue("$height", result.Height);
        command.Parameters.AddWithValue("$size", result.FileSize); command.Parameters.AddWithValue("$hash", (object?)result.Sha256 ?? DBNull.Value);
        command.Parameters.AddWithValue("$content", (object?)result.ContentType ?? DBNull.Value); command.Parameters.AddWithValue("$status", result.Status);
        command.Parameters.AddWithValue("$valid", result.Valid ? 1 : 0); command.Parameters.AddWithValue("$at", Now()); command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync(token);
    }

    private bool IsInsideCache(string path) {
        string full = Path.GetFullPath(path);
        return full.StartsWith(CacheRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
    private static string CacheToken(IEnumerable<(long Id, string Path, long Size)> rows)
    {
        string state = string.Join('|', rows.Select(row => {
            var file = new FileInfo(row.Path);
            return $"{row.Id}:{Path.GetFullPath(row.Path)}:{row.Size}:{file.Exists}:{(file.Exists ? file.Length : 0)}:{(file.Exists ? file.LastWriteTimeUtc.Ticks : 0)}";
        }));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("lmm-image-cache|" + state))).ToLowerInvariant();
    }
    private static async Task DeleteCacheRowAsync(SqliteConnection connection, long id, CancellationToken token) { await using SqliteCommand command=connection.CreateCommand();command.CommandText="DELETE FROM ImageCacheEntries WHERE Id=$id";command.Parameters.AddWithValue("$id",id);await command.ExecuteNonQueryAsync(token); }
    private async Task<SqliteConnection> OpenAsync(SqliteOpenMode mode, CancellationToken token)
    {
        using IDisposable diagnostics = PerformanceDiagnosticsRuntime.BeginSpan("Image", "Database", "IMAGE_DB_OPEN", null,
            new Dictionary<string, object?> { ["mode"] = mode.ToString() });
        var connection = new SqliteConnection(ConnectionStringFor(databasePath, mode));
        try {
            SqliteLockDiagnostics.AttachConnection(connection, "ImageAssetService", mode == SqliteOpenMode.ReadOnly ? "read" : "write");
            await connection.OpenAsync(token);
            await SqlitePriority.ConfigureConnectionAsync(connection, mode, token);
            return connection;
        } catch {
            await connection.DisposeAsync();
            throw;
        }
    }
    internal static string ConnectionStringFor(string path, SqliteOpenMode mode) => new SqliteConnectionStringBuilder {
        DataSource = path, Mode = mode, Cache = SqliteCacheMode.Private,
        DefaultTimeout = mode == SqliteOpenMode.ReadOnly ? ReadOnlyOpenTimeoutSeconds : 30
    }.ToString();
    private static string Now() => DateTimeOffset.UtcNow.ToString("O");

    private static async Task<bool> HasColumnAsync(SqliteConnection connection, string table, string column, CancellationToken token)
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM pragma_table_info($table) WHERE name=$column LIMIT 1";
        command.Parameters.AddWithValue("$table", table);
        command.Parameters.AddWithValue("$column", column);
        return await command.ExecuteScalarAsync(token) is not null;
    }
}
