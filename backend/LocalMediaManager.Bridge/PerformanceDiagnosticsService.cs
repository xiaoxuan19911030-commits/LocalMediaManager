using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Encodings.Web;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record PerformanceSessionInfo(
    string SessionId,
    bool Enabled,
    string? StartedAt,
    long LogBytes,
    string LogDirectory,
    string? RecentDiagnosticFile,
    string? SummaryJson,
    string? SummaryText,
    long OperationCount,
    long SlowOperationCount,
    long ErrorCount);

public sealed record PerformanceSessionStartCommand(
    string? ClientKind,
    string? ClientVersion,
    string? Browser,
    int? MediaRootCount);

public sealed record PerformanceEventCommand(
    string? OperationId,
    string? ParentOperationId,
    string Category,
    string Action,
    string Stage,
    double DurationMs,
    string Result,
    long? ItemCount,
    IReadOnlyDictionary<string, JsonElement>? Extra);

public sealed record PerformanceExportResult(string Path, string FileName, long Bytes);

public sealed class PerformanceDiagnosticsService : IDisposable
{
    private const long MaximumFileBytes = 10L * 1024 * 1024;
    private const long MaximumTotalBytes = 100L * 1024 * 1024;
    private const int MaximumSessions = 3;
    private const int MaximumEventsInMemory = 50_000;
    private static readonly Regex SensitiveKey = new("authorization|cookie|token|password|secret|api.?key|private.?key", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex MediaPath = new(@"(?i)(?:[a-z]:\\|/media-roots/|/vol\d+/)\S+", RegexOptions.Compiled);
    private readonly object gate = new();
    private readonly string databasePath;
    private readonly string root;
    private readonly List<PerformanceLogEntry> events = [];
    private readonly Dictionary<string, DateTimeOffset> recentImageReads = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> operations = new(StringComparer.Ordinal);
    private Timer? sampler;
    private StreamWriter? writer;
    private volatile bool enabled;
    private string? sessionId;
    private string? sessionDirectory;
    private DateTimeOffset startedAt;
    private int fileIndex;
    private long operationCount;
    private long slowOperationCount;
    private long errorCount;
    private long retainedEventCount;
    private long droppedEventCount;
    private TimeSpan lastCpu;
    private DateTimeOffset lastSampleAt;

    public PerformanceDiagnosticsService(string dataRoot, string databasePath)
    {
        this.databasePath = databasePath;
        root = Path.Combine(dataRoot, "logs", "performance");
        Directory.CreateDirectory(root);
        EnforceRetention();
    }

    public bool Enabled => enabled;

    public async Task<PerformanceSessionInfo> StartAsync(PerformanceSessionStartCommand command, CancellationToken token = default)
    {
        lock (gate)
        {
            if (writer is not null) return StatusUnsafe();
            sessionId = $"perf-{DateTimeOffset.UtcNow:yyyyMMddTHHmmssZ}-{Guid.NewGuid():N}";
            sessionDirectory = Path.Combine(root, sessionId);
            Directory.CreateDirectory(sessionDirectory);
            startedAt = DateTimeOffset.UtcNow;
            fileIndex = 0;
            operationCount = slowOperationCount = errorCount = 0;
            retainedEventCount = droppedEventCount = 0;
            events.Clear();
            recentImageReads.Clear();
            operations.Clear();
            OpenNextFile();
            enabled = true;
            lastCpu = Process.GetCurrentProcess().TotalProcessorTime;
            lastSampleAt = startedAt;
        }

        // Enable the runtime SQLite correlation before collecting any startup
        // metadata.  The runtime-info snapshot must describe the actual
        // diagnostic state, and startup database reads must be observable too.
        SqliteLockDiagnostics.BeginRuntimeSession(sessionId!);

        var runtime = await ReadRuntimeInfoAsync(command, token);
        lock (gate)
        {
            if (sessionDirectory is not null)
            {
                File.WriteAllText(Path.Combine(sessionDirectory, "runtime-info.json"), JsonSerializer.Serialize(runtime, JsonOptions), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(sessionDirectory, "version-info.json"), JsonSerializer.Serialize(new {
                    softwareVersion = ProductVersion.Current,
                    buildRevision = runtime["buildRevision"],
                    clientKind = command.ClientKind,
                    clientVersion = command.ClientVersion,
                }, JsonOptions), new UTF8Encoding(false));
            }
        }
        Record("Session", "PerformanceDiagnostics", "PERFORMANCE_DIAGNOSTICS_SESSION_START", 0, "Success", null, runtime);
        sampler = new Timer(_ => SampleResources(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        EnforceRetention();
        return Status();
    }

    public PerformanceSessionInfo Status()
    {
        lock (gate) return StatusUnsafe();
    }

    public PerformanceSessionInfo Stop()
    {
        lock (gate)
        {
            if (writer is null) return StatusUnsafe();
            RecordUnsafe(new("Session", "PerformanceDiagnostics", "PERFORMANCE_DIAGNOSTICS_SESSION_END", 0, "Success", null,
                new Dictionary<string, object?> {
                    ["durationMs"] = (DateTimeOffset.UtcNow - startedAt).TotalMilliseconds,
                    ["operationCount"] = operationCount,
                    ["slowOperationCount"] = slowOperationCount,
                    ["errorCount"] = errorCount,
                }));
            sampler?.Dispose();
            sampler = null;
            WriteSummaryUnsafe();
            writer.Dispose();
            writer = null;
            enabled = false;
            if (sessionId is string endedSession)
                SqliteLockDiagnostics.EndRuntimeSession(endedSession);
            return StatusUnsafe();
        }
    }

    public PerformanceSessionInfo GenerateSummary()
    {
        lock (gate)
        {
            if (writer is null) throw new InvalidOperationException("性能诊断模式尚未开启。");
            WriteSummaryUnsafe();
            return StatusUnsafe();
        }
    }

    public IDisposable PushOperation(string operationId, string? parentOperationId = null)
    {
        string? previousOperation = PerformanceDiagnosticsRuntime.OperationId.Value;
        string? previousParent = PerformanceDiagnosticsRuntime.ParentOperationId.Value;
        PerformanceDiagnosticsRuntime.OperationId.Value = operationId;
        PerformanceDiagnosticsRuntime.ParentOperationId.Value = parentOperationId;
        return new CallbackScope(() => {
            PerformanceDiagnosticsRuntime.OperationId.Value = previousOperation;
            PerformanceDiagnosticsRuntime.ParentOperationId.Value = previousParent;
        });
    }

    public void Record(PerformanceEventCommand command)
    {
        if (!enabled) return;
        Record(command.Category, command.Action, command.Stage, command.DurationMs, command.Result, command.ItemCount,
            SanitizeExtra(command.Extra), command.OperationId, command.ParentOperationId);
    }

    public void Record(string category, string action, string stage, double durationMs, string result,
        long? itemCount = null, IReadOnlyDictionary<string, object?>? extra = null,
        string? operationId = null, string? parentOperationId = null)
    {
        if (!enabled) return;
        lock (gate)
        {
            if (writer is null) return;
            RecordUnsafe(new(category, action, stage, durationMs, result, itemCount, SanitizeExtra(extra),
                operationId ?? PerformanceDiagnosticsRuntime.OperationId.Value,
                parentOperationId ?? PerformanceDiagnosticsRuntime.ParentOperationId.Value));
        }
    }

    public IDisposable BeginSpan(string category, string action, string stage, long? itemCount = null,
        IReadOnlyDictionary<string, object?>? extra = null)
    {
        if (!Enabled) return CallbackScope.Empty;
        long started = Stopwatch.GetTimestamp();
        return new CallbackScope(() => Record(category, action, stage,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds, "Success", itemCount, extra));
    }

    public PerformanceExportResult CreateExport(bool hideMediaFileNames)
    {
        lock (gate)
        {
            if (string.IsNullOrWhiteSpace(sessionDirectory) || !Directory.Exists(sessionDirectory))
                throw new InvalidOperationException("当前没有可导出的性能诊断 Session。");
            writer?.Flush();
            string fileName = $"performance-diagnostics-{sessionId}.zip";
            string output = Path.Combine(sessionDirectory, fileName);
            if (File.Exists(output)) File.Delete(output);
            using ZipArchive archive = ZipFile.Open(output, ZipArchiveMode.Create);
            foreach (string source in Directory.EnumerateFiles(sessionDirectory)
                .Where(path => !path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
            {
                if (!hideMediaFileNames)
                {
                    archive.CreateEntryFromFile(source, Path.GetFileName(source), CompressionLevel.Fastest);
                    continue;
                }
                ZipArchiveEntry entry = archive.CreateEntry(Path.GetFileName(source), CompressionLevel.Fastest);
                using Stream target = entry.Open();
                using var targetWriter = new StreamWriter(target, new UTF8Encoding(false), leaveOpen: false);
                using var sourceStream = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sourceReader = new StreamReader(sourceStream, Encoding.UTF8);
                while (sourceReader.ReadLine() is string line) targetWriter.WriteLine(MediaPath.Replace(line, "<media-path-hidden>"));
            }
            return new(output, fileName, new FileInfo(output).Length);
        }
    }

    public int ClearOldSessions()
    {
        lock (gate)
        {
            int deleted = 0;
            foreach (DirectoryInfo directory in SessionDirectories().Where(item => !PathEquals(item.FullName, sessionDirectory)))
            {
                directory.Delete(true);
                deleted++;
            }
            return deleted;
        }
    }

    private async Task<Dictionary<string, object?>> ReadRuntimeInfoAsync(PerformanceSessionStartCommand command, CancellationToken token)
    {
        long libraries = 0, movies = 0;
        if (File.Exists(databasePath))
        {
            await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly }.ToString());
            await connection.OpenAsync(token);
            libraries = await CountAsync(connection, "Libraries", token);
            movies = await CountAsync(connection, "Movies", token);
        }
        return new Dictionary<string, object?> {
            ["softwareVersion"] = ProductVersion.Current,
            ["buildRevision"] = Environment.GetEnvironmentVariable("LMM_SOURCE_REVISION") ?? "unknown",
            ["operatingSystem"] = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            ["clientKind"] = command.ClientKind ?? "unknown",
            ["clientVersion"] = command.ClientVersion,
            ["browser"] = command.Browser,
            ["processorCount"] = Environment.ProcessorCount,
            ["systemMemoryBytes"] = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
            ["databaseType"] = "SQLite",
            ["sqliteLockDiagnosticsEnabled"] = SqliteLockDiagnostics.Enabled,
            ["sqliteLockDiagnosticsEnvironmentEnabled"] = SqliteLockDiagnostics.EnvironmentEnabled,
            ["sqliteLockDiagnosticsRuntimeSessionEnabled"] = SqliteLockDiagnostics.RuntimeEnabled,
            ["libraryCount"] = libraries,
            ["movieCount"] = movies,
            ["mediaRootCount"] = command.MediaRootCount,
        };
    }

    private static async Task<long> CountAsync(SqliteConnection connection, string table, CancellationToken token)
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {table}";
        try { return Convert.ToInt64(await command.ExecuteScalarAsync(token)); }
        catch (SqliteException) { return 0; }
    }

    private void SampleResources()
    {
        try
        {
            using Process process = Process.GetCurrentProcess();
            DateTimeOffset now = DateTimeOffset.UtcNow;
            TimeSpan cpu = process.TotalProcessorTime;
            double elapsedMs = Math.Max(1, (now - lastSampleAt).TotalMilliseconds);
            double cpuPercent = (cpu - lastCpu).TotalMilliseconds / elapsedMs / Math.Max(1, Environment.ProcessorCount) * 100;
            lastCpu = cpu;
            lastSampleAt = now;
            var extra = new Dictionary<string, object?> {
                ["processCpuPercent"] = Math.Round(cpuPercent, 2),
                ["workingSetBytes"] = process.WorkingSet64,
                ["managedHeapBytes"] = GC.GetTotalMemory(false),
                ["threadCount"] = process.Threads.Count,
                ["gen0Collections"] = GC.CollectionCount(0),
                ["gen1Collections"] = GC.CollectionCount(1),
                ["gen2Collections"] = GC.CollectionCount(2),
            };
            Record("Resource", "Server", "RESOURCE_SAMPLE", 0, "Success", null, extra);
            foreach (Dictionary<string, object?> task in ReadActiveTaskSnapshot())
                Record("BackgroundTask", Convert.ToString(task["taskType"]) ?? "Unknown", "BACKGROUND_TASK_SNAPSHOT", 0, "Success",
                    Convert.ToInt64(task["count"]), task);
        }
        catch { /* diagnostics cannot affect product behavior */ }
    }

    private void RecordUnsafe(PerformanceLogEntry entry)
    {
        if (writer is null) return;
        if (writer.BaseStream.Length >= MaximumFileBytes) OpenNextFile();
        entry = entry with { Timestamp = entry.Timestamp ?? DateTimeOffset.UtcNow };
        var envelope = new Dictionary<string, object?> {
            ["timestamp"] = entry.Timestamp,
            ["sessionId"] = sessionId,
            ["operationId"] = entry.OperationId,
            ["parentOperationId"] = entry.ParentOperationId,
            ["category"] = entry.Category,
            ["action"] = entry.Action,
            ["stage"] = entry.Stage,
            ["durationMs"] = Math.Round(Math.Max(0, entry.DurationMs), 3),
            ["result"] = entry.Result,
            ["itemCount"] = entry.ItemCount,
            ["thread"] = Environment.CurrentManagedThreadId,
            ["extra"] = entry.Extra,
        };
        writer.WriteLine(JsonSerializer.Serialize(envelope, LogJsonOptions));
        writer.Flush();
        if (events.Count < MaximumEventsInMemory) events.Add(entry);
        else droppedEventCount++;
        retainedEventCount = events.Count;
        if (!string.IsNullOrWhiteSpace(entry.OperationId) && (entry.Stage == "USER_ACTION" || entry.Category == "Api"))
        {
            operations.Add(entry.OperationId);
            operationCount = operations.Count;
        }
        if (entry.Result.Contains("Error", StringComparison.OrdinalIgnoreCase)
            || entry.Result.Contains("Fail", StringComparison.OrdinalIgnoreCase)) errorCount++;
        if (entry.Stage != "SLOW_OPERATION" && entry.DurationMs >= SlowThreshold(entry.Category, entry.Stage))
        {
            slowOperationCount++;
            if (entry.Stage != "SLOW_OPERATION")
                RecordUnsafe(entry with { Stage = "SLOW_OPERATION", Extra = Merge(entry.Extra, "thresholdMs", SlowThreshold(entry.Category, entry.Stage)) });
        }
        if (entry.Category == "Image" && entry.Stage == "IMAGE_FILE_OPEN")
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            string pathKey = entry.Extra?.TryGetValue("pathKey", out object? keyValue) == true
                ? Convert.ToString(keyValue) ?? string.Empty
                : entry.Extra?.TryGetValue("path", out object? pathValue) == true ? Convert.ToString(pathValue) ?? string.Empty : string.Empty;
            if (pathKey.Length > 0 && recentImageReads.TryGetValue(pathKey, out DateTimeOffset previous) && now - previous <= TimeSpan.FromMinutes(1))
                RecordUnsafe(entry with { Stage = "DUPLICATE_IMAGE_READ", DurationMs = 0, Extra = Merge(entry.Extra, "previousReadAt", previous) });
            if (pathKey.Length > 0) recentImageReads[pathKey] = now;
        }
    }

    private void WriteSummaryUnsafe()
    {
        if (sessionDirectory is null) return;
        var groups = events.GroupBy(item => $"{item.Category}.{item.Action}.{item.Stage}")
            .Select(group => new {
                name = group.Key,
                count = group.Count(),
                totalMs = Math.Round(group.Sum(item => item.DurationMs), 2),
                averageMs = Math.Round(group.Average(item => item.DurationMs), 2),
                p50Ms = Percentile(group.Select(item => item.DurationMs), .50),
                p95Ms = Percentile(group.Select(item => item.DurationMs), .95),
                maxMs = Math.Round(group.Max(item => item.DurationMs), 2),
            }).OrderByDescending(item => item.totalMs).ToArray();
        var findings = BuildFindings(events);
        PerformanceLogEntry[] imageEvents = events.Where(item => item.Category == "Image").ToArray();
        PerformanceLogEntry[] resourceEvents = events.Where(item => item.Stage == "RESOURCE_SAMPLE").ToArray();
        PerformanceLogEntry[] backgroundEvents = events.Where(item => item.Stage == "BACKGROUND_TASK_SNAPSHOT").ToArray();
        var imageTotals = new {
            requests = imageEvents.Count(item => item.Stage is "IMAGE_REQUEST" or "IMAGE_TOTAL"),
            cacheHits = imageEvents.Count(item => item.Stage != "SLOW_OPERATION" && (ImageCacheKind(item.Extra) is "memory" or "browser" or "hit" or "server-hit")),
            serverCacheHits = imageEvents.Count(item => item.Stage == "IMAGE_ACCESS_TOUCH_QUEUE" && ImageCacheKind(item.Extra) == "server-hit"),
            networkReads = imageEvents.Count(item => ImageCacheKind(item.Extra) is "network" or "miss"),
            transferBytes = imageEvents.Sum(item => Number(item.Extra, "transferBytes")),
            duplicateReads = imageEvents.Count(item => item.Stage == "DUPLICATE_IMAGE_READ"),
        };
        var resourcePeaks = new {
            processCpuPercent = resourceEvents.Select(item => Number(item.Extra, "processCpuPercent")).DefaultIfEmpty().Max(),
            workingSetBytes = resourceEvents.Select(item => Number(item.Extra, "workingSetBytes")).DefaultIfEmpty().Max(),
            managedHeapBytes = resourceEvents.Select(item => Number(item.Extra, "managedHeapBytes")).DefaultIfEmpty().Max(),
            threadCount = resourceEvents.Select(item => Number(item.Extra, "threadCount")).DefaultIfEmpty().Max(),
        };
        var operationTopStages = events.Where(item => !string.IsNullOrWhiteSpace(item.OperationId))
            .GroupBy(item => item.OperationId!)
            .Select(group => new {
                operationId = group.Key,
                parentOperationId = group.Select(item => item.ParentOperationId).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)),
                totalMs = Math.Round(group.Sum(item => item.DurationMs), 2),
                topStages = group.OrderByDescending(item => item.DurationMs).Take(10).Select(item => new {
                    item.Category, item.Action, item.Stage, durationMs = Math.Round(item.DurationMs, 2), item.ItemCount,
                }).ToArray(),
            }).OrderByDescending(item => item.totalMs).Take(20).ToArray();
        var scaleAssessment = BuildScaleAssessment(events);
        var summary = new {
            sessionId,
            startedAt,
            endedAt = DateTimeOffset.UtcNow,
            durationMs = Math.Round((DateTimeOffset.UtcNow - startedAt).TotalMilliseconds, 2),
            operationCount,
            slowOperationCount,
            errorCount,
            retainedEventCount,
            droppedEventCount,
            topOperations = groups.Take(20),
            apiTop20 = groups.Where(item => item.name.StartsWith("Api.")).Take(20),
            databaseTop20 = groups.Where(item => item.name.StartsWith("Database.")).Take(20),
            fileIoTop20 = groups.Where(item => item.name.StartsWith("FileSystem.")).Take(20),
            imageTop20 = groups.Where(item => item.name.StartsWith("Image.")).Take(20),
            imageTotals,
            resourcePeaks,
            backgroundTaskTimeline = backgroundEvents.Select(item => new { item.Timestamp, item.Action, item.ItemCount, item.Extra }).ToArray(),
            operationTopStages,
            scan = groups.Where(item => item.name.StartsWith("Scan.")).ToArray(),
            movieWall = groups.Where(item => item.name.StartsWith("MovieWall.")).ToArray(),
            scaleAssessment,
            findings,
        };
        File.WriteAllText(Path.Combine(sessionDirectory, "performance-summary.json"), JsonSerializer.Serialize(summary, JsonOptions), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(sessionDirectory, "performance-coverage.json"), JsonSerializer.Serialize(new {
            memoryEventLimit = MaximumEventsInMemory,
            retainedEventCount,
            droppedEventCount,
            coverageComplete = droppedEventCount == 0,
            note = droppedEventCount == 0 ? "All in-memory summary events retained; raw rotated logs remain authoritative." : "Summary events were truncated; use rotated raw logs for complete session coverage."
        }, JsonOptions), new UTF8Encoding(false));
        var text = new StringBuilder()
            .AppendLine("Local Media Manager Performance Diagnostics")
            .AppendLine($"Session: {sessionId}")
            .AppendLine($"Duration: {summary.durationMs:F0} ms")
            .AppendLine($"Operations: {operationCount}; Slow: {slowOperationCount}; Errors: {errorCount}")
            .AppendLine().AppendLine("Top costs:");
        foreach (var item in groups.Take(20)) text.AppendLine($"- {item.name}: count={item.count}, total={item.totalMs:F2} ms, p50={item.p50Ms:F2}, p95={item.p95Ms:F2}, max={item.maxMs:F2}");
        text.AppendLine().AppendLine("Resource peaks:")
            .AppendLine($"- CPU: {resourcePeaks.processCpuPercent:F2}%; Working set: {resourcePeaks.workingSetBytes:F0} bytes; Threads: {resourcePeaks.threadCount:F0}")
            .AppendLine().AppendLine("Image totals:")
            .AppendLine($"- Requests: {imageTotals.requests}; Cache hits: {imageTotals.cacheHits}; Network reads: {imageTotals.networkReads}; Transfer: {imageTotals.transferBytes:F0} bytes; Duplicate reads: {imageTotals.duplicateReads}")
            .AppendLine().AppendLine("Scale assessment (projection, not measured benchmark):");
        foreach (ScaleAssessment item in scaleAssessment) text.AppendLine($"- {item.MovieCount:N0} movies: {item.Assessment}");
        text.AppendLine().AppendLine("Diagnostic findings:");
        foreach (string finding in findings) text.AppendLine($"- {finding}");
        File.WriteAllText(Path.Combine(sessionDirectory, "performance-summary.txt"), text.ToString(), new UTF8Encoding(false));
    }

    private static string[] BuildFindings(IReadOnlyList<PerformanceLogEntry> source)
    {
        var findings = new List<string>();
        int dbQueries = source.Count(item => item.Category == "Database");
        if (dbQueries > 100) findings.Add("Possible N+1 Query: this session recorded more than 100 database spans.");
        bool oversized = source.Any(item => item.Category == "Image" && Number(item.Extra, "sourceBytes") > 1_000_000 && Number(item.Extra, "displayWidth") <= 300);
        if (oversized) findings.Add("Large Original Image Delivery: source images are substantially larger than their card display size.");
        bool noVirtualization = source.Any(item => item.Category == "MovieWall" && Number(item.Extra, "totalMovies") >= 5000 && Number(item.Extra, "domCards") >= 5000);
        if (noVirtualization) findings.Add("Possible Missing Virtualization: the DOM card count grows with the full library.");
        int duplicateReads = source.Count(item => item.Stage == "DUPLICATE_IMAGE_READ");
        if (duplicateReads > 5) findings.Add("Low Image Cache Hit: the same image source was read repeatedly within one minute.");
        int commits = source.Count(item => item.Category == "Database" && item.Stage.Contains("SAVE", StringComparison.OrdinalIgnoreCase));
        if (commits > 100) findings.Add("High DB Commit Frequency: more than 100 save/commit spans were recorded.");
        return findings.ToArray();
    }

    private IReadOnlyList<Dictionary<string, object?>> ReadActiveTaskSnapshot()
    {
        var result = new List<Dictionary<string, object?>>();
        if (!File.Exists(databasePath)) return result;
        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Private }.ToString());
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = """
                SELECT TaskType,Status,COALESCE(Stage,''),COUNT(*)
                  FROM Tasks
                 WHERE Status NOT IN ('Completed','Failed','Cancelled','NoResult')
                 GROUP BY TaskType,Status,Stage
                 ORDER BY TaskType,Status,Stage
                 LIMIT 50
                """;
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read()) result.Add(new Dictionary<string, object?> {
                ["taskType"] = reader.GetString(0), ["status"] = reader.GetString(1), ["stage"] = reader.GetString(2), ["count"] = reader.GetInt64(3),
            });
        }
        catch (SqliteException) { }
        return result;
    }

    private static ScaleAssessment[] BuildScaleAssessment(IReadOnlyList<PerformanceLogEntry> source)
    {
        PerformanceLogEntry? latest = source.LastOrDefault(item => item.Category == "MovieWall" && Number(item.Extra, "pageSize") > 0);
        double pageSize = latest is null ? 0 : Number(latest.Extra, "pageSize");
        bool paged = latest is not null && Text(latest.Extra, "pagination").Equals("offset", StringComparison.OrdinalIgnoreCase);
        bool virtualized = latest is not null && Boolean(latest.Extra, "virtualization");
        return new[] { 500, 2_500, 5_000, 10_000, 20_000 }.Select(count => new ScaleAssessment(
            count,
            "ProjectionNotMeasured",
            latest is null
                ? "Insufficient movie-wall observations; run an open/scroll scenario before interpreting this scale."
                : paged
                    ? $"Offset pagination observed with page size {pageSize:0}; API/DOM growth is page-bounded, while deep-page database cost may grow with offset. Virtualization observed: {virtualized}."
                    : $"No pagination evidence was observed; API and DOM work may grow with the library size. Virtualization observed: {virtualized}."
        )).ToArray();
    }

    private void OpenNextFile()
    {
        writer?.Dispose();
        if (sessionDirectory is null) return;
        string path = Path.Combine(sessionDirectory, $"performance-{++fileIndex:0000}.log");
        writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(false)) { AutoFlush = true };
        EnforceRetention();
    }

    private PerformanceSessionInfo StatusUnsafe()
    {
        string? directory = sessionDirectory ?? SessionDirectories().FirstOrDefault()?.FullName;
        long bytes = directory is null ? 0 : Directory.EnumerateFiles(directory).Sum(path => new FileInfo(path).Length);
        return new(sessionId ?? string.Empty, writer is not null, startedAt == default ? null : startedAt.ToString("O"), bytes, root,
            directory is null ? null : Directory.EnumerateFiles(directory, "performance-*.log").OrderByDescending(path => path).FirstOrDefault(),
            directory is null ? null : Existing(Path.Combine(directory, "performance-summary.json")),
            directory is null ? null : Existing(Path.Combine(directory, "performance-summary.txt")),
            operationCount, slowOperationCount, errorCount);
    }

    private void EnforceRetention()
    {
        DirectoryInfo[] directories = SessionDirectories().ToArray();
        foreach (DirectoryInfo directory in directories.Skip(MaximumSessions))
            directory.Delete(true);
        directories = SessionDirectories().ToArray();
        long total = directories.Sum(DirectoryBytes);
        foreach (DirectoryInfo directory in directories.Reverse().Where(item => !PathEquals(item.FullName, sessionDirectory)))
        {
            if (total <= MaximumTotalBytes) break;
            long bytes = DirectoryBytes(directory);
            directory.Delete(true);
            total -= bytes;
        }
        if (total > MaximumTotalBytes && sessionDirectory is not null && Directory.Exists(sessionDirectory))
        {
            string? current = writer is null ? null : ((FileStream)writer.BaseStream).Name;
            foreach (FileInfo file in new DirectoryInfo(sessionDirectory).EnumerateFiles("performance-*.log").OrderBy(item => item.LastWriteTimeUtc))
            {
                if (total <= MaximumTotalBytes || PathEquals(file.FullName, current)) continue;
                total -= file.Length;
                file.Delete();
            }
        }
    }

    private IEnumerable<DirectoryInfo> SessionDirectories() => new DirectoryInfo(root).EnumerateDirectories("perf-*").OrderByDescending(item => item.LastWriteTimeUtc);
    private static string? Existing(string path) => File.Exists(path) ? path : null;
    private static bool PathEquals(string left, string? right) => right is not null && string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    private static double SlowThreshold(string category, string stage) => category == "Api" ? 300 : stage.Contains("TOTAL", StringComparison.OrdinalIgnoreCase) ? 1000 : 100;
    private static double Percentile(IEnumerable<double> values, double percentile) { double[] data = values.Order().ToArray(); if (data.Length == 0) return 0; return Math.Round(data[(int)Math.Ceiling(percentile * data.Length) - 1], 2); }
    private static double Number(IReadOnlyDictionary<string, object?>? values, string key) => values?.TryGetValue(key, out object? value) == true && double.TryParse(value?.ToString(), out double number) ? number : 0;
    private static string Text(IReadOnlyDictionary<string, object?>? values, string key) => values?.TryGetValue(key, out object? value) == true ? Convert.ToString(value) ?? string.Empty : string.Empty;
    private static string ImageCacheKind(IReadOnlyDictionary<string, object?>? values) => (Text(values, "cacheStatus").Length > 0 ? Text(values, "cacheStatus") : Text(values, "cache")).ToLowerInvariant();
    private static bool Boolean(IReadOnlyDictionary<string, object?>? values, string key) => values?.TryGetValue(key, out object? value) == true && bool.TryParse(value?.ToString(), out bool result) && result;
    private static long DirectoryBytes(DirectoryInfo directory) => directory.Exists ? directory.EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length) : 0;
    private static IReadOnlyDictionary<string, object?> Merge(IReadOnlyDictionary<string, object?>? source, string key, object value) { var result = source is null ? new Dictionary<string, object?>() : new Dictionary<string, object?>(source); result[key] = value; return result; }
    private static IReadOnlyDictionary<string, object?>? SanitizeExtra(IReadOnlyDictionary<string, JsonElement>? extra) => extra?.Where(item => !SensitiveKey.IsMatch(item.Key)).ToDictionary(item => item.Key, item => Sanitize(item.Value));
    private static IReadOnlyDictionary<string, object?>? SanitizeExtra(IReadOnlyDictionary<string, object?>? extra) => extra?.Where(item => !SensitiveKey.IsMatch(item.Key)).ToDictionary(item => item.Key, item => item.Value);
    private static object? Sanitize(JsonElement value) => value.ValueKind switch { JsonValueKind.String => value.GetString(), JsonValueKind.Number => value.TryGetInt64(out long integer) ? integer : value.GetDouble(), JsonValueKind.True => true, JsonValueKind.False => false, JsonValueKind.Null => null, _ => "<structured-value>" };
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonSerializerOptions LogJsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = false, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public void Dispose()
    {
        if (Enabled) Stop();
        lock (gate) { enabled = false; sampler?.Dispose(); writer?.Dispose(); sampler = null; writer = null; }
    }

    private sealed record PerformanceLogEntry(string Category, string Action, string Stage, double DurationMs, string Result,
        long? ItemCount, IReadOnlyDictionary<string, object?>? Extra, string? OperationId = null, string? ParentOperationId = null, DateTimeOffset? Timestamp = null);
    private sealed record ScaleAssessment(int MovieCount, string Kind, string Assessment);

    private sealed class CallbackScope(Action callback) : IDisposable
    {
        public static readonly CallbackScope Empty = new(() => { });
        private Action? callback = callback;
        public void Dispose() => Interlocked.Exchange(ref callback, null)?.Invoke();
    }
}

public static class PerformanceDiagnosticsRuntime
{
    public static readonly AsyncLocal<string?> OperationId = new();
    public static readonly AsyncLocal<string?> ParentOperationId = new();
    public static PerformanceDiagnosticsService? Service { get; set; }
    public static IDisposable BeginSpan(string category, string action, string stage, long? itemCount = null,
        IReadOnlyDictionary<string, object?>? extra = null) => Service?.BeginSpan(category, action, stage, itemCount, extra) ?? EmptyScope.Instance;
    public static PerformanceStageAggregation BeginAggregation(string category, string action) => new(Service, category, action);
    private sealed class EmptyScope : IDisposable { public static readonly EmptyScope Instance = new(); public void Dispose() { } }
}

public sealed class PerformanceStageAggregation : IDisposable
{
    private readonly PerformanceDiagnosticsService? service;
    private readonly string category;
    private readonly string action;
    private readonly Dictionary<string, List<double>> stages = new(StringComparer.Ordinal);

    internal PerformanceStageAggregation(PerformanceDiagnosticsService? service, string category, string action)
    {
        this.service = service?.Enabled == true ? service : null;
        this.category = category;
        this.action = action;
    }

    public IDisposable Measure(string stage) => service is null ? Empty.Instance : new Measurement(this, stage);

    public void Dispose()
    {
        if (service is null) return;
        foreach ((string stage, List<double> samples) in stages)
        {
            double[] ordered = samples.Order().ToArray();
            service.Record(category, action, stage, ordered.Sum(), "Success", ordered.Length, new Dictionary<string, object?> {
                ["averageMs"] = ordered.Average(),
                ["p95Ms"] = ordered[(int)Math.Ceiling(ordered.Length * .95) - 1],
                ["maxMs"] = ordered[^1],
            });
        }
    }

    private void Add(string stage, double duration)
    {
        if (!stages.TryGetValue(stage, out List<double>? samples)) stages[stage] = samples = [];
        samples.Add(duration);
    }

    private sealed class Measurement(PerformanceStageAggregation owner, string stage) : IDisposable
    {
        private readonly long started = Stopwatch.GetTimestamp();
        private int disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0) owner.Add(stage, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }

    private sealed class Empty : IDisposable { public static readonly Empty Instance = new(); public void Dispose() { } }
}
