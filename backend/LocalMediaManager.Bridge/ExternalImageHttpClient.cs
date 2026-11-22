using System.Collections.Concurrent;
using System.Net;

namespace LocalMediaManager.Bridge;

internal static class ExternalImageHttpClient
{
    private static readonly ConcurrentDictionary<string, Lazy<SocketsHttpHandler>> PooledHandlers = new(StringComparer.Ordinal);

    public static HttpClient CreateClient(ProviderNetworkSettingsDto network)
    {
        ProviderNetworkSettingsDto clean = MetadataProviderSettingsService.NormalizeNetwork(network);
        string key = $"{clean.ProxyMode}|{clean.ProxyUrl}|{clean.Username}|{clean.Password}";
        SocketsHttpHandler handler = PooledHandlers.GetOrAdd(key, _ => new Lazy<SocketsHttpHandler>(() => CreateSocketsHandler(clean), LazyThreadSafetyMode.ExecutionAndPublication)).Value;
        return new HttpClient(handler, disposeHandler: false);
    }

    private static SocketsHttpHandler CreateSocketsHandler(ProviderNetworkSettingsDto clean)
    {
        var handler = new SocketsHttpHandler {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(60),
            MaxConnectionsPerServer = 16,
        };
        if (clean.ProxyMode.Equals("Direct", StringComparison.OrdinalIgnoreCase)) {
            handler.UseProxy = false;
            return handler;
        }
        handler.UseProxy = true;
        if (!clean.ProxyMode.Equals("Manual", StringComparison.OrdinalIgnoreCase)
            || !Uri.TryCreate(clean.ProxyUrl, UriKind.Absolute, out Uri? proxy)
            || proxy.Scheme is not ("http" or "https")) return handler;
        var resourceProxy = new PublicResourceProxy(proxy);
        if (!string.IsNullOrWhiteSpace(clean.Username))
            resourceProxy.Credentials = new NetworkCredential(clean.Username, clean.Password);
        handler.Proxy = resourceProxy;
        return handler;
    }

    public static SocketsHttpHandler CreateSocketsHandler(string? proxyUrl)
    {
        var handler = new SocketsHttpHandler {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(60),
            ConnectTimeout = TimeSpan.FromSeconds(15),
            MaxConnectionsPerServer = 16,
        };
        if (!Uri.TryCreate(proxyUrl?.Trim(), UriKind.Absolute, out Uri? proxy)
            || proxy.Scheme is not ("http" or "https"))
            return handler;
        handler.UseProxy = true;
        handler.Proxy = new PublicResourceProxy(proxy);
        return handler;
    }

    public static HttpClientHandler CreateHandler(string? proxyUrl)
    {
        var handler = new HttpClientHandler {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
        };
        if (!Uri.TryCreate(proxyUrl?.Trim(), UriKind.Absolute, out Uri? proxy)
            || proxy.Scheme is not ("http" or "https"))
            return handler;
        handler.UseProxy = true;
        handler.Proxy = new PublicResourceProxy(proxy);
        return handler;
    }

    public static HttpClientHandler CreateHandler(ProviderNetworkSettingsDto network)
    {
        var handler = new HttpClientHandler {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
        };
        ProviderNetworkSettingsDto clean = MetadataProviderSettingsService.NormalizeNetwork(network);
        if (clean.ProxyMode.Equals("Direct", StringComparison.OrdinalIgnoreCase)) {
            handler.UseProxy = false;
            return handler;
        }
        handler.UseProxy = true;
        if (!clean.ProxyMode.Equals("Manual", StringComparison.OrdinalIgnoreCase)
            || !Uri.TryCreate(clean.ProxyUrl, UriKind.Absolute, out Uri? proxy)
            || proxy.Scheme is not ("http" or "https")) return handler;
        var resourceProxy = new PublicResourceProxy(proxy);
        if (!string.IsNullOrWhiteSpace(clean.Username))
            resourceProxy.Credentials = new NetworkCredential(clean.Username, clean.Password);
        handler.Proxy = resourceProxy;
        return handler;
    }
}

internal sealed class PublicResourceProxy(Uri proxy) : IWebProxy
{
    public ICredentials? Credentials { get; set; }

    public Uri GetProxy(Uri destination) => IsBypassed(destination) ? destination : proxy;

    public bool IsBypassed(Uri destination)
    {
        string host = destination.Host.Trim().TrimEnd('.');
        if (destination.Scheme is not ("http" or "https") || string.IsNullOrWhiteSpace(host)) return true;
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || !host.Contains('.')) return true;
        if (!IPAddress.TryParse(host, out IPAddress? address)) return host.EndsWith(".local", StringComparison.OrdinalIgnoreCase);
        if (IPAddress.IsLoopback(address)) return true;
        byte[] bytes = address.GetAddressBytes();
        return address.AddressFamily switch {
            System.Net.Sockets.AddressFamily.InterNetwork =>
                bytes[0] == 10
                || bytes[0] == 127
                || bytes[0] == 169 && bytes[1] == 254
                || bytes[0] == 172 && bytes[1] is >= 16 and <= 31
                || bytes[0] == 192 && bytes[1] == 168,
            System.Net.Sockets.AddressFamily.InterNetworkV6 => address.IsIPv6LinkLocal || address.IsIPv6SiteLocal,
            _ => true,
        };
    }
}
