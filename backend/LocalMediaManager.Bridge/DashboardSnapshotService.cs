using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LocalMediaManager.Bridge;

public sealed class DashboardSnapshotService
{
    private static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(2);
    private readonly object gate = new();
    private readonly string databasePath;
    private readonly string bridgeUrl;
    private readonly string snapshotPath;
    private readonly MetadataHealthAnalysisService healthService;
    private DashboardDto? snapshot;
    private string? revision;
    private DateTimeOffset completedAt;
    private Task? refreshTask;
    private int refreshCount;
    private long generation;
    private readonly SemaphoreSlim saveLock = new(1, 1);

    public DashboardSnapshotService(string databasePath, string bridgeUrl, MetadataHealthAnalysisService healthService, string dataRoot)
    {
        this.databasePath = databasePath;
        this.bridgeUrl = bridgeUrl;
        this.healthService = healthService;
        snapshotPath = Path.Combine(dataRoot, "cache", "dashboard-response-snapshot.json");
        LoadOnce();
    }

    public DashboardDto? GetSnapshotAndRefresh(bool force)
    {
        lock (gate) {
            DashboardDto? current = snapshot;
            bool fresh = !force && current is not null && DateTimeOffset.UtcNow - completedAt < FreshFor;
            if (!fresh && refreshTask is null) refreshTask = Task.Run(() => RefreshAsync(force));
            return current;
        }
    }

    internal Task? RefreshTaskForTests { get { lock (gate) return refreshTask; } }
    internal int RefreshCountForTests => Volatile.Read(ref refreshCount);

    public async Task<DashboardDto?> GetSnapshotAsync(bool force, CancellationToken token = default)
    {
        Task? pending;
        lock (gate) {
            DashboardDto? current = GetSnapshotAndRefresh(force);
            if (!force) return current;
            pending = refreshTask;
        }
        // A requested refresh must not return the old snapshot as a completed response.
        // Concurrent refresh requests share the same build rather than repeat the query.
        if (pending is not null) await pending.WaitAsync(token);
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
            lock (gate) {
                if (!force && snapshot is not null && revision == currentRevision && DateTimeOffset.UtcNow - completedAt < FreshFor)
                    return;
            }
            MetadataHealthSummary? health = healthService.TryGetSnapshot();
            if (health is null) {
                healthService.Start();
                DashboardDto? cached;
                lock (gate) cached = snapshot;
                if (cached is not null) {
                    // Resource analysis may still be starting; basic database counts must be current.
                    DashboardDto updated = await ProductReader.RefreshDashboardCountsAsync(databasePath, cached);
                    lock (gate) snapshot = updated;
                }
                return;
            }
            stage = "DASHBOARD_QUERY_TOTAL";
            DashboardDto value;
            using (PerformanceDiagnosticsRuntime.BeginSpan("Dashboard", "SnapshotRefresh", stage))
                value = await ProductReader.ReadDashboardAsync(databasePath, bridgeUrl, health, CancellationToken.None);
            long nextGeneration;
            lock (gate) {
                snapshot = value;
                revision = currentRevision;
                completedAt = DateTimeOffset.UtcNow;
                nextGeneration = ++generation;
            }
            _ = Task.Run(() => SaveAsync(value, currentRevision, nextGeneration));
        } catch (Exception error) {
            SqliteLockDiagnostics.ObserveException(error, "dashboard snapshot refresh", worker: "DashboardSnapshotService");
            PerformanceDiagnosticsRuntime.Service?.Record("Dashboard", "SnapshotRefresh", "DASHBOARD_ERROR",
                Stopwatch.GetElapsedTime(started).TotalMilliseconds, "Error", null,
                new Dictionary<string, object?> { ["stage"] = stage, ["exceptionType"] = error.GetType().FullName, ["message"] = error.Message });
        } finally {
            lock (gate) refreshTask = null;
        }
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
        Version.TryParse(ProductVersion.Current, out Version? current) && previous.Major == current.Major && previous.Minor == current.Minor;
    private sealed record Persisted(int Schema, string Version, string DatabaseHash, string Revision, DashboardDto Value);

    internal static string DatabaseRevision(string path) => string.Join('|', new[] { path, path + "-wal", path + "-shm" }.Select(file => {
        try { FileInfo info = new(file); return info.Exists ? $"{info.Length}:{info.LastWriteTimeUtc.Ticks}" : "-"; }
        catch { return "?"; }
    }));
}
