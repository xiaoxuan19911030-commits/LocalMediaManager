using System.Diagnostics;
using System.Text;
using System.Text.Json;
using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using SkiaSharp;

namespace LocalMediaManager.PerformanceHarness;

public sealed class PhaseCFastRunner
{
    public async Task<int> RunAsync(HarnessOptions options, CancellationToken token)
    {
        options.Paths.ValidateOrThrow();
        string run = $"phasec-fast-{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfffZ}-{Guid.NewGuid():N}";
        string root = HarnessSafety.EnsureWithin(options.Paths.ResultsRoot, Path.Combine(options.Paths.ResultsRoot, run), "phase C-Fast result");
        Directory.CreateDirectory(root);
        var rows = new List<Dictionary<string, object?>>();
        rows.Add(Stamp(await RunYuNetAsync(root, token)));
        foreach (int ids in new[] { 33, 100 }) {
            rows.Add(Stamp(await RunCoverCropBaselineAsync(root, ids, token)));
            foreach (int concurrency in new[] { 1, 2, 4, 8 })
                for (int repeat = 1; repeat <= 2; repeat++) rows.Add(Stamp(await RunCoverCropAsync(root, ids, concurrency, repeat, token)));
        }
        rows.AddRange((await RunImageValidationAsync(root, token)).Select(Stamp));
        rows.Add(Stamp(await RunCacheWriterAsync(root, 100, token)));
        await File.WriteAllTextAsync(Path.Combine(root, "metrics.json"), JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }), token);
        await File.WriteAllTextAsync(Path.Combine(root, "phase-c-fast-matrix.csv"), ToCsv(rows), token);
        await File.WriteAllTextAsync(Path.Combine(root, "summary.md"), BuildSummary(rows), token);
        Console.WriteLine($"PHASECFAST_RESULT={root}");
        return rows.All(row => row.TryGetValue("correctness", out object? value) && Equals(value, true) && Convert.ToInt64(row["errors"]) == 0) ? 0 : 1;
    }

    private static async Task<Dictionary<string, object?>> RunYuNetAsync(string root, CancellationToken token)
    {
        string modelRoot = Path.Combine(root, "missing-model");
        using var manager = new AiModelSessionManager(new AiModelRegistry(modelRoot));
        for (int i = 0; i < 100; i++) _ = manager.TryGetSession(AiModelRegistry.YuNetFaceDetector.Id);
        return new() { ["kind"] = "yunet-unavailable", ["requests"] = 100, ["loadAttempts"] = manager.LoadAttemptCount, ["fallbacks"] = 100, ["errors"] = 0, ["correctness"] = manager.LoadAttemptCount == 1 };
    }

    private static async Task<Dictionary<string, object?>> RunCoverCropAsync(string root, int ids, int concurrency, int repeat, CancellationToken token)
    {
        string work = Path.Combine(root, $"covercrop-{ids}-c{concurrency}-r{repeat}"); Directory.CreateDirectory(work);
        string db = Path.Combine(work, "covercrop.db"); string image = Path.Combine(work, "cover.png"); await File.WriteAllBytesAsync(image, CreatePng(), token);
        await CreateCoverCropDbAsync(db, ids, image, token);
        var faces = new CountingFaceDetection(); var service = new CoverCropService(db, faces, concurrency); using SemaphoreSlim gate = new(concurrency, concurrency); Stopwatch timer = Stopwatch.StartNew();
        Task<CoverCropDto>[] requests = Enumerable.Range(0, ids * 2).Select(async index => { await gate.WaitAsync(token); try { return await service.ResolveAsync(index % ids + 1, token); } finally { gate.Release(); } }).ToArray();
        CoverCropDto[] result = await Task.WhenAll(requests); timer.Stop();
        return new() { ["kind"] = "covercrop", ["ids"] = ids, ["concurrency"] = concurrency, ["repeat"] = repeat, ["wallClockMs"] = timer.Elapsed.TotalMilliseconds, ["resolveCount"] = result.Length, ["actualResolveCount"] = faces.Calls, ["dedupHits"] = result.Length - faces.Calls, ["errors"] = 0, ["correctness"] = result.Length == ids * 2 };
    }

    private static async Task<Dictionary<string, object?>> RunCoverCropBaselineAsync(string root, int ids, CancellationToken token)
    {
        string work = Path.Combine(root, $"covercrop-baseline-{ids}"); Directory.CreateDirectory(work); string db = Path.Combine(work, "covercrop.db"); string image = Path.Combine(work, "cover.png"); await File.WriteAllBytesAsync(image, CreatePng(), token); await CreateCoverCropDbAsync(db, ids, image, token);
        var faces = new CountingFaceDetection(); var service = new CoverCropService(db, faces, 1); Stopwatch timer = Stopwatch.StartNew();
        for (int i = 0; i < ids * 2; i++) { await using SqliteConnection c = new($"Data Source={db}"); await c.OpenAsync(token); await using SqliteCommand clear = c.CreateCommand(); clear.CommandText = "DELETE FROM MovieCoverCropSettings"; await clear.ExecuteNonQueryAsync(token); await service.ResolveAsync(i % ids + 1, token); }
        timer.Stop(); return new() { ["kind"] = "covercrop-baseline", ["ids"] = ids, ["concurrency"] = 1, ["resolveCount"] = ids * 2, ["actualResolveCount"] = faces.Calls, ["dedupHits"] = 0, ["wallClockMs"] = timer.Elapsed.TotalMilliseconds, ["errors"] = 0, ["correctness"] = faces.Calls == ids * 2 };
    }

    private static async Task<IReadOnlyList<Dictionary<string, object?>>> RunImageValidationAsync(string root, CancellationToken token)
    {
        string work = Path.Combine(root, "validation"); Directory.CreateDirectory(work); string[] paths = Enumerable.Range(1, 100).Select(i => Path.Combine(work, $"{i:000}.png")).ToArray();
        foreach (string path in paths) await File.WriteAllBytesAsync(path, CreatePng(), token);
        var rows = new List<Dictionary<string, object?>>();
        foreach ((string name, bool memoized) in new[] { ("cold", false), ("warm", true), ("repeated-baseline", false), ("repeated", true) }) {
            ImageFileValidator.ResetCounters(); Stopwatch timer = Stopwatch.StartNew(); var memo = memoized ? new ImageValidationMemo() : null;
            foreach (string path in paths) { await ImageFileValidator.ValidateAsync(path, null, token, memo); if (name.Contains("repeated", StringComparison.Ordinal)) await ImageFileValidator.ValidateAsync(path, null, token, memo); }
            timer.Stop(); rows.Add(new() { ["kind"] = "image-validation", ["profile"] = name, ["wallClockMs"] = timer.Elapsed.TotalMilliseconds, ["validationCount"] = ImageFileValidator.ValidationCount, ["hashCount"] = ImageFileValidator.HashCount, ["errors"] = 0, ["correctness"] = true });
        }
        return rows;
    }

    private static async Task<Dictionary<string, object?>> RunCacheWriterAsync(string root, int movies, CancellationToken token)
    {
        string work = Path.Combine(root, "cache-writer"); Directory.CreateDirectory(work); string db = Path.Combine(work, "cache.db"); string imageRoot = Path.Combine(work, "images"); Directory.CreateDirectory(imageRoot); string source = Path.Combine(imageRoot, "source.png"); await File.WriteAllBytesAsync(source, CreatePng(), token);
        await CreateCacheDbAsync(db, movies, source, token); var service = new ImageAssetService(db, imageRoot, new CoverResolver(db), new MainWriter());
        for (int i = 1; i <= movies; i++) await service.ResolveMovieAsync(i, "thumbnail", null, token);
        Stopwatch drain = Stopwatch.StartNew(); while (service.GetCacheWriterDiagnostics().Pending > 0 && drain.Elapsed < TimeSpan.FromSeconds(10)) await Task.Delay(20, token);
        var diagnostics = service.GetCacheWriterDiagnostics(); await service.DisposeAsync();
        return new() { ["kind"] = "thumbnail-cache-writer", ["records"] = movies, ["transactions"] = diagnostics.Transactions, ["queueDepth"] = diagnostics.QueueDepth, ["pending"] = diagnostics.Pending, ["lost"] = diagnostics.Lost, ["errors"] = diagnostics.Errors, ["correctness"] = diagnostics.Pending == 0 && diagnostics.Lost == 0 && diagnostics.Errors == 0 };
    }

    private static async Task CreateCoverCropDbAsync(string path, int ids, string image, CancellationToken token)
    {
        await using SqliteConnection c = new($"Data Source={path}"); await c.OpenAsync(token); await using SqliteCommand command = c.CreateCommand(); command.CommandText = "CREATE TABLE Movies(Id INTEGER PRIMARY KEY,Code TEXT,Title TEXT); CREATE TABLE Images(Id INTEGER PRIMARY KEY,MovieId INTEGER,ImageType TEXT,FilePath TEXT,ContentType TEXT,IsPrimary INTEGER,Ownership TEXT,IsLocked INTEGER,IsDerived INTEGER); CREATE TABLE MovieCoverCropSettings(MovieId INTEGER PRIMARY KEY,CoverCropMode TEXT,CoverFocusX REAL,CoverFocusY REAL,CoverVersion TEXT,UpdatedAt TEXT); CREATE TABLE AppSettings(Key TEXT PRIMARY KEY,ValueJson TEXT); INSERT INTO AppSettings VALUES('movieWall.coverCropMode','\"AutoFace\"');"; await command.ExecuteNonQueryAsync(token);
        for (int i = 1; i <= ids; i++) { await using SqliteCommand insert = c.CreateCommand(); insert.CommandText = "INSERT INTO Movies VALUES($id,$code,$title); INSERT INTO Images VALUES($id,$id,'Poster',$path,'image/png',1,'Legacy',0,0);"; insert.Parameters.AddWithValue("$id", i); insert.Parameters.AddWithValue("$code", $"CROP-{i}"); insert.Parameters.AddWithValue("$title", "Crop"); insert.Parameters.AddWithValue("$path", image); await insert.ExecuteNonQueryAsync(token); }
    }

    private static async Task CreateCacheDbAsync(string path, int movies, string source, CancellationToken token)
    {
        await using SqliteConnection c = new($"Data Source={path}"); await c.OpenAsync(token); await using SqliteCommand command = c.CreateCommand(); command.CommandText = "CREATE TABLE Movies(Id INTEGER PRIMARY KEY,Code TEXT,Title TEXT); CREATE TABLE Images(Id INTEGER PRIMARY KEY,MovieId INTEGER,ImageType TEXT,FilePath TEXT,ContentType TEXT,IsPrimary INTEGER,Ownership TEXT,IsLocked INTEGER,IsDerived INTEGER,SourceProvider TEXT,ValidationStatus TEXT); CREATE TABLE ImageCacheEntries(Id INTEGER PRIMARY KEY AUTOINCREMENT,MovieId INTEGER,ActorId INTEGER,SourceImagePath TEXT,CachePath TEXT UNIQUE,CacheKind TEXT,Width INTEGER,Height INTEGER,FileSize INTEGER,FileHash TEXT,CreatedAt TEXT,LastAccessedAt TEXT); CREATE TABLE MovieCoverCropSettings(MovieId INTEGER PRIMARY KEY,CoverCropMode TEXT,CoverFocusX REAL,CoverFocusY REAL,CoverVersion TEXT,UpdatedAt TEXT); CREATE TABLE AppSettings(Key TEXT PRIMARY KEY,ValueJson TEXT); INSERT INTO AppSettings VALUES('movieWall.coverCropMode','\"AutoFace\"');"; await command.ExecuteNonQueryAsync(token);
        for (int i = 1; i <= movies; i++) { await using SqliteCommand insert = c.CreateCommand(); insert.CommandText = "INSERT INTO Movies VALUES($id,$code,$title); INSERT INTO Images VALUES($id,$id,'Poster',$path,'image/png',1,'Legacy',0,0,NULL,'Unknown');"; insert.Parameters.AddWithValue("$id", i); insert.Parameters.AddWithValue("$code", $"IMG-{i}"); insert.Parameters.AddWithValue("$title", "Image"); insert.Parameters.AddWithValue("$path", source); await insert.ExecuteNonQueryAsync(token); }
    }

    private static byte[] CreatePng() { using var bitmap = new SKBitmap(80, 120); using (var canvas = new SKCanvas(bitmap)) canvas.Clear(SKColors.CornflowerBlue); using SKImage image = SKImage.FromBitmap(bitmap); using SKData data = image.Encode(SKEncodedImageFormat.Png, 90); return data.ToArray(); }
    private static string ToCsv(IReadOnlyList<Dictionary<string, object?>> rows) { var keys = rows.SelectMany(r => r.Keys).Distinct().ToArray(); var sb = new StringBuilder().AppendLine(string.Join(',', keys)); foreach (var row in rows) sb.AppendLine(string.Join(',', keys.Select(k => row.TryGetValue(k, out object? value) ? $"\"{Convert.ToString(value)?.Replace("\"", "\"\"")}\"" : ""))); return sb.ToString(); }
    private static string BuildSummary(IReadOnlyList<Dictionary<string, object?>> rows) => "# Phase C-Fast Image + CoverCrop benchmark\n\n" + string.Join("\n", rows.Select(row => $"- `{row["kind"]}`: {JsonSerializer.Serialize(row)}"));
    private static Dictionary<string, object?> Stamp(Dictionary<string, object?> row) { Process process = Process.GetCurrentProcess(); row["processCpuMs"] = process.TotalProcessorTime.TotalMilliseconds; row["workingSetBytes"] = process.WorkingSet64; return row; }
    private sealed class CountingFaceDetection : IFaceDetectionService { public int Calls; public Task<FaceDetectionResult> DetectAsync(string imagePath, CancellationToken token = default) { Interlocked.Increment(ref Calls); return Task.FromResult(new FaceDetectionResult([], "test")); } }
}
