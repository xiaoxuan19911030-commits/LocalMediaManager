using System.IO.Compression;
using System.Text.Json;
using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

[Collection(RuntimeDiagnosticsCollection.Name)]
public sealed class PerformanceDiagnosticsServiceTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-performance-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void DiagnosticsAreDisabledByDefault()
    {
        using var service = Create();
        Assert.False(service.Enabled);
        Assert.False(service.Status().Enabled);
        Assert.Empty(service.Status().SessionId);
    }

    [Fact]
    public async Task StartCreatesSessionAndRuntimeLog()
    {
        using var service = Create();
        PerformanceSessionInfo status = await service.StartAsync(new("desktop", "1.3.6", "test", 2));
        Assert.True(status.Enabled);
        Assert.StartsWith("perf-", status.SessionId);
        Assert.True(File.Exists(status.RecentDiagnosticFile));
        string runtimeInfo = File.ReadAllText(Path.Combine(status.LogDirectory, status.SessionId, "runtime-info.json"));
        Assert.Contains("buildRevision", runtimeInfo);
        Assert.Contains("sqliteLockDiagnosticsEnabled", runtimeInfo);
        Assert.Contains("sqliteLockDiagnosticsEnvironmentEnabled", runtimeInfo);
        Assert.Contains("sqliteLockDiagnosticsRuntimeSessionEnabled", runtimeInfo);
        using (JsonDocument runtime = JsonDocument.Parse(runtimeInfo))
            Assert.True(runtime.RootElement.GetProperty("sqliteLockDiagnosticsRuntimeSessionEnabled").GetBoolean());
        status = service.Stop();
        Assert.Contains("PERFORMANCE_DIAGNOSTICS_SESSION_START", File.ReadAllText(status.RecentDiagnosticFile!));
    }

    [Fact]
    public async Task CoverResolverOpenEmitsSeparatedStagesWithoutDatabasePath()
    {
        Directory.CreateDirectory(root);
        string database = Path.Combine(root, "cover.db");
        await using (SqliteConnection setup = new(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString())) {
            await setup.OpenAsync();
            await using SqliteCommand command = setup.CreateCommand();
            command.CommandText = "CREATE TABLE Images(Id INTEGER PRIMARY KEY,MovieId INTEGER,ImageType TEXT,SourceProvider TEXT,FilePath TEXT,ContentType TEXT,Ownership TEXT,IsPrimary INTEGER,IsLocked INTEGER);";
            await command.ExecuteNonQueryAsync();
        }
        using var service = new PerformanceDiagnosticsService(root, database);
        await service.StartAsync(new("web", "1.4.4", null, null));
        PerformanceDiagnosticsRuntime.Service = service;
        try {
            using (service.PushOperation("image-chain-test"))
                Assert.Null(await new CoverResolver(database).ResolveAsync(1));
        }
        finally { PerformanceDiagnosticsRuntime.Service = null; service.Stop(); }
        string log = File.ReadAllText(service.Status().RecentDiagnosticFile!);
        foreach (string stage in new[] { "SQLITE_CONNECTION_CREATE", "SQLITE_PHYSICAL_OPEN_START", "SQLITE_PHYSICAL_OPEN_END",
            "SQLITE_CONFIGURE_START", "SQLITE_CONFIGURE_END", "SQLITE_PRAGMA_START", "SQLITE_PRAGMA_END", "SQLITE_FIRST_COMMAND_START" })
            Assert.Contains(stage, log);
        Assert.Contains("databasePathHash", log);
        Assert.Contains("\"pooling\":true", log);
        Assert.DoesNotContain(database.Replace('\\', '/'), log);
        using (ZipArchive archive = ZipFile.OpenRead(service.CreateExport(true).Path)) {
            ZipArchiveEntry raw = Assert.Single(archive.Entries, entry => entry.Name.StartsWith("performance-") && entry.Name.EndsWith(".log"));
            using var reader = new StreamReader(raw.Open());
            string exported = reader.ReadToEnd();
            Assert.Contains("IMAGE_SQL_QUERY", exported);
            Assert.Contains("generatedTableExists", exported);
            Assert.Contains("image-chain-test", exported);
        }
        SqliteConnection.ClearAllPools();
    }

    [Fact]
    public async Task OperationAndParentAreWrittenToChildSpan()
    {
        using var service = Create();
        await service.StartAsync(new("web", "1.3.6", null, null));
        using (service.PushOperation("parent-operation", "root-operation"))
            service.Record("Database", "MovieWall", "PAGE_QUERY", 12, "Success", 48);
        service.Stop();
        string log = File.ReadAllText(service.Status().RecentDiagnosticFile!);
        Assert.Contains("parent-operation", log);
        Assert.Contains("root-operation", log);
    }

    [Fact]
    public async Task StopWritesSummaryAndStopsDetailedRecording()
    {
        using var service = Create();
        await service.StartAsync(new("desktop", null, null, null));
        service.Record("Api", "/api/videos", "API_TOTAL", 350, "Success", 48);
        PerformanceSessionInfo stopped = service.Stop();
        long bytes = stopped.LogBytes;
        service.Record("Api", "/api/ignored", "API_TOTAL", 10, "Success");
        Assert.False(stopped.Enabled);
        Assert.Equal(bytes, service.Status().LogBytes);
        Assert.True(File.Exists(stopped.SummaryJson));
        Assert.True(File.Exists(stopped.SummaryText));
    }

    [Fact]
    public async Task SensitiveExtraKeysNeverEnterLog()
    {
        using var service = Create();
        await service.StartAsync(new("desktop", null, null, null));
        service.Record(new(null, null, "Frontend", "Request", "API_RESPONSE", 5, "Success", null,
            new Dictionary<string, JsonElement> {
                ["route"] = JsonSerializer.SerializeToElement("/api/videos"),
                ["Authorization"] = JsonSerializer.SerializeToElement("Bearer secret-value"),
                ["cookie"] = JsonSerializer.SerializeToElement("private-cookie"),
            }));
        service.Stop();
        string log = File.ReadAllText(service.Status().RecentDiagnosticFile!);
        Assert.Contains("/api/videos", log);
        Assert.DoesNotContain("secret-value", log);
        Assert.DoesNotContain("private-cookie", log);
    }

    [Fact]
    public async Task SummaryIncludesPercentilesAndRuleFindings()
    {
        using var service = Create();
        await service.StartAsync(new("web", null, null, null));
        for (int index = 0; index < 101; index++) service.Record("Database", "MovieWall", "PAGE_QUERY", index + 1, "Success", 1);
        PerformanceSessionInfo status = service.GenerateSummary();
        string summary = File.ReadAllText(status.SummaryJson!);
        Assert.Contains("p95Ms", summary);
        Assert.Contains("Possible N+1 Query", summary);
    }

    [Fact]
    public async Task ExportExcludesDatabaseAndCanHideMediaPaths()
    {
        using var service = Create();
        await service.StartAsync(new("web", null, null, null));
        service.Record("FileSystem", "Read", "FILE_OPEN", 3, "Success", null,
            new Dictionary<string, object?> { ["path"] = "/media-roots/abc/private-name/movie.mp4" });
        service.GenerateSummary();
        PerformanceExportResult export = service.CreateExport(true);
        using ZipArchive archive = ZipFile.OpenRead(export.Path);
        Assert.DoesNotContain(archive.Entries, item => item.Name.EndsWith(".db", StringComparison.OrdinalIgnoreCase));
        Assert.All(archive.Entries, entry => {
            using StreamReader reader = new(entry.Open());
            Assert.DoesNotContain("private-name", reader.ReadToEnd());
        });
    }

    [Fact]
    public async Task CleanupKeepsCurrentSession()
    {
        using var service = Create();
        PerformanceSessionInfo active = await service.StartAsync(new("desktop", null, null, null));
        string old = Path.Combine(active.LogDirectory, "perf-20000101T000000Z-old");
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "performance-0001.log"), "old");
        Assert.Equal(1, service.ClearOldSessions());
        Assert.True(Directory.Exists(Path.Combine(active.LogDirectory, active.SessionId)));
    }

    [Fact]
    public async Task DuplicateImageReadProducesFindingEvent()
    {
        using var service = Create();
        await service.StartAsync(new("web", null, null, null));
        var extra = new Dictionary<string, object?> { ["path"] = "/media-roots/a/poster.jpg" };
        service.Record("Image", "Response", "IMAGE_FILE_OPEN", 1, "Success", null, extra);
        service.Record("Image", "Response", "IMAGE_FILE_OPEN", 1, "Success", null, extra);
        service.Stop();
        Assert.Contains("DUPLICATE_IMAGE_READ", File.ReadAllText(service.Status().RecentDiagnosticFile!));
    }

    [Fact]
    public async Task AggregatedStagesWriteOneSummaryEventInsteadOfPerItemEvents()
    {
        using var service = Create();
        await service.StartAsync(new("desktop", null, null, null));
        PerformanceDiagnosticsRuntime.Service = service;
        using (PerformanceStageAggregation aggregation = PerformanceDiagnosticsRuntime.BeginAggregation("Scan", "LibraryScan"))
        {
            using (aggregation.Measure("FILE_FILTER")) Thread.SpinWait(100);
            using (aggregation.Measure("FILE_FILTER")) Thread.SpinWait(100);
            using (aggregation.Measure("FILE_FILTER")) Thread.SpinWait(100);
        }
        service.Stop();
        string log = File.ReadAllText(service.Status().RecentDiagnosticFile!);
        Assert.Equal(1, log.Split("\"stage\":\"FILE_FILTER\"", StringSplitOptions.None).Length - 1);
        Assert.Contains("\"itemCount\":3", log);
        Assert.Contains("p95Ms", log);
    }

    [Fact]
    public async Task SummaryContainsResourceImageBackgroundAndScaleSections()
    {
        using var service = Create();
        await service.StartAsync(new("fnos", null, null, 2));
        service.Record("Resource", "Server", "RESOURCE_SAMPLE", 0, "Success", null,
            new Dictionary<string, object?> { ["processCpuPercent"] = 12.5, ["workingSetBytes"] = 1000, ["managedHeapBytes"] = 500, ["threadCount"] = 4 });
        service.Record("Image", "Load", "IMAGE_TOTAL", 8, "Success", 1,
            new Dictionary<string, object?> { ["cache"] = "browser", ["transferBytes"] = 0 });
        service.Record("BackgroundTask", "Scan", "BACKGROUND_TASK_SNAPSHOT", 0, "Success", 1,
            new Dictionary<string, object?> { ["status"] = "Running", ["stage"] = "Scanning" });
        service.Record("MovieWall", "Open", "UI_COMPLETE", 100, "Success", 60,
            new Dictionary<string, object?> { ["pageSize"] = 60, ["pagination"] = "offset", ["virtualization"] = false });
        PerformanceSessionInfo status = service.GenerateSummary();
        string summary = File.ReadAllText(status.SummaryJson!);
        Assert.Contains("imageTotals", summary);
        Assert.Contains("resourcePeaks", summary);
        Assert.Contains("backgroundTaskTimeline", summary);
        Assert.Contains("scaleAssessment", summary);
        Assert.Contains("ProjectionNotMeasured", summary);
        Assert.True(File.Exists(Path.Combine(status.LogDirectory, status.SessionId, "runtime-info.json")));
        Assert.True(File.Exists(Path.Combine(status.LogDirectory, status.SessionId, "version-info.json")));
    }

    [Fact]
    public async Task InternalObjectExtrasAlsoRemoveSensitiveKeys()
    {
        using var service = Create();
        await service.StartAsync(new("desktop", null, null, null));
        service.Record("Api", "Test", "API_TOTAL", 1, "Success", null,
            new Dictionary<string, object?> { ["route"] = "/api/test", ["privateKey"] = "must-not-log", ["Password"] = "also-private" });
        service.Stop();
        string log = File.ReadAllText(service.Status().RecentDiagnosticFile!);
        Assert.Contains("/api/test", log);
        Assert.DoesNotContain("must-not-log", log);
        Assert.DoesNotContain("also-private", log);
    }

    [Fact]
    public async Task ProcessShutdownClosesActiveSessionAndWritesSummary()
    {
        PerformanceDiagnosticsService service = Create();
        PerformanceSessionInfo active = await service.StartAsync(new("desktop", null, null, null));
        string sessionDirectory = Path.Combine(active.LogDirectory, active.SessionId);
        service.Dispose();
        Assert.Contains("PERFORMANCE_DIAGNOSTICS_SESSION_END", File.ReadAllText(active.RecentDiagnosticFile!));
        Assert.True(File.Exists(Path.Combine(sessionDirectory, "performance-summary.json")));
        Assert.True(File.Exists(Path.Combine(sessionDirectory, "performance-summary.txt")));
    }

    private PerformanceDiagnosticsService Create()
    {
        Directory.CreateDirectory(root);
        return new(root, Path.Combine(root, "missing.db"));
    }

    public void Dispose()
    {
        PerformanceDiagnosticsRuntime.Service = null;
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }
}
