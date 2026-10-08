using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using LocalMediaManager.Bridge;

namespace LocalMediaManager.PerformanceHarness;

public sealed record ProductionFixture(
    string RunId, string WorkDirectory, string DatabaseFile, string MediaDirectory, string ImageDirectory,
    string CacheDirectory, string StorageDirectory, IReadOnlyDictionary<string, byte[]> ImagePayloads,
    int MigrationCount, int SchemaVersion, IReadOnlyList<string> RequiredTables);

public static class ProductionFixtureBuilder
{
    public static async Task<ProductionFixture> CreateAsync(HarnessPaths roots, string runId, CancellationToken token, int movieCount = 10)
    {
        if (movieCount < 1) throw new ArgumentOutOfRangeException(nameof(movieCount));
        string work = HarnessSafety.EnsureWithin(roots.TestRoot, Path.Combine(roots.WorkRoot, runId), "production fixture work");
        string databaseRoot = HarnessSafety.EnsureWithin(roots.TestRoot, Path.Combine(work, "data"), "production fixture data");
        string database = Path.Combine(databaseRoot, "LocalMediaManager.db");
        string media = HarnessSafety.EnsureWithin(roots.TestRoot, Path.Combine(work, "media"), "production fixture media");
        string images = HarnessSafety.EnsureWithin(roots.TestRoot, Path.Combine(work, "images"), "production fixture images");
        string cache = HarnessSafety.EnsureWithin(roots.TestRoot, Path.Combine(work, "cache"), "production fixture cache");
        string storage = HarnessSafety.EnsureWithin(roots.TestRoot, Path.Combine(media, "MediaStorage"), "production fixture storage");
        HarnessSafety.ValidateFixturePaths(roots, database, media, images, cache);
        Directory.CreateDirectory(work); Directory.CreateDirectory(media); Directory.CreateDirectory(images); Directory.CreateDirectory(cache); Directory.CreateDirectory(storage);

        // Reuse only the existing synthetic image generator; the database below is always created by formal Migration.
        await new FixtureGenerator().GenerateImagesOnlyAsync(images, token);
        Dictionary<string, byte[]> payloads = new(StringComparer.OrdinalIgnoreCase)
        {
            ["poster.jpg"] = await File.ReadAllBytesAsync(Path.Combine(images, "medium.jpg"), token),
            ["background.jpg"] = await File.ReadAllBytesAsync(Path.Combine(images, "large.jpg"), token),
            ["actor-1.jpg"] = await File.ReadAllBytesAsync(Path.Combine(images, "small.jpg"), token),
            ["actor-2.jpg"] = await File.ReadAllBytesAsync(Path.Combine(images, "medium.jpg"), token),
            ["actor-3.jpg"] = await File.ReadAllBytesAsync(Path.Combine(images, "large.jpg"), token),
        };

        IReadOnlyList<int> applied = await DatabaseUpgradeRunner.InitializeFreshAsync(work);
        await SeedAsync(database, media, storage, movieCount, token);
        int schemaVersion = await ScalarIntAsync(database, "SELECT CAST(Value AS INTEGER) FROM DatabaseMetadata WHERE Key='SchemaVersion'", token);
        string[] required = ["Movies", "MediaFiles", "Tasks", "TaskLogs", "Images", "ImageCacheEntries", "MovieGenres", "MovieActors", "MovieDirectors", "MovieStudios", "ExternalIds", "NfoDocuments"];
        foreach (string table in required)
            if (await ScalarIntAsync(database, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$name", token, ("$name", table)) != 1)
                throw new InvalidDataException($"Formal migration did not create required table: {table}");
        await File.WriteAllTextAsync(Path.Combine(work, "migration-evidence.json"), JsonSerializer.Serialize(new { schemaVersion, migrationCount = applied.Count + 1, appliedVersions = new[] { 1 }.Concat(applied), requiredTables = required }), token);
        return new(runId, work, database, media, images, cache, storage, payloads, applied.Count + 1, schemaVersion, required);
    }

    private static async Task SeedAsync(string database, string media, string storage, int movieCount, CancellationToken token)
    {
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = database, Mode = SqliteOpenMode.ReadWrite, Cache = SqliteCacheMode.Private, Pooling = false }.ToString());
        await connection.OpenAsync(token);
        await using SqliteTransaction tx = (SqliteTransaction)await connection.BeginTransactionAsync(token);
        long library = await InsertIdAsync(connection, tx, "INSERT INTO Libraries(Name,Description,IsEnabled,SortOrder,CreatedAt,UpdatedAt,LibraryType) VALUES('Synthetic Standard',NULL,1,0,$at,$at,'Standard'); SELECT last_insert_rowid();", ("$at", at));
        await ExecuteAsync(connection, tx, "INSERT INTO LibraryFolders(LibraryId,FolderPath,NormalizedPath,IncludeSubfolders,IsEnabled,ScanMode,CreatedAt,UpdatedAt) VALUES($library,$path,$path,1,1,'normal',$at,$at)", ("$library", library), ("$path", media), ("$at", at));
        await ExecuteAsync(connection, tx, "INSERT INTO AppSettings(Key,ValueJson,ValueType,UpdatedAt) VALUES('mediaStorage.rootPath',$root,'string',$at) ON CONFLICT(Key) DO UPDATE SET ValueJson=excluded.ValueJson,UpdatedAt=excluded.UpdatedAt", ("$root", JsonSerializer.Serialize(storage)), ("$at", at));
        for (int i = 1; i <= movieCount; i++)
        {
            string code = $"ABP-{i:000}";
            string file = Path.Combine(media, code + ".mp4");
            await File.WriteAllBytesAsync(file, [0, 1, 2, 3, 4], token);
            long movie = await InsertIdAsync(connection, tx, "INSERT INTO Movies(Code,Title,CreatedAt,UpdatedAt,ScrapeStatus) VALUES($code,$title,$at,$at,'unknown'); SELECT last_insert_rowid();", ("$code", code), ("$title", $"Synthetic Movie {i:000}"), ("$at", at));
            await ExecuteAsync(connection, tx, "INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES($movie,$library,$path,$path,$name,'.mp4',5,'Video','Local',1,'Present',$at,$at)", ("$movie", movie), ("$library", library), ("$path", file), ("$name", Path.GetFileName(file)), ("$at", at));
        }
        await tx.CommitAsync(token);
    }

    private static async Task<int> ScalarIntAsync(string database, string sql, CancellationToken token, params (string Name, object Value)[] parameters)
    {
        await using SqliteConnection c = new(new SqliteConnectionStringBuilder { DataSource = database, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Private, Pooling = false }.ToString());
        await c.OpenAsync(token); await using SqliteCommand x = c.CreateCommand(); x.CommandText = sql; foreach (var p in parameters) x.Parameters.AddWithValue(p.Name, p.Value); return Convert.ToInt32(await x.ExecuteScalarAsync(token) ?? 0);
    }
    private static async Task<long> InsertIdAsync(SqliteConnection c, SqliteTransaction tx, string sql, params (string Name, object Value)[] p) { await using SqliteCommand x = c.CreateCommand(); x.Transaction = tx; x.CommandText = sql; foreach (var value in p) x.Parameters.AddWithValue(value.Name, value.Value); return Convert.ToInt64(await x.ExecuteScalarAsync() ?? 0); }
    private static async Task ExecuteAsync(SqliteConnection c, SqliteTransaction tx, string sql, params (string Name, object Value)[] p) { await using SqliteCommand x = c.CreateCommand(); x.Transaction = tx; x.CommandText = sql; foreach (var value in p) x.Parameters.AddWithValue(value.Name, value.Value); await x.ExecuteNonQueryAsync(); }
}
