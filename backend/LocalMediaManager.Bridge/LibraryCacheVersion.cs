using System.Collections.Concurrent;

namespace LocalMediaManager.Bridge;

/// <summary>
/// Tracks domain-specific write versions so pure user-state writes (playback
/// position, star rating, play count) do not trigger full metadata-health or
/// dashboard rebuilds via SQLite WAL mtime changes.
/// </summary>
public static class LibraryCacheVersion
{
    private static long metadataVersion;
    private static long globalMetadataVersion;
    private static long userStateVersion;
    private static readonly ConcurrentDictionary<string, long> MetadataVersionsByDatabase = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, string> UserStateOnlyDashboardRevisions = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, long> UserStateOnlyHealthStamps = new(StringComparer.OrdinalIgnoreCase);

    public static long MetadataVersion => Volatile.Read(ref metadataVersion);
    public static long UserStateVersion => Volatile.Read(ref userStateVersion);

    public static long MetadataVersionFor(string databasePath)
    {
        long global = Volatile.Read(ref globalMetadataVersion);
        if (string.IsNullOrWhiteSpace(databasePath)) return global;
        string key = Path.GetFullPath(databasePath);
        return global + (MetadataVersionsByDatabase.TryGetValue(key, out long dbVersion) ? dbVersion : 0);
    }

    public static void BumpMetadata(string? databasePath = null)
    {
        Interlocked.Increment(ref metadataVersion);
        ImageStatMemo.InvalidateAll();
        ProductReader.InvalidateReadCache();
        if (!string.IsNullOrWhiteSpace(databasePath)) {
            string key = Path.GetFullPath(databasePath);
            MetadataVersionsByDatabase.AddOrUpdate(key, 1, static (_, current) => current + 1);
            UserStateOnlyDashboardRevisions.TryRemove(key, out _);
            UserStateOnlyHealthStamps.TryRemove(key, out _);
        } else {
            Interlocked.Increment(ref globalMetadataVersion);
            UserStateOnlyDashboardRevisions.Clear();
            UserStateOnlyHealthStamps.Clear();
        }
    }

    public static void RecordUserStateOnlyWrite(string databasePath, bool affectsDashboardCounts)
    {
        Interlocked.Increment(ref userStateVersion);
        string key = Path.GetFullPath(databasePath);
        UserStateOnlyHealthStamps[key] = ReadStamp(key);
        if (!affectsDashboardCounts)
            UserStateOnlyDashboardRevisions[key] = DashboardSnapshotService.DatabaseRevision(key);
        else
            UserStateOnlyDashboardRevisions.TryRemove(key, out _);
    }

    public static bool IsUserStateOnlyDashboardRevision(string databasePath, string revision) =>
        UserStateOnlyDashboardRevisions.TryGetValue(Path.GetFullPath(databasePath), out string? recorded)
        && string.Equals(recorded, revision, StringComparison.Ordinal);

    public static bool IsUserStateOnlyHealthStamp(string databasePath, long stamp) =>
        stamp != 0
        && UserStateOnlyHealthStamps.TryGetValue(Path.GetFullPath(databasePath), out long recorded)
        && recorded == stamp;

    private static long ReadStamp(string path) => new[] { path, path + "-wal", path + "-shm" }
        .Where(File.Exists)
        .Select(File.GetLastWriteTimeUtc)
        .Select(value => value.Ticks)
        .DefaultIfEmpty(0)
        .Max();
}
