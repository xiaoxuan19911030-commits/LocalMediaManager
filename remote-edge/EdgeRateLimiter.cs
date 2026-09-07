namespace LocalMediaManager.RemoteEdge;

public enum EdgeRateLimitCategory
{
    SensitiveAuth,
    GeneralApi,
    Media,
    Health
}

public sealed record EdgeRateLimitDecision(
    bool Allowed,
    EdgeRateLimitCategory Category,
    int Count,
    int Limit,
    TimeSpan Window,
    TimeSpan RetryAfter);

public sealed class EdgeRateLimiter
{
    private static readonly IReadOnlyDictionary<EdgeRateLimitCategory, RateLimitRule> Rules =
        new Dictionary<EdgeRateLimitCategory, RateLimitRule>
        {
            [EdgeRateLimitCategory.SensitiveAuth] = new(20, TimeSpan.FromMinutes(1)),
            [EdgeRateLimitCategory.GeneralApi] = new(1200, TimeSpan.FromMinutes(1)),
            [EdgeRateLimitCategory.Media] = new(6000, TimeSpan.FromMinutes(1)),
            [EdgeRateLimitCategory.Health] = new(120, TimeSpan.FromMinutes(1))
        };

    private readonly Func<DateTimeOffset> utcNow;
    private readonly Dictionary<string, RateWindow> windows = new(StringComparer.Ordinal);
    private readonly object gate = new();

    public EdgeRateLimiter(Func<DateTimeOffset>? utcNow = null) => this.utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);

    public EdgeRateLimitDecision TryEnter(string clientAddress, string? path)
    {
        EdgeRateLimitCategory category = Classify(path);
        RateLimitRule rule = Rules[category];
        string client = string.IsNullOrWhiteSpace(clientAddress) ? "unknown" : clientAddress;
        string key = $"{client}|{category}";
        lock (gate)
        {
            if (!windows.TryGetValue(key, out RateWindow? window))
            {
                window = new RateWindow(rule, utcNow());
                windows[key] = window;
            }
            return window.TryEnter(utcNow()) with { Category = category };
        }
    }

    public static EdgeRateLimitCategory Classify(string? path)
    {
        string value = path ?? string.Empty;
        if (value.Equals("/health", StringComparison.OrdinalIgnoreCase)) return EdgeRateLimitCategory.Health;
        if (value.StartsWith("/api/remote-auth/", StringComparison.OrdinalIgnoreCase)) return EdgeRateLimitCategory.SensitiveAuth;
        if (IsMediaPath(value)) return EdgeRateLimitCategory.Media;
        return EdgeRateLimitCategory.GeneralApi;
    }

    private static bool IsMediaPath(string path) =>
        path.StartsWith("/api/images/", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/api/image-assets/", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/api/resources/", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/api/covers/", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/api/actors/", StringComparison.OrdinalIgnoreCase) && path.EndsWith("/image", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/api/videos/", StringComparison.OrdinalIgnoreCase) &&
            (path.EndsWith("/stream", StringComparison.OrdinalIgnoreCase)
             || path.EndsWith("/stream-ticket", StringComparison.OrdinalIgnoreCase)
             || path.Contains("/images", StringComparison.OrdinalIgnoreCase));

    private sealed class RateWindow
    {
        private readonly RateLimitRule rule;
        private DateTimeOffset resetAt;
        private int count;

        public RateWindow(RateLimitRule rule, DateTimeOffset now)
        {
            this.rule = rule;
            resetAt = now.Add(rule.Window);
        }

        public EdgeRateLimitDecision TryEnter(DateTimeOffset now)
        {
            if (now >= resetAt)
            {
                count = 0;
                resetAt = now.Add(rule.Window);
            }
            count++;
            return new(count <= rule.Limit, default, count, rule.Limit, rule.Window, resetAt - now);
        }
    }

    private sealed record RateLimitRule(int Limit, TimeSpan Window);
}
