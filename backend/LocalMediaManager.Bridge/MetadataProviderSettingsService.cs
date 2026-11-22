using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record MetaTubeSettingsDto(
    bool Enabled,
    string BaseUrl,
    int TimeoutSeconds,
    bool DownloadImages,
    bool WriteNfo,
    bool AutoExecute,
    bool NonDestructive,
    bool SkipRepeatedResourceFailures = true);

public sealed record MdcNgSettingsDto(
    bool Enabled,
    string ServiceUrl,
    string ApiUrl,
    int TimeoutSeconds,
    string ApiKey = "",
    bool DownloadImages = true,
    IReadOnlyList<MdcNgPathMappingDto>? PathMappings = null);
public sealed record MdcNgPathMappingDto(string LocalPathPrefix, string ProviderPathPrefix, bool Enabled = true, int Order = 0);

public sealed record AmaneSettingsDto(
    bool Enabled,
    string BaseUrl,
    string ApiToken = "",
    int TimeoutSeconds = 120,
    bool DownloadImages = true,
    bool FillMissingOnly = true,
    int ActorProfilePriority = 3);

public sealed record JavBusSettingsDto(
    bool Enabled,
    int Priority,
    string BaseUrl,
    int TimeoutSeconds,
    int RetryCount,
    string Cookie,
    bool DownloadImages,
    bool FillMissingOnly,
    IReadOnlyList<string>? MirrorUrls = null,
    bool CookieUpdateRequested = false);

public sealed record WebMetadataSettingsDto(
    bool Enabled, int Priority, string BaseUrl, int TimeoutSeconds, int RetryCount,
    string Cookie, bool DownloadImages, bool FillMissingOnly, IReadOnlyList<string>? MirrorUrls = null);

public sealed record ProviderNetworkSettingsDto(string ProxyMode, string ProxyUrl, string Username = "", string Password = "")
{
    public static ProviderNetworkSettingsDto Default => new("System", "");
}

public sealed record MetadataProviderContext(MetaTubeSettingsDto MetaTube, JavBusSettingsDto JavBus, string? PreferredSource = null,
    WebMetadataSettingsDto? Dmm = null, WebMetadataSettingsDto? JavDb = null, ProviderNetworkSettingsDto? Network = null)
{
    public MdcNgSettingsDto MdcNg { get; init; } = SettingsDefaults.MdcNg;
    public AmaneSettingsDto Amane { get; init; } = SettingsDefaults.Amane;
    public string? CurrentMoviePath { get; init; }
    public IReadOnlySet<string>? RequestedFields { get; init; }
    public bool ForceRefresh { get; init; }
    public Func<string, string, CancellationToken, Task>? ProviderLog { get; init; }
    public Func<string, string, CancellationToken, Task>? ProviderDebugLog { get; init; }
    public Func<string, Exception, CancellationToken, Task>? ProviderFailure { get; init; }
    public Func<string, CancellationToken, Task>? ProviderSuccess { get; init; }
    public Func<string, string, string, CancellationToken, Task>? ResponseCapture { get; init; }
    public Func<string, CancellationToken, Task<long?>>? ReadAmaneRemoteTaskId { get; init; }
    public Func<string, long, CancellationToken, Task>? SaveAmaneRemoteTaskId { get; init; }
    public Func<CancellationToken, Task>? ClearAmaneRemoteTaskId { get; init; }
    public ProviderNetworkSettingsDto NetworkSettings => Network ?? ProviderNetworkSettingsDto.Default;

    public int TimeoutSeconds(string provider) =>
        provider.Equals("JavBus", StringComparison.OrdinalIgnoreCase) ? JavBus.TimeoutSeconds
        : provider.Equals("MDC-NG", StringComparison.OrdinalIgnoreCase) ? MdcNg.TimeoutSeconds
        : provider.Equals("Amane", StringComparison.OrdinalIgnoreCase) ? Amane.TimeoutSeconds
        : provider.Equals("DMM", StringComparison.OrdinalIgnoreCase) ? (Dmm ?? SettingsDefaults.Dmm).TimeoutSeconds
        : provider.Equals("JavDB", StringComparison.OrdinalIgnoreCase) ? (JavDb ?? SettingsDefaults.JavDb).TimeoutSeconds
        : MetaTube.TimeoutSeconds;

    public bool DownloadImages(string provider) =>
        provider.Equals("JavBus", StringComparison.OrdinalIgnoreCase) ? JavBus.DownloadImages
        : provider.Equals("MDC-NG", StringComparison.OrdinalIgnoreCase) ? MdcNg.DownloadImages
        : provider.Equals("Amane", StringComparison.OrdinalIgnoreCase) ? Amane.DownloadImages
        : provider.Equals("DMM", StringComparison.OrdinalIgnoreCase) ? (Dmm ?? SettingsDefaults.Dmm).DownloadImages
        : provider.Equals("JavDB", StringComparison.OrdinalIgnoreCase) ? (JavDb ?? SettingsDefaults.JavDb).DownloadImages
        : MetaTube.DownloadImages;
}

public sealed record ProviderConnectionResult(bool Success, string Provider, string Message, long ElapsedMilliseconds);

public sealed class MetadataProviderSettingsService(string databasePath)
{
    public async Task<MetaTubeSettingsDto> ReadMetaTubeAsync() => BuildMetaTube(await ReadAllMetadataValuesAsync());

    private readonly object cacheLock = new();
    private string? cachedValuesStamp;
    private Dictionary<string, string>? cachedValues;

    private async Task<Dictionary<string, string>> ReadAllMetadataValuesAsync(CancellationToken token = default)
    {
        string stamp = ComputeDbStamp(databasePath);
        lock (cacheLock)
        {
            if (cachedValues is not null && string.Equals(cachedValuesStamp, stamp, StringComparison.Ordinal))
                return cachedValues;
        }
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await using var connection = await OpenAsync(SqliteOpenMode.ReadOnly);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Key,ValueJson FROM AppSettings WHERE Key LIKE 'metadata.%'";
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) values[reader.GetString(0)] = reader.GetString(1);
        string afterStamp = ComputeDbStamp(databasePath);
        lock (cacheLock)
        {
            cachedValuesStamp = afterStamp;
            cachedValues = values;
        }
        return values;
    }

    private void InvalidateCache()
    {
        lock (cacheLock)
        {
            cachedValuesStamp = null;
            cachedValues = null;
        }
    }

    private static string ComputeDbStamp(string path)
    {
        static string Part(string p)
        {
            try
            {
                var info = new FileInfo(p);
                return info.Exists ? $"{info.Length}:{info.LastWriteTimeUtc.Ticks}" : "0";
            }
            catch { return "0"; }
        }
        return $"{Part(path)}|{Part(path + "-wal")}";
    }

    public async Task<MetadataProviderContext> ReadAllContextAsync(CancellationToken token = default)
    {
        Dictionary<string, string> values = await ReadAllMetadataValuesAsync(token);
        return new MetadataProviderContext(
            BuildMetaTube(values),
            BuildJavBus(values),
            null,
            BuildWeb(values, "dmm", SettingsDefaults.Dmm),
            BuildWeb(values, "javdb", SettingsDefaults.JavDb),
            BuildNetwork(values))
        {
            MdcNg = BuildMdcNg(values),
            Amane = BuildAmane(values),
        };
    }

    private static MetaTubeSettingsDto BuildMetaTube(IReadOnlyDictionary<string, string> values)
    {
        MetaTubeSettingsDto defaults = SettingsDefaults.Unified.MetaTube;
        string configuredBaseUrl = Text(values, "metadata.metatube.baseUrl", defaults.BaseUrl);
        string baseUrl = ResolveDockerMetaTubeUrl(configuredBaseUrl, defaults.BaseUrl);
        return new(
            Bool(values, "metadata.metatube.enabled", defaults.Enabled),
            NormalizeBaseUrl(baseUrl),
            Math.Clamp(Int(values, "metadata.metatube.timeoutSeconds", defaults.TimeoutSeconds), 15, 180),
            Bool(values, "metadata.metatube.downloadImages", defaults.DownloadImages),
            true,
            Bool(values, "metadata.metatube.autoExecute", defaults.AutoExecute),
            Bool(values, "metadata.metatube.nonDestructive", defaults.NonDestructive),
            Bool(values, "metadata.metatube.skipRepeatedResourceFailures", defaults.SkipRepeatedResourceFailures));
    }

    private static JavBusSettingsDto BuildJavBus(IReadOnlyDictionary<string, string> values)
    {
        JavBusSettingsDto defaults = SettingsDefaults.JavBus;
        return new(
            Bool(values, "metadata.javbus.enabled", defaults.Enabled),
            Math.Clamp(Int(values, "metadata.javbus.priority", defaults.Priority), 1, 99),
            NormalizeBaseUrl(Text(values, "metadata.javbus.baseUrl", defaults.BaseUrl)),
            Math.Clamp(Int(values, "metadata.javbus.timeoutSeconds", defaults.TimeoutSeconds), 10, 180),
            Math.Clamp(Int(values, "metadata.javbus.retryCount", defaults.RetryCount), 0, 3),
            Text(values, "metadata.javbus.cookie", defaults.Cookie),
            Bool(values, "metadata.javbus.downloadImages", defaults.DownloadImages),
            true,
            UrlList(values, "metadata.javbus.mirrorUrls", defaults.MirrorUrls));
    }

    private static MdcNgSettingsDto BuildMdcNg(IReadOnlyDictionary<string, string> values)
    {
        MdcNgSettingsDto defaults = SettingsDefaults.MdcNg;
        MdcNgSettingsDto stored = NormalizeMdcNg(new(
            Bool(values, "metadata.mdcNg.enabled", defaults.Enabled),
            Text(values, "metadata.mdcNg.serviceUrl", defaults.ServiceUrl),
            Text(values, "metadata.mdcNg.apiUrl", defaults.ApiUrl),
            Int(values, "metadata.mdcNg.timeoutSeconds", defaults.TimeoutSeconds),
            Text(values, "metadata.mdcNg.apiKey", defaults.ApiKey),
            Bool(values, "metadata.mdcNg.downloadImages", defaults.DownloadImages),
            JsonValue(values, "metadata.mdcNg.pathMappings", defaults.PathMappings ?? Array.Empty<MdcNgPathMappingDto>())));
        return stored with { Enabled = false };
    }

    private static AmaneSettingsDto BuildAmane(IReadOnlyDictionary<string, string> values)
    {
        AmaneSettingsDto defaults = SettingsDefaults.Amane;
        return NormalizeAmane(new(
            Bool(values, "metadata.amane.enabled", defaults.Enabled),
            Text(values, "metadata.amane.baseUrl", defaults.BaseUrl),
            Text(values, "metadata.amane.apiToken", defaults.ApiToken),
            Int(values, "metadata.amane.timeoutSeconds", defaults.TimeoutSeconds),
            Bool(values, "metadata.amane.downloadImages", defaults.DownloadImages),
            Bool(values, "metadata.amane.fillMissingOnly", defaults.FillMissingOnly),
            Int(values, "metadata.amane.actorProfilePriority", defaults.ActorProfilePriority)));
    }

    private static ProviderNetworkSettingsDto BuildNetwork(IReadOnlyDictionary<string, string> values) =>
        NormalizeNetwork(new(
            Text(values, "metadata.network.proxyMode", ProviderNetworkSettingsDto.Default.ProxyMode),
            Text(values, "metadata.network.proxyUrl", ProviderNetworkSettingsDto.Default.ProxyUrl),
            Text(values, "metadata.network.username", ""),
            Text(values, "metadata.network.password", "")));

    private static WebMetadataSettingsDto BuildWeb(IReadOnlyDictionary<string, string> values, string id, WebMetadataSettingsDto defaults)
    {
        string key = $"metadata.{id}.";
        return new(Bool(values, key + "enabled", defaults.Enabled), Math.Clamp(Int(values, key + "priority", defaults.Priority), 1, 99),
            NormalizeBaseUrl(Text(values, key + "baseUrl", defaults.BaseUrl)), Math.Clamp(Int(values, key + "timeoutSeconds", defaults.TimeoutSeconds), 10, 180),
            Math.Clamp(Int(values, key + "retryCount", defaults.RetryCount), 0, 3), Text(values, key + "cookie", defaults.Cookie),
            Bool(values, key + "downloadImages", defaults.DownloadImages), true, UrlList(values, key + "mirrorUrls", defaults.MirrorUrls));
    }

    private async Task<MetaTubeSettingsDto> ReadMetaTubeUnusedLegacyAsync()
    {
        MetaTubeSettingsDto defaults = SettingsDefaults.Unified.MetaTube;
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await using var connection = await OpenAsync(SqliteOpenMode.ReadOnly);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Key,ValueJson FROM AppSettings WHERE Key LIKE 'metadata.metatube.%'";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) values[reader.GetString(0)] = reader.GetString(1);
        string configuredBaseUrl = Text(values, "metadata.metatube.baseUrl", defaults.BaseUrl);
        string baseUrl = ResolveDockerMetaTubeUrl(configuredBaseUrl, defaults.BaseUrl);
        return new(
            Bool(values, "metadata.metatube.enabled", defaults.Enabled),
            NormalizeBaseUrl(baseUrl),
            Math.Clamp(Int(values, "metadata.metatube.timeoutSeconds", defaults.TimeoutSeconds), 15, 180),
            Bool(values, "metadata.metatube.downloadImages", defaults.DownloadImages),
            true,
            Bool(values, "metadata.metatube.autoExecute", defaults.AutoExecute),
            Bool(values, "metadata.metatube.nonDestructive", defaults.NonDestructive),
            Bool(values, "metadata.metatube.skipRepeatedResourceFailures", defaults.SkipRepeatedResourceFailures));
    }

    private static string ResolveDockerMetaTubeUrl(string configured, string fallback)
    {
        string normalized = configured.Trim().TrimEnd('/');
        bool legacyLoopback = normalized.Equals("http://127.0.0.1:8080", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("http://localhost:8080", StringComparison.OrdinalIgnoreCase);
        bool dockerProviderMode = string.Equals(Environment.GetEnvironmentVariable("LMM_DOCKER_PROVIDER_MODE"), "1", StringComparison.Ordinal);
        string dockerUrl = Environment.GetEnvironmentVariable("LMM_DOCKER_PROVIDER_METATUBE_URL")?.Trim() ?? "";
        // When the fnOS Docker provider is enabled, its Compose service URL is
        // authoritative even if an older settings row still contains a
        // desktop/legacy loopback address (for example 5800/9207).
        if (dockerProviderMode && !string.IsNullOrWhiteSpace(dockerUrl)) return dockerUrl;
        if (!legacyLoopback || !dockerProviderMode)
            return string.IsNullOrWhiteSpace(configured) ? fallback : configured;
        return string.IsNullOrWhiteSpace(dockerUrl) ? configured : dockerUrl;
    }

    public async Task<JavBusSettingsDto> ReadJavBusAsync() => BuildJavBus(await ReadAllMetadataValuesAsync());

    private async Task<JavBusSettingsDto> ReadJavBusUnusedLegacyAsync()
    {
        JavBusSettingsDto defaults = SettingsDefaults.JavBus;
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await using var connection = await OpenAsync(SqliteOpenMode.ReadOnly);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Key,ValueJson FROM AppSettings WHERE Key LIKE 'metadata.javbus.%'";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) values[reader.GetString(0)] = reader.GetString(1);
        return new(
            Bool(values, "metadata.javbus.enabled", defaults.Enabled),
            Math.Clamp(Int(values, "metadata.javbus.priority", defaults.Priority), 1, 99),
            NormalizeBaseUrl(Text(values, "metadata.javbus.baseUrl", defaults.BaseUrl)),
            Math.Clamp(Int(values, "metadata.javbus.timeoutSeconds", defaults.TimeoutSeconds), 10, 180),
            Math.Clamp(Int(values, "metadata.javbus.retryCount", defaults.RetryCount), 0, 3),
            Text(values, "metadata.javbus.cookie", defaults.Cookie),
            Bool(values, "metadata.javbus.downloadImages", defaults.DownloadImages),
            true,
            UrlList(values, "metadata.javbus.mirrorUrls", defaults.MirrorUrls));
    }

    public async Task<MdcNgSettingsDto> ReadMdcNgAsync() => BuildMdcNg(await ReadAllMetadataValuesAsync());

    private async Task<MdcNgSettingsDto> ReadMdcNgUnusedLegacyAsync()
    {
        MdcNgSettingsDto defaults = SettingsDefaults.MdcNg;
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await using var connection = await OpenAsync(SqliteOpenMode.ReadOnly);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Key,ValueJson FROM AppSettings WHERE Key LIKE 'metadata.mdcNg.%'";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) values[reader.GetString(0)] = reader.GetString(1);
        MdcNgSettingsDto stored = NormalizeMdcNg(new(
            Bool(values, "metadata.mdcNg.enabled", defaults.Enabled),
            Text(values, "metadata.mdcNg.serviceUrl", defaults.ServiceUrl),
            Text(values, "metadata.mdcNg.apiUrl", defaults.ApiUrl),
            Int(values, "metadata.mdcNg.timeoutSeconds", defaults.TimeoutSeconds),
            Text(values, "metadata.mdcNg.apiKey", defaults.ApiKey),
            Bool(values, "metadata.mdcNg.downloadImages", defaults.DownloadImages),
            JsonValue(values, "metadata.mdcNg.pathMappings", defaults.PathMappings ?? Array.Empty<MdcNgPathMappingDto>())));
        // Keep legacy configuration for rollback, but never activate the retired source at runtime.
        return stored with { Enabled = false };
    }

    public async Task<AmaneSettingsDto> ReadAmaneAsync() => BuildAmane(await ReadAllMetadataValuesAsync());

    private async Task<AmaneSettingsDto> ReadAmaneUnusedLegacyAsync()
    {
        AmaneSettingsDto defaults = SettingsDefaults.Amane;
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await using var connection = await OpenAsync(SqliteOpenMode.ReadOnly);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Key,ValueJson FROM AppSettings WHERE Key LIKE 'metadata.amane.%'";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) values[reader.GetString(0)] = reader.GetString(1);
        return NormalizeAmane(new(
            Bool(values, "metadata.amane.enabled", defaults.Enabled),
            Text(values, "metadata.amane.baseUrl", defaults.BaseUrl),
            Text(values, "metadata.amane.apiToken", defaults.ApiToken),
            Int(values, "metadata.amane.timeoutSeconds", defaults.TimeoutSeconds),
            Bool(values, "metadata.amane.downloadImages", defaults.DownloadImages),
            Bool(values, "metadata.amane.fillMissingOnly", defaults.FillMissingOnly),
            Int(values, "metadata.amane.actorProfilePriority", defaults.ActorProfilePriority)));
    }

    public async Task<ProviderNetworkSettingsDto> ReadNetworkAsync() => BuildNetwork(await ReadAllMetadataValuesAsync());

    private async Task<ProviderNetworkSettingsDto> ReadNetworkUnusedLegacyAsync()
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await using var connection = await OpenAsync(SqliteOpenMode.ReadOnly);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Key,ValueJson FROM AppSettings WHERE Key LIKE 'metadata.network.%'";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) values[reader.GetString(0)] = reader.GetString(1);
        return NormalizeNetwork(new(
            Text(values, "metadata.network.proxyMode", ProviderNetworkSettingsDto.Default.ProxyMode),
            Text(values, "metadata.network.proxyUrl", ProviderNetworkSettingsDto.Default.ProxyUrl),
            Text(values, "metadata.network.username", ""),
            Text(values, "metadata.network.password", "")));
    }

    public Task<WebMetadataSettingsDto> ReadDmmAsync() => ReadWebAsync("dmm", SettingsDefaults.Dmm);
    public Task<WebMetadataSettingsDto> ReadJavDbAsync() => ReadWebAsync("javdb", SettingsDefaults.JavDb);
    public Task<WebMetadataSettingsDto> ReadMinnanoAsync() => ReadWebAsync("minnano", SettingsDefaults.Minnano);
    public Task<WebMetadataSettingsDto> ReadWikipediaJpAsync() => ReadWebAsync("wikipediaJp", SettingsDefaults.WikipediaJp);

    public async Task<MetaTubeSettingsDto> SaveMetaTubeAsync(MetaTubeSettingsDto input)
    {
        if (!Uri.TryCreate(input.BaseUrl, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https"))
            throw new ArgumentException("MetaTube 地址必须是有效的 HTTP 或 HTTPS URL。");
        var clean = input with {
            BaseUrl = NormalizeBaseUrl(uri.ToString()),
            TimeoutSeconds = Math.Clamp(input.TimeoutSeconds, 15, 180),
            WriteNfo = true,
            NonDestructive = true,
        };
        await using var connection = await OpenAsync(SqliteOpenMode.ReadWrite);
        await using var transaction = await connection.BeginTransactionAsync();
        await StoreAsync(connection, transaction, "metadata.metatube.enabled", clean.Enabled, "boolean");
        await StoreAsync(connection, transaction, "metadata.metatube.baseUrl", clean.BaseUrl, "string");
        await StoreAsync(connection, transaction, "metadata.metatube.timeoutSeconds", clean.TimeoutSeconds, "integer");
        await StoreAsync(connection, transaction, "metadata.metatube.downloadImages", clean.DownloadImages, "boolean");
        await StoreAsync(connection, transaction, "metadata.metatube.writeNfo", clean.WriteNfo, "boolean");
        await StoreAsync(connection, transaction, "metadata.metatube.autoExecute", clean.AutoExecute, "boolean");
        await StoreAsync(connection, transaction, "metadata.metatube.nonDestructive", true, "boolean");
        await StoreAsync(connection, transaction, "metadata.metatube.skipRepeatedResourceFailures", clean.SkipRepeatedResourceFailures, "boolean");
        await transaction.CommitAsync();
        return clean;
    }

    public async Task<JavBusSettingsDto> SaveJavBusAsync(JavBusSettingsDto input)
    {
        JavBusSettingsDto clean = NormalizeJavBus(input);
        await using var connection = await OpenAsync(SqliteOpenMode.ReadWrite);
        await using var transaction = await connection.BeginTransactionAsync();
        await StoreJavBusAsync(connection, transaction, clean);
        await transaction.CommitAsync();
        InvalidateCache();
        return clean;
    }

    public static JavBusSettingsDto NormalizeJavBus(JavBusSettingsDto input)
    {
        if (!Uri.TryCreate(input.BaseUrl, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https"))
            throw new ArgumentException("JavBus 地址必须是有效的 HTTP 或 HTTPS URL。");
        return input with {
            Priority = Math.Clamp(input.Priority, 1, 99),
            BaseUrl = NormalizeBaseUrl(uri.ToString()),
            TimeoutSeconds = Math.Clamp(input.TimeoutSeconds, 10, 180),
            RetryCount = Math.Clamp(input.RetryCount, 0, 3),
            Cookie = input.Cookie?.Trim() ?? "",
            FillMissingOnly = true,
            MirrorUrls = NormalizeUrlList(input.MirrorUrls ?? []),
        };
    }

    public static MdcNgSettingsDto NormalizeMdcNg(MdcNgSettingsDto input)
    {
        string serviceUrl = NormalizeMdcNgServiceUrl(input.ServiceUrl);
        string apiUrl = NormalizeOptionalHttpUrl(input.ApiUrl, SettingsDefaults.MdcNg.ApiUrl, "MDC-NG API 地址");
        return input with {
            ServiceUrl = serviceUrl,
            ApiUrl = apiUrl,
            TimeoutSeconds = Math.Clamp(input.TimeoutSeconds, 10, 600),
            ApiKey = input.ApiKey?.Trim() ?? "",
            DownloadImages = input.DownloadImages,
            PathMappings = MdcNgPathMapper.Normalize(input.PathMappings ?? []),
        };
    }

    public static AmaneSettingsDto NormalizeAmane(AmaneSettingsDto input)
    {
        string url = NormalizeOptionalHttpUrl(input.BaseUrl, SettingsDefaults.Amane.BaseUrl, "Amane 服务地址");
        return input with { BaseUrl = url, ApiToken = input.ApiToken?.Trim() ?? "", TimeoutSeconds = Math.Clamp(input.TimeoutSeconds, 10, 600),
            FillMissingOnly = true, ActorProfilePriority = Math.Clamp(input.ActorProfilePriority, 1, 99) };
    }

    public static async Task StoreAmaneAsync(SqliteConnection connection, System.Data.Common.DbTransaction transaction, AmaneSettingsDto clean)
    {
        await StoreAsync(connection, transaction, "metadata.amane.enabled", clean.Enabled, "boolean");
        await StoreAsync(connection, transaction, "metadata.amane.baseUrl", clean.BaseUrl, "string");
        await StoreAsync(connection, transaction, "metadata.amane.apiToken", clean.ApiToken, "secret");
        await StoreAsync(connection, transaction, "metadata.amane.timeoutSeconds", clean.TimeoutSeconds, "integer");
        await StoreAsync(connection, transaction, "metadata.amane.downloadImages", clean.DownloadImages, "boolean");
        await StoreAsync(connection, transaction, "metadata.amane.fillMissingOnly", true, "boolean");
        await StoreAsync(connection, transaction, "metadata.amane.actorProfilePriority", clean.ActorProfilePriority, "integer");
    }

    private static string NormalizeOptionalHttpUrl(string? value, string fallback, string label)
    {
        string text = (value ?? "").Trim();
        if (string.IsNullOrWhiteSpace(text)) text = fallback;
        if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https"))
            throw new ArgumentException($"{label}必须是有效的 HTTP 或 HTTPS URL。");
        return NormalizeBaseUrl(uri.ToString());
    }

    private static string NormalizeMdcNgServiceUrl(string? value)
    {
        return NormalizeOptionalHttpUrl(value, SettingsDefaults.MdcNg.ServiceUrl, "MDC-NG 服务地址");
    }

    public static async Task StoreMdcNgAsync(SqliteConnection connection, System.Data.Common.DbTransaction transaction, MdcNgSettingsDto clean)
    {
        await StoreAsync(connection, transaction, "metadata.mdcNg.enabled", clean.Enabled, "boolean");
        await StoreAsync(connection, transaction, "metadata.mdcNg.serviceUrl", clean.ServiceUrl, "string");
        await StoreAsync(connection, transaction, "metadata.mdcNg.apiUrl", clean.ApiUrl, "string");
        await StoreAsync(connection, transaction, "metadata.mdcNg.timeoutSeconds", clean.TimeoutSeconds, "integer");
        await StoreAsync(connection, transaction, "metadata.mdcNg.apiKey", clean.ApiKey, "secret");
        await StoreAsync(connection, transaction, "metadata.mdcNg.downloadImages", clean.DownloadImages, "boolean");
        await StoreAsync(connection, transaction, "metadata.mdcNg.pathMappings", clean.PathMappings ?? [], "json");
    }

    public static async Task StoreJavBusAsync(SqliteConnection connection, System.Data.Common.DbTransaction transaction, JavBusSettingsDto clean)
    {
        await StoreAsync(connection, transaction, "metadata.javbus.enabled", clean.Enabled, "boolean");
        await StoreAsync(connection, transaction, "metadata.javbus.priority", clean.Priority, "integer");
        await StoreAsync(connection, transaction, "metadata.javbus.baseUrl", clean.BaseUrl, "string");
        await StoreAsync(connection, transaction, "metadata.javbus.timeoutSeconds", clean.TimeoutSeconds, "integer");
        await StoreAsync(connection, transaction, "metadata.javbus.retryCount", clean.RetryCount, "integer");
        await StoreAsync(connection, transaction, "metadata.javbus.cookie", clean.Cookie, "secret");
        await StoreAsync(connection, transaction, "metadata.javbus.downloadImages", clean.DownloadImages, "boolean");
        await StoreAsync(connection, transaction, "metadata.javbus.fillMissingOnly", true, "boolean");
        await StoreAsync(connection, transaction, "metadata.javbus.mirrorUrls", clean.MirrorUrls ?? [], "json");
    }

    public static WebMetadataSettingsDto NormalizeWeb(WebMetadataSettingsDto input, string provider)
    {
        if (!Uri.TryCreate(input.BaseUrl, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https"))
            throw new ArgumentException($"{provider} 地址必须是有效的 HTTP 或 HTTPS URL。");
        return input with {
            Priority = Math.Clamp(input.Priority, 1, 99),
            BaseUrl = NormalizeBaseUrl(uri.ToString()),
            TimeoutSeconds = Math.Clamp(input.TimeoutSeconds, 10, 180),
            RetryCount = Math.Clamp(input.RetryCount, 0, 3),
            Cookie = input.Cookie?.Trim() ?? "",
            FillMissingOnly = true,
            MirrorUrls = NormalizeUrlList(input.MirrorUrls ?? []),
        };
    }

    public static ProviderNetworkSettingsDto NormalizeNetwork(ProviderNetworkSettingsDto input)
    {
        string mode = input.ProxyMode?.Trim().ToLowerInvariant() switch {
            "direct" => "Direct",
            "manual" => "Manual",
            _ => "System",
        };
        string proxyUrl = (input.ProxyUrl ?? "").Trim();
        if (mode == "Manual" && (!Uri.TryCreate(proxyUrl, UriKind.Absolute, out Uri? proxy) || proxy.Scheme is not ("http" or "https")))
            throw new ArgumentException("手动代理地址必须是有效的 http 或 https URL。");
        return new(mode, mode == "Manual" ? proxyUrl : "", input.Username?.Trim() ?? "", input.Password?.Trim() ?? "");
    }

    public static async Task StoreWebAsync(SqliteConnection connection, System.Data.Common.DbTransaction transaction,
        string id, WebMetadataSettingsDto clean)
    {
        string prefix = $"metadata.{id}.";
        await StoreAsync(connection, transaction, prefix + "enabled", clean.Enabled, "boolean");
        await StoreAsync(connection, transaction, prefix + "priority", clean.Priority, "integer");
        await StoreAsync(connection, transaction, prefix + "baseUrl", clean.BaseUrl, "string");
        await StoreAsync(connection, transaction, prefix + "timeoutSeconds", clean.TimeoutSeconds, "integer");
        await StoreAsync(connection, transaction, prefix + "retryCount", clean.RetryCount, "integer");
        await StoreAsync(connection, transaction, prefix + "cookie", clean.Cookie, "secret");
        await StoreAsync(connection, transaction, prefix + "downloadImages", clean.DownloadImages, "boolean");
        await StoreAsync(connection, transaction, prefix + "fillMissingOnly", true, "boolean");
        await StoreAsync(connection, transaction, prefix + "mirrorUrls", clean.MirrorUrls ?? [], "json");
    }

    public static async Task StoreNetworkAsync(SqliteConnection connection, System.Data.Common.DbTransaction transaction,
        ProviderNetworkSettingsDto clean)
    {
        await StoreAsync(connection, transaction, "metadata.network.proxyMode", clean.ProxyMode, "string");
        await StoreAsync(connection, transaction, "metadata.network.proxyUrl", clean.ProxyUrl, "string");
        await StoreAsync(connection, transaction, "metadata.network.username", clean.Username, "secret");
        await StoreAsync(connection, transaction, "metadata.network.password", clean.Password, "secret");
    }

    public static async Task StoreAsync(SqliteConnection connection, System.Data.Common.DbTransaction transaction,
        string key, object value, string type)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = (SqliteTransaction)transaction;
        command.CommandText = """
            INSERT INTO AppSettings(Key,ValueJson,ValueType,UpdatedAt) VALUES($key,$value,$type,$at)
            ON CONFLICT(Key) DO UPDATE SET ValueJson=excluded.ValueJson,ValueType=excluded.ValueType,UpdatedAt=excluded.UpdatedAt
            """;
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", JsonSerializer.Serialize(value));
        command.Parameters.AddWithValue("$type", type);
        command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync();
    }

    private async Task<SqliteConnection> OpenAsync(SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = databasePath,
            Mode = mode,
            Cache = SqliteCacheMode.Private,
        }.ToString());
        await connection.OpenAsync();
        await SqlitePriority.ConfigureConnectionAsync(connection, mode);
        return connection;
    }

    private async Task<WebMetadataSettingsDto> ReadWebAsync(string id, WebMetadataSettingsDto defaults) =>
        BuildWeb(await ReadAllMetadataValuesAsync(), id, defaults);

    private async Task<WebMetadataSettingsDto> ReadWebUnusedLegacyAsync(string id, WebMetadataSettingsDto defaults)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await using var connection = await OpenAsync(SqliteOpenMode.ReadOnly);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Key,ValueJson FROM AppSettings WHERE Key LIKE $prefix";
        command.Parameters.AddWithValue("$prefix", $"metadata.{id}.%");
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) values[reader.GetString(0)] = reader.GetString(1);
        string key = $"metadata.{id}.";
        return new(Bool(values, key + "enabled", defaults.Enabled), Math.Clamp(Int(values, key + "priority", defaults.Priority), 1, 99),
            NormalizeBaseUrl(Text(values, key + "baseUrl", defaults.BaseUrl)), Math.Clamp(Int(values, key + "timeoutSeconds", defaults.TimeoutSeconds), 10, 180),
            Math.Clamp(Int(values, key + "retryCount", defaults.RetryCount), 0, 3), Text(values, key + "cookie", defaults.Cookie),
            Bool(values, key + "downloadImages", defaults.DownloadImages), true, UrlList(values, key + "mirrorUrls", defaults.MirrorUrls));
    }

    private static string NormalizeBaseUrl(string value) => value.Trim().TrimEnd('/') + "/";
    private static IReadOnlyList<string> NormalizeUrlList(IEnumerable<string> values) =>
        values.Select(value => (value ?? "").Trim()).Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => Uri.TryCreate(value, UriKind.Absolute, out Uri? uri)
                && uri.Scheme is "http" or "https"
                && !uri.PathAndQuery.Contains("://", StringComparison.OrdinalIgnoreCase)
                ? NormalizeBaseUrl(uri.ToString()) : "")
            .Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToArray();
    private static IReadOnlyList<string> UrlList(IReadOnlyDictionary<string, string> values, string key, IReadOnlyList<string>? fallback)
    {
        if (!values.TryGetValue(key, out string? raw)) return fallback ?? [];
        try { return NormalizeUrlList(JsonSerializer.Deserialize<string[]>(raw) ?? []); } catch (JsonException) { return fallback ?? []; }
    }
    private static bool Bool(IReadOnlyDictionary<string, string> values, string key, bool fallback) =>
        values.TryGetValue(key, out string? raw) && JsonSerializer.Deserialize<bool>(raw) is bool value ? value : fallback;
    private static int Int(IReadOnlyDictionary<string, string> values, string key, int fallback) =>
        values.TryGetValue(key, out string? raw) && int.TryParse(raw, out int value) ? value : fallback;
    private static string Text(IReadOnlyDictionary<string, string> values, string key, string fallback) {
        if (!values.TryGetValue(key, out string? raw)) return fallback;
        try { return JsonSerializer.Deserialize<string>(raw) ?? fallback; } catch (JsonException) { return fallback; }
    }
    private static IReadOnlyList<T> JsonValue<T>(IReadOnlyDictionary<string, string> values, string key, IReadOnlyList<T> fallback) {
        if (!values.TryGetValue(key, out string? raw)) return fallback;
        try { return JsonSerializer.Deserialize<T[]>(raw) ?? fallback; } catch (JsonException) { return fallback; }
    }
}
