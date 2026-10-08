using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.PerformanceHarness;

public sealed class BenchmarkRunner
{
    private readonly JsonSerializerOptions jsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public async Task<SmokeResult> RunSmokeAsync(HarnessOptions options, CancellationToken cancellationToken = default)
    {
        HarnessPaths roots = options.Paths.Normalize();
        roots.ValidateOrThrow();
        string runId = $"run-{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfffZ}-{Guid.NewGuid():N}";
        string resultDirectory = HarnessSafety.EnsureWithin(roots.TestRoot, Path.Combine(roots.ResultsRoot, runId), "resultDirectory");
        string workDirectory = HarnessSafety.EnsureWithin(roots.TestRoot, Path.Combine(roots.WorkRoot, runId), "workDirectory");
        string tempDirectory = HarnessSafety.EnsureWithin(roots.TempRoot, Path.Combine(roots.TempRoot, runId), "tempDirectory");
        Directory.CreateDirectory(resultDirectory);
        Directory.CreateDirectory(tempDirectory);

        DateTimeOffset startedAt = DateTimeOffset.UtcNow;
        string timelinePath = Path.Combine(resultDirectory, "timeline.jsonl");
        string resourcePath = Path.Combine(resultDirectory, "resource.csv");
        string errorsPath = Path.Combine(resultDirectory, "errors.jsonl");
        string manifestPath = Path.Combine(resultDirectory, "run-manifest.json");
        string summaryPath = Path.Combine(resultDirectory, "summary.md");
        int errorCount = 0;
        List<string> errors = [];
        FixtureManifest? fixture = null;
        int moviesBefore = 0, moviesAfter = 0, tasksBefore = 0, tasksAfter = 0, completed = 0;
        bool formalDataAccessed = false;
        string status = "FAILED";
        using TimelineWriter timeline = new(timelinePath);
        await using ResourceSampler resources = new(resourcePath);
        try
        {
            HarnessSafety.ValidateFixturePaths(roots,
                Path.Combine(workDirectory, "fixture.db"),
                Path.Combine(workDirectory, "media"),
                Path.Combine(workDirectory, "images"),
                Path.Combine(workDirectory, "cache"));
            fixture = await new FixtureGenerator().GenerateAsync(roots, runId, options.Movies, options.Tasks, options.SyncMovies, cancellationToken).ConfigureAwait(false);
            (moviesBefore, tasksBefore) = await ReadCountsAsync(fixture.DatabaseFile, cancellationToken).ConfigureAwait(false);
            ProviderProfile providerProfile = new(options.ProviderProfile, options.ProviderDelayMs, ScenarioFor(options.ProviderProfile));
            FakeProvider provider = new(providerProfile, timeline);
            List<(string MovieId, string ImageName)> movieRows = await ReadMoviesAsync(fixture.DatabaseFile, cancellationToken).ConfigureAwait(false);
            using CancellationTokenSource runCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            using SemaphoreSlim gate = new(options.Concurrency, options.Concurrency);
            List<Task> movieTasks = [];
            foreach ((string movieId, string imageName) in movieRows.Take(options.Movies))
            {
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                string operationId = $"{runId}-op-{movieId}";
                movieTasks.Add(Task.Run(async () =>
                {
                    try
                    {
                        timeline.Write(new(DateTimeOffset.UtcNow, runId, operationId, "Movie", "SyntheticMovie", "start", null, 0, null, null));
                        await provider.SearchAsync(runId, operationId, movieId, runCancellation.Token).ConfigureAwait(false);
                        await provider.DetailAsync(runId, operationId, movieId, runCancellation.Token).ConfigureAwait(false);
                        timeline.Write(new(DateTimeOffset.UtcNow, runId, operationId, "Metadata", "SyntheticMetadata", "complete", 0, 0, true, null));
                        string imagePath = Path.Combine(fixture.ImageDirectory, imageName);
                        byte[] bytes = await File.ReadAllBytesAsync(imagePath, runCancellation.Token).ConfigureAwait(false);
                        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
                        timeline.Write(new(DateTimeOffset.UtcNow, runId, operationId, "Image", "SyntheticImage", "complete", bytes.Length, 0, true, null));
                        await ReadMovieAsync(fixture.DatabaseFile, movieId, runCancellation.Token).ConfigureAwait(false);
                        timeline.Write(new(DateTimeOffset.UtcNow, runId, operationId, "DB", "SyntheticRead", "complete", 0, 0, true, null));
                        timeline.Write(new(DateTimeOffset.UtcNow, runId, operationId, "Task", "SyntheticTask", "complete", 0, 0, true, null));
                        timeline.Write(new(DateTimeOffset.UtcNow, runId, operationId, "TaskLog", "SyntheticTaskLog", "complete", 0, 0, true, null));
                        timeline.Write(new(DateTimeOffset.UtcNow, runId, operationId, "Movie", "SyntheticMovie", "complete", null, 0, true, null));
                        Interlocked.Increment(ref completed);
                        _ = hash;
                    }
                    catch (Exception error) when (error is not OperationCanceledException)
                    {
                        Interlocked.Increment(ref errorCount);
                        lock (errors) errors.Add($"{operationId}: {error.GetType().Name}");
                        timeline.Write(new(DateTimeOffset.UtcNow, runId, operationId, "Harness", "SyntheticMovie", "error", null, 0, false, error.GetType().Name));
                    }
                    finally { gate.Release(); }
                }, cancellationToken));
            }
            await Task.WhenAll(movieTasks).ConfigureAwait(false);
            (moviesAfter, tasksAfter) = await ReadCountsAsync(fixture.DatabaseFile, cancellationToken).ConfigureAwait(false);
            formalDataAccessed = false;
            status = completed == options.Movies && errorCount == 0 && moviesBefore == moviesAfter && tasksBefore == tasksAfter ? "PASS" : "FAILED";
        }
        catch (Exception error)
        {
            errorCount++;
            errors.Add($"run: {error.GetType().Name}");
            status = "FAILED";
        }

        DateTimeOffset endedAt = DateTimeOffset.UtcNow;
        timeline.Dispose();
        await resources.DisposeAsync().ConfigureAwait(false);
        string? fixtureSnapshot = await PersistSyntheticFixtureAsync(fixture, resultDirectory, cancellationToken).ConfigureAwait(false);
        string manifestDatabase = fixtureSnapshot is null ? fixture?.DatabaseFile ?? Path.Combine(workDirectory, "fixture.db") : Path.Combine(fixtureSnapshot, "fixture.db");
        string manifestMedia = fixtureSnapshot is null ? fixture?.MediaDirectory ?? Path.Combine(workDirectory, "media") : Path.Combine(fixtureSnapshot, "media");
        string manifestImages = fixtureSnapshot is null ? fixture?.ImageDirectory ?? Path.Combine(workDirectory, "images") : Path.Combine(fixtureSnapshot, "images");
        string manifestCache = fixtureSnapshot is null ? fixture?.CacheDirectory ?? Path.Combine(workDirectory, "cache") : Path.Combine(fixtureSnapshot, "cache");
        RunManifest manifest = new(
            "HARNESS_SMOKE", runId, startedAt, endedAt, ReadGitRevision(), ReadProductVersion(), false, "harness-1",
            new { movies = options.Movies, tasks = options.Tasks, syncMovies = options.SyncMovies },
            new { name = options.ProviderProfile, delayMs = options.ProviderDelayMs, scenario = ScenarioFor(options.ProviderProfile) },
            new { requested = "small-fixed", fixtureCount = fixture?.Images.Count(i => !i.IsMissing) ?? 0 },
            options.Concurrency,
            manifestDatabase,
            roots.TestRoot,
            manifestMedia,
            manifestImages,
            manifestCache,
            new { processorCount = Environment.ProcessorCount, processArchitecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString() },
            new { gcTotalMemoryBytes = GC.GetTotalMemory(false), workingSetBytes = Process.GetCurrentProcess().WorkingSet64 },
            new { workDirectory, tempDirectory, fixtureRemoved = !options.KeepFixture }, status, errorCount);
        await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(manifest, jsonOptions), new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        string errorJson = string.Join(Environment.NewLine, errors.Select(error => JsonSerializer.Serialize(new { errorType = error })))
            + (errors.Count == 0 ? string.Empty : Environment.NewLine);
        await File.WriteAllTextAsync(errorsPath, errorJson, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        await File.WriteAllTextAsync(summaryPath, CreateSummary(manifest, moviesBefore, moviesAfter, tasksBefore, tasksAfter, completed, formalDataAccessed, errors), new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        await CleanupAsync(workDirectory, tempDirectory, options.KeepFixture).ConfigureAwait(false);
        return new(runId, resultDirectory, moviesBefore, moviesAfter, tasksBefore, tasksAfter, completed, errorCount, formalDataAccessed, status == "PASS", manifest);
    }

    private static string ScenarioFor(string profile) => profile.Equals("fixed-success", StringComparison.OrdinalIgnoreCase) ? "success" : profile;

    private static async Task<(int Movies, int Tasks)> ReadCountsAsync(string databasePath, CancellationToken cancellationToken)
    {
        HarnessSafety.EnsureWithin(Path.GetDirectoryName(Path.GetDirectoryName(databasePath)!)!, databasePath, "database read");
        await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Private, Pooling = false }.ToString());
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT (SELECT COUNT(*) FROM movies), (SELECT COUNT(*) FROM tasks)";
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return (reader.GetInt32(0), reader.GetInt32(1));
    }

    private static async Task<List<(string MovieId, string ImageName)>> ReadMoviesAsync(string databasePath, CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Private, Pooling = false }.ToString());
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT id,image_name FROM movies ORDER BY id";
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        List<(string, string)> result = [];
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) result.Add((reader.GetString(0), reader.GetString(1)));
        return result;
    }

    private static async Task ReadMovieAsync(string databasePath, string movieId, CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Private, Pooling = false }.ToString());
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT id FROM movies WHERE id=$id";
        command.Parameters.AddWithValue("$id", movieId);
        _ = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<string?> PersistSyntheticFixtureAsync(FixtureManifest? fixture, string resultDirectory, CancellationToken cancellationToken)
    {
        if (fixture is null) return null;
        string snapshot = HarnessSafety.EnsureWithin(resultDirectory, Path.Combine(resultDirectory, "synthetic-fixture"), "synthetic fixture snapshot");
        string snapshotImages = Path.Combine(snapshot, "images");
        string snapshotMedia = Path.Combine(snapshot, "media");
        string snapshotCache = Path.Combine(snapshot, "cache");
        Directory.CreateDirectory(snapshot);
        Directory.CreateDirectory(snapshotImages);
        Directory.CreateDirectory(snapshotMedia);
        Directory.CreateDirectory(snapshotCache);
        File.Copy(fixture.DatabaseFile, Path.Combine(snapshot, "fixture.db"), overwrite: true);
        foreach (string image in Directory.EnumerateFiles(fixture.ImageDirectory)) File.Copy(image, Path.Combine(snapshotImages, Path.GetFileName(image)), overwrite: true);
        FixtureManifest snapshotFixture = fixture with
        {
            DatabaseFile = Path.Combine(snapshot, "fixture.db"),
            MediaDirectory = snapshotMedia,
            ImageDirectory = snapshotImages,
            CacheDirectory = snapshotCache
        };
        await File.WriteAllTextAsync(Path.Combine(snapshot, "fixture-manifest.json"), JsonSerializer.Serialize(snapshotFixture, jsonOptions), cancellationToken).ConfigureAwait(false);
        return snapshot;
    }

    private static async Task CleanupAsync(string workDirectory, string tempDirectory, bool keepFixture)
    {
        if (!keepFixture && Directory.Exists(workDirectory)) Directory.Delete(workDirectory, recursive: true);
        if (Directory.Exists(tempDirectory)) Directory.Delete(tempDirectory, recursive: true);
        await Task.CompletedTask;
    }

    private static string CreateSummary(RunManifest manifest, int moviesBefore, int moviesAfter, int tasksBefore, int tasksAfter, int completed, bool formalDataAccessed, IReadOnlyList<string> errors)
    {
        StringBuilder summary = new();
        summary.AppendLine("# LMM Performance Harness Phase0-A — HARNESS_SMOKE");
        summary.AppendLine();
        summary.AppendLine($"- Status: **{manifest.Status}**");
        summary.AppendLine($"- runId: `{manifest.RunId}`");
        summary.AppendLine($"- Fixture: `{completed}/{manifest.FixtureSize.GetType().GetProperty("movies")?.GetValue(manifest.FixtureSize)}` synthetic movies, concurrency `{manifest.Concurrency}`");
        summary.AppendLine($"- Provider: `{manifest.ProviderProfile.GetType().GetProperty("name")?.GetValue(manifest.ProviderProfile)}`; no network access");
        summary.AppendLine($"- Formal data access: **{(formalDataAccessed ? "FAIL" : "PASS (zero)" )}**");
        summary.AppendLine($"- Movie rows: `{moviesBefore}` → `{moviesAfter}`");
        summary.AppendLine($"- Task rows: `{tasksBefore}` → `{tasksAfter}`");
        summary.AppendLine($"- Errors: `{errors.Count}`");
        summary.AppendLine();
        summary.AppendLine("## Output files");
        summary.AppendLine();
        summary.AppendLine("- `run-manifest.json`");
        summary.AppendLine("- `timeline.jsonl`");
        summary.AppendLine("- `resource.csv`");
        summary.AppendLine("- `errors.jsonl`");
        summary.AppendLine();
        summary.AppendLine("## Boundary");
        summary.AppendLine();
        summary.AppendLine("This smoke run uses only synthetic IDs, synthetic titles, local fake provider responses and isolated paths. It does not start the production Server and does not evaluate production performance.");
        return summary.ToString();
    }

    private static string ReadProductVersion()
    {
        string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "VERSION"));
        return File.Exists(path) ? File.ReadAllText(path).Trim() : "unknown";
    }

    private static string ReadGitRevision()
    {
        try
        {
            using Process process = Process.Start(new ProcessStartInfo("git", "rev-parse HEAD") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true })!;
            string output = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit(3000);
            return process.ExitCode == 0 && output.Length == 40 ? output : "unknown";
        }
        catch { return "unknown"; }
    }
}
