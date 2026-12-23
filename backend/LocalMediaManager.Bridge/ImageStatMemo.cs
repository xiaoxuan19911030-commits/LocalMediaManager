using System.Collections.Concurrent;
using System.Globalization;

namespace LocalMediaManager.Bridge;

/// <summary>
/// Bounded process-wide memo for verified thumbnail headers and file stat metadata.
/// Eliminates repeated File.OpenRead(12 bytes) and FileInfo seeks on hot thumbnail paths
/// while staying strictly bounded, platform case-sensitive (exact on Linux/fnOS), TTL-bounded,
/// and automatically invalidated on image/metadata writes.
/// </summary>
internal static class ImageStatMemo
{
    private const int MaxEntries = 8192;
    private static readonly TimeSpan StatTtl = TimeSpan.FromSeconds(120);
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private sealed record CachedStat(long Length, DateTime LastModifiedUtc, string ETag, string LastModifiedHeader, long ExpiresAtTicks);
    private sealed record CachedMime(string ContentType, long Length, long LastWriteUtcTicks, long ExpiresAtTicks);

    private static readonly ConcurrentDictionary<string, CachedMime> ValidatedThumbMime = new(PathComparer);
    private static readonly ConcurrentDictionary<string, CachedStat> FileStats = new(PathComparer);

    private static string NormalizeKey(string path)
    {
        try { return Path.GetFullPath(path); }
        catch { return path; }
    }

    public static string? TryGetValidatedThumbContentType(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string key = NormalizeKey(path);
        long nowTicks = DateTimeOffset.UtcNow.UtcTicks;
        if (!ValidatedThumbMime.TryGetValue(key, out CachedMime? cached) || cached.ExpiresAtTicks <= nowTicks)
            return null;
        // If FileStats already observed a newer length/mtime for this file, invalidate stale MIME immediately.
        if (FileStats.TryGetValue(key, out CachedStat? stat)
            && (stat.Length != cached.Length || stat.LastModifiedUtc.Ticks != cached.LastWriteUtcTicks)) {
            ValidatedThumbMime.TryRemove(key, out _);
            return null;
        }
        return cached.ContentType;
    }

    public static void RememberValidatedThumbContentType(string path, string contentType)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(contentType)) return;
        string key = NormalizeKey(path);
        long len = 0;
        long mtimeTicks = 0;
        try {
            FileInfo info = new(key);
            if (!info.Exists) return;
            len = info.Length;
            mtimeTicks = info.LastWriteTimeUtc.ToUniversalTime().Ticks;
        } catch { return; }
        if (ValidatedThumbMime.Count >= MaxEntries) ValidatedThumbMime.Clear();
        long nowTicks = DateTimeOffset.UtcNow.UtcTicks;
        ValidatedThumbMime[key] = new(contentType, len, mtimeTicks, nowTicks + StatTtl.Ticks);
    }

    public static bool TryGet(string path, out long length, out DateTime lastModifiedUtc, out string etag, out string lastModifiedHeader)
    {
        length = 0;
        lastModifiedUtc = default;
        etag = string.Empty;
        lastModifiedHeader = string.Empty;
        if (string.IsNullOrWhiteSpace(path)) return false;

        string key = NormalizeKey(path);
        long nowTicks = DateTimeOffset.UtcNow.UtcTicks;
        if (FileStats.TryGetValue(key, out CachedStat? cached) && cached.ExpiresAtTicks > nowTicks) {
            length = cached.Length;
            lastModifiedUtc = cached.LastModifiedUtc;
            etag = cached.ETag;
            lastModifiedHeader = cached.LastModifiedHeader;
            return true;
        }

        FileInfo file = new(key);
        if (!file.Exists) {
            Invalidate(key);
            return false;
        }
        length = file.Length;
        lastModifiedUtc = file.LastWriteTimeUtc.ToUniversalTime();
        etag = $"\"lmm-{length:x}-{lastModifiedUtc.Ticks:x}\"";
        lastModifiedHeader = lastModifiedUtc.ToString("R", CultureInfo.InvariantCulture);
        if (FileStats.Count >= MaxEntries) FileStats.Clear();
        FileStats[key] = new(length, lastModifiedUtc, etag, lastModifiedHeader, nowTicks + StatTtl.Ticks);
        return true;
    }

    public static void Invalidate(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        string key = NormalizeKey(path);
        ValidatedThumbMime.TryRemove(key, out _);
        FileStats.TryRemove(key, out _);
    }

    public static void InvalidateAll()
    {
        ValidatedThumbMime.Clear();
        FileStats.Clear();
    }
}
