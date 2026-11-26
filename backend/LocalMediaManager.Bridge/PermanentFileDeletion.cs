using System.Collections.Concurrent;

namespace LocalMediaManager.Bridge;

public sealed record PermanentFileIdentity(string Ticket, long Size);
public sealed record PermanentFileDeleteState(bool IsConclusive, string? ReceiptState, bool HasStagedFile);
public interface IPermanentFileDeletion
{
    Task<PermanentFileIdentity> InspectAsync(string path, long movieId, CancellationToken token);
    Task DeleteAsync(string path, string ticket, long taskId, long movieId, CancellationToken token);
    // Implementations that cannot inspect the task-scoped durable receipt must
    // opt out of automatic stale-plan release.
    Task<PermanentFileDeleteState> InspectDeleteStateAsync(string path, string ticket, long taskId, CancellationToken token) =>
        Task.FromResult(new PermanentFileDeleteState(false, null, false));

    async Task<IReadOnlyDictionary<string, (PermanentFileIdentity? Identity, Exception? Error)>> InspectBatchAsync(
        IReadOnlyList<(string Path, long MovieId)> items, CancellationToken token)
    {
        var results = new ConcurrentDictionary<string, (PermanentFileIdentity? Identity, Exception? Error)>(StringComparer.Ordinal);
        using var gate = new SemaphoreSlim(6, 6);
        await Task.WhenAll(items.Select(async item => {
            await gate.WaitAsync(token);
            try {
                PermanentFileIdentity id = await InspectAsync(item.Path, item.MovieId, token);
                results[item.Path] = (id, null);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { results[item.Path] = (null, ex); }
            finally { gate.Release(); }
        }));
        return results;
    }

    async Task<IReadOnlyDictionary<string, Exception?>> DeleteBatchAsync(
        IReadOnlyList<(string Path, string Ticket, long TaskId, long MovieId)> items, CancellationToken token)
    {
        var results = new ConcurrentDictionary<string, Exception?>(StringComparer.Ordinal);
        using var gate = new SemaphoreSlim(6, 6);
        await Task.WhenAll(items.Select(async item => {
            await gate.WaitAsync(token);
            try {
                await DeleteAsync(item.Path, item.Ticket, item.TaskId, item.MovieId, token);
                results[item.Path] = null;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { results[item.Path] = ex; }
            finally { gate.Release(); }
        }));
        return results;
    }
}

// Server uses only explicitly authorized mounts and its own image storage.
// Keep the existing task/identity protocol; no host agent or general fs API.
public sealed class PermanentFileDeletion(IEnumerable<string> authorizedMediaRoots, string mediaStorageRoot) : IPermanentFileDeletion
{
    private readonly string[] roots = authorizedMediaRoots.Append(mediaStorageRoot)
        .Select(root => Path.GetFullPath(root).TrimEnd('/')).Distinct(StringComparer.Ordinal)
        .OrderByDescending(root => root.Length).ToArray();

    public static IPermanentFileDeletion? FromEnvironment()
    {
        string? images = Environment.GetEnvironmentVariable("LMM_IMAGE_ROOT");
        if (!OperatingSystem.IsLinux() || string.IsNullOrWhiteSpace(images)) return null;
        bool standardDockerMode = string.Equals(
            Environment.GetEnvironmentVariable("LMM_DEPLOY_MODE")?.Trim(),
            "docker",
            StringComparison.OrdinalIgnoreCase);
        string[] media = Environment.GetEnvironmentVariable("LMM_MEDIA_AUTHORIZED") == "1"
            ? (Environment.GetEnvironmentVariable("LMM_LIBRARY_ROOTS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];
        if (media.Any(root => !IsValidMediaRoot(root, standardDockerMode)))
            throw new InvalidOperationException("授权媒体挂载路径无效，禁止永久删除。");
        return new PermanentFileDeletion(media, images);
    }

    internal static bool IsValidMediaRoot(string root, bool standardDockerMode)
    {
        if (string.IsNullOrWhiteSpace(root)) return false;
        if (!standardDockerMode)
            return System.Text.RegularExpressions.Regex.IsMatch(root, "^/media-roots/[a-f0-9]{12}$");
        const string prefix = "/media-roots/";
        if (!root.StartsWith(prefix, StringComparison.Ordinal)) return false;
        string segment = root[prefix.Length..];
        if (segment.Length == 0 || segment is "." or ".." || segment.StartsWith('.')) return false;
        if (segment.Contains('/') || segment.Contains('\\')) return false;
        return !segment.Any(char.IsControl);
    }

    private string RootFor(string path)
    {
        if (Path.GetFullPath(path) != path) throw new UnauthorizedAccessException("拒绝非规范文件路径。");
        return roots.FirstOrDefault(root => root.Length > 0 && path.StartsWith(root + "/", StringComparison.Ordinal))
            ?? throw new UnauthorizedAccessException("文件不属于已授权媒体目录或应用图片目录。");
    }

    public Task<PermanentFileIdentity> InspectAsync(string path, long movieId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (movieId <= 0) throw new UnauthorizedAccessException("影片范围无效。");
        return Task.FromResult(SafeLocalDelete.Inspect(RootFor(path), path));
    }

    public Task DeleteAsync(string path, string ticket, long taskId, long movieId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (taskId <= 0 || movieId <= 0) throw new UnauthorizedAccessException("删除任务范围无效。");
        SafeLocalDelete.Delete(RootFor(path), path, ticket, taskId);
        return Task.CompletedTask;
    }

    public Task<PermanentFileDeleteState> InspectDeleteStateAsync(string path, string ticket, long taskId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (taskId <= 0) throw new UnauthorizedAccessException("删除任务范围无效。");
        return Task.FromResult(SafeLocalDelete.InspectDeleteState(RootFor(path), path, ticket, taskId));
    }

    public async Task<IReadOnlyDictionary<string, (PermanentFileIdentity? Identity, Exception? Error)>> InspectBatchAsync(
        IReadOnlyList<(string Path, long MovieId)> items, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var results = new ConcurrentDictionary<string, (PermanentFileIdentity? Identity, Exception? Error)>(StringComparer.Ordinal);
        var validByRoot = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach ((string path, long movieId) in items) {
            try {
                if (movieId <= 0) throw new UnauthorizedAccessException("影片范围无效。");
                string root = RootFor(path);
                if (!validByRoot.TryGetValue(root, out var list)) validByRoot[root] = list = new List<string>();
                list.Add(path);
            }
            catch (Exception ex) { results[path] = (null, ex); }
        }
        var dirGroups = validByRoot
            .SelectMany(kv => kv.Value.GroupBy(p => Path.GetDirectoryName(p) ?? "", StringComparer.Ordinal).Select(g => (Root: kv.Key, Paths: g.ToArray())))
            .ToArray();
        using var gate = new SemaphoreSlim(6, 6);
        await Task.WhenAll(dirGroups.Select(async group => {
            await gate.WaitAsync(token);
            try {
                token.ThrowIfCancellationRequested();
                Dictionary<string, (PermanentFileIdentity? Identity, Exception? Error)> batch = await Task.Run(() => SafeLocalDelete.InspectBatch(group.Root, group.Paths), token);
                foreach (var entry in batch) results[entry.Key] = entry.Value;
            }
            finally { gate.Release(); }
        }));
        return results;
    }

    public async Task<IReadOnlyDictionary<string, Exception?>> DeleteBatchAsync(
        IReadOnlyList<(string Path, string Ticket, long TaskId, long MovieId)> items, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var results = new ConcurrentDictionary<string, Exception?>(StringComparer.Ordinal);
        var validByRoot = new Dictionary<string, List<(string Path, string Ticket, long TaskId)>>(StringComparer.Ordinal);
        foreach ((string path, string ticket, long taskId, long movieId) in items) {
            try {
                if (taskId <= 0 || movieId <= 0) throw new UnauthorizedAccessException("删除任务范围无效。");
                string root = RootFor(path);
                if (!validByRoot.TryGetValue(root, out var list)) validByRoot[root] = list = new List<(string, string, long)>();
                list.Add((path, ticket, taskId));
            }
            catch (Exception ex) { results[path] = ex; }
        }
        var dirGroups = validByRoot
            .SelectMany(kv => kv.Value.GroupBy(i => Path.GetDirectoryName(i.Path) ?? "", StringComparer.Ordinal).Select(g => (Root: kv.Key, Items: g.ToArray())))
            .ToArray();
        using var gate = new SemaphoreSlim(6, 6);
        await Task.WhenAll(dirGroups.Select(async group => {
            await gate.WaitAsync(token);
            try {
                token.ThrowIfCancellationRequested();
                Dictionary<string, Exception?> batch = await Task.Run(() => SafeLocalDelete.DeleteBatch(group.Root, group.Items), token);
                foreach (var entry in batch) results[entry.Key] = entry.Value;
            }
            finally { gate.Release(); }
        }));
        return results;
    }
}
