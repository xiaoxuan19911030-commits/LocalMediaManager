using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LocalMediaManager.Bridge;

public sealed record AiImageInput(string MimeType, string Base64Data);

public sealed record AiSourceCitation(string Title, string Url);

public enum AiReasoningTaskTier
{
    Low,
    Medium,
    High,
}

public sealed record AiTokenUsage(
    int InputTokens,
    int OutputTokens,
    int TotalTokens,
    int ReasoningTokens = 0);

public sealed record AiCallResult(
    bool Success,
    string? JsonText,
    string? RawText,
    IReadOnlyList<AiSourceCitation> Citations,
    string? ErrorMessage,
    bool IsRefusal,
    long ElapsedMs,
    AiTokenUsage? Usage = null);

public sealed record AiModelListResult(
    bool Success,
    IReadOnlyList<string> Models,
    string Message,
    long ElapsedMs);

public sealed class AiProviderClient(
    Func<int, ProviderNetworkSettingsDto?, HttpClient>? clientFactory = null,
    AiUsageStatsService? usageStats = null)
{
    private static readonly Regex VersionSegmentSuffix = new(@"/v\d+$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ThinkBlockPattern = new(@"<think>[\s\S]*?</think>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly ConcurrentDictionary<string, byte> LegacySearchDeprecatedKeys = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, byte> TemperatureUnsupportedKeys = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, byte> ReasoningEffortUnsupportedKeys = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Regex CodeFencePattern = new(@"```(?:json)?\s*([\s\S]*?)\s*```", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private readonly Func<int, ProviderNetworkSettingsDto?, HttpClient> createClient =
        clientFactory ?? ((timeout, network) => ProviderHttpClients.Create(timeout, network));

    public static string ResolveEndpointUrl(string baseUrl, string relativePath)
    {
        string trimmed = (baseUrl ?? string.Empty).Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(trimmed))
            throw new ArgumentException("AI Base URL 不能为空。", nameof(baseUrl));
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https"))
            throw new ArgumentException("AI Base URL 必须是有效的 HTTP 或 HTTPS 地址。", nameof(baseUrl));

        string cleanRelative = (relativePath ?? string.Empty).Trim().TrimStart('/');
        string pathPart = uri.AbsolutePath.TrimEnd('/');
        bool hasVersionSuffix = VersionSegmentSuffix.IsMatch(pathPart);
        string prefix = hasVersionSuffix ? trimmed : $"{trimmed}/v1";
        return string.IsNullOrEmpty(cleanRelative) ? prefix : $"{prefix}/{cleanRelative}";
    }

    public static string RedactKey(string? text, string? apiKey)
    {
        string value = text ?? string.Empty;
        string trimmedKey = (apiKey ?? string.Empty).Trim();
        if (trimmedKey.Length >= 4)
            value = value.Replace(trimmedKey, "***", StringComparison.Ordinal);
        return ProviderSecretRedactor.Redact(value);
    }

    public static string? ExtractJsonObject(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string cleaned = ThinkBlockPattern.Replace(raw, string.Empty).Trim();
        int unclosedThinkIdx = cleaned.IndexOf("<think>", StringComparison.OrdinalIgnoreCase);
        if (unclosedThinkIdx >= 0)
        {
            string beforeThink = cleaned[..unclosedThinkIdx].Trim();
            if (!string.IsNullOrWhiteSpace(beforeThink) && TryExtractBraceObject(beforeThink, out string? outsideJson))
                return outsideJson;
        }
        if (cleaned.StartsWith("```", StringComparison.Ordinal))
        {
            int firstNewline = cleaned.IndexOf('\n');
            if (firstNewline >= 0)
            {
                cleaned = cleaned[(firstNewline + 1)..];
                int lastFence = cleaned.LastIndexOf("```", StringComparison.Ordinal);
                if (lastFence >= 0)
                    cleaned = cleaned[..lastFence];
                cleaned = cleaned.Trim();
            }
        }

        if (TryValidateJsonObject(cleaned, out string? direct))
            return direct;

        foreach (Match fenceMatch in CodeFencePattern.Matches(cleaned))
        {
            string inner = fenceMatch.Groups[1].Value.Trim();
            if (TryValidateJsonObject(inner, out string? fencedJson))
                return fencedJson;
            if (TryExtractBraceObject(inner, out string? fencedBrace))
                return fencedBrace;
        }

        if (TryExtractBraceObject(cleaned, out string? found))
            return found;
        return null;
    }

    private static bool TryExtractBraceObject(string cleaned, out string? result)
    {
        result = null;
        for (int i = 0; i < cleaned.Length; i++)
        {
            if (cleaned[i] != '{') continue;
            int depth = 0;
            bool inString = false;
            bool escaped = false;
            for (int j = i; j < cleaned.Length; j++)
            {
                char ch = cleaned[j];
                if (inString)
                {
                    if (escaped) escaped = false;
                    else if (ch == '\\') escaped = true;
                    else if (ch == '"') inString = false;
                    continue;
                }

                if (ch == '"') { inString = true; continue; }
                if (ch == '{') { depth++; continue; }
                if (ch == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        string candidate = cleaned[i..(j + 1)];
                        if (TryValidateJsonObject(candidate, out string? parsed))
                        {
                            result = parsed;
                            return true;
                        }
                        break;
                    }
                }
            }
        }
        return false;
    }

    private static bool TryValidateJsonObject(string candidate, out string? valid)
    {
        valid = null;
        if (string.IsNullOrWhiteSpace(candidate) || !candidate.TrimStart().StartsWith('{'))
            return false;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(candidate, new JsonDocumentOptions { AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            valid = candidate;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public async Task<AiModelListResult> ListModelsAsync(
        AiProviderSettingsDto cfg,
        ProviderNetworkSettingsDto? network,
        CancellationToken cancellationToken = default)
    {
        AiProviderSettingsDto clean = MetadataProviderSettingsService.NormalizeAiProvider(cfg);
        if (string.IsNullOrWhiteSpace(clean.BaseUrl))
            return new(false, [], "请先填写 AI 接口 Base URL。", 0);
        if (string.IsNullOrWhiteSpace(clean.ApiKey))
            return new(false, [], "请先填写 AI API Key。", 0);
        if (HasInvalidHeaderChars(clean.ApiKey))
            return new(false, [], "AI API Key 含中文、全角或空白字符，请检查是否误粘贴了其他内容。", 0);

        Stopwatch sw = Stopwatch.StartNew();
        try
        {
            string url = ResolveEndpointUrl(clean.BaseUrl, "models");
            ProviderNetworkSettingsDto effectiveNetwork = clean.UseProxy
                ? (network ?? ProviderNetworkSettingsDto.Default)
                : new ProviderNetworkSettingsDto("Direct", "");
            using HttpClient http = createClient(Math.Min(clean.TimeoutSeconds, 30), effectiveNetwork);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", clean.ApiKey);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using HttpResponseMessage response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            sw.Stop();

            if (!response.IsSuccessStatusCode)
            {
                return new(false, [], FormatHttpError(response.StatusCode, body, clean.ApiKey, clean.ProtocolMode), sw.ElapsedMilliseconds);
            }

            using JsonDocument doc = JsonDocument.Parse(body);
            var models = new List<string>();
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("data", out JsonElement data)
                && data.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in data.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object
                        && item.TryGetProperty("id", out JsonElement idEl)
                        && idEl.ValueKind == JsonValueKind.String)
                    {
                        string? id = idEl.GetString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(id))
                            models.Add(id);
                    }
                }
            }

            string[] distinct = models.Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(m => m, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            string msg = distinct.Length > 0
                ? $"已拉取 {distinct.Length} 个可用模型。"
                : "连接成功，但接口未返回模型列表，请手动填写模型名。";
            return new(true, distinct, msg, sw.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            sw.Stop();
            return new(false, [], $"拉取模型列表超时（>{Math.Min(clean.TimeoutSeconds, 30)}s）。", sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new(false, [], $"拉取模型列表失败：{RedactKey(ex.Message, clean.ApiKey)}", sw.ElapsedMilliseconds);
        }
    }

    public async Task<ProviderConnectionResult> TestConnectionAsync(
        AiProviderSettingsDto cfg,
        ProviderNetworkSettingsDto? network,
        CancellationToken cancellationToken = default)
    {
        AiProviderSettingsDto clean = MetadataProviderSettingsService.NormalizeAiProvider(cfg);
        if (string.IsNullOrWhiteSpace(clean.BaseUrl))
            return new(false, "AI", "请先填写 AI 接口 Base URL。", 0);
        if (string.IsNullOrWhiteSpace(clean.ApiKey))
            return new(false, "AI", "请先填写 AI API Key。", 0);
        if (HasInvalidHeaderChars(clean.ApiKey))
            return new(false, "AI", "AI API Key 含中文、全角或空白字符，请检查是否误粘贴了其他内容。", 0);
        if (string.IsNullOrWhiteSpace(clean.Model))
            return new(false, "AI", "请先填写模型名称（例如 grok-4）。", 0);

        AiCallResult result = await CompleteJsonAsync(
            clean,
            network,
            "You are a connectivity probe. Reply strictly with valid JSON: {\"ok\":true}.",
            "Reply with {\"ok\":true}.",
            images: null,
            allowWebSearch: false,
            timeoutOverrideSeconds: Math.Min(clean.TimeoutSeconds, 25),
            cancellationToken: cancellationToken,
            taskTier: AiReasoningTaskTier.Low,
            feature: "test_connection").ConfigureAwait(false);

        if (!result.Success)
            return new(false, "AI", result.ErrorMessage ?? "AI 测试连接失败。", result.ElapsedMs);

        string searchHint = clean.EnableWebSearch ? "已开启联网搜索" : "纯模型推理";
        string protocolLabel = clean.ProtocolMode == "responses" ? "Responses" : "Chat Completions";
        return new(true, "AI", $"连接成功（{clean.Model} · {protocolLabel} · {searchHint}，耗时 {result.ElapsedMs}ms）。", result.ElapsedMs);
    }

    internal static string? ResolveReasoningEffort(string? configuredMode, AiReasoningTaskTier taskTier)
    {
        string clean = MetadataProviderSettingsService.NormalizeReasoningEffort(configuredMode);
        return clean switch
        {
            "default" => null,
            "low" or "medium" or "high" => clean,
            _ => taskTier switch
            {
                AiReasoningTaskTier.Low => "low",
                AiReasoningTaskTier.High => "high",
                _ => "medium",
            },
        };
    }

    public async Task<AiCallResult> CompleteJsonAsync(
        AiProviderSettingsDto cfg,
        ProviderNetworkSettingsDto? network,
        string systemPrompt,
        string userPrompt,
        IReadOnlyList<AiImageInput>? images = null,
        bool allowWebSearch = true,
        int? timeoutOverrideSeconds = null,
        CancellationToken cancellationToken = default,
        AiReasoningTaskTier taskTier = AiReasoningTaskTier.Medium,
        string feature = "general")
    {
        AiProviderSettingsDto clean = MetadataProviderSettingsService.NormalizeAiProvider(cfg);
        if (string.IsNullOrWhiteSpace(clean.BaseUrl))
            return new(false, null, null, [], "未配置 AI 接口 Base URL。", false, 0);
        if (string.IsNullOrWhiteSpace(clean.ApiKey))
            return new(false, null, null, [], "未配置 AI API Key。", false, 0);
        if (HasInvalidHeaderChars(clean.ApiKey))
            return new(false, null, null, [], "AI API Key 含中文、全角或空白字符，请检查是否误粘贴了其他内容。", false, 0);
        if (string.IsNullOrWhiteSpace(clean.Model))
            return new(false, null, null, [], "未配置 AI 模型名称。", false, 0);

        int timeout = Math.Clamp(timeoutOverrideSeconds ?? clean.TimeoutSeconds, 10, 300);
        ProviderNetworkSettingsDto effectiveNetwork = clean.UseProxy
            ? (network ?? ProviderNetworkSettingsDto.Default)
            : new ProviderNetworkSettingsDto("Direct", "");

        string? resolvedEffort = ResolveReasoningEffort(clean.ReasoningEffort, taskTier);
        string compatKey = $"{clean.BaseUrl}|{clean.Model}";
        string? activeEffort = string.IsNullOrWhiteSpace(resolvedEffort) || ReasoningEffortUnsupportedKeys.ContainsKey(compatKey)
            ? null
            : resolvedEffort;

        Stopwatch sw = Stopwatch.StartNew();
        try
        {
            using HttpClient http = createClient(timeout, effectiveNetwork);
            bool useWebSearch = allowWebSearch && clean.EnableWebSearch;
            bool isResponses = string.Equals(clean.ProtocolMode, "responses", StringComparison.OrdinalIgnoreCase);
            string endpoint = ResolveEndpointUrl(clean.BaseUrl, isResponses ? "responses" : "chat/completions");
            bool startDirectResponses = !isResponses && useWebSearch && LegacySearchDeprecatedKeys.ContainsKey(compatKey);
            bool usedResponses = isResponses || startDirectResponses;

            bool includeTemperature = !TemperatureUnsupportedKeys.ContainsKey(compatKey);
            async Task<(HttpStatusCode StatusCode, bool Ok, string Body)> PostAdaptiveAsync(string targetUrl, bool responsesMode, bool withSearch)
            {
                object buildPayload(bool withTemp, string? effortValue) => responsesMode
                    ? BuildResponsesPayload(clean.Model, systemPrompt, userPrompt, images, includeWebSearch: withSearch, includeTemperature: withTemp, reasoningEffort: effortValue)
                    : BuildChatPayload(clean.Model, systemPrompt, userPrompt, images, includeWebSearch: withSearch, includeTemperature: withTemp, reasoningEffort: effortValue);

                var res = await PostJsonAsync(http, targetUrl, clean.ApiKey, buildPayload(includeTemperature, activeEffort), cancellationToken).ConfigureAwait(false);
                for (int attempt = 0; attempt < 2 && !res.Ok; attempt++)
                {
                    if (res.StatusCode is not (HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity))
                        break;

                    bool changed = false;
                    if (includeTemperature && res.Body.Contains("temperature", StringComparison.OrdinalIgnoreCase))
                    {
                        includeTemperature = false;
                        TemperatureUnsupportedKeys.TryAdd(compatKey, 0);
                        changed = true;
                    }
                    else if (!string.IsNullOrWhiteSpace(activeEffort) && LooksLikeReasoningUnsupported(res.Body))
                    {
                        activeEffort = null;
                        ReasoningEffortUnsupportedKeys.TryAdd(compatKey, 0);
                        changed = true;
                    }

                    if (!changed) break;
                    res = await PostJsonAsync(http, targetUrl, clean.ApiKey, buildPayload(includeTemperature, activeEffort), cancellationToken).ConfigureAwait(false);
                }
                return res;
            }

            (HttpStatusCode StatusCode, bool Ok, string Body) response;
            if (startDirectResponses)
            {
                string responsesEndpoint = ResolveEndpointUrl(clean.BaseUrl, "responses");
                response = await PostAdaptiveAsync(responsesEndpoint, responsesMode: true, withSearch: true).ConfigureAwait(false);
                if (!response.Ok)
                {
                    usedResponses = false;
                    response = await PostAdaptiveAsync(endpoint, responsesMode: false, withSearch: false).ConfigureAwait(false);
                }
            }
            else
            {
                response = await PostAdaptiveAsync(endpoint, responsesMode: isResponses, withSearch: useWebSearch).ConfigureAwait(false);

                // Legacy xAI Chat `search_parameters` was sunset (HTTP 410 Gone); auto-upgrade to
                // Responses `web_search`, or fall back cleanly without search parameters.
                if (!response.Ok && useWebSearch)
                {
                    if (!isResponses && response.StatusCode == HttpStatusCode.Gone)
                    {
                        LegacySearchDeprecatedKeys.TryAdd(compatKey, 0);
                        string responsesEndpoint = ResolveEndpointUrl(clean.BaseUrl, "responses");
                        var responsesTry = await PostAdaptiveAsync(responsesEndpoint, responsesMode: true, withSearch: true).ConfigureAwait(false);
                        if (responsesTry.Ok)
                        {
                            response = responsesTry;
                            usedResponses = true;
                        }
                        else
                        {
                            response = await PostAdaptiveAsync(endpoint, responsesMode: false, withSearch: false).ConfigureAwait(false);
                        }
                    }
                    else if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity or HttpStatusCode.Gone)
                    {
                        response = await PostAdaptiveAsync(endpoint, responsesMode: isResponses, withSearch: false).ConfigureAwait(false);
                    }
                }
            }

            sw.Stop();
            AiCallResult finalResult = !response.Ok
                ? new(false, null, RedactKey(response.Body, clean.ApiKey), [],
                    FormatHttpError(response.StatusCode, response.Body, clean.ApiKey, clean.ProtocolMode), false, sw.ElapsedMilliseconds)
                : (usedResponses
                    ? ParseResponsesBody(response.Body, clean.ApiKey, sw.ElapsedMilliseconds)
                    : ParseChatBody(response.Body, clean.ApiKey, sw.ElapsedMilliseconds));
            usageStats?.RecordCall(feature, clean.Model, activeEffort, finalResult.Success, finalResult.ElapsedMs, finalResult.Usage);
            return finalResult;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            sw.Stop();
            var timeoutResult = new AiCallResult(false, null, null, [], $"AI 请求超时（>{timeout}s），请稍后重试或调大超时秒数。", false, sw.ElapsedMilliseconds);
            usageStats?.RecordCall(feature, clean.Model, activeEffort, false, timeoutResult.ElapsedMs, null);
            return timeoutResult;
        }
        catch (Exception ex)
        {
            sw.Stop();
            var errorResult = new AiCallResult(false, null, null, [], $"AI 请求异常：{RedactKey(ex.Message, clean.ApiKey)}", false, sw.ElapsedMilliseconds);
            usageStats?.RecordCall(feature, clean.Model, activeEffort, false, errorResult.ElapsedMs, null);
            return errorResult;
        }
    }

    private static bool LooksLikeReasoningUnsupported(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return false;
        if (body.Contains("search_parameters", StringComparison.OrdinalIgnoreCase)
            || body.Contains("web_search", StringComparison.OrdinalIgnoreCase))
            return false;
        return body.Contains("reasoning_effort", StringComparison.OrdinalIgnoreCase)
            || body.Contains("reasoning", StringComparison.OrdinalIgnoreCase)
            || body.Contains("effort", StringComparison.OrdinalIgnoreCase);
    }

    private static object BuildChatPayload(
        string model,
        string systemPrompt,
        string userPrompt,
        IReadOnlyList<AiImageInput>? images,
        bool includeWebSearch,
        bool includeTemperature = true,
        string? reasoningEffort = null)
    {
        object userContent;
        if (images is { Count: > 0 })
        {
            var parts = new List<object>(1 + images.Count)
            {
                new Dictionary<string, object> { ["type"] = "text", ["text"] = userPrompt }
            };
            foreach (AiImageInput img in images)
            {
                parts.Add(new Dictionary<string, object>
                {
                    ["type"] = "image_url",
                    ["image_url"] = new Dictionary<string, object>
                    {
                        ["url"] = $"data:{img.MimeType};base64,{img.Base64Data}"
                    }
                });
            }
            userContent = parts;
        }
        else
        {
            userContent = userPrompt;
        }

        var payload = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["messages"] = new object[]
            {
                new Dictionary<string, object> { ["role"] = "system", ["content"] = systemPrompt },
                new Dictionary<string, object> { ["role"] = "user", ["content"] = userContent },
            },
        };
        if (includeTemperature)
            payload["temperature"] = 0.2;
        if (!string.IsNullOrWhiteSpace(reasoningEffort))
            payload["reasoning_effort"] = reasoningEffort;
        if (includeWebSearch)
            payload["search_parameters"] = new Dictionary<string, object> { ["mode"] = "on" };
        return payload;
    }

    private static object BuildResponsesPayload(
        string model,
        string systemPrompt,
        string userPrompt,
        IReadOnlyList<AiImageInput>? images,
        bool includeWebSearch,
        bool includeTemperature = true,
        string? reasoningEffort = null)
    {
        var content = new List<object>(1 + (images?.Count ?? 0))
        {
            new Dictionary<string, object> { ["type"] = "input_text", ["text"] = userPrompt }
        };
        if (images is { Count: > 0 })
        {
            foreach (AiImageInput img in images)
            {
                content.Add(new Dictionary<string, object>
                {
                    ["type"] = "input_image",
                    ["image_url"] = $"data:{img.MimeType};base64,{img.Base64Data}",
                });
            }
        }

        var payload = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["instructions"] = systemPrompt,
            ["input"] = new object[]
            {
                new Dictionary<string, object> { ["role"] = "user", ["content"] = content }
            },
        };
        if (includeTemperature)
            payload["temperature"] = 0.2;
        if (!string.IsNullOrWhiteSpace(reasoningEffort))
            payload["reasoning"] = new Dictionary<string, object> { ["effort"] = reasoningEffort };
        if (includeWebSearch)
        {
            payload["tools"] = new object[]
            {
                new Dictionary<string, object> { ["type"] = "web_search" }
            };
        }
        return payload;
    }

    private static async Task<(HttpStatusCode StatusCode, bool Ok, string Body)> PostJsonAsync(
        HttpClient http,
        string url,
        string apiKey,
        object payload,
        CancellationToken cancellationToken)
    {
        string json = JsonSerializer.Serialize(payload, SerializerOptions);
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

                using HttpResponseMessage response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
                string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                return (response.StatusCode, response.IsSuccessStatusCode, body);
            }
            catch (Exception ex) when (attempt == 0 && SubtitleCatSyncService.IsTransientNetworkError(ex, cancellationToken))
            {
                await Task.Delay(1500, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static AiCallResult ParseChatBody(string body, string apiKey, long elapsedMs)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new(false, null, RedactKey(body, apiKey), [], "AI 接口返回了非 JSON 对象。", false, elapsedMs);

            var citations = CollectCitationsFromObject(root);
            AiTokenUsage? usage = ParseTokenUsage(root);
            string? refusal = null;
            string? rawText = null;

            if (root.TryGetProperty("choices", out JsonElement choices)
                && choices.ValueKind == JsonValueKind.Array
                && choices.GetArrayLength() > 0)
            {
                JsonElement first = choices[0];
                if (first.TryGetProperty("message", out JsonElement message) && message.ValueKind == JsonValueKind.Object)
                {
                    if (message.TryGetProperty("refusal", out JsonElement refEl) && refEl.ValueKind == JsonValueKind.String)
                        refusal = refEl.GetString();

                    if (message.TryGetProperty("content", out JsonElement contentEl))
                    {
                        if (contentEl.ValueKind == JsonValueKind.String)
                        {
                            rawText = contentEl.GetString();
                        }
                        else if (contentEl.ValueKind == JsonValueKind.Array)
                        {
                            var sb = new StringBuilder();
                            foreach (JsonElement part in contentEl.EnumerateArray())
                            {
                                if (part.ValueKind != JsonValueKind.Object) continue;
                                string? pType = part.TryGetProperty("type", out JsonElement pt) ? pt.GetString() : null;
                                if (string.Equals(pType, "refusal", StringComparison.OrdinalIgnoreCase)
                                    && part.TryGetProperty("refusal", out JsonElement pr))
                                {
                                    refusal ??= pr.GetString();
                                    continue;
                                }
                                if (part.TryGetProperty("text", out JsonElement textEl) && textEl.ValueKind == JsonValueKind.String)
                                    sb.Append(textEl.GetString());
                                if (part.TryGetProperty("annotations", out JsonElement ann))
                                    CollectAnnotations(ann, citations);
                            }
                            rawText = sb.ToString();
                        }
                    }

                    if (message.TryGetProperty("citations", out JsonElement msgCitations))
                        CollectCitationArray(msgCitations, citations);
                }
            }

            if (!string.IsNullOrWhiteSpace(refusal) && string.IsNullOrWhiteSpace(rawText))
            {
                return new(false, null, RedactKey(refusal, apiKey), citations,
                    $"模型拒绝了该请求（内容策略限制）：{RedactKey(refusal, apiKey)}", true, elapsedMs);
            }

            string? jsonText = ExtractJsonObject(rawText);
            if (jsonText is null && !string.IsNullOrWhiteSpace(rawText))
            {
                return new(false, null, RedactKey(rawText, apiKey), citations,
                    "AI 返回内容不是有效 JSON，请更换模型或重试。", false, elapsedMs);
            }
            if (string.IsNullOrWhiteSpace(rawText))
                return new(false, null, RedactKey(body, apiKey), citations, "AI 接口未返回有效文本内容。", false, elapsedMs);

            return new(true, jsonText, RedactKey(rawText, apiKey), citations, null, false, elapsedMs, usage);
        }
        catch (JsonException)
        {
            return new(false, null, RedactKey(body, apiKey), [], "无法解析 AI 接口响应 JSON。", false, elapsedMs);
        }
    }

    private static AiCallResult ParseResponsesBody(string body, string apiKey, long elapsedMs)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new(false, null, RedactKey(body, apiKey), [], "AI Responses 接口返回了非 JSON 对象。", false, elapsedMs);

            var citations = CollectCitationsFromObject(root);
            AiTokenUsage? usage = ParseTokenUsage(root);
            string? outputText = root.TryGetProperty("output_text", out JsonElement ot) && ot.ValueKind == JsonValueKind.String
                ? ot.GetString()
                : null;
            string? refusal = null;
            var sb = new StringBuilder();

            if (root.TryGetProperty("output", out JsonElement output) && output.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in output.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    if (item.TryGetProperty("content", out JsonElement contents) && contents.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement block in contents.EnumerateArray())
                        {
                            if (block.ValueKind != JsonValueKind.Object) continue;
                            string? bType = block.TryGetProperty("type", out JsonElement bt) ? bt.GetString() : null;
                            if (string.Equals(bType, "refusal", StringComparison.OrdinalIgnoreCase)
                                && block.TryGetProperty("refusal", out JsonElement rel))
                            {
                                refusal ??= rel.GetString();
                                continue;
                            }
                            if (block.TryGetProperty("text", out JsonElement txt) && txt.ValueKind == JsonValueKind.String)
                                sb.Append(txt.GetString());
                            if (block.TryGetProperty("annotations", out JsonElement ann))
                                CollectAnnotations(ann, citations);
                        }
                    }
                }
            }

            string? combined = !string.IsNullOrWhiteSpace(outputText) ? outputText : sb.ToString();
            if (!string.IsNullOrWhiteSpace(refusal) && string.IsNullOrWhiteSpace(combined))
            {
                return new(false, null, RedactKey(refusal, apiKey), citations,
                    $"模型拒绝了该请求（内容策略限制）：{RedactKey(refusal, apiKey)}", true, elapsedMs);
            }

            string? jsonText = ExtractJsonObject(combined);
            if (jsonText is null && !string.IsNullOrWhiteSpace(combined))
            {
                return new(false, null, RedactKey(combined, apiKey), citations,
                    "AI 返回内容不是有效 JSON，请更换模型或重试。", false, elapsedMs);
            }
            if (string.IsNullOrWhiteSpace(combined))
                return new(false, null, RedactKey(body, apiKey), citations, "AI Responses 接口未返回有效文本内容。", false, elapsedMs);

            return new(true, jsonText, RedactKey(combined, apiKey), citations, null, false, elapsedMs, usage);
        }
        catch (JsonException)
        {
            return new(false, null, RedactKey(body, apiKey), [], "无法解析 AI Responses 接口响应 JSON。", false, elapsedMs);
        }
    }

    private static List<AiSourceCitation> CollectCitationsFromObject(JsonElement root)
    {
        var list = new List<AiSourceCitation>();
        if (root.TryGetProperty("citations", out JsonElement citations))
            CollectCitationArray(citations, list);
        return DedupeCitations(list);
    }

    private static void CollectCitationArray(JsonElement array, List<AiSourceCitation> dest)
    {
        if (array.ValueKind != JsonValueKind.Array) return;
        foreach (JsonElement item in array.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
                AddValidCitation(dest, null, item.GetString());
            else if (item.ValueKind == JsonValueKind.Object)
            {
                string? url = TryString(item, "url") ?? TryString(item, "link");
                string? title = TryString(item, "title") ?? TryString(item, "name");
                AddValidCitation(dest, title, url);
            }
        }
    }

    private static void CollectAnnotations(JsonElement array, List<AiSourceCitation> dest)
    {
        if (array.ValueKind != JsonValueKind.Array) return;
        foreach (JsonElement ann in array.EnumerateArray())
        {
            if (ann.ValueKind != JsonValueKind.Object) continue;
            if (ann.TryGetProperty("url_citation", out JsonElement inner) && inner.ValueKind == JsonValueKind.Object)
                AddValidCitation(dest, TryString(inner, "title"), TryString(inner, "url"));
            else
                AddValidCitation(dest, TryString(ann, "title"), TryString(ann, "url"));
        }
    }

    public static void AddValidCitation(List<AiSourceCitation> dest, string? title, string? rawUrl)
    {
        string trimmed = (rawUrl ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) return;
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https"))
            return;
        string cleanTitle = string.IsNullOrWhiteSpace(title) ? uri.Host : title.Trim();
        if (!dest.Any(c => string.Equals(c.Url, uri.ToString(), StringComparison.OrdinalIgnoreCase)))
            dest.Add(new(cleanTitle, uri.ToString()));
    }

    public static List<AiSourceCitation> DedupeCitations(IEnumerable<AiSourceCitation> items)
    {
        var result = new List<AiSourceCitation>();
        foreach (AiSourceCitation item in items)
            AddValidCitation(result, item.Title, item.Url);
        return result;
    }

    internal static AiTokenUsage? ParseTokenUsage(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("usage", out JsonElement usageEl) || usageEl.ValueKind != JsonValueKind.Object)
            return null;

        int input = TryInt(usageEl, "input_tokens") ?? TryInt(usageEl, "prompt_tokens") ?? 0;
        int output = TryInt(usageEl, "output_tokens") ?? TryInt(usageEl, "completion_tokens") ?? 0;
        int total = TryInt(usageEl, "total_tokens") ?? 0;
        if (total <= 0) total = input + output;

        int reasoning = 0;
        if (usageEl.TryGetProperty("output_tokens_details", out JsonElement outDet) && outDet.ValueKind == JsonValueKind.Object)
            reasoning = TryInt(outDet, "reasoning_tokens") ?? 0;
        else if (usageEl.TryGetProperty("completion_tokens_details", out JsonElement compDet) && compDet.ValueKind == JsonValueKind.Object)
            reasoning = TryInt(compDet, "reasoning_tokens") ?? 0;

        if (input == 0 && output == 0 && total == 0 && reasoning == 0)
            return null;
        return new(input, output, total, reasoning);
    }

    private static int? TryInt(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out JsonElement el)) return null;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int num)) return num;
        return el.ValueKind == JsonValueKind.String && int.TryParse(el.GetString(), out int parsed) ? parsed : null;
    }

    private static string? TryString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out JsonElement el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    private static bool HasInvalidHeaderChars(string? value) =>
        !string.IsNullOrEmpty(value) && value.Any(ch => ch < 0x21 || ch > 0x7E);

    private static string FormatHttpError(HttpStatusCode code, string body, string apiKey, string protocolMode)
    {
        string detail = ExtractRemoteErrorMessage(body);
        string safeDetail = string.IsNullOrWhiteSpace(detail) ? "" : $"（{RedactKey(detail, apiKey)}）";
        return code switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                $"AI API 密钥无效或无权限（HTTP {(int)code}）{safeDetail}",
            HttpStatusCode.PaymentRequired =>
                $"AI 账户或中转站余额不足（HTTP 402）{safeDetail}",
            HttpStatusCode.NotFound =>
                $"AI 接口路径或模型不存在（HTTP 404），请检查 Base URL、模型名或切换接口模式（当前：{(protocolMode == "responses" ? "Responses" : "Chat Completions")}）{safeDetail}",
            HttpStatusCode.TooManyRequests =>
                $"AI 接口请求触发限流（HTTP 429），请稍后再试{safeDetail}",
            _ when (int)code >= 500 =>
                $"AI 服务端或中转站暂时不可用（HTTP {(int)code}）{safeDetail}",
            _ => $"AI 接口返回错误 HTTP {(int)code}{safeDetail}",
        };
    }

    private static string ExtractRemoteErrorMessage(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return string.Empty;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("error", out JsonElement err))
                {
                    if (err.ValueKind == JsonValueKind.String) return err.GetString() ?? "";
                    if (err.ValueKind == JsonValueKind.Object && err.TryGetProperty("message", out JsonElement msg) && msg.ValueKind == JsonValueKind.String)
                        return msg.GetString() ?? "";
                }
                if (root.TryGetProperty("message", out JsonElement topMsg) && topMsg.ValueKind == JsonValueKind.String)
                    return topMsg.GetString() ?? "";
            }
        }
        catch (JsonException) { }
        string trimmed = body.Trim();
        return trimmed.Length > 180 ? trimmed[..180] + "…" : trimmed;
    }
}
