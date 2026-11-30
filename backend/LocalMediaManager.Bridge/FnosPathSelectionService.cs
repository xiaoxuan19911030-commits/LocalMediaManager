using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;

namespace LocalMediaManager.Bridge;

public sealed record FnosMediaPathSelectionDto(
    bool Supported,
    bool Accessible,
    bool RequiresRemount,
    string? ServerPath,
    string DisplayPath,
    string Message);

public sealed record FnosMediaPathCommand(string Path);
public sealed record FnosPathDisplayMappingItemDto(string ContainerPrefix, string DisplayPrefix);
public sealed record FnosPathDisplayMappingsDto(bool Enabled, IReadOnlyList<FnosPathDisplayMappingItemDto> Mappings);

/// <summary>
/// Converts fnOS host paths into their stable, independently mounted container roots.
/// Host paths are never persisted as library paths or returned as the primary display value.
/// </summary>
public sealed class FnosPathSelectionService
{
    internal const string MediaContainerRoot = "/media-roots";
    private const string AppName = "localmediamanager";
    private const string ApiSocket = "/var/run/trim_open_gateway_apiscope.socket";
    private static readonly Lazy<HttpClient> GatewayClient = new(() => {
        var handler = new SocketsHttpHandler {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(60),
            ConnectCallback = async (_, cancellationToken) => {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                await socket.ConnectAsync(new UnixDomainSocketEndPoint(ApiSocket), cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            },
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
    }, LazyThreadSafetyMode.ExecutionAndPublication);
    private readonly IReadOnlyDictionary<string, string> mediaHostRoots;
    private readonly IReadOnlyDictionary<string, string> containerToHostRoots;
    private readonly ConcurrentDictionary<string, string> resolvedRootDisplays = new(StringComparer.Ordinal);
    private readonly bool fnosManaged;
    private readonly string? wakeMarkerPath;

    public FnosPathSelectionService(
        string? configuredMediaHostPaths,
        string? configuredStorageHostPaths = null,
        string? configuredHostDataPath = null)
        : this(
            configuredMediaHostPaths,
            configuredStorageHostPaths,
            configuredHostDataPath,
            NormalizePosixPath(configuredHostDataPath) is not null ? "/run/localmediamanager/media-auth-change" : null)
    {
    }

    internal FnosPathSelectionService(
        string? configuredMediaHostPaths,
        string? configuredStorageHostPaths,
        string? configuredHostDataPath,
        string? wakeMarkerPath)
    {
        this.wakeMarkerPath = string.IsNullOrWhiteSpace(wakeMarkerPath) ? null : wakeMarkerPath.Trim();
        try
        {
            mediaHostRoots = JsonSerializer.Deserialize<Dictionary<string, string>>(configuredMediaHostPaths ?? "")
                ?.Where(item => NormalizePosixPath(item.Key) is not null && IsStableContainerRoot(item.Value))
                .ToDictionary(item => NormalizePosixPath(item.Key)!, item => NormalizePosixPath(item.Value)!, StringComparer.Ordinal)
                ?? new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch { mediaHostRoots = new Dictionary<string, string>(StringComparer.Ordinal); }

        if (mediaHostRoots.Count == 0 && NormalizePosixPath(configuredMediaHostPaths) is string legacyHostRoot)
        {
            mediaHostRoots = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [legacyHostRoot] = "/media"
            };
        }

        fnosManaged = NormalizePosixPath(configuredHostDataPath) is not null || mediaHostRoots.Count > 0;

        var reverse = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string hostPath, string containerPath) in mediaHostRoots)
            reverse[containerPath] = hostPath;
        try
        {
            Dictionary<string, string>? storageMap = JsonSerializer.Deserialize<Dictionary<string, string>>(configuredStorageHostPaths ?? "");
            if (storageMap is not null) {
                foreach ((string hostRaw, string targetRaw) in storageMap) {
                    string? host = NormalizePosixPath(hostRaw);
                    string? target = NormalizePosixPath(targetRaw);
                    if (host is not null && target is ("/media-storage" or "/backup-storage"))
                        reverse[target] = host;
                }
            }
        }
        catch { }
        if (NormalizePosixPath(configuredHostDataPath) is string normalizedHostData)
            reverse["/data"] = normalizedHostData;
        containerToHostRoots = reverse;
    }

    public async Task<FnosMediaPathSelectionDto> ResolveSelectedHostPathAsync(string path, CancellationToken token)
    {
        string? selected = NormalizePosixPath(path);
        if (selected is null)
            return Unsupported("选择结果不是有效的 fnOS 绝对目录。", "未选择有效目录");

        string display = await SemanticPathAsync(selected, token) ?? FriendlyFallback(selected);
        if (!fnosManaged)
            return Unsupported("当前不是由 fnOS 管理的媒体挂载，不能保存 NAS 宿主目录。", display);
        string? root = mediaHostRoots.Keys.FirstOrDefault(root => IsInside(selected, root));
        if (root is null)
        {
            SignalMediaAuthWake();
            return new(true, false, true, null, display, "目录已由 fnOS 授权，正在自动同步挂载到容器（通常 10～20 秒自动生效）。");
        }
        string relative = selected.Length == root.Length ? "" : selected[(root.Length + 1)..];
        string serverPath = relative.Length == 0 ? mediaHostRoots[root] : $"{mediaHostRoots[root]}/{relative}";
        return new(true, true, false, serverPath, display, "目录已授权，并已转换为服务器可访问的媒体目录。");
    }

    private void SignalMediaAuthWake()
    {
        if (string.IsNullOrWhiteSpace(wakeMarkerPath))
            return;
        try
        {
            string? directory = Path.GetDirectoryName(wakeMarkerPath);
            if (string.IsNullOrWhiteSpace(directory))
                return;
            Directory.CreateDirectory(directory);
            string temporary = wakeMarkerPath + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(temporary, DateTimeOffset.UtcNow.ToString("O"));
            File.Move(temporary, wakeMarkerPath, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public async Task<FnosMediaPathSelectionDto> DescribeServerPathAsync(string path, CancellationToken token)
    {
        string? serverPath = NormalizePosixPath(path);
        if (serverPath is null)
            return Unsupported("服务器媒体路径必须位于有效目录内。", "无效媒体目录");
        string? root = containerToHostRoots.Keys
            .Where(candidate => IsInside(serverPath, candidate))
            .OrderByDescending(candidate => candidate.Length)
            .FirstOrDefault();
        if (root is null) {
            if (!IsInside(serverPath, MediaContainerRoot))
                return Unsupported("服务器媒体路径必须位于已挂载目录内。", serverPath);
            return new(mediaHostRoots.Count > 0, true, false, serverPath, FriendlyServerPath(serverPath), "当前目录可由服务器访问；fnOS 语义位置需在应用设置中确认。");
        }
        string relative = serverPath.Length == root.Length ? "" : serverPath[(root.Length + 1)..];
        string hostRoot = containerToHostRoots[root];
        string hostPath = relative.Length == 0 ? hostRoot : $"{hostRoot}/{relative}";
        string rootDisplay = await ResolveRootDisplayAsync(root, hostRoot, token);
        string display = relative.Length == 0
            ? rootDisplay
            : $"{rootDisplay} > {string.Join(" > ", relative.Split('/', StringSplitOptions.RemoveEmptyEntries))}";
        if (relative.Length > 0 && await SemanticPathAsync(hostPath, token) is string exactDisplay)
            display = exactDisplay;
        return new(true, true, false, serverPath, display, "当前服务器媒体目录。");
    }

    public async Task<FnosPathDisplayMappingsDto> GetPathDisplayMappingsAsync(CancellationToken token)
    {
        if (containerToHostRoots.Count == 0)
            return new(false, Array.Empty<FnosPathDisplayMappingItemDto>());
        var items = new List<FnosPathDisplayMappingItemDto>(containerToHostRoots.Count);
        foreach ((string containerPrefix, string hostRoot) in containerToHostRoots
            .OrderByDescending(pair => pair.Key.Length)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)) {
            string displayPrefix = await ResolveRootDisplayAsync(containerPrefix, hostRoot, token);
            items.Add(new(containerPrefix, displayPrefix));
        }
        return new(items.Count > 0, items);
    }

    /// <summary>
    /// Resolves a container media file path back to its transient fnOS host path for native
    /// TrimApp.openFile playback without persisting host paths to the database.
    /// </summary>
    public string? ResolveHostMediaPath(string? containerPath)
    {
        string? serverPath = NormalizePosixPath(containerPath);
        if (serverPath is null || mediaHostRoots.Count == 0)
            return null;

        KeyValuePair<string, string>? match = mediaHostRoots
            .Where(pair => IsInside(serverPath, pair.Value))
            .OrderByDescending(pair => pair.Value.Length)
            .Cast<KeyValuePair<string, string>?>()
            .FirstOrDefault();

        if (match is null)
            return null;

        string hostRoot = match.Value.Key;
        string containerRoot = match.Value.Value;
        string relative = serverPath.Length == containerRoot.Length ? "" : serverPath[(containerRoot.Length + 1)..];
        return relative.Length == 0 ? hostRoot : $"{hostRoot}/{relative}";
    }

    private async Task<string> ResolveRootDisplayAsync(string containerRoot, string hostRoot, CancellationToken token)
    {
        if (resolvedRootDisplays.TryGetValue(containerRoot, out string? cached))
            return cached;
        string display = await SemanticPathAsync(hostRoot, token) ?? FriendlyFallback(hostRoot);
        resolvedRootDisplays.TryAdd(containerRoot, display);
        return display;
    }

    internal static string? NormalizePosixPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string normalized = value.Trim().Replace('\\', '/');
        if (!normalized.StartsWith('/')) return null;
        var segments = new List<string>();
        foreach (string segment in normalized.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment is "." or "..") return null;
            segments.Add(segment);
        }
        return "/" + string.Join('/', segments);
    }

    internal static bool IsInside(string path, string root) =>
        path.Equals(root, StringComparison.Ordinal) || path.StartsWith(root + "/", StringComparison.Ordinal);

    private static bool IsStableContainerRoot(string value) =>
        NormalizePosixPath(value) is string normalized
        && normalized.StartsWith(MediaContainerRoot + "/", StringComparison.Ordinal)
        && normalized[(MediaContainerRoot.Length + 1)..] is string id
        && id.Length == 12 && id.All(Uri.IsHexDigit);

    internal static string StableRootId(string root) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root))).ToLowerInvariant()[..12];

    private static FnosMediaPathSelectionDto Unsupported(string message, string display) =>
        new(false, false, false, null, display, message);

    private static string FriendlyServerPath(string serverPath)
    {
        string relative = serverPath.Length == MediaContainerRoot.Length ? "" : serverPath[(MediaContainerRoot.Length + 1)..];
        return relative.Length == 0 ? "当前已授权媒体目录" : $"当前已授权媒体目录 > {relative.Replace('/', '>')}";
    }

    private static string FriendlyFallback(string path)
    {
        string[] parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "已授权目录";
        if (parts[0].StartsWith("vol", StringComparison.OrdinalIgnoreCase)
            && parts[0].Length > 3 && parts[0][3..].All(char.IsDigit))
        {
            string suffix = parts.Length > 1 ? " > " + string.Join(" > ", parts.Skip(1)) : "";
            return $"存储空间 {parts[0][3..]}{suffix}";
        }
        return $"已授权位置 > {string.Join(" > ", parts.TakeLast(Math.Min(parts.Length, 3)))}";
    }

    private static async Task<string?> SemanticPathAsync(string path, CancellationToken token)
    {
        string? apiToken = Environment.GetEnvironmentVariable("TRIM_API_TOKEN");
        if (string.IsNullOrWhiteSpace(apiToken) || !File.Exists(ApiSocket)) return null;

        try
        {
            HttpClient client = GatewayClient.Value;
            using var request = new HttpRequestMessage(HttpMethod.Post, "http://localhost/api/v1/trimapp");
            request.Headers.Authorization = new("Bearer", apiToken);
            request.Content = new StringContent(JsonSerializer.Serialize(new
            {
                reqId = Guid.NewGuid().ToString("N"),
                req = "trim.file.convertPath",
                appName = AppName,
                data = new { path = new[] { path }, language = "zh-CN" },
            }), Encoding.UTF8, "application/json");
            using HttpResponseMessage response = await client.SendAsync(request, token);
            if (!response.IsSuccessStatusCode) return null;
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
            JsonElement root = document.RootElement;
            if (!root.TryGetProperty("code", out JsonElement code) || code.GetInt32() != 0) return null;
            if (!root.TryGetProperty("data", out JsonElement data)
                || !data.TryGetProperty("result", out JsonElement result)
                || result.ValueKind != JsonValueKind.Array
                || result.GetArrayLength() == 0) return null;
            string? semantic = result[0].TryGetProperty("semanticPath", out JsonElement value) ? value.GetString() : null;
            return string.IsNullOrWhiteSpace(semantic) ? null : semantic;
        }
        catch
        {
            return null;
        }
    }
}
