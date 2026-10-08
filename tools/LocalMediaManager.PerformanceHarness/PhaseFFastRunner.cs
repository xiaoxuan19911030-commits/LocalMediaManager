using System.Globalization;
using LocalMediaManager.Bridge;

namespace LocalMediaManager.PerformanceHarness;

public sealed class PhaseFFastRunner
{
    public async Task<int> RunAsync(CancellationToken token)
    {
        string root = Path.Combine(HarnessPaths.CreateDefault().ResultsRoot, $"phasef-fast-{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfffZ}");
        Directory.CreateDirectory(root);
        var rows = new List<string> { "Scenario,Run,LevelTrace,FinalLevel,ScaleUps,ScaleDowns,Passed" };
        foreach (string scenario in new[] { "IDLE", "FOREGROUND_PRESSURE", "DB_PRESSURE", "RECOVERY" })
            for (int run = 1; run <= 2; run++)
            {
                token.ThrowIfCancellationRequested();
                var scheduler = new AdaptiveMetadataScheduler(TimeSpan.FromMilliseconds(30));
                List<int> trace = [];
                if (scenario == "IDLE") { await Task.Delay(35, token); trace.Add(scheduler.Evaluate(false)); await Task.Delay(35, token); trace.Add(scheduler.Evaluate(false)); }
                else if (scenario == "FOREGROUND_PRESSURE") { await Task.Delay(35, token); scheduler.Evaluate(false); await Task.Delay(5, token); trace.Add(scheduler.Evaluate(true)); trace.Add(scheduler.Evaluate(true, severe: true)); }
                else if (scenario == "DB_PRESSURE") { await Task.Delay(35, token); scheduler.Evaluate(false); await Task.Delay(35, token); scheduler.Evaluate(false); trace.Add(scheduler.Evaluate(false, mainWriterPressure: true)); trace.Add(scheduler.Evaluate(false, mainWriterPressure: true, severe: true)); }
                else { trace.Add(scheduler.Evaluate(false, severe: true)); await Task.Delay(35, token); trace.Add(scheduler.Evaluate(false)); await Task.Delay(35, token); trace.Add(scheduler.Evaluate(false)); }
                bool passed = scenario == "IDLE" ? trace[^1] == 4 : scenario == "RECOVERY" ? trace.SequenceEqual([1, 2, 4]) : trace[^1] <= 2;
                SchedulerSnapshot s = scheduler.Snapshot;
                rows.Add(string.Join(',', scenario, run, $"\"{string.Join("/", trace)}\"", s.Level, s.ScaleUpCount, s.ScaleDownCount, passed));
            }
        await File.WriteAllLinesAsync(Path.Combine(root, "phase-f-fast-scenarios.csv"), rows, token);
        return rows.Skip(1).All(row => row.EndsWith(",True", StringComparison.OrdinalIgnoreCase)) ? 0 : 1;
    }
}
