using Microsoft.Data.Sqlite;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace LocalMediaManager.Bridge;

public sealed record ResolvedCover(string Path, string? ContentType, string Source, long? ImageId)
{
    internal bool CacheLookupIncluded { get; init; }
    internal (long Id, string Path)? CachedThumbnail { get; init; }
    internal string? SourceFingerprint { get; init; }
}

// Keeps the display-only fallback separate from every formal poster workflow.
public sealed class CoverResolver(string databasePath)
{
    private const int ReadOnlyOpenTimeoutSeconds = 2;
    private const string ConnectionMode = "ReadOnly";
    private const string CacheMode = "Private";
    private const bool Pooling = true;
    private static readonly ConcurrentDictionary<string, bool> GeneratedCoverTableExistsCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly string fullDatabasePath = Path.GetFullPath(databasePath);
    private readonly string databasePathHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(databasePath)))).ToLowerInvariant();

    private Dictionary<string, object?> OpenMetadata() => new() {
        ["connectionMode"] = ConnectionMode, ["pooling"] = Pooling, ["cacheMode"] = CacheMode,
        ["databasePathHash"] = databasePathHash, ["threadId"] = Environment.CurrentManagedThreadId,
        ["source"] = "cover-resolver"
    };

    private void RecordOpenStage(string stage, long started, string result = "Success") =>
        PerformanceDiagnosticsRuntime.Service?.Record("Image", "Database", stage,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds, result, null, OpenMetadata());

    public Task<ResolvedCover?> ResolveAsync(long movieId, CancellationToken token = default,
        ImageValidationMemo? validationMemo = null, bool includeThumbnailCache = false) =>
        SqliteBusyRetry.ExecuteAsync(async retryToken => {
            using var scope = SqliteLockDiagnostics.Begin("CoverResolver", nameof(ResolveAsync), movieId: movieId, connectionRole: "read");
            try { var result = await ResolveCoreAsync(movieId, retryToken, validationMemo, includeThumbnailCache); scope?.Complete("success"); return result; }
            catch (Exception error) { SqliteLockDiagnostics.ObserveException(error, "cover query"); scope?.Complete(error is OperationCanceledException ? "cancelled" : "failed"); throw; }
        }, token);

    private async Task<ResolvedCover?> ResolveCoreAsync(long movieId, CancellationToken token,
        ImageValidationMemo? validationMemo, bool includeThumbnailCache)
    {
        var candidates = new List<(long Id, string Path, string? ContentType, string Source)>();
        var cachedThumbnails = new Dictionary<string, (long Id, string Path)>(StringComparer.Ordinal);
        (string Video, long Size, string Modified, string Cover)? generatedCandidate = null;
        // Read all database state before touching the filesystem. Keeping a reader
        // open while validating a remote/NAS image can hold a SQLite read snapshot
        // across slow file IO and delay unrelated writers.
        await using (SqliteConnection connection = await OpenAsync(token)) {
            await using (SqliteCommand images = connection.CreateCommand()) {
                images.CommandText = """
                    SELECT Id,FilePath,ContentType,COALESCE(Ownership,''),COALESCE(SourceProvider,''),ImageType,COALESCE(IsLocked,0)
                      FROM Images
                     WHERE MovieId=$movie AND FilePath IS NOT NULL
                       AND ((ImageType='GeneratedCard' AND SourceProvider IN ('ManualCrop','ManualDisplay'))
                            OR ImageType='Poster')
                     ORDER BY
                       CASE WHEN ImageType='GeneratedCard' THEN 0 ELSE 1 END,
                       CASE WHEN ImageType='GeneratedCard' THEN CASE SourceProvider WHEN 'ManualDisplay' THEN 0 ELSE 1 END
                            WHEN IsLocked=1 OR Ownership='User' THEN 0
                            WHEN upper(COALESCE(SourceProvider,''))='NFO' THEN 2 ELSE 1 END,
                       CASE WHEN ImageType='Poster' AND COALESCE(SourceProvider,'')='LegacyFile' THEN 1 ELSE 0 END,
                       CASE WHEN ImageType='Poster' THEN IsLocked ELSE 0 END DESC,
                       IsPrimary DESC, Id DESC
                    """;
                images.Parameters.AddWithValue("$movie", movieId);
                PerformanceDiagnosticsRuntime.Service?.Record("Image", "Database", "SQLITE_FIRST_COMMAND_START", 0,
                    "Started", null, OpenMetadata());
                using IDisposable sqlStage = PerformanceDiagnosticsRuntime.BeginSpan("Image", "Database", "IMAGE_SQL_QUERY", null, new Dictionary<string, object?> { ["query"] = "posters" });
                await using SqliteDataReader reader = await images.ExecuteReaderAsync(token);
                while (await reader.ReadAsync(token)) {
                    string imageType = reader.GetString(5);
                    string sourceLabel;
                    if (string.Equals(imageType, "GeneratedCard", StringComparison.OrdinalIgnoreCase)) {
                        sourceLabel = "Manual";
                    } else {
                        string ownership = reader.GetString(3);
                        string provider = reader.GetString(4);
                        bool isLocked = reader.GetInt64(6) == 1;
                        sourceLabel = isLocked || string.Equals(ownership, "User", StringComparison.OrdinalIgnoreCase)
                            ? "Manual"
                            : string.Equals(provider, "NFO", StringComparison.OrdinalIgnoreCase) ? "NFO" : "Provider";
                    }
                    candidates.Add((reader.GetInt64(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), sourceLabel));
                }
            }
            bool hasGeneratedCoverInfo;
            if (GeneratedCoverTableExistsCache.TryGetValue(fullDatabasePath, out bool cachedHasTable) && cachedHasTable) {
                hasGeneratedCoverInfo = true;
            } else {
                await using SqliteCommand table = connection.CreateCommand();
                table.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='GeneratedCoverInfo'";
                using (PerformanceDiagnosticsRuntime.BeginSpan("Image", "Database", "IMAGE_SQL_QUERY", null,
                    new Dictionary<string, object?> { ["query"] = "generatedTableExists" }))
                    hasGeneratedCoverInfo = Convert.ToInt64(await table.ExecuteScalarAsync(token) ?? 0L) > 0;
                if (hasGeneratedCoverInfo) GeneratedCoverTableExistsCache[fullDatabasePath] = true;
            }
            if (hasGeneratedCoverInfo) {
                await using SqliteCommand generated = connection.CreateCommand();
                generated.CommandText = "SELECT SourceVideoPath,SourceVideoSize,SourceVideoModifiedTime,GeneratedCoverPath FROM GeneratedCoverInfo WHERE MovieId=$movie";
                generated.Parameters.AddWithValue("$movie", movieId);
                using IDisposable sqlStage = PerformanceDiagnosticsRuntime.BeginSpan("Image", "Database", "IMAGE_SQL_QUERY", null, new Dictionary<string, object?> { ["query"] = "generated" });
                await using SqliteDataReader generatedReader = await generated.ExecuteReaderAsync(token);
                if (await generatedReader.ReadAsync(token))
                    generatedCandidate = (generatedReader.GetString(0), generatedReader.GetInt64(1), generatedReader.GetString(2), generatedReader.GetString(3));
            }
            // The selected poster is validated after closing this connection. Read
            // its cache record now so a writer cannot block a second read after NAS file IO.
            if (includeThumbnailCache && candidates.Count > 0) {
                await using SqliteCommand cached = connection.CreateCommand();
                cached.CommandText = "SELECT Id,SourceImagePath,CachePath FROM ImageCacheEntries WHERE MovieId=$movie AND CacheKind='CardThumbnailV5' ORDER BY Id DESC";
                cached.Parameters.AddWithValue("$movie", movieId);
                using IDisposable sqlStage = PerformanceDiagnosticsRuntime.BeginSpan("Image", "Database", "IMAGE_SQL_QUERY", null, new Dictionary<string, object?> { ["query"] = "cached" });
                await using SqliteDataReader cacheReader = await cached.ExecuteReaderAsync(token);
                while (await cacheReader.ReadAsync(token)) {
                    if (!cacheReader.IsDBNull(1))
                        cachedThumbnails.TryAdd(cacheReader.GetString(1), (cacheReader.GetInt64(0), cacheReader.GetString(2)));
                }
            }
        }

        foreach ((long id, string path, string? contentType, string source) in candidates) {
            ImageValidationResult validation = await ImageFileValidator.ValidateAsync(path, contentType, token, validationMemo);
            if (validation.Valid) return new ResolvedCover(path, validation.ContentType, source, id) {
                CacheLookupIncluded = includeThumbnailCache,
                CachedThumbnail = cachedThumbnails.TryGetValue(path, out var cache) ? cache : null,
                SourceFingerprint = validation.Sha256,
            };
        }
        if (generatedCandidate is not { } generatedRow) return null;
        FileInfo videoInfo = new(generatedRow.Video);
        if (!videoInfo.Exists || videoInfo.Length != generatedRow.Size
            || videoInfo.LastWriteTimeUtc.Ticks.ToString() != generatedRow.Modified) return null;
        ImageValidationResult generatedValidation = await ImageFileValidator.ValidateAsync(generatedRow.Cover, null, token, validationMemo);
        return generatedValidation.Valid ? new(generatedRow.Cover, generatedValidation.ContentType, "Generated", null) : null;
    }

    public async Task<bool> HasFormalPosterAsync(long movieId, CancellationToken token = default)
    {
        var paths = new List<string>();
        await using (SqliteConnection connection = await OpenAsync(token))
        await using (SqliteCommand command = connection.CreateCommand()) {
            command.CommandText = "SELECT FilePath FROM Images WHERE MovieId=$movie AND ImageType='Poster' AND FilePath IS NOT NULL AND COALESCE(SourceProvider,'')<>'LegacyFile'";
            command.Parameters.AddWithValue("$movie", movieId);
            PerformanceDiagnosticsRuntime.Service?.Record("Image", "Database", "SQLITE_FIRST_COMMAND_START", 0,
                "Started", null, OpenMetadata());
            await using SqliteDataReader reader = await command.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token)) paths.Add(reader.GetString(0));
        }
        return paths.Any(File.Exists);
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken token)
    {
        using IDisposable diagnostics = PerformanceDiagnosticsRuntime.BeginSpan("Image", "Database", "IMAGE_DB_OPEN", null,
            new Dictionary<string, object?> { ["mode"] = SqliteOpenMode.ReadOnly.ToString(), ["source"] = "cover-resolver" });
        long started = Stopwatch.GetTimestamp();
        var connection = new SqliteConnection(ConnectionStringFor(databasePath));
        RecordOpenStage("SQLITE_CONNECTION_CREATE", started);
        try {
            started = Stopwatch.GetTimestamp();
            PerformanceDiagnosticsRuntime.Service?.Record("Image", "Database", "SQLITE_PHYSICAL_OPEN_START", 0,
                "Started", null, OpenMetadata());
            SqliteLockDiagnostics.AttachConnection(connection, "CoverResolver", "read");
            await connection.OpenAsync(token);
            RecordOpenStage("SQLITE_PHYSICAL_OPEN_END", started);
            started = Stopwatch.GetTimestamp();
            PerformanceDiagnosticsRuntime.Service?.Record("Image", "Database", "SQLITE_CONFIGURE_START", 0,
                "Started", null, OpenMetadata());
            await SqlitePriority.ConfigureConnectionAsync(connection, SqliteOpenMode.ReadOnly, token, OpenMetadata());
            RecordOpenStage("SQLITE_CONFIGURE_END", started);
            return connection;
        } catch {
            RecordOpenStage("SQLITE_OPEN_ERROR", started, "Error");
            await connection.DisposeAsync();
            throw;
        }
    }

    internal static string ConnectionStringFor(string path) => new SqliteConnectionStringBuilder {
        // Each cover request gets an isolated SQLite read cache. The shared
        // cache made the first wall load fan out into competing PRAGMA/open
        // waits when many cards requested images concurrently.
        DataSource = path, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Private,
        DefaultTimeout = ReadOnlyOpenTimeoutSeconds
    }.ToString();
}
