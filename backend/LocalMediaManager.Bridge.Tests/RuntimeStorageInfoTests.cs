using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class RuntimeStorageInfoTests
{
    [Fact]
    public void FnosDataPathReportsManagedStoragePoolWithoutChangingContainerPaths()
    {
        RuntimeStorageInfoDto result = RuntimeStorageInfo.FromEnvironment(
            "/data", "/data/MediaStorage", "/vol2/@appdata/localmediamanager/data");

        Assert.True(result.FnosManaged);
        Assert.Equal("存储空间 2", result.StoragePool);
        Assert.Equal("/vol2/@appdata/localmediamanager/data", result.HostDataPath);
        Assert.Equal("/data", result.DataContainerPath);
        Assert.Equal("/data/MediaStorage", result.MediaStorageContainerPath);
        Assert.Equal("FnosAppStorage", result.ChangeMethod);
    }
}
