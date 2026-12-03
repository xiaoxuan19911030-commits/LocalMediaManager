using System.Collections.Concurrent;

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
    private static readonly RateLimitRule[] Rules =
    [
        new(20, TimeSpan.FromMinutes(1)),    // SensitiveAuth
        new(1200, TimeSpan.FromMinutes(1)),  // GeneralApi
        new(6000, TimeSpan.FromMinutes(1)),  // Media
        new(120, TimeSpan.FromMinutes(1)),   // Health
    ];

    private readonly Func<DateTimeOffset> utcNow;
    private readonly ConcurrentDictionary<(string Client, EdgeRateLimitCategory Category), RateWindow> windows = new();
    private long requestSequence;

    public EdgeRateLimiter(Func<DateTimeOffset>? utcNow = null) => this.utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);

    public EdgeRateLimitDecision TryEnter(string clientAddress, string? path)
    {
        EdgeRateLimitCategory category = Classify(path);
        RateLimitRule rule = Rules[(int)category];
        string client = string.IsNullOrWhiteSpace(clientAddress) ? "unknown" : clientAddress;
        DateTimeOffset now = utcNow();
        RateWindow window = windows.GetOrAdd((client, category), static (_, state) => new RateWindow(state.Rule, state.Now), (Rule: rule, Now: now));
        EdgeRateLimitDecision decision = window.TryEnter(now, category);

        if ((Interlocked.Increment(ref requestSequence) & 0x3FF) == 0 && windows.Count > 256)
            PruneExpired(now);

        return decision;
    }

    private void PruneExpired(DateTimeOffset now)
    {
        foreach (var pair in windows)
        {
            if (pair.Value.IsExpired(now))
                windows.TryRemove(pair.Key, out _);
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
        || path.StartsWith("/api/actors/", StringComparison.OrdinalIgnoreCase) && path.EndsWith("/image", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/api/videos/", StringComparison.OrdinalIgnoreCase) &&
            (path.EndsWith("/stream", StringComparison.OrdinalIgnoreCase)
             || path.Contains("/stream/hls/", StringComparison.OrdinalIgnoreCase)
             || path.EndsWith("/stream-ticket", StringComparison.OrdinalIgnoreCase)
             || path.Contains("/images", StringComparison.OrdinalIgnoreCase));

    private sealed class RateWindow
    {
        private readonly object windowLock = new();
        private readonly RateLimitRule rule;
        private DateTimeOffset resetAt;
        private int count;

        public RateWindow(RateLimitRule rule, DateTimeOffset now)
        {
            this.rule = rule;
            resetAt = now.Add(rule.Window);
        }

        public bool IsExpired(DateTimeOffset now)
        {
            lock (windowLock) return now >= resetAt;
        }

        public EdgeRateLimitDecision TryEnter(DateTimeOffset now, EdgeRateLimitCategory category)
        {
            lock (windowLock)
            {
                if (now >= resetAt)
                {
                    count = 0;
                    resetAt = now.Add(rule.Window);
                }
                count++;
                return new(count <= rule.Limit, category, count, rule.Limit, rule.Window, resetAt - now);
            }
        }
    }

    private sealed record RateLimitRule(int Limit, TimeSpan Window);
}
