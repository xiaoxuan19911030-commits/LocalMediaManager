using LocalMediaManager.RemoteEdge;
using Xunit;

namespace LocalMediaManager.RemoteEdge.Tests;

public sealed class EdgeRateLimiterTests
{
    [Fact]
    public void NormalApiTrafficDoesNotExhaustMediaOrHealthBudgets()
    {
        DateTimeOffset now = new(2026, 9, 7, 0, 0, 0, TimeSpan.Zero);
        var limiter = new EdgeRateLimiter(() => now);

        for (int index = 0; index < 1200; index++)
            Assert.True(limiter.TryEnter("192.168.3.50", "/api/settings").Allowed);

        EdgeRateLimitDecision api = limiter.TryEnter("192.168.3.50", "/api/settings");
        Assert.False(api.Allowed);
        Assert.Equal(EdgeRateLimitCategory.GeneralApi, api.Category);
        Assert.Equal(1200, api.Limit);
        Assert.True(limiter.TryEnter("192.168.3.50", "/api/images/1/primary").Allowed);
        Assert.True(limiter.TryEnter("192.168.3.50", "/health").Allowed);
    }

    [Fact]
    public void SensitiveRemoteAuthRemainsStrictAndWindowResets()
    {
        DateTimeOffset now = new(2026, 9, 7, 0, 0, 0, TimeSpan.Zero);
        var limiter = new EdgeRateLimiter(() => now);

        for (int index = 0; index < 20; index++)
            Assert.True(limiter.TryEnter("192.168.3.50", "/api/remote-auth/token/refresh").Allowed);

        EdgeRateLimitDecision rejected = limiter.TryEnter("192.168.3.50", "/api/remote-auth/token/refresh");
        Assert.False(rejected.Allowed);
        Assert.Equal(EdgeRateLimitCategory.SensitiveAuth, rejected.Category);
        Assert.Equal(20, rejected.Limit);
        now = now.AddMinutes(1);
        Assert.True(limiter.TryEnter("192.168.3.50", "/api/remote-auth/token/refresh").Allowed);
    }

    [Theory]
    [InlineData("/api/videos/9/stream", EdgeRateLimitCategory.Media)]
    [InlineData("/api/videos/9/stream/hls/seg-0.m4s", EdgeRateLimitCategory.Media)]
    [InlineData("/api/videos/9/stream/hls/index.m3u8", EdgeRateLimitCategory.Media)]
    [InlineData("/api/videos/9/stream-ticket", EdgeRateLimitCategory.Media)]
    [InlineData("/api/resources/image/9/image-ticket", EdgeRateLimitCategory.Media)]
    [InlineData("/api/videos/9/play-source", EdgeRateLimitCategory.GeneralApi)]
    [InlineData("/api/remote-auth/pairing-requests", EdgeRateLimitCategory.SensitiveAuth)]
    public void ClassifiesOnlyMediaAndSensitivePathsIntoDedicatedBudgets(string path, EdgeRateLimitCategory expected)
        => Assert.Equal(expected, EdgeRateLimiter.Classify(path));
}
