using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record WebEnrichRequest(IReadOnlyList<long> MovieIds, bool? SkipAttempted = null);

public sealed record WebEnrichLaunchResult(int Count, IReadOnlyList<long> TaskIds, string Message, int SkippedAttempted = 0);

public enum Crawl4AiErrorKind
{
    Auth,
    QuotaExceeded,
    RateLimited,
    Network,
    InvalidResponse,
}

public sealed class Crawl4AiApiException(Crawl4AiErrorKind kind, HttpStatusCode? statusCode, string message)
    : Exception(message)
{
    public Crawl4AiErrorKind Kind { get; } = kind;
    public HttpStatusCode? StatusCode { get; } = statusCode;
}

public sealed record Crawl4AiSearchRow(string Url, string Title, string Snippet, string Source);

public sealed record Crawl4AiSearchResult(
    IReadOnlyList<Crawl4AiSearchRow> Rows,
    double? CostCredits,
    double? BalanceCredits,
    double? AllowanceLeft);

public sealed record Crawl4AiExtractedMovie(
    string? Code,
    string? Title,
    string? OriginalTitle,
    string? Description,
    string? ReleaseDate,
    int? RuntimeMinutes,
    string? Director,
    string? Studio,
    string? Publisher,
    string? Series,
    IReadOnlyList<string> Actors,
    IReadOnlyList<string> Genres,
    string? PosterUrl,
    string? FanartUrl,
    IReadOnlyList<string> PreviewUrls,
    double? CostCredits,
    double? BalanceCredits);

/// <summary>
/// Enforces Crawl4AI Cloud plan limits: max concurrency 2 and max 10 requests per sliding minute.
/// </summary>
public sealed class Crawl4AiRateLimiter(
    int maxConcurrency = 2,
    int maxRequestsPerWindow = 10,
    TimeSpan? window = null,
    Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
    Func<DateTimeOffset>? clock = null)
{
    private readonly SemaphoreSlim concurrency = new(Math.Max(1, maxConcurrency), Math.Max(1, maxConcurrency));
    private readonly int maxRequests = Math.Max(1, maxRequestsPerWindow);
    private readonly TimeSpan windowSpan = window ?? TimeSpan.FromSeconds(60);
    private readonly Func<TimeSpan, CancellationToken, Task> delay = delayAsync ?? ((d, ct) => Task.Delay(d, ct));
    private readonly Func<DateTimeOffset> utcNow = clock ?? (() => DateTimeOffset.UtcNow);
    private readonly Queue<DateTimeOffset> timestamps = new();
    private readonly object gate = new();

    public async ValueTask<IDisposable> AcquireAsync(CancellationToken cancellationToken)
    {
        await concurrency.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                TimeSpan wait = TimeSpan.Zero;
                lock (gate)
                {
                    DateTimeOffset now = utcNow();
                    while (timestamps.Count > 0 && now - timestamps.Peek() >= windowSpan)
                        timestamps.Dequeue();

                    if (timestamps.Count < maxRequests)
                    {
                        timestamps.Enqueue(now);
                        break;
                    }

                    wait = timestamps.Peek() + windowSpan - now;
                    if (wait < TimeSpan.FromMilliseconds(25))
                        wait = TimeSpan.FromMilliseconds(25);
                }

                await delay(wait, cancellationToken).ConfigureAwait(false);
            }

            return new Lease(concurrency);
        }
        catch
        {
            concurrency.Release();
            throw;
        }
    }

    private sealed class Lease(SemaphoreSlim semaphore) : IDisposable
    {
        private int released;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref released, 1) == 0)
                semaphore.Release();
        }
    }
}

public sealed class Crawl4AiClient(
    Crawl4AiRateLimiter? rateLimiter = null,
    Func<int, ProviderNetworkSettingsDto?, HttpClient>? clientFactory = null,
    Func<TimeSpan, CancellationToken, Task>? retryDelayAsync = null)
{
    public const string DefaultBaseUrl = "https://api.crawl4ai.com/";
    private readonly Crawl4AiRateLimiter limiter = rateLimiter ?? new Crawl4AiRateLimiter();
    private readonly Func<int, ProviderNetworkSettingsDto?, HttpClient> createClient =
        clientFactory ?? ((timeout, network) => ProviderHttpClients.Create(timeout, network));
    private readonly Func<TimeSpan, CancellationToken, Task> retryDelay =
        retryDelayAsync ?? ((d, ct) => Task.Delay(d, ct));

    public async Task<ProviderConnectionResult> CheckBalanceAsync(
        Crawl4AiSettingsDto settings,
        ProviderNetworkSettingsDto? network,
        CancellationToken cancellationToken)
    {
        string apiKey = (settings.ApiKey ?? "").Trim();
        if (string.IsNullOrWhiteSpace(apiKey))
            return new(false, "Crawl4AI", "请先填写 Crawl4AI API 密钥。", 0);

        Stopwatch sw = Stopwatch.StartNew();
        try
        {
            using HttpClient client = CreateConfiguredClient(Math.Clamp(settings.TimeoutSeconds, 10, 60), apiKey, network);
            using HttpResponseMessage response = await client.GetAsync("v1/billing/balance", cancellationToken).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            sw.Stop();

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return new(false, "Crawl4AI", $"Crawl4AI API 密钥无效或无权限（HTTP {(int)response.StatusCode}）。", sw.ElapsedMilliseconds);
            if (response.StatusCode == HttpStatusCode.PaymentRequired)
                return new(false, "Crawl4AI", "Crawl4AI 积分余额不足或已达套餐上限（HTTP 402）。", sw.ElapsedMilliseconds);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                return new(false, "Crawl4AI", "Crawl4AI 请求触发限流（HTTP 429），请稍后再试。", sw.ElapsedMilliseconds);
            if (!response.IsSuccessStatusCode)
                return new(false, "Crawl4AI", $"Crawl4AI 余额查询返回 HTTP {(int)response.StatusCode}。", sw.ElapsedMilliseconds);

            (double? cost, double? balance, double? allowance) = ParseUsageHeaders(response);
            using JsonDocument? doc = TryParseDocument(body);
            if (doc is not null && doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                balance ??= FirstDouble(doc.RootElement, "balance", "credits", "remaining_credits", "remaining", "credit_balance");
                allowance ??= FirstDouble(doc.RootElement, "allowance_left", "free_remaining", "monthly_remaining");
            }

            string balanceText = balance is not null
                ? $"当前可用积分：{balance.Value.ToString("0.##", CultureInfo.InvariantCulture)}"
                : allowance is not null
                    ? $"本月剩余免费额度：{allowance.Value.ToString("0.##", CultureInfo.InvariantCulture)}"
                    : "API 密钥认证成功，服务可用";
            return new(true, "Crawl4AI", $"Crawl4AI 连接正常（{balanceText}）。", sw.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            return new(false, "Crawl4AI", "连接 Crawl4AI 超时，请检查网络或代理设置。", sw.ElapsedMilliseconds);
        }
        catch (Exception error)
        {
            sw.Stop();
            return new(false, "Crawl4AI", $"连接 Crawl4AI 失败：{error.Message}", sw.ElapsedMilliseconds);
        }
    }

    public async Task<Crawl4AiSearchResult> SearchAsync(
        Crawl4AiSettingsDto settings,
        ProviderNetworkSettingsDto? network,
        string query,
        CancellationToken cancellationToken)
    {
        (string body, HttpResponseMessage response) = await SendWithRateLimitAndRetryAsync(
            settings,
            network,
            () => new HttpRequestMessage(HttpMethod.Post, "tools/search")
            {
                Content = JsonContent.Create(new { q = query }),
            },
            cancellationToken).ConfigureAwait(false);

        using (response)
        {
            (double? cost, double? balance, double? allowance) = ParseUsageHeaders(response);
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            cost ??= NestedUsageCredits(root);

            var rows = new List<Crawl4AiSearchRow>();
            if (TryGetPropertyInsensitive(root, "rows", out JsonElement rowsEl) && rowsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in rowsEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    string url = Str(item, "url") ?? "";
                    if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https"))
                        continue;
                    rows.Add(new(
                        uri.ToString(),
                        Str(item, "title") ?? "",
                        Str(item, "snippet") ?? "",
                        Str(item, "source") ?? uri.Host));
                }
            }

            return new(rows, cost, balance, allowance);
        }
    }

    public async Task<Crawl4AiExtractedMovie?> ExtractAsync(
        Crawl4AiSettingsDto settings,
        ProviderNetworkSettingsDto? network,
        string url,
        string code,
        IReadOnlyCollection<string> missingFields,
        CancellationToken cancellationToken)
    {
        string fieldsText = missingFields.Count > 0 ? string.Join(", ", missingFields) : "title, actors, genres, director, studio, series, description, release_date, runtime_minutes, poster_url, fanart_url";
        var instructionBuilder = new System.Text.StringBuilder(
            $"Extract structured adult-video catalog metadata strictly visible on this page for movie code {code}. Focus on missing fields: {fieldsText}. Never guess or fabricate fields not shown on the page. Return actors as Japanese names if visible, runtime_minutes as integer minutes, release_date as YYYY-MM-DD.");
        if (missingFields.Any(f => f.Equals("Preview", StringComparison.OrdinalIgnoreCase)))
        {
            instructionBuilder.Append(" For preview_urls, extract full-resolution sample/screenshot gallery image URLs (サンプル画像/剧照/预览图) of this movie only; strictly exclude site logos, banners, ads, avatars, UI icons, QR codes, and related-movie thumbnails; prefer original full-size image links over tiny thumbnails.");
        }
        if (missingFields.Any(f => f.Equals("Actors", StringComparison.OrdinalIgnoreCase)))
        {
            instructionBuilder.Append(" For actors, return standard Japanese actress/performer names (出演女優) only, never forum usernames or reviewer handles.");
        }
        var payload = new
        {
            url,
            instruction = instructionBuilder.ToString(),
            schema = new
            {
                type = "object",
                properties = new Dictionary<string, object>
                {
                    ["code"] = new { type = "string" },
                    ["title"] = new { type = "string" },
                    ["original_title"] = new { type = "string" },
                    ["description"] = new { type = "string" },
                    ["release_date"] = new { type = "string" },
                    ["runtime_minutes"] = new { type = "integer" },
                    ["director"] = new { type = "string" },
                    ["studio"] = new { type = "string" },
                    ["publisher"] = new { type = "string" },
                    ["series"] = new { type = "string" },
                    ["actors"] = new { type = "array", items = new { type = "string" } },
                    ["genres"] = new { type = "array", items = new { type = "string" } },
                    ["poster_url"] = new { type = "string" },
                    ["fanart_url"] = new { type = "string" },
                    ["preview_urls"] = new { type = "array", items = new { type = "string" } },
                },
            },
        };

        (string body, HttpResponseMessage response) = await SendWithRateLimitAndRetryAsync(
            settings,
            network,
            () => new HttpRequestMessage(HttpMethod.Post, "tools/extract")
            {
                Content = JsonContent.Create(payload),
            },
            cancellationToken).ConfigureAwait(false);

        using (response)
        {
            (double? cost, double? balance, _) = ParseUsageHeaders(response);
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            cost ??= NestedUsageCredits(root);

            JsonElement dataEl = default;
            if (TryGetPropertyInsensitive(root, "rows", out JsonElement rowsEl)
                && rowsEl.ValueKind == JsonValueKind.Array
                && rowsEl.GetArrayLength() > 0)
            {
                JsonElement first = rowsEl[0];
                if (first.ValueKind == JsonValueKind.Object)
                    dataEl = TryGetPropertyInsensitive(first, "data", out JsonElement nested) && nested.ValueKind == JsonValueKind.Object
                        ? nested
                        : first;
            }
            else if (TryGetPropertyInsensitive(root, "data", out JsonElement directData))
            {
                if (directData.ValueKind == JsonValueKind.Array && directData.GetArrayLength() > 0 && directData[0].ValueKind == JsonValueKind.Object)
                    dataEl = directData[0];
                else if (directData.ValueKind == JsonValueKind.Object)
                    dataEl = directData;
            }

            if (dataEl.ValueKind != JsonValueKind.Object)
                return null;

            Uri? pageUri = Uri.TryCreate(url, UriKind.Absolute, out Uri? u) ? u : null;
            return new Crawl4AiExtractedMovie(
                Str(dataEl, "code"),
                Str(dataEl, "title"),
                Str(dataEl, "original_title"),
                Str(dataEl, "description"),
                NormalizeReleaseDate(Str(dataEl, "release_date")),
                IntOrNull(dataEl, "runtime_minutes") ?? IntOrNull(dataEl, "runtime"),
                Str(dataEl, "director"),
                Str(dataEl, "studio"),
                Str(dataEl, "publisher"),
                Str(dataEl, "series"),
                StringList(dataEl, "actors"),
                StringList(dataEl, "genres"),
                ResolveHttpUrl(pageUri, Str(dataEl, "poster_url")),
                ResolveHttpUrl(pageUri, Str(dataEl, "fanart_url")),
                StringList(dataEl, "preview_urls")
                    .Select(p => ResolveHttpUrl(pageUri, p))
                    .Where(p => !string.IsNullOrWhiteSpace(p))
                    .Cast<string>()
                    .ToArray(),
                cost,
                balance);
        }
    }

    private async Task<(string Body, HttpResponseMessage Response)> SendWithRateLimitAndRetryAsync(
        Crawl4AiSettingsDto settings,
        ProviderNetworkSettingsDto? network,
        Func<HttpRequestMessage> buildRequest,
        CancellationToken cancellationToken)
    {
        string apiKey = (settings.ApiKey ?? "").Trim();
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new Crawl4AiApiException(Crawl4AiErrorKind.Auth, HttpStatusCode.Unauthorized, "Crawl4AI API 密钥未配置。");

        for (int attempt = 0; attempt < 2; attempt++)
        {
            HttpResponseMessage response;
            string body;
            using (await limiter.AcquireAsync(cancellationToken).ConfigureAwait(false))
            {
                using HttpClient client = CreateConfiguredClient(Math.Clamp(settings.TimeoutSeconds, 10, 120), apiKey, network);
                using HttpRequestMessage request = buildRequest();
                response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
                body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt == 0)
            {
                TimeSpan retryAfter = ResolveRetryAfter(response);
                response.Dispose();
                await retryDelay(retryAfter, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                HttpStatusCode code = response.StatusCode;
                response.Dispose();
                throw new Crawl4AiApiException(Crawl4AiErrorKind.Auth, code,
                    $"Crawl4AI API 密钥无效或已失效（HTTP {(int)code}），已停止本批任务。");
            }

            if (response.StatusCode == HttpStatusCode.PaymentRequired)
            {
                response.Dispose();
                string detail = ExtractQuotaReason(body);
                throw new Crawl4AiApiException(Crawl4AiErrorKind.QuotaExceeded, HttpStatusCode.PaymentRequired,
                    $"Crawl4AI 积分余额不足或已达套餐消费上限（{detail}），已停止本批任务。");
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                response.Dispose();
                throw new Crawl4AiApiException(Crawl4AiErrorKind.RateLimited, HttpStatusCode.TooManyRequests,
                    "Crawl4AI 请求触发限流（HTTP 429），请稍后重试。");
            }

            if (!response.IsSuccessStatusCode)
            {
                HttpStatusCode code = response.StatusCode;
                response.Dispose();
                throw new Crawl4AiApiException(Crawl4AiErrorKind.InvalidResponse, code,
                    $"Crawl4AI 请求失败：HTTP {(int)code}");
            }

            return (body, response);
        }

        throw new Crawl4AiApiException(Crawl4AiErrorKind.RateLimited, HttpStatusCode.TooManyRequests, "Crawl4AI 请求触发限流（HTTP 429）。");
    }

    private HttpClient CreateConfiguredClient(int timeoutSeconds, string apiKey, ProviderNetworkSettingsDto? network)
    {
        HttpClient client = createClient(timeoutSeconds, network);
        if (client.BaseAddress is null)
            client.BaseAddress = new Uri(DefaultBaseUrl);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        return client;
    }

    private static TimeSpan ResolveRetryAfter(HttpResponseMessage response)
    {
        if (response.Headers.RetryAfter?.Delta is TimeSpan delta && delta > TimeSpan.Zero)
            return delta > TimeSpan.FromSeconds(65) ? TimeSpan.FromSeconds(65) : delta;
        if (response.Headers.RetryAfter?.Date is DateTimeOffset date)
        {
            TimeSpan until = date - DateTimeOffset.UtcNow;
            if (until > TimeSpan.Zero)
                return until > TimeSpan.FromSeconds(65) ? TimeSpan.FromSeconds(65) : until;
        }
        return TimeSpan.FromSeconds(12);
    }

    private static string ExtractQuotaReason(string body)
    {
        using JsonDocument? doc = TryParseDocument(body);
        if (doc is not null && doc.RootElement.ValueKind == JsonValueKind.Object)
        {
            string? reason = Str(doc.RootElement, "code") ?? Str(doc.RootElement, "error") ?? Str(doc.RootElement, "message");
            if (!string.IsNullOrWhiteSpace(reason))
                return ProviderSecretRedactor.Redact(reason);
        }
        return "HTTP 402";
    }

    private static (double? Cost, double? Balance, double? AllowanceLeft) ParseUsageHeaders(HttpResponseMessage response)
    {
        double? HeaderDouble(string name)
        {
            if (!response.Headers.TryGetValues(name, out IEnumerable<string>? values)) return null;
            return double.TryParse(values.FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;
        }
        return (HeaderDouble("x-c4-cost"), HeaderDouble("x-c4-balance"), HeaderDouble("x-c4-allowance-left"));
    }

    private static double? NestedUsageCredits(JsonElement root)
    {
        if (TryGetPropertyInsensitive(root, "usage", out JsonElement usage) && usage.ValueKind == JsonValueKind.Object)
            return FirstDouble(usage, "credits", "cost");
        return null;
    }

    private static JsonDocument? TryParseDocument(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        try { return JsonDocument.Parse(raw); }
        catch (JsonException) { return null; }
    }

    private static double? FirstDouble(JsonElement obj, params string[] names)
    {
        foreach (string name in names)
        {
            if (!TryGetPropertyInsensitive(obj, name, out JsonElement el)) continue;
            if (el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out double d)) return d;
            if (el.ValueKind == JsonValueKind.String && double.TryParse(el.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
                return parsed;
        }
        return null;
    }

    private static int? IntOrNull(JsonElement obj, string name)
    {
        if (!TryGetPropertyInsensitive(obj, name, out JsonElement el)) return null;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int num)) return num;
        if (el.ValueKind == JsonValueKind.String && int.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            return parsed;
        return null;
    }

    private static bool TryGetPropertyInsensitive(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.TryGetProperty(name, out value)) return true;
        foreach (JsonProperty prop in obj.EnumerateObject())
        {
            if (prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    private static string? Str(JsonElement obj, string name)
    {
        if (!TryGetPropertyInsensitive(obj, name, out JsonElement el) || el.ValueKind != JsonValueKind.String)
            return null;
        string? s = el.GetString()?.Trim();
        return string.IsNullOrWhiteSpace(s) ? null : s;
    }

    private static IReadOnlyList<string> StringList(JsonElement obj, string name)
    {
        if (!TryGetPropertyInsensitive(obj, name, out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
            return [];
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonElement item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String) continue;
            string s = (item.GetString() ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(s) && seen.Add(s))
                list.Add(s);
        }
        return list;
    }

    private static string? ResolveHttpUrl(Uri? pageUri, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string trimmed = raw.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? abs) && abs.Scheme is "http" or "https")
            return abs.ToString();
        if (pageUri is not null && Uri.TryCreate(pageUri, trimmed, out Uri? rel) && rel.Scheme is "http" or "https")
            return rel.ToString();
        return null;
    }

    private static string? NormalizeReleaseDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string trimmed = raw.Trim();
        if (trimmed.Length >= 10 && DateOnly.TryParseExact(trimmed[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            return trimmed[..10];
        return trimmed;
    }
}

public sealed class Crawl4AiWebEnrichService(
    string databasePath,
    MediaStoragePathResolver pathResolver,
    MetadataProviderSettingsService settingsService,
    Crawl4AiClient client,
    MetadataWriteService metadataWrite,
    ImageDownloadService imageDownload,
    TaskLogService logs,
    IMovieNumberExtractor? movieNumberExtractor = null,
    MetadataHealthAnalysisService? healthService = null,
    DashboardSnapshotService? dashboards = null) : BackgroundService
{
    private const int WorkerConcurrency = 2;
    private readonly SemaphoreSlim wakeup = new(0, int.MaxValue);
    private readonly ConcurrentDictionary<long, CancellationTokenSource> cancellations = new();

    public bool IsExecuting(long taskId) => cancellations.ContainsKey(taskId);

    public Task<ProviderConnectionResult> TestConnectionAsync(Crawl4AiSettingsDto input, CancellationToken cancellationToken) =>
        client.CheckBalanceAsync(MetadataProviderSettingsService.NormalizeCrawl4Ai(input), null, cancellationToken);

    public async Task<ProviderConnectionResult> TestConnectionAsync(Crawl4AiSettingsDto input, ProviderNetworkSettingsDto? network, CancellationToken cancellationToken) =>
        await client.CheckBalanceAsync(MetadataProviderSettingsService.NormalizeCrawl4Ai(input), network, cancellationToken).ConfigureAwait(false);

    public async Task<WebEnrichLaunchResult> EnqueueAsync(IReadOnlyList<long> movieIds, CancellationToken cancellationToken = default, bool skipAttempted = false)
    {
        Crawl4AiSettingsDto cfg = await settingsService.ReadCrawl4AiAsync().ConfigureAwait(false);
        if (!cfg.Enabled)
            throw new ArgumentException("请先在「设置 → 插件中心 → Crawl4AI 联网补缺」开启 Crawl4AI 联网补缺。");
        if (string.IsNullOrWhiteSpace(cfg.ApiKey))
            throw new ArgumentException("请先在「设置 → 插件中心 → Crawl4AI 联网补缺」配置 Crawl4AI API 密钥。");

        long[] cleanIds = (movieIds ?? []).Where(id => id > 0).Distinct().ToArray();
        if (cleanIds.Length == 0)
            throw new ArgumentException("请选择至少 1 部需要联网补缺的影片。");
        if (!skipAttempted && cleanIds.Length > cfg.MaxBatchSize)
            throw new ArgumentException($"单批最多提交 {cfg.MaxBatchSize} 部影片（当前选择 {cleanIds.Length} 部），可在 Crawl4AI 设置中调整单批上限。");
        if (skipAttempted && cleanIds.Length > 500)
            throw new ArgumentException("单次最多选择 500 部影片进行筛选提交。");

        var taskIds = new List<long>();
        int skippedOther = 0;
        int skippedAttempted = 0;

        await SqliteBusyRetry.ExecuteAsync(async ct =>
        {
            taskIds.Clear();
            skippedOther = 0;
            skippedAttempted = 0;
            var eligible = new List<(long MovieId, string Code, string Title)>();

            await using var connection = await OpenWriteAsync().ConfigureAwait(false);
            await using var transaction = await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

            foreach (long movieId in cleanIds)
            {
                await using var movieCmd = connection.CreateCommand();
                movieCmd.Transaction = (SqliteTransaction)transaction;
                movieCmd.CommandText = "SELECT COALESCE(Code,''), COALESCE(Title,'') FROM Movies WHERE Id=$id";
                movieCmd.Parameters.AddWithValue("$id", movieId);
                await using var reader = await movieCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    skippedOther++;
                    continue;
                }
                string code = reader.GetString(0).Trim();
                string title = reader.GetString(1).Trim();
                reader.Close();

                if (string.IsNullOrWhiteSpace(JavBusCode.Normalize(code)))
                {
                    skippedOther++;
                    continue;
                }

                await using var dupCmd = connection.CreateCommand();
                dupCmd.Transaction = (SqliteTransaction)transaction;
                dupCmd.CommandText = """
                    SELECT COUNT(*) FROM Tasks
                     WHERE TaskType='WebEnrich' AND CurrentMovieId=$movie
                       AND Status IN ('Pending','Preparing','Running','FetchingMetadata','DownloadingImages','WritingMetadata','Retrying')
                    """;
                dupCmd.Parameters.AddWithValue("$movie", movieId);
                long activeCount = Convert.ToInt64(await dupCmd.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L);
                if (activeCount > 0)
                {
                    skippedOther++;
                    continue;
                }

                if (skipAttempted)
                {
                    await using var attemptedCmd = connection.CreateCommand();
                    attemptedCmd.Transaction = (SqliteTransaction)transaction;
                    attemptedCmd.CommandText = """
                        SELECT Status FROM Tasks
                         WHERE TaskType='WebEnrich' AND CurrentMovieId=$movie
                           AND Status IN ('NoResult','Completed','Failed')
                         ORDER BY Id DESC
                         LIMIT 1
                        """;
                    attemptedCmd.Parameters.AddWithValue("$movie", movieId);
                    string? latestStatus = (await attemptedCmd.ExecuteScalarAsync(ct).ConfigureAwait(false))?.ToString();
                    if (latestStatus is "NoResult" or "Completed")
                    {
                        skippedAttempted++;
                        continue;
                    }
                }

                eligible.Add((movieId, code, title));
            }

            if (eligible.Count > cfg.MaxBatchSize)
                throw new ArgumentException($"扣除已跳过的影片后仍有 {eligible.Count} 部待提交，超过单批上限 {cfg.MaxBatchSize} 部，可在 Crawl4AI 设置中调整单批上限。");

            foreach ((long movieId, string code, string title) in eligible)
            {
                string label = !string.IsNullOrWhiteSpace(code) ? code : (!string.IsNullOrWhiteSpace(title) ? title : $"#{movieId}");
                string now = Now();
                string payload = JsonSerializer.Serialize(new { MovieId = movieId, Code = code, Label = label });
                await using var insertCmd = connection.CreateCommand();
                insertCmd.Transaction = (SqliteTransaction)transaction;
                insertCmd.CommandText = """
                    INSERT INTO Tasks(TaskType,Status,Stage,Provider,Progress,TotalItems,CompletedItems,PayloadJson,CreatedAt,UpdatedAt,CurrentMovieId)
                    VALUES('WebEnrich','Pending','Pending','Crawl4AI',0,1,0,$payload,$at,$at,$movie);
                    SELECT last_insert_rowid();
                    """;
                insertCmd.Parameters.AddWithValue("$payload", payload);
                insertCmd.Parameters.AddWithValue("$at", now);
                insertCmd.Parameters.AddWithValue("$movie", movieId);
                long id = Convert.ToInt64(await insertCmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
                taskIds.Add(id);
            }

            await transaction.CommitAsync(ct).ConfigureAwait(false);
        }, cancellationToken, maxAttempts: 4).ConfigureAwait(false);

        if (taskIds.Count > 0)
            wakeup.Release();

        string msg;
        if (taskIds.Count > 0)
        {
            var skipParts = new List<string>();
            if (skippedAttempted > 0) skipParts.Add($"已查过无新增 {skippedAttempted} 部");
            if (skippedOther > 0) skipParts.Add($"无有效番号或已排队 {skippedOther} 部");
            msg = $"已提交 {taskIds.Count} 部影片的 Crawl4AI 联网补缺任务"
                + (skipParts.Count > 0 ? $"（已跳过：{string.Join("、", skipParts)}）" : "")
                + "。";
        }
        else if (skippedAttempted > 0 && skippedOther == 0)
        {
            msg = $"所选 {skippedAttempted} 部影片均已联网补缺过，已自动跳过以免重复消耗额度；如需重查请点击单行「联网补缺」。";
        }
        else if (skippedAttempted > 0)
        {
            msg = $"所选影片中 {skippedAttempted} 部已联网补缺过、{skippedOther} 部无有效番号或已在排队中，未新建联网补缺任务。";
        }
        else
        {
            msg = "所选影片已在排队中，或缺少有效标准番号，未新建联网补缺任务。";
        }
        return new(taskIds.Count, taskIds, msg, skippedAttempted);
    }

    public async Task<TaskMutationResult> CancelAsync(long taskId)
    {
        if (cancellations.TryGetValue(taskId, out CancellationTokenSource? cts))
            await cts.CancelAsync().ConfigureAwait(false);

        int updated = 0;
        string status = "";
        await SqliteBusyRetry.ExecuteAsync(async ct =>
        {
            await using var connection = await OpenWriteAsync().ConfigureAwait(false);
            await using var check = connection.CreateCommand();
            check.CommandText = "SELECT Status FROM Tasks WHERE Id=$id AND TaskType='WebEnrich'";
            check.Parameters.AddWithValue("$id", taskId);
            status = (await check.ExecuteScalarAsync(ct).ConfigureAwait(false))?.ToString() ?? "";
            if (string.IsNullOrEmpty(status))
                throw new KeyNotFoundException("联网补缺任务不存在。");

            if (status is "Completed" or "CompletedWithWarnings" or "CompletedWithErrors" or "NoResult" or "Blocked" or "Failed" or "Cancelled")
                return;

            await using var upd = connection.CreateCommand();
            upd.CommandText = """
                UPDATE Tasks
                   SET Status='Cancelled', Stage='Cancelled', CancellationRequested=1,
                       ResultSummary='用户取消', CompletedAt=$at, UpdatedAt=$at
                 WHERE Id=$id AND TaskType='WebEnrich'
                """;
            upd.Parameters.AddWithValue("$at", Now());
            upd.Parameters.AddWithValue("$id", taskId);
            updated = await upd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, CancellationToken.None, maxAttempts: 4).ConfigureAwait(false);

        if (updated > 0)
            await logs.WriteAsync(taskId, "Info", "用户已取消联网补缺任务。", CancellationToken.None).ConfigureAwait(false);

        return new(taskId, "Cancelled", updated > 0 ? "已取消联网补缺任务。" : $"任务已是终态（{status}）。");
    }

    public async Task<TaskMutationResult> RetryAsync(long taskId)
    {
        await SqliteBusyRetry.ExecuteAsync(async ct =>
        {
            await using var connection = await OpenWriteAsync().ConfigureAwait(false);
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                UPDATE Tasks
                   SET Status='Pending', Stage='Pending', Progress=0, CompletedItems=0,
                       ErrorMessage=NULL, ResultSummary=NULL, CompletedAt=NULL, CancellationRequested=0, UpdatedAt=$at
                 WHERE Id=$id AND TaskType='WebEnrich' AND Status IN ('Failed','NoResult','Blocked','Cancelled')
                """;
            cmd.Parameters.AddWithValue("$at", Now());
            cmd.Parameters.AddWithValue("$id", taskId);
            int affected = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            if (affected == 0)
                throw new InvalidOperationException("当前任务状态不允许重试或任务不存在。");
        }, CancellationToken.None, maxAttempts: 4).ConfigureAwait(false);

        wakeup.Release();
        return new(taskId, "Pending", "联网补缺任务已重新加入队列。");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RecoverInterruptedTasksAsync(stoppingToken).ConfigureAwait(false);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SqlitePriority.WaitForBackgroundTurnAsync(stoppingToken).ConfigureAwait(false);
                bool processedAny = await DrainPendingBatchAsync(stoppingToken).ConfigureAwait(false);
                if (!processedAny)
                {
                    await Task.WhenAny(
                        wakeup.WaitAsync(stoppingToken),
                        Task.Delay(TimeSpan.FromSeconds(10), stoppingToken)).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine($"Crawl4AiWebEnrichService loop error: {error.Message}");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ConfigureAwait(false);
            }
        }
    }

    internal async Task RecoverInterruptedTasksAsync(CancellationToken token)
    {
        if (!File.Exists(databasePath)) return;
        try
        {
            await SqliteBusyRetry.ExecuteAsync(async ct =>
            {
                await using var connection = await OpenWriteAsync().ConfigureAwait(false);
                await using var cmd = connection.CreateCommand();
                cmd.CommandText = """
                    UPDATE Tasks
                       SET Status=CASE WHEN CancellationRequested=1 THEN 'Cancelled' ELSE 'Failed' END,
                           Stage=CASE WHEN CancellationRequested=1 THEN 'Cancelled' ELSE 'Failed' END,
                           ResultSummary=CASE WHEN CancellationRequested=1 THEN '用户取消' ELSE '服务重启中断，可手动重试' END,
                           ErrorMessage=CASE WHEN CancellationRequested=1 THEN NULL ELSE '服务重启前联网补缺任务被中断' END,
                           CompletedAt=$at,
                           UpdatedAt=$at
                     WHERE TaskType='WebEnrich'
                       AND Status IN ('Pending','Preparing','Running','FetchingMetadata','DownloadingImages','WritingMetadata','Retrying')
                    """;
                cmd.Parameters.AddWithValue("$at", Now());
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }, token, maxAttempts: 4).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Console.Error.WriteLine($"Recover WebEnrich tasks failed: {error.Message}");
        }
    }

    private async Task<bool> DrainPendingBatchAsync(CancellationToken stoppingToken)
    {
        if (!File.Exists(databasePath)) return false;
        long[] pendingIds = await ReadPendingTaskIdsAsync(20, stoppingToken).ConfigureAwait(false);
        if (pendingIds.Length == 0) return false;

        int abortBatch = 0;
        string abortMessage = "";

        using var concurrencyGate = new SemaphoreSlim(WorkerConcurrency, WorkerConcurrency);
        Task[] workers = pendingIds.Select(async id =>
        {
            await concurrencyGate.WaitAsync(stoppingToken).ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref abortBatch) != 0)
                {
                    await FailTaskAsync(id, abortMessage, CancellationToken.None).ConfigureAwait(false);
                    return;
                }

                try
                {
                    await ProcessSingleTaskAsync(id, stoppingToken).ConfigureAwait(false);
                }
                catch (Crawl4AiApiException apiErr) when (apiErr.Kind is Crawl4AiErrorKind.QuotaExceeded or Crawl4AiErrorKind.Auth)
                {
                    Interlocked.Exchange(ref abortBatch, 1);
                    abortMessage = apiErr.Message;
                    await FailTaskAsync(id, apiErr.Message, CancellationToken.None).ConfigureAwait(false);
                }
            }
            finally
            {
                concurrencyGate.Release();
            }
        }).ToArray();

        await Task.WhenAll(workers).ConfigureAwait(false);
        if (Volatile.Read(ref abortBatch) != 0)
        {
            string cleanAbort = ProviderSecretRedactor.Redact(abortMessage);
            await SqliteBusyRetry.ExecuteAsync(async ct =>
            {
                await using var conn = await OpenWriteAsync().ConfigureAwait(false);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    UPDATE Tasks
                       SET Status='Failed', Stage='Failed', ErrorMessage=$err,
                           ResultSummary='联网补缺失败', CompletedAt=$at, UpdatedAt=$at
                     WHERE TaskType='WebEnrich' AND Status='Pending' AND COALESCE(CancellationRequested,0)=0
                    """;
                cmd.Parameters.AddWithValue("$err", cleanAbort);
                cmd.Parameters.AddWithValue("$at", Now());
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }, CancellationToken.None, maxAttempts: 4).ConfigureAwait(false);
        }
        return true;
    }

    internal async Task ProcessSingleTaskAsync(long taskId, CancellationToken stoppingToken)
    {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        cancellations[taskId] = linkedCts;
        CancellationToken ct = linkedCts.Token;

        try
        {
            if (!await TryClaimTaskAsync(taskId, ct).ConfigureAwait(false))
                return;

            Crawl4AiSettingsDto cfg = await settingsService.ReadCrawl4AiAsync().ConfigureAwait(false);
            ProviderNetworkSettingsDto network = await settingsService.ReadNetworkAsync().ConfigureAwait(false);
            if (!cfg.Enabled || string.IsNullOrWhiteSpace(cfg.ApiKey))
                throw new Crawl4AiApiException(Crawl4AiErrorKind.Auth, null, "Crawl4AI 未启用或未配置 API 密钥。");

            (SyncMovie movie, HashSet<string> requiredMissing, HashSet<string> allMissing) =
                await LoadMovieAndMissingFieldsAsync(taskId, includeImages: cfg.DownloadImages, ct).ConfigureAwait(false);
            string normalizedCode = JavBusCode.Normalize(movie.Code);
            if (string.IsNullOrWhiteSpace(normalizedCode))
            {
                await CompleteWithoutWriteAsync(taskId, "NoResult", "无标准番号，已跳过", "影片缺少有效的标准番号，无法联网检索。", ct).ConfigureAwait(false);
                return;
            }

            if (requiredMissing.Count == 0)
            {
                await CompleteWithoutWriteAsync(taskId, "Completed", "已启用检查项均无缺失，无需补缺", "当前影片在「缺少信息检查项」中已启用的项目均无缺失，已跳过联网请求以节省积分。", ct).ConfigureAwait(false);
                return;
            }

            string searchQuery = BuildSearchQuery(normalizedCode, requiredMissing);
            await logs.WriteAsync(taskId, "Info", $"开始 Crawl4AI 联网补缺：{normalizedCode}，待补字段：{FormatFieldLabels(requiredMissing)}，搜索词：{searchQuery}。", ct).ConfigureAwait(false);
            await UpdateStageAsync(taskId, "FetchingMetadata", 20, ct).ConfigureAwait(false);

            Crawl4AiSearchResult search = await client.SearchAsync(cfg, network, searchQuery, ct).ConfigureAwait(false);
            LogUsageIfAny(taskId, "搜索完成", search.CostCredits, search.BalanceCredits, search.AllowanceLeft);

            Crawl4AiSearchRow[] ranked = RankSearchRows(search.Rows, normalizedCode, requiredMissing);
            if (ranked.Length == 0)
            {
                await CompleteWithoutWriteAsync(taskId, "NoResult", "未搜索到匹配页面", $"Crawl4AI 未检索到包含 {normalizedCode} 的公开网页结果。", ct).ConfigureAwait(false);
                return;
            }

            var remainingRequired = new HashSet<string>(requiredMissing, StringComparer.OrdinalIgnoreCase);
            var totalRequiredHits = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var accumulator = new WebEnrichAccumulator();

            if (remainingRequired.Contains("Actors"))
            {
                (IReadOnlyList<string> snippetActors, string? snippetSourceUrl) = TryExtractActorsFromSnippets(ranked, normalizedCode);
                if (snippetActors.Count > 0)
                {
                    accumulator.MergeActors(snippetActors);
                    if (!string.IsNullOrWhiteSpace(snippetSourceUrl))
                        accumulator.SourceUrl ??= snippetSourceUrl;
                    totalRequiredHits.Add("Actors");
                    remainingRequired.Remove("Actors");
                    await logs.WriteAsync(
                        taskId,
                        "Info",
                        $"已从百科搜索摘要直接提取到演员：{string.Join("、", snippetActors)}（来源：{snippetSourceUrl}，免页面提取扣分）。",
                        ct).ConfigureAwait(false);
                }
            }

            const int maxExtractPages = 3;
            foreach (Crawl4AiSearchRow candidate in ranked.Take(maxExtractPages))
            {
                if (remainingRequired.Count == 0)
                    break;

                ct.ThrowIfCancellationRequested();
                await logs.WriteAsync(taskId, "Info", $"尝试从公开网页提取资料：{candidate.Url}", ct).ConfigureAwait(false);
                Crawl4AiExtractedMovie? extracted = await client.ExtractAsync(cfg, network, candidate.Url, normalizedCode, remainingRequired, ct).ConfigureAwait(false);
                if (extracted is null) continue;
                LogUsageIfAny(taskId, "页面提取", extracted.CostCredits, extracted.BalanceCredits, null);

                if (!string.IsNullOrWhiteSpace(extracted.Code) && !CodesMatch(normalizedCode, extracted.Code))
                {
                    await logs.WriteAsync(taskId, "Warning", $"页面提取番号不匹配（目标 {normalizedCode}，实际 {extracted.Code}），已丢弃：{candidate.Url}", ct).ConfigureAwait(false);
                    continue;
                }

                List<string> pageRequiredHits = MergeExtractedPage(
                    movie,
                    remainingRequired,
                    allMissing,
                    includeImages: cfg.DownloadImages,
                    extracted,
                    candidate.Url,
                    accumulator);

                if (pageRequiredHits.Count == 0)
                {
                    await logs.WriteAsync(
                        taskId,
                        "Info",
                        $"候选页未包含当前缺失字段（{FormatFieldLabels(remainingRequired)}），继续尝试下一页：{candidate.Url}",
                        ct).ConfigureAwait(false);
                    continue;
                }

                foreach (string hit in pageRequiredHits)
                {
                    totalRequiredHits.Add(hit);
                    remainingRequired.Remove(hit);
                }
                await logs.WriteAsync(
                    taskId,
                    "Info",
                    $"本页命中缺失字段：{FormatFieldLabels(pageRequiredHits)}（{candidate.Url}）。",
                    ct).ConfigureAwait(false);
            }

            if (totalRequiredHits.Count == 0)
            {
                await CompleteWithoutWriteAsync(
                    taskId,
                    "NoResult",
                    "网页中未发现可补充的缺失字段",
                    $"已检查候选页，但均未提取到当前启用检查项缺失字段（{FormatFieldLabels(requiredMissing)}）。",
                    ct).ConfigureAwait(false);
                return;
            }

            ProviderMetadata? filtered = accumulator.ToProviderMetadata(movie, requiredMissing, allMissing, cfg.DownloadImages, normalizedCode);
            if (filtered is null || !ProviderMetadataEvidence.HasUsefulMetadata(filtered))
            {
                await CompleteWithoutWriteAsync(taskId, "NoResult", "网页中未发现可补充的缺失字段", "候选网页没有包含当前缺失的字段内容。", ct).ConfigureAwait(false);
                return;
            }

            var savedImages = new List<SavedImage>();
            var createdPaths = new List<string>();
            if (cfg.DownloadImages && filtered.Images.Count > 0)
            {
                await UpdateStageAsync(taskId, "DownloadingImages", 60, ct).ConfigureAwait(false);
                var storageMovie = new MediaStorageMovie(movie.Id, normalizedCode, movie.Title);
                try
                {
                    IReadOnlyList<SavedImage> downloaded = await imageDownload.DownloadAsync(
                        pathResolver,
                        storageMovie,
                        filtered.Images,
                        cfg.TimeoutSeconds,
                        overwriteExisting: false,
                        ct,
                        options: new ImageDownloadOptions(UseKnownSourceReferer: true),
                        network: network).ConfigureAwait(false);
                    savedImages.AddRange(downloaded);
                    createdPaths.AddRange(downloaded.Where(i => i.Created).Select(i => i.Path));
                }
                catch (Exception imgErr) when (imgErr is not OperationCanceledException)
                {
                    await logs.WriteAsync(taskId, "Warning", ProviderSecretRedactor.Redact($"部分缺失图片下载失败：{imgErr.Message}"), ct).ConfigureAwait(false);
                }
            }

            bool hasTextMetadata =
                !string.IsNullOrWhiteSpace(filtered.Title)
                || !string.IsNullOrWhiteSpace(filtered.Description)
                || !string.IsNullOrWhiteSpace(filtered.ReleaseDate)
                || filtered.DurationSeconds is > 0
                || !string.IsNullOrWhiteSpace(filtered.Director)
                || !string.IsNullOrWhiteSpace(filtered.Studio)
                || !string.IsNullOrWhiteSpace(filtered.Publisher)
                || !string.IsNullOrWhiteSpace(filtered.Series)
                || filtered.Actors.Count > 0
                || filtered.Genres.Count > 0;
            if (!hasTextMetadata && savedImages.Count == 0)
            {
                await CompleteWithoutWriteAsync(taskId, "NoResult", "缺失图片下载失败，未写入资料", "找到候选图片地址但下载均失败，未写入数据库。", ct).ConfigureAwait(false);
                return;
            }

            await UpdateStageAsync(taskId, "WritingMetadata", 85, ct).ConfigureAwait(false);
            using IDisposable? permit = createdPaths.Count > 0
                ? await MediaMutationGuard.EnterAsync(databasePath, movie.Id, createdPaths, ct).ConfigureAwait(false)
                : null;

            string summary = await metadataWrite.ApplyAsync(
                taskId,
                movie,
                filtered,
                new PreparedFiles(savedImages, null, createdPaths),
                overwrite: false,
                ct,
                markScraped: false).ConfigureAwait(false);

            LibraryCacheVersion.BumpMetadata(databasePath);
            SmartOrganizationReader.Invalidate(databasePath);
            healthService?.Invalidate();
            dashboards?.Invalidate();

            await logs.WriteAsync(taskId, "Info", $"Crawl4AI 联网补缺完成：{summary}", ct).ConfigureAwait(false);
            await SqliteBusyRetry.ExecuteAsync(async token2 =>
            {
                await using var conn = await OpenWriteAsync().ConfigureAwait(false);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    UPDATE Tasks
                       SET Status='Completed', Stage='Completed', Progress=100, CompletedItems=1,
                           ResultSummary=$summary, CompletedAt=$at, UpdatedAt=$at
                     WHERE Id=$id AND Status<>'Cancelled'
                    """;
                cmd.Parameters.AddWithValue("$summary", summary);
                cmd.Parameters.AddWithValue("$at", Now());
                cmd.Parameters.AddWithValue("$id", taskId);
                await cmd.ExecuteNonQueryAsync(token2).ConfigureAwait(false);
            }, CancellationToken.None, maxAttempts: 4).ConfigureAwait(false);
            SmartOrganizationReader.Invalidate(databasePath);
        }
        catch (OperationCanceledException)
        {
            await CancelSilentAsync(taskId).ConfigureAwait(false);
        }
        catch (Crawl4AiApiException apiErr) when (apiErr.Kind is Crawl4AiErrorKind.QuotaExceeded or Crawl4AiErrorKind.Auth)
        {
            throw;
        }
        catch (Exception error)
        {
            await FailTaskAsync(taskId, error.Message, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            cancellations.TryRemove(taskId, out _);
        }
    }

    private void LogUsageIfAny(long taskId, string phase, double? cost, double? balance, double? allowance)
    {
        var parts = new List<string>();
        if (cost is not null) parts.Add($"消耗积分 {cost.Value.ToString("0.##", CultureInfo.InvariantCulture)}");
        if (balance is not null) parts.Add($"剩余积分 {balance.Value.ToString("0.##", CultureInfo.InvariantCulture)}");
        if (allowance is not null) parts.Add($"免费余量 {allowance.Value.ToString("0.##", CultureInfo.InvariantCulture)}");
        if (parts.Count > 0)
            _ = logs.EnqueueDetachedAsync(taskId, "Info", $"Crawl4AI {phase}：{string.Join("，", parts)}。");
    }

    private static readonly Regex StandardCodeSuffixPattern = new(
        @"^(\d{0,3}[A-Z]{2,8})-?0*(\d{1,7})(?:-?(?:UC|CH|LE|RE|[ZRCU]))?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex Fc2CodeSuffixPattern = new(
        @"^FC2(?:-?PPV)?-?0*(\d{4,10})(?:-?(?:UC|CH|LE|RE|[ZRCU]))?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ActressSnippetLabelPattern = new(
        @"(?:出演(?:女優|者)?|女優(?:名)?|主演|演员|出演者名|배우|Actress(?:es)?|Cast)\s*[:：]\s*([^\r\n|｜。；;【】\[\]()（）]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex CjkOrKanaPattern = new(
        @"[\u3040-\u30ff\u4e00-\u9faf]",
        RegexOptions.Compiled);

    private static readonly string[] ActressSnippetStopWords =
    [
        "不明", "なし", "未定", "素人", "その他", "詳細", "画像", "動画", "作品", "無料",
        "サンプル", "ダウンロード", "wiki", "avdbs", "演员", "女優", "出演", "品番", "発売日",
        "メーカー", "レーベル", "シリーズ", "収録時間", "レビュー", "コメント", "ほか", "他", "名",
    ];

    private static readonly string[] TrustedActressSnippetHosts =
    [
        "avdbs.com", "seesaawiki.jp", "av-wiki.net", "minnano-av.com",
        "sougouwiki.com", "avbase.net", "fc2ppvdb.com",
    ];

    private static readonly string[] StandardScraperHosts =
    [
        "dmm.co.jp", "mgstage.com", "javbus.com", "r18.dev",
    ];

    private static readonly string[] InvalidPreviewUrlTokens =
    [
        ".svg", ".ico", ".gif", "favicon", "/logo", "logo.", "banner", "avatar", "gravatar",
        "doubleclick", "googlesyndication", "/ads/", "/ad/", "adserver", "emoji", "spinner",
        "loading", "placeholder", "noimage", "no-image", "wp-includes", "1x1", "pixel.",
        "badge", "qrcode", "qr_", "share-", "button",
    ];

    internal static string FieldLabel(string field) => field switch
    {
        "Title" => MetadataHealthRules.LabelFor("title"),
        "Description" => MetadataHealthRules.LabelFor("description"),
        "ReleaseDate" => MetadataHealthRules.LabelFor("releaseDate"),
        "Duration" => MetadataHealthRules.LabelFor("duration"),
        "Director" => MetadataHealthRules.LabelFor("director"),
        "Studio" => MetadataHealthRules.LabelFor("studio"),
        "Series" => MetadataHealthRules.LabelFor("series"),
        "Actors" => MetadataHealthRules.LabelFor("actors"),
        "Genres" => MetadataHealthRules.LabelFor("officialTags"),
        "Poster" => MetadataHealthRules.LabelFor("poster"),
        "Fanart" => MetadataHealthRules.LabelFor("fanart"),
        "Preview" => MetadataHealthRules.LabelFor("preview"),
        _ => field,
    };

    internal static string FormatFieldLabels(IEnumerable<string> fields)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var labels = new List<string>();
        foreach (string f in fields)
        {
            string label = FieldLabel(f);
            if (seen.Add(label))
                labels.Add(label);
        }
        return string.Join("、", labels);
    }

    internal static string BuildSearchQuery(string normalizedCode, IReadOnlySet<string> requiredMissing)
    {
        if (requiredMissing.Count == 1 && requiredMissing.Contains("Actors"))
            return $"{normalizedCode} 女優 出演";
        if (requiredMissing.Contains("Preview") && requiredMissing.All(f => f is "Preview" or "Fanart" or "Poster"))
            return $"{normalizedCode} サンプル画像 剧照";
        if (requiredMissing.Count > 0 && requiredMissing.All(f => f is "Poster" or "Fanart"))
            return $"{normalizedCode} 封面 ジャケット";
        if (requiredMissing.Count <= 2 && requiredMissing.Contains("Actors") && !requiredMissing.Contains("Preview"))
            return $"{normalizedCode} 女優";
        return normalizedCode;
    }

    private bool CodesMatch(string expected, string actual) =>
        (movieNumberExtractor is not null && movieNumberExtractor.AreEquivalent(expected, actual, null))
        || CodesEquivalent(expected, actual);

    internal static bool CodesEquivalent(string expected, string actual)
    {
        string a = JavBusCode.Normalize(expected);
        string b = JavBusCode.Normalize(actual);
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
            return false;
        if (a.Equals(b, StringComparison.OrdinalIgnoreCase))
            return true;

        Match fc2A = Fc2CodeSuffixPattern.Match(a);
        Match fc2B = Fc2CodeSuffixPattern.Match(b);
        if (fc2A.Success && fc2B.Success)
            return fc2A.Groups[1].Value.Equals(fc2B.Groups[1].Value, StringComparison.OrdinalIgnoreCase);

        Match stdA = StandardCodeSuffixPattern.Match(a);
        Match stdB = StandardCodeSuffixPattern.Match(b);
        if (stdA.Success && stdB.Success)
        {
            return stdA.Groups[1].Value.Equals(stdB.Groups[1].Value, StringComparison.OrdinalIgnoreCase)
                && stdA.Groups[2].Value.Equals(stdB.Groups[2].Value, StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private static bool ContainsCodeToken(string text, string codeToken)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(codeToken))
            return false;
        string pattern = $@"(?<![A-Z0-9]){Regex.Escape(codeToken)}(?:-?(?:UC|CH|LE|RE|[ZRCU]))?(?![A-Z0-9])";
        return Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase);
    }

    internal static Crawl4AiSearchRow[] RankSearchRows(IReadOnlyList<Crawl4AiSearchRow> rows, string normalizedCode) =>
        RankSearchRows(rows, normalizedCode, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

    internal static Crawl4AiSearchRow[] RankSearchRows(
        IReadOnlyList<Crawl4AiSearchRow> rows,
        string normalizedCode,
        IReadOnlySet<string> requiredMissing)
    {
        string compact = normalizedCode.Replace("-", "", StringComparison.OrdinalIgnoreCase);
        bool wantsActors = requiredMissing.Contains("Actors");
        bool wantsPreview = requiredMissing.Contains("Preview");
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var scored = new List<(Crawl4AiSearchRow Row, int Score)>();
        foreach (Crawl4AiSearchRow row in rows)
        {
            string canonicalUrl = row.Url.Trim().TrimEnd('/');
            if (!seenUrls.Add(canonicalUrl))
                continue;

            string haystack = $"{row.Url} {row.Title} {row.Snippet}";
            int baseScore = 0;
            if (ContainsCodeToken(haystack, normalizedCode)) baseScore += 10;
            else if (!string.IsNullOrWhiteSpace(compact) && ContainsCodeToken(haystack, compact)) baseScore += 6;
            if (row.Url.Contains(normalizedCode, StringComparison.OrdinalIgnoreCase)) baseScore += 5;
            else if (!string.IsNullOrWhiteSpace(compact) && row.Url.Contains(compact, StringComparison.OrdinalIgnoreCase)) baseScore += 3;

            if (baseScore <= 0)
                continue;

            int domainAdjust = 0;
            string urlLower = row.Url.ToLowerInvariant();
            string host = Uri.TryCreate(row.Url, UriKind.Absolute, out Uri? uri) ? uri.Host.ToLowerInvariant() : "";
            bool isForum = urlLower.Contains("publictopic")
                || urlLower.Contains("/forum/")
                || urlLower.Contains("/bbs/")
                || urlLower.Contains("viewtopic")
                || host.Contains("reddit.com");

            if (!isForum && (host.Contains("avdbs.com") || host.Contains("seesaawiki.jp") || host.Contains("av-wiki.net") || host.Contains("minnano-av.com")))
                domainAdjust += wantsActors ? 14 : 5;
            else if (!isForum && (host.Contains("sougouwiki.com") || host.Contains("avbase.net") || host.Contains("fc2ppvdb.com") || host.Contains("jav321.com")))
                domainAdjust += wantsActors ? 12 : 5;
            else if (isForum)
                domainAdjust += wantsActors ? 1 : (wantsPreview ? -4 : 0);
            else if (StandardScraperHosts.Any(h => host.Contains(h)) || host.Contains("javlibrary.com"))
                domainAdjust -= 6;

            bool isSingleImagePage = urlLower.Contains("/cap_")
                || urlLower.Contains("/attachment/")
                || urlLower.Contains("attachment_id=")
                || urlLower.Contains("/wp-content/uploads/")
                || urlLower.EndsWith(".jpg")
                || urlLower.EndsWith(".jpeg")
                || urlLower.EndsWith(".png")
                || urlLower.EndsWith(".webp")
                || urlLower.EndsWith(".gif");
            if (isSingleImagePage)
                domainAdjust -= wantsPreview ? 10 : 8;

            scored.Add((row, baseScore + domainAdjust));
        }

        return scored
            .OrderByDescending(item => item.Score)
            .Select(item => item.Row)
            .ToArray();
    }

    internal static (IReadOnlyList<string> Actors, string? SourceUrl) TryExtractActorsFromSnippets(
        IReadOnlyList<Crawl4AiSearchRow> ranked,
        string normalizedCode)
    {
        foreach (Crawl4AiSearchRow row in ranked)
        {
            string urlLower = row.Url.ToLowerInvariant();
            if (urlLower.Contains("publictopic") || urlLower.Contains("/forum/") || urlLower.Contains("/bbs/") || urlLower.Contains("viewtopic"))
                continue;
            string host = Uri.TryCreate(row.Url, UriKind.Absolute, out Uri? uri) ? uri.Host.ToLowerInvariant() : "";
            if (!TrustedActressSnippetHosts.Any(h => host.Contains(h)))
                continue;

            string combined = $"{row.Title}\n{row.Snippet}";
            if (!ContainsCodeToken(combined, normalizedCode))
                continue;

            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in ActressSnippetLabelPattern.Matches(combined))
            {
                string segment = m.Groups[1].Value;
                foreach (string rawPart in Regex.Split(segment, @"[、,，/／・\u3000]+|\s{2,}"))
                {
                    string candidate = rawPart.Trim().Trim('.', '。', ':', '：', '-', '‐', '•', '·');
                    if (IsPlausibleActressName(candidate) && seen.Add(candidate))
                        names.Add(candidate);
                }
            }

            if (names.Count is >= 1 and <= 12)
                return (names, row.Url);
        }

        return ([], null);
    }

    private static bool IsPlausibleActressName(string candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate) || candidate.Length is < 2 or > 18)
            return false;
        if (!CjkOrKanaPattern.IsMatch(candidate))
            return false;
        if (candidate.Any(char.IsDigit))
            return false;
        if (candidate.Contains("...") || candidate.Contains('…'))
            return false;
        string lower = candidate.ToLowerInvariant();
        if (lower.Contains("http") || lower.Contains("www.") || lower.Contains(".com") || lower.Contains(".jp") || lower.Contains(".net"))
            return false;
        foreach (string stop in ActressSnippetStopWords)
        {
            if (lower.Equals(stop, StringComparison.OrdinalIgnoreCase) || lower.Contains(stop, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    internal static bool IsLikelyValidPreviewUrl(string url, string? posterUrl = null, string? fanartUrl = null)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;
        string trimmed = url.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https"))
            return false;
        if (!string.IsNullOrWhiteSpace(posterUrl) && trimmed.Equals(posterUrl.Trim(), StringComparison.OrdinalIgnoreCase))
            return false;
        if (!string.IsNullOrWhiteSpace(fanartUrl) && trimmed.Equals(fanartUrl.Trim(), StringComparison.OrdinalIgnoreCase))
            return false;

        string pathAndQuery = (uri.AbsolutePath + uri.Query).ToLowerInvariant();
        foreach (string bad in InvalidPreviewUrlTokens)
        {
            if (pathAndQuery.Contains(bad, StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    private sealed class WebEnrichAccumulator
    {
        public string? Title;
        public string? Description;
        public string? ReleaseDate;
        public int? DurationSeconds;
        public string? Director;
        public string? Studio;
        public string? Publisher;
        public string? Series;
        public string? PosterUrl;
        public string? FanartUrl;
        public string? SourceUrl;
        public List<string> Actors { get; } = [];
        public List<string> Genres { get; } = [];
        public List<string> PreviewUrls { get; } = [];

        private readonly HashSet<string> seenActors = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> seenGenres = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> seenPreviews = new(StringComparer.OrdinalIgnoreCase);

        public void MergeActors(IEnumerable<string> candidates)
        {
            foreach (string raw in candidates)
            {
                string clean = raw.Trim();
                if (!string.IsNullOrWhiteSpace(clean) && seenActors.Add(clean))
                    Actors.Add(clean);
            }
        }

        public void MergeGenres(IEnumerable<string> candidates)
        {
            foreach (string raw in candidates)
            {
                string clean = raw.Trim();
                if (!string.IsNullOrWhiteSpace(clean) && seenGenres.Add(clean))
                    Genres.Add(clean);
            }
        }

        public void MergePreviews(IEnumerable<string> candidates)
        {
            foreach (string url in candidates)
            {
                if (PreviewUrls.Count >= 8) break;
                if (seenPreviews.Add(url))
                    PreviewUrls.Add(url);
            }
        }

        public ProviderMetadata? ToProviderMetadata(
            SyncMovie movie,
            IReadOnlySet<string> requiredMissing,
            IReadOnlySet<string> allMissing,
            bool includeImages,
            string normalizedCode)
        {
            string? finalTitle = allMissing.Contains("Title") && string.IsNullOrWhiteSpace(movie.Title) ? Title : null;
            string? finalDesc = allMissing.Contains("Description") && string.IsNullOrWhiteSpace(movie.Description) ? Description : null;
            string? finalDate = allMissing.Contains("ReleaseDate") && string.IsNullOrWhiteSpace(movie.ReleaseDate) ? ReleaseDate : null;
            int? finalDuration = allMissing.Contains("Duration") && movie.DurationSeconds <= 0 ? DurationSeconds : null;
            string? finalDirector = allMissing.Contains("Director") ? Director : null;
            string? finalStudio = allMissing.Contains("Studio") ? Studio : null;
            string? finalPublisher = allMissing.Contains("Studio") ? Publisher : null;
            string? finalSeries = allMissing.Contains("Series") ? Series : null;
            IReadOnlyList<string> finalActors = allMissing.Contains("Actors") ? Actors : [];
            IReadOnlyList<string> finalGenres = allMissing.Contains("Genres") ? Genres : [];

            var images = new List<MetadataImage>();
            if (includeImages)
            {
                if (requiredMissing.Contains("Poster") && !string.IsNullOrWhiteSpace(PosterUrl))
                    images.Add(new MetadataImage("Poster", PosterUrl, "Crawl4AI"));
                if (requiredMissing.Contains("Fanart") && !string.IsNullOrWhiteSpace(FanartUrl))
                    images.Add(new MetadataImage("Fanart", FanartUrl, "Crawl4AI"));
                if (requiredMissing.Contains("Preview"))
                {
                    foreach (string previewUrl in PreviewUrls.Take(8))
                        images.Add(new MetadataImage("Preview", previewUrl, "Crawl4AI"));
                }
            }

            var fieldSources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(finalTitle)) fieldSources["Title"] = "Crawl4AI";
            if (!string.IsNullOrWhiteSpace(finalDesc)) fieldSources["Description"] = "Crawl4AI";
            if (!string.IsNullOrWhiteSpace(finalDate)) fieldSources["ReleaseDate"] = "Crawl4AI";
            if (finalDuration is > 0) fieldSources["Duration"] = "Crawl4AI";
            if (!string.IsNullOrWhiteSpace(finalDirector)) fieldSources["Director"] = "Crawl4AI";
            if (!string.IsNullOrWhiteSpace(finalStudio) || !string.IsNullOrWhiteSpace(finalPublisher)) fieldSources["Studio"] = "Crawl4AI";
            if (!string.IsNullOrWhiteSpace(finalSeries)) fieldSources["Series"] = "Crawl4AI";
            if (finalActors.Count > 0) fieldSources["Actors"] = "Crawl4AI";
            if (finalGenres.Count > 0) fieldSources["Genres"] = "Crawl4AI";
            foreach (string t in images.Select(i => i.Type).Distinct(StringComparer.OrdinalIgnoreCase))
                fieldSources[t] = "Crawl4AI";

            if (fieldSources.Count == 0)
                return null;

            return new ProviderMetadata(
                "Crawl4AI",
                normalizedCode,
                normalizedCode,
                finalTitle,
                finalDesc,
                finalDirector,
                finalStudio,
                finalPublisher,
                finalSeries,
                finalDuration,
                finalDate,
                SourceUrl,
                finalGenres,
                finalActors,
                images,
                FieldSources: fieldSources);
        }
    }

    private static List<string> MergeExtractedPage(
        SyncMovie movie,
        IReadOnlySet<string> remainingRequired,
        IReadOnlySet<string> allMissing,
        bool includeImages,
        Crawl4AiExtractedMovie extracted,
        string sourceUrl,
        WebEnrichAccumulator accumulator)
    {
        var validPreviews = extracted.PreviewUrls
            .Where(u => IsLikelyValidPreviewUrl(u, extracted.PosterUrl, extracted.FanartUrl))
            .ToArray();

        var requiredHits = new List<string>();
        if (remainingRequired.Contains("Title") && string.IsNullOrWhiteSpace(movie.Title) && !string.IsNullOrWhiteSpace(extracted.Title))
            requiredHits.Add("Title");
        if (remainingRequired.Contains("Description") && string.IsNullOrWhiteSpace(movie.Description) && !string.IsNullOrWhiteSpace(extracted.Description))
            requiredHits.Add("Description");
        if (remainingRequired.Contains("ReleaseDate") && string.IsNullOrWhiteSpace(movie.ReleaseDate) && !string.IsNullOrWhiteSpace(extracted.ReleaseDate))
            requiredHits.Add("ReleaseDate");
        if (remainingRequired.Contains("Duration") && movie.DurationSeconds <= 0 && extracted.RuntimeMinutes is > 0)
            requiredHits.Add("Duration");
        if (remainingRequired.Contains("Director") && !string.IsNullOrWhiteSpace(extracted.Director))
            requiredHits.Add("Director");
        if (remainingRequired.Contains("Studio") && (!string.IsNullOrWhiteSpace(extracted.Studio) || !string.IsNullOrWhiteSpace(extracted.Publisher)))
            requiredHits.Add("Studio");
        if (remainingRequired.Contains("Series") && !string.IsNullOrWhiteSpace(extracted.Series))
            requiredHits.Add("Series");
        if (remainingRequired.Contains("Actors") && extracted.Actors.Count > 0)
            requiredHits.Add("Actors");
        if (remainingRequired.Contains("Genres") && extracted.Genres.Count > 0)
            requiredHits.Add("Genres");
        if (includeImages)
        {
            if (remainingRequired.Contains("Poster") && !string.IsNullOrWhiteSpace(extracted.PosterUrl))
                requiredHits.Add("Poster");
            if (remainingRequired.Contains("Fanart") && !string.IsNullOrWhiteSpace(extracted.FanartUrl))
                requiredHits.Add("Fanart");
            if (remainingRequired.Contains("Preview") && validPreviews.Length > 0)
                requiredHits.Add("Preview");
        }

        if (requiredHits.Count == 0)
            return requiredHits;

        accumulator.SourceUrl ??= sourceUrl;
        if (allMissing.Contains("Title") && string.IsNullOrWhiteSpace(movie.Title) && string.IsNullOrWhiteSpace(accumulator.Title) && !string.IsNullOrWhiteSpace(extracted.Title))
            accumulator.Title = extracted.Title;
        if (allMissing.Contains("Description") && string.IsNullOrWhiteSpace(movie.Description) && string.IsNullOrWhiteSpace(accumulator.Description) && !string.IsNullOrWhiteSpace(extracted.Description))
            accumulator.Description = extracted.Description;
        if (allMissing.Contains("ReleaseDate") && string.IsNullOrWhiteSpace(movie.ReleaseDate) && string.IsNullOrWhiteSpace(accumulator.ReleaseDate) && !string.IsNullOrWhiteSpace(extracted.ReleaseDate))
            accumulator.ReleaseDate = extracted.ReleaseDate;
        if (allMissing.Contains("Duration") && movie.DurationSeconds <= 0 && accumulator.DurationSeconds is null && extracted.RuntimeMinutes is > 0)
            accumulator.DurationSeconds = extracted.RuntimeMinutes.Value * 60;
        if (allMissing.Contains("Director") && string.IsNullOrWhiteSpace(accumulator.Director) && !string.IsNullOrWhiteSpace(extracted.Director))
            accumulator.Director = extracted.Director;
        if (allMissing.Contains("Studio"))
        {
            if (string.IsNullOrWhiteSpace(accumulator.Studio) && !string.IsNullOrWhiteSpace(extracted.Studio))
                accumulator.Studio = extracted.Studio;
            if (string.IsNullOrWhiteSpace(accumulator.Publisher) && !string.IsNullOrWhiteSpace(extracted.Publisher))
                accumulator.Publisher = extracted.Publisher;
        }
        if (allMissing.Contains("Series") && string.IsNullOrWhiteSpace(accumulator.Series) && !string.IsNullOrWhiteSpace(extracted.Series))
            accumulator.Series = extracted.Series;
        if (allMissing.Contains("Actors") && extracted.Actors.Count > 0)
            accumulator.MergeActors(extracted.Actors);
        if (allMissing.Contains("Genres") && extracted.Genres.Count > 0)
            accumulator.MergeGenres(extracted.Genres);

        if (includeImages)
        {
            if (remainingRequired.Contains("Poster") && string.IsNullOrWhiteSpace(accumulator.PosterUrl) && !string.IsNullOrWhiteSpace(extracted.PosterUrl))
                accumulator.PosterUrl = extracted.PosterUrl;
            if (remainingRequired.Contains("Fanart") && string.IsNullOrWhiteSpace(accumulator.FanartUrl) && !string.IsNullOrWhiteSpace(extracted.FanartUrl))
                accumulator.FanartUrl = extracted.FanartUrl;
            if (remainingRequired.Contains("Preview") && validPreviews.Length > 0)
                accumulator.MergePreviews(validPreviews);
        }

        return requiredHits;
    }

    private async Task<(SyncMovie Movie, HashSet<string> RequiredMissing, HashSet<string> AllMissing)> LoadMovieAndMissingFieldsAsync(
        long taskId,
        bool includeImages,
        CancellationToken token)
    {
        await using var conn = await OpenReadOnlyAsync(token).ConfigureAwait(false);
        IReadOnlyList<string> enabledKeys = await MetadataHealthRules.ReadEnabledFieldsAsync(conn).ConfigureAwait(false);
        var enabledSet = new HashSet<string>(enabledKeys, StringComparer.OrdinalIgnoreCase);

        bool hasDirectors = false;
        await using (var dirCheck = conn.CreateCommand())
        {
            dirCheck.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='MovieDirectors' LIMIT 1";
            hasDirectors = await dirCheck.ExecuteScalarAsync(token).ConfigureAwait(false) is not null;
        }

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT m.Id, COALESCE(m.Code,''), m.Title, m.Description, m.ReleaseDate, m.DurationSeconds, m.NfoPath, m.UpdatedAt,
                   (SELECT FilePath FROM MediaFiles WHERE MovieId=m.Id AND IsPrimary=1 AND MediaType='Video' ORDER BY Id LIMIT 1),
                   CASE WHEN {MetadataHealthDefinition.Duration("m")} THEN 1 ELSE 0 END,
                   CASE WHEN {MetadataHealthDefinition.Directors("m", hasDirectors)} THEN 1 ELSE 0 END,
                   CASE WHEN {MetadataHealthDefinition.Studios("m")} THEN 1 ELSE 0 END,
                   CASE WHEN {MetadataHealthDefinition.Series("m")} THEN 1 ELSE 0 END,
                   CASE WHEN {MetadataHealthDefinition.Actors("m")} THEN 1 ELSE 0 END,
                   CASE WHEN {MetadataHealthDefinition.ProviderTags("m")} THEN 1 ELSE 0 END,
                   CASE WHEN {MetadataHealthDefinition.ImageDatabase("m", "Poster")} THEN 1 ELSE 0 END,
                   CASE WHEN {MetadataHealthDefinition.ImageDatabase("m", "Fanart")} THEN 1 ELSE 0 END,
                   CASE WHEN {MetadataHealthDefinition.ImageDatabase("m", "Preview")} THEN 1 ELSE 0 END
              FROM Tasks t
              JOIN Movies m ON m.Id = t.CurrentMovieId
             WHERE t.Id=$id
            """;
        cmd.Parameters.AddWithValue("$id", taskId);
        await using var reader = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
        if (!await reader.ReadAsync(token).ConfigureAwait(false))
            throw new KeyNotFoundException("联网补缺关联的影片不存在。");

        var movie = new SyncMovie(
            reader.GetInt64(0),
            reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.GetInt32(5),
            reader.IsDBNull(8) ? null : reader.GetString(8),
            reader.IsDBNull(6) ? null : reader.GetString(6),
            reader.IsDBNull(7) ? null : reader.GetString(7));
        bool hasDuration = reader.GetInt64(9) > 0;
        bool hasDirector = reader.GetInt64(10) > 0;
        bool hasStudio = reader.GetInt64(11) > 0;
        bool hasSeries = reader.GetInt64(12) > 0;
        bool hasActors = reader.GetInt64(13) > 0;
        bool hasGenres = reader.GetInt64(14) > 0;
        bool hasPoster = reader.GetInt64(15) > 0;
        bool hasFanart = reader.GetInt64(16) > 0;
        bool hasPreview = reader.GetInt64(17) > 0;

        var allMissing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(movie.Title)) allMissing.Add("Title");
        if (string.IsNullOrWhiteSpace(movie.Description)) allMissing.Add("Description");
        if (string.IsNullOrWhiteSpace(movie.ReleaseDate)) allMissing.Add("ReleaseDate");
        if (!hasDuration) allMissing.Add("Duration");
        if (!hasDirector) allMissing.Add("Director");
        if (!hasStudio) allMissing.Add("Studio");
        if (!hasSeries) allMissing.Add("Series");
        if (!hasActors) allMissing.Add("Actors");
        if (!hasGenres) allMissing.Add("Genres");
        if (!hasPoster) allMissing.Add("Poster");
        if (!hasFanart) allMissing.Add("Fanart");
        if (!hasPreview) allMissing.Add("Preview");

        var requiredMissing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddIfEnabled(string fieldName, string healthKey)
        {
            if (allMissing.Contains(fieldName) && enabledSet.Contains(healthKey))
                requiredMissing.Add(fieldName);
        }

        AddIfEnabled("Title", "title");
        AddIfEnabled("Description", "description");
        AddIfEnabled("ReleaseDate", "releaseDate");
        AddIfEnabled("Duration", "duration");
        AddIfEnabled("Director", "director");
        AddIfEnabled("Studio", "studio");
        AddIfEnabled("Series", "series");
        AddIfEnabled("Actors", "actors");
        AddIfEnabled("Genres", "officialTags");
        if (includeImages)
        {
            AddIfEnabled("Poster", "poster");
            AddIfEnabled("Fanart", "fanart");
            AddIfEnabled("Preview", "preview");
        }

        return (movie, requiredMissing, allMissing);
    }

    private async Task<long[]> ReadPendingTaskIdsAsync(int limit, CancellationToken token)
    {
        await using var conn = await OpenReadOnlyAsync(token).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id FROM Tasks
             WHERE TaskType='WebEnrich' AND Status='Pending' AND COALESCE(CancellationRequested,0)=0
             ORDER BY Id ASC
             LIMIT $limit
            """;
        cmd.Parameters.AddWithValue("$limit", limit);
        var ids = new List<long>();
        await using var reader = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
        while (await reader.ReadAsync(token).ConfigureAwait(false))
            ids.Add(reader.GetInt64(0));
        return [.. ids];
    }

    private async Task<bool> TryClaimTaskAsync(long taskId, CancellationToken token)
    {
        bool claimed = false;
        await SqliteBusyRetry.ExecuteAsync(async ct =>
        {
            await using var conn = await OpenWriteAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE Tasks
                   SET Status='Preparing', Stage='Preparing', Progress=5, UpdatedAt=$at
                 WHERE Id=$id AND TaskType='WebEnrich' AND Status='Pending' AND COALESCE(CancellationRequested,0)=0
                """;
            cmd.Parameters.AddWithValue("$at", Now());
            cmd.Parameters.AddWithValue("$id", taskId);
            claimed = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false) > 0;
        }, token, maxAttempts: 4).ConfigureAwait(false);
        return claimed;
    }

    private async Task UpdateStageAsync(long taskId, string stage, double progress, CancellationToken token)
    {
        await SqliteBusyRetry.ExecuteAsync(async ct =>
        {
            await using var conn = await OpenWriteAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE Tasks
                   SET Status=$stage, Stage=$stage, Progress=$progress, UpdatedAt=$at
                 WHERE Id=$id AND Status<>'Cancelled'
                """;
            cmd.Parameters.AddWithValue("$stage", stage);
            cmd.Parameters.AddWithValue("$progress", progress);
            cmd.Parameters.AddWithValue("$at", Now());
            cmd.Parameters.AddWithValue("$id", taskId);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, token, maxAttempts: 4).ConfigureAwait(false);
    }

    private async Task CompleteWithoutWriteAsync(long taskId, string status, string summary, string detail, CancellationToken token)
    {
        await logs.WriteAsync(taskId, status == "NoResult" ? "Warning" : "Info", detail, token).ConfigureAwait(false);
        await SqliteBusyRetry.ExecuteAsync(async ct =>
        {
            await using var conn = await OpenWriteAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE Tasks
                   SET Status=$status, Stage=$status, Progress=100, CompletedItems=0,
                       ResultSummary=$summary, ErrorMessage=$detail, CompletedAt=$at, UpdatedAt=$at
                 WHERE Id=$id AND Status<>'Cancelled'
                """;
            cmd.Parameters.AddWithValue("$status", status);
            cmd.Parameters.AddWithValue("$summary", summary);
            cmd.Parameters.AddWithValue("$detail", status == "Completed" ? DBNull.Value : detail);
            cmd.Parameters.AddWithValue("$at", Now());
            cmd.Parameters.AddWithValue("$id", taskId);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, CancellationToken.None, maxAttempts: 4).ConfigureAwait(false);
        if (status is "Completed" or "NoResult")
            SmartOrganizationReader.Invalidate(databasePath);
    }

    private async Task FailTaskAsync(long taskId, string message, CancellationToken _)
    {
        string clean = ProviderSecretRedactor.Redact(message);
        try
        {
            await logs.WriteAsync(taskId, "Error", clean, CancellationToken.None).ConfigureAwait(false);
            await SqliteBusyRetry.ExecuteAsync(async ct =>
            {
                await using var conn = await OpenWriteAsync().ConfigureAwait(false);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    UPDATE Tasks
                       SET Status='Failed', Stage='Failed',
                           ErrorMessage=$err, ResultSummary='联网补缺失败', CompletedAt=$at, UpdatedAt=$at
                     WHERE Id=$id AND Status<>'Cancelled'
                    """;
                cmd.Parameters.AddWithValue("$err", clean);
                cmd.Parameters.AddWithValue("$at", Now());
                cmd.Parameters.AddWithValue("$id", taskId);
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }, CancellationToken.None, maxAttempts: 4).ConfigureAwait(false);
        }
        catch (Exception err)
        {
            Console.Error.WriteLine($"Persist WebEnrich failure {taskId} failed: {err.Message}");
        }
    }

    private async Task CancelSilentAsync(long taskId)
    {
        await SqliteBusyRetry.ExecuteAsync(async ct =>
        {
            await using var conn = await OpenWriteAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE Tasks
                   SET Status='Cancelled', Stage='Cancelled', CancellationRequested=1,
                       ResultSummary='用户取消', CompletedAt=$at, UpdatedAt=$at
                 WHERE Id=$id AND Status NOT IN ('Completed','Failed','NoResult','Cancelled')
                """;
            cmd.Parameters.AddWithValue("$at", Now());
            cmd.Parameters.AddWithValue("$id", taskId);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, CancellationToken.None, maxAttempts: 4).ConfigureAwait(false);
    }

    private Task<SqliteConnection> OpenWriteAsync() =>
        SqlitePriority.OpenAsync(databasePath, SqliteOpenMode.ReadWrite, CancellationToken.None);

    private Task<SqliteConnection> OpenReadOnlyAsync(CancellationToken token) =>
        SqlitePriority.OpenAsync(databasePath, SqliteOpenMode.ReadOnly, token);

    private static string Now() => DateTimeOffset.UtcNow.ToString("O");
}
