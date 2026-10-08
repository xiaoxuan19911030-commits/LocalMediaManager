using System.Net;
using System.Net.Http;
using LocalMediaManager.Bridge;
using Microsoft.Extensions.Http;

namespace LocalMediaManager.PerformanceHarness;

/// <summary>Test double for the formal provider abstraction. It never falls back to a network provider.</summary>
public sealed class ProductionFakeProvider : IMetadataProvider
{
    private readonly int delayMs;
    private readonly Action<string, string, DateTimeOffset, DateTimeOffset>? observe;
    public ProductionFakeProvider(int delayMs, Action<string, string, DateTimeOffset, DateTimeOffset>? observe = null)
    {
        this.delayMs = delayMs;
        this.observe = observe;
    }

    public string Name => "MetaTube";

    public async Task<IReadOnlyList<MetadataSearchResult>> SearchAsync(string code, MetadataProviderContext settings, CancellationToken cancellationToken)
    {
        DateTimeOffset start = DateTimeOffset.UtcNow;
        await Task.Delay(delayMs, cancellationToken);
        DateTimeOffset end = DateTimeOffset.UtcNow;
        observe?.Invoke("PROVIDER_SEARCH", code, start, end);
        return [new(Name, $"fake-{code}", code, $"Synthetic title {code}")];
    }

    public async Task<ProviderMetadata?> GetMetadataAsync(MetadataSearchResult result, MetadataProviderContext settings, CancellationToken cancellationToken)
    {
        DateTimeOffset start = DateTimeOffset.UtcNow;
        await Task.Delay(delayMs, cancellationToken);
        DateTimeOffset end = DateTimeOffset.UtcNow;
        observe?.Invoke("PROVIDER_DETAIL", result.Code, start, end);
        string code = result.Code;
        string root = $"http://lmm-fixture.invalid/{Uri.EscapeDataString(code)}/";
        ProviderMetadata metadata = new(
            Name, result.ExternalId, code, $"Synthetic title {code}", $"Synthetic description {code}",
            "Synthetic Director", "Synthetic Studio", "Synthetic Publisher", "Synthetic Series", 3600,
            "2026-01-01", null, ["Synthetic Genre"], ["Synthetic Actor 1", "Synthetic Actor 2", "Synthetic Actor 3"],
            [new("Poster", root + "poster.jpg", Name), new("Fanart", root + "background.jpg", Name)],
            4.2m, $"Original {code}", "Synthetic Country",
            [new("Synthetic Actor 1", root + "actor-1.jpg"), new("Synthetic Actor 2", root + "actor-2.jpg"), new("Synthetic Actor 3", root + "actor-3.jpg")]);
        return ProviderMetadataEvidence.Attach(metadata, Name, $"fake:{code}", 1.0);
    }

    public Task<IReadOnlyList<MetadataImage>> GetImagesAsync(ProviderMetadata metadata, CancellationToken cancellationToken) =>
        Task.FromResult(metadata.Images);

    public Task<ProviderConnectionResult> TestConnectionAsync(MetadataProviderContext settings, CancellationToken cancellationToken) =>
        Task.FromResult(new ProviderConnectionResult(true, Name, "isolated fake provider", delayMs));
}

public sealed class FixtureHttpClientFactory(IReadOnlyDictionary<string, byte[]> payloads, Action<string, DateTimeOffset, DateTimeOffset>? observe = null) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new(new FixtureImageHandler(payloads, observe), disposeHandler: true) { BaseAddress = new Uri("http://lmm-fixture.invalid/") };
}

public sealed class FixtureImageHandler(IReadOnlyDictionary<string, byte[]> payloads, Action<string, DateTimeOffset, DateTimeOffset>? observe = null) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        DateTimeOffset start = DateTimeOffset.UtcNow;
        await Task.Yield();
        string key = Path.GetFileName(request.RequestUri?.AbsolutePath ?? "");
        if (!payloads.TryGetValue(key, out byte[]? bytes))
            return new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request };
        DateTimeOffset end = DateTimeOffset.UtcNow;
        observe?.Invoke(key, start, end);
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            RequestMessage = request,
            Content = new ByteArrayContent(bytes) { Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg") } },
        };
    }
}
