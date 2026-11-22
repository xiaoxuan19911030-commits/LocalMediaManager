using System.Net;
using System.Collections.Concurrent;

namespace LocalMediaManager.Bridge;

internal static class ProviderHttpClients
{
    private static readonly ConcurrentDictionary<string, Lazy<HttpMessageHandler>> Pool = new(StringComparer.Ordinal);

    public static HttpClient Create(int timeoutSeconds, ProviderNetworkSettingsDto? network, string? cookie = null)
    {
        ProviderNetworkSettingsDto clean = MetadataProviderSettingsService.NormalizeNetwork(network ?? ProviderNetworkSettingsDto.Default);
        int timeout = Math.Clamp(timeoutSeconds, 5, 180);
        bool automaticRedirects = string.IsNullOrWhiteSpace(cookie);
        string key = $"{clean.ProxyMode}|{clean.ProxyUrl}|{clean.Username}|{clean.Password}|{automaticRedirects}";
        HttpMessageHandler handler = Pool.GetOrAdd(key, _ => new Lazy<HttpMessageHandler>(() => CreatePooled(clean, automaticRedirects), LazyThreadSafetyMode.ExecutionAndPublication)).Value;
        // Callers configure headers and timeouts per request source. Only the handler
        // can be shared: a sent HttpClient rejects later Timeout changes, and shared
        // DefaultRequestHeaders can leak source cookies into concurrent requests.
        return new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(timeout) };
    }

    public static ProviderNetworkSettingsDto ForEndpoint(string baseUrl, ProviderNetworkSettingsDto? network)
    {
        ProviderNetworkSettingsDto clean = MetadataProviderSettingsService.NormalizeNetwork(network ?? ProviderNetworkSettingsDto.Default);
        if (!clean.ProxyMode.Equals("Manual", StringComparison.OrdinalIgnoreCase)
            || !Uri.TryCreate(baseUrl, UriKind.Absolute, out Uri? uri)
            || !IsInternalHost(uri.Host))
            return clean;
        return ProviderNetworkSettingsDto.Default with { ProxyMode = "Direct" };
    }

    private static bool IsInternalHost(string host)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.Equals("metatube", StringComparison.OrdinalIgnoreCase)
            || host.Equals("amane", StringComparison.OrdinalIgnoreCase)) return true;
        if (!IPAddress.TryParse(host, out IPAddress? address)) return false;
        if (IPAddress.IsLoopback(address)) return true;
        byte[] bytes = address.GetAddressBytes();
        return address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
            && (bytes[0] == 10 || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
                || (bytes[0] == 192 && bytes[1] == 168));
    }

    private static HttpMessageHandler CreatePooled(ProviderNetworkSettingsDto network, bool automaticRedirects)
    {
        var handler = new SocketsHttpHandler {
            AllowAutoRedirect = automaticRedirects,
            AutomaticDecompression = DecompressionMethods.All,
            UseCookies = false,
            // Long-lived shared handlers must recycle connections so DNS/IP changes
            // of providers (and NAS-side proxies) are picked up without a restart.
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(90),
            ConnectTimeout = TimeSpan.FromSeconds(15),
        };
        ApplyProxy(handler, network);
        return handler;
    }

    public static void ApplyProxy(SocketsHttpHandler handler, ProviderNetworkSettingsDto? network)
    {
        ProviderNetworkSettingsDto clean = MetadataProviderSettingsService.NormalizeNetwork(network ?? ProviderNetworkSettingsDto.Default);
        if (clean.ProxyMode.Equals("Direct", StringComparison.OrdinalIgnoreCase)) {
            handler.UseProxy = false;
            return;
        }
        handler.UseProxy = true;
        if (!clean.ProxyMode.Equals("Manual", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(clean.ProxyUrl))
            return;

        var proxy = new WebProxy(clean.ProxyUrl);
        if (!string.IsNullOrWhiteSpace(clean.Username))
            proxy.Credentials = new NetworkCredential(clean.Username, clean.Password);
        handler.Proxy = proxy;
    }

    public static void ApplyProxy(HttpClientHandler handler, ProviderNetworkSettingsDto? network)
    {
        ProviderNetworkSettingsDto clean = MetadataProviderSettingsService.NormalizeNetwork(network ?? ProviderNetworkSettingsDto.Default);
        if (clean.ProxyMode.Equals("Direct", StringComparison.OrdinalIgnoreCase)) {
            handler.UseProxy = false;
            return;
        }
        handler.UseProxy = true;
        if (!clean.ProxyMode.Equals("Manual", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(clean.ProxyUrl))
            return;

        var proxy = new WebProxy(clean.ProxyUrl);
        if (!string.IsNullOrWhiteSpace(clean.Username))
            proxy.Credentials = new NetworkCredential(clean.Username, clean.Password);
        handler.Proxy = proxy;
    }
}
