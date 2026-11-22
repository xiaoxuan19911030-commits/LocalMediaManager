using System.Diagnostics;

namespace LocalMediaManager.Bridge;

public sealed record SchedulerSnapshot(int Level, bool ForegroundActive, string Reason, DateTimeOffset ChangedAt,
    int ScaleUpCount, int ScaleDownCount);

public sealed class AdaptiveMetadataScheduler
{
    private static readonly int[] Levels = [1, 2, 4, 8, 12];
    private readonly object sync = new();
    private readonly TimeSpan stableWindow;
    private readonly TimeSpan scaleDownCooldown;
    private int level = 1;
    private long stableSince = Stopwatch.GetTimestamp();
    private long lastScaleDownTicks;
    private int scaleUpCount;
    private int scaleDownCount;
    private SchedulerSnapshot snapshot = new(1, false, "INITIAL", DateTimeOffset.UtcNow, 0, 0);
    public AdaptiveMetadataScheduler(TimeSpan? stableWindow = null, TimeSpan? scaleDownCooldown = null)
    {
        this.stableWindow = stableWindow ?? TimeSpan.FromSeconds(3);
        this.scaleDownCooldown = scaleDownCooldown ?? (stableWindow is null ? TimeSpan.FromSeconds(5) : TimeSpan.Zero);
    }
    public int Level { get { lock (sync) return level; } }
    public SchedulerSnapshot Snapshot { get { lock (sync) return snapshot; } }
    public event Action<SchedulerSnapshot>? Changed;

    public int Evaluate(bool foregroundActive, bool mainWriterPressure = false, bool taskLogPressure = false,
        bool backgroundBufferPressure = false, bool providerPressure = false, bool memoryPressure = false,
        bool severe = false)
    {
        SchedulerSnapshot? changed = null;
        lock (sync)
        {
            string reason = severe ? "SEVERE" : foregroundActive ? "FOREGROUND" : mainWriterPressure ? "MAINWRITER" :
                taskLogPressure ? "TASKLOG" : backgroundBufferPressure ? "BUFFER" : providerPressure ? "PROVIDER" :
                memoryPressure ? "MEMORY" : "STABLE";
            if (reason != "STABLE")
            {
                long now = Stopwatch.GetTimestamp();
                stableSince = now;
                bool canStepDown = severe || lastScaleDownTicks == 0 || scaleDownCooldown <= TimeSpan.Zero
                    || Stopwatch.GetElapsedTime(lastScaleDownTicks, now) >= scaleDownCooldown;
                int currentIdx = Array.IndexOf(Levels, level);
                int target = severe ? 1 : currentIdx > 0 ? Levels[currentIdx - 1] : Math.Max(1, level / 2);
                if (canStepDown && target != level)
                {
                    int old = level; level = target; scaleDownCount++; lastScaleDownTicks = now;
                    changed = snapshot = new(level, foregroundActive, $"SCHEDULER_SCALE_DOWN:{reason}", DateTimeOffset.UtcNow, scaleUpCount, scaleDownCount);
                    Console.WriteLine($"SCHEDULER_LEVEL oldLevel={old} newLevel={level} reason={reason} foregroundActive={foregroundActive} providerPressure={providerPressure}");
                }
                else snapshot = snapshot with { ForegroundActive = foregroundActive, Reason = reason };
            }
            else if (level < Levels[^1] && Stopwatch.GetElapsedTime(stableSince) >= stableWindow)
            {
                int currentIdx = Array.IndexOf(Levels, level);
                int old = level; level = currentIdx >= 0 && currentIdx + 1 < Levels.Length ? Levels[currentIdx + 1] : Levels[^1]; scaleUpCount++;
                stableSince = Stopwatch.GetTimestamp();
                lastScaleDownTicks = 0;
                changed = snapshot = new(level, false, "SCHEDULER_SCALE_UP:STABLE", DateTimeOffset.UtcNow, scaleUpCount, scaleDownCount);
                Console.WriteLine($"SCHEDULER_LEVEL oldLevel={old} newLevel={level} reason=STABLE foregroundActive=false providerPressure=false");
            }
            else snapshot = snapshot with { ForegroundActive = foregroundActive, Reason = reason };
        }
        if (changed is not null) Changed?.Invoke(changed);
        return Level;
    }
    public void FailSafe(string reason)
    {
        lock (sync) { level = 1; stableSince = Stopwatch.GetTimestamp(); snapshot = new(1, true, $"FAIL_SAFE:{reason}", DateTimeOffset.UtcNow, scaleUpCount, ++scaleDownCount); }
    }
}
