using System.Text.Json;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class PlaybackSourceContractTests
{
    [Fact]
    public void LocalFileSourceCarriesOnlyLocalPath()
    {
        var source = new PlaybackSourceDto("LocalFile", Path: @"D:\Movies\sample.mp4");
        Assert.Equal("LocalFile", source.Type);
        Assert.Equal(@"D:\Movies\sample.mp4", source.Path);
        Assert.Null(source.Url);
    }

    [Fact]
    public void HttpStreamSourceSerializesAsUrlContract()
    {
        var source = new PlaybackSourceDto("HttpStream", Url: "/api/videos/42/stream");
        string json = JsonSerializer.Serialize(source);
        Assert.Contains("HttpStream", json);
        Assert.Contains("/api/videos/42/stream", json);
    }
}
