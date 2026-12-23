using System.Net;
using System.Net.Sockets;
using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

/// <summary>
/// Comprehensive real-world network and proxy regression suite covering all
/// common user environments that historically caused connection failures:
/// Direct / TUN / Fake-IP / Windows System Proxy (HTTP & SOCKS5) / Local-Port-Only /
/// Pure SOCKS5 Port / Hot-Switch / Manual HTTP & SOCKS5(h) + Auth / Direct Env Override /
/// Self-Relay Loop (Loopback & LAN IP) / Internal Bypass / SSRF / All-Probes-Failed.
/// </summary>
public sealed class NetworkAllScenariosTests
{
    [Fact]
    public async Task Scenario01_DirectOrTun_NeverReturnsDestinationAsProxy()
    {
        var resolver = new AutoProxyResolver(
            probeDirectAsync: _ => Task.FromResult(new AutoProxyProbeOutcome(true, 12, "HTTP 204")),
            readSystemProxy: _ => null);
        var proxy = new SystemResourceProxy(ProviderNetworkSettingsDto.Default, resolver: resolver);
        var dest = new Uri("https://www.javbus.com/IPX-641");
        Assert.True(proxy.IsBypassed(dest));
        Assert.Null(proxy.GetProxy(dest));
        var res = await resolver.ResolveAsync(ProviderNetworkSettingsDto.Default);
        Assert.Equal("Direct", res.EffectiveChannel);
    }

    [Fact]
    public void Scenario02_ClashTunFakeIp_IsNeverBlockedAsInternalHost()
    {
        Assert.False(ProviderHttpClients.IsInternalHost("198.18.0.1"));
        Assert.False(ProviderHttpClients.IsInternalHost("198.19.255.254"));
        Assert.True(ProviderHttpClients.IsInternalHost("127.0.0.1"));
        Assert.True(ProviderHttpClients.IsInternalHost("192.168.1.50"));
        Assert.True(ProviderHttpClients.IsInternalHost("10.0.0.5"));
        Assert.True(ProviderHttpClients.IsInternalHost("172.17.0.1"));
    }

    [Fact]
    public async Task Scenario03_SystemProxyHotSwitch_InvalidatesCacheImmediately()
    {
        Uri? currentSysProxy = new("http://127.0.0.1:7890");
        var resolver = new AutoProxyResolver(
            probeDirectAsync: _ => Task.FromResult(new AutoProxyProbeOutcome(false, 5, "timeout")),
            readSystemProxy: _ => currentSysProxy,
            probeViaProxyAsync: (uri, _, _) => Task.FromResult(new AutoProxyProbeOutcome(true, 10, $"OK {uri.Port}")),
            scanListeningPortsAsync: (_, _) => Task.FromResult<IReadOnlyList<Uri>>([]),
            scanExtraNativePortsAsync: (_, _) => Task.FromResult<IReadOnlyList<Uri>>([]));

        var first = await resolver.ResolveAsync(ProviderNetworkSettingsDto.Default, allowAutoSave: false);
        Assert.Equal(7890, first.ProxyUri?.Port);

        // User switches from Clash 7890 to v2rayN 10809 without restarting app
        currentSysProxy = new Uri("http://127.0.0.1:10809");
        var second = await resolver.ResolveAsync(ProviderNetworkSettingsDto.Default, allowAutoSave: false);
        Assert.Equal(10809, second.ProxyUri?.Port);

        // User switches system proxy to pure SOCKS5 10808
        currentSysProxy = new Uri("socks5://127.0.0.1:10808");
        var third = await resolver.ResolveAsync(ProviderNetworkSettingsDto.Default, allowAutoSave: false);
        Assert.Equal("socks5", third.ProxyUri?.Scheme);
        Assert.Equal(10808, third.ProxyUri?.Port);
    }

    [Fact]
    public async Task Scenario04_PureSocks5LocalPort_AutoDiscoveredWithoutSystemProxy()
    {
        var resolver = new AutoProxyResolver(
            probeDirectAsync: _ => Task.FromResult(new AutoProxyProbeOutcome(false, 5, "timeout")),
            readSystemProxy: _ => null,
            probeViaProxyAsync: (uri, _, _) =>
                Task.FromResult(uri.Scheme == "socks5" && uri.Port == 10808
                    ? new AutoProxyProbeOutcome(true, 15, "HTTP 204 via SOCKS5")
                    : new AutoProxyProbeOutcome(false, 8, "not http proxy")),
            scanListeningPortsAsync: (_, _) => Task.FromResult<IReadOnlyList<Uri>>([
                new Uri("http://127.0.0.1:10808"),
                new Uri("socks5://127.0.0.1:10808"),
            ]),
            scanExtraNativePortsAsync: (_, _) => Task.FromResult<IReadOnlyList<Uri>>([]));

        var res = await resolver.ResolveAsync(ProviderNetworkSettingsDto.Default, allowAutoSave: false);
        Assert.Equal("DetectedLocalPort", res.EffectiveChannel);
        Assert.Equal("socks5://127.0.0.1:10808", res.DetectedLocalProxyUrl);
        Assert.Equal("socks5", res.ProxyUri?.Scheme);
    }

    [Fact]
    public async Task Scenario05_ManualBareHostPort_AutoNormalizesAndSupportsAuth()
    {
        var clean = MetadataProviderSettingsService.NormalizeNetwork(new("Manual", "127.0.0.1:7897", "u1", "p1"));
        Assert.Equal("http://127.0.0.1:7897", clean.ProxyUrl);
        var resolver = new AutoProxyResolver();
        var res = await resolver.ResolveAsync(clean);
        Assert.Equal("ManualProxy", res.EffectiveChannel);
        Assert.Equal("http://127.0.0.1:7897", res.Status.EffectiveProxyUrl);
        Assert.NotNull(res.Credentials);
    }

    [Fact]
    public async Task Scenario06_ManualSocks5AndSocks5h_AcceptedAndNormalized()
    {
        var s5 = MetadataProviderSettingsService.NormalizeNetwork(new("Manual", "socks5://127.0.0.1:10808"));
        var s5h = MetadataProviderSettingsService.NormalizeNetwork(new("Manual", "socks5h://127.0.0.1:10808", "user", "pass"));
        Assert.Equal("socks5://127.0.0.1:10808", s5.ProxyUrl);
        Assert.Equal("socks5h://127.0.0.1:10808", s5h.ProxyUrl);

        var resolver = new AutoProxyResolver();
        var r = await resolver.ResolveAsync(s5h);
        Assert.Equal("ManualProxy", r.EffectiveChannel);
        Assert.Equal("socks5", r.ProxyUri?.Scheme);
    }

    [Fact]
    public async Task Scenario07_DirectMode_IgnoresExternalImageProxyEnvVar()
    {
        string? prev = Environment.GetEnvironmentVariable("LMM_EXTERNAL_IMAGE_PROXY");
        try {
            Environment.SetEnvironmentVariable("LMM_EXTERNAL_IMAGE_PROXY", "http://127.0.0.1:7890");
            using var handler = ExternalImageHttpClient.CreateSocketsHandler(new ProviderNetworkSettingsDto("Direct", ""));
            Assert.False(handler.UseProxy);
            using var client = await ExternalImageHttpClient.CreateForDownloadAsync(null, null, new ProviderNetworkSettingsDto("Direct", ""));
            Assert.NotNull(client);
        } finally {
            Environment.SetEnvironmentVariable("LMM_EXTERNAL_IMAGE_PROXY", prev);
        }
    }

    [Fact]
    public void Scenario08_InternalLanAndLocalPlugins_AlwaysBypassManualProxy()
    {
        var manual = new ProviderNetworkSettingsDto("Manual", "http://127.0.0.1:7890", "", "", "custom-lan.internal");
        var localAmane = ProviderHttpClients.ForEndpoint("http://127.0.0.1:18086/api/v1", manual);
        var lanNas = ProviderHttpClients.ForEndpoint("http://192.168.1.50:8080/v1", manual);
        var customBypass = ProviderHttpClients.ForEndpoint("https://api.custom-lan.internal/test", manual);
        var externalSite = ProviderHttpClients.ForEndpoint("https://www.javbus.com/", manual);

        Assert.Equal("Direct", localAmane.ProxyMode);
        Assert.Equal("Direct", lanNas.ProxyMode);
        Assert.Equal("Direct", customBypass.ProxyMode);
        Assert.Equal("Manual", externalSite.ProxyMode);
    }

    [Fact]
    public void Scenario09_SelfRelayProtection_BlocksLoopbackHostDockerInternalAndLanIp()
    {
        AutoProxyResolver.Shared.RecordRequestHost("192.168.31.100");
        Assert.True(AutoProxyResolver.IsSelfRelayUri(new Uri("http://127.0.0.1:47839")));
        Assert.True(AutoProxyResolver.IsSelfRelayUri(new Uri("http://localhost:47839")));
        Assert.True(AutoProxyResolver.IsSelfRelayUri(new Uri("http://host.docker.internal:47839")));
        Assert.True(AutoProxyResolver.IsSelfRelayUri(new Uri("http://192.168.31.100:47839")));
        Assert.False(AutoProxyResolver.IsSelfRelayUri(new Uri("http://192.168.31.100:7890")));
    }

    [Fact]
    public async Task Scenario10_AllFourProbesFailed_ReturnsFriendlyChineseSummary()
    {
        var resolver = new AutoProxyResolver(
            probeDirectAsync: _ => Task.FromResult(new AutoProxyProbeOutcome(false, 5, "timeout")),
            readSystemProxy: _ => null,
            probeViaProxyAsync: (_, _, _) => Task.FromResult(new AutoProxyProbeOutcome(false, 5, "refused")),
            scanListeningPortsAsync: (_, _) => Task.FromResult<IReadOnlyList<Uri>>([]),
            scanExtraNativePortsAsync: (_, _) => Task.FromResult<IReadOnlyList<Uri>>([]));

        var res = await resolver.ResolveAsync(ProviderNetworkSettingsDto.Default, allowAutoSave: false);
        Assert.True(res.AllProbesFailed);
        Assert.Equal("Direct", res.EffectiveChannel);
        Assert.Contains("未检测到", res.Status.Summary);
    }

    [Fact]
    public async Task Scenario11_RelayCredentialsForwarded_InSystemProxyMode()
    {
        var cred = new NetworkCredential("corpuser", "corppass");
        var resolver = new AutoProxyResolver(
            probeDirectAsync: _ => Task.FromResult(new AutoProxyProbeOutcome(false, 5, "timeout")),
            readSystemProxy: _ => new Uri("http://127.0.0.1:7890"),
            probeViaProxyAsync: (_, _, _) => Task.FromResult(new AutoProxyProbeOutcome(true, 5, "HTTP 204")));
        // Manual saved fallback with credentials under System mode
        var netWithCred = new ProviderNetworkSettingsDto("System", "http://127.0.0.1:7890", cred.UserName, cred.Password);
        var relay = new LocalProxyRelayService(() => Task.FromResult(netWithCred), null, null, false, resolver);
        var (proxyUri, auth) = await relay.ResolveUpstreamProxyAsync(new Uri("https://example.com/"), "example.com");
        Assert.NotNull(proxyUri);
        Assert.Equal(7890, proxyUri!.Port);
        Assert.NotNull(auth);
        Assert.StartsWith("Basic ", auth);
    }
}
