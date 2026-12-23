using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Hosting;

namespace LocalMediaManager.Bridge;

/// <summary>
/// Lightweight, private-network-only HTTP/HTTPS forward proxy relay built into Bridge.
/// Docker scraper containers (Amane / MetaTube) point their HTTP_PROXY / HTTPS_PROXY
/// to http://host.docker.internal:47839 once, and this relay dynamically follows LMM's live
/// ProviderNetworkSettings (System / Manual / Direct + directBypassDomains) without container
/// recreation or Clash LAN-toggle requirements.
/// </summary>
public sealed class LocalProxyRelayService : BackgroundService
{
    public const int DefaultPort = 47839;
    public const string DefaultContainerRelayUrl = "http://host.docker.internal:47839";

    internal static volatile int ActiveListeningPort;

    private const int MaxHeaderBytes = 64 * 1024;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan HeaderReadTimeout = TimeSpan.FromSeconds(15);
    private readonly Func<Task<ProviderNetworkSettingsDto>> readNetworkAsync;
    private readonly IPAddress? bindAddress;
    private readonly int? portOverride;
    private readonly bool allowLoopbackTargetsForTests;
    private readonly AutoProxyResolver resolver;
    private TcpListener? listener;

    public LocalProxyRelayService(
        Func<Task<ProviderNetworkSettingsDto>> readNetworkAsync,
        IPAddress? bindAddress = null,
        int? portOverride = null,
        bool allowLoopbackTargetsForTests = false)
        : this(readNetworkAsync, bindAddress, portOverride, allowLoopbackTargetsForTests, autoProxyResolver: null)
    {
    }

    internal LocalProxyRelayService(
        Func<Task<ProviderNetworkSettingsDto>> readNetworkAsync,
        IPAddress? bindAddress,
        int? portOverride,
        bool allowLoopbackTargetsForTests,
        AutoProxyResolver? autoProxyResolver)
    {
        this.readNetworkAsync = readNetworkAsync;
        this.bindAddress = bindAddress;
        this.portOverride = portOverride;
        this.allowLoopbackTargetsForTests = allowLoopbackTargetsForTests;
        resolver = autoProxyResolver ?? AutoProxyResolver.Shared;
    }

    public int ListeningPort { get; private set; }
    public bool IsListening => listener is not null && ListeningPort > 0;

    internal static int ResolveConfiguredPort()
    {
        string? raw = Environment.GetEnvironmentVariable("LMM_PROXY_RELAY_PORT")?.Trim();
        if (string.IsNullOrWhiteSpace(raw)) return DefaultPort;
        if (raw is "0" || raw.Equals("off", StringComparison.OrdinalIgnoreCase) || raw.Equals("disabled", StringComparison.OrdinalIgnoreCase))
            return 0;
        return int.TryParse(raw, out int parsed) && parsed is >= 1024 and <= 65535 ? parsed : DefaultPort;
    }

    internal static IPAddress ResolveDefaultBindAddress()
    {
        string? explicitBind = Environment.GetEnvironmentVariable("LMM_PROXY_RELAY_BIND")?.Trim();
        if (!string.IsNullOrWhiteSpace(explicitBind) && IPAddress.TryParse(explicitBind, out IPAddress? parsed))
            return parsed;
        // On Linux Docker/NAS containers, listen on Any so published host port 47839 receives Docker-bridge traffic
        // (still guarded by IsAllowedClientAddress). On Windows Desktop, Loopback avoids Firewall popups while
        // Docker Desktop forwards host.docker.internal:47839 straight to host 127.0.0.1:47839.
        return OperatingSystem.IsLinux() ? IPAddress.Any : IPAddress.Loopback;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        int port = portOverride ?? ResolveConfiguredPort();
        if (port == 0 && !portOverride.HasValue)
        {
            RuntimeLogHub.WriteApp("INFO", "proxy_relay", "LMM 本地代理中继已通过 LMM_PROXY_RELAY_PORT=0 禁用。");
            return;
        }
        IPAddress address = bindAddress ?? ResolveDefaultBindAddress();
        var server = new TcpListener(address, port);
        try
        {
            server.Start();
            listener = server;
            ListeningPort = ((IPEndPoint)server.LocalEndpoint).Port;
            ActiveListeningPort = ListeningPort;
            RuntimeLogHub.WriteApp("INFO", "proxy_relay", $"LMM 本地代理中继已启动：{address}:{ListeningPort}");
        }
        catch (Exception error)
        {
            RuntimeLogHub.WriteApp("WARN", "proxy_relay", $"LMM 本地代理中继启动失败（端口 {port}）：{error.Message}");
            try { server.Stop(); } catch { }
            return;
        }

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await server.AcceptTcpClientAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException)
                {
                    if (stoppingToken.IsCancellationRequested) break;
                    await Task.Delay(100, stoppingToken).ConfigureAwait(false);
                    continue;
                }
                _ = Task.Run(() => HandleClientSafeAsync(client, stoppingToken), CancellationToken.None);
            }
        }
        finally
        {
            listener = null;
            if (ActiveListeningPort == ListeningPort) ActiveListeningPort = 0;
            ListeningPort = 0;
            try { server.Stop(); } catch { }
        }
    }

    private async Task HandleClientSafeAsync(TcpClient client, CancellationToken stoppingToken)
    {
        using (client)
        {
            try
            {
                if (client.Client.RemoteEndPoint is IPEndPoint remote && !IsAllowedClientAddress(remote.Address))
                    return;

                client.NoDelay = true;
                using NetworkStream clientStream = client.GetStream();
                (string headerBlock, byte[] leftover) = await ReadHttpHeaderBlockAsync(clientStream, stoppingToken).ConfigureAwait(false);
                if (string.IsNullOrEmpty(headerBlock)) return;

                string[] lines = headerBlock.Split("\r\n", StringSplitOptions.None);
                if (lines.Length == 0) return;
                string[] requestLine = lines[0].Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
                if (requestLine.Length < 3)
                {
                    await WriteErrorResponseAsync(clientStream, 400, "Bad Request", "Invalid HTTP request line.", stoppingToken).ConfigureAwait(false);
                    return;
                }

                string method = requestLine[0].Trim();
                string rawTarget = requestLine[1].Trim();
                string httpVersion = requestLine[2].Trim();

                if (method.Equals("CONNECT", StringComparison.OrdinalIgnoreCase))
                {
                    if (!TryParseAuthority(rawTarget, 443, out string targetHost, out int targetPort))
                    {
                        await WriteErrorResponseAsync(clientStream, 400, "Bad Request", "Invalid CONNECT authority.", stoppingToken).ConfigureAwait(false);
                        return;
                    }
                    if (!allowLoopbackTargetsForTests && ProviderHttpClients.IsInternalHost(targetHost))
                    {
                        await WriteErrorResponseAsync(clientStream, 403, "Forbidden", "已拦截对内网或本机地址的代理转发请求。", stoppingToken).ConfigureAwait(false);
                        return;
                    }
                    Uri syntheticUri = new($"https://{FormatHostForUri(targetHost)}:{targetPort}/");
                    (Uri? upstreamProxy, string? proxyAuth, string? socksUser, string? socksPass) = await ResolveUpstreamProxyWithCredentialsAsync(syntheticUri, targetHost).ConfigureAwait(false);
                    await HandleConnectAsync(clientStream, targetHost, targetPort, upstreamProxy, proxyAuth, socksUser, socksPass, leftover, stoppingToken).ConfigureAwait(false);
                    return;
                }

                if (!Uri.TryCreate(rawTarget, UriKind.Absolute, out Uri? targetUri)
                    || targetUri.Scheme is not ("http" or "https"))
                {
                    await WriteErrorResponseAsync(clientStream, 400, "Bad Request", "Proxy requires an absolute http:// or https:// URI.", stoppingToken).ConfigureAwait(false);
                    return;
                }
                if (!allowLoopbackTargetsForTests && ProviderHttpClients.IsInternalHost(targetUri.Host))
                {
                    await WriteErrorResponseAsync(clientStream, 403, "Forbidden", "已拦截对内网或本机地址的代理转发请求。", stoppingToken).ConfigureAwait(false);
                    return;
                }

                (Uri? httpUpstreamProxy, string? httpProxyAuth, string? httpSocksUser, string? httpSocksPass) = await ResolveUpstreamProxyWithCredentialsAsync(targetUri, targetUri.Host).ConfigureAwait(false);
                await HandleHttpForwardAsync(clientStream, method, targetUri, httpVersion, lines, leftover, httpUpstreamProxy, httpProxyAuth, httpSocksUser, httpSocksPass, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            catch (SocketException) { }
            catch (Exception error)
            {
                RuntimeLogHub.WriteApp("DEBUG", "proxy_relay", $"代理连接处理异常：{error.Message}");
            }
        }
    }

    private async Task HandleConnectAsync(
        NetworkStream clientStream,
        string targetHost,
        int targetPort,
        Uri? upstreamProxy,
        string? proxyAuth,
        string? socksUser,
        string? socksPass,
        byte[] leftover,
        CancellationToken stoppingToken)
    {
        try
        {
            if (upstreamProxy is not null)
            {
                using TcpClient upstream = await ConnectWithTimeoutAsync(upstreamProxy.Host, upstreamProxy.Port, verifyPublicIp: false, stoppingToken).ConfigureAwait(false);
                using NetworkStream upstreamStream = upstream.GetStream();
                if (IsSocks5Scheme(upstreamProxy.Scheme))
                {
                    await EstablishSocks5ConnectAsync(upstreamStream, targetHost, targetPort, socksUser, socksPass, stoppingToken).ConfigureAwait(false);
                    byte[] okSocks = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n");
                    await clientStream.WriteAsync(okSocks, stoppingToken).ConfigureAwait(false);
                    if (leftover.Length > 0)
                        await upstreamStream.WriteAsync(leftover, stoppingToken).ConfigureAwait(false);
                    await SpliceBidirectionalAsync(clientStream, upstreamStream, stoppingToken).ConfigureAwait(false);
                    return;
                }
                var sb = new StringBuilder();
                string authority = $"{FormatHostForUri(targetHost)}:{targetPort}";
                sb.Append("CONNECT ").Append(authority).Append(" HTTP/1.1\r\n");
                sb.Append("Host: ").Append(authority).Append("\r\n");
                sb.Append("Proxy-Connection: Keep-Alive\r\n");
                if (!string.IsNullOrEmpty(proxyAuth))
                    sb.Append("Proxy-Authorization: ").Append(proxyAuth).Append("\r\n");
                sb.Append("\r\n");
                byte[] connectBytes = Encoding.ASCII.GetBytes(sb.ToString());
                await upstreamStream.WriteAsync(connectBytes, stoppingToken).ConfigureAwait(false);
                await upstreamStream.FlushAsync(stoppingToken).ConfigureAwait(false);

                (string upstreamHead, byte[] upstreamLeftover) = await ReadHttpHeaderBlockAsync(upstreamStream, stoppingToken).ConfigureAwait(false);
                int statusCode = ParseHttpStatusCode(upstreamHead);
                if (statusCode is < 200 or >= 300)
                {
                    string safeStatus = statusCode > 0 ? $"HTTP/1.1 {statusCode} Upstream Proxy Error" : "HTTP/1.1 502 Bad Gateway";
                    byte[] errBytes = Encoding.ASCII.GetBytes($"{safeStatus}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                    await clientStream.WriteAsync(errBytes, stoppingToken).ConfigureAwait(false);
                    return;
                }

                byte[] okBytes = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n");
                await clientStream.WriteAsync(okBytes, stoppingToken).ConfigureAwait(false);
                if (upstreamLeftover.Length > 0)
                    await clientStream.WriteAsync(upstreamLeftover, stoppingToken).ConfigureAwait(false);
                if (leftover.Length > 0)
                    await upstreamStream.WriteAsync(leftover, stoppingToken).ConfigureAwait(false);
                await SpliceBidirectionalAsync(clientStream, upstreamStream, stoppingToken).ConfigureAwait(false);
                return;
            }

            using TcpClient directUpstream = await ConnectWithTimeoutAsync(targetHost, targetPort, verifyPublicIp: !allowLoopbackTargetsForTests, stoppingToken).ConfigureAwait(false);
            using NetworkStream directStream = directUpstream.GetStream();
            byte[] established = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n");
            await clientStream.WriteAsync(established, stoppingToken).ConfigureAwait(false);
            if (leftover.Length > 0)
                await directStream.WriteAsync(leftover, stoppingToken).ConfigureAwait(false);
            await SpliceBidirectionalAsync(clientStream, directStream, stoppingToken).ConfigureAwait(false);
        }
        catch (UnauthorizedAccessException error)
        {
            await WriteErrorResponseAsync(clientStream, 403, "Forbidden", error.Message, stoppingToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is SocketException or IOException or TimeoutException)
        {
            if (upstreamProxy is not null) resolver.Invalidate();
            await WriteErrorResponseAsync(clientStream, 502, "Bad Gateway", $"上游代理连接失败：{BridgeErrorText.Describe(error)}", stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task HandleHttpForwardAsync(
        NetworkStream clientStream,
        string method,
        Uri targetUri,
        string httpVersion,
        string[] lines,
        byte[] leftover,
        Uri? upstreamProxy,
        string? proxyAuth,
        string? socksUser,
        string? socksPass,
        CancellationToken stoppingToken)
    {
        try
        {
            bool viaHttpProxy = upstreamProxy is not null && !IsSocks5Scheme(upstreamProxy.Scheme);
            bool viaSocks5Proxy = upstreamProxy is not null && IsSocks5Scheme(upstreamProxy.Scheme);
            using TcpClient upstream = viaHttpProxy || viaSocks5Proxy
                ? await ConnectWithTimeoutAsync(upstreamProxy!.Host, upstreamProxy.Port, verifyPublicIp: false, stoppingToken).ConfigureAwait(false)
                : await ConnectWithTimeoutAsync(targetUri.Host, targetUri.Port, verifyPublicIp: !allowLoopbackTargetsForTests, stoppingToken).ConfigureAwait(false);

            using NetworkStream upstreamStream = upstream.GetStream();
            if (viaSocks5Proxy)
                await EstablishSocks5ConnectAsync(upstreamStream, targetUri.Host, targetUri.Port, socksUser, socksPass, stoppingToken).ConfigureAwait(false);

            var sb = new StringBuilder();
            string requestTarget = viaHttpProxy ? targetUri.AbsoluteUri : targetUri.PathAndQuery;
            sb.Append(method).Append(' ').Append(requestTarget).Append(' ').Append(httpVersion).Append("\r\n");

            bool hasHostHeader = false;
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i];
                if (string.IsNullOrEmpty(line)) continue;
                int colon = line.IndexOf(':');
                if (colon <= 0) continue;
                string name = line[..colon].Trim();
                if (name.Equals("Proxy-Connection", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("Proxy-Authorization", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("Connection", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (name.Equals("Host", StringComparison.OrdinalIgnoreCase))
                    hasHostHeader = true;
                sb.Append(line).Append("\r\n");
            }
            if (!hasHostHeader)
            {
                string hostHeader = targetUri.IsDefaultPort
                    ? FormatHostForUri(targetUri.Host)
                    : $"{FormatHostForUri(targetUri.Host)}:{targetUri.Port}";
                sb.Append("Host: ").Append(hostHeader).Append("\r\n");
            }
            if (viaHttpProxy && !string.IsNullOrEmpty(proxyAuth))
                sb.Append("Proxy-Authorization: ").Append(proxyAuth).Append("\r\n");
            sb.Append("Connection: close\r\n\r\n");

            byte[] headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
            await upstreamStream.WriteAsync(headerBytes, stoppingToken).ConfigureAwait(false);
            if (leftover.Length > 0)
                await upstreamStream.WriteAsync(leftover, stoppingToken).ConfigureAwait(false);
            await upstreamStream.FlushAsync(stoppingToken).ConfigureAwait(false);

            await SpliceBidirectionalAsync(clientStream, upstreamStream, stoppingToken).ConfigureAwait(false);
        }
        catch (UnauthorizedAccessException error)
        {
            await WriteErrorResponseAsync(clientStream, 403, "Forbidden", error.Message, stoppingToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is SocketException or IOException or TimeoutException)
        {
            if (upstreamProxy is not null) resolver.Invalidate();
            await WriteErrorResponseAsync(clientStream, 502, "Bad Gateway", $"上游请求失败：{BridgeErrorText.Describe(error)}", stoppingToken).ConfigureAwait(false);
        }
    }

    internal async Task<(Uri? ProxyUri, string? BasicAuthHeader)> ResolveUpstreamProxyAsync(Uri targetUri, string targetHost)
    {
        (Uri? proxy, string? basicAuth, _, _) = await ResolveUpstreamProxyWithCredentialsAsync(targetUri, targetHost).ConfigureAwait(false);
        return (proxy, basicAuth);
    }

    internal async Task<(Uri? ProxyUri, string? BasicAuthHeader, string? User, string? Pass)> ResolveUpstreamProxyWithCredentialsAsync(Uri targetUri, string targetHost)
    {
        ProviderNetworkSettingsDto network;
        try { network = MetadataProviderSettingsService.NormalizeNetwork(await readNetworkAsync().ConfigureAwait(false)); }
        catch { network = ProviderNetworkSettingsDto.Default; }

        if (network.ProxyMode.Equals("Direct", StringComparison.OrdinalIgnoreCase))
            return (null, null, null, null);

        if (!allowLoopbackTargetsForTests && NetworkChannelPolicy.IsAlwaysDirectHost(targetHost, network.DirectBypassDomains))
            return (null, null, null, null);

        if (network.ProxyMode.Equals("Manual", StringComparison.OrdinalIgnoreCase))
        {
            if (Uri.TryCreate(network.ProxyUrl, UriKind.Absolute, out Uri? manualUri)
                && ProviderHttpClients.IsSupportedProxyScheme(manualUri.Scheme)
                && !IsSelfRelayUri(manualUri))
            {
                (string? embUser, string? embPass) = ProviderHttpClients.ExtractUriCredentials(manualUri);
                string? user = !string.IsNullOrEmpty(network.Username) ? network.Username : embUser;
                string? pass = !string.IsNullOrEmpty(network.Username) ? network.Password : embPass;
                string? auth = BuildBasicProxyAuth(user, pass, manualUri);
                return (manualUri, auth, user, pass);
            }
            return (null, null, null, null);
        }

        if (network.ProxyMode.Equals("System", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                AutoProxyResolution resolved = await resolver.ResolveAsync(
                    network, includeImageEnvFallbacks: false, forceRefresh: false, allowAutoSave: true).ConfigureAwait(false);
                if (resolved.ProxyUri is { } autoProxy && !IsSelfRelayUri(autoProxy))
                {
                    string? credUser = null;
                    string? credPass = null;
                    if (resolved.EffectiveChannel.Equals("SavedManual", StringComparison.OrdinalIgnoreCase))
                    {
                        credUser = network.Username;
                        credPass = network.Password;
                    }
                    else if (resolved.Credentials?.GetCredential(autoProxy, "Basic") is { } netCred && !string.IsNullOrWhiteSpace(netCred.UserName))
                    {
                        credUser = netCred.UserName;
                        credPass = netCred.Password;
                    }
                    else
                    {
                        (credUser, credPass) = ProviderHttpClients.ExtractUriCredentials(autoProxy);
                    }
                    string? auth = BuildBasicProxyAuth(credUser, credPass, autoProxy);
                    return (autoProxy, auth, credUser, credPass);
                }
            }
            catch { }
        }

        return (null, null, null, null);
    }

    private static bool IsSocks5Scheme(string? scheme) =>
        scheme is not null && (scheme.Equals("socks5", StringComparison.OrdinalIgnoreCase) || scheme.Equals("socks5h", StringComparison.OrdinalIgnoreCase));

    private static async Task EstablishSocks5ConnectAsync(
        NetworkStream stream,
        string targetHost,
        int targetPort,
        string? user,
        string? pass,
        CancellationToken stoppingToken)
    {
        bool hasUserPass = !string.IsNullOrEmpty(user);
        byte[] greeting = hasUserPass ? [0x05, 0x02, 0x00, 0x02] : [0x05, 0x01, 0x00];
        await stream.WriteAsync(greeting, stoppingToken).ConfigureAwait(false);
        byte[] methodReply = new byte[2];
        await stream.ReadExactlyAsync(methodReply, stoppingToken).ConfigureAwait(false);
        if (methodReply[0] != 0x05 || methodReply[1] == 0xFF)
            throw new IOException("SOCKS5 上游代理拒绝了认证方式。");
        if (methodReply[1] == 0x02)
        {
            if (!hasUserPass) throw new IOException("SOCKS5 上游代理需要用户名和密码。");
            byte[] uBytes = Encoding.UTF8.GetBytes(user!);
            byte[] pBytes = Encoding.UTF8.GetBytes(pass ?? string.Empty);
            if (uBytes.Length > 255 || pBytes.Length > 255) throw new IOException("SOCKS5 认证凭据过长。");
            byte[] authReq = new byte[3 + uBytes.Length + pBytes.Length];
            authReq[0] = 0x01;
            authReq[1] = (byte)uBytes.Length;
            uBytes.CopyTo(authReq, 2);
            authReq[2 + uBytes.Length] = (byte)pBytes.Length;
            pBytes.CopyTo(authReq, 3 + uBytes.Length);
            await stream.WriteAsync(authReq, stoppingToken).ConfigureAwait(false);
            byte[] authReply = new byte[2];
            await stream.ReadExactlyAsync(authReply, stoppingToken).ConfigureAwait(false);
            if (authReply[1] != 0x00) throw new IOException("SOCKS5 上游代理用户名或密码错误。");
        }
        else if (methodReply[1] != 0x00)
        {
            throw new IOException("SOCKS5 上游代理返回了不支持的认证方式。");
        }

        byte[] hostBytes = Encoding.ASCII.GetBytes(targetHost);
        if (hostBytes.Length is 0 or > 255) throw new IOException("目标主机名无效。");
        byte[] req = new byte[7 + hostBytes.Length];
        req[0] = 0x05; req[1] = 0x01; req[2] = 0x00; req[3] = 0x03; req[4] = (byte)hostBytes.Length;
        hostBytes.CopyTo(req, 5);
        req[5 + hostBytes.Length] = (byte)((targetPort >> 8) & 0xFF);
        req[6 + hostBytes.Length] = (byte)(targetPort & 0xFF);
        await stream.WriteAsync(req, stoppingToken).ConfigureAwait(false);

        byte[] replyHead = new byte[4];
        await stream.ReadExactlyAsync(replyHead, stoppingToken).ConfigureAwait(false);
        if (replyHead[0] != 0x05 || replyHead[1] != 0x00)
            throw new IOException($"SOCKS5 上游代理连接目标失败（错误码 0x{replyHead[1]:X2}）。");
        int addrLen = replyHead[3] switch { 0x01 => 4, 0x04 => 16, 0x03 => -1, _ => throw new IOException("SOCKS5 响应地址类型无效。") };
        if (addrLen < 0)
        {
            byte[] lenBuf = new byte[1];
            await stream.ReadExactlyAsync(lenBuf, stoppingToken).ConfigureAwait(false);
            addrLen = lenBuf[0];
        }
        byte[] discard = new byte[addrLen + 2];
        await stream.ReadExactlyAsync(discard, stoppingToken).ConfigureAwait(false);
    }

    private bool IsSelfRelayUri(Uri proxyUri)
    {
        int activePort = ListeningPort > 0 ? ListeningPort : DefaultPort;
        if (proxyUri.Port != activePort) return false;
        return AutoProxyResolver.IsSelfRelayHost(proxyUri.Host);
    }

    internal static bool IsAllowedClientAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return ProviderHttpClients.IsInternalHost(address.ToString());
    }

    private static async Task<TcpClient> ConnectWithTimeoutAsync(string host, int port, bool verifyPublicIp, CancellationToken stoppingToken)
    {
        if (!verifyPublicIp)
        {
            int activeRelayPort = ActiveListeningPort > 0 ? ActiveListeningPort : DefaultPort;
            if ((port == activeRelayPort || port == DefaultPort) && AutoProxyResolver.IsSelfRelayHost(host))
                throw new UnauthorizedAccessException("已拦截指向内置代理中继自身的循环连接。");
            var directClient = new TcpClient { NoDelay = true };
            try {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                cts.CancelAfter(ConnectTimeout);
                await directClient.ConnectAsync(host, port, cts.Token).ConfigureAwait(false);
                return directClient;
            } catch {
                directClient.Dispose();
                throw;
            }
        }
        IPAddress[] addresses;
        using (var dnsCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken))
        {
            dnsCts.CancelAfter(ConnectTimeout);
            addresses = await Dns.GetHostAddressesAsync(host, dnsCts.Token).ConfigureAwait(false);
        }
        if (addresses.Length == 0)
            throw new SocketException((int)SocketError.HostNotFound);
        foreach (IPAddress ip in addresses)
        {
            IPAddress check = ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
            if (ProviderHttpClients.IsInternalHost(check.ToString()))
                throw new UnauthorizedAccessException("已拦截对内网/本机地址的代理转发请求。");
        }
        // Prefer IPv4 first and fall back across all resolved addresses with a fresh TcpClient
        // and per-attempt timeout so a dead IPv6/IPv4 record never poisons subsequent attempts.
        IPAddress[] ordered = addresses
            .OrderBy(ip => ip.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)
            .ToArray();
        TimeSpan perAttemptTimeout = ordered.Length > 1
            ? TimeSpan.FromMilliseconds(Math.Max(2500, ConnectTimeout.TotalMilliseconds / Math.Min(ordered.Length, 3)))
            : ConnectTimeout;
        Exception? lastError = null;
        foreach (IPAddress candidateIp in ordered)
        {
            stoppingToken.ThrowIfCancellationRequested();
            var attemptClient = new TcpClient { NoDelay = true };
            try {
                using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                attemptCts.CancelAfter(perAttemptTimeout);
                await attemptClient.ConnectAsync(candidateIp, port, attemptCts.Token).ConfigureAwait(false);
                return attemptClient;
            } catch (Exception ex) when (ex is SocketException or IOException || (ex is OperationCanceledException && !stoppingToken.IsCancellationRequested)) {
                attemptClient.Dispose();
                lastError = ex is OperationCanceledException
                    ? new TimeoutException($"连接 {candidateIp}:{port} 超时。")
                    : ex;
            } catch {
                attemptClient.Dispose();
                throw;
            }
        }
        throw lastError ?? new SocketException((int)SocketError.HostUnreachable);
    }

    private static async Task SpliceBidirectionalAsync(NetworkStream clientStream, NetworkStream upstreamStream, CancellationToken stoppingToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        Task c2u = CopyOneWayAsync(clientStream, upstreamStream, linked.Token);
        Task u2c = CopyOneWayAsync(upstreamStream, clientStream, linked.Token);
        await Task.WhenAny(c2u, u2c).ConfigureAwait(false);
        try { await Task.Delay(150, stoppingToken).ConfigureAwait(false); } catch { }
        linked.Cancel();
        try { await Task.WhenAll(c2u, u2c).ConfigureAwait(false); } catch { }
    }

    private static async Task CopyOneWayAsync(NetworkStream source, NetworkStream destination, CancellationToken token)
    {
        try
        {
            await source.CopyToAsync(destination, 16 * 1024, token).ConfigureAwait(false);
            await destination.FlushAsync(token).ConfigureAwait(false);
        }
        catch { }
    }

    private static async Task<(string Headers, byte[] Leftover)> ReadHttpHeaderBlockAsync(NetworkStream stream, CancellationToken stoppingToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        cts.CancelAfter(HeaderReadTimeout);
        byte[] buffer = new byte[4096];
        using var ms = new MemoryStream();
        while (ms.Length < MaxHeaderBytes)
        {
            int read = await stream.ReadAsync(buffer, cts.Token).ConfigureAwait(false);
            if (read <= 0) break;
            ms.Write(buffer, 0, read);
            byte[] current = ms.GetBuffer();
            int len = (int)ms.Length;
            int headerEnd = FindHeaderTerminator(current, len);
            if (headerEnd >= 0)
            {
                string headers = Encoding.ASCII.GetString(current, 0, headerEnd);
                int bodyOffset = headerEnd + 4;
                byte[] leftover = bodyOffset < len ? current[bodyOffset..len] : [];
                return (headers, leftover);
            }
        }
        return (string.Empty, []);
    }

    private static int FindHeaderTerminator(byte[] buffer, int length)
    {
        for (int i = 0; i <= length - 4; i++)
        {
            if (buffer[i] == '\r' && buffer[i + 1] == '\n' && buffer[i + 2] == '\r' && buffer[i + 3] == '\n')
                return i;
        }
        return -1;
    }

    private static bool TryParseAuthority(string authority, int defaultPort, out string host, out int port)
    {
        host = string.Empty;
        port = defaultPort;
        if (string.IsNullOrWhiteSpace(authority)) return false;
        if (authority.StartsWith('['))
        {
            int close = authority.IndexOf(']');
            if (close <= 1) return false;
            host = authority[1..close];
            if (close + 1 < authority.Length)
            {
                if (authority[close + 1] != ':' || !int.TryParse(authority[(close + 2)..], out port) || port is < 1 or > 65535)
                    return false;
            }
            return host.Length > 0;
        }
        int colon = authority.LastIndexOf(':');
        if (colon > 0)
        {
            host = authority[..colon].Trim();
            if (!int.TryParse(authority[(colon + 1)..], out port) || port is < 1 or > 65535)
                return false;
            return host.Length > 0;
        }
        host = authority.Trim();
        return host.Length > 0;
    }

    private static string FormatHostForUri(string host) =>
        host.Contains(':') && !host.StartsWith('[') ? $"[{host}]" : host;

    private static int ParseHttpStatusCode(string headers)
    {
        if (string.IsNullOrWhiteSpace(headers)) return 0;
        int endOfFirst = headers.IndexOf("\r\n", StringComparison.Ordinal);
        string firstLine = endOfFirst > 0 ? headers[..endOfFirst] : headers;
        string[] parts = firstLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && int.TryParse(parts[1], out int code) ? code : 0;
    }

    private static string? BuildBasicProxyAuth(string? username, string? password, Uri proxyUri)
    {
        string user = username ?? string.Empty;
        string pass = password ?? string.Empty;
        if (string.IsNullOrEmpty(user) && !string.IsNullOrEmpty(proxyUri.UserInfo))
        {
            int colon = proxyUri.UserInfo.IndexOf(':');
            user = colon >= 0 ? Uri.UnescapeDataString(proxyUri.UserInfo[..colon]) : Uri.UnescapeDataString(proxyUri.UserInfo);
            pass = colon >= 0 ? Uri.UnescapeDataString(proxyUri.UserInfo[(colon + 1)..]) : string.Empty;
        }
        if (string.IsNullOrEmpty(user)) return null;
        string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{pass}"));
        return $"Basic {encoded}";
    }

    private static async Task WriteErrorResponseAsync(NetworkStream stream, int statusCode, string reason, string body, CancellationToken token)
    {
        byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
        byte[] headBytes = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {statusCode} {reason}\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {bodyBytes.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(headBytes, token).ConfigureAwait(false);
        await stream.WriteAsync(bodyBytes, token).ConfigureAwait(false);
        await stream.FlushAsync(token).ConfigureAwait(false);
    }
}
