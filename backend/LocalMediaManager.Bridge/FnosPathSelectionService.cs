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

/// <summary>
/// Converts a path selected by the fnOS host into the single media bind mounted at /media.
/// Host paths are never persisted as library paths or returned as the primary display value.
/// </summary>
public sealed class FnosPathSelectionService
{
    internal const string MediaContainerRoot = "/media";
    private const string AppName = "localmediamanager";
    private const string ApiSocket = "/var/run/trim_open_gateway_apiscope.socket";
    private readonly string[] mediaHostRoots;

    public FnosPathSelectionService(string? configuredMediaHostPaths)
    {
        mediaHostRoots = (configuredMediaHostPaths ?? "")
            .Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(NormalizePosixPath)
            .Where(path => path is not null)
            .Cast<string>()
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    public async Task<FnosMediaPathSelectionDto> ResolveSelectedHostPathAsync(string path, CancellationToken token)
    {
        string? selected = NormalizePosixPath(path);
        if (selected is null)
            return Unsupported("选择结果不是有效的 fnOS 绝对目录。", "未选择有效目录");

        string display = await SemanticPathAsync(selected, token) ?? FriendlyFallback(selected);
        if (mediaHostRoots.Length == 0)
            return Unsupported("当前不是由 fnOS 管理的媒体挂载，不能保存 NAS 宿主目录。", display);
        int rootIndex = Array.FindIndex(mediaHostRoots, root => IsInside(selected, root));
        if (rootIndex < 0)
            return new(true, false, true, null, display, "目录已由 fnOS 选择，但尚未挂载到当前容器。请在 fnOS 应用设置中将它设为应用媒体目录并重启应用后再选择；现有媒体库未更改。");
        if (mediaHostRoots.Length != 1)
            return new(true, false, true, null, display, "当前应用只支持一个授权媒体根目录。请在 fnOS 应用设置中仅保留一个媒体目录并重启应用后再选择；现有媒体库未更改。");
        string root = mediaHostRoots[rootIndex];
        string relative = selected.Length == root.Length ? "" : selected[(root.Length + 1)..];
        string serverPath = relative.Length == 0 ? MediaContainerRoot : $"{MediaContainerRoot}/{relative}";
        return new(true, true, false, serverPath, display, "目录已授权，并已转换为服务器可访问的媒体目录。");
    }

    public async Task<FnosMediaPathSelectionDto> DescribeServerPathAsync(string path, CancellationToken token)
    {
        string? serverPath = NormalizePosixPath(path);
        if (serverPath is null || !IsInside(serverPath, MediaContainerRoot))
            return Unsupported("服务器媒体路径必须位于媒体挂载内。", "无效媒体目录");
        if (mediaHostRoots.Length != 1)
            return new(mediaHostRoots.Length > 0, true, false, serverPath, FriendlyServerPath(serverPath), "当前目录可由服务器访问；fnOS 语义位置需在应用设置中确认。");
        string root = mediaHostRoots[0];
        string relative = serverPath.Length == MediaContainerRoot.Length ? "" : serverPath[(MediaContainerRoot.Length + 1)..];
        string hostPath = relative.Length == 0 ? root : $"{root}/{relative}";
        string display = await SemanticPathAsync(hostPath, token) ?? FriendlyFallback(hostPath);
        return new(true, true, false, serverPath, display, "当前服务器媒体目录。");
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
            var handler = new SocketsHttpHandler
            {
                ConnectCallback = async (_, cancellationToken) =>
                {
                    var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                    await socket.ConnectAsync(new UnixDomainSocketEndPoint(ApiSocket), cancellationToken);
                    return new NetworkStream(socket, ownsSocket: true);
                },
            };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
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
