using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

internal sealed class MediaDeletionConflictException(string message) : IOException(message);

// All cooperating Server processes use the same DB-adjacent admission lock.
// Shared permits cover file mutation through reference registration/rollback.
// The exclusive permit only drains in-flight writers while a durable fence is
// installed. It NEVER spans deletion IO or a wait for SQLite inside file IO.
internal static class MediaMutationGuard
{
    [DllImport("libc", SetLastError = true)] private static extern int flock(int fd, int operation);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool LockFileEx(IntPtr handle, uint flags, uint reserved, uint low, uint high, ref Overlapped offset);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool UnlockFileEx(IntPtr handle, uint reserved, uint low, uint high, ref Overlapped offset);
    [StructLayout(LayoutKind.Sequential)] private struct Overlapped { public IntPtr Internal, InternalHigh; public uint Offset, OffsetHigh; public IntPtr Event; }

    internal static async Task<IDisposable> EnterAsync(string database, long? movieId, IEnumerable<string?> paths, CancellationToken token)
    {
        IDisposable permit = await AdmissionAsync(database, false, token);
        try { await CheckAsync(database, movieId, paths, token); return permit; }
        catch { permit.Dispose(); throw; }
    }

    internal static async Task CheckAsync(string database, long? movieId, IEnumerable<string?> paths, CancellationToken token)
    {
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Private }.ToString());
        await db.OpenAsync(token);
        await using var query = db.CreateCommand();
        // Older, isolated unit fixtures may not contain migration 26. Production
        // starts through the normal migrator before any hosted worker starts.
        query.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='DeleteProtections'";
        if (Convert.ToInt64(await query.ExecuteScalarAsync(token)) == 0) return;
        query.CommandText = "SELECT COUNT(*) FROM DeleteProtections WHERE MovieId=$movie";
        query.Parameters.AddWithValue("$movie", movieId ?? -1);
        if (Convert.ToInt64(await query.ExecuteScalarAsync(token)) > 0) throw new MediaDeletionConflictException("影片存在未完成的删除任务，禁止修改；请继续或重试原删除任务。");
        if (movieId is > 0) {
            query.CommandText = "SELECT COUNT(*) FROM Movies WHERE Id=$movie";
            if (Convert.ToInt64(await query.ExecuteScalarAsync(token)) == 0)
                throw new MediaDeletionConflictException("影片已不存在，禁止旧任务继续生成、覆盖或登记资源。");
        }
        foreach (string path in paths.Where(p => !string.IsNullOrWhiteSpace(p)).SelectMany(p => Aliases(p!)).Distinct(StringComparer.Ordinal)) {
            query.Parameters.Clear();
            query.CommandText = "SELECT COUNT(*) FROM DeleteProtectedPaths WHERE Path=$path";
            query.Parameters.AddWithValue("$path", path);
            if (Convert.ToInt64(await query.ExecuteScalarAsync(token)) > 0) throw new MediaDeletionConflictException("文件受删除任务保护，禁止新增引用、覆盖或移动。");
        }
    }

    internal static IEnumerable<string> Aliases(string path)
    {
        string full = Path.GetFullPath(path);
        yield return full;
        string? json = Environment.GetEnvironmentVariable("LMM_FNOS_MEDIA_MOUNTS");
        if (string.IsNullOrWhiteSpace(json)) yield break;
        using var map = JsonDocument.Parse(json);
        string host = full;
        foreach (var pair in map.RootElement.EnumerateObject()) {
            string mount = pair.Value.GetString()!.TrimEnd('/');
            if (full.StartsWith(mount + "/", StringComparison.Ordinal)) { host = Path.GetFullPath(pair.Name.TrimEnd('/') + full[mount.Length..]); break; }
        }
        yield return host;
        foreach (var pair in map.RootElement.EnumerateObject()) {
            string root = pair.Name.TrimEnd('/');
            if (host.StartsWith(root + "/", StringComparison.Ordinal)) yield return pair.Value.GetString()!.TrimEnd('/') + host[root.Length..];
        }
    }

    internal static async Task<IDisposable> AdmissionAsync(string database, bool exclusive, CancellationToken token)
    {
        var stream = new FileStream(Path.GetFullPath(database) + ".delete-admission", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
        try {
            long deadline = Environment.TickCount64 + 30_000;
            while (true) {
                token.ThrowIfCancellationRequested();
                bool locked;
                if (OperatingSystem.IsLinux()) {
                    locked = flock(stream.SafeFileHandle.DangerousGetHandle().ToInt32(), (exclusive ? 2 : 1) | 4) == 0;
                    if (!locked && Marshal.GetLastPInvokeError() is not (11 or 4)) throw new IOException("无法取得媒体写入保护锁。", new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError()));
                } else if (OperatingSystem.IsWindows()) {
                    var position = new Overlapped();
                    locked = LockFileEx(stream.SafeFileHandle.DangerousGetHandle(), exclusive ? 3u : 1u, 0, 1, 0, ref position);
                    if (!locked && Marshal.GetLastPInvokeError() != 33) throw new IOException("无法取得媒体写入保护锁。", new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError()));
                } else throw new PlatformNotSupportedException("当前平台未验证媒体删除保护锁。");
                if (locked) return new Permit(stream);
                if (Environment.TickCount64 >= deadline) throw new IOException("等待已有媒体写入结束超时；未执行删除，可重试原任务。");
                await Task.Delay(25, token);
            }
        } catch { stream.Dispose(); throw; }
    }

    private sealed class Permit(FileStream stream) : IDisposable
    {
        private int disposed;
        public void Dispose() {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            if (OperatingSystem.IsLinux()) flock(stream.SafeFileHandle.DangerousGetHandle().ToInt32(), 8);
            else { var position = new Overlapped(); UnlockFileEx(stream.SafeFileHandle.DangerousGetHandle(), 0, 1, 0, ref position); }
            stream.Dispose();
        }
    }
}
