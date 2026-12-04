using System.Net;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record AmaneCookieSyncResult(
    bool Attempted,
    bool Succeeded,
    IReadOnlyList<string> SyncedSites,
    IReadOnlyList<string> InvalidSites,
    string? Message);

public sealed record AmaneRemoteCookieStatusDto(
    bool Reachable,
    bool JavDb,
    bool JavBus,
    bool JavLibrary,
    bool Dmm,
    bool Fc2,
    string? Message = null);

public sealed record AmaneDeepSyncSnapshot(
    string BaseUrl,
    Dictionary<string, string[]> ContentRoutes,
    double NetworkTimeout,
    int NetworkMaxRetries,
    string CapturedAt);

public static class AmaneCookieParser
{
    public static (bool Valid, Dictionary<string, string> Cookies) Parse(string? raw)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        string text = (raw ?? "").Trim();
        if (string.IsNullOrEmpty(text))
            return (true, result);

        if (text.StartsWith("cookie:", StringComparison.OrdinalIgnoreCase))
            text = text[7..].TrimStart();
        if (string.IsNullOrEmpty(text))
            return (true, result);

        string[] segments = text.Split([';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string segment in segments) {
            if (string.IsNullOrWhiteSpace(segment)) continue;
            int eq = segment.IndexOf('=');
            if (eq <= 0) continue;
            string name = segment[..eq].Trim();
            if (string.IsNullOrEmpty(name) || name.Any(ch => char.IsWhiteSpace(ch) || char.IsControl(ch)))
                continue;
            string value = segment[(eq + 1)..].Trim();
            result[name] = value;
        }
        return result.Count > 0 ? (true, result) : (false, result);
    }
}

public sealed class AmaneConfigSyncService(
    string databasePath,
    IHttpClientFactory httpClients,
    MetadataProviderSettingsService settingsService)
{
    internal const string SnapshotAppSettingKey = "metadata.amane.deepSyncRestoreSnapshot";
    private const double DeepSyncRequestTimeoutSeconds = 25;
    private const int DeepSyncMaxRetries = 1;

    private static readonly (string Key, string Label, Func<AmaneSiteCookiesDto, string> Read)[] SupportedSites = [
        ("javdb", "JavDB", static c => c.JavDb),
        ("javbus", "JavBus", static c => c.JavBus),
        ("javlibrary", "JavLibrary", static c => c.JavLibrary),
        ("dmm", "DMM", static c => c.Dmm),
        ("fc2", "FC2", static c => c.Fc2),
    ];

    private static readonly IReadOnlyDictionary<string, string[]> DeepRouteCatalog =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
            ["censored"] = ["dmm", "javdb", "javbus", "jav321", "javlibrary", "avbase", "freejavbt", "airav", "xcity", "mgstage", "official", "prestige", "faleno", "dahlia", "giga", "r18dev"],
            ["fc2"] = ["javdb", "fc2", "fc2club", "freejavbt", "airav", "fc2ppvdb"],
            ["uncensored"] = ["javdb", "javbus", "freejavbt", "1pondo", "caribbeancom", "10musume", "pacopacomama", "muramura", "h4610", "c0930", "h0930", "heyzo", "kin8", "avsox"],
            ["amateur"] = ["mgstage", "dmm", "javdb", "javbus", "jav321", "avbase", "freejavbt", "airav", "official"],
            ["chinese"] = ["iqqtv", "javdb", "airav", "freejavbt"],
            ["western"] = ["theporndb", "javdb", "freejavbt"],
            ["hentai"] = ["getchu", "dmm", "javdb", "freejavbt"],
        };

    private static readonly HashSet<string> TailFallbackSites = new(StringComparer.OrdinalIgnoreCase) {
        "fc2ppvdb", "avsox",
    };

    private readonly SemaphoreSlim gate = new(1, 1);
    private int activeDeepSyncCount;
    private AmaneDeepSyncSnapshot? activeSnapshot;

    public static IReadOnlyList<string> SupportedSiteKeys => SupportedSites.Select(static s => s.Key).ToArray();

    public static string SiteLabel(string key) =>
        SupportedSites.FirstOrDefault(s => s.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Label ?? key;

    public async Task<AmaneRemoteCookieStatusDto> ReadRemoteCookieStatusAsync(
        AmaneSettingsDto amane, ProviderNetworkSettingsDto network, CancellationToken token = default)
    {
        if (!amane.Enabled || string.IsNullOrWhiteSpace(amane.BaseUrl) || string.IsNullOrWhiteSpace(amane.ApiToken))
            return new(false, false, false, false, false, false, "Amane 尚未启用或未配置地址与 Token。");
        try {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));
            using HttpClient client = CreateClient(amane, network, 10);
            var api = new AmaneApiClient(client, amane.BaseUrl, amane.ApiToken);
            JsonElement config = await api.GetConfigAsync(timeoutCts.Token);
            if (!TryGetProperty(config, "scraping", out JsonElement scraping)
                || !TryGetProperty(scraping, "site_config", out JsonElement siteConfig)
                || siteConfig.ValueKind != JsonValueKind.Object) {
                return new(true, false, false, false, false, false, "Amane 未返回 site_config 结构。");
            }
            return new(
                true,
                HasRemoteCookie(siteConfig, "javdb"),
                HasRemoteCookie(siteConfig, "javbus"),
                HasRemoteCookie(siteConfig, "javlibrary"),
                HasRemoteCookie(siteConfig, "dmm"),
                HasRemoteCookie(siteConfig, "fc2"));
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
            throw;
        } catch (Exception error) {
            return new(false, false, false, false, false, false, SafeErrorSummary(error, amane.ApiToken, []));
        }
    }

    public async Task<AmaneCookieSyncResult> SyncSiteCookiesAsync(
        AmaneSettingsDto amane,
        ProviderNetworkSettingsDto network,
        IReadOnlyCollection<string> targetSiteKeys,
        CancellationToken token = default)
    {
        if (targetSiteKeys.Count == 0)
            return new(false, true, [], [], null);
        if (!amane.Enabled || string.IsNullOrWhiteSpace(amane.BaseUrl) || string.IsNullOrWhiteSpace(amane.ApiToken))
            return new(false, false, [], [], "Amane 尚未启用或未填写服务地址 / API Token，Cookie 仅保存在本地。");

        AmaneSiteCookiesDto cookies = MetadataProviderSettingsService.NormalizeAmaneCookies(amane.SiteCookies);
        var sitePatch = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        var syncedLabels = new List<string>();
        var invalidLabels = new List<string>();
        var rawSecrets = new List<string>();

        foreach ((string key, string label, Func<AmaneSiteCookiesDto, string> read) in SupportedSites) {
            if (!targetSiteKeys.Contains(key, StringComparer.OrdinalIgnoreCase)) continue;
            string raw = read(cookies);
            if (!string.IsNullOrWhiteSpace(raw)) rawSecrets.Add(raw);
            (bool valid, Dictionary<string, string> parsed) = AmaneCookieParser.Parse(raw);
            if (!valid) {
                invalidLabels.Add(label);
                continue;
            }
            foreach ((string ck, string cv) in parsed) {
                rawSecrets.Add($"{ck}={cv}");
                if (cv.Length >= 4) rawSecrets.Add(cv);
            }
            sitePatch[key] = new { cookie = parsed };
            syncedLabels.Add(label);
        }

        if (sitePatch.Count == 0) {
            string message = invalidLabels.Count > 0
                ? $"以下 Cookie 格式无法识别，未推送到 Amane：{string.Join("、", invalidLabels)}（需为 name=value; ... 格式）。"
                : "没有可同步的站点 Cookie。";
            return new(false, invalidLabels.Count == 0, [], invalidLabels, message);
        }

        try {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));
            using HttpClient client = CreateClient(amane, network, 15);
            var api = new AmaneApiClient(client, amane.BaseUrl, amane.ApiToken);
            await api.PatchConfigAsync(new { scraping = new { site_config = sitePatch } }, timeoutCts.Token);

            string successMsg = $"已同步 {string.Join("、", syncedLabels)} Cookie 到 Amane。";
            if (invalidLabels.Count > 0)
                successMsg += $" 以下格式无效已跳过：{string.Join("、", invalidLabels)}。";
            return new(true, true, syncedLabels, invalidLabels, successMsg);
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
            throw;
        } catch (Exception error) {
            string safe = SafeErrorSummary(error, amane.ApiToken, rawSecrets);
            return new(true, false, syncedLabels, invalidLabels, $"已保存本地，但自动同步 Cookie 到 Amane 失败：{safe}");
        }
    }

    public async Task<IAsyncDisposable> EnterDeepSyncAsync(
        AmaneSettingsDto amane,
        ProviderNetworkSettingsDto network,
        Func<string, CancellationToken, Task>? log = null,
        CancellationToken token = default)
    {
        if (!amane.Enabled || string.IsNullOrWhiteSpace(amane.BaseUrl) || string.IsNullOrWhiteSpace(amane.ApiToken))
            return NoOpDisposable.Instance;

        await gate.WaitAsync(token);
        try {
            if (activeDeepSyncCount > 0) {
                activeDeepSyncCount++;
                return new DeepSyncLease(this);
            }

            string normalizedUrl = MetadataProviderSettingsService.NormalizeAmane(amane).BaseUrl;
            JsonElement config;
            try {
                using var readCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                readCts.CancelAfter(TimeSpan.FromSeconds(15));
                using HttpClient client = CreateClient(amane, network, 15);
                var api = new AmaneApiClient(client, normalizedUrl, amane.ApiToken);
                config = await api.GetConfigAsync(readCts.Token);
            } catch (OperationCanceledException) when (token.IsCancellationRequested) {
                throw;
            } catch (Exception error) {
                if (log is not null)
                    await log($"读取 Amane 当前配置失败，跳过临时全站扩展，仅按 LMM 长超时继续：{SafeErrorSummary(error, amane.ApiToken, [])}", token);
                return NoOpDisposable.Instance;
            }

            AmaneDeepSyncSnapshot? baseline = await ReadSnapshotAsync(token);
            if (baseline is null || !baseline.BaseUrl.Equals(normalizedUrl, StringComparison.OrdinalIgnoreCase)) {
                baseline = ExtractSnapshot(normalizedUrl, config);
                if (baseline is null) {
                    if (log is not null)
                        await log("Amane 配置缺少 content_routes，跳过临时全站扩展，仅按 LMM 长超时继续。", token);
                    return NoOpDisposable.Instance;
                }
                await SaveSnapshotAsync(baseline, token);
            }

            Dictionary<string, string[]> deepRoutes = BuildDeepRoutes(config, baseline.ContentRoutes);
            double deepTimeout = Math.Clamp(Math.Max(baseline.NetworkTimeout, DeepSyncRequestTimeoutSeconds), 5, 300);
            int deepMaxRetries = Math.Clamp(Math.Min(baseline.NetworkMaxRetries, DeepSyncMaxRetries), 0, 10);

            try {
                using var patchCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                patchCts.CancelAfter(TimeSpan.FromSeconds(15));
                using HttpClient client = CreateClient(amane, network, 15);
                var api = new AmaneApiClient(client, normalizedUrl, amane.ApiToken);
                await api.PatchConfigAsync(new {
                    scraping = new { content_routes = deepRoutes },
                    network = new { timeout = deepTimeout, max_retries = deepMaxRetries },
                }, patchCts.Token);
            } catch (OperationCanceledException) when (token.IsCancellationRequested) {
                throw;
            } catch (Exception error) {
                if (log is not null)
                    await log($"应用 Amane 全站深度配置失败，按原配置长超时继续：{SafeErrorSummary(error, amane.ApiToken, [])}", token);
                await DeleteSnapshotIfEqualsAsync(baseline, CancellationToken.None);
                return NoOpDisposable.Instance;
            }

            activeSnapshot = baseline;
            activeDeepSyncCount = 1;
            if (log is not null) {
                int siteTotal = deepRoutes.Values.SelectMany(static list => list).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                await log($"已临时开启 Amane 全站深度模式（覆盖 {deepRoutes.Count} 类路由 / {siteTotal} 个可用站点，单请求超时={deepTimeout:0}s，最大重试={deepMaxRetries}），结束后自动还原。", token);
            }
            return new DeepSyncLease(this);
        } finally {
            gate.Release();
        }
    }

    public async Task RestorePendingSnapshotIfAnyAsync(CancellationToken token = default)
    {
        await gate.WaitAsync(token);
        try {
            if (activeDeepSyncCount > 0) return;
            if (await HasPendingDeepRetryTasksAsync(token)) return;
            AmaneDeepSyncSnapshot? snapshot = activeSnapshot ?? await ReadSnapshotAsync(token);
            if (snapshot is null) return;
            AmaneSettingsDto amane = await settingsService.ReadAmaneAsync();
            ProviderNetworkSettingsDto network = await settingsService.ReadNetworkAsync();
            if (!amane.Enabled || string.IsNullOrWhiteSpace(amane.BaseUrl) || string.IsNullOrWhiteSpace(amane.ApiToken))
                return;
            if (!MetadataProviderSettingsService.NormalizeAmane(amane).BaseUrl.Equals(snapshot.BaseUrl, StringComparison.OrdinalIgnoreCase)) {
                await DeleteSnapshotAsync(CancellationToken.None);
                activeSnapshot = null;
                return;
            }
            if (await TryPatchSnapshotAsync(snapshot, amane, network)) {
                activeSnapshot = null;
                await DeleteSnapshotAsync(CancellationToken.None);
            }
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
        } catch (Exception error) {
            Console.Error.WriteLine($"Amane deep-sync snapshot recovery skipped: {error.Message}");
        } finally {
            gate.Release();
        }
    }

    internal static Dictionary<string, string[]> BuildDeepRoutes(
        JsonElement config,
        IReadOnlyDictionary<string, string[]> currentRoutes)
    {
        var availableSites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool thePornDbReady = false;
        if (TryGetProperty(config, "scraping", out JsonElement scraping)
            && TryGetProperty(scraping, "site_config", out JsonElement siteConfig)
            && siteConfig.ValueKind == JsonValueKind.Object) {
            foreach (JsonProperty entry in siteConfig.EnumerateObject()) {
                availableSites.Add(entry.Name);
                if (entry.Name.Equals("theporndb", StringComparison.OrdinalIgnoreCase)
                    && entry.Value.ValueKind == JsonValueKind.Object
                    && TryGetProperty(entry.Value, "api_token", out JsonElement apiToken)
                    && apiToken.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(apiToken.GetString())) {
                    thePornDbReady = true;
                }
            }
        }

        bool r18Ready = false;
        if (TryGetProperty(config, "r18", out JsonElement r18) && r18.ValueKind == JsonValueKind.Object) {
            foreach (JsonProperty prop in r18.EnumerateObject()) {
                if (prop.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(prop.Value.GetString())) {
                    r18Ready = true;
                    break;
                }
            }
        }

        bool CanIncludeSite(string site) {
            if (availableSites.Count > 0 && !availableSites.Contains(site)) return false;
            if (site.Equals("theporndb", StringComparison.OrdinalIgnoreCase)) return thePornDbReady;
            if (site.Equals("r18dev", StringComparison.OrdinalIgnoreCase)) return r18Ready;
            return true;
        }

        var result = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach ((string category, string[] existing) in currentRoutes) {
            var primary = new List<string>();
            var tail = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AppendSite(string site) {
                if (string.IsNullOrWhiteSpace(site) || !CanIncludeSite(site) || !seen.Add(site)) return;
                if (TailFallbackSites.Contains(site)) tail.Add(site);
                else primary.Add(site);
            }

            foreach (string site in existing) AppendSite(site);
            if (DeepRouteCatalog.TryGetValue(category, out string[]? extras)) {
                foreach (string site in extras) AppendSite(site);
            }

            primary.AddRange(tail);
            result[category] = primary.Count > 0 ? primary.ToArray() : existing;
        }
        return result;
    }

    private async Task ReleaseDeepSyncLeaseAsync()
    {
        await gate.WaitAsync();
        try {
            if (activeDeepSyncCount > 0) activeDeepSyncCount--;
            if (activeDeepSyncCount > 0) return;
            if (await HasPendingDeepRetryTasksAsync(CancellationToken.None)) return;
            AmaneDeepSyncSnapshot? snapshot = activeSnapshot ?? await ReadSnapshotAsync(CancellationToken.None);
            if (snapshot is null) return;
            AmaneSettingsDto amane = await settingsService.ReadAmaneAsync();
            ProviderNetworkSettingsDto network = await settingsService.ReadNetworkAsync();
            if (await TryPatchSnapshotAsync(snapshot, amane, network)) {
                activeSnapshot = null;
                await DeleteSnapshotAsync(CancellationToken.None);
            }
        } catch (Exception error) {
            Console.Error.WriteLine($"Amane deep-sync restore skipped: {error.Message}");
        } finally {
            gate.Release();
        }
    }

    private async Task<bool> TryPatchSnapshotAsync(
        AmaneDeepSyncSnapshot snapshot, AmaneSettingsDto amane, ProviderNetworkSettingsDto network)
    {
        if (!amane.Enabled || string.IsNullOrWhiteSpace(amane.BaseUrl) || string.IsNullOrWhiteSpace(amane.ApiToken))
            return false;
        try {
            using var restoreCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using HttpClient client = CreateClient(amane, network, 15);
            var api = new AmaneApiClient(client, snapshot.BaseUrl, amane.ApiToken);
            await api.PatchConfigAsync(new {
                scraping = new { content_routes = snapshot.ContentRoutes },
                network = new { timeout = snapshot.NetworkTimeout, max_retries = snapshot.NetworkMaxRetries },
            }, restoreCts.Token);
            return true;
        } catch (Exception error) {
            Console.Error.WriteLine($"Amane deep-sync restore failed: {SafeErrorSummary(error, amane.ApiToken, [])}");
            return false;
        }
    }

    private static AmaneDeepSyncSnapshot? ExtractSnapshot(string baseUrl, JsonElement config)
    {
        if (!TryGetProperty(config, "scraping", out JsonElement scraping)
            || !TryGetProperty(scraping, "content_routes", out JsonElement routesEl)
            || routesEl.ValueKind != JsonValueKind.Object)
            return null;

        var routes = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (JsonProperty entry in routesEl.EnumerateObject()) {
            if (entry.Value.ValueKind != JsonValueKind.Array) continue;
            routes[entry.Name] = entry.Value.EnumerateArray()
                .Where(static item => item.ValueKind == JsonValueKind.String)
                .Select(static item => item.GetString()!)
                .Where(static item => !string.IsNullOrWhiteSpace(item))
                .ToArray();
        }
        if (routes.Count == 0) return null;

        double timeout = 10;
        int maxRetries = 2;
        if (TryGetProperty(config, "network", out JsonElement network) && network.ValueKind == JsonValueKind.Object) {
            if (TryGetProperty(network, "timeout", out JsonElement timeoutEl) && timeoutEl.ValueKind == JsonValueKind.Number && timeoutEl.TryGetDouble(out double parsedTimeout))
                timeout = Math.Clamp(parsedTimeout, 5, 300);
            if (TryGetProperty(network, "max_retries", out JsonElement retryEl) && retryEl.ValueKind == JsonValueKind.Number && retryEl.TryGetInt32(out int parsedRetries))
                maxRetries = Math.Clamp(parsedRetries, 0, 10);
        }
        return new(baseUrl, routes, timeout, maxRetries, DateTimeOffset.UtcNow.ToString("O"));
    }

    private async Task<bool> HasPendingDeepRetryTasksAsync(CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(databasePath) || !File.Exists(databasePath)) return false;
        try {
            await using SqliteConnection connection = await SqlitePriority.OpenAsync(databasePath, SqliteOpenMode.ReadOnly, token);
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = """
                SELECT EXISTS(
                    SELECT 1 FROM Tasks
                     WHERE TaskType='Sync'
                       AND Status IN ('Pending','Retrying')
                       AND json_extract(PayloadJson,'$.DeepRetry')=1
                )
                """;
            object? scalar = await command.ExecuteScalarAsync(token);
            return scalar is not null and not DBNull && Convert.ToInt64(scalar) > 0;
        } catch (SqliteException) {
            return false;
        }
    }

    private async Task<AmaneDeepSyncSnapshot?> ReadSnapshotAsync(CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(databasePath) || !File.Exists(databasePath)) return null;
        try {
            await using SqliteConnection connection = await SqlitePriority.OpenAsync(databasePath, SqliteOpenMode.ReadOnly, token);
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT ValueJson FROM AppSettings WHERE Key=$key LIMIT 1";
            command.Parameters.AddWithValue("$key", SnapshotAppSettingKey);
            string? raw = (await command.ExecuteScalarAsync(token))?.ToString();
            if (string.IsNullOrWhiteSpace(raw)) return null;
            return JsonSerializer.Deserialize<AmaneDeepSyncSnapshot>(raw);
        } catch {
            return null;
        }
    }

    private async Task SaveSnapshotAsync(AmaneDeepSyncSnapshot snapshot, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(databasePath)) return;
        await SqliteBusyRetry.ExecuteAsync(async ct => {
            await using SqliteConnection connection = await SqlitePriority.OpenAsync(databasePath, SqliteOpenMode.ReadWrite, ct);
            await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(ct);
            await MetadataProviderSettingsService.StoreAsync(connection, tx, SnapshotAppSettingKey, snapshot, "json");
            await tx.CommitAsync(ct);
        }, token, maxAttempts: 4);
    }

    private async Task DeleteSnapshotIfEqualsAsync(AmaneDeepSyncSnapshot expected, CancellationToken token)
    {
        AmaneDeepSyncSnapshot? current = await ReadSnapshotAsync(token);
        if (current is not null && current.CapturedAt == expected.CapturedAt)
            await DeleteSnapshotAsync(token);
    }

    private async Task DeleteSnapshotAsync(CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(databasePath) || !File.Exists(databasePath)) return;
        try {
            await SqliteBusyRetry.ExecuteAsync(async ct => {
                await using SqliteConnection connection = await SqlitePriority.OpenAsync(databasePath, SqliteOpenMode.ReadWrite, ct);
                await using SqliteCommand command = connection.CreateCommand();
                command.CommandText = "DELETE FROM AppSettings WHERE Key=$key";
                command.Parameters.AddWithValue("$key", SnapshotAppSettingKey);
                await command.ExecuteNonQueryAsync(ct);
            }, token, maxAttempts: 4);
        } catch {
        }
    }

    private HttpClient CreateClient(AmaneSettingsDto settings, ProviderNetworkSettingsDto network, int timeoutSeconds)
    {
        ProviderNetworkSettingsDto effectiveNetwork = ProviderHttpClients.ForEndpoint(settings.BaseUrl, network);
        HttpClient client = network.ProxyMode.Equals("System", StringComparison.OrdinalIgnoreCase)
            ? httpClients.CreateClient("Amane")
            : ProviderHttpClients.Create(timeoutSeconds, effectiveNetwork);
        client.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
        return client;
    }

    private static bool HasRemoteCookie(JsonElement siteConfig, string key) =>
        TryGetProperty(siteConfig, key, out JsonElement site)
        && site.ValueKind == JsonValueKind.Object
        && TryGetProperty(site, "cookie", out JsonElement cookie)
        && cookie.ValueKind == JsonValueKind.Object
        && cookie.EnumerateObject().Any();

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out value))
            return true;
        value = default;
        return false;
    }

    private static string SafeErrorSummary(Exception error, string token, IEnumerable<string> secrets)
    {
        string raw = error is HttpRequestException http && http.StatusCode is HttpStatusCode status
            ? $"HTTP {(int)status}"
            : error is OperationCanceledException or TimeoutException ? "请求超时"
            : error.Message;
        if (!string.IsNullOrWhiteSpace(token)) raw = raw.Replace(token, "[REDACTED]", StringComparison.Ordinal);
        foreach (string secret in secrets.OrderByDescending(static s => s.Length)) {
            if (!string.IsNullOrWhiteSpace(secret))
                raw = raw.Replace(secret, "[REDACTED]", StringComparison.Ordinal);
        }
        return raw;
    }

    private sealed class DeepSyncLease(AmaneConfigSyncService owner) : IAsyncDisposable
    {
        private int disposed;
        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0)
                return new ValueTask(owner.ReleaseDeepSyncLeaseAsync());
            return ValueTask.CompletedTask;
        }
    }

    private sealed class NoOpDisposable : IAsyncDisposable
    {
        public static readonly NoOpDisposable Instance = new();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
