using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace LocalMediaManager.Bridge;

public sealed record AutoProxyProbeStepDto(
    string Step,
    string Label,
    string Status,
    string Detail,
    string? ProxyUrl = null);

public sealed record AutoProxyStatusDto(
    string ProxyMode,
    string EffectiveChannel,
    string EffectiveProxyUrl,
    string Summary,
    string? DetectedLocalProxyUrl,
    bool AutoSavedToSettings,
    string CheckedAtUtc,
    IReadOnlyList<AutoProxyProbeStepDto> Steps,
    bool AllProbesFailed = false);

internal sealed record AutoProxyResolution(
    string EffectiveChannel,
    Uri? ProxyUri,
    ICredentials? Credentials,
    string? DetectedLocalProxyUrl,
    bool AutoSavedToSettings,
    bool AllProbesFailed,
    AutoProxyStatusDto Status);

internal sealed record AutoProxyProbeOutcome(bool Success, long ElapsedMs, string Detail);

/// <summary>
/// Unified 4-step automatic outbound network resolver for ProxyMode = "System" (自动):
/// 1) Direct reachability -> 2) OS / Env system proxy -> 3) Saved fallback proxy URL
/// -> 4) Scan local/host proxy ports (Layer 1: 34 well-known proxy ports; Layer 2 on Windows:
/// active loopback TCP listeners via IPGlobalProperties) and auto-fill working port.
/// Never returns the destination URI as a proxy (prevents .NET SocketsHttpHandler HTTP 400 tunnel bug).
/// </summary>
internal sealed class AutoProxyResolver
{
    public static AutoProxyResolver Shared { get; } = new();

    internal static readonly Uri PrimaryProbeUri = new("https://www.google.com/generate_204", UriKind.Absolute);
    internal static readonly Uri SecondaryProbeUri = new("https://api.github.com/", UriKind.Absolute);

    internal static readonly int[] WellKnownProxyPorts =
    [
        7897, 7890, 7891, 7892, 7893, 7898, 7899, 17890,
        10809, 10808, 10810, 10811, 2080, 2081, 12334, 20171, 20172, 20170, 3067,
        1080, 1081, 1082, 10800, 10801, 3128, 8118, 6152, 6153, 8888, 8889, 8081, 8080, 9910, 10080,
    ];

    internal static readonly int[] WellKnownSocks5Ports =
    [
        10808, 1080, 1081, 7891, 20170, 10800,
    ];

    private static readonly HashSet<int> NonProxyExcludedPorts =
    [
        135, 139, 445, 1433, 3306, 3389, 5432, 5666, 5667, 5985, 6379, 8765, 9090, 18086, 27017, 47831, 47839, 47931,
    ];

    private static readonly TimeSpan SuccessCacheTtl = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan FallbackCacheTtl = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan DirectProbeTimeout = TimeSpan.FromMilliseconds(2500);
    private static readonly TimeSpan ProxyProbeTimeout = TimeSpan.FromMilliseconds(4500);
    private static readonly TimeSpan SecondaryProbeTimeout = TimeSpan.FromMilliseconds(3500);
    private static readonly TimeSpan TcpScanTimeout = TimeSpan.FromMilliseconds(250);

    private readonly Func<CancellationToken, Task<AutoProxyProbeOutcome>> probeDirectAsync;
    private readonly Func<bool, Uri?> readSystemProxy;
    private readonly Func<Uri, ICredentials?, CancellationToken, Task<AutoProxyProbeOutcome>> probeViaProxyAsync;
    private readonly Func<IReadOnlySet<string>, CancellationToken, Task<IReadOnlyList<Uri>>> scanListeningPortsAsync;
    private readonly Func<IReadOnlySet<string>, CancellationToken, Task<IReadOnlyList<Uri>>> scanExtraNativePortsAsync;

    private readonly ConcurrentDictionary<string, CacheEntry> cache = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim singleFlight = new(1, 1);
    private readonly ConcurrentDictionary<string, byte> observedRequestLanIps = new(StringComparer.OrdinalIgnoreCase);
    private volatile string? lastRequestLanIp;
    private volatile bool lastAllProbesFailed;
    private volatile string? lastEffectiveProxyUrl;

    private sealed record CacheEntry(AutoProxyResolution Resolution, DateTimeOffset ExpiresAtUtc);

    public Func<string, CancellationToken, Task<bool>>? OnLocalProxyDetectedAsync { get; set; }

    public bool LastAllProbesFailed => lastAllProbesFailed;
    public string? LastEffectiveProxyUrl => lastEffectiveProxyUrl;

    public AutoProxyResolver()
        : this(null, null, null, null, null)
    {
    }

    internal AutoProxyResolver(
        Func<CancellationToken, Task<AutoProxyProbeOutcome>>? probeDirectAsync = null,
        Func<bool, Uri?>? readSystemProxy = null,
        Func<Uri, ICredentials?, CancellationToken, Task<AutoProxyProbeOutcome>>? probeViaProxyAsync = null,
        Func<IReadOnlySet<string>, CancellationToken, Task<IReadOnlyList<Uri>>>? scanListeningPortsAsync = null,
        Func<IReadOnlySet<string>, CancellationToken, Task<IReadOnlyList<Uri>>>? scanExtraNativePortsAsync = null)
    {
        this.probeDirectAsync = probeDirectAsync ?? DefaultProbeDirectAsync;
        this.readSystemProxy = readSystemProxy ?? DefaultReadSystemProxy;
        this.probeViaProxyAsync = probeViaProxyAsync ?? DefaultProbeViaProxyAsync;
        this.scanListeningPortsAsync = scanListeningPortsAsync ?? DefaultScanListeningPortsAsync;
        this.scanExtraNativePortsAsync = scanExtraNativePortsAsync ?? DefaultScanExtraNativePortsAsync;
    }

    public void Invalidate()
    {
        cache.Clear();
        lastAllProbesFailed = false;
        lastEffectiveProxyUrl = null;
    }

    /// <summary>
    /// Records the NAS/server's own private IPv4 address observed from incoming HTTP Host / X-Forwarded-Host
    /// headers (never public IPs or loopback) so container mode can discover a proxy running on the same NAS host.
    /// </summary>
    public void RecordRequestHost(string? host)
    {
        string trimmed = (host ?? "").Trim().Trim('[', ']');
        if (IsUsablePrivateLanIpv4(trimmed)) {
            lastRequestLanIp = trimmed;
            if (observedRequestLanIps.Count < 32)
                observedRequestLanIps[trimmed] = 1;
        }
    }

    public AutoProxyResolution ResolveSync(
        ProviderNetworkSettingsDto network,
        Uri destination,
        bool includeImageEnvFallbacks = false)
    {
        ProviderNetworkSettingsDto clean = NormalizeSafe(network);
        if (TryResolveNonAuto(clean, out AutoProxyResolution? nonAuto))
            return nonAuto!;

        string key = CacheKey(clean, includeImageEnvFallbacks);
        if (cache.TryGetValue(key, out CacheEntry? hit) && hit.ExpiresAtUtc > DateTimeOffset.UtcNow)
            return hit.Resolution;

        try {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(14));
            return Task.Run(() => ResolveAsync(clean, includeImageEnvFallbacks, forceRefresh: false, allowAutoSave: true, cts.Token), cts.Token)
                .GetAwaiter()
                .GetResult();
        } catch {
            string hint = IsContainerEnvironment()
                ? "当前无法直连外网，也未检测到可用代理。NAS/Docker 环境下请在代理工具中开启「允许局域网连接（Allow LAN）」，或在上方手动填写局域网代理地址后重试。"
                : "当前无法直连外网，也未检测到本机代理软件（Clash / v2rayN 等）。请先开启代理软件后点击「自动检测网络」，或在上方填写局域网代理地址。";
            return BuildFallbackDirect(clean, [
                new("Direct", "直连", "failed", "自动检测超时，已安全回退直连"),
            ], hint);
        }
    }

    public async Task<AutoProxyResolution> ResolveAsync(
        ProviderNetworkSettingsDto network,
        bool includeImageEnvFallbacks = false,
        bool forceRefresh = false,
        bool allowAutoSave = true,
        CancellationToken token = default)
    {
        ProviderNetworkSettingsDto clean = NormalizeSafe(network);
        if (TryResolveDirect(clean, out AutoProxyResolution? directOnly))
        {
            lastAllProbesFailed = false;
            lastEffectiveProxyUrl = null;
            return directOnly!;
        }

        string key = CacheKey(clean, includeImageEnvFallbacks);
        if (!forceRefresh && cache.TryGetValue(key, out CacheEntry? cached) && cached.ExpiresAtUtc > DateTimeOffset.UtcNow)
            return cached.Resolution;

        await singleFlight.WaitAsync(token).ConfigureAwait(false);
        try {
            if (!forceRefresh && cache.TryGetValue(key, out CacheEntry? secondCheck) && secondCheck.ExpiresAtUtc > DateTimeOffset.UtcNow)
                return secondCheck.Resolution;

            AutoProxyResolution result = TryParseManualProxy(clean, out Uri? manualUri, out ICredentials? manualCreds)
                ? await ProbeManualProxyAsync(clean, manualUri!, manualCreds, token).ConfigureAwait(false)
                : await RunAutoCascadeAsync(clean, includeImageEnvFallbacks, allowAutoSave, token).ConfigureAwait(false);
            lastAllProbesFailed = result.AllProbesFailed;
            lastEffectiveProxyUrl = result.ProxyUri is null ? null : FormatProxyDisplay(result.ProxyUri);
            TimeSpan ttl = result.AllProbesFailed ? FallbackCacheTtl : SuccessCacheTtl;
            DateTimeOffset expiresAt = DateTimeOffset.UtcNow.Add(ttl);
            var entry = new CacheEntry(result, expiresAt);
            cache[key] = entry;
            if (result.AutoSavedToSettings && !string.IsNullOrWhiteSpace(result.DetectedLocalProxyUrl))
            {
                string updatedKey = CacheKey(clean with { ProxyUrl = result.DetectedLocalProxyUrl }, includeImageEnvFallbacks);
                cache[updatedKey] = entry;
            }
            return result;
        } finally {
            singleFlight.Release();
        }
    }

    private async Task<AutoProxyResolution> RunAutoCascadeAsync(
        ProviderNetworkSettingsDto clean,
        bool includeImageEnvFallbacks,
        bool allowAutoSave,
        CancellationToken token)
    {
        var steps = new List<AutoProxyProbeStepDto>();
        var testedAuthorities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        Uri? systemProxyUri = readSystemProxy(includeImageEnvFallbacks);
        if (systemProxyUri is not null && IsSelfRelayUri(systemProxyUri))
            systemProxyUri = null;
        if (systemProxyUri is not null)
            testedAuthorities.Add(AuthorityKey(systemProxyUri));

        Uri? savedManualUri = null;
        ICredentials? savedManualCreds = null;
        if (Uri.TryCreate(clean.ProxyUrl, UriKind.Absolute, out Uri? parsedManual)
            && ProviderHttpClients.IsSupportedProxyScheme(parsedManual.Scheme)
            && !IsSelfRelayUri(parsedManual))
        {
            savedManualUri = ProviderHttpClients.NormalizeDotNetProxyUri(parsedManual);
            if (!string.IsNullOrWhiteSpace(clean.Username))
                savedManualCreds = new NetworkCredential(clean.Username, clean.Password);
        }

        bool manualDuplicatesSystem = savedManualUri is not null
            && systemProxyUri is not null
            && AuthorityKey(savedManualUri).Equals(AuthorityKey(systemProxyUri), StringComparison.OrdinalIgnoreCase);
        if (savedManualUri is not null)
            testedAuthorities.Add(AuthorityKey(savedManualUri));

        using var fallbackCts = CancellationTokenSource.CreateLinkedTokenSource(token);

        ICredentials systemCreds = manualDuplicatesSystem && savedManualCreds is not null
            ? savedManualCreds
            : CredentialCache.DefaultCredentials;
        Task<AutoProxyProbeOutcome> directTask = SafeProbeAsync(ct => probeDirectAsync(ct), token);
        Task<AutoProxyProbeOutcome>? systemTask = systemProxyUri is not null
            ? SafeProbeAsync(ct => probeViaProxyAsync(systemProxyUri, systemCreds, ct), fallbackCts.Token)
            : null;
        Task<AutoProxyProbeOutcome>? manualTask = savedManualUri is not null && !manualDuplicatesSystem
            ? SafeProbeAsync(ct => probeViaProxyAsync(savedManualUri, savedManualCreds, ct), fallbackCts.Token)
            : null;

        // Step 1: Direct
        AutoProxyProbeOutcome directOutcome = await directTask.ConfigureAwait(false);
        if (directOutcome.Success)
        {
            CancelQuietly(fallbackCts);
            steps.Add(new("Direct", "直连", "selected", $"直连外网可用（{directOutcome.ElapsedMs} ms）"));
            steps.Add(new("SystemProxy", "系统代理", "skipped", "直连已通，无需使用代理"));
            return BuildResolution(clean, "Direct", null, null, null, false, false, steps,
                $"当前自动使用：直连（外网可达，{directOutcome.ElapsedMs} ms）");
        }
        steps.Add(new("Direct", "直连", "failed", directOutcome.Detail));

        // Step 2: System / Env Proxy
        if (systemProxyUri is not null && systemTask is not null)
        {
            AutoProxyProbeOutcome systemOutcome = await systemTask.ConfigureAwait(false);
            if (systemOutcome.Success)
            {
                CancelQuietly(fallbackCts);
                string formatted = FormatProxyDisplay(systemProxyUri);
                steps.Add(new("SystemProxy", "系统代理", "selected", $"系统代理可用：{formatted}（{systemOutcome.ElapsedMs} ms）", formatted));
                return BuildResolution(clean, "SystemProxy", systemProxyUri, systemCreds, null, false, false, steps,
                    $"当前自动使用：系统代理 {formatted}（{systemOutcome.ElapsedMs} ms）");
            }
            steps.Add(new("SystemProxy", "系统代理", "failed", $"{FormatProxyDisplay(systemProxyUri)} 不可用：{systemOutcome.Detail}", FormatProxyDisplay(systemProxyUri)));
        }
        else
        {
            steps.Add(new("SystemProxy", "系统代理", "skipped", "未检测到系统或环境代理"));
        }

        // Step 3: Saved Manual Proxy URL
        if (savedManualUri is not null)
        {
            if (manualDuplicatesSystem)
            {
                steps.Add(new("SavedManual", "已填代理", "skipped", "与系统代理地址相同，已检测"));
            }
            else if (manualTask is not null)
            {
                AutoProxyProbeOutcome manualOutcome = await manualTask.ConfigureAwait(false);
                if (manualOutcome.Success)
                {
                    string formatted = FormatProxyDisplay(savedManualUri);
                    steps.Add(new("SavedManual", "已填代理", "selected", $"已填代理可用：{formatted}（{manualOutcome.ElapsedMs} ms）", formatted));
                    return BuildResolution(clean, "SavedManual", savedManualUri, savedManualCreds, null, false, false, steps,
                        $"当前自动使用：已填代理 {formatted}（{manualOutcome.ElapsedMs} ms）");
                }
                steps.Add(new("SavedManual", "已填代理", "failed", $"{FormatProxyDisplay(savedManualUri)} 不可用：{manualOutcome.Detail}", FormatProxyDisplay(savedManualUri)));
            }
        }
        else
        {
            steps.Add(new("SavedManual", "已填代理", "skipped", "尚未填写备用代理地址"));
        }

        // Step 4: Two-layer local/host proxy port discovery
        // Layer 1: expanded well-known proxy ports; Layer 2 (Windows native): active local listening TCP ports
        var allTriedPorts = new List<int>();
        AutoProxyResolution? layer1 = await ProbeCandidateBatchAsync(
            clean, scanListeningPortsAsync, testedAuthorities, allTriedPorts, allowAutoSave, steps, token).ConfigureAwait(false);
        if (layer1 is not null)
            return layer1;

        AutoProxyResolution? layer2 = await ProbeCandidateBatchAsync(
            clean, scanExtraNativePortsAsync, testedAuthorities, allTriedPorts, allowAutoSave, steps, token).ConfigureAwait(false);
        if (layer2 is not null)
            return layer2;

        if (allTriedPorts.Count > 0)
        {
            string triedSummary = string.Join(", ", allTriedPorts.Distinct().Take(12));
            steps.Add(new("LocalPortScan", "自动查找端口", "failed", $"已检测监听端口（{triedSummary}），均非可用外网 HTTP 代理"));
        }
        else
        {
            steps.Add(new("LocalPortScan", "自动查找端口", "failed", "未发现运行中的本机/宿主机 HTTP 代理端口"));
        }

        string noProxySummary = IsContainerEnvironment()
            ? "当前无法直连外网，也未检测到可用代理。NAS/Docker 环境下请先在代理工具（Clash / v2rayN 等）中开启「允许局域网连接（Allow LAN）」，再点击「自动检测网络」或在上方手动填写局域网代理地址。"
            : "当前无法直连外网，也未检测到本机代理软件（Clash / v2rayN 等）。请先开启代理软件后点击「自动检测网络」，或在上方填写局域网代理地址。";
        return BuildFallbackDirect(clean, steps, noProxySummary);
    }

    private async Task<AutoProxyResolution?> ProbeCandidateBatchAsync(
        ProviderNetworkSettingsDto clean,
        Func<IReadOnlySet<string>, CancellationToken, Task<IReadOnlyList<Uri>>> scanner,
        HashSet<string> testedAuthorities,
        List<int> allTriedPorts,
        bool allowAutoSave,
        List<AutoProxyProbeStepDto> steps,
        CancellationToken token)
    {
        IReadOnlyList<Uri> listeningCandidates = [];
        try {
            listeningCandidates = await scanner(testedAuthorities, token).ConfigureAwait(false);
        } catch {
            listeningCandidates = [];
        }

        if (listeningCandidates.Count == 0)
            return null;

        foreach (Uri candidate in listeningCandidates)
        {
            testedAuthorities.Add(AuthorityKey(candidate));
            allTriedPorts.Add(candidate.Port);
        }

        Task<(Uri Candidate, AutoProxyProbeOutcome Outcome)>[] verifyTasks = listeningCandidates
            .Select(async candidate => (candidate, await SafeProbeAsync(ct => probeViaProxyAsync(candidate, null, ct), token).ConfigureAwait(false)))
            .ToArray();
        (Uri Candidate, AutoProxyProbeOutcome Outcome)[] verified = await Task.WhenAll(verifyTasks).ConfigureAwait(false);

        (Uri Candidate, AutoProxyProbeOutcome Outcome) winner = verified.FirstOrDefault(item => item.Outcome.Success);
        if (winner.Candidate is null)
            return null;

        string detectedUrl = FormatProxyDisplay(winner.Candidate);
        bool autoSaved = false;
        if (allowAutoSave && OnLocalProxyDetectedAsync is not null)
        {
            try {
                autoSaved = await OnLocalProxyDetectedAsync(detectedUrl, token).ConfigureAwait(false);
            } catch {
                autoSaved = false;
            }
        }
        string saveHint = autoSaved ? "，已自动填入设置" : "";
        steps.Add(new("LocalPortScan", "自动查找端口", "selected",
            $"发现可用代理 {detectedUrl}（{winner.Outcome.ElapsedMs} ms）{saveHint}", detectedUrl));
        return BuildResolution(clean, "DetectedLocalPort", winner.Candidate, null, detectedUrl, autoSaved, false, steps,
            $"当前自动使用：代理 {detectedUrl}（自动发现{saveHint}，{winner.Outcome.ElapsedMs} ms）");
    }

    private static bool TryResolveDirect(ProviderNetworkSettingsDto clean, out AutoProxyResolution? result)
    {
        if (clean.ProxyMode.Equals("Direct", StringComparison.OrdinalIgnoreCase))
        {
            var steps = new AutoProxyProbeStepDto[] {
                new("Direct", "直连", "selected", "已手动选择仅直连模式"),
            };
            result = BuildResolution(clean, "Direct", null, null, null, false, false, steps, "当前模式：仅直连（不使用代理）");
            return true;
        }
        result = null;
        return false;
    }

    private static bool TryParseManualProxy(ProviderNetworkSettingsDto clean, out Uri? manualUri, out ICredentials? creds)
    {
        if (clean.ProxyMode.Equals("Manual", StringComparison.OrdinalIgnoreCase)
            && Uri.TryCreate(clean.ProxyUrl, UriKind.Absolute, out Uri? parsed)
            && ProviderHttpClients.IsSupportedProxyScheme(parsed.Scheme)
            && !IsSelfRelayUri(parsed))
        {
            manualUri = ProviderHttpClients.NormalizeDotNetProxyUri(parsed);
            creds = string.IsNullOrWhiteSpace(clean.Username)
                ? null
                : new NetworkCredential(clean.Username, clean.Password);
            return true;
        }
        manualUri = null;
        creds = null;
        return false;
    }

    private async Task<AutoProxyResolution> ProbeManualProxyAsync(
        ProviderNetworkSettingsDto clean,
        Uri manualUri,
        ICredentials? creds,
        CancellationToken token)
    {
        string formatted = FormatProxyDisplay(manualUri);
        AutoProxyProbeOutcome outcome = await SafeProbeAsync(ct => probeViaProxyAsync(manualUri, creds, ct), token).ConfigureAwait(false);
        if (outcome.Success)
        {
            var steps = new AutoProxyProbeStepDto[] {
                new("SavedManual", "手动代理", "selected", $"手动代理 {formatted} 探测可用（{outcome.ElapsedMs} ms）", formatted),
            };
            return BuildResolution(clean, "ManualProxy", manualUri, creds, null, false, allProbesFailed: false, steps,
                $"当前模式：仅手动代理 {formatted}（探测可用，{outcome.ElapsedMs} ms）");
        }

        string reason = string.IsNullOrWhiteSpace(outcome.Detail) ? "连接失败，请检查地址、端口或认证凭据" : outcome.Detail;
        var failedSteps = new AutoProxyProbeStepDto[] {
            new("SavedManual", "手动代理", "failed", $"{formatted} 不可用：{reason}", formatted),
        };
        return BuildResolution(clean, "ManualProxy", manualUri, creds, null, false, allProbesFailed: true, failedSteps,
            $"手动代理 {formatted} 不可用：{reason}");
    }

    private static bool TryResolveNonAuto(ProviderNetworkSettingsDto clean, out AutoProxyResolution? result)
    {
        if (TryResolveDirect(clean, out result))
            return true;

        if (TryParseManualProxy(clean, out Uri? manualUri, out ICredentials? creds))
        {
            string formatted = FormatProxyDisplay(manualUri!);
            var steps = new AutoProxyProbeStepDto[] {
                new("SavedManual", "手动代理", "selected", $"已手动指定代理 {formatted}", formatted),
            };
            result = BuildResolution(clean, "ManualProxy", manualUri, creds, null, false, false, steps, $"当前模式：仅手动代理 {formatted}");
            return true;
        }

        result = null;
        return false;
    }

    private static AutoProxyResolution BuildFallbackDirect(
        ProviderNetworkSettingsDto clean,
        IReadOnlyList<AutoProxyProbeStepDto> steps,
        string summary) =>
        BuildResolution(clean, "Direct", null, null, null, false, allProbesFailed: true, steps, summary);

    private static AutoProxyResolution BuildResolution(
        ProviderNetworkSettingsDto clean,
        string effectiveChannel,
        Uri? proxyUri,
        ICredentials? credentials,
        string? detectedLocalProxyUrl,
        bool autoSaved,
        bool allProbesFailed,
        IReadOnlyList<AutoProxyProbeStepDto> steps,
        string summary)
    {
        string formatted = proxyUri is null ? "" : FormatProxyDisplay(proxyUri);
        var status = new AutoProxyStatusDto(
            clean.ProxyMode,
            effectiveChannel,
            formatted,
            summary,
            detectedLocalProxyUrl,
            autoSaved,
            DateTimeOffset.UtcNow.ToString("O"),
            steps,
            allProbesFailed);
        return new AutoProxyResolution(effectiveChannel, proxyUri, credentials, detectedLocalProxyUrl, autoSaved, allProbesFailed, status);
    }

    private static async Task<AutoProxyProbeOutcome> DefaultProbeDirectAsync(CancellationToken token) =>
        await ProbeHttpReachabilityAsync(proxyUri: null, credentials: null, DirectProbeTimeout, token).ConfigureAwait(false);

    private static async Task<AutoProxyProbeOutcome> DefaultProbeViaProxyAsync(
        Uri proxyUri, ICredentials? credentials, CancellationToken token) =>
        await ProbeHttpReachabilityAsync(proxyUri, credentials, ProxyProbeTimeout, token).ConfigureAwait(false);

    private static async Task<AutoProxyProbeOutcome> ProbeHttpReachabilityAsync(
        Uri? proxyUri, ICredentials? credentials, TimeSpan primaryTimeout, CancellationToken token)
    {
        var watch = Stopwatch.StartNew();
        using var handler = new SocketsHttpHandler {
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = proxyUri is null ? TimeSpan.FromMilliseconds(2000) : TimeSpan.FromMilliseconds(3000),
            UseProxy = proxyUri is not null,
            Proxy = proxyUri is not null
                ? new PublicResourceProxy(proxyUri) { Credentials = credentials }
                : null,
        };
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"LocalMediaManager/{ProductVersion.Current}");

        string primaryFailure = "连接超时";
        bool shouldTrySecondary = false;
        try
        {
            using var primaryCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            primaryCts.CancelAfter(primaryTimeout);
            using var req = new HttpRequestMessage(HttpMethod.Get, PrimaryProbeUri);
            using HttpResponseMessage resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, primaryCts.Token).ConfigureAwait(false);
            // PrimaryProbeUri is Google's /generate_204 endpoint: require exact 204 NoContent
            // (and verify empty content length when present) so ordinary LAN web servers returning
            // HTTP 200 HTML for any path are never misclassified as working proxies.
            if (resp.StatusCode == HttpStatusCode.NoContent
                && (resp.Content.Headers.ContentLength is null or 0))
                return new(true, watch.ElapsedMilliseconds, "HTTP 204");
            if (resp.StatusCode == HttpStatusCode.ProxyAuthenticationRequired)
                return new(false, watch.ElapsedMilliseconds, "代理认证失败（HTTP 407），请检查代理用户名和密码。");
            primaryFailure = $"返回非预期状态 HTTP {(int)resp.StatusCode}";
            shouldTrySecondary = true;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            primaryFailure = proxyUri is not null ? "代理连接超时，请检查代理节点状态" : "连接超时";
            shouldTrySecondary = proxyUri is not null;
        }
        catch (Exception error) when (error is HttpRequestException or SocketException or IOException)
        {
            primaryFailure = BridgeErrorText.DescribeProxyOrNetworkError(error, viaProxy: proxyUri is not null);
            bool fatalProxyError = error is SocketException { SocketErrorCode: SocketError.ConnectionRefused or SocketError.NetworkUnreachable or SocketError.HostUnreachable }
                || error.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused or SocketError.NetworkUnreachable or SocketError.HostUnreachable }
                || primaryFailure.Contains("认证失败", StringComparison.Ordinal)
                || primaryFailure.Contains("拒绝连接", StringComparison.Ordinal)
                || primaryFailure.Contains("不可达", StringComparison.Ordinal);
            // Only retry secondary over a configured proxy (e.g. node blocks Google specifically), not on local refused/unreachable/auth failures
            shouldTrySecondary = proxyUri is not null && !fatalProxyError;
        }

        if (!shouldTrySecondary || token.IsCancellationRequested)
            return new(false, watch.ElapsedMilliseconds, primaryFailure);

        // Independent timeout budget for secondary probe (GitHub API) so a slow or Google-blocked proxy still verifies
        try
        {
            using var secondaryCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            secondaryCts.CancelAfter(SecondaryProbeTimeout);
            using var fallbackReq = new HttpRequestMessage(HttpMethod.Head, SecondaryProbeUri);
            using HttpResponseMessage resp = await client.SendAsync(fallbackReq, HttpCompletionOption.ResponseHeadersRead, secondaryCts.Token).ConfigureAwait(false);
            if ((int)resp.StatusCode < 500 && resp.Headers.Contains("X-GitHub-Request-Id"))
                return new(true, watch.ElapsedMilliseconds, $"HTTP {(int)resp.StatusCode}");
            return new(false, watch.ElapsedMilliseconds, $"返回非预期状态 HTTP {(int)resp.StatusCode}");
        }
        catch
        {
            return new(false, watch.ElapsedMilliseconds, primaryFailure);
        }
    }

    internal static Uri? DefaultReadSystemProxy(bool includeImageEnvFallbacks)
    {
        Uri? envProxy = ProviderHttpClients.ResolveProxyUri(explicitProxyUrl: null, includeImageEnvFallbacks: includeImageEnvFallbacks);
        if (envProxy is not null && !IsSelfRelayUri(envProxy))
            return envProxy;

        try
        {
            IWebProxy system = WebRequest.GetSystemWebProxy();
            if (system.IsBypassed(PrimaryProbeUri)) return null;
            Uri? candidate = system.GetProxy(PrimaryProbeUri);
            if (candidate is null || !ProviderHttpClients.IsSupportedProxyScheme(candidate.Scheme)) return null;
            candidate = ProviderHttpClients.NormalizeDotNetProxyUri(candidate);
            if (Uri.Compare(candidate, PrimaryProbeUri, UriComponents.AbsoluteUri, UriFormat.SafeUnescaped, StringComparison.OrdinalIgnoreCase) == 0)
                return null;
            return IsSelfRelayUri(candidate) ? null : candidate;
        }
        catch
        {
            return null;
        }
    }

    private async Task<IReadOnlyList<Uri>> DefaultScanListeningPortsAsync(
        IReadOnlySet<string> excludedAuthorities, CancellationToken token)
    {
        var hosts = new List<string> { "127.0.0.1" };
        var seenResolvedIps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "127.0.0.1" };

        if (IsContainerEnvironment())
        {
            // 1. NAS host's own private LAN IP (observed from incoming HTTP Host / X-Forwarded-Host)
            string? lanIp = lastRequestLanIp;
            if (!string.IsNullOrWhiteSpace(lanIp) && seenResolvedIps.Add(lanIp))
                hosts.Add(lanIp);

            // 2. host.docker.internal (resolved via extra_hosts: host-gateway)
            string? dockerHostIp = await TryResolveFirstIpv4Async("host.docker.internal", token).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(dockerHostIp) && seenResolvedIps.Add(dockerHostIp))
                hosts.Add("host.docker.internal");

            // 3. Container Linux default gateway IP from /proc/net/route (Docker host bridge IP)
            string? gatewayIp = ReadLinuxDefaultGatewayIp();
            if (!string.IsNullOrWhiteSpace(gatewayIp) && seenResolvedIps.Add(gatewayIp))
                hosts.Add(gatewayIp);
        }

        int relayPort = LocalProxyRelayService.ActiveListeningPort;
        var candidates = new List<Uri>();
        foreach (string host in hosts)
        {
            foreach (int port in WellKnownProxyPorts)
            {
                if (port is 47831 or LocalProxyRelayService.DefaultPort || (relayPort > 0 && port == relayPort))
                    continue;
                var uri = new Uri($"http://{host}:{port}", UriKind.Absolute);
                if (excludedAuthorities.Contains(AuthorityKey(uri)))
                    continue;
                candidates.Add(uri);
            }
        }

        Task<(Uri Uri, bool Open)>[] checks = candidates
            .Select(async uri => (uri, await IsTcpPortOpenAsync(uri.Host, uri.Port, token).ConfigureAwait(false)))
            .ToArray();
        (Uri Uri, bool Open)[] results = await Task.WhenAll(checks).ConfigureAwait(false);
        var openUris = new List<Uri>();
        foreach ((Uri uri, bool open) in results)
        {
            if (!open) continue;
            openUris.Add(uri);
            if (Array.IndexOf(WellKnownSocks5Ports, uri.Port) >= 0)
            {
                var socksUri = new Uri($"socks5://{uri.Host}:{uri.Port}", UriKind.Absolute);
                if (!excludedAuthorities.Contains(AuthorityKey(socksUri)))
                    openUris.Add(socksUri);
            }
        }
        return openUris;
    }

    private static Task<IReadOnlyList<Uri>> DefaultScanExtraNativePortsAsync(
        IReadOnlySet<string> excludedAuthorities, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows() || IsContainerEnvironment())
            return Task.FromResult<IReadOnlyList<Uri>>([]);

        int relayPort = LocalProxyRelayService.ActiveListeningPort;
        var extra = new List<Uri>();
        try
        {
            IPEndPoint[] listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
            var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (IPEndPoint ep in listeners
                .Where(ep => ep.AddressFamily == AddressFamily.InterNetwork
                    && ep.Port is >= 1024 and < 49152
                    && (IPAddress.IsLoopback(ep.Address) || ep.Address.Equals(IPAddress.Any) || IsUsablePrivateLanIpv4(ep.Address.ToString())))
                .OrderBy(ep => IPAddress.IsLoopback(ep.Address) || ep.Address.Equals(IPAddress.Any) ? 0 : 1)
                .ThenBy(ep => ep.Port))
            {
                int port = ep.Port;
                if (NonProxyExcludedPorts.Contains(port) || (relayPort > 0 && port == relayPort) || port == 47831)
                    continue;
                bool isLoopbackOrAny = IPAddress.IsLoopback(ep.Address) || ep.Address.Equals(IPAddress.Any);
                // On private LAN-bound listeners, only probe well-known proxy ports so generic
                // web UIs (e.g. 8080/8443/9000) are not probed or mistaken for proxies.
                if (!isLoopbackOrAny && Array.IndexOf(WellKnownProxyPorts, port) < 0 && Array.IndexOf(WellKnownSocks5Ports, port) < 0)
                    continue;
                if (!isLoopbackOrAny && port == 8080)
                    continue;
                string host = isLoopbackOrAny
                    ? "127.0.0.1"
                    : ep.Address.ToString();
                var uri = new Uri($"http://{host}:{port}", UriKind.Absolute);
                if (!seenTargets.Add(AuthorityKey(uri)) || excludedAuthorities.Contains(AuthorityKey(uri)))
                    continue;
                extra.Add(uri);
                if (extra.Count >= 12) break;
            }
        }
        catch { }
        return Task.FromResult<IReadOnlyList<Uri>>(extra);
    }

    internal static string? ReadLinuxDefaultGatewayIp(string routePath = "/proc/net/route")
    {
        try
        {
            if (!File.Exists(routePath)) return null;
            foreach (string line in File.ReadLines(routePath).Skip(1))
            {
                string[] cols = line.Split(['\t', ' '], StringSplitOptions.RemoveEmptyEntries);
                if (cols.Length < 3) continue;
                if (!string.Equals(cols[1], "00000000", StringComparison.OrdinalIgnoreCase)) continue;
                if (uint.TryParse(cols[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint raw) && raw != 0)
                {
                    var ip = new IPAddress(BitConverter.GetBytes(raw));
                    string text = ip.ToString();
                    if (IsUsablePrivateLanIpv4(text)) return text;
                }
            }
        }
        catch { }
        return null;
    }

    internal static bool IsUsablePrivateLanIpv4(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (!IPAddress.TryParse(value.Trim(), out IPAddress? ip) || ip.AddressFamily != AddressFamily.InterNetwork)
            return false;
        byte[] b = ip.GetAddressBytes();
        if (b[0] == 10) return true;
        if (b[0] == 172 && b[1] is >= 16 and <= 31) return true;
        if (b[0] == 192 && b[1] == 168) return true;
        return false;
    }

    private static async Task<bool> IsTcpPortOpenAsync(string host, int port, CancellationToken token)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(TcpScanTimeout);
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, cts.Token).ConfigureAwait(false);
            return client.Connected;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<string?> TryResolveFirstIpv4Async(string host, CancellationToken token)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(TimeSpan.FromMilliseconds(200));
        try
        {
            IPAddress[] ips = await Dns.GetHostAddressesAsync(host, cts.Token).ConfigureAwait(false);
            return ips.FirstOrDefault(ip => ip.AddressFamily == AddressFamily.InterNetwork)?.ToString();
        }
        catch
        {
            return null;
        }
    }

    internal static bool IsContainerEnvironment() =>
        string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Environment.GetEnvironmentVariable("LMM_IN_DOCKER"), "true", StringComparison.OrdinalIgnoreCase)
        || File.Exists("/.dockerenv");

    private static readonly Lazy<HashSet<string>> LocalInterfaceAddresses = new(() =>
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "127.0.0.1", "::1", "localhost", "host.docker.internal", "0.0.0.0",
        };
        try {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces()) {
                foreach (UnicastIPAddressInformation uni in nic.GetIPProperties().UnicastAddresses) {
                    IPAddress ip = uni.Address.IsIPv4MappedToIPv6 ? uni.Address.MapToIPv4() : uni.Address;
                    set.Add(ip.ToString());
                }
            }
        } catch { }
        return set;
    });

    private static readonly ConcurrentDictionary<string, (bool IsSelf, long ExpiresAtTicks)> DnsSelfRelayCache = new(StringComparer.OrdinalIgnoreCase);

    internal static bool IsSelfRelayHost(string? host)
    {
        string trimmed = (host ?? "").Trim().Trim('[', ']');
        if (string.IsNullOrEmpty(trimmed)) return false;
        if (LocalInterfaceAddresses.Value.Contains(trimmed)) return true;
        if (Shared.observedRequestLanIps.ContainsKey(trimmed)) return true;
        string? observedLan = Shared.lastRequestLanIp;
        if (!string.IsNullOrWhiteSpace(observedLan) && trimmed.Equals(observedLan, StringComparison.OrdinalIgnoreCase))
            return true;

        // If host is a hostname (e.g. nas.local or machine name), resolve DNS once (cached 60s)
        // and check if any resolved IP belongs to this host's local NICs or loopback.
        if (IPAddress.TryParse(trimmed, out IPAddress? parsedIp)) {
            if (parsedIp.IsIPv4MappedToIPv6) parsedIp = parsedIp.MapToIPv4();
            return IPAddress.IsLoopback(parsedIp)
                || LocalInterfaceAddresses.Value.Contains(parsedIp.ToString())
                || Shared.observedRequestLanIps.ContainsKey(parsedIp.ToString());
        }
        long now = DateTimeOffset.UtcNow.UtcTicks;
        if (DnsSelfRelayCache.TryGetValue(trimmed, out var cached) && cached.ExpiresAtTicks > now)
            return cached.IsSelf;
        bool resolvedSelf = false;
        try {
            if (trimmed.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)
                || trimmed.Equals($"{Environment.MachineName}.local", StringComparison.OrdinalIgnoreCase)) {
                resolvedSelf = true;
            } else {
                foreach (IPAddress ip in Dns.GetHostAddresses(trimmed)) {
                    IPAddress norm = ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
                    if (IPAddress.IsLoopback(norm)
                        || LocalInterfaceAddresses.Value.Contains(norm.ToString())
                        || Shared.observedRequestLanIps.ContainsKey(norm.ToString())) {
                        resolvedSelf = true;
                        break;
                    }
                }
            }
        } catch { }
        if (DnsSelfRelayCache.Count >= 128) DnsSelfRelayCache.Clear();
        DnsSelfRelayCache[trimmed] = (resolvedSelf, now + TimeSpan.FromSeconds(60).Ticks);
        return resolvedSelf;
    }

    internal static bool IsSelfRelayUri(Uri proxyUri)
    {
        int activePort = LocalProxyRelayService.ActiveListeningPort;
        bool portMatches = proxyUri.Port == LocalProxyRelayService.DefaultPort
            || (activePort > 0 && proxyUri.Port == activePort);
        if (!portMatches) return false;
        return IsSelfRelayHost(proxyUri.Host);
    }

    private static async Task<AutoProxyProbeOutcome> SafeProbeAsync(
        Func<CancellationToken, Task<AutoProxyProbeOutcome>> probe, CancellationToken token)
    {
        try {
            return await probe(token).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            return new(false, 0, "已取消");
        } catch (Exception error) {
            return new(false, 0, error.Message);
        }
    }

    private static void CancelQuietly(CancellationTokenSource cts)
    {
        try { cts.Cancel(); } catch { }
    }

    private static ProviderNetworkSettingsDto NormalizeSafe(ProviderNetworkSettingsDto? network)
    {
        try {
            return MetadataProviderSettingsService.NormalizeNetwork(network ?? ProviderNetworkSettingsDto.Default);
        } catch {
            return ProviderNetworkSettingsDto.Default;
        }
    }

    private string CacheKey(ProviderNetworkSettingsDto clean, bool includeImageEnvFallbacks)
    {
        string sysProxy = string.Empty;
        try {
            Uri? sys = readSystemProxy(includeImageEnvFallbacks);
            if (sys is not null && !IsSelfRelayUri(sys)) sysProxy = AuthorityKey(sys);
        } catch { }
        string pwdHash = string.IsNullOrEmpty(clean.Password)
            ? string.Empty
            : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(clean.Password)));
        return $"{clean.ProxyMode}|{clean.ProxyUrl}|{clean.Username}|{pwdHash}|{includeImageEnvFallbacks}|{sysProxy}";
    }

    private static string AuthorityKey(Uri uri) =>
        $"{uri.Scheme.ToLowerInvariant()}://{uri.Host.Trim('[', ']').ToLowerInvariant()}:{uri.Port}";

    internal static string FormatProxyDisplay(Uri uri)
    {
        Uri sanitized = ProviderHttpClients.StripUriCredentials(uri);
        return sanitized.GetLeftPart(UriPartial.Authority);
    }
}
