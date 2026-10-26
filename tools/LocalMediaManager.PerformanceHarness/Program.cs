using LocalMediaManager.PerformanceHarness;

HarnessOptions options = HarnessOptions.Smoke();
if (args.Any(static arg => arg.Equals("--help", StringComparison.OrdinalIgnoreCase)))
{
    Console.WriteLine("dotnet run --project tools/LocalMediaManager.PerformanceHarness -- --smoke");
    Console.WriteLine("dotnet run --project tools/LocalMediaManager.PerformanceHarness -- --phase0b");
    Console.WriteLine("dotnet run --project tools/LocalMediaManager.PerformanceHarness -- --phase0c");
    Console.WriteLine("dotnet run --project tools/LocalMediaManager.PerformanceHarness -- --phasea0");
    Console.WriteLine("dotnet run --project tools/LocalMediaManager.PerformanceHarness -- --phasea1");
    Console.WriteLine("dotnet run --project tools/LocalMediaManager.PerformanceHarness -- --phasea2");
    Console.WriteLine("dotnet run --project tools/LocalMediaManager.PerformanceHarness -- --phaseb0");
    Console.WriteLine("dotnet run --project tools/LocalMediaManager.PerformanceHarness -- --phaseb1");
    Console.WriteLine("dotnet run --project tools/LocalMediaManager.PerformanceHarness -- --phasec-fast");
    Console.WriteLine("dotnet run --project tools/LocalMediaManager.PerformanceHarness -- --phasef-fast");
    Console.WriteLine("Optional: --test-root <path> --temp-root <path> --keep-fixture");
    return;
}

string? testRoot = ReadOption("--test-root");
string? tempRoot = ReadOption("--temp-root");
if (testRoot is not null || tempRoot is not null)
{
    HarnessPaths defaults = HarnessPaths.CreateDefault();
    options = options with { Paths = new HarnessPaths(testRoot ?? defaults.TestRoot, tempRoot ?? defaults.TempRoot).Normalize() };
}
if (args.Any(static arg => arg.Equals("--keep-fixture", StringComparison.OrdinalIgnoreCase))) options = options with { KeepFixture = true };

try
{
    if (args.Any(static arg => arg.Equals("--phaseb0-run", StringComparison.OrdinalIgnoreCase)))
    {
        string arm = ReadOption("--arm") ?? "A_BASELINE";
        int concurrency = ReadIntOption("--concurrency", 2);
        int sequence = ReadIntOption("--sequence", 1);
        int movies = ReadIntOption("--movies", 256);
        options = options with { Movies = movies, Concurrency = concurrency, ProviderDelayMs = 50, ProviderProfile = "PROVIDER_PHASEB0_50MS", ResourceSampleIntervalMs = 250, DiagnosticsEnabled = true, WriterArm = arm };
        PipelineRunResult run = await new ProductionPipelineRunner().RunPhaseB0SingleAsync(options, sequence);
        Console.WriteLine($"PHASEB0_RESULT_NAME={Path.GetFileName(run.ResultDirectory)}");
        Console.WriteLine($"PHASEB0_{arm}_C{concurrency}: {(run.Passed ? "PASS" : "FAIL")} completed={run.Completed}/{movies} pipelineThroughput={run.PipelineThroughputMoviesPerMinute:F2} results={run.ResultDirectory}");
        Environment.ExitCode = run.Passed ? 0 : 1;
    }
    else if (args.Any(static arg => arg.Equals("--phaseb1-run", StringComparison.OrdinalIgnoreCase)))
    {
        string mode = ReadOption("--mode") ?? "tuning";
        string profile = ReadOption("--profile") ?? "M";
        int concurrency = ReadIntOption("--concurrency", 2);
        int sequence = ReadIntOption("--sequence", 1);
        options = options with { Movies = 256, Concurrency = concurrency, ProviderDelayMs = 50, ProviderProfile = "PROVIDER_PHASEB1_50MS", ResourceSampleIntervalMs = 250, DiagnosticsEnabled = true, WriterArm = "B1_PRODUCTION_BATCH", WriterProfile = profile };
        PipelineRunResult run = await new ProductionPipelineRunner().RunPhaseB1SingleAsync(options, sequence);
        Console.WriteLine($"PHASEB1_RESULT_NAME={Path.GetFileName(run.ResultDirectory)}");
        Console.WriteLine($"PHASEB1_{mode}_{profile}_C{concurrency}: {(run.Passed ? "PASS" : "FAIL")} completed={run.Completed}/256 pipelineThroughput={run.PipelineThroughputMoviesPerMinute:F2} results={run.ResultDirectory}");
        Environment.ExitCode = run.Passed ? 0 : 1;
    }
    else if (args.Any(static arg => arg.Equals("--phase0c-run", StringComparison.OrdinalIgnoreCase)))
    {
        int concurrency = ReadIntOption("--concurrency", 1);
        int sequence = ReadIntOption("--sequence", 1);
        options = options with { Movies = 256, Concurrency = concurrency, ProviderDelayMs = 50, ProviderProfile = "PROVIDER_SCALING_50MS", ResourceSampleIntervalMs = 250 };
        PipelineRunResult run = await new ProductionPipelineRunner().RunScalingSingleAsync(options, sequence);
        Console.WriteLine($"PHASE0C_RESULT_NAME={Path.GetFileName(run.ResultDirectory)}");
        Console.WriteLine($"PHASE0C_C{concurrency} sequence={sequence}: {(run.Passed ? "PASS" : "FAIL")} completed={run.Completed}/256 pipelineThroughput={run.PipelineThroughputMoviesPerMinute:F2} endToEndThroughput={run.EndToEndThroughputMoviesPerMinute:F2}");
        Environment.ExitCode = run.Passed ? 0 : 1;
    }
    else if (args.Any(static arg => arg.Equals("--phase0c", StringComparison.OrdinalIgnoreCase)))
    {
        options = options with { Movies = 256, Concurrency = 1, ProviderDelayMs = 50, ProviderProfile = "PROVIDER_SCALING_50MS", ResourceSampleIntervalMs = 250 };
        Environment.ExitCode = await new ScalingMatrixRunner().RunAsync(options);
    }
    else if (args.Any(static arg => arg.Equals("--phase0b", StringComparison.OrdinalIgnoreCase)))
    {
        options = options with { Movies = 10, Concurrency = 1, ProviderDelayMs = 50, ProviderProfile = "PROVIDER_BASELINE_50MS" };
        IReadOnlyList<PipelineRunResult> runs = await new ProductionPipelineRunner().RunThreeAsync(options);
        foreach (PipelineRunResult run in runs)
            Console.WriteLine($"PIPELINE_BASELINE_C1 {run.RunId}: {(run.Passed ? "PASS" : "FAIL")} completed={run.Completed}/10 pipelineThroughput={run.PipelineThroughputMoviesPerMinute:F2} endToEndThroughput={run.EndToEndThroughputMoviesPerMinute:F2} results={run.ResultDirectory}");
        Environment.ExitCode = runs.All(run => run.Passed) ? 0 : 1;
    }
    else if (args.Any(static arg => arg.Equals("--phasea0", StringComparison.OrdinalIgnoreCase)))
    {
        options = options with { Movies = 256, Concurrency = 1, ProviderDelayMs = 50, ProviderProfile = "PROVIDER_SCALING_50MS", ResourceSampleIntervalMs = 250 };
        IReadOnlyList<PipelineRunResult> runs = await new ProductionPipelineRunner().RunPhaseA0Async(options);
        foreach (PipelineRunResult run in runs.Where(r => r.Metrics.TryGetValue("diagnosticsEnabled", out _)))
            Console.WriteLine($"PHASEA0 {run.RunId}: {(run.Passed ? "PASS" : "FAIL")} completed={run.Completed}/256 diagnostics={run.Metrics["diagnosticsEnabled"]} results={run.ResultDirectory}");
        Environment.ExitCode = runs.All(run => run.Passed) ? 0 : 1;
    }
    else if (args.Any(static arg => arg.Equals("--phasea1", StringComparison.OrdinalIgnoreCase)))
    {
        options = options with { Movies = 256, Concurrency = 1, ProviderDelayMs = 50, ProviderProfile = "PROVIDER_SCALING_50MS", ResourceSampleIntervalMs = 250 };
        IReadOnlyList<PipelineRunResult> runs = await new ProductionPipelineRunner().RunPhaseA1Async(options);
        foreach (PipelineRunResult run in runs)
            Console.WriteLine($"PHASEA1 {run.RunId}: {(run.Passed ? "PASS" : "FAIL")} completed={run.Completed}/256 diagnostics={run.Metrics["diagnosticsEnabled"]} results={run.ResultDirectory}");
        Environment.ExitCode = runs.All(run => run.Passed) ? 0 : 1;
    }
    else if (args.Any(static arg => arg.Equals("--phasea2", StringComparison.OrdinalIgnoreCase)))
    {
        options = options with { Movies = 256, Concurrency = 2, ProviderDelayMs = 50, ProviderProfile = "PROVIDER_SCALING_50MS", ResourceSampleIntervalMs = 250, DiagnosticsEnabled = true };
        IReadOnlyList<PipelineRunResult> runs = await new ProductionPipelineRunner().RunPhaseA2Async(options);
        foreach (PipelineRunResult run in runs)
            Console.WriteLine($"PHASEA2 {run.RunId}: {(run.Passed ? "PASS" : "FAIL")} completed={run.Completed}/256 diagnostics={run.Metrics["diagnosticsEnabled"]} results={run.ResultDirectory}");
        Environment.ExitCode = runs.All(run => run.Passed) ? 0 : 1;
    }
    else if (args.Any(static arg => arg.Equals("--phaseb0", StringComparison.OrdinalIgnoreCase)))
    {
        options = options with { Movies = 256, Concurrency = 2, ProviderDelayMs = 50, ProviderProfile = "PROVIDER_PHASEB0_50MS", ResourceSampleIntervalMs = 250, DiagnosticsEnabled = true };
        await new ProductionPipelineRunner().RunPhaseB0Async(options);
        Console.WriteLine("PHASEB0 matrix complete: phase-b0-matrix.csv, phase-b0-summary.md, LMM Phase B-0 SQLite Writer 协调方案实验报告.md");
        Environment.ExitCode = 0;
    }
    else if (args.Any(static arg => arg.Equals("--phaseb1", StringComparison.OrdinalIgnoreCase)))
    {
        options = options with { Movies = 256, Concurrency = 2, ProviderDelayMs = 50, ProviderProfile = "PROVIDER_PHASEB1_50MS", ResourceSampleIntervalMs = 250, DiagnosticsEnabled = true };
        Environment.ExitCode = await new PhaseB1MatrixRunner().RunAsync(options, CancellationToken.None);
        Console.WriteLine("PHASEB1 complete: phase-b1-tuning.csv, phase-b1-scaling.csv, LMM Phase B-1 TaskLog Batch Writer 实施报告.md");
    }
    else if (args.Any(static arg => arg.Equals("--phasef-fast", StringComparison.OrdinalIgnoreCase)))
    {
        Environment.ExitCode = await new PhaseFFastRunner().RunAsync(CancellationToken.None);
        Console.WriteLine("PHASEFFAST complete: scheduler scenarios");
    }
    else if (args.Any(static arg => arg.Equals("--phasec-fast", StringComparison.OrdinalIgnoreCase)))
    {
        options = options with { Movies = 100, Concurrency = 4, ProviderProfile = "IMAGE_COVER_CROP_SYNTHETIC", ProviderDelayMs = 0, DiagnosticsEnabled = true };
        Environment.ExitCode = await new PhaseCFastRunner().RunAsync(options, CancellationToken.None);
        Console.WriteLine("PHASECFAST complete: phase-c-fast-matrix.csv, metrics.json, summary.md");
    }
    else
    {
        SmokeResult result = await new BenchmarkRunner().RunSmokeAsync(options);
        Console.WriteLine($"HARNESS_SMOKE={(result.Passed ? "PASS" : "FAIL")}");
        Console.WriteLine($"runId={result.RunId}");
        Console.WriteLine($"results={result.ResultDirectory}");
        Environment.ExitCode = result.Passed ? 0 : 1;
    }
}
catch (Exception error)
{
    Console.Error.WriteLine($"HARNESS_SMOKE=FAIL ({error.GetType().Name})");
    Console.Error.WriteLine(error.Message);
    Environment.ExitCode = 1;
}

string? ReadOption(string name)
{
    int index = Array.FindIndex(args, arg => arg.Equals(name, StringComparison.OrdinalIgnoreCase));
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}

int ReadIntOption(string name, int fallback)
{
    string? value = ReadOption(name);
    return int.TryParse(value, out int parsed) ? parsed : fallback;
}
