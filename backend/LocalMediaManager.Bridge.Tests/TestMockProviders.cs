using LocalMediaManager.Bridge;

namespace LocalMediaManager.Bridge.Tests;

public sealed class MockMetadataProvider : IMetadataProvider, IProviderSdk
{
    public string Name => "Mock";

    public ProviderDescriptor Descriptor { get; } = new(
        "Mock",
        1000,
        0,
        new HashSet<string>(
            ["Title", "Actors", "Genres", "Director", "Studio", "Series", "ReleaseDate", "Duration", "Description", "Plot", "Poster", "Fanart", "Preview", "Rating", "NFO", "SourceURL", "SearchByCode"],
            StringComparer.OrdinalIgnoreCase),
        false,
        false,
        false);

    public Task<IReadOnlyList<MetadataSearchResult>> SearchAsync(string code, MetadataProviderContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalized = JavBusCode.Normalize(code);
        return Task.FromResult<IReadOnlyList<MetadataSearchResult>>([new(Name, normalized, normalized, $"Mock {normalized}")]);
    }

    public async Task<ProviderMetadata?> GetMetadataAsync(MetadataSearchResult result, MetadataProviderContext context, CancellationToken cancellationToken)
    {
        const string raw = "{\"provider\":\"Mock\",\"offline\":true}";
        if (context.ResponseCapture is not null)
            await context.ResponseCapture(Name, "json", raw, cancellationToken);
        string origin = Environment.GetEnvironmentVariable("LMM_TEST_PROVIDER_ORIGIN")?.TrimEnd('/') ?? "https://example.invalid";
        ProviderMetadata metadata = new(Name, result.ExternalId, result.Code, $"Mock {result.Code}", "Offline deterministic fixture",
            "Mock Director", "Mock Studio", null, "Mock Series", 5400, "2026-01-01", "https://example.invalid/mock",
            ["Mock Genre"], ["Mock Actor"], [new("Poster", $"{origin}/poster.jpg", Name), new("Fanart", $"{origin}/fanart.jpg", Name)],
            8.5m, Country: "JP");
        return ProviderMetadataEvidence.Attach(metadata, Name, raw, 1);
    }

    public Task<ProviderMetadata?> GetDetailAsync(MetadataSearchResult result, MetadataProviderContext context, CancellationToken cancellationToken) =>
        GetMetadataAsync(result, context, cancellationToken);

    public Task<IReadOnlyList<MetadataImage>> GetImagesAsync(ProviderMetadata metadata, CancellationToken cancellationToken) =>
        Task.FromResult(metadata.Images);

    public Task<ProviderConnectionResult> TestConnectionAsync(MetadataProviderContext context, CancellationToken cancellationToken) =>
        Task.FromResult(new ProviderConnectionResult(true, Name, "Offline deterministic provider is available.", 0));

    public Task<ProviderConnectionResult> HealthAsync(MetadataProviderContext context, CancellationToken cancellationToken) =>
        TestConnectionAsync(context, cancellationToken);
}
