using System.Net;
using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class ScopedProviderHttpTests
{
    [Theory]
    [InlineData("https://cdn.example.test/image", false)]
    [InlineData("https://source.example.test/next", true)]
    [InlineData("http://source.example.test/next", false)]
    public async Task RedirectOnlyReceivesCookieInsideOriginalHttpsHost(string destination, bool expectedCookie)
    {
        var seen = new List<(Uri Uri, bool Cookie)>();
        using var client = new HttpClient(new RecordingRedirectHandler(destination, seen));
        Uri origin = new("https://source.example.test/");
        using HttpResponseMessage response = await ScopedProviderHttp.GetAsync(client,
            new Uri(origin, "start"), origin, "session=private", CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, seen.Count);
        Assert.True(seen[0].Cookie);
        Assert.Equal(expectedCookie, seen[1].Cookie);
    }

    private sealed class RecordingRedirectHandler(string destination, List<(Uri Uri, bool Cookie)> seen) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri uri = request.RequestUri!;
            seen.Add((uri, request.Headers.Contains("Cookie")));
            HttpResponseMessage response = new(seen.Count == 1 ? HttpStatusCode.Redirect : HttpStatusCode.OK);
            if (seen.Count == 1) response.Headers.Location = new Uri(destination);
            return Task.FromResult(response);
        }
    }
}
