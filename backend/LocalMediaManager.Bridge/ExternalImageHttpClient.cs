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

    public static SocketsHttpHandler CreateSocketsHandler(ProviderNetworkSettingsDto? network) =>
        ProviderHttpClients.CreateSocketsHandler(
            MetadataProviderSettingsService.NormalizeNetwork(network ?? ProviderNetworkSettingsDto.Default),
            allowAutoRedirect: false,
            maxConnectionsPerServer: 16,
            includeImageEnvFallbacks: true,
            pooledConnectionIdleTimeout: TimeSpan.FromSeconds(60));

    public static SocketsHttpHandler CreateSocketsHandler(string? proxyUrl) =>
        ProviderHttpClients.CreateSocketsHandler(
            ProviderNetworkSettingsDto.Default,
            allowAutoRedirect: false,
            maxConnectionsPerServer: 16,
            explicitProxyUrl: proxyUrl,
            includeImageEnvFallbacks: true,
            pooledConnectionIdleTimeout: TimeSpan.FromSeconds(60));
}

internal sealed class PublicResourceProxy(Uri proxy) : IWebProxy
{
    public ICredentials? Credentials { get; set; }

    public Uri GetProxy(Uri destination) => IsBypassed(destination) ? destination : proxy;

    public bool IsBypassed(Uri destination) =>
        destination.Scheme is not ("http" or "https") || ProviderHttpClients.IsInternalHost(destination.Host);
}
