using System.Collections.Concurrent;

namespace LocalMediaManager.Bridge;

public sealed record ProviderDiagnosticResult(string Provider, bool Reachable, string Scope, string Recommendation,
    string Message, string TestedAt, long ElapsedMilliseconds, string Status = "Unavailable",
    string? LastSuccessfulAt = null);

public sealed class ProviderDiagnosticsService(
    MetadataProviderSettingsService settings,
    MetaTubeProvider metaTube,
    JavBusProvider javBus,
    AmaneActorProfileProvider? amaneActors = null,
    bool enableNetworkFiltering = true,
    ProviderManager? providerManager = null,
    AmaneProvider? amaneMovie = null) : BackgroundService
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(10);
    private readonly ConcurrentDictionary<string, ProviderDiagnosticResult> cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ProviderCooldownState> cooldowns = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, TimeoutWindowState> timeoutWindows = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim refreshLock = new(1, 1);
    private DateTimeOffset refreshedAt = DateTimeOffset.MinValue;
    private sealed record ProviderCooldownState(int ConsecutiveQuarantines, DateTimeOffset QuarantinedUntil);
    private sealed record TimeoutWindowState(int Count, DateTimeOffset WindowStart);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await RefreshAsync(stoppingToken); }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception error) { Console.Error.WriteLine($"Provider diagnostics startup probe failed: {error.Message}"); }

        using var timer = new PeriodicTimer(CacheTtl);
        while (await timer.WaitForNextTickAsync(stoppingToken)) {
            try { await SqlitePriority.WaitForBackgroundTurnAsync(stoppingToken); await RefreshAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error) { Console.Error.WriteLine($"Provider diagnostics refresh failed: {error.Message}"); }
        }
    }

    public async Task<IReadOnlyList<ProviderDiagnosticResult>> ProbeAsync(CancellationToken cancellationToken)
    {
        await RefreshAsync(cancellationToken, force: true);
        return Snapshot();
    }

    public async Task<MetadataProviderContext> FilterMovieProvidersAsync(MetadataProviderContext context, CancellationToken cancellationToken)
    {
        if (!enableNetworkFiltering)
            return context;

        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (cache.IsEmpty && cooldowns.IsEmpty)
            await RefreshAsync(cancellationToken, force: false);
        else if (refreshedAt != DateTimeOffset.MinValue && now - refreshedAt > CacheTtl)
            // Stale-while-revalidate: avoid stalling all active sync workers on refreshLock every 10 minutes.
            _ = Task.Run(async () => {
                try { await RefreshAsync(CancellationToken.None, force: false); }
                catch { }
            });

        bool allowed(string provider, bool configured)
        {
            if (!configured) return false;
            if (!cache.TryGetValue(provider, out ProviderDiagnosticResult? result) || result.Reachable) return true;
            // Allow half-open retry once per-provider exponential cooldown expires so healthy peers never mask recovery.
            if (cooldowns.TryGetValue(provider, out ProviderCooldownState? state) && now >= state.QuarantinedUntil)
                return true;
            return false;
        }

        if (context.ProviderLog is not null) {
            foreach ((string name, bool configured) in new[] {
                         ("Amane", context.Amane.Enabled),
                         ("MetaTube", context.MetaTube.Enabled), ("JavBus", context.JavBus.Enabled) }) {
                if (configured && !allowed(name, true)
                    && (string.IsNullOrWhiteSpace(context.PreferredSource)
                        || context.PreferredSource.Equals(name, StringComparison.OrdinalIgnoreCase))
                    && cache.TryGetValue(name, out ProviderDiagnosticResult? result))
                    await context.ProviderLog(name, $"来源健康检查未通过（{result.Status}），本次跳过；其他已启用来源继续查询。", cancellationToken);
            }
        }

        return context with {
            MdcNg = context.MdcNg with { Enabled = false },
            Amane = context.Amane with { Enabled = allowed("Amane", context.Amane.Enabled) },
            MetaTube = context.MetaTube with { Enabled = allowed("MetaTube", context.MetaTube.Enabled) },
            JavBus = context.JavBus with { Enabled = allowed("JavBus", context.JavBus.Enabled) },
        };
    }

    public Task ReportRuntimeFailureAsync(string provider, Exception error, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!ShouldQuarantineRuntimeFailure(error)) return Task.CompletedTask;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        ProviderFailureCategory category = ProviderFailureClassifier.Classify(error);
        // Require >= 3 consecutive timeouts within 60s before quarantining a whole provider;
        // an isolated single slow movie must not block 30-300 healthy movies.
        if (category == ProviderFailureCategory.Timeout)
        {
            TimeoutWindowState nextWindow = timeoutWindows.AddOrUpdate(
                provider,
                _ => new(1, now),
                (_, existing) => now - existing.WindowStart > TimeSpan.FromSeconds(60)
                    ? new(1, now)
                    : new(existing.Count + 1, existing.WindowStart));
            if (nextWindow.Count < 3) return Task.CompletedTask;
            timeoutWindows.TryRemove(provider, out _);
        }
        string message = error.Message;
        string status = ReadinessStatus(new(false, provider, message, 0));
        ProviderDiagnosticResult previous = cache.TryGetValue(provider, out ProviderDiagnosticResult? current)
            ? current
            : new(provider, false, "运行时请求", "当前会话将跳过该来源", message, now.ToString("O"), 0);
        int level = cooldowns.TryGetValue(provider, out ProviderCooldownState? existingCooldown)
            ? Math.Min(existingCooldown.ConsecutiveQuarantines + 1, 4) : 1;
        TimeSpan backoff = status switch {
            "AuthenticationRequired" or "ConfigurationError" => TimeSpan.FromMinutes(10),
            "RateLimited" => TimeSpan.FromSeconds(Math.Min(600, 120 * level)),
            _ => level switch { 1 => TimeSpan.FromSeconds(60), 2 => TimeSpan.FromSeconds(180), _ => TimeSpan.FromMinutes(10) },
        };
        cooldowns[provider] = new(level, now + backoff);
        cache[provider] = previous with {
            Reachable = false,
            Status = status,
            Recommendation = status == "RateLimited" ? "来源正在限速；将在冷却后自动重试或手动重新检测" : "运行时请求失败；将在短时冷却后自动恢复探测",
            Message = message,
            TestedAt = now.ToString("O"),
        };
        providerManager?.ReportHealth(provider, ToEngineStatus(status));
        return Task.CompletedTask;
    }

    internal static bool ShouldQuarantineRuntimeFailure(Exception error)
    {
        string message = error.Message;
        if (message.Contains("path mapping", StringComparison.OrdinalIgnoreCase)
            || message.Contains("media file", StringComparison.OrdinalIgnoreCase)) return false;
        ProviderFailureCategory category = ProviderFailureClassifier.Classify(error);
        if (category == ProviderFailureCategory.Network)
            return error is HttpRequestException or System.Net.Sockets.SocketException;
        if (category == ProviderFailureCategory.Configuration)
            return message.Contains("invalid URL", StringComparison.OrdinalIgnoreCase)
                || message.Contains("invalid URI", StringComparison.OrdinalIgnoreCase)
                || message.Contains("base URL", StringComparison.OrdinalIgnoreCase)
                || message.Contains("配置错误", StringComparison.OrdinalIgnoreCase);
        return category is ProviderFailureCategory.Authentication or ProviderFailureCategory.RateLimited
            or ProviderFailureCategory.Cloudflare
            || (category == ProviderFailureCategory.Timeout
                && error is (HttpRequestException or TaskCanceledException));
    }

    public Task ReportRuntimeSuccessAsync(string provider, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string now = DateTimeOffset.UtcNow.ToString("O");
        ProviderDiagnosticResult current = cache.TryGetValue(provider, out ProviderDiagnosticResult? existing)
            ? existing
            : new(provider, true, "运行时请求", "当前无需处理", "运行时请求成功", now, 0);
        cache[provider] = current with {
            Reachable = true,
            Status = provider.Equals("MDC-NG", StringComparison.OrdinalIgnoreCase) ? "Partial" : "Available",
            Recommendation = provider.Equals("MDC-NG", StringComparison.OrdinalIgnoreCase)
                ? "API 可达；MDC-NG 仅对已验证路径映射的在线媒体启用"
                : "当前无需处理",
            TestedAt = now,
            LastSuccessfulAt = now,
        };
        cooldowns.TryRemove(provider, out _);
        timeoutWindows.TryRemove(provider, out _);
        providerManager?.ReportHealth(provider, provider.Equals("MDC-NG", StringComparison.OrdinalIgnoreCase)
            ? ProviderHealthStatus.Partial : ProviderHealthStatus.Available);
        return Task.CompletedTask;
    }

    private IReadOnlyList<ProviderDiagnosticResult> Snapshot()
    {
        string[] order = ["Amane", "MetaTube", "JavBus"];
        return order.Where(cache.ContainsKey).Select(provider => cache[provider]).ToArray();
    }

    private async Task RefreshAsync(CancellationToken cancellationToken, bool force = false)
    {
        await refreshLock.WaitAsync(cancellationToken);
        try {
            if (!force && !cache.IsEmpty && DateTimeOffset.UtcNow - refreshedAt < TimeSpan.FromSeconds(30))
                return;

            MetadataProviderContext context = await settings.ReadAllContextAsync(cancellationToken);

            var probes = new List<(string Scope, Func<Task<ProviderConnectionResult>> Run)>();
            if (context.MetaTube.Enabled)
                probes.Add(("影片搜索 / 演员 / 标签 / 图片", () => metaTube.TestConnectionAsync(context, cancellationToken)));
            else
                cache.TryRemove("MetaTube", out _);
            if (context.JavBus.Enabled)
                probes.Add(("影片标题 / 演员 / 导演 / 系列 / 标签 / 封面", () => javBus.TestConnectionAsync(context, cancellationToken)));
            else
                cache.TryRemove("JavBus", out _);
            cache.TryRemove("MDC-NG", out _);
            if (amaneMovie is not null && context.Amane.Enabled) {
                probes.Add(("Amane 影片资料 / 图片", () => amaneMovie.TestConnectionAsync(context, cancellationToken)));
            } else if (amaneActors is not null && context.Amane.Enabled) {
                var actorSettings = new WebMetadataSettingsDto(true, 1, context.Amane.BaseUrl, Math.Min(context.Amane.TimeoutSeconds, 35),
                    0, context.Amane.ApiToken, context.Amane.DownloadImages, context.Amane.FillMissingOnly);
                probes.Add(("Amane 演员资料 / 别名 / 头像", () => amaneActors.TestConnectionAsync(actorSettings, cancellationToken)));
            } else {
                cache.TryRemove("Amane", out _);
            }

            ProviderDiagnosticResult[] results = await Task.WhenAll(probes.Select(async probe => {
                ProviderConnectionResult result;
                try { result = await probe.Run(); }
                catch (Exception error) when (error is not OperationCanceledException || !cancellationToken.IsCancellationRequested) {
                    result = new(false, ProviderNameFromScope(probe.Scope), $"Probe failed: {error.Message}", 0);
                }
                return ToDiagnostic(probe.Scope, result);
            }));

            foreach (ProviderDiagnosticResult result in results) {
                cache[result.Provider] = result;
                if (result.Reachable) cooldowns.TryRemove(result.Provider, out _);
            }
            refreshedAt = DateTimeOffset.UtcNow;
        } finally {
            refreshLock.Release();
        }
    }

    private ProviderDiagnosticResult ToDiagnostic(string scope, ProviderConnectionResult result)
    {
        string status = ReadinessStatus(result);
        string? lastSuccess = result.Success
            ? DateTimeOffset.UtcNow.ToString("O")
            : cache.TryGetValue(result.Provider, out ProviderDiagnosticResult? previous) ? previous.LastSuccessfulAt : null;
        string recommendation = status switch {
            "Available" => "当前无需处理",
            "Partial" => "API 可达；MDC-NG 仅对已验证路径映射的在线媒体启用",
            "AuthenticationRequired" => "需要更新认证信息；同步会暂时跳过该来源",
            "RateLimited" => "来源正在限速；稍后重试，本次会话不重复请求",
            "ConfigurationError" => "检查 Provider 地址和配置",
            _ => "当前不可用；正式同步会暂时跳过该来源",
        };
        providerManager?.ReportHealth(result.Provider, ToEngineStatus(status));
        return new(result.Provider, result.Success, scope, recommendation, result.Message,
            DateTimeOffset.UtcNow.ToString("O"), result.ElapsedMilliseconds, status, lastSuccess);
    }

    internal static string ReadinessStatus(ProviderConnectionResult result)
    {
        if (result.Success)
            return result.Provider.Equals("MDC-NG", StringComparison.OrdinalIgnoreCase) ? "Partial" : "Available";
        if (result.Message.Contains("401", StringComparison.OrdinalIgnoreCase)
            || result.Message.Contains("403", StringComparison.OrdinalIgnoreCase)
            || result.Message.Contains("login", StringComparison.OrdinalIgnoreCase)) return "AuthenticationRequired";
        if (result.Message.Contains("429", StringComparison.OrdinalIgnoreCase)
            || result.Message.Contains("rate", StringComparison.OrdinalIgnoreCase)) return "RateLimited";
        if (result.Message.Contains("invalid URL", StringComparison.OrdinalIgnoreCase)
            || result.Message.Contains("invalid URI", StringComparison.OrdinalIgnoreCase)
            || result.Message.Contains("URL 无效", StringComparison.OrdinalIgnoreCase)
            || result.Message.Contains("URL 未配置", StringComparison.OrdinalIgnoreCase)
            || result.Message.Contains("配置错误", StringComparison.OrdinalIgnoreCase)) return "ConfigurationError";
        return "Unavailable";
    }

    private static string ProviderNameFromScope(string scope) =>
        scope.Contains("Amane", StringComparison.OrdinalIgnoreCase) ? "Amane"
        : scope.Contains("预览图", StringComparison.OrdinalIgnoreCase) ? "MDC-NG"
        : scope.Contains("导演", StringComparison.OrdinalIgnoreCase) ? "JavBus"
        : "MetaTube";

    private static ProviderHealthStatus ToEngineStatus(string status) => status switch {
        "Available" => ProviderHealthStatus.Available,
        "Partial" => ProviderHealthStatus.Partial,
        "AuthenticationRequired" => ProviderHealthStatus.AuthenticationRequired,
        "RateLimited" => ProviderHealthStatus.RateLimited,
        "ConfigurationError" or "PathMappingMissing" => ProviderHealthStatus.ConfigurationError,
        "ParserBroken" => ProviderHealthStatus.ParserBroken,
        "Unsupported" => ProviderHealthStatus.Unsupported,
        _ => ProviderHealthStatus.Offline,
    };
}
