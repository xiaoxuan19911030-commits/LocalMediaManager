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
}
