using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class ExternalImageHttpClientTests
{
    private readonly PublicResourceProxy proxy = new(new Uri("http://scraper-proxy:17890"));

    [Theory]
    [InlineData("https://awsimgsrc.dmm.co.jp/path/poster.jpg")]
    [InlineData("https://pics.dmm.co.jp/path/fanart.jpg")]
    [InlineData("https://cdn.example.com/path/preview.jpg")]
    public void Public_http_resources_use_proxy(string url)
    {
        Uri destination = new(url);
        Assert.False(proxy.IsBypassed(destination));
        Assert.Equal("http://scraper-proxy:17890/", proxy.GetProxy(destination).ToString());
    }

    [Theory]
    [InlineData("http://metatube:8080/v1/images/primary/FANZA/IPX-991")]
    [InlineData("http://localhost:8080/image.jpg")]
    [InlineData("http://127.0.0.1:8080/image.jpg")]
    [InlineData("http://172.22.0.2/image.jpg")]
    [InlineData("http://192.168.1.10/image.jpg")]
    public void Container_and_private_resources_bypass_proxy(string url)
    {
        Uri destination = new(url);
        Assert.True(proxy.IsBypassed(destination));
        Assert.Equal(destination, proxy.GetProxy(destination));
    }

    [Fact]
    public void Manual_metadata_network_proxy_is_used_for_public_images()
    {
        using SocketsHttpHandler handler = ExternalImageHttpClient.CreateSocketsHandler(
            new ProviderNetworkSettingsDto("Manual", "http://nas-public-xray:17890"));

        Assert.True(handler.UseProxy);
        PublicResourceProxy configured = Assert.IsType<PublicResourceProxy>(handler.Proxy);
        Assert.Equal("http://nas-public-xray:17890/", configured.GetProxy(new Uri("https://cdn.example.com/poster.jpg")).ToString());
        Assert.Equal(new Uri("http://metatube:8080/image.jpg"), configured.GetProxy(new Uri("http://metatube:8080/image.jpg")));
    }

    [Fact]
    public void Direct_metadata_network_disables_image_proxy()
    {
        using SocketsHttpHandler handler = ExternalImageHttpClient.CreateSocketsHandler(
            new ProviderNetworkSettingsDto("Direct", "http://nas-public-xray:17890"));

        Assert.False(handler.UseProxy);
    }

    [Fact]
    public async Task CreateForDownloadAsync_UsesSettingsNetworkAndHonorsExplicitEnvOverride()
    {
        var namedClient = new HttpClient();
        var factory = new StubHttpClientFactory(namedClient);

        string? previousEnv = Environment.GetEnvironmentVariable("LMM_EXTERNAL_IMAGE_PROXY");
        try {
            Environment.SetEnvironmentVariable("LMM_EXTERNAL_IMAGE_PROXY", null);
            using HttpClient manualClient = await ExternalImageHttpClient.CreateForDownloadAsync(
                factory, null, new ProviderNetworkSettingsDto("Manual", "http://127.0.0.1:7890"));
            Assert.NotSame(namedClient, manualClient);

            using HttpClient systemClient = await ExternalImageHttpClient.CreateForDownloadAsync(
                factory, null, ProviderNetworkSettingsDto.Default);
            Assert.Same(namedClient, systemClient);

            Environment.SetEnvironmentVariable("LMM_EXTERNAL_IMAGE_PROXY", "http://127.0.0.1:17890");
            using HttpClient overriddenClient = await ExternalImageHttpClient.CreateForDownloadAsync(
                factory, null, new ProviderNetworkSettingsDto("Manual", "http://127.0.0.1:7890"));
            Assert.Same(namedClient, overriddenClient);
        } finally {
            Environment.SetEnvironmentVariable("LMM_EXTERNAL_IMAGE_PROXY", previousEnv);
        }
    }

    private sealed class StubHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }
}
