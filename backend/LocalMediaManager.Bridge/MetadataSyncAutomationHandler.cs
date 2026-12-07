namespace LocalMediaManager.Bridge;

/// <summary>
/// Adapter used by the unified scheduler for the metadata-sync plan.
///
/// The existing metadata queue remains the single business implementation.  The
/// automatic trigger only enqueues standard-library movies with overwrite=false;
/// MetadataSyncExecutor then fills missing fields and keeps existing user data.
/// EnqueueAsync already de-duplicates active work per movie, so a second scheduler
/// tick cannot create a duplicate pending task.  A library run can enqueue more
/// than one task, therefore the adapter deliberately returns null for the
/// scheduler run's optional single TaskId; the individual task rows remain the
/// source of truth in the task centre.
/// </summary>
public sealed class MetadataSyncAutomationHandler
{
    private const string PlanKey = AutomationSchedulerCore.MetadataSyncPlanKey;
    private const string ScheduleKey = "default";
    private const string TaskType = "MetadataSync";

    private readonly Func<CancellationToken, Task<BatchTaskMutationResult>> enqueue;
    private readonly Func<CancellationToken, Task<IReadOnlyList<long>>>? enqueueBatchIds;

    public MetadataSyncAutomationHandler(MetadataSyncExecutor executor)
        : this(token => executor.EnqueueLibraryAsync(null, onlyUnscraped: true).WaitAsync(token))
    {
        enqueueBatchIds = async token =>
        {
            SyncBatchLaunchResult result = await executor.EnqueueLibraryWithIdsAsync(null, onlyUnscraped: true).WaitAsync(token);
            return result.TaskIds;
        };
    }

    internal MetadataSyncAutomationHandler(Func<CancellationToken, Task<BatchTaskMutationResult>> enqueue)
    {
        this.enqueue = enqueue ?? throw new ArgumentNullException(nameof(enqueue));
    }

    public async Task<long?> ExecuteAsync(
        AutomationPlan plan,
        AutomationSchedule schedule,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(schedule);
        ValidateBinding(plan, schedule);

        // The result contains a count/message, not one task id.  The scheduler's
        // run record supports a nullable TaskId for exactly this batch case.
        _ = await enqueue(cancellationToken).ConfigureAwait(false);
        return null;
    }

    public async Task<IReadOnlyList<long>> ExecuteBatchAsync(
        AutomationPlan plan,
        AutomationSchedule schedule,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(schedule);
        ValidateBinding(plan, schedule);

        if (enqueueBatchIds is not null)
            return await enqueueBatchIds(cancellationToken).ConfigureAwait(false);
        _ = await enqueue(cancellationToken).ConfigureAwait(false);
        return [];
    }

    internal static void ValidateBinding(AutomationPlan plan, AutomationSchedule schedule)
    {
        if (!string.Equals(plan.PlanKey, PlanKey, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(plan.TaskType, TaskType, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("自动元数据同步处理器只能绑定元数据自动同步计划。");
        if (!string.Equals(schedule.ScheduleKey, ScheduleKey, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(schedule.TaskType, TaskType, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("自动元数据同步处理器只能绑定默认元数据同步子调度。");
    }
}
