namespace LocalMediaManager.Bridge;

public static class BridgeRequestSecurity
{
    private static readonly string[] AllowedOrigins =
    [
        "http://tauri.localhost",
        "https://tauri.localhost",
        "tauri://localhost",
        "http://localhost:1420",
        "http://127.0.0.1:1420",
    ];

    public static bool IsAllowedBrowserOrigin(string origin) =>
        AllowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase);

    public static bool RequiresSession(string method, string path)
    {
        if (method.Equals("OPTIONS", StringComparison.OrdinalIgnoreCase)) return false;
        if (path.Equals("/health", StringComparison.OrdinalIgnoreCase)) return false;
        if (IsRemoteAuthPublicPath(method, path)) return false;
        bool read = method.Equals("GET", StringComparison.OrdinalIgnoreCase)
            || method.Equals("HEAD", StringComparison.OrdinalIgnoreCase);
        if (read && IsAnonymousImagePath(path)) return false;
        return !read || path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsRemoteAuthPublicPath(string method, string path) =>
        (method.Equals("POST", StringComparison.OrdinalIgnoreCase) && path.Equals("/api/remote-auth/pairing-requests", StringComparison.OrdinalIgnoreCase))
        || (method.Equals("POST", StringComparison.OrdinalIgnoreCase) && path.Equals("/api/remote-auth/token/refresh", StringComparison.OrdinalIgnoreCase))
        || path.EndsWith("/complete", StringComparison.OrdinalIgnoreCase)
            && path.Contains("/api/remote-auth/pairing-requests/", StringComparison.OrdinalIgnoreCase);

    public static bool IsRemoteAuthManagementPath(string path) =>
        path.StartsWith("/api/remote-auth/pairing-requests/pending", StringComparison.OrdinalIgnoreCase)
        || path.Contains("/api/remote-auth/pairing-requests/", StringComparison.OrdinalIgnoreCase)
            && (path.EndsWith("/approve", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith("/reject", StringComparison.OrdinalIgnoreCase))
        || path.Equals("/api/remote-auth/devices", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith("/revoke", StringComparison.OrdinalIgnoreCase)
            && path.Contains("/api/remote-auth/devices/", StringComparison.OrdinalIgnoreCase);

    public static bool IsAnonymousImagePath(string path)
    {
        string[] segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments switch
        {
            ["api", "covers", _] => true,
            ["api", "images", string movieId, "primary"] when long.TryParse(movieId, out _) => true,
            ["api", "image-assets", string imageId, "content"] when long.TryParse(imageId, out _) => true,
            ["api", "actors", string actorId, "image"] when long.TryParse(actorId, out _) => true,
            _ => false,
        };
    }
}
