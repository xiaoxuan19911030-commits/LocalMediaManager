using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class MetadataSyncAutomationHandlerTests
{
    [Fact]
    public async Task AutomaticRunDelegatesToExistingNonDestructiveLibraryQueue()
    {
        int calls = 0;
        var handler = new MetadataSyncAutomationHandler(_ =>
        {
            calls++;
            return Task.FromResult(new BatchTaskMutationResult(3, "queued"));
        });

        long? taskId = await handler.ExecuteAsync(CreatePlan(), CreateSchedule(), CancellationToken.None);

        Assert.Null(taskId); // one scheduler run may enqueue a batch of task rows
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task WrongPlanOrScheduleIsRejectedBeforeQueueing()
    {
        int calls = 0;
        var handler = new MetadataSyncAutomationHandler(_ =>
        {
            calls++;
            return Task.FromResult(new BatchTaskMutationResult(1, "queued"));
        });

        AutomationPlan wrongPlan = CreatePlan() with { PlanKey = "library_scan", TaskType = "LibraryScan" };
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.ExecuteAsync(wrongPlan, CreateSchedule(), CancellationToken.None));

        AutomationSchedule wrongSchedule = CreateSchedule() with { ScheduleKey = "incremental", TaskType = "LibraryScan" };
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.ExecuteAsync(CreatePlan(), wrongSchedule, CancellationToken.None));

        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task CancellationIsPassedToQueueAndDoesNotPretendSuccess()
    {
        using var source = new CancellationTokenSource();
        await source.CancelAsync();
        var handler = new MetadataSyncAutomationHandler(token =>
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(new BatchTaskMutationResult(0, "queued"));
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            handler.ExecuteAsync(CreatePlan(), CreateSchedule(), source.Token));
    }

    private static AutomationPlan CreatePlan() => new(
        10, AutomationSchedulerCore.MetadataSyncPlanKey, "元数据自动同步", "补齐缺失元数据", "MetadataSync", true,
        true, 2, "{}", null, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, []);

    private static AutomationSchedule CreateSchedule() => new(
        20, 10, "default", "元数据同步", "MetadataSync", true, "daily", null, "04:00", 127, "{}",
        null, DateTimeOffset.UtcNow, null, null, null, 0, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
}
