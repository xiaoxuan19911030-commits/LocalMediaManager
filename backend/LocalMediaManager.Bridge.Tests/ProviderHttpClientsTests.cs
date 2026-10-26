using System.Net;
using System.Net.Sockets;
using System.Text;
using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class ProviderHttpClientsTests
{
    [Fact]
    public void ProxyHandlerReuseDoesNotShareMutableClientSettingsOrCredentials()
    {
        var network = new ProviderNetworkSettingsDto("Direct", "");
        using HttpClient first = ProviderHttpClients.Create(10, network, "a=1");
        first.DefaultRequestHeaders.TryAddWithoutValidation("Cookie", "a=1");

        using HttpClient second = ProviderHttpClients.Create(25, network, "b=2");
        second.DefaultRequestHeaders.TryAddWithoutValidation("Cookie", "b=2");

        Assert.NotSame(first, second);
        Assert.Equal(TimeSpan.FromSeconds(10), first.Timeout);
        Assert.Equal(TimeSpan.FromSeconds(25), second.Timeout);
        Assert.Equal("a=1", first.DefaultRequestHeaders.GetValues("Cookie").Single());
        Assert.Equal("b=2", second.DefaultRequestHeaders.GetValues("Cookie").Single());
    }

    [Fact]
    public async Task NewClientCanSetTimeoutAfterAnEarlierClientHasSentARequest()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var network = new ProviderNetworkSettingsDto("Direct", "");
        using HttpClient first = ProviderHttpClients.Create(10, network);
        Task<HttpResponseMessage> request = first.GetAsync($"http://127.0.0.1:{port}/");
        using TcpClient accepted = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(5));
        using NetworkStream stream = accepted.GetStream();
        byte[] buffer = new byte[1024];
        await stream.ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
        using HttpResponseMessage response = await request.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using HttpClient second = ProviderHttpClients.Create(25, network);
        second.Timeout = TimeSpan.FromSeconds(30);
        second.DefaultRequestHeaders.UserAgent.ParseAdd("LocalMediaManager/Test");
        Assert.Equal(TimeSpan.FromSeconds(30), second.Timeout);
    }

    [Fact]
    public async Task ClientWithSourceCookieLeavesRedirectForScopedRequestHandler()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using HttpClient client = ProviderHttpClients.Create(10, new ProviderNetworkSettingsDto("Direct", ""), "session=private");
        Task<HttpResponseMessage> request = client.GetAsync($"http://127.0.0.1:{port}/start");
        using TcpClient accepted = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(5));
        using NetworkStream stream = accepted.GetStream();
        byte[] buffer = new byte[1024];
        await stream.ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:9/next\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
        using HttpResponseMessage response = await request.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }
}
