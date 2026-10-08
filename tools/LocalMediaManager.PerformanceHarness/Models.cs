using System.Text.Json.Serialization;

namespace LocalMediaManager.PerformanceHarness;

public sealed record HarnessOptions(
    HarnessPaths Paths,
    int Movies,
    int Tasks,
    int SyncMovies,
    int Concurrency,
    string ProviderProfile,
    int ProviderDelayMs,
    bool KeepFixture)
{
    public int ResourceSampleIntervalMs { get; init; } = 1000;
    public bool DiagnosticsEnabled { get; init; }
    public string WriterArm { get; init; } = "A_BASELINE";
    public string WriterProfile { get; init; } = "M";

    public static HarnessOptions Smoke(HarnessPaths? paths = null) => new(
        (paths ?? HarnessPaths.CreateDefault()).Normalize(),
        Movies: 10,
        Tasks: 100,
        SyncMovies: 10,
        Concurrency: 1,
        ProviderProfile: "fixed-success",
        ProviderDelayMs: 0,
        KeepFixture: false);
}

public sealed record FixtureManifest(
    int MovieCount,
    int TaskCount,
    int SyncMovieCount,
    string DatabaseFile,
    string MediaDirectory,
    string ImageDirectory,
    string CacheDirectory,
    IReadOnlyList<ImageFixture> Images);

public sealed record ImageFixture(
    string Name,
    string Format,
    string SizeClass,
    int Width,
    int Height,
    long Bytes,
    string Sha256,
    bool IsCorrupt,
    bool IsMissing);

public sealed record ProviderProfile(string Name, int DelayMs, string Scenario, int TimeoutMs = 1000);

public sealed record ProviderResponse(string OperationId, string MovieId, string Stage, string Title, bool Success, string? ErrorType = null);

public sealed record TimelineEvent(
    DateTimeOffset Timestamp,
    string RunId,
    string? OperationId,
    string Category,
    string Stage,
    string Event,
    double? DurationMs,
    int? QueueDepth,
    bool? Success,
    string? ErrorType,
    int? ActiveMoviesCurrent = null,
    int? ActiveMoviesMax = null,
    int? MovieIndex = null);

public sealed record ResourceSample(
    DateTimeOffset Timestamp,
    double ProcessCpuPercent,
    long WorkingSetBytes,
    long GcMemoryBytes,
    int ThreadCount,
    double? TotalCpuPercent);

public sealed record RunManifest(
    [property: JsonPropertyName("testName")] string TestName,
    [property: JsonPropertyName("runId")] string RunId,
    [property: JsonPropertyName("startedAt")] DateTimeOffset StartedAt,
    [property: JsonPropertyName("endedAt")] DateTimeOffset? EndedAt,
    [property: JsonPropertyName("gitRevision")] string GitRevision,
    [property: JsonPropertyName("serverVersion")] string ServerVersion,
    [property: JsonPropertyName("serverStarted")] bool ServerStarted,
    [property: JsonPropertyName("schemaVersion")] string SchemaVersion,
    [property: JsonPropertyName("fixtureSize")] object FixtureSize,
    [property: JsonPropertyName("providerProfile")] object ProviderProfile,
    [property: JsonPropertyName("imageProfile")] object ImageProfile,
    [property: JsonPropertyName("concurrency")] int Concurrency,
    [property: JsonPropertyName("databasePath")] string DatabasePath,
    [property: JsonPropertyName("testDirectory")] string TestDirectory,
    [property: JsonPropertyName("mediaPath")] string MediaPath,
    [property: JsonPropertyName("imagePath")] string ImagePath,
    [property: JsonPropertyName("cachePath")] string CachePath,
    [property: JsonPropertyName("cpu")] object Cpu,
    [property: JsonPropertyName("memory")] object Memory,
    [property: JsonPropertyName("cleanup")] object Cleanup,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("errorCount")] int ErrorCount);

public sealed record SmokeResult(
    string RunId,
    string ResultDirectory,
    int MovieCountBefore,
    int MovieCountAfter,
    int TaskCountBefore,
    int TaskCountAfter,
    int CompletedMovies,
    int ErrorCount,
    bool FormalDataAccessed,
    bool Passed,
    RunManifest Manifest);
