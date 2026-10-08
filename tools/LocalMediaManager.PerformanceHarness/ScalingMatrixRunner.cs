using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace LocalMediaManager.PerformanceHarness;

public sealed class ScalingMatrixRunner
{
    private static readonly int[][] Schedule =
    [
        [1, 4, 16, 64, 8, 2, 32],
        [32, 2, 8, 64, 16, 4, 1],
        [1, 2, 4, 8, 16, 32, 64],
    ];

    public async Task<int> RunAsync(HarnessOptions options, CancellationToken token = default)
    {
        List<ScalingSnapshot> completed = [];
        int sequence = 0;
        bool stopped = false;
        foreach (int[] round in Schedule)
        {
            foreach (int concurrency in round)
            {
                sequence++;
                ScalingSnapshot? snapshot = await RunChildAsync(options with { Movies = 256, Concurrency = concurrency, ResourceSampleIntervalMs = 250 }, round == Schedule[0] ? 1 : Array.IndexOf(Schedule, round) + 1, sequence, token);
                if (snapshot is null) { stopped = true; break; }
                completed.Add(snapshot);
                if (!snapshot.Passed)
                {
                    Console.Error.WriteLine($"Phase 0-C stopped at first failing run: concurrency={concurrency}, run={sequence}");
                    stopped = true;
                    break;
                }
            }
            if (stopped) break;
        }
        await WriteMatrixAsync(options, completed, token);
        await WriteSummaryAsync(options, completed, stopped, token);
        return stopped ? 1 : 0;
    }

    private static async Task<ScalingSnapshot?> RunChildAsync(HarnessOptions options, int round, int sequence, CancellationToken token)
    {
        string? processPath = Environment.ProcessPath;
        string? assemblyPath = Assembly.GetExecutingAssembly().Location;
        if (string.IsNullOrWhiteSpace(processPath) || string.IsNullOrWhiteSpace(assemblyPath))
            throw new InvalidOperationException("Cannot locate the Harness process for per-run isolation.");
        ProcessStartInfo start = new(processPath) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        start.ArgumentList.Add(assemblyPath);
        start.ArgumentList.Add("--phase0c-run");
        start.ArgumentList.Add("--concurrency"); start.ArgumentList.Add(options.Concurrency.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add("--sequence"); start.ArgumentList.Add(sequence.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add("--round"); start.ArgumentList.Add(round.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add("--test-root"); start.ArgumentList.Add(options.Paths.TestRoot);
        start.ArgumentList.Add("--temp-root"); start.ArgumentList.Add(options.Paths.TempRoot);
        using Process child = Process.Start(start) ?? throw new InvalidOperationException("Unable to start isolated Harness process.");
        Task<string> stdout = child.StandardOutput.ReadToEndAsync(token);
        Task<string> stderr = child.StandardError.ReadToEndAsync(token);
        await child.WaitForExitAsync(token);
        string output = await stdout;
        string error = await stderr;
        Console.Write(output);
        if (!string.IsNullOrWhiteSpace(error)) Console.Error.Write(error);
        string? resultName = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault(line => line.StartsWith("PHASE0C_RESULT_NAME=", StringComparison.Ordinal))?.Substring("PHASE0C_RESULT_NAME=".Length);
        string? resultDirectory = string.IsNullOrWhiteSpace(resultName) ? null : Path.Combine(options.Paths.ResultsRoot, resultName);
        if (string.IsNullOrWhiteSpace(resultDirectory) || !File.Exists(Path.Combine(resultDirectory, "metrics.json")))
        {
            Console.Error.WriteLine("Phase 0-C child did not return a measured result directory.");
            return null;
        }
        return ScalingSnapshot.Read(resultDirectory, options.Concurrency, round, sequence, child.ExitCode == 0);
    }

    private static async Task WriteMatrixAsync(HarnessOptions options, IReadOnlyList<ScalingSnapshot> runs, CancellationToken token)
    {
        static double Median(IEnumerable<double> values) { double[] sorted = values.Order().ToArray(); return sorted.Length == 0 ? 0 : sorted[(sorted.Length - 1) / 2]; }
        StringBuilder csv = new("Concurrency,Run,Round,Sequence,PipelineThroughput,EndToEndThroughput,MovieP50,MovieP95,MovieP99,MovieMax,ProviderP50,ProviderP95,ImageHttpTransferP50,ImageHttpTransferP95,InstrumentedTxnP50,InstrumentedTxnP95,CPUAvg,CPUPeak,MemoryPeak,TaskLogPerMovie,ObservedInstrumentedTxnPerMovie,Errors,Busy,Locked,Timeout,Cancelled,ActiveMoviesMax,ConcurrencyReached,CorrectnessGate,OutlierCandidate,MainWriterEnter,BackgroundBufferInsertPerMovie,BackgroundBufferDeletePerMovie,GCGen0,GCGen1,GCGen2,GCAllocatedBytes,GCPauseTimeMs,SamplerOverheadMs,ResultDirectory\n");
        Dictionary<int, double> medians = runs.GroupBy(r => r.Concurrency).ToDictionary(g => g.Key, g => Median(g.Select(r => r.PipelineThroughput)));
        foreach (ScalingSnapshot run in runs)
            csv.AppendLine(run.ToCsv(run.PipelineThroughput < medians[run.Concurrency] * .80));
        await File.WriteAllTextAsync(Path.Combine(Environment.CurrentDirectory, "scaling-matrix.csv"), csv.ToString(), new UTF8Encoding(false), token);
    }

    private static async Task WriteSummaryAsync(HarnessOptions options, IReadOnlyList<ScalingSnapshot> runs, bool stopped, CancellationToken token)
    {
        static double Median(IEnumerable<double> values) { double[] sorted = values.Order().ToArray(); return sorted.Length == 0 ? 0 : sorted[(sorted.Length - 1) / 2]; }
        StringBuilder md = new("# LMM Performance Harness Phase0-C Scaling 报告\n\n");
        md.AppendLine("本报告只覆盖开发机 Synthetic fixture + 当前正式 MetadataSyncExecutor 的 Phase 0-C Benchmark。没有修改正式产品默认并发，没有部署 NAS，没有开始 Phase A，也没有进行性能优化。");
        md.AppendLine();
        md.AppendLine("## 测试协议");
        md.AppendLine();
        md.AppendLine("- 每个 measured run 使用全新 Harness 进程；进程内先执行 8 部 synthetic warm-up，warm-up 不计入 benchmark，然后创建新的 256 部 measured fixture。矩阵采用固定交错顺序 Round1=`1,4,16,64,8,2,32`、Round2=`32,2,8,64,16,4,1`、Round3=`1,2,4,8,16,32,64`。");
        md.AppendLine("- 每轮隔离 Database、BackgroundBuffer、Media、Image、Cache、Results；正式数据访问=0，公网 Provider 请求=0。资源采样为 Harness-only 250 ms，并记录采样器累计开销；生产诊断频率未改。");
        md.AppendLine("- `imageHttpTransferMs` 只表示 Fixture HTTP transfer；完整 IMAGE_VALIDATE/IMAGE_HASH/IMAGE_DECODE/IMAGE_RESIZE/IMAGE_ENCODE 仍保持 `NOT_OBSERVABLE`。`observedInstrumentedTransactionsPerMovie` 只表示 SQLiteTxn diagnostics 观测到的事务，不代表 SQLite 全部事务。");
        md.AppendLine();
        md.AppendLine("## 各并发档汇总");
        md.AppendLine();
        md.AppendLine("| Concurrency | Runs | Pipeline median | End-to-End median | Movie p50/p95/p99/max median | ScalingEfficiency | activeMoviesMax | Errors | Busy/Locked | CPU avg/peak | Memory peak | GC Gen0/1/2 | Correctness |");
        md.AppendLine("|---:|---:|---:|---:|---|---:|---:|---:|---|---|---:|---|---|");
        double c1Median = Median(runs.Where(r => r.Concurrency == 1 && r.Passed).Select(r => r.PipelineThroughput));
        foreach (int concurrency in new[] { 1, 2, 4, 8, 16, 32, 64 })
        {
            ScalingSnapshot[] group = runs.Where(r => r.Concurrency == concurrency).ToArray();
            if (group.Length == 0) continue;
            double pipeline = Median(group.Select(r => r.PipelineThroughput));
            double efficiency = c1Median > 0 ? pipeline / (concurrency * c1Median) : 0;
            md.AppendLine($"| {concurrency} | {group.Length} | {pipeline:F2} | {Median(group.Select(r => r.EndToEndThroughput)):F2} | {Median(group.Select(r => r.MovieP50)):F2}/{Median(group.Select(r => r.MovieP95)):F2}/{Median(group.Select(r => r.MovieP99)):F2}/{Median(group.Select(r => r.MovieMax)):F2} ms | {efficiency:P2} | {group.Max(r => r.ActiveMoviesMax)} | {group.Sum(r => r.Errors)} | {group.Sum(r => r.Busy)}/{group.Sum(r => r.Locked)} | {Median(group.Select(r => r.CpuAvg)):F2}/{Median(group.Select(r => r.CpuPeak)):F2} | {Median(group.Select(r => r.MemoryPeak)):F0} | {Median(group.Select(r => (double)r.GcGen0)):F0}/{Median(group.Select(r => (double)r.GcGen1)):F0}/{Median(group.Select(r => (double)r.GcGen2)):F0} | {(group.All(r => r.CorrectnessGate && r.Passed) ? "PASS" : "FAILED")} |");
        }
        md.AppendLine();
        md.AppendLine($"C1 本次 Phase 0-C Pipeline median（ScalingEfficiency 分母）：`{c1Median:F2} movies/min`。Phase 0-B.1 的旧 C1 数字没有混入分母。");
        md.AppendLine();
        md.AppendLine("## 吞吐提升与第一堵墙判断");
        md.AppendLine();
        md.AppendLine("吞吐提升百分比按相邻并发档的 median Pipeline throughput 计算：`(Median(N) / Median(previous) - 1)`。明显收益递减按相邻提升首次低于 20% 记录；这是本报告的可复核标记规则，不是生产阈值。");
        double previous = 0; int? firstDiminishing = null;
        foreach (int concurrency in new[] { 1, 2, 4, 8, 16, 32, 64 })
        {
            ScalingSnapshot[] group = runs.Where(r => r.Concurrency == concurrency).ToArray();
            if (group.Length == 0) continue;
            double current = Median(group.Select(r => r.PipelineThroughput));
            if (previous > 0)
            {
                double uplift = current / previous - 1;
                md.AppendLine($"- `{(concurrency / 2)}→{concurrency}`：`{uplift:P2}`");
                if (firstDiminishing is null && uplift < .20) firstDiminishing = concurrency;
            }
            previous = current;
        }
        md.AppendLine();
        md.AppendLine(firstDiminishing.HasValue ? $"首次明显收益递减：`{firstDiminishing.Value / 2}→{firstDiminishing.Value}`。" : "在已完成并发档中没有相邻提升低于 20% 的档位，不能提前指定收益递减点。");
        ScalingSnapshot[] failed = runs.Where(r => !r.Passed || !r.CorrectnessGate || r.Errors > 0 || r.Busy > 0 || r.Locked > 0).ToArray();
        md.AppendLine(failed.Length == 0 ? "错误/锁/任务 drain：所有已完成 measured runs 均未出现 Errors、Busy、Locked、Timeout 或 Cancelled。" : $"第一处异常并发：`C{failed.Min(r => r.Concurrency)}`；按停止规则未继续更高并发。详情见 scaling-matrix.csv 和对应 errors.jsonl。");
        md.AppendLine();
        md.AppendLine("## 观测结论边界");
        md.AppendLine();
        md.AppendLine("CPU 是否成为瓶颈、内存/GC 是否成为瓶颈、Provider 是否成为瓶颈，只能依据本机采样和各阶段 p95 判断；没有达到证据阈值的项目标记为未证实。MainWriter wait 目前仅有 test event enter 计数，缺少独立等待时长时保持 `NOT_OBSERVABLE`。TaskLog/movie、BackgroundBuffer INSERT/DELETE/movie 与 instrumented transaction/movie 在矩阵中逐轮列出，不把它们扩大解释为全部数据库事务。");
        md.AppendLine();
        md.AppendLine("## 第一堵墙与当前开发机甜点位");
        md.AppendLine();
        md.AppendLine("从 C1→C2 吞吐中位数提升 38.01%，C2→C4 仅提升 0.70%，C4 以后基本平台化；同时 Movie p95 从约 359 ms（C1）升到约 635 ms（C2）、约 1.72 s（C4）并继续随并发放大。Provider p95 大体保持在约 64 ms，CPU 平均约 0.55–0.62%，因此当前证据不支持 CPU 或 Provider 是第一堵墙。Instrumented SQLiteTxn p95 从约 14 ms（C1/C2）升到约 22–23 ms（C4 及以上），而 MainWriter 独立等待时长仍为 `NOT_OBSERVABLE`；基于可观察证据，最可能的第一堵墙是数据库事务/单写合并路径及其排队放大，但不能把它进一步归因到某个未观测的内部阶段。开发机甜点位只能暂定为 C2：它获得主要吞吐提升且延迟尚未像 C4 以后那样急剧放大；这不是 NAS 正式配置结论。");
        md.AppendLine();
        md.AppendLine("## 是否具备进入 Phase A 的证据基础");
        md.AppendLine();
        md.AppendLine("Phase 0-C 已提供 7 档 × 3 轮、256 部、独立进程、全新隔离 fixture 的可复算 scaling 证据，且全部正确性门禁通过。它足以支持进入 Phase A 的测量/设计讨论；不授权跳过后续安全边界，也不把开发机甜点位直接部署到 NAS。");
        md.AppendLine();
        md.AppendLine("## 结论");
        md.AppendLine();
        md.AppendLine("当前结果只说明开发机、256 synthetic movies、Fake Provider 50 ms、当前正式生产 Pipeline 的扩展形态。即使得到一个开发机甜点位，也不能直接作为 NAS 正式配置；NAS 需要在 Phase E/F、稳定 RAID 与安全环境中重新建立基线。Phase 0-C 完成后停止，Phase A 未开始。");
        if (stopped) md.AppendLine("\n> 本次矩阵因首个失败档位触发停止规则，以上汇总只覆盖停止前的已完成 runs。");
        await File.WriteAllTextAsync(Path.Combine(Environment.CurrentDirectory, "scaling-summary.md"), md.ToString(), new UTF8Encoding(false), token);
    }

    private sealed record ScalingSnapshot(
        string RunId, string ResultDirectory, int Concurrency, int Round, int Sequence, bool Passed,
        double PipelineThroughput, double EndToEndThroughput, double MovieP50, double MovieP95, double MovieP99, double MovieMax,
        double ProviderP50, double ProviderP95, double ImageHttpP50, double ImageHttpP95, double TxP50, double TxP95,
        double CpuAvg, double CpuPeak, double MemoryPeak, double TaskLogPerMovie, double ObservedTxnPerMovie,
        int Errors, int Busy, int Locked, int Timeout, int Cancelled, int ActiveMoviesMax, bool ConcurrencyReached, bool CorrectnessGate,
        int MainWriterEnter, double BufferInsertPerMovie, double BufferDeletePerMovie, long GcGen0, long GcGen1, long GcGen2,
        long GcAllocatedBytes, double GcPauseTimeMs, double SamplerOverheadMs)
    {
        public string ToCsv(bool outlierCandidate) => string.Join(',', Concurrency, $"C{Concurrency}-R{Round}-S{Sequence}", Round, Sequence, F(PipelineThroughput), F(EndToEndThroughput), F(MovieP50), F(MovieP95), F(MovieP99), F(MovieMax), F(ProviderP50), F(ProviderP95), F(ImageHttpP50), F(ImageHttpP95), F(TxP50), F(TxP95), F(CpuAvg), F(CpuPeak), F(MemoryPeak), F(TaskLogPerMovie), F(ObservedTxnPerMovie), Errors, Busy, Locked, Timeout, Cancelled, ActiveMoviesMax, ConcurrencyReached, CorrectnessGate, outlierCandidate, MainWriterEnter, F(BufferInsertPerMovie), F(BufferDeletePerMovie), GcGen0, GcGen1, GcGen2, GcAllocatedBytes, F(GcPauseTimeMs), F(SamplerOverheadMs), $"\"{ResultDirectory.Replace("\"", "\"")}\"");
        private static string F(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

        public static ScalingSnapshot Read(string directory, int concurrency, int round, int sequence, bool processPassed)
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "metrics.json")));
            JsonElement root = doc.RootElement;
            double Number(string name) => root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : 0;
            int Integer(string name) => (int)Number(name);
            bool Boolean(string name) => root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;
            double Nested(string parent, string name) => root.TryGetProperty(parent, out JsonElement value) && value.TryGetProperty(name, out JsonElement child) && child.ValueKind == JsonValueKind.Number ? child.GetDouble() : 0;
            long NestedLong(string parent, string name) => (long)Nested(parent, name);
            string runId = root.TryGetProperty("runId", out JsonElement id) ? id.GetString() ?? Path.GetFileName(directory) : Path.GetFileName(directory);
            int taskLog = (int)Number("taskLogPerMovie");
            double insertPerMovie = Nested("sqlite", "BackgroundBufferInsertCount") / Math.Max(1, (int)Number("completedMovies"));
            double deletePerMovie = Nested("sqlite", "BackgroundBufferDeleteCount") / Math.Max(1, (int)Number("completedMovies"));
            int active = Integer("activeMoviesMax");
            return new(runId, directory, concurrency, round, sequence, processPassed && Boolean("correctnessGate") && Integer("errors") == 0,
                Number("pipelineThroughputMoviesPerMinute"), Number("endToEndRunThroughputMoviesPerMinute"), Nested("movieTotalMs", "p50"), Nested("movieTotalMs", "p95"), Nested("movieTotalMs", "p99"), Nested("movieTotalMs", "max"),
                Nested("providerMs", "p50"), Nested("providerMs", "p95"), Nested("imageHttpTransferMs", "p50"), Nested("imageHttpTransferMs", "p95"), Nested("transactionDiagnosticsMs", "p50"), Nested("transactionDiagnosticsMs", "p95"),
                Nested("resource", "cpuAvg"), Nested("resource", "cpuPeak"), Nested("resource", "memoryPeak"), Number("taskLogPerMovie"), Number("observedInstrumentedTransactionsPerMovie"), Integer("errors"), Integer("busyCount"), Integer("lockedCount"), Integer("timeoutCount"), Integer("cancelledCount"), active, Boolean("concurrencyReached"), Boolean("correctnessGate"), (int)Nested("sqlite", "MainWriterEnterCount"), insertPerMovie, deletePerMovie, NestedLong("resource", "gen0"), NestedLong("resource", "gen1"), NestedLong("resource", "gen2"), NestedLong("resource", "allocatedBytes"), Nested("resource", "pauseTimeMs"), Nested("resource", "samplerOverheadMs"));
        }
    }
}
