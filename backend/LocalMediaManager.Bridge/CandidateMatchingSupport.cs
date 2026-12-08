using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace LocalMediaManager.Bridge;

public sealed record SuggestedCodeDto(string Code, string Kind, string Reason);

/// <summary>
/// Suggests probable catalog numbers for manual candidate search when download sources
/// obfuscated prefixes (e.g. stripping the letter "A" or leading letters like FOCS→OCS)
/// or embedded secondary number tokens in the original filename.
/// </summary>
public static partial class CandidateNumberSuggester
{
    public static readonly IReadOnlyDictionary<string, string> AntiCensorshipPrefixMap =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["STRS"] = "STARS",
            ["STRT"] = "START",
            ["STR"] = "STAR",
            ["CWD"] = "CAWD",
            ["KWD"] = "KAWD",
            ["WNZ"] = "WANZ",
            ["VEM"] = "VEMA",
            ["DSD"] = "DASD",
            ["DSS"] = "DASS",
            ["TID"] = "ATID",
            ["LDN"] = "ALDN",
            ["NCR"] = "NACR",
            ["SME"] = "SAME",
            ["DVJ"] = "DVAJ",
            ["SDB"] = "SDAB",
            ["SDM"] = "SDAM",
            ["MTLL"] = "MTALL",
            ["HVD"] = "HAVD",
            ["TFB"] = "ATFB",
            ["PKH"] = "APKH",
            ["PGH"] = "APGH",
            ["PNS"] = "APNS",
            ["SVSH"] = "SVSHA",
            ["MYB"] = "MYBA",
            ["SOR"] = "SORA",
            ["HOM"] = "HOMA",
            ["MIB"] = "MIAB",
            ["REL"] = "REAL",
            ["CDV"] = "CADV",
            ["MBI"] = "AMBI",
            ["BF"] = "ABF",
            ["BW"] = "ABW",
            ["BP"] = "ABP",
            ["BS"] = "ABS",
            ["DN"] = "ADN",
            ["MID"] = "MIDA",
            ["MI"] = "MIAA",
            ["PK"] = "APAK",
            ["GN"] = "GANA",
            ["MN"] = "MAAN",
            ["RM"] = "AARM",
            ["JC"] = "JAC",
            ["SG"] = "SGA",
            ["GH"] = "GAH",
            ["NIM"] = "NIMA",
            ["OCS"] = "FOCS",
            ["SDSS"] = "FSDSS",
            ["PRE"] = "FPRE",
            ["SET"] = "FSET",
            ["NS"] = "FNS",
        };

    private static readonly HashSet<string> IgnoredFilenamePrefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "COM", "NET", "ORG", "XYZ", "VIP", "TOP", "CC", "ME", "TV", "CN", "JP", "TW", "HK",
        "MP4", "MKV", "AVI", "WMV", "MOV", "HEVC", "X264", "X265", "H264", "H265",
        "HD", "FHD", "UHD", "FPS", "PART", "DISC", "CD", "CH", "SUB", "1080P", "2160P",
    };

    private static readonly Regex DomainPrefixRegex = new(
        @"(?i)(?:https?://)?(?:www\.)?[a-z0-9-]{1,40}(?:\.[a-z0-9-]{1,40}){0,5}\.(?:com|net|org|xyz|vip|top|cc|me|tv|cn|jp|tw|hk|io|co|la|pw|gg|to|sx|info|site|app|club|pro|one|live|fun|icu|win|bid|stream|online|space|store|tech|wiki|work|moe)(?:[/@_\-\s.]+|(?=$))",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromSeconds(2));

    private static readonly Regex FilenameTokenRegex = new(
        @"(?i)(?<![A-Z0-9])(?:FC2[\s._-]*(?:PPV[\s._-]*)?\d{5,9}|FC[\s._-]*(?:PPV[\s._-]*)?\d{6,8}|(?:\d{2,4})?[A-Z]{2,10}[-_. ]+\d{2,7}|(?:\d{2,4})?[A-Z]{2,10}\d{3,6})(?![A-Z0-9])",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromSeconds(2));

    private static readonly Regex PrefixCodeRegex = new(
        @"^(?<prefix>[A-Z]{2,6})-(?<digits>\d{2,7})$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromSeconds(2));

    public static IReadOnlyList<SuggestedCodeDto> Suggest(string? currentCode, string? queryCode, string? originalFileName)
    {
        var results = new List<SuggestedCodeDto>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string currentNormalized = NormalizeIfNonEmpty(currentCode);
        string queryNormalized = NormalizeIfNonEmpty(queryCode);

        void TryAdd(string candidate, string kind, string reason, bool allowCurrentCode = false)
        {
            if (string.IsNullOrWhiteSpace(candidate)) return;
            if (!allowCurrentCode && !string.IsNullOrEmpty(currentNormalized)
                && candidate.Equals(currentNormalized, StringComparison.OrdinalIgnoreCase))
                return;
            if (seen.Add(candidate))
                results.Add(new SuggestedCodeDto(candidate, kind, reason));
        }

        void TryAddAntiCensorship(string code, bool fromFilename)
        {
            if (TryRestoreAntiCensorship(code, fromFilename, out SuggestedCodeDto? restored))
                TryAdd(restored!.Code, restored.Kind, restored.Reason);
        }

        if (!string.IsNullOrWhiteSpace(queryNormalized))
            TryAddAntiCensorship(queryNormalized, fromFilename: false);

        if (!string.IsNullOrWhiteSpace(currentNormalized))
            TryAddAntiCensorship(currentNormalized, fromFilename: false);

        string baseName = ExtractBaseFileName(originalFileName);
        if (!string.IsNullOrWhiteSpace(baseName)) {
            string stem = MediaFileExtensions.StripKnownExtension(baseName);
            string scrubbed = DomainPrefixRegex.Replace(stem, " ");
            foreach (Match match in FilenameTokenRegex.Matches(scrubbed)) {
                string normalized = NormalizeTokenPrefixGuard(match.Value);
                if (string.IsNullOrWhiteSpace(normalized)) continue;
                TryAddAntiCensorship(normalized, fromFilename: true);
                if (!normalized.Equals(currentNormalized, StringComparison.OrdinalIgnoreCase)
                    && !normalized.Equals(queryNormalized, StringComparison.OrdinalIgnoreCase))
                    TryAdd(normalized, "文件名", "从原始文件名提取的其他疑似番号");
            }
        }

        foreach (string target in new[] { queryNormalized, currentNormalized }) {
            if (string.IsNullOrWhiteSpace(target)) continue;
            IReadOnlyList<string> fallbacks = MovieNumberFallback.QueryCandidates(target);
            for (int i = 1; i < fallbacks.Count; i++) {
                TryAdd(fallbacks[i], "简化", "去除数字前缀或前导零");
                TryAddAntiCensorship(fallbacks[i], fromFilename: false);
            }
        }

        if (results.Count > 8) return results.Take(8).ToArray();
        return results;
    }

    public static bool TryRestoreAntiCensorship(string code, bool fromFilename, out SuggestedCodeDto? suggestion)
    {
        suggestion = null;
        if (string.IsNullOrWhiteSpace(code)) return false;
        Match match = PrefixCodeRegex.Match(code.Trim());
        if (!match.Success) return false;
        string prefix = match.Groups["prefix"].Value.ToUpperInvariant();
        if (!AntiCensorshipPrefixMap.TryGetValue(prefix, out string? restoredPrefix))
            return false;
        string restoredCode = $"{restoredPrefix}-{match.Groups["digits"].Value}";
        bool missingAOnly = restoredPrefix.Replace("A", "", StringComparison.OrdinalIgnoreCase)
            .Equals(prefix, StringComparison.OrdinalIgnoreCase);
        string kind = missingAOnly
            ? (fromFilename ? "文件名+补 A" : "补 A")
            : (fromFilename ? "文件名+防和谐" : "防和谐");
        suggestion = new SuggestedCodeDto(restoredCode, kind, $"防和谐还原：{prefix} → {restoredPrefix}");
        return true;
    }

    private static string NormalizeTokenPrefixGuard(string raw)
    {
        string normalized = MovieCodeNormalizer.Normalize(raw) ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalized)) return string.Empty;
        int dash = normalized.IndexOf('-');
        string head = dash > 0 ? normalized[..dash] : normalized;
        return IgnoredFilenamePrefixes.Contains(head) ? string.Empty : normalized;
    }

    private static string NormalizeIfNonEmpty(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        string? normalized = MovieCodeNormalizer.Normalize(value.Trim());
        return string.IsNullOrWhiteSpace(normalized) ? value.Trim().ToUpperInvariant() : normalized;
    }

    public static string ExtractBaseFileName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        string trimmed = path.Trim();
        int slash = Math.Max(trimmed.LastIndexOf('/'), trimmed.LastIndexOf('\\'));
        return slash >= 0 ? trimmed[(slash + 1)..] : trimmed;
    }
}

public sealed class CandidateCoverPreviewStore
{
    private sealed record CandidateCoverEntry(Uri Url, string Source, DateTimeOffset ExpiresAt, Uri? Referer);

    private static readonly TimeSpan EntryTtl = TimeSpan.FromMinutes(10);
    private const int MaxEntries = 256;
    private readonly ConcurrentDictionary<string, CandidateCoverEntry> entries = new(StringComparer.Ordinal);

    public string? Register(string? rawUrl, string source, string? refererUrl = null)
    {
        if (string.IsNullOrWhiteSpace(rawUrl)) return null;
        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return null;

        Uri? referer = !string.IsNullOrWhiteSpace(refererUrl)
            && Uri.TryCreate(refererUrl.Trim(), UriKind.Absolute, out Uri? parsedRef)
            && (parsedRef.Scheme == Uri.UriSchemeHttp || parsedRef.Scheme == Uri.UriSchemeHttps)
            ? parsedRef
            : null;

        PruneIfNeeded();
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        entries[token] = new CandidateCoverEntry(uri, source?.Trim() ?? string.Empty, DateTimeOffset.UtcNow.Add(EntryTtl), referer);
        return token;
    }

    public bool TryResolve(string token, out Uri url, out string source) =>
        TryResolve(token, out url, out source, out _);

    public bool TryResolve(string token, out Uri url, out string source, out Uri? referer)
    {
        url = default!;
        source = string.Empty;
        referer = null;
        if (string.IsNullOrWhiteSpace(token) || token.Length != 32 || !token.All(Uri.IsHexDigit))
            return false;
        if (!entries.TryGetValue(token.ToLowerInvariant(), out CandidateCoverEntry? entry))
            return false;
        if (entry.ExpiresAt <= DateTimeOffset.UtcNow) {
            entries.TryRemove(token.ToLowerInvariant(), out _);
            return false;
        }
        url = entry.Url;
        source = entry.Source;
        referer = entry.Referer;
        return true;
    }

    private void PruneIfNeeded()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        foreach (KeyValuePair<string, CandidateCoverEntry> pair in entries) {
            if (pair.Value.ExpiresAt <= now)
                entries.TryRemove(pair.Key, out _);
        }
        if (entries.Count < MaxEntries) return;
        foreach (KeyValuePair<string, CandidateCoverEntry> pair in entries.OrderBy(p => p.Value.ExpiresAt).Take(entries.Count - MaxEntries + 16))
            entries.TryRemove(pair.Key, out _);
    }
}

public static class CandidateCoverPreviewEndpoint
{
    private const int MaxCoverBytes = 5 * 1024 * 1024;

    public static async Task<IResult> FetchAsync(
        string token,
        CandidateCoverPreviewStore store,
        MetadataProviderSettingsService settingsService,
        IHttpClientFactory httpClients,
        CancellationToken cancellationToken)
    {
        if (!store.TryResolve(token, out Uri initialUri, out string source, out Uri? storedReferer))
            return Results.NotFound();

        MetadataProviderContext context = await settingsService.ReadAllContextAsync(cancellationToken);
        bool isJavBus = source.Equals("JavBus", StringComparison.OrdinalIgnoreCase);
        bool isAmane = source.Equals("Amane", StringComparison.OrdinalIgnoreCase);

        try {
            for (int refererAttempt = 0; refererAttempt < 2; refererAttempt++) {
                Uri currentUri = initialUri;
                bool allowReferer = refererAttempt == 0;
                for (int redirect = 0; redirect <= 3; redirect++) {
                    ProviderNetworkSettingsDto effectiveNetwork = ProviderHttpClients.ForEndpoint(currentUri.AbsoluteUri, context.NetworkSettings);
                    using HttpClient client = effectiveNetwork.ProxyMode.Equals("System", StringComparison.OrdinalIgnoreCase)
                        ? httpClients.CreateClient(isJavBus ? "JavBus" : isAmane ? "Amane" : "MetaTube")
                        : ProviderHttpClients.Create(10, effectiveNetwork);
                    client.Timeout = TimeSpan.FromSeconds(10);

                    using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
                    ApplyHeaders(request, currentUri, isJavBus, isAmane, context, allowReferer ? storedReferer : null, allowReferer);

                    using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                    if (IsRedirect(response.StatusCode) && response.Headers.Location is { } location) {
                        currentUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
                        continue;
                    }
                    if (allowReferer && !isJavBus && response.StatusCode == HttpStatusCode.Forbidden && request.Headers.Referrer is not null)
                        break;
                    if (!response.IsSuccessStatusCode)
                        return Results.StatusCode(StatusCodes.Status502BadGateway);

                    string? contentType = response.Content.Headers.ContentType?.MediaType;
                    await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                    byte[]? bytes = await ReadBoundedAsync(stream, MaxCoverBytes, cancellationToken);
                    if (bytes is null || bytes.Length == 0)
                        return Results.StatusCode(StatusCodes.Status502BadGateway);

                    string? resolvedContentType = DetectImageContentType(bytes, contentType);
                    if (resolvedContentType is null)
                        return Results.StatusCode(StatusCodes.Status502BadGateway);

                    return Results.File(bytes, resolvedContentType, enableRangeProcessing: false);
                }
            }
            return Results.StatusCode(StatusCodes.Status502BadGateway);
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            return Results.StatusCode(StatusCodes.Status499ClientClosedRequest);
        } catch {
            return Results.StatusCode(StatusCodes.Status502BadGateway);
        }
    }

    private static void ApplyHeaders(
        HttpRequestMessage request,
        Uri targetUri,
        bool isJavBus,
        bool isAmane,
        MetadataProviderContext context,
        Uri? storedReferer,
        bool allowReferer)
    {
        if (isJavBus) {
            string referer = Uri.TryCreate(context.JavBus.BaseUrl, UriKind.Absolute, out Uri? jbBase)
                ? jbBase.GetLeftPart(UriPartial.Authority) + "/"
                : "https://www.javbus.com/";
            string cookie = BuildJavBusPreviewCookie(context.JavBus.Cookie);
            DirectScrapeBrowserProfiles.ApplyNavigationHeaders(request, targetUri, referer, cookie);
            return;
        }
        request.Headers.UserAgent.TryParseAdd(DirectScrapeBrowserProfiles.DefaultUserAgent);
        request.Headers.Accept.TryParseAdd("image/webp,image/jpeg,image/png,image/gif,*/*;q=0.8");
        request.Headers.TryAddWithoutValidation("Accept-Language", "ja,zh-CN;q=0.9,en;q=0.8");
        request.Headers.TryAddWithoutValidation("Sec-Fetch-Dest", "image");
        request.Headers.TryAddWithoutValidation("Sec-Fetch-Mode", "no-cors");
        request.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "cross-site");
        if (allowReferer) {
            Uri? knownReferer = storedReferer ?? ImageDownloadService.RefererFor(targetUri, new ImageDownloadOptions(UseKnownSourceReferer: true));
            if (knownReferer is not null)
                request.Headers.Referrer = knownReferer;
        }

        if (isAmane
            && !string.IsNullOrWhiteSpace(context.Amane.ApiToken)
            && Uri.TryCreate(context.Amane.BaseUrl, UriKind.Absolute, out Uri? amaneBase)
            && string.Equals(targetUri.Host, amaneBase.Host, StringComparison.OrdinalIgnoreCase)
            && targetUri.Port == amaneBase.Port) {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", context.Amane.ApiToken);
        }
    }

    private static async Task<byte[]?> ReadBoundedAsync(Stream stream, int maxBytes, CancellationToken cancellationToken)
    {
        using var ms = new MemoryStream();
        byte[] buffer = new byte[16384];
        int total = 0;
        while (true) {
            int read = await stream.ReadAsync(buffer, cancellationToken);
            if (read == 0) break;
            total += read;
            if (total > maxBytes) return null;
            ms.Write(buffer, 0, read);
        }
        return ms.ToArray();
    }

    private static string? DetectImageContentType(byte[] bytes, string? headerType)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return "image/jpeg";
        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47) return "image/png";
        if (bytes.Length >= 12 && bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46
            && bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50) return "image/webp";
        if (bytes.Length >= 6 && bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46) return "image/gif";
        if (!string.IsNullOrWhiteSpace(headerType) && headerType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            return headerType;
        return null;
    }

    private static string BuildJavBusPreviewCookie(string? configured)
    {
        string trimmed = configured?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed)) return "existmag=all; dv=1";
        string result = trimmed;
        if (!result.Contains("existmag=", StringComparison.OrdinalIgnoreCase)) result = $"existmag=all; {result}";
        if (!result.Contains("dv=", StringComparison.OrdinalIgnoreCase)) result = $"dv=1; {result}";
        return result;
    }

    private static bool IsRedirect(HttpStatusCode status) =>
        status is HttpStatusCode.Moved or HttpStatusCode.Redirect or HttpStatusCode.SeeOther
            or HttpStatusCode.RedirectMethod or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;
}
