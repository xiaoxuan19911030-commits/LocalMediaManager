using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class FnosPathSelectionServiceTests
{
    [Fact]
    public void NormalizesOnlyAbsoluteSafePosixPaths()
    {
        Assert.Equal("/media/movies", FnosPathSelectionService.NormalizePosixPath(" /media//movies/ "));
        Assert.Null(FnosPathSelectionService.NormalizePosixPath("/media/../data"));
        Assert.Null(FnosPathSelectionService.NormalizePosixPath("D:\\Movies"));
    }

    [Fact]
    public void ChecksRootContainmentWithoutPrefixConfusion()
    {
        Assert.True(FnosPathSelectionService.IsInside("/vol2/media/movie", "/vol2/media"));
        Assert.True(FnosPathSelectionService.IsInside("/vol2/media", "/vol2/media"));
        Assert.False(FnosPathSelectionService.IsInside("/vol2/media2/movie", "/vol2/media"));
    }

    [Fact]
    public async Task SelectedPathUnderSingleAuthorizedRootMapsToMediaContainer()
    {
        var service = new FnosPathSelectionService("{\"/vol2/Movies\":\"/media-roots/abc123abc123\"}");
        var result = await service.ResolveSelectedHostPathAsync("/vol2/Movies/Drama", CancellationToken.None);
        Assert.True(result.Accessible);
        Assert.Equal("/media-roots/abc123abc123/Drama", result.ServerPath);
    }

    [Fact]
    public async Task PathOutsideCurrentMountRequiresRemountWithoutReturningHostPath()
    {
        var service = new FnosPathSelectionService("{\"/vol2/Movies\":\"/media-roots/abc123abc123\"}");
        var result = await service.ResolveSelectedHostPathAsync("/vol3/Movies", CancellationToken.None);
        Assert.True(result.RequiresRemount);
        Assert.Null(result.ServerPath);
    }

    [Fact]
    public async Task MultipleAuthorizedRootsRequireSingleRootConfiguration()
    {
        var service = new FnosPathSelectionService("{\"/vol1/Movies\":\"/media-roots/111111111111\",\"/vol2/Movies\":\"/media-roots/222222222222\"}");
        var result = await service.ResolveSelectedHostPathAsync("/vol2/Movies", CancellationToken.None);
        Assert.True(result.Accessible);
        Assert.Equal("/media-roots/222222222222", result.ServerPath);
    }
}
