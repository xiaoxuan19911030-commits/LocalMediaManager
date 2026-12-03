using System;
using LocalMediaManager.Bridge;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class AmaneWebSessionTests
{
    [Fact]
    public void PrepareCore_WritesHttpOnlyCookieWhenSameHostAndHttpsOrHttp()
    {
        var context = new DefaultHttpContext();
        context.Request.Host = new HostString("192.168.10.21", 5666);

        IResult result = AmaneWebSessionHelper.PrepareCore("https://192.168.10.21:18080/ui", "amane-secret-123", context);
        var ok = Assert.IsType<Ok<AmaneWebSessionResult>>(result);
        Assert.NotNull(ok.Value);
        Assert.Equal("cookie", ok.Value!.Mode);
        Assert.True(ok.Value.SameHost);
        Assert.Equal("https://192.168.10.21:18080/ui", ok.Value.TargetUrl);

        string setCookie = context.Response.Headers.SetCookie.ToString();
        Assert.Contains("amane_token=amane-secret-123", setCookie);
        Assert.Contains("path=/api", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PrepareCore_ReturnsClipboardModeAcrossHostsAndOpenModeWithoutToken()
    {
        var crossHostCtx = new DefaultHttpContext();
        crossHostCtx.Request.Host = new HostString("localhost", 5173);

        var crossResult = Assert.IsType<Ok<AmaneWebSessionResult>>(
            AmaneWebSessionHelper.PrepareCore("http://192.168.10.21:18080", "tok", crossHostCtx));
        Assert.Equal("clipboard", crossResult.Value!.Mode);
        Assert.False(crossResult.Value.SameHost);
        Assert.Equal(0, crossHostCtx.Response.Headers.SetCookie.Count);

        var noTokenCtx = new DefaultHttpContext();
        noTokenCtx.Request.Host = new HostString("192.168.10.21", 5666);
        var openResult = Assert.IsType<Ok<AmaneWebSessionResult>>(
            AmaneWebSessionHelper.PrepareCore("http://192.168.10.21:18080", "   ", noTokenCtx));
        Assert.Equal("open", openResult.Value!.Mode);
        Assert.True(openResult.Value.SameHost);
        Assert.Equal(0, noTokenCtx.Response.Headers.SetCookie.Count);
    }

    [Fact]
    public void ResolveRequestHost_HandlesForwardedHeaderPortsAndIpv6()
    {
        var forwarded = new DefaultHttpContext();
        forwarded.Request.Headers["X-Forwarded-Host"] = "nas.local:8443, proxy.local";
        Assert.Equal("nas.local", AmaneWebSessionHelper.ResolveRequestHost(forwarded));

        var ipv6 = new DefaultHttpContext();
        ipv6.Request.Host = new HostString("[::1]", 8080);
        Assert.Equal("[::1]", AmaneWebSessionHelper.ResolveRequestHost(ipv6));
    }

    [Theory]
    [InlineData("")]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/secret")]
    [InlineData("http://user:pass@127.0.0.1:18080")]
    [InlineData("http://127.0.0.1:18080/bad url")]
    public void PrepareCore_RejectsUnsafeOrInvalidUrls(string rawUrl)
    {
        var ctx = new DefaultHttpContext();
        Assert.Throws<ArgumentException>(() => AmaneWebSessionHelper.PrepareCore(rawUrl, "tok", ctx));
    }
}
