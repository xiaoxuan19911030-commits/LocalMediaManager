using System.Net;

namespace LocalMediaManager.Bridge;

internal static class ExternalImageHttpClient
{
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
