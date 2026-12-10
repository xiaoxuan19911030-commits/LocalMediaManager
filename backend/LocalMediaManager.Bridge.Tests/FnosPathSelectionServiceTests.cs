using System.Text.Json;
using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class FnosPathSelectionServiceTests
{
    [Fact]
    public async Task GetPathDisplayMappingsAndDescribeCoverAllContainerMountsInLongestPrefixOrder()
    {
        string mediaHost = "/vol3/1000/BCBC/非常规影片";
        string stableId = FnosPathSelectionService.StableRootId(mediaHost);
        string mediaMapJson = JsonSerializer.Serialize(new Dictionary<string, string> {
            [mediaHost] = $"/media-roots/{stableId}",
        });
        string storageMapJson = JsonSerializer.Serialize(new Dictionary<string, string> {
            ["/vol2/LMM-Media"] = "/media-storage",
            ["/vol4/Backups"] = "/backup-storage",
        });

        var service = new FnosPathSelectionService(mediaMapJson, storageMapJson, "/vol1/1000/@appdata/localmediamanager/data");

        FnosPathDisplayMappingsDto mappings = await service.GetPathDisplayMappingsAsync(CancellationToken.None);
        Assert.True(mappings.Enabled);
        Assert.Equal(4, mappings.Mappings.Count);
        Assert.Contains(mappings.Mappings, item => item.ContainerPrefix == $"/media-roots/{stableId}" && item.DisplayPrefix == "存储空间 3 > 1000 > BCBC > 非常规影片");
        Assert.Contains(mappings.Mappings, item => item.ContainerPrefix == "/media-storage" && item.DisplayPrefix == "存储空间 2 > LMM-Media");
        Assert.Contains(mappings.Mappings, item => item.ContainerPrefix == "/backup-storage" && item.DisplayPrefix == "存储空间 4 > Backups");
        Assert.Contains(mappings.Mappings, item => item.ContainerPrefix == "/data" && item.DisplayPrefix == "存储空间 1 > 1000 > @appdata > localmediamanager > data");
        Assert.True(mappings.Mappings[0].ContainerPrefix.Length >= mappings.Mappings[^1].ContainerPrefix.Length);

        FnosMediaPathSelectionDto mediaDesc = await service.DescribeServerPathAsync($"/media-roots/{stableId}/2026/clip.mp4", CancellationToken.None);
        Assert.True(mediaDesc.Accessible);
        Assert.Equal("存储空间 3 > 1000 > BCBC > 非常规影片 > 2026 > clip.mp4", mediaDesc.DisplayPath);

        FnosMediaPathSelectionDto storageDesc = await service.DescribeServerPathAsync("/media-storage/MOVIE-77/shot.jpg", CancellationToken.None);
        Assert.True(storageDesc.Accessible);
        Assert.Equal("存储空间 2 > LMM-Media > MOVIE-77 > shot.jpg", storageDesc.DisplayPath);

        FnosMediaPathSelectionDto dataDesc = await service.DescribeServerPathAsync("/data/MediaStorage/Previews/259LUXU-1624/01.jpg", CancellationToken.None);
        Assert.True(dataDesc.Accessible);
        Assert.Equal("存储空间 1 > 1000 > @appdata > localmediamanager > data > MediaStorage > Previews > 259LUXU-1624 > 01.jpg", dataDesc.DisplayPath);
    }

    [Fact]
    public async Task UnconfiguredDesktopEnvironmentDisablesMappingsCleanly()
    {
        var service = new FnosPathSelectionService(null);
        FnosPathDisplayMappingsDto mappings = await service.GetPathDisplayMappingsAsync(CancellationToken.None);
        Assert.False(mappings.Enabled);
        Assert.Empty(mappings.Mappings);
        Assert.Null(service.ResolveHostMediaPath("/media/movie.mp4"));
    }

    [Fact]
    public void ResolveHostMediaPathTranslatesMediaMountsAndRejectsStorageAndDataRoots()
    {
        string mediaHost = "/vol3/1000/Video";
        string stableId = FnosPathSelectionService.StableRootId(mediaHost);
        string mediaMapJson = JsonSerializer.Serialize(new Dictionary<string, string> {
            [mediaHost] = $"/media-roots/{stableId}",
        });
        string storageMapJson = JsonSerializer.Serialize(new Dictionary<string, string> {
            ["/vol2/LMM-Media"] = "/media-storage",
        });

        var service = new FnosPathSelectionService(mediaMapJson, storageMapJson, "/vol1/1000/@appdata/localmediamanager/data");

        Assert.Equal("/vol3/1000/Video/2026/sample.mp4", service.ResolveHostMediaPath($"/media-roots/{stableId}/2026/sample.mp4"));
        Assert.Equal("/vol3/1000/Video", service.ResolveHostMediaPath($"/media-roots/{stableId}"));
        Assert.Null(service.ResolveHostMediaPath("/data/MediaStorage/Poster/a.jpg"));
        Assert.Null(service.ResolveHostMediaPath("/media-storage/Poster/a.jpg"));
        Assert.Null(service.ResolveHostMediaPath($"/media-roots/{stableId}/../secret.mp4"));

        var legacyService = new FnosPathSelectionService("/vol1/1000/Movies");
        Assert.Equal("/vol1/1000/Movies/sub/test.mkv", legacyService.ResolveHostMediaPath("/media/sub/test.mkv"));
    }

    [Fact]
    public async Task FirstInstallUnmountedFnosFolderSignalsImmediateWakeWithoutRestartPrompt()
    {
        string tempRun = Path.Combine(Path.GetTempPath(), $"lmm-fnos-wake-{Guid.NewGuid():N}");
        string markerPath = Path.Combine(tempRun, "media-auth-change");
        try
        {
            var service = new FnosPathSelectionService(
                configuredMediaHostPaths: "",
                configuredStorageHostPaths: null,
                configuredHostDataPath: "/vol1/1000/@appdata/localmediamanager/data",
                wakeMarkerPath: markerPath);

            FnosMediaPathSelectionDto resolved = await service.ResolveSelectedHostPathAsync("/vol2/Movies", CancellationToken.None);
            Assert.True(resolved.Supported);
            Assert.False(resolved.Accessible);
            Assert.True(resolved.RequiresRemount);
            Assert.Null(resolved.ServerPath);
            Assert.DoesNotContain("重启应用", resolved.Message);
            Assert.True(File.Exists(markerPath));
        }
        finally
        {
            try { Directory.Delete(tempRun, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task UnmountedFnosFolderFastFailsWhenAuthQueryReportsTokenExpiredAfterWake()
    {
        string tempRun = Path.Combine(Path.GetTempPath(), $"lmm-fnos-auth-status-{Guid.NewGuid():N}");
        string markerPath = Path.Combine(tempRun, "media-auth-change");
        string statusPath = Path.Combine(tempRun, "fnos-auth-query-status.json");
        try
        {
            var service = new FnosPathSelectionService(
                configuredMediaHostPaths: "",
                configuredStorageHostPaths: null,
                configuredHostDataPath: "/vol1/1000/@appdata/localmediamanager/data",
                wakeMarkerPath: markerPath,
                authQueryStatusPath: statusPath);

            FnosMediaPathSelectionDto first = await service.ResolveSelectedHostPathAsync("/vol3/1000/迅雷下载", CancellationToken.None);
            Assert.True(first.RequiresRemount);
            Assert.True(File.Exists(markerPath));

            long failedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 1;
            File.WriteAllText(statusPath, $"{{\"ok\":false,\"reason\":\"token-expired\",\"http\":401,\"apiCode\":200004,\"time\":{failedAt}}}");

            FnosMediaPathSelectionDto second = await service.ResolveSelectedHostPathAsync("/vol3/1000/迅雷下载", CancellationToken.None);
            Assert.False(second.Accessible);
            Assert.False(second.RequiresRemount);
            Assert.Contains("应用设置", second.Message);
            Assert.Contains("401", second.Message);
        }
        finally
        {
            try { Directory.Delete(tempRun, recursive: true); } catch { }
        }
    }
}
