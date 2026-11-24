using Microsoft.AspNetCore.Http;
using LocalMediaManager.RemoteEdge;
using Xunit;

namespace LocalMediaManager.RemoteEdge.Tests;

public sealed class EdgeRequestPolicyTests
{
    [Theory]
    [InlineData("/api/videos/12/images/poster/upload", EdgeRequestPolicy.ImageUploadMaxBodyBytes)]
    [InlineData("/api/actors/7/image/upload", EdgeRequestPolicy.ImageUploadMaxBodyBytes)]
    [InlineData("/api/settings/data-safety/backup/upload", EdgeRequestPolicy.BackupUploadMaxBodyBytes)]
    [InlineData("/api/videos", EdgeRequestPolicy.DefaultMaxBodyBytes)]
    public void MaxBodyBytesForPathMatchesActorAndVideoUploads(string path, long expected)
    {
        Assert.Equal(expected, EdgeRequestPolicy.MaxBodyBytesForPath(path));
    }

    [Fact]
    public void PathStringToUriComponentPreservesPercentEncodedHash()
    {
        var path = new PathString("/api/videos/search%23frag");
        Assert.Equal("/api/videos/search%23frag", path.ToUriComponent());
        Assert.DoesNotContain('#', path.ToUriComponent());
    }
}
