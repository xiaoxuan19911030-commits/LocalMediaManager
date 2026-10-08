using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace LocalMediaManager.PerformanceHarness;

internal sealed class PhaseB0MatrixRunner
{
    private static readonly string[] Arms = ["A_BASELINE", "B_SHARED_WRITE_COORDINATOR", "C_TASKLOG_BUFFERED_SINGLE_WRITER", "D_TASKLOG_COALESCED_BATCH"];
    private static readonly int[] Concurrencies = [2, 4];

    internal async Task<IReadOnlyList<PhaseB0Snapshot>> RunAsync(HarnessOptions options, CancellationToken token)
    {
        List<PhaseB0Snapshot> snapshots = [];
        int sequence = 0;
        foreach (string arm in Arms)
            foreach (int concurrency in Concurrencies)
                for (int run = 1; run <= 3; run++)
                {
                    sequence++;
                    PhaseB0Snapshot? snapshot = await RunChildAsync(options with { WriterArm = arm, Concurrency = concurrency }, arm, concurrency, run, sequence, token);
                    if (snapshot is not null) snapshots.Add(snapshot);
                }
        await WriteMatrixAsync(snapshots, token);
        await WriteReportsAsync(snapshots, token);
        return snapshots;
    }

    private static async Task<PhaseB0Snapshot?> RunChildAsync(HarnessOptions options, string arm, int concurrency, int run, int sequence, CancellationToken token)
    {
        string? processPath = Environment.ProcessPath;
        string? assemblyPath = Assembly.GetExecutingAssembly().Location;
        if (string.IsNullOrWhiteSpace(processPath) || string.IsNullOrWhiteSpace(assemblyPath)) throw new InvalidOperationException("Cannot locate the Harness process for Phase B-0 isolation.");
        ProcessStartInfo start = new(processPath) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        start.ArgumentList.Add(assemblyPath); start.ArgumentList.Add("--phaseb0-run");
        start.ArgumentList.Add("--arm"); start.ArgumentList.Add(arm);
        start.ArgumentList.Add("--concurrency"); start.ArgumentList.Add(concurrency.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add("--sequence"); start.ArgumentList.Add(sequence.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add("--test-root"); start.ArgumentList.Add(options.Paths.TestRoot);
        start.ArgumentList.Add("--temp-root"); start.ArgumentList.Add(options.Paths.TempRoot);
        using Process child = Process.Start(start) ?? throw new InvalidOperationException("Unable to start isolated Phase B-0 Harness process.");
        Task<string> stdout = child.StandardOutput.ReadToEndAsync(token); Task<string> stderr = child.StandardError.ReadToEndAsync(token);
        await child.WaitForExitAsync(token); string output = await stdout; string error = await stderr;
        Console.Write(output); if (!string.IsNullOrWhiteSpace(error)) Console.Error.Write(error);
        string? name = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault(x => x.StartsWith("PHASEB0_RESULT_NAME=", StringComparison.Ordinal))?.Substring("PHASEB0_RESULT_NAME=".Length);
        string? directory = string.IsNullOrWhiteSpace(name) ? null : Path.Combine(options.Paths.ResultsRoot, name);
        if (directory is null || !File.Exists(Path.Combine(directory, "metrics.json"))) { Console.Error.WriteLine($"Phase B-0 child did not return a result directory: {arm} C{concurrency} run {run}."); return null; }
        return PhaseB0Snapshot.Read(directory, arm, concurrency, run, sequence, child.ExitCode == 0);
    }

    private static async Task WriteMatrixAsync(IReadOnlyList<PhaseB0Snapshot> snapshots, CancellationToken token)
    {
        StringBuilder csv = new("Arm,Concurrency,Run,PipelineThroughput,EndToEndThroughput,MovieP50,MovieP95,MovieP99,MovieMax,MWBeginP50,MWBeginP95,MWBeginP99,MWBeginMax,MWTotalP50,MWTotalP95,MWWaitP50,MWWaitP95,TaskLogWritesPerMovie,TaskLogVisibilityP50,TaskLogVisibilityP95,TaskLogVisibilityP99,TaskLogVisibilityMax,QueueDepthAvg,QueueDepthMax,FlushBatchAvg,FlushBatchMax,TaskLogTransactionsPerMovie,TaskLogOverlapPercent,SQLiteTxnP50,SQLiteTxnP95,CPUAvg,CPUPeak,MemoryPeak,GCGen0,GCGen1,GCGen2,Errors,Busy,Locked,TaskLogLost,PendingAtShutdown,StarvationObserved,Passed,ResultDirectory\n");
        foreach (PhaseB0Snapshot s in snapshots) csv.AppendLine(s.ToCsv());
        await File.WriteAllTextAsync(Path.Combine(Environment.CurrentDirectory, "phase-b0-matrix.csv"), csv.ToString(), new UTF8Encoding(false), token);
    }

    private static async Task WriteReportsAsync(IReadOnlyList<PhaseB0Snapshot> snapshots, CancellationToken token)
    {
        static double Median(IEnumerable<double> values) { double[] a = values.Order().ToArray(); return a.Length == 0 ? 0 : a[(a.Length - 1) / 2]; }
        static string F(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
        PhaseB0Snapshot[] baseline(int c) => snapshots.Where(s => s.Arm == "A_BASELINE" && s.Concurrency == c).ToArray();
        StringBuilder md = new("# LMM Phase B-0 SQLite Writer 协调方案实验报告\n\n");
        md.AppendLine("本阶段只做 Harness-only 原型实验；未修改正式产品默认行为、SQLite journal/synchronous/busy_timeout、BackgroundBuffer 语义或用户数据，未部署 NAS、未发布版本、未进入 Phase B-1。Available/Applied Migration Version=24，DatabaseMetadata.SchemaVersion=23；`MIGRATION_VERSION_SEMANTICS_REVIEW` 保持待后续专项确认。\n");
        md.AppendLine("## 实验协议\n\n- 四个 arm：A baseline、B shared write coordinator、C bounded single writer、D coalesced batch（最多 16 条，最多等待 10 ms）。\n- C2/C4，每个 arm 每档 3 轮；每轮独立 Harness 进程、8 部 warm-up、256 部 measured fixture、Fake Provider 50 ms、独立数据库/BackgroundBuffer/media/image/cache。\n- MainWriter 优先级只在 B 的 Harness coordinator 中实现；Provider、图片、NFO 和读取操作不进入 coordinator。\n- C/D queue bounded；正常 stop 先 drain，取消/异常记录 pending/lost；本轮不宣称进程崩溃 WAL durability。\n");
        md.AppendLine("## 各 arm 中位数\n\n| Arm | C | Pipeline | Movie p95 | MW_BEGIN p95 | MW total tx p95 | MW wait p95 | TaskLog visibility p95 | TaskLog tx/movie | Queue avg/max | Batch avg/max | Overlap | Errors/Busy/Locked | Lost/Pending |\n|---|---:|---:|---:|---:|---:|---:|---:|---:|---|---|---:|---|---|");
        foreach (string arm in Arms)
            foreach (int c in Concurrencies)
            {
                PhaseB0Snapshot[] g = snapshots.Where(s => s.Arm == arm && s.Concurrency == c).ToArray(); if (g.Length == 0) continue;
                md.AppendLine($"| {arm} | {c} | {F(Median(g.Select(x => x.Pipeline)))} | {F(Median(g.Select(x => x.MovieP95)))} | {F(Median(g.Select(x => x.BeginP95)))} | {F(Median(g.Select(x => x.MainTxP95)))} | {F(Median(g.Select(x => x.MainWaitP95)))} | {F(Median(g.Select(x => x.VisibilityP95)))} | {F(Median(g.Select(x => x.TaskLogTxPerMovie)))} | {F(Median(g.Select(x => x.QueueAvg)))}/{g.Max(x => x.QueueMax)} | {F(Median(g.Select(x => x.BatchAvg)))}/{g.Max(x => x.BatchMax)} | {F(Median(g.Select(x => x.OverlapPercent)))}% | {g.Sum(x => x.Errors)}/{g.Sum(x => x.Busy)}/{g.Sum(x => x.Locked)} | {g.Sum(x => x.Lost)}/{g.Sum(x => x.Pending)} |");
            }
        md.AppendLine("\n## 相对 BASELINE=100%\n\n| Arm | C | Throughput change | Movie p95 change | MW_BEGIN p95 change | TaskLog SQLite transactions change | Visibility p95 | Memory change |\n|---|---:|---:|---:|---:|---:|---:|---:|");
        foreach (string arm in Arms.Skip(1)) foreach (int c in Concurrencies)
        {
            PhaseB0Snapshot[] a = baseline(c), g = snapshots.Where(s => s.Arm == arm && s.Concurrency == c).ToArray(); if (a.Length == 0 || g.Length == 0) continue;
            double bt = Median(a.Select(x => x.Pipeline)), gt = Median(g.Select(x => x.Pipeline)); double bm = Median(a.Select(x => x.MovieP95)), gm = Median(g.Select(x => x.MovieP95)); double bb = Median(a.Select(x => x.BeginP95)), gb = Median(g.Select(x => x.BeginP95)); double bx = Median(a.Select(x => x.TaskLogTxPerMovie)), gx = Median(g.Select(x => x.TaskLogTxPerMovie)); double bv = Median(a.Select(x => x.VisibilityP95)), gv = Median(g.Select(x => x.VisibilityP95)); double br = Median(a.Select(x => x.MemoryPeak)), gr = Median(g.Select(x => x.MemoryPeak));
            md.AppendLine($"| {arm} | {c} | {Pct(gt / bt - 1)} | {Pct(gm / bm - 1)} | {Pct(gb / bb - 1)} | {Pct(gx / bx - 1)} | {F(gv)} ms | {Pct(gr / br - 1)} |");
        }
        md.AppendLine("\n## 必答结论\n");
        foreach (int c in Concurrencies)
        {
            PhaseB0Snapshot[] a = baseline(c); if (a.Length == 0) continue;
            PhaseB0Snapshot[][] bestBegin = Arms.Select(arm => snapshots.Where(s => s.Arm == arm && s.Concurrency == c).ToArray()).Where(g => g.Length > 0).OrderBy(g => Median(g.Select(x => x.BeginP95))).ToArray();
            PhaseB0Snapshot[][] bestThroughput = Arms.Select(arm => snapshots.Where(s => s.Arm == arm && s.Concurrency == c).ToArray()).Where(g => g.Length > 0).OrderByDescending(g => Median(g.Select(x => x.Pipeline))).ToArray();
            PhaseB0Snapshot[][] bestMovie = Arms.Select(arm => snapshots.Where(s => s.Arm == arm && s.Concurrency == c).ToArray()).Where(g => g.Length > 0).OrderBy(g => Median(g.Select(x => x.MovieP95))).ToArray();
            PhaseB0Snapshot[][] bestVisibility = Arms.Select(arm => snapshots.Where(s => s.Arm == arm && s.Concurrency == c).ToArray()).Where(g => g.Length > 0).OrderBy(g => Median(g.Select(x => x.VisibilityP95))).ToArray();
            PhaseB0Snapshot[][] bestTransactions = Arms.Select(arm => snapshots.Where(s => s.Arm == arm && s.Concurrency == c).ToArray()).Where(g => g.Length > 0).OrderBy(g => Median(g.Select(x => x.TaskLogTxPerMovie))).ToArray();
            md.AppendLine($"- C{c} BASELINE：Pipeline {F(Median(a.Select(x => x.Pipeline)))} movies/min，Movie p95 {F(Median(a.Select(x => x.MovieP95)))} ms，MW_BEGIN p95 {F(Median(a.Select(x => x.BeginP95)))} ms。");
            md.AppendLine($"- C{c} MW_BEGIN p95 最低：{bestBegin[0][0].Arm}；吞吐最高：{bestThroughput[0][0].Arm}；Movie p95 最低：{bestMovie[0][0].Arm}；TaskLog visibility p95 最低：{bestVisibility[0][0].Arm}；SQLite transactions/movie 最少：{bestTransactions[0][0].Arm}。");
        }
        md.AppendLine("\n- 所有 arm 的 TaskLog 数量、TaskId/Level/Message 顺序与 BASELINE 比较；C/D 正常 stop 必须 `lost=0` 且 `pendingAtShutdown=0`。\n- queue growth 以 bounded queue depth max 与 shutdown pending 观察；持续增长或 pending 不归零判定失败。\n- starvation 以 coordinator 的 `starvationObserved`、MainWriter wait p95 及 MainWriter 完成情况判断；MainWriter 优先级不能以 TaskLog 可见性换取无限等待。\n- 正式实现前必须解决：队列满时的背压/取消语义、异常后重试与可观察失败、批事务与前台 P0 优先级、进程崩溃时的 durability、TaskLog 全局/单任务顺序定义，以及与现有恢复边界的兼容。\n");
        string candidate = Recommend(snapshots);
        md.AppendLine($"## 推荐\n\n`RECOMMENDED_CANDIDATE = {candidate}`。该结论仅表示本隔离矩阵中的候选，不是生产合并授权；正式实现留给 Phase B-1。\n");
        await File.WriteAllTextAsync(Path.Combine(Environment.CurrentDirectory, "LMM Phase B-0 SQLite Writer 协调方案实验报告.md"), md.ToString(), new UTF8Encoding(false), token);
        await File.WriteAllTextAsync(Path.Combine(Environment.CurrentDirectory, "phase-b0-summary.md"), md.ToString(), new UTF8Encoding(false), token);
        static string Pct(double value) => $"{value * 100:0.##}%";
    }

    private static string Recommend(IReadOnlyList<PhaseB0Snapshot> snapshots)
    {
        static double Median(IEnumerable<double> values) { double[] a = values.Order().ToArray(); return a.Length == 0 ? 0 : a[(a.Length - 1) / 2]; }
        PhaseB0Snapshot[] baseline = snapshots.Where(s => s.Arm == "A_BASELINE").ToArray();
        if (baseline.Length == 0) return "NONE";
        List<(string Arm, double Score)> candidates = [];
        foreach (string arm in Arms.Skip(1))
        {
            PhaseB0Snapshot[] g = snapshots.Where(s => s.Arm == arm).ToArray(); if (g.Length != baseline.Length || g.Any(s => !s.Passed || s.Errors > 0 || s.Busy > 0 || s.Locked > 0 || s.Lost > 0 || s.Pending > 0)) continue;
            bool gate = true; double score = 0;
            foreach (int c in Concurrencies)
            {
                PhaseB0Snapshot[] a = baseline.Where(s => s.Concurrency == c).ToArray(), x = g.Where(s => s.Concurrency == c).ToArray(); if (a.Length == 0 || x.Length == 0) { gate = false; break; }
                double at = Median(a.Select(s => s.Pipeline)), xt = Median(x.Select(s => s.Pipeline)), am = Median(a.Select(s => s.MovieP95)), xm = Median(x.Select(s => s.MovieP95));
                if (xt <= at || xm > am) gate = false;
                score += (xt / at - 1) + (Median(a.Select(s => s.BeginP95)) - Median(x.Select(s => s.BeginP95))) / Math.Max(1, Median(a.Select(s => s.BeginP95)));
            }
            if (gate) candidates.Add((arm, score));
        }
        return candidates.OrderByDescending(x => x.Score).Select(x => x.Arm).FirstOrDefault() ?? "NONE";
    }

    internal sealed record PhaseB0Snapshot(string Arm, int Concurrency, int Run, string ResultDirectory, bool Passed, double Pipeline, double EndToEnd, double MovieP50, double MovieP95, double MovieP99, double MovieMax, double BeginP50, double BeginP95, double BeginP99, double BeginMax, double MainTxP50, double MainTxP95, double MainWaitP50, double MainWaitP95, double TaskLogPerMovie, double VisibilityP50, double VisibilityP95, double VisibilityP99, double VisibilityMax, double QueueAvg, int QueueMax, double BatchAvg, int BatchMax, double TaskLogTxPerMovie, double OverlapPercent, double SqliteP50, double SqliteP95, double CpuAvg, double CpuPeak, double MemoryPeak, long Gc0, long Gc1, long Gc2, int Errors, int Busy, int Locked, long Lost, long Pending, bool Starvation)
    {
        internal string ToCsv() => string.Join(',', Arm, Concurrency, Run, F(Pipeline), F(EndToEnd), F(MovieP50), F(MovieP95), F(MovieP99), F(MovieMax), F(BeginP50), F(BeginP95), F(BeginP99), F(BeginMax), F(MainTxP50), F(MainTxP95), F(MainWaitP50), F(MainWaitP95), F(TaskLogPerMovie), F(VisibilityP50), F(VisibilityP95), F(VisibilityP99), F(VisibilityMax), F(QueueAvg), QueueMax, F(BatchAvg), BatchMax, F(TaskLogTxPerMovie), F(OverlapPercent), F(SqliteP50), F(SqliteP95), F(CpuAvg), F(CpuPeak), F(MemoryPeak), Gc0, Gc1, Gc2, Errors, Busy, Locked, Lost, Pending, Starvation, Passed, $"\"{ResultDirectory.Replace("\"", "\"\"")}\"");
        internal static PhaseB0Snapshot Read(string directory, string arm, int concurrency, int run, int sequence, bool processPassed)
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "metrics.json"))); JsonElement root = doc.RootElement;
            double N(string name) => root.TryGetProperty(name, out JsonElement x) && x.ValueKind == JsonValueKind.Number ? x.GetDouble() : 0;
            int I(string name) => (int)N(name); bool B(string name) => root.TryGetProperty(name, out JsonElement x) && x.ValueKind == JsonValueKind.True;
            double P(string parent, string child) => root.TryGetProperty(parent, out JsonElement x) && x.TryGetProperty(child, out JsonElement y) && y.ValueKind == JsonValueKind.Number ? y.GetDouble() : 0;
            double Q(string parent, string child, string grandchild) => root.TryGetProperty(parent, out JsonElement x) && x.TryGetProperty(child, out JsonElement y) && y.TryGetProperty(grandchild, out JsonElement z) && z.ValueKind == JsonValueKind.Number ? z.GetDouble() : 0;
            long L(string parent, string child) => (long)P(parent, child);
            return new(arm, concurrency, run, directory, processPassed && B("correctnessGate") && I("errors") == 0 && P("taskLogWriter", "lost") == 0 && P("taskLogWriter", "pendingAtShutdown") == 0, N("pipelineThroughputMoviesPerMinute"), N("endToEndRunThroughputMoviesPerMinute"), P("movieTotalMs", "p50"), P("movieTotalMs", "p95"), P("movieTotalMs", "p99"), P("movieTotalMs", "max"), Q("mainWriterBeginContention", "withTaskLog", "p50"), Q("mainWriterBeginContention", "withTaskLog", "p95"), Q("mainWriterBeginContention", "withTaskLog", "p99"), Q("mainWriterBeginContention", "withTaskLog", "max"), P("mainWriterTransactionMs", "p50"), P("mainWriterTransactionMs", "p95"), P("mainWriterWaitMs", "p50"), P("mainWriterWaitMs", "p95"), N("taskLogPerMovie"), P("taskLogWriter", "visibilityP50Ms"), P("taskLogWriter", "visibilityP95Ms"), P("taskLogWriter", "visibilityP99Ms"), P("taskLogWriter", "visibilityMaxMs"), P("taskLogWriter", "queueDepthAverage"), (int)P("taskLogWriter", "queueDepthMax"), P("taskLogWriter", "flushBatchAverage"), (int)P("taskLogWriter", "flushBatchMax"), P("taskLogWriter", "transactions") / Math.Max(1, N("completedMovies")), P("mainWriterOverlap", "withOverlapPercent"), P("transactionDiagnosticsMs", "p50"), P("transactionDiagnosticsMs", "p95"), P("resource", "cpuAvg"), P("resource", "cpuPeak"), P("resource", "memoryPeak"), L("resource", "gen0"), L("resource", "gen1"), L("resource", "gen2"), I("errors"), I("busyCount"), I("lockedCount"), (long)P("taskLogWriter", "lost"), (long)P("taskLogWriter", "pendingAtShutdown"), false);
        }
        private static string F(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
    }
}
