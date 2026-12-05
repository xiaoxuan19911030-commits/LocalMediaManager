using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LocalMediaManager.Bridge;

public sealed class DashboardSnapshotService : IAsyncDisposable
{
    private static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan CacheFilesFreshFor = TimeSpan.FromMinutes(10);
    private readonly object gate = new();
    private readonly string databasePath;
    private readonly string bridgeUrl;
    private readonly string snapshotPath;
    private readonly MetadataHealthAnalysisService healthService;
    private DashboardDto? snapshot;
    private string? revision;
    private DateTimeOffset completedAt;
    private Task? refreshTask;
    private Task? cacheFileCheckTask;
    private DateTimeOffset cacheFileCheckStartedAt;
    private int refreshCount;
    private long generation;
    private long metadataVersion;
    private readonly SemaphoreSlim saveLock = new(1, 1);
    private readonly List<Task> pendingSaves = [];

    public DashboardSnapshotService(string databasePath, string bridgeUrl, MetadataHealthAnalysisService healthService, string dataRoot)
    {
        this.databasePath = databasePath;
        this.bridgeUrl = bridgeUrl;
        this.healthService = healthService;
        snapshotPath = Path.Combine(dataRoot, "cache", "dashboard-response-snapshot.json");
        metadataVersion = LibraryCacheVersion.MetadataVersionFor(databasePath);
        LoadOnce();
    }

    public DashboardDto? GetSnapshotAndRefresh(bool force)
    {
        lock (gate) {
            DashboardDto? current = snapshot;
            bool metadataChanged = LibraryCacheVersion.MetadataVersionFor(databasePath) != metadataVersion;
            bool fresh = !force && !metadataChanged && current is not null && DateTimeOffset.UtcNow - completedAt < FreshFor;
            if (!fresh && refreshTask is null) refreshTask = Task.Run(() => RefreshAsync(force || metadataChanged));
            return current;
        }
    }

    internal Task? RefreshTaskForTests { get { lock (gate) return refreshTask; } }
    internal Task? CacheFileCheckTaskForTests { get { lock (gate) return cacheFileCheckTask; } }
    internal int RefreshCountForTests => Volatile.Read(ref refreshCount);

    public void Invalidate()
    {
        lock (gate) {
            completedAt = DateTimeOffset.MinValue;
            revision = null;
        }
    }

    public void RemoveRecommendationAndInvalidate(long movieId)
    {
        lock (gate) {
            if (snapshot is not null) {
                snapshot = snapshot with {
                    Recommendations = snapshot.Recommendations.Where(r => r.Item.DataId != movieId).ToArray()
                };
            }
            completedAt = DateTimeOffset.MinValue;
            revision = null;
        }
    }

    public async Task<DashboardDto?> GetSnapshotAsync(bool force, CancellationToken token = default)
    {
        for (int attempt = 0; attempt < 2; attempt++) {
            Task? pending;
            bool shouldWait;
            lock (gate) {
                string currentRevision = DatabaseRevision(databasePath);
                bool metadataChanged = LibraryCacheVersion.MetadataVersionFor(databasePath) != metadataVersion;
                bool databaseChanged = snapshot is not null && revision is not null &&
                    !string.Equals(revision, currentRevision, StringComparison.Ordinal) &&
                    (metadataChanged || !LibraryCacheVersion.IsUserStateOnlyDashboardRevision(databasePath, currentRevision));
                DashboardDto? current = GetSnapshotAndRefresh(force || metadataChanged || databaseChanged);
                // A stale snapshot is still a valid first paint unless metadata changed or
                // the caller explicitly requested a refresh; wait for the rebuild in those cases.
                if (!force && !metadataChanged && current is not null) return current;
                pending = refreshTask;
                shouldWait = pending is not null;
            }
            if (!shouldWait || pending is null) break;
            await pending.WaitAsync(token);
            bool stillStale;
            lock (gate) stillStale = LibraryCacheVersion.MetadataVersionFor(databasePath) != metadataVersion;
            if (!stillStale) break;
        }
        lock (gate) return snapshot;
    }

    public async Task<DashboardDto?> GetUserStateSnapshotAsync(CancellationToken token = default)
    {
        DashboardDto? current;
        lock (gate) current = snapshot;
        if (current is null) return await GetSnapshotAsync(true, token);
        DashboardDto updated = await ProductReader.RefreshDashboardUserStateAsync(databasePath, current, token);
        lock (gate) {
            // Preserve any concurrent full refresh's unrelated statistics.
            snapshot = (snapshot ?? updated) with { FavoriteCount = updated.FavoriteCount, PlayedCount = updated.PlayedCount };
            return snapshot;
        }
    }

    private async Task RefreshAsync(bool force)
    {
        Interlocked.Increment(ref refreshCount);
        long started = Stopwatch.GetTimestamp();
        string stage = "DASHBOARD_HEALTH_SNAPSHOT";
        try {
            string currentRevision = DatabaseRevision(databasePath);
            long currentMetadataVersion = LibraryCacheVersion.MetadataVersionFor(databasePath);
            lock (gate) {
                if (!force && snapshot is not null && revision == currentRevision && DateTimeOffset.UtcNow - completedAt < FreshFor)
                    return;
            }
            if (force) healthService.Invalidate();
            MetadataHealthSummary? health = force
                ? await healthService.GetAsync(CancellationToken.None)
                : healthService.TryGetSnapshot();
            if (health is null) {
                healthService.Start();
                // Do not leave a cold start permanently in HTTP 202. Build a
                // lightweight dashboard from current SQL counts while health
                // analysis continues in the background.
                DashboardDto? cached;
                lock (gate) cached = snapshot;
                if (cached is not null) {
                    DashboardDto updated = await ProductReader.RefreshDashboardCountsAsync(databasePath, cached);
                    lock (gate) {
                        snapshot = updated;
                        revision = currentRevision;
                        metadataVersion = currentMetadataVersion;
                        completedAt = DateTimeOffset.UtcNow;
                    }
                    return;
                }
            }
            stage = "DASHBOARD_QUERY_TOTAL";
            DashboardDto value;
            using (PerformanceDiagnosticsRuntime.BeginSpan("Dashboard", "SnapshotRefresh", stage))
                value = await ProductReader.ReadDashboardAsync(databasePath, bridgeUrl, health,
                    CancellationToken.None, deferCacheFileCheck: true);
            long nextGeneration;
            lock (gate) {
                // This file inventory is checked separately. An absent prior value
                // means "not measured yet", rather than a false zero at cold start.
                value = value with { Maintenance = value.Maintenance with {
                    CacheProblems = snapshot?.Maintenance.CacheProblems
                } };
                snapshot = value;
                revision = currentRevision;
                metadataVersion = currentMetadataVersion;
                completedAt = DateTimeOffset.UtcNow;
                nextGeneration = ++generation;
            }
            QueueSave(value, currentRevision, nextGeneration);
            StartCacheFileCheck();
        } catch (Exception error) {
            SqliteLockDiagnostics.ObserveException(error, "dashboard snapshot refresh", worker: "DashboardSnapshotService");
            PerformanceDiagnosticsRuntime.Service?.Record("Dashboard", "SnapshotRefresh", "DASHBOARD_ERROR",
                Stopwatch.GetElapsedTime(started).TotalMilliseconds, "Error", null,
                new Dictionary<string, object?> { ["stage"] = stage, ["exceptionType"] = error.GetType().FullName, ["message"] = error.Message });
        } finally {
            lock (gate) refreshTask = null;
        }
    }

    private void StartCacheFileCheck()
    {
        lock (gate) {
            if (cacheFileCheckTask is not null || DateTimeOffset.UtcNow - cacheFileCheckStartedAt < CacheFilesFreshFor)
                return;
            cacheFileCheckStartedAt = DateTimeOffset.UtcNow;
            cacheFileCheckTask = Task.Run(CheckCacheFilesAsync);
        }
    }

    private async Task CheckCacheFilesAsync()
    {
        long started = Stopwatch.GetTimestamp();
        string? analyzedRevision;
        lock (gate) analyzedRevision = revision;
        try {
            // One low-priority inventory per freshness window. The read connection
            // closes before physical file checks, and no request awaits this task.
            await SqlitePriority.WaitForBackgroundTurnAsync(CancellationToken.None);
            long count;
            using (PerformanceDiagnosticsRuntime.BeginSpan("Dashboard", "CacheValidation", "DASHBOARD_CACHE_FILE_CHECKS"))
                count = await ProductReader.CountInvalidDashboardCacheRowsAsync(databasePath);
            DashboardDto? updated;
            string? currentRevision;
            long nextGeneration;
            lock (gate) {
                // A newer dashboard build may describe a different database
                // revision. Do not publish an older inventory over that build.
                if (snapshot is null || revision != analyzedRevision) return;
                updated = snapshot with { Maintenance = snapshot.Maintenance with { CacheProblems = count } };
                snapshot = updated;
                currentRevision = revision;
                nextGeneration = ++generation;
            }
            if (currentRevision is not null)
                QueueSave(updated, currentRevision, nextGeneration);
        } catch (Exception error) {
            PerformanceDiagnosticsRuntime.Service?.Record("Dashboard", "CacheValidation", "DASHBOARD_ERROR",
                Stopwatch.GetElapsedTime(started).TotalMilliseconds, "Error", null,
                new Dictionary<string, object?> { ["stage"] = "DASHBOARD_CACHE_FILE_CHECKS", ["exceptionType"] = error.GetType().FullName, ["message"] = error.Message });
        } finally {
            lock (gate) cacheFileCheckTask = null;
        }
    }

    private void QueueSave(DashboardDto value, string revisionValue, long generationValue)
    {
        Task task = Task.Run(() => SaveAsync(value, revisionValue, generationValue));
        lock (gate) { pendingSaves.Add(task); }
        _ = task.ContinueWith(completed => { lock (gate) pendingSaves.Remove(completed); }, CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    internal async Task DrainAsync()
    {
        Task[] tasks;
        lock (gate) tasks = pendingSaves.ToArray();
        if (tasks.Length > 0) await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        Task? refresh;
        Task? cacheCheck;
        lock (gate) { refresh = refreshTask; cacheCheck = cacheFileCheckTask; }
        if (refresh is not null) { try { await refresh.ConfigureAwait(false); } catch { } }
        if (cacheCheck is not null) { try { await cacheCheck.ConfigureAwait(false); } catch { } }
        await DrainAsync().ConfigureAwait(false);
        saveLock.Dispose();
    }

    private void LoadOnce()
    {
        Stopwatch timer = Stopwatch.StartNew();
        try {
            if (!File.Exists(snapshotPath)) return;
            Persisted? saved = JsonSerializer.Deserialize<Persisted>(File.ReadAllText(snapshotPath));
            if (saved is null || saved.Schema != 1 || saved.DatabaseHash != DatabaseHash() || !CompatibleVersion(saved.Version) || saved.Value is null) return;
            snapshot = saved.Value;
            revision = saved.Revision;
            PerformanceDiagnosticsRuntime.Service?.Record("Dashboard", "Snapshot", "DASHBOARD_SNAPSHOT_DISK_LOAD", timer.Elapsed.TotalMilliseconds, "Loaded");
        } catch (Exception error) {
            PerformanceDiagnosticsRuntime.Service?.Record("Dashboard", "Snapshot", "DASHBOARD_ERROR", timer.Elapsed.TotalMilliseconds,
                "Error", null, new Dictionary<string, object?> { ["stage"] = "DASHBOARD_SNAPSHOT_DISK_LOAD", ["exceptionType"] = error.GetType().FullName, ["message"] = error.Message });
        }
    }

    private async Task SaveAsync(DashboardDto value, string currentRevision, long requestedGeneration)
    {
        await saveLock.WaitAsync();
        string? temporary = null;
        try {
            if (requestedGeneration != Volatile.Read(ref generation)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(snapshotPath)!);
            temporary = snapshotPath + $".{Guid.NewGuid():N}.tmp";
            var saved = new Persisted(1, ProductVersion.Current, DatabaseHash(), currentRevision, value);
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(saved));
            File.Move(temporary, snapshotPath, true);
            PerformanceDiagnosticsRuntime.Service?.Record("Dashboard", "Snapshot", "DASHBOARD_SNAPSHOT_DISK_SAVE", 0, "Success");
        } catch (Exception error) {
            PerformanceDiagnosticsRuntime.Service?.Record("Dashboard", "Snapshot", "DASHBOARD_ERROR", 0, "Error", null,
                new Dictionary<string, object?> { ["stage"] = "DASHBOARD_SNAPSHOT_DISK_SAVE", ["exceptionType"] = error.GetType().FullName, ["message"] = error.Message });
        } finally {
            try { if (temporary is not null && File.Exists(temporary)) File.Delete(temporary); } catch { }
            saveLock.Release();
        }
    }

    private string DatabaseHash() => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(databasePath))));
    private static bool CompatibleVersion(string stored) => Version.TryParse(stored, out Version? previous) &&
        Version.TryParse(ProductVersion.Current, out Version? current) && previous.Major == current.Major;
    private sealed record Persisted(int Schema, string Version, string DatabaseHash, string Revision, DashboardDto Value);

    internal static string DatabaseRevision(string path) => string.Join('|', new[] { path, path + "-wal", path + "-shm" }.Select(file => {
        try { FileInfo info = new(file); return info.Exists ? $"{info.Length}:{info.LastWriteTimeUtc.Ticks}" : "-"; }
        catch { return "?"; }
    }));
}
