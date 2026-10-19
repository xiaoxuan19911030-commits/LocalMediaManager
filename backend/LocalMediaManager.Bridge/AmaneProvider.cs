using System.Diagnostics;
using System.Text.Json;

namespace LocalMediaManager.Bridge;

/// <summary>Adapter for the Amane API client. It only returns metadata; LMM's existing importers persist it.</summary>
public sealed class AmaneProvider(IHttpClientFactory? clients = null) : IMetadataProvider
{
    public string Name => "Amane";

    public Task<IReadOnlyList<MetadataSearchResult>> SearchAsync(string code, MetadataProviderContext settings, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!settings.Amane.Enabled) return Task.FromResult<IReadOnlyList<MetadataSearchResult>>([]);
        string normalized = AmaneApiClient.NormalizeNumber(code);
        return Task.FromResult<IReadOnlyList<MetadataSearchResult>>([new(Name, normalized, normalized, normalized)]);
    }

    public async Task<ProviderMetadata?> GetMetadataAsync(MetadataSearchResult result, MetadataProviderContext settings, CancellationToken cancellationToken)
    {
        if (!settings.Amane.Enabled) return null;
        using HttpClient client = clients?.CreateClient("Amane") ?? new HttpClient();
        client.Timeout = TimeSpan.FromSeconds(Math.Min(settings.Amane.TimeoutSeconds, 60));
        AmaneApiClient api = new(client, settings.Amane.BaseUrl, settings.Amane.ApiToken);
        AmaneTask task = await api.SubmitScrapeAsync(result.Code, settings.RequestedFields is null, cancellationToken);
        AmaneResult completed = await api.WaitAsync(task, TimeSpan.FromSeconds(settings.Amane.TimeoutSeconds), TimeSpan.FromMilliseconds(400), cancellationToken);
        if (completed.Status is "no_result" or "failed") return null;
        if (completed.Status == "timed_out") throw new TimeoutException(completed.Error);
        if (completed.Metadata is not JsonElement metadata) return null;
        if (!metadata.TryGetProperty("number", out JsonElement number) || !AmaneApiClient.NormalizeNumber(number.GetString() ?? "").Equals(result.Code, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Amane 返回的番号与影片不匹配。");
        string raw = metadata.GetRawText();
        List<string> actors = Strings(metadata, "actors");
        List<string> genres = Strings(metadata, "genres", "tags");
        var images = new List<MetadataImage>();
        AddImages(images, metadata, "poster_urls", "Poster", settings.Amane.BaseUrl);
        AddImages(images, metadata, "thumb_urls", "Thumb", settings.Amane.BaseUrl);
        string? release = Text(metadata, "release") ?? Text(metadata, "release_date");
        ProviderMetadata mapped = new(Name, result.ExternalId, result.Code,
            Text(metadata, "title"), Text(metadata, "plot") ?? Text(metadata, "description"),
            Text(metadata, "director"), Text(metadata, "studio"), Text(metadata, "publisher"), Text(metadata, "series"),
            Int(metadata, "duration"), release, Text(metadata, "url"), genres, actors, images,
            Decimal(metadata, "rating"), Text(metadata, "original_title"), Text(metadata, "country"));
        if (settings.ResponseCapture is not null) await settings.ResponseCapture(Name, "json", raw, cancellationToken);
        return ProviderMetadataEvidence.Attach(mapped, Name, raw, 0.9);
    }

    public Task<IReadOnlyList<MetadataImage>> GetImagesAsync(ProviderMetadata metadata, CancellationToken cancellationToken) => Task.FromResult(metadata.Images);

    public async Task<ProviderConnectionResult> TestConnectionAsync(MetadataProviderContext settings, CancellationToken cancellationToken)
    {
        Stopwatch timer = Stopwatch.StartNew();
        if (!settings.Amane.Enabled) return new(false, Name, "Amane 未启用。", timer.ElapsedMilliseconds);
        try {
            using HttpClient client = clients?.CreateClient("Amane") ?? new HttpClient();
            client.Timeout = TimeSpan.FromSeconds(Math.Min(settings.Amane.TimeoutSeconds, 30));
            AmaneConnection connection = await new AmaneApiClient(client, settings.Amane.BaseUrl, settings.Amane.ApiToken).InspectAsync(cancellationToken);
            return new(true, Name, $"Amane API 已连接，版本 {connection.Version}。", timer.ElapsedMilliseconds);
        } catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException or ArgumentException) {
            return new(false, Name, $"Amane 不可用：{ex.Message}", timer.ElapsedMilliseconds);
        }
    }

    private static void AddImages(List<MetadataImage> images, JsonElement source, string key, string type, string baseUrl)
    {
        if (!source.TryGetProperty(key, out JsonElement values) || values.ValueKind != JsonValueKind.Array) return;
        foreach (JsonElement item in values.EnumerateArray()) {
            string? value = item.GetString(); if (string.IsNullOrWhiteSpace(value)) continue;
            if (value.StartsWith('/')) value = baseUrl.TrimEnd('/') + value;
            images.Add(new(type, value, "Amane"));
        }
    }
    private static List<string> Strings(JsonElement source, params string[] keys)
    {
        var result = new List<string>();
        foreach (string key in keys)
            if (source.TryGetProperty(key, out JsonElement value) && value.ValueKind == JsonValueKind.Array)
                result.AddRange(value.EnumerateArray().Select(item => item.GetString()).Where(item => !string.IsNullOrWhiteSpace(item))!);
        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList()!;
    }
    private static string? Text(JsonElement source, string key) => source.TryGetProperty(key, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static int? Int(JsonElement source, string key) => source.TryGetProperty(key, out JsonElement value) && value.TryGetInt32(out int result) ? result : null;
    private static decimal? Decimal(JsonElement source, string key) => source.TryGetProperty(key, out JsonElement value) && value.TryGetDecimal(out decimal result) ? result : null;
}
