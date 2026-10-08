using System.Text.Json;
using LocalMediaManager.Bridge;
using LocalMediaManager.PerformanceHarness;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.PerformanceHarness.Tests;

public sealed class HarnessTests
{
    [Fact]
    public async Task PhaseB0TaskLogOrderingAndCountArePreserved()
    {
        HarnessPaths roots = UniqueRoots("phaseb0-order");
        ProductionFixture fixture = await ProductionFixtureBuilder.CreateAsync(roots, "phaseb0-order", CancellationToken.None, 4);
        await PrepareTaskRowsAsync(fixture.DatabaseFile, 4);
        (TaskLogService service, ITaskLogSink sink) = TaskLogSinkFactory.Create(fixture.DatabaseFile, "D_TASKLOG_COALESCED_BATCH", null);
        for (int i = 1; i <= 32; i++) await service.WriteAsync(i % 4 + 1, "Info", $"phaseb0-order-{i}");
        await service.HarnessFlushAsync();
        Assert.Equal(32, await ScalarAsync(fixture.DatabaseFile, "SELECT COUNT(*) FROM TaskLogs"));
        List<string> messages = await StringsAsync(fixture.DatabaseFile, "SELECT Message FROM TaskLogs ORDER BY Id");
        Assert.Equal(Enumerable.Range(1, 32).Select(i => $"phaseb0-order-{i}"), messages);
        TaskLogWriterSnapshot snapshot = service.HarnessSnapshot();
        Assert.Equal(32, snapshot.Submitted);
        Assert.Equal(32, snapshot.Persisted);
        Assert.Equal(0, snapshot.Lost);
        Assert.Equal(0, snapshot.PendingAtShutdown);
        Assert.True(snapshot.Transactions < snapshot.Persisted);
        Cleanup(roots);
    }

    [Fact]
    public async Task PhaseB0VisibilityAndNormalDrainAreObservable()
    {
        HarnessPaths roots = UniqueRoots("phaseb0-drain");
        ProductionFixture fixture = await ProductionFixtureBuilder.CreateAsync(roots, "phaseb0-drain", CancellationToken.None, 1);
        await PrepareTaskRowsAsync(fixture.DatabaseFile, 1);
        (TaskLogService service, ITaskLogSink sink) = TaskLogSinkFactory.Create(fixture.DatabaseFile, "C_TASKLOG_BUFFERED_SINGLE_WRITER", null);
        await service.WriteAsync(1, "Info", "phaseb0-drain-entry");
        await service.HarnessFlushAsync();
        TaskLogWriterSnapshot snapshot = service.HarnessSnapshot();
        Assert.Equal(1, snapshot.Persisted);
        Assert.Equal(0, snapshot.PendingAtShutdown);
        Assert.Equal(1, await ScalarAsync(fixture.DatabaseFile, "SELECT COUNT(*) FROM TaskLogs"));
        Assert.True(snapshot.VisibilityP95Ms >= 0);
        Assert.True(snapshot.QueueDepthMax <= 64);
        Cleanup(roots);
    }

    [Fact]
    public async Task PhaseB0QueueIsBoundedAndCancellationIsAccounted()
    {
        HarnessPaths roots = UniqueRoots("phaseb0-queue");
        ProductionFixture fixture = await ProductionFixtureBuilder.CreateAsync(roots, "phaseb0-queue", CancellationToken.None, 1);
        await PrepareTaskRowsAsync(fixture.DatabaseFile, 1);
        QueuedTaskLogSink sink = new(fixture.DatabaseFile, capacity: 1, batchSize: 1, batchWindowMs: 0, coalesce: false);
        TaskLogService service = TaskLogService.CreateForHarness(fixture.DatabaseFile, sink);
        await Task.WhenAll(Enumerable.Range(1, 64).Select(i => service.WriteAsync(1, "Debug", $"queue-{i}")));
        await service.HarnessFlushAsync();
        TaskLogWriterSnapshot snapshot = service.HarnessSnapshot();
        Assert.Equal(64, snapshot.Persisted);
        Assert.Equal(0, snapshot.PendingAtShutdown);
        Assert.InRange(snapshot.QueueDepthMax, 0, 1);

        QueuedTaskLogSink cancelledSink = new(fixture.DatabaseFile, capacity: 1, batchSize: 1, batchWindowMs: 0, coalesce: false);
        TaskLogService cancelledService = TaskLogService.CreateForHarness(fixture.DatabaseFile, cancelledSink);
        using CancellationTokenSource cts = new();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelledService.WriteAsync(1, "Debug", "cancelled", cts.Token));
        await cancelledService.HarnessCancelAsync();
        Assert.Equal(1, cancelledService.HarnessSnapshot().Lost);
        Cleanup(roots);
    }

    [Fact]
    public async Task PhaseB0CoordinatorPrioritizesMainWriterAndRemovesCancelledWaiter()
    {
        PriorityWriterCoordinator coordinator = new();
        TaskCompletionSource<IAsyncDisposable> heldSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = Task.Run(async () =>
        {
            IAsyncDisposable lease = await coordinator.EnterAsync(WriterLane.TaskLog, CancellationToken.None);
            heldSource.SetResult(lease);
            await release.Task;
            await lease.DisposeAsync();
        });
        IAsyncDisposable held = await heldSource.Task;
        using CancellationTokenSource cancelled = new();
        ValueTask<IAsyncDisposable> pending = coordinator.EnterAsync(WriterLane.MainWriter, cancelled.Token);
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.AsTask());
        release.SetResult(true);
        IAsyncDisposable next = await coordinator.EnterAsync(WriterLane.MainWriter, CancellationToken.None);
        await next.DisposeAsync();
        _ = held;
        WriterCoordinatorSnapshot snapshot = coordinator.Snapshot();
        Assert.True(snapshot.MainWriterWaitCount >= 1);
        Assert.InRange(snapshot.QueueDepthMax, 0, 1);
    }

    [Fact]
    public async Task ProductionDefaultTaskLogCompositionRemainsDirectSqlite()
    {
        HarnessPaths roots = UniqueRoots("phaseb0-default");
        ProductionFixture fixture = await ProductionFixtureBuilder.CreateAsync(roots, "phaseb0-default", CancellationToken.None, 1);
        await PrepareTaskRowsAsync(fixture.DatabaseFile, 1);
        TaskLogService service = new(fixture.DatabaseFile);
        await service.WriteAsync(1, "Info", "default-direct");
        Assert.Equal(1, await ScalarAsync(fixture.DatabaseFile, "SELECT COUNT(*) FROM TaskLogs"));
        Assert.Equal(1, service.HarnessSnapshot().Submitted);
        Cleanup(roots);
    }

    [Fact]
    public void PathGuardRejectsProductionAndOutsidePaths()
    {
        HarnessPaths roots = HarnessPaths.CreateDefault().Normalize();
        Assert.Throws<InvalidOperationException>(() => HarnessSafety.ValidateRoot(@"D:\自用软件\部署安装目录\本地媒体管理器\数据", "databasePath"));
        Assert.Throws<InvalidOperationException>(() => HarnessSafety.EnsureWithin(roots.TestRoot, @"D:\自用软件\部署安装目录\本地媒体管理器\data\fixture.db", "databasePath"));
        Assert.Throws<InvalidOperationException>(() => HarnessSafety.EnsureWithin(roots.TestRoot, "/data/LocalMediaManager.db", "databasePath"));
        HarnessSafety.ValidateFixturePaths(roots,
            Path.Combine(roots.TestRoot, "Work", "unit.db"),
            Path.Combine(roots.TestRoot, "Work", "media"),
            Path.Combine(roots.TestRoot, "Work", "images"),
            Path.Combine(roots.TestRoot, "Work", "cache"));
    }

    [Fact]
    public void PathGuardRejectsAllProtectedContainerAndNasRoots()
    {
        HarnessPaths roots = HarnessPaths.CreateDefault().Normalize();
        Assert.Throws<InvalidOperationException>(() => HarnessSafety.ValidateRoot(@"\\nas\share\lmm", "unc"));
        Assert.Throws<InvalidOperationException>(() => HarnessSafety.ValidateRoot(@"D:\media\fixture", "media"));
        Assert.Throws<InvalidOperationException>(() => HarnessSafety.ValidateRoot(@"D:\vol\fixture", "vol"));
        Assert.Throws<InvalidOperationException>(() => HarnessSafety.EnsureWithin(roots.TestRoot, "/media/fixture.db", "databasePath"));
        Assert.Throws<InvalidOperationException>(() => HarnessSafety.EnsureWithin(roots.TestRoot, "/vol/fixture.db", "databasePath"));
    }

    [Fact]
    public async Task ProductionFakeProviderDoesNotFallbackToNetwork()
    {
        ProductionFakeProvider provider = new(0);
        IReadOnlyList<LocalMediaManager.Bridge.MetadataSearchResult> results = await provider.SearchAsync("ABP-001", new(LocalMediaManager.Bridge.SettingsDefaults.Unified.MetaTube, LocalMediaManager.Bridge.SettingsDefaults.JavBus), CancellationToken.None);
        Assert.Single(results);
        LocalMediaManager.Bridge.ProviderMetadata? metadata = await provider.GetMetadataAsync(results[0], new(LocalMediaManager.Bridge.SettingsDefaults.Unified.MetaTube, LocalMediaManager.Bridge.SettingsDefaults.JavBus), CancellationToken.None);
        Assert.NotNull(metadata);
        Assert.Equal("MetaTube", metadata.Provider);
    }

    [Fact]
    public async Task FixtureGeneratorCreatesSupportedSyntheticShapes()
    {
        HarnessPaths roots = UniqueRoots("fixture");
        string runId = "unit-fixture";
        FixtureManifest fixture = await new FixtureGenerator().GenerateAsync(roots, runId, 33, 100, 10, CancellationToken.None);
        Assert.Equal(33, await ScalarAsync(fixture.DatabaseFile, "SELECT COUNT(*) FROM movies"));
        Assert.Equal(100, await ScalarAsync(fixture.DatabaseFile, "SELECT COUNT(*) FROM tasks"));
        Assert.Contains(fixture.Images, item => item.Format == "JPEG" && item.SizeClass == "small");
        Assert.Contains(fixture.Images, item => item.Format == "PNG" && item.Width == 1280 && item.Height == 720);
        Assert.Contains(fixture.Images, item => item.IsCorrupt);
        Assert.Contains(fixture.Images, item => item.IsMissing);
        Cleanup(roots);
    }

    [Fact]
    public async Task FakeProviderSupportsFixedResponseAndFailureProfile()
    {
        HarnessPaths roots = UniqueRoots("provider");
        string timelinePath = Path.Combine(roots.TestRoot, "timeline.jsonl");
        Directory.CreateDirectory(roots.TestRoot);
        using TimelineWriter timeline = new(timelinePath);
        FakeProvider provider = new(new ProviderProfile("fixed", 0, "success"), timeline);
        ProviderResponse response = await provider.SearchAsync("run", "operation", "HARNESS-MOV-000001", CancellationToken.None);
        Assert.True(response.Success);
        FakeProvider failing = new(new ProviderProfile("failure", 0, "failure"), timeline);
        await Assert.ThrowsAsync<InvalidOperationException>(() => failing.DetailAsync("run", "operation", "HARNESS-MOV-000001", CancellationToken.None));
        timeline.Dispose();
        Assert.True(File.ReadAllLines(timelinePath).Length >= 4);
        Cleanup(roots);
    }

    [Fact]
    public async Task HarnessSmokeProducesManifestSchemaAndPreservesCounts()
    {
        HarnessPaths roots = UniqueRoots("smoke");
        SmokeResult result = await new BenchmarkRunner().RunSmokeAsync(HarnessOptions.Smoke(roots));
        Assert.True(result.Passed);
        Assert.Equal(10, result.CompletedMovies);
        Assert.Equal(result.MovieCountBefore, result.MovieCountAfter);
        Assert.Equal(result.TaskCountBefore, result.TaskCountAfter);
        Assert.False(result.FormalDataAccessed);
        string manifestPath = Path.Combine(result.ResultDirectory, "run-manifest.json");
        using JsonDocument manifest = JsonDocument.Parse(await File.ReadAllTextAsync(manifestPath));
        Assert.Equal("HARNESS_SMOKE", manifest.RootElement.GetProperty("testName").GetString());
        Assert.Equal("harness-1", manifest.RootElement.GetProperty("schemaVersion").GetString());
        Assert.True(File.Exists(Path.Combine(result.ResultDirectory, "summary.md")));
        Assert.True(File.Exists(Path.Combine(result.ResultDirectory, "timeline.jsonl")));
        Assert.True(File.Exists(Path.Combine(result.ResultDirectory, "resource.csv")));
        Assert.True(File.Exists(Path.Combine(result.ResultDirectory, "errors.jsonl")));
        Assert.True(Directory.Exists(Path.Combine(result.ResultDirectory, "synthetic-fixture")));
        Assert.False(Directory.Exists(Path.Combine(roots.WorkRoot, result.RunId)));
        Assert.False(Directory.Exists(Path.Combine(roots.TempRoot, result.RunId)));
        Cleanup(roots);
    }

    [Fact]
    public void ManifestSchemaDoesNotContainCredentialsOrRealMovieFields()
    {
        RunManifest manifest = new(
            "HARNESS_SMOKE", "run-test", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "unknown", "1.4.5", false,
            "harness-1", new { movies = 10 }, new { name = "fixed-success" }, new { name = "small" }, 1,
            "D:/isolated/fixture.db", "D:/isolated", "D:/isolated/media", "D:/isolated/images", "D:/isolated/cache",
            new { processorCount = 1 }, new { gcTotalMemoryBytes = 1 }, new { fixtureRemoved = true }, "PASS", 0);
        string json = JsonSerializer.Serialize(manifest);
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("cookie", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Authorization", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("real", json, StringComparison.OrdinalIgnoreCase);
    }

    private static HarnessPaths UniqueRoots(string name)
    {
        string suffix = $"unit-{name}-{Guid.NewGuid():N}";
        return new HarnessPaths(
            Path.Combine(HarnessPaths.CreateDefault().TestRoot, "Unit", suffix),
            Path.Combine(HarnessPaths.CreateDefault().TempRoot, "Unit", suffix)).Normalize();
    }

    private static async Task<int> ScalarAsync(string database, string sql)
    {
        await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = database, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        await connection.OpenAsync();
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<List<string>> StringsAsync(string database, string sql)
    {
        List<string> values = [];
        await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = database, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        await connection.OpenAsync();
        await using SqliteCommand command = connection.CreateCommand(); command.CommandText = sql;
        await using SqliteDataReader reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) values.Add(reader.GetString(0));
        return values;
    }

    private static async Task PrepareTaskRowsAsync(string database, int count)
    {
        await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = database, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
        await connection.OpenAsync();
        for (int i = 0; i < count; i++)
        {
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "INSERT INTO Tasks(TaskType,Status,CreatedAt) VALUES('Sync','Running',$at)";
            command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
            await command.ExecuteNonQueryAsync();
        }
    }

    private static void Cleanup(HarnessPaths roots)
    {
        SqliteConnection.ClearAllPools();
        TryDelete(roots.TestRoot);
        TryDelete(roots.TempRoot);
    }

    private static void TryDelete(string path)
    {
        if (!Directory.Exists(path)) return;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try { Directory.Delete(path, true); return; }
            catch (IOException) when (attempt < 4) { Thread.Sleep(50); }
            catch (UnauthorizedAccessException) when (attempt < 4) { Thread.Sleep(50); }
        }
    }
}
