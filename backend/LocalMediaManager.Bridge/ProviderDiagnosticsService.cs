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
    private readonly SemaphoreSlim refreshLock = new(1, 1);
    private DateTimeOffset refreshedAt = DateTimeOffset.MinValue;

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

        if (cache.IsEmpty || DateTimeOffset.UtcNow - refreshedAt > CacheTtl)
            await RefreshAsync(cancellationToken, force: false);

        bool allowed(string provider, bool configured) =>
            configured && (!cache.TryGetValue(provider, out ProviderDiagnosticResult? result) || result.Reachable);

        if (context.ProviderLog is not null) {
            foreach ((string name, bool configured) in new[] {
                         ("Amane", context.Amane.Enabled),
                         ("MetaTube", context.MetaTube.Enabled), ("JavBus", context.JavBus.Enabled) }) {
                if (configured && (string.IsNullOrWhiteSpace(context.PreferredSource)
                        || context.PreferredSource.Equals(name, StringComparison.OrdinalIgnoreCase))
                    && cache.TryGetValue(name, out ProviderDiagnosticResult? result) && !result.Reachable)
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
        string message = error.Message;
        string status = ReadinessStatus(new(false, provider, message, 0));
        ProviderDiagnosticResult previous = cache.TryGetValue(provider, out ProviderDiagnosticResult? current)
            ? current
            : new(provider, false, "运行时请求", "当前会话将跳过该来源", message, DateTimeOffset.UtcNow.ToString("O"), 0);
        cache[provider] = previous with {
            Reachable = false,
            Status = status,
            Recommendation = status == "RateLimited" ? "来源正在限速；稍后手动重新检测" : "运行时请求失败；本次会话后续任务将跳过该来源",
            Message = message,
            TestedAt = DateTimeOffset.UtcNow.ToString("O"),
        };
        providerManager?.ReportHealth(provider, ToEngineStatus(status));
        refreshedAt = DateTimeOffset.UtcNow;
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
        providerManager?.ReportHealth(provider, provider.Equals("MDC-NG", StringComparison.OrdinalIgnoreCase)
            ? ProviderHealthStatus.Partial : ProviderHealthStatus.Available);
        refreshedAt = DateTimeOffset.UtcNow;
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

            MetadataProviderContext context = new(await settings.ReadMetaTubeAsync(), await settings.ReadJavBusAsync(), null,
                await settings.ReadDmmAsync(), await settings.ReadJavDbAsync(), await settings.ReadNetworkAsync()) {
                MdcNg = await settings.ReadMdcNgAsync(),
                Amane = await settings.ReadAmaneAsync(),
            };

            var probes = new List<(string Scope, Func<Task<ProviderConnectionResult>> Run)> {
                ("影片搜索 / 演员 / 标签 / 图片", () => metaTube.TestConnectionAsync(context, cancellationToken)),
                ("影片标题 / 演员 / 导演 / 系列 / 标签 / 封面", () => javBus.TestConnectionAsync(context, cancellationToken)),
            };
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

            foreach (ProviderDiagnosticResult result in results)
                cache[result.Provider] = result;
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
