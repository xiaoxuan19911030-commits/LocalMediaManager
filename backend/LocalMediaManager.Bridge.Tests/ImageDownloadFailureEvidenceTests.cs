using System.Net;
using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class ImageDownloadFailureEvidenceTests
{
    [Theory]
    [InlineData("https://www.javbus.com/images/cover.jpg", "https://www.javbus.com/")]
    [InlineData("https://c0.jdbstatic.com/covers/cover.jpg", "https://javdb.com/")]
    [InlineData("https://example.test/image.jpg", null)]
    public void AmaneSourceRefererIsLimitedToKnownPublicImageHosts(string imageUrl, string? expected)
    {
        var options = new ImageDownloadOptions(RestrictedHost: "amane", BearerToken: "private-token",
            UseKnownSourceReferer: true);

        Uri? referer = ImageDownloadService.RefererFor(new Uri(imageUrl), options);

        Assert.Equal(expected, referer?.ToString());
    }

    [Theory]
    [InlineData("https://images.javbus.com/cover.jpg", "https://www.javbus.com/")]
    [InlineData("https://c0.jdbstatic.com/cover.jpg", "https://www.javbus.com/")]
    [InlineData("https://imgs02.aventertainments.com/cover.jpg", "https://www.javbus.com/")]
    public void JavBusSourceRefererReachesExternalImageHosts(string imageUrl, string? expected)
    {
        var options = new ImageDownloadOptions(Referer: "https://www.javbus.com/",
            CookieRestrictedHost: "www.javbus.com");

        Uri? referer = ImageDownloadService.RefererFor(new Uri(imageUrl), options);

        Assert.Equal(expected, referer?.ToString());
    }

    [Fact]
    public async Task RedirectKeepsSourceRefererButDoesNotForwardJavBusCookieToCdn()
    {
        var requests = new List<(string Host, string? Referer, string? Cookie)>();
        using var client = new HttpClient(new RecordingHandler(request => {
            requests.Add((request.RequestUri!.Host, request.Headers.Referrer?.ToString(),
                request.Headers.TryGetValues("Cookie", out IEnumerable<string>? cookies) ? cookies.Single() : null));
            return requests.Count == 1
                ? new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri("https://cdn.example.test/avatar.jpg") } }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) };
        }));
        using HttpResponseMessage response = await ImageDownloadService.SendWithRedirectsAsync(client,
            "https://www.javbus.com/avatar.jpg",
            new ImageDownloadOptions(Cookie: "session=secret", Referer: "https://www.javbus.com/",
                CookieRestrictedHost: "www.javbus.com"), CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(("www.javbus.com", "https://www.javbus.com/", "session=secret"), requests[0]);
        Assert.Equal(("cdn.example.test", "https://www.javbus.com/", (string?)null), requests[1]);
    }

    [Fact]
    public async Task RedirectDoesNotForwardAmaneBearerToCdn()
    {
        var authorizations = new List<string?>();
        using var client = new HttpClient(new RecordingHandler(request => {
            authorizations.Add(request.Headers.Authorization?.ToString());
            return authorizations.Count == 1
                ? new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri("https://cdn.example.test/avatar.jpg") } }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) };
        }));
        using HttpResponseMessage response = await ImageDownloadService.SendWithRedirectsAsync(client,
            "https://amane.example.test/api/resources/avatar",
            new ImageDownloadOptions(RestrictedHost: "amane.example.test", BearerToken: "private-token"),
            CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new string?[] { "Bearer private-token", null }, authorizations);
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(respond(request));
    }

    [Fact]
    public void FailureEvidenceIncludesResourceContextWithoutFullUrl()
    {
        var failure = new ImageDownloadFailure(
            "Poster",
            "MetaTube/FANZA",
            "https://cdn.example.test/private/poster.jpg?token=secret",
            true,
            new HttpRequestException("Response status code does not indicate success: 403.", null, HttpStatusCode.Forbidden));

        string evidence = ImageDownloadService.FormatFailureEvidence(failure);

        Assert.Contains("Type=Poster", evidence);
        Assert.Contains("Provider=MetaTube/FANZA", evidence);
        Assert.Contains("Host=cdn.example.test", evidence);
        Assert.Contains("HTTP=403", evidence);
        Assert.Contains("Referer=Applied", evidence);
        Assert.DoesNotContain("private/poster", evidence);
        Assert.DoesNotContain("secret", evidence);
    }

    [Fact]
    public void FailureEvidenceDoesNotIncludeSignedQueryFromException()
    {
        var failure = new ImageDownloadFailure("Poster", "MetaTube/FANZA",
            "https://img.example.test/cover.jpg?signature=private-value", false,
            new HttpRequestException("GET https://img.example.test/cover.jpg?signature=private-value failed"));

        string evidence = ImageDownloadService.FormatFailureEvidence(failure);

        Assert.Contains("Host=img.example.test", evidence);
        Assert.DoesNotContain("signature", evidence);
        Assert.DoesNotContain("private-value", evidence);
        Assert.DoesNotContain("private-value", ImageDownloadService.SafeFailureReason(failure.Error));
    }
}
