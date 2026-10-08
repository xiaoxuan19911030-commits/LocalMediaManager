using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class AdaptiveMetadataSchedulerTests
{
    [Fact]
    public async Task Idle_scales_up_one_level_at_a_time()
    {
        var scheduler = new AdaptiveMetadataScheduler(TimeSpan.FromMilliseconds(10));
        Assert.Equal(1, scheduler.Level);
        await Task.Delay(15); Assert.Equal(2, scheduler.Evaluate(false));
        await Task.Delay(15); Assert.Equal(4, scheduler.Evaluate(false));
    }

    [Fact]
    public async Task Pressure_scales_down_fast_and_recovery_is_hysteretic()
    {
        var scheduler = new AdaptiveMetadataScheduler(TimeSpan.FromMilliseconds(10));
        await Task.Delay(15); scheduler.Evaluate(false);
        await Task.Delay(15); scheduler.Evaluate(false);
        Assert.Equal(4, scheduler.Level);
        Assert.Equal(2, scheduler.Evaluate(true));
        Assert.Equal(1, scheduler.Evaluate(true, severe: true));
        await Task.Delay(15); Assert.Equal(2, scheduler.Evaluate(false));
        await Task.Delay(15); Assert.Equal(4, scheduler.Evaluate(false));
    }

    [Fact]
    public void Fail_safe_forces_level_one()
    {
        var scheduler = new AdaptiveMetadataScheduler();
        scheduler.FailSafe("test");
        Assert.Equal(1, scheduler.Level);
        Assert.Contains("FAIL_SAFE", scheduler.Snapshot.Reason);
    }
}
