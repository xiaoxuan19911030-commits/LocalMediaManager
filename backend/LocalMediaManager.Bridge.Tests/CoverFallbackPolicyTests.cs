using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class CoverFallbackPolicyTests
{
    [Theory(DisplayName = "{0}")]
    [InlineData("同步成功且有正式封面", true, true, true, false)]
    [InlineData("同步成功但无正式封面", true, true, false, true)]
    [InlineData("同步失败", true, true, false, true)]
    [InlineData("同步处理中", true, false, false, false)]
    [InlineData("非扫描导入任务", false, true, false, false)]
    public void QueuesOnlyAfterTerminalSyncWithoutFormalPoster(string _, bool scanImport, bool syncTerminal,
        bool hasFormalPoster, bool expected)
    {
        Assert.Equal(expected, CoverFallbackPolicy.ShouldQueue(scanImport, syncTerminal, hasFormalPoster));
    }

    [Fact]
    public void ScreenshotFallbackCanBeReplacedByLaterFormalPoster()
    {
        Assert.False(CoverFallbackPolicy.ShouldQueue(true, true, true));
    }
}
