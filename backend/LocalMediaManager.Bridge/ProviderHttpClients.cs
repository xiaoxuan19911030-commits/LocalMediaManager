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

    private static HttpMessageHandler CreatePooled(ProviderNetworkSettingsDto network, bool automaticRedirects)
    {
        var handler = new HttpClientHandler {
            AllowAutoRedirect = automaticRedirects,
            AutomaticDecompression = DecompressionMethods.All,
            UseCookies = false,
        };
        ApplyProxy(handler, network);
        return handler;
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
