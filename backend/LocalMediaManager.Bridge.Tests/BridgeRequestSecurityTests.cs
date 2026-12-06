using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class BridgeRequestSecurityTests
{
    [Theory]
    [InlineData("http://tauri.localhost")]
    [InlineData("https://tauri.localhost")]
    [InlineData("tauri://localhost")]
    [InlineData("http://localhost:1420")]
    [InlineData("http://127.0.0.1:1420")]
    public void DesktopAndDevelopmentOriginsAreAllowed(string origin) =>
        Assert.True(BridgeRequestSecurity.IsAllowedBrowserOrigin(origin));

    [Theory]
    [InlineData("https://example.com")]
    [InlineData("http://localhost:3000")]
    [InlineData("null")]
    public void UntrustedBrowserOriginsAreRejected(string origin) =>
        Assert.False(BridgeRequestSecurity.IsAllowedBrowserOrigin(origin));

    [Theory]
    [InlineData("GET", "/health")]
    [InlineData("HEAD", "/health")]
    [InlineData("OPTIONS", "/api/settings/all")]
    [InlineData("GET", "/api/images/42/primary")]
    [InlineData("GET", "/api/images/42/frame")]
    [InlineData("GET", "/api/image-assets/42/content")]
    [InlineData("GET", "/api/actors/42/image")]
    public void HealthPreflightAndImageBytesRemainAnonymous(string method, string path) =>
        Assert.False(BridgeRequestSecurity.RequiresSession(method, path));

    [Theory]
    [InlineData("GET", "/api/settings/all")]
    [InlineData("GET", "/api/search/advanced")]
    [InlineData("GET", "/api/videos/42")]
    [InlineData("HEAD", "/api/videos/42/stream")]
    [InlineData("GET", "/api/videos/42/images")]
    [InlineData("GET", "/api/images/cache/cleanup-preview")]
    [InlineData("POST", "/api/videos/42/play")]
    [InlineData("GET", "/api/resources/movie/42/image-ticket")]
    [InlineData("GET", "/api/images/abc/frame")]
    [InlineData("POST", "/api/videos/42/images/Poster/upload")]
    public void JsonAndMutationEndpointsRequireSession(string method, string path) =>
        Assert.True(BridgeRequestSecurity.RequiresSession(method, path));

    [Theory]
    [InlineData("POST", "/api/remote-auth/pairing-requests")]
    [InlineData("POST", "/api/remote-auth/token/refresh")]
    [InlineData("POST", "/api/remote-auth/pairing-requests/abc/complete")]
    public void RemoteCredentialBootstrapEndpointsArePublic(string method, string path) =>
        Assert.False(BridgeRequestSecurity.RequiresSession(method, path));

    [Theory]
    [InlineData("GET", "/api/remote-auth/pairing-requests/pending")]
    [InlineData("POST", "/api/remote-auth/pairing-requests/abc/approve")]
    [InlineData("POST", "/api/remote-auth/devices/device/revoke")]
    public void RemoteDeviceManagementRemainsInternal(string method, string path)
    {
        Assert.True(BridgeRequestSecurity.RequiresSession(method, path));
        Assert.True(BridgeRequestSecurity.IsRemoteAuthManagementPath(path));
    }
}
