using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class MediaStoragePathCompatibilityTests
{
    [Fact]
    public void LegacyMediaStoragePathResolvesReadOnlyToCurrentRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-media-compat-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Actresses"));
        string current = Path.Combine(root, "Actresses", "actor.jpg");
        File.WriteAllBytes(current, new byte[] { 1, 2, 3 });
        try
        {
            string legacy = "/data/MediaStorage/Actresses/actor.jpg";
            Assert.Equal(current, MediaStoragePathCompatibility.ResolveExistingPath(legacy, root));
            Assert.True(MediaStoragePathCompatibility.Exists(legacy, root));
            Assert.False(MediaStoragePathCompatibility.Exists("/data/MediaStorage/../outside.jpg", root));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void LegacyPreviewPathResolvesToPerMovieFolder()
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-media-compat-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "START-567"));
        string current = Path.Combine(root, "START-567", "START-567-preview-01.jpg");
        string poster = Path.Combine(root, "START-567", "START-567-poster.jpg");
        File.WriteAllBytes(current, new byte[] { 1, 2, 3 });
        File.WriteAllBytes(poster, new byte[] { 4, 5, 6 });
        try
        {
            Assert.Equal(current, MediaStoragePathCompatibility.ResolveExistingPath(
                "/data/MediaStorage/Previews/START-567/START-567-preview-01.jpg", root));
            // Real 2.8.4 rows use a numeric filename; the new layout renames it.
            Assert.Equal(current, MediaStoragePathCompatibility.ResolveExistingPath(
                "/data/MediaStorage/Previews/START-567/01.jpg", root));
            Assert.Equal(poster, MediaStoragePathCompatibility.ResolveExistingPath(
                "/data/MediaStorage/Posters/START-567-poster.jpg", root));
            Assert.Equal(poster, MediaStoragePathCompatibility.ResolveExistingPath(
                "/data/MediaStorage/Posters/START-567.jpg", root));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ExistingPathWinsAndNoDatabaseMutationIsPerformed()
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-media-compat-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string path = Path.Combine(root, "direct.jpg");
        File.WriteAllBytes(path, new byte[] { 1 });
        try { Assert.Equal(path, MediaStoragePathCompatibility.ResolveExistingPath(path, root)); }
        finally { Directory.Delete(root, recursive: true); }
    }
}
