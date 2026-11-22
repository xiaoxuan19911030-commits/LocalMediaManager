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
    Task CleanupCompletedReceiptAsync(string path, string ticket, long taskId, CancellationToken token) =>
        Task.CompletedTask;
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
        string[] media = Environment.GetEnvironmentVariable("LMM_MEDIA_AUTHORIZED") == "1"
            ? (Environment.GetEnvironmentVariable("LMM_LIBRARY_ROOTS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            : [];
        if (media.Any(root => !System.Text.RegularExpressions.Regex.IsMatch(root, "^/media-roots/[a-f0-9]{12}$")))
            throw new InvalidOperationException("授权媒体挂载路径无效，禁止永久删除。");
        return new PermanentFileDeletion(media, images);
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

    public Task CleanupCompletedReceiptAsync(string path, string ticket, long taskId, CancellationToken token)
    {
        if (taskId <= 0 || string.IsNullOrWhiteSpace(ticket)) return Task.CompletedTask;
        try { SafeLocalDelete.CleanupCompletedReceipt(RootFor(path), path, ticket, taskId); } catch { }
        return Task.CompletedTask;
    }
}
