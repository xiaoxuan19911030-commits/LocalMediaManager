using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using LocalMediaManager.Bridge;

namespace LocalMediaManager.PerformanceHarness;

internal sealed class PhaseB1MatrixRunner
{
    private static readonly string[] Profiles = ["S", "M", "L"];

    internal async Task<int> RunAsync(HarnessOptions options, CancellationToken token)
    {
        List<B1Snapshot> tuning = [];
        int sequence = 0;
        foreach (string profile in Profiles)
            foreach (int concurrency in new[] { 2, 4 })
                for (int run = 1; run <= 3; run++)
                    tuning.Add(await RunChildAsync(options, "tuning", profile, concurrency, ++sequence, run, token));
        string selected = ChooseProfile(tuning);
        List<B1Snapshot> scaling = [];
        foreach (int concurrency in new[] { 1, 2, 4, 8 })
            for (int run = 1; run <= 3; run++)
                scaling.Add(await RunChildAsync(options, "scaling", selected, concurrency, ++sequence, run, token));
        await WriteArtifactsAsync(tuning, scaling, selected, token);
        return tuning.Concat(scaling).All(x => x.Passed) ? 0 : 1;
    }

    private static async Task<B1Snapshot> RunChildAsync(HarnessOptions options, string mode, string profile, int concurrency, int sequence, int run, CancellationToken token)
    {
        string processPath = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot locate Harness process.");
        string assemblyPath = Assembly.GetExecutingAssembly().Location;
        ProcessStartInfo start = new(processPath) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        start.ArgumentList.Add(assemblyPath); start.ArgumentList.Add("--phaseb1-run");
        start.ArgumentList.Add("--mode"); start.ArgumentList.Add(mode); start.ArgumentList.Add("--profile"); start.ArgumentList.Add(profile);
        start.ArgumentList.Add("--concurrency"); start.ArgumentList.Add(concurrency.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add("--sequence"); start.ArgumentList.Add(sequence.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add("--test-root"); start.ArgumentList.Add(options.Paths.TestRoot); start.ArgumentList.Add("--temp-root"); start.ArgumentList.Add(options.Paths.TempRoot);
        using Process child = Process.Start(start) ?? throw new InvalidOperationException("Unable to start Phase B-1 child.");
        string stdout = await child.StandardOutput.ReadToEndAsync(token); string stderr = await child.StandardError.ReadToEndAsync(token); await child.WaitForExitAsync(token);
        Console.Write(stdout); if (!string.IsNullOrWhiteSpace(stderr)) Console.Error.Write(stderr);
        string? name = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault(x => x.StartsWith("PHASEB1_RESULT_NAME=", StringComparison.Ordinal))?.Substring("PHASEB1_RESULT_NAME=".Length);
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException($"Phase B-1 child returned no result: {profile} C{concurrency} run {run}.");
        string directory = Path.Combine(options.Paths.ResultsRoot, name);
        return B1Snapshot.Read(directory, mode, profile, concurrency, run, child.ExitCode == 0);
    }

    private static string ChooseProfile(IReadOnlyList<B1Snapshot> snapshots)
    {
        // Provisional budget is a gate when met; among passing profiles prefer the largest transaction reduction.
        B1Snapshot[] valid = snapshots.Where(x => x.Passed && x.Lost == 0 && x.Pending == 0 && x.Errors == 0 && x.VisibilityP95 <= 250 && x.VisibilityP99 <= 500).ToArray();
        if (valid.Length > 0) return valid.GroupBy(x => x.Profile).OrderByDescending(g => g.Average(x => x.TransactionsPerMovie)).Select(g => g.Key).First();
        // If no profile meets the provisional visibility budget, choose the lowest visibility tradeoff and report the tradeoff.
        return snapshots.GroupBy(x => x.Profile).OrderBy(g => g.Average(x => x.VisibilityP95)).ThenBy(g => g.Average(x => x.VisibilityP99)).Select(g => g.Key).FirstOrDefault() ?? "M";
    }

    private static async Task WriteArtifactsAsync(IReadOnlyList<B1Snapshot> tuning, IReadOnlyList<B1Snapshot> scaling, string selected, CancellationToken token)
    {
        await File.WriteAllTextAsync("phase-b1-tuning.csv", Csv(tuning), new UTF8Encoding(false), token);
        await File.WriteAllTextAsync("phase-b1-scaling.csv", Csv(scaling), new UTF8Encoding(false), token);
        static string Row(B1Snapshot x) => string.Join(',', x.Mode, x.Profile, x.Concurrency, x.Run, F(x.Pipeline), F(x.MovieP95), F(x.BeginP95), F(x.VisibilityP95), F(x.VisibilityP99), F(x.TransactionsPerMovie), x.QueueMax, x.Errors, x.Lost, x.Pending, x.Passed, $"\"{x.ResultDirectory.Replace("\"", "\"\"")}\"");
        static string Csv(IReadOnlyList<B1Snapshot> values) => "Mode,Profile,Concurrency,Run,PipelineThroughput,MovieP95,MWBeginP95,VisibilityP95,VisibilityP99,TransactionsPerMovie,QueueMax,Errors,Lost,Pending,Passed,ResultDirectory\n" + string.Join(Environment.NewLine, values.Select(Row)) + Environment.NewLine;
        static string F(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
        static double Median(IEnumerable<double> values) { double[] a = values.Order().ToArray(); return a.Length == 0 ? 0 : a[(a.Length - 1) / 2]; }
        StringBuilder md = new("# LMM Phase B-1 TaskLog Batch Writer 实施报告\n\n");
        md.AppendLine("本阶段将正式 TaskLogService 切换到带 persistence acknowledgement 的 bounded coalesced batch writer；未修改 MetadataSync concurrency、MainWriter、BackgroundBuffer、SQLite 参数、Provider、Image workflow、Tasks API、前端或部署配置，未部署 NAS、未发布版本。\n");
        md.AppendLine("## 架构与语义\n\n- 生产默认 profile：`M = capacity 128 / maxBatchSize 8 / maxWait 5 ms`（最终参数由本轮调优决定）。\n- 每个 accepted entry 携带 acknowledgement；只有 batch COMMIT 成功后对应 `TaskLogService.WriteAsync` 才完成。入队前取消不接受；入队后取消不能撤回 accepted entry。\n- bounded channel 使用 backpressure；正常停止停止接收、drain、flush、等待 ACK，`lost=0`、`pendingAtShutdown=0` 才算通过。硬崩溃前尚未 ACK 的内存队列条目仍可能丢失，不宣称断电 durability。\n- batch 只执行参数化 TaskLogs INSERT 和短事务；不包含 Provider、File/Image/NFO 或其它网络操作。有限 3 次 busy/locked retry，失败向所有对应调用方明确 fault。\n");
        md.AppendLine($"## S/M/L 调优（C2/C4 各 3 轮）\n\n选择结果：`{selected}`。可见性预算为 provisional：p95 ≤250 ms、p99 ≤500 ms；若未满足，结果标记为 tradeoff，不伪造通过。\n\n| Profile | C | Pipeline median | Movie p95 median | MW_BEGIN p95 median | Visibility p95/p99 median | Tx/movie median | Queue max | Errors/Lost/Pending |\n|---|---:|---:|---:|---:|---:|---:|---:|---|\n");
        foreach (var g in tuning.GroupBy(x => (x.Profile, x.Concurrency)).OrderBy(x => x.Key.Profile).ThenBy(x => x.Key.Concurrency))
            md.AppendLine($"| {g.Key.Profile} | {g.Key.Concurrency} | {Median(g.Select(x => x.Pipeline)):0.###} | {Median(g.Select(x => x.MovieP95)):0.###} | {Median(g.Select(x => x.BeginP95)):0.###} | {Median(g.Select(x => x.VisibilityP95)):0.###}/{Median(g.Select(x => x.VisibilityP99)):0.###} | {Median(g.Select(x => x.TransactionsPerMovie)):0.###} | {g.Max(x => x.QueueMax)} | {g.Sum(x => x.Errors)}/{g.Sum(x => x.Lost)}/{g.Sum(x => x.Pending)} |");
        md.AppendLine("\n## 生产级 writer scaling 子集（C1/C2/C4/C8，各 3 轮）\n\n| C | Pipeline median | Movie p95 median | MW_BEGIN p95 median | Visibility p95/p99 median | Tx/movie median | Errors/Lost/Pending |\n|---:|---:|---:|---:|---:|---:|---|\n");
        foreach (var g in scaling.GroupBy(x => x.Concurrency).OrderBy(x => x.Key)) md.AppendLine($"| {g.Key} | {Median(g.Select(x => x.Pipeline)):0.###} | {Median(g.Select(x => x.MovieP95)):0.###} | {Median(g.Select(x => x.BeginP95)):0.###} | {Median(g.Select(x => x.VisibilityP95)):0.###}/{Median(g.Select(x => x.VisibilityP99)):0.###} | {Median(g.Select(x => x.TransactionsPerMovie)):0.###} | {g.Sum(x => x.Errors)}/{g.Sum(x => x.Lost)}/{g.Sum(x => x.Pending)} |");
        md.AppendLine("\n## 停止边界\n\n本报告只完成 Phase B-1；是否进入 Phase B-2 或下一整改项需基于 visibility tradeoff、业务回归和人工验收另行决定。本阶段未部署 NAS、未生成 FPK、未发布版本。\n");
        await File.WriteAllTextAsync("LMM Phase B-1 TaskLog Batch Writer 实施报告.md", md.ToString(), new UTF8Encoding(false), token);
        await File.WriteAllTextAsync("phase-b1-summary.md", md.ToString(), new UTF8Encoding(false), token);
    }

    internal sealed record B1Snapshot(string Mode, string Profile, int Concurrency, int Run, string ResultDirectory, bool Passed, double Pipeline, double MovieP95, double BeginP95, double VisibilityP95, double VisibilityP99, double TransactionsPerMovie, int QueueMax, int Errors, long Lost, long Pending)
    {
        internal static B1Snapshot Read(string directory, string mode, string profile, int concurrency, int run, bool processPassed)
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "metrics.json"))); JsonElement r = doc.RootElement;
            double N(string n) => r.TryGetProperty(n, out JsonElement e) && e.ValueKind == JsonValueKind.Number ? e.GetDouble() : 0;
            double P(string p, string n) => r.TryGetProperty(p, out JsonElement e) && e.TryGetProperty(n, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
            double Q(string p, string c, string n) => r.TryGetProperty(p, out JsonElement e) && e.TryGetProperty(c, out JsonElement v) && v.TryGetProperty(n, out JsonElement z) && z.ValueKind == JsonValueKind.Number ? z.GetDouble() : 0;
            bool B(string n) => r.TryGetProperty(n, out JsonElement e) && e.ValueKind == JsonValueKind.True;
            int I(string n) => (int)N(n);
            long L(string p, string n) => (long)P(p, n);
            double tx = P("taskLogWriter", "transactions") / Math.Max(1, N("completedMovies"));
            return new(mode, profile, concurrency, run, directory, processPassed && B("correctnessGate") && I("errors") == 0 && L("taskLogWriter", "lost") == 0 && L("taskLogWriter", "pendingAtShutdown") == 0, N("pipelineThroughputMoviesPerMinute"), P("movieTotalMs", "p95"), Q("mainWriterBeginContention", "withTaskLog", "p95"), P("taskLogWriter", "visibilityP95Ms"), P("taskLogWriter", "visibilityP99Ms"), tx, (int)P("taskLogWriter", "queueDepthMax"), I("errors"), L("taskLogWriter", "lost"), L("taskLogWriter", "pendingAtShutdown"));
        }
    }
}
