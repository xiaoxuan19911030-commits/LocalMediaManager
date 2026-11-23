using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed class UnifiedAutomationScheduler : BackgroundService
{
    private readonly AutomationPlanStore store;
    private readonly string owner = $"bridge-{Environment.ProcessId}-{Guid.NewGuid():N}";
    private readonly ConcurrentDictionary<string, Func<AutomationPlan, AutomationSchedule, CancellationToken, Task<long?>>> handlers = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeSpan pollInterval;

    public UnifiedAutomationScheduler(AutomationPlanStore store, TimeSpan? pollInterval = null) { this.store = store; this.pollInterval = pollInterval ?? TimeSpan.FromSeconds(30); }
    public void RegisterHandler(string taskType, Func<AutomationPlan, AutomationSchedule, CancellationToken, Task<long?>> handler) => handlers[taskType.Trim()] = handler ?? throw new ArgumentNullException(nameof(handler));
    public Task RunOnceAsync(CancellationToken token = default) => TickAsync(token);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await TickAsync(stoppingToken); using PeriodicTimer timer = new(pollInterval); while (await timer.WaitForNextTickAsync(stoppingToken)) await TickAsync(stoppingToken);
    }

    private async Task TickAsync(CancellationToken token)
    {
        IReadOnlyList<AutomationPlan> plans;
        try { plans = await store.ReadPlansAsync(token); } catch (Exception ex) when (ex is SqliteException or IOException) { Console.Error.WriteLine($"AUTOMATION_SCHEDULER_READ_FAILED: {ex.Message}"); return; }
        foreach (AutomationPlan plan in plans.Where(p => p.IsEnabled))
        {
            // Full schedule gets first claim for shared full+incremental plans (library_scan and health_check).
            bool hasFullIncrementalPair = plan.PlanKey.Equals(AutomationSchedulerCore.LibraryScanPlanKey, StringComparison.OrdinalIgnoreCase)
                || plan.PlanKey.Equals(AutomationSchedulerCore.HealthCheckPlanKey, StringComparison.OrdinalIgnoreCase);
            AutomationSchedule? fullSchedule = hasFullIncrementalPair
                ? plan.Schedules.FirstOrDefault(s => s.ScheduleKey.Equals(AutomationSchedulerCore.FullScanScheduleKey, StringComparison.OrdinalIgnoreCase))
                : null;
            IEnumerable<AutomationSchedule> schedules = hasFullIncrementalPair
                ? plan.Schedules.OrderByDescending(s => s.ScheduleKey.Equals(AutomationSchedulerCore.FullScanScheduleKey, StringComparison.OrdinalIgnoreCase))
                : plan.Schedules;
            foreach (AutomationSchedule schedule in schedules.Where(s => s.IsEnabled))
            {
                if (!handlers.TryGetValue(schedule.TaskType, out Func<AutomationPlan, AutomationSchedule, CancellationToken, Task<long?>>? handler)) continue;
                AutomationScheduleDefinition definition = ToDefinition(plan, schedule);
                if (fullSchedule is not null && schedule.ScheduleKey.Equals(AutomationSchedulerCore.IncrementalScanScheduleKey, StringComparison.OrdinalIgnoreCase))
                {
                    AutomationTriggerDecision fullDecision = AutomationSchedulerCore.Evaluate(ToDefinition(plan, fullSchedule), new(plan.PlanKey, fullSchedule.ScheduleKey, plan.IsEnabled && fullSchedule.IsEnabled, fullSchedule.LastOccurrenceKey, fullSchedule.LastRunAt), DateTimeOffset.UtcNow);
                    if (fullDecision.ShouldTrigger) continue;
                }
                AutomationPlanState state = new(plan.PlanKey, schedule.ScheduleKey, plan.IsEnabled && schedule.IsEnabled, schedule.LastOccurrenceKey, schedule.LastRunAt);
                AutomationTriggerDecision decision = AutomationSchedulerCore.Evaluate(definition, state, DateTimeOffset.UtcNow);
                if (!decision.ShouldTrigger || !await store.TryAcquireLeaseAsync(plan.Id, schedule.Id, owner, TimeSpan.FromMinutes(2), token)) continue;
                long runId = 0;
                try
                {
                    runId = await store.StartRunAsync(plan.Id, schedule.Id, schedule.ScheduleKey, decision.OccurrenceKey, token);
                    using CancellationTokenSource heartbeatStop = CancellationTokenSource.CreateLinkedTokenSource(token);
                    Task heartbeat = LeaseHeartbeatAsync(schedule.Id, heartbeatStop.Token);
                    long? taskId;
                    try { taskId = await handler(plan, schedule, token); }
                    finally { heartbeatStop.Cancel(); try { await heartbeat; } catch (OperationCanceledException) { } }
                    DateTimeOffset? next = AutomationSchedulerCore.GetNextOccurrence(definition, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
                    await store.FinishRunAsync(runId, "Completed", taskId, token: token);
                    await store.MarkScheduleDueAsync(schedule.Id, decision.OccurrenceKey, next, "Completed", taskId, token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    if (runId != 0) await store.FinishRunAsync(runId, "Failed", error: ex.Message, token: token);
                    await store.MarkScheduleDueAsync(schedule.Id, decision.OccurrenceKey, AutomationSchedulerCore.GetNextOccurrence(definition, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow), "Failed", token: token);
                }
                finally { await store.ReleaseLeaseAsync(schedule.Id, owner, token); }
                if (hasFullIncrementalPair && schedule.ScheduleKey.Equals(AutomationSchedulerCore.FullScanScheduleKey, StringComparison.OrdinalIgnoreCase)) break;
            }
        }
    }

    private async Task LeaseHeartbeatAsync(long scheduleId, CancellationToken token)
    {
        using PeriodicTimer timer = new(TimeSpan.FromSeconds(30));
        try {
            while (await timer.WaitForNextTickAsync(token))
                if (!await store.RenewLeaseAsync(scheduleId, owner, TimeSpan.FromMinutes(2), token)) return;
        } catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { Console.Error.WriteLine($"AUTOMATION_LEASE_RENEW_FAILED: {error.Message}"); }
    }

    private static AutomationScheduleDefinition ToDefinition(AutomationPlan plan, AutomationSchedule schedule)
    {
        AutomationScheduleKind kind = schedule.ScheduleKind switch { "interval" => AutomationScheduleKind.Interval, "daily" => AutomationScheduleKind.DailyLocalTime, "weekly" => AutomationScheduleKind.WeeklyLocalTime, _ => AutomationScheduleKind.Manual };
        TimeOnly? runAt = TimeOnly.TryParse(schedule.RunAt, out TimeOnly parsed) ? parsed : null;
        return new(plan.PlanKey, schedule.ScheduleKey, schedule.Name, kind, schedule.IntervalMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : null, runAt, schedule.DaysOfWeekMask);
    }
}
