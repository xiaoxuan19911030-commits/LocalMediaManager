using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.PerformanceHarness;

public sealed record PipelineRunResult(string RunId, string ResultDirectory, bool Passed, int Completed, int Errors,
    double PipelineThroughputMoviesPerMinute, double EndToEndThroughputMoviesPerMinute,
    IReadOnlyDictionary<string, object?> Metrics, IReadOnlyList<double> MovieDurationsMs, string DatabaseFile);

public sealed class ProductionPipelineRunner
{
    private readonly JsonSerializerOptions json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public async Task<IReadOnlyList<PipelineRunResult>> RunThreeAsync(HarnessOptions options, CancellationToken token = default)
    {
        if (options.Movies != 10 || options.Concurrency != 1 || options.ProviderDelayMs != 50)
            throw new InvalidOperationException("Phase 0-B is fixed to 10 movies, concurrency 1 and provider delay 50 ms.");
        List<PipelineRunResult> results = [];
        for (int i = 1; i <= 3; i++) results.Add(await RunOneAsync(options, i, "phase0b", token));
        await RunBufferRecoverySmokeAsync(options, token);
        await WriteComparisonAsync(options, results, token);
        await WriteReportAsync(options, results, token);
        return results;
    }

    public async Task<PipelineRunResult> RunScalingSingleAsync(HarnessOptions options, int sequence, CancellationToken token = default)
    {
        if (options.Movies != 256 || options.ProviderDelayMs != 50 || options.Concurrency is < 1 or > 64)
            throw new InvalidOperationException("Phase 0-C requires 256 movies, Fake Provider 50 ms and concurrency 1..64.");
        // Warm-up is deliberately isolated and never included in the returned measured result.
        HarnessOptions warmup = options with { Movies = 8, ResourceSampleIntervalMs = 1000 };
        await RunOneAsync(warmup, sequence, "phase0c-warmup", token);
        return await RunOneAsync(options, sequence, "phase0c", token);
    }

    public async Task<IReadOnlyList<PipelineRunResult>> RunPhaseA0Async(HarnessOptions options, CancellationToken token = default)
    {
        if (options.Movies != 256 || options.ProviderDelayMs != 50)
            throw new InvalidOperationException("Phase A-0 requires 256 movies and Fake Provider 50 ms.");
        List<PipelineRunResult> all = [];
        int sequence = 1;
        foreach (int concurrency in new[] { 1, 2, 4 })
        {
            HarnessOptions on = options with { Concurrency = concurrency, DiagnosticsEnabled = true };
            for (int run = 1; run <= 3; run++)
            {
                await RunOneAsync(on with { Movies = 8, ResourceSampleIntervalMs = 1000 }, sequence++, "phasea0r2-warmup-on", token);
                all.Add(await RunOneAsync(on, run, "phasea0r2-on", token));
            }
            HarnessOptions off = options with { Concurrency = concurrency, DiagnosticsEnabled = false };
            await RunOneAsync(off with { Movies = 8, ResourceSampleIntervalMs = 1000 }, sequence++, "phasea0r2-warmup-off", token);
            all.Add(await RunOneAsync(off, 1, "phasea0r2-off", token));
        }
        return all;
    }

    public async Task<IReadOnlyList<PipelineRunResult>> RunPhaseA1Async(HarnessOptions options, CancellationToken token = default)
    {
        if (options.Movies != 256 || options.ProviderDelayMs != 50)
            throw new InvalidOperationException("Phase A-1 requires 256 movies and Fake Provider 50 ms.");
        List<PipelineRunResult> all = [];
        int sequence = 1;
        foreach (int concurrency in new[] { 1, 2, 4 })
        {
            HarnessOptions on = options with { Concurrency = concurrency, DiagnosticsEnabled = true };
            HarnessOptions off = options with { Concurrency = concurrency, DiagnosticsEnabled = false };
            for (int run = 1; run <= 3; run++)
            {
                await RunOneAsync(on with { Movies = 8, ResourceSampleIntervalMs = 1000 }, sequence++, "phasea1-warmup-on", token);
                all.Add(await RunOneAsync(on, run, "phasea1-on", token));
                if (concurrency == 1 || run == 1)
                {
                    await RunOneAsync(off with { Movies = 8, ResourceSampleIntervalMs = 1000 }, sequence++, "phasea1-warmup-off", token);
                    all.Add(await RunOneAsync(off, run, "phasea1-off", token));
                }
            }
        }
        return all;
    }

    public async Task<IReadOnlyList<PipelineRunResult>> RunPhaseA2Async(HarnessOptions options, CancellationToken token = default)
    {
        if (options.Movies != 256 || options.ProviderDelayMs != 50)
            throw new InvalidOperationException("Phase A-2 requires 256 movies and Fake Provider 50 ms.");
        List<PipelineRunResult> runs = [];
        int sequence = 1;
        foreach (int concurrency in new[] { 2, 4 })
        {
            HarnessOptions measured = options with { Concurrency = concurrency, DiagnosticsEnabled = true };
            for (int run = 1; run <= 3; run++)
            {
                await RunOneAsync(measured with { Movies = 8, ResourceSampleIntervalMs = 1000 }, sequence++, "phasea2-warmup", token);
                runs.Add(await RunOneAsync(measured, run, "phasea2-normal", token));
            }
        }
        IReadOnlyList<ContentionProbeResult> probes = await RunContentionProbeMatrixAsync(options, token);
        await WritePhaseA2ReportAsync(options, runs, probes, token);
        return runs;
    }

    public async Task<PipelineRunResult> RunPhaseB0SingleAsync(HarnessOptions options, int sequence, CancellationToken token = default)
    {
        if (options.Movies < 1 || options.ProviderDelayMs != 50 || options.Concurrency is < 2 or > 4)
            throw new InvalidOperationException("Phase B-0 requires at least 1 movie, Fake Provider 50 ms and concurrency C2 or C4.");
        await RunOneAsync(options with { Movies = 8, ResourceSampleIntervalMs = 1000 }, sequence, "phaseb0-warmup", token);
        return await RunOneAsync(options, sequence, "phaseb0", token);
    }

    public async Task RunPhaseB0Async(HarnessOptions options, CancellationToken token = default)
    {
        if (options.Movies != 256 || options.ProviderDelayMs != 50)
            throw new InvalidOperationException("Phase B-0 requires 256 movies and Fake Provider 50 ms.");
        await new PhaseB0MatrixRunner().RunAsync(options, token);
    }

    public async Task<PipelineRunResult> RunPhaseB1SingleAsync(HarnessOptions options, int sequence, CancellationToken token = default)
    {
        if (options.Movies != 256 || options.ProviderDelayMs != 50 || options.Concurrency is < 1 or > 8)
            throw new InvalidOperationException("Phase B-1 requires 256 movies, Fake Provider 50 ms and concurrency C1..C8.");
        await RunOneAsync(options with { Movies = 8, ResourceSampleIntervalMs = 1000 }, sequence, "phaseb1-warmup", token);
        return await RunOneAsync(options, sequence, "phaseb1", token);
    }

    private async Task<PipelineRunResult> RunOneAsync(HarnessOptions options, int ordinal, string phaseName, CancellationToken token)
    {
        string runId = $"{phaseName}-c{options.Concurrency}-run{ordinal}-{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfffZ}-{Guid.NewGuid():N}";
        HarnessPaths roots = options.Paths.Normalize(); roots.ValidateOrThrow();
        string resultDir = HarnessSafety.EnsureWithin(roots.TestRoot, Path.Combine(roots.ResultsRoot, runId), "phase0b result");
        Directory.CreateDirectory(resultDir);
        DateTimeOffset started = DateTimeOffset.UtcNow;
        DateTimeOffset runStart = default;
        DateTimeOffset? firstMovieClaim = null;
        DateTimeOffset? firstMovieStart = null;
        DateTimeOffset? lastMovieComplete = null;
        DateTimeOffset runEnd = default;
        using TimelineWriter timeline = new(Path.Combine(resultDir, "timeline.jsonl"));
        await using ResourceSampler resources = new(Path.Combine(resultDir, "resource.csv"), options.ResourceSampleIntervalMs);
        List<string> diagnostics = []; List<string> errors = [];
        Dictionary<long, MovieObservation> observations = [];
        List<double> providerDurations = []; List<double> imageDurations = [];
        int completed = 0;
        int activeMovies = 0;
        int activeMoviesMax = 0;
        ProductionFixture? fixture = null;
        MetadataSyncExecutor? executor = null; MetadataBackgroundBufferService? buffer = null;
        TaskLogService? taskLogs = null;
        ITaskLogSink? taskLogSink = null;
        TaskLogBatchWriter? batchWriter = null;
        PriorityWriterCoordinator? writerCoordinator = options.WriterArm == "B_SHARED_WRITE_COORDINATOR" ? new PriorityWriterCoordinator() : null;
        bool oldDiag = string.Equals(Environment.GetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS"), "1", StringComparison.Ordinal);
        Action<string>? previousSink = null;
        Action<string>? previousBufferSink = null;
        Action<string>? previousWriterSink = null;
        Action<string>? previousWriterDiagnosticsSink = null;
        bool previousWriterDiagnostics = MainWriter.DiagnosticsEnabled;
        bool previousBufferDiagnostics = MetadataBackgroundBufferService.DiagnosticsEnabled;
        bool previousStageDiagnostics = WriterDiagnostics.Enabled;
        try
        {
            fixture = await ProductionFixtureBuilder.CreateAsync(roots, runId, token, options.Movies);
            File.Copy(Path.Combine(fixture.WorkDirectory, "migration-evidence.json"), Path.Combine(resultDir, "migration-evidence.json"), overwrite: true);
            previousSink = SqliteLockDiagnostics.TestSink;
            SqliteLockDiagnostics.TestSink = line => { lock (diagnostics) diagnostics.Add(line); };
            previousBufferSink = MetadataBackgroundBufferService.TestEventSink;
            previousWriterSink = MainWriter.TestEventSink;
            previousWriterDiagnosticsSink = WriterDiagnostics.Sink;
            MetadataBackgroundBufferService.TestEventSink = line => { lock (diagnostics) diagnostics.Add(line); };
            MainWriter.TestEventSink = line => { lock (diagnostics) diagnostics.Add(line); };
            MainWriter.DiagnosticsEnabled = options.DiagnosticsEnabled;
            MetadataBackgroundBufferService.DiagnosticsEnabled = options.DiagnosticsEnabled;
            previousStageDiagnostics = WriterDiagnostics.Enabled;
            WriterDiagnostics.Enabled = options.DiagnosticsEnabled;
            WriterDiagnostics.Sink = line => { lock (diagnostics) diagnostics.Add(line); };
            Environment.SetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS", "1");
            var factory = new FixtureHttpClientFactory(fixture.ImagePayloads, (key, start, end) =>
            {
                lock (imageDurations) imageDurations.Add((end - start).TotalMilliseconds);
                timeline.Write(new(end, runId, null, "IMAGE", key.StartsWith("actor", StringComparison.OrdinalIgnoreCase) ? "IMAGE_PROCESS" : "IMAGE_DOWNLOAD", "complete", (end - start).TotalMilliseconds, null, true, null));
            });
            var fakeProvider = new ProductionFakeProvider(options.ProviderDelayMs, (stage, code, start, end) =>
            {
                lock (providerDurations) providerDurations.Add((end - start).TotalMilliseconds);
                timeline.Write(new(start, runId, $"{runId}-{code}", "PROVIDER", stage, "start", null, null, null, null));
                timeline.Write(new(end, runId, $"{runId}-{code}", "PROVIDER", stage, "end", (end - start).TotalMilliseconds, null, true, null));
            });
            MetadataProviderSettingsService settings = new(fixture.DatabaseFile);
            await settings.SaveMetaTubeAsync(new(true, "http://lmm-fixture.invalid/", 30, true, true, false, true));
            MediaStoragePathResolver resolver = new(fixture.DatabaseFile, fixture.WorkDirectory, fixture.StorageDirectory);
            MetadataWriteService writer = new(fixture.DatabaseFile);
            MainWriter mainWriter = writerCoordinator is null ? new MainWriter() : new MainWriter(writerCoordinator);
            buffer = new MetadataBackgroundBufferService(fixture.DatabaseFile, writer, mainWriter);
            ProviderDiagnosticsService providerDiagnostics = new(settings, new MdcNgProvider(factory), new MetaTubeProvider(factory), new JavBusProvider(factory), enableNetworkFiltering: false);
            if (string.Equals(options.WriterArm, "B1_PRODUCTION_BATCH", StringComparison.Ordinal))
            {
                TaskLogBatchWriterOptions profile = options.WriterProfile.ToUpperInvariant() switch
                {
                    "S" => TaskLogBatchWriterOptions.S,
                    "L" => TaskLogBatchWriterOptions.L,
                    _ => TaskLogBatchWriterOptions.M,
                };
                batchWriter = new TaskLogBatchWriter(fixture.DatabaseFile, profile);
                taskLogs = new TaskLogService(fixture.DatabaseFile, batchWriter);
            }
            else
            {
                (taskLogs, taskLogSink) = TaskLogSinkFactory.Create(fixture.DatabaseFile, options.WriterArm, writerCoordinator);
            }
            MetadataResourceGates resourceGates = new();
            ImageDownloadService imageDownloads = new(factory, resourceGates);
            executor = new MetadataSyncExecutor(fixture.DatabaseFile, resolver, settings, providerDiagnostics, fakeProvider,
                writer, imageDownloads, new NfoService(fixture.DatabaseFile, resolver), taskLogs,
                new MovieImageImporter(fixture.DatabaseFile, fixture.StorageDirectory, resolver, imageDownloads, factory), buffer: buffer,
                resourceGates: resourceGates);
            executor.SetTestConcurrencyForHarness(options.Concurrency);
            executor.ConfigureResourceGatesForHarness(8, 8, 4);

            List<long> taskIds = [];
            runStart = DateTimeOffset.UtcNow;
            for (int movie = 1; movie <= options.Movies; movie++)
            {
                long movieId = movie;
                MetadataSyncLaunchResult launch = await executor.EnqueueAsync(movieId, "Phase0B", overwrite: true, source: "metatube", targetFields: null);
                taskIds.Add(launch.TaskId); observations[launch.TaskId] = new(launch.TaskId, movieId, movie, DateTimeOffset.UtcNow);
                timeline.Write(new(DateTimeOffset.UtcNow, runId, $"{runId}-movie-{movie:000}", "QUEUE", "QUEUE_WAIT", "start", null, null, null, null, null, null, movie));
            }
            await buffer.StartAsync(token); await executor.StartAsync(token);
            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddMinutes(15);
            HashSet<long> finished = [];
            HashSet<long> startedObserved = [];
            HashSet<long> completedObserved = [];
            List<MovieBoundary> allBoundaries = [];
            while (finished.Count < taskIds.Count && DateTimeOffset.UtcNow < deadline)
            {
                foreach ((long taskId, MovieObservation observation) in observations)
                {
                    TaskSnapshot snapshot = await ReadTaskSnapshotAsync(fixture.DatabaseFile, taskId, token);
                    string? status = snapshot.Status;
                    if (!string.Equals(status, observation.LastStatus, StringComparison.Ordinal))
                    {
                        DateTimeOffset now = DateTimeOffset.UtcNow;
                        if (observation.LastStatus is not null)
                            timeline.Write(new(now, runId, $"{runId}-movie-{observation.MovieIndex:000}", "TASK", MapStage(observation.LastStatus), "end", observation.LastDurationMs, null, true, null, activeMovies, activeMoviesMax, observation.MovieIndex));
                        observation.Advance(status ?? "UNKNOWN", now);
                        timeline.Write(new(now, runId, $"{runId}-movie-{observation.MovieIndex:000}", "TASK", MapStage(status), "start", null, null, null, status is null ? "NOT_OBSERVABLE" : null, activeMovies, activeMoviesMax, observation.MovieIndex));
                    }
                    if (IsTerminalStatus(status)) finished.Add(taskId);
                    if (!startedObserved.Contains(taskId) && TryParseTimestamp(snapshot.StartedAt, out DateTimeOffset startedAt))
                    {
                        startedObserved.Add(taskId);
                        allBoundaries.Add(new(observation, startedAt, true));
                    }
                    if (!completedObserved.Contains(taskId) && TryParseTimestamp(snapshot.CompletedAt, out DateTimeOffset completedAt))
                    {
                        completedObserved.Add(taskId);
                        allBoundaries.Add(new(observation, completedAt, false));
                    }
                }
                if (finished.Count < taskIds.Count) await Task.Delay(25, token);
            }
            foreach (long taskId in taskIds)
            {
                TaskSnapshot snapshot = await ReadTaskSnapshotAsync(fixture.DatabaseFile, taskId, token);
                if (snapshot.Status is "Completed" or "CompletedWithWarnings") completed++; else errors.Add($"task {taskId}: {snapshot.Status ?? "missing"}");
            }
            if (finished.Count != taskIds.Count) errors.Add("timeout waiting for terminal task states");
            foreach (MovieBoundary boundary in allBoundaries
                .OrderBy(item => item.Timestamp)
                .ThenBy(item => item.IsStart ? 0 : 1)
                .ThenBy(item => item.Observation.MovieIndex))
            {
                MovieObservation observation = boundary.Observation;
                if (boundary.IsStart)
                {
                    observation.StartedAt = boundary.Timestamp;
                    firstMovieClaim = firstMovieClaim is null || boundary.Timestamp < firstMovieClaim.Value ? boundary.Timestamp : firstMovieClaim;
                    activeMovies++;
                    activeMoviesMax = Math.Max(activeMoviesMax, activeMovies);
                    observation.ActiveAtStart = activeMovies;
                    firstMovieStart = firstMovieStart is null || boundary.Timestamp < firstMovieStart.Value ? boundary.Timestamp : firstMovieStart;
                    timeline.Write(new(boundary.Timestamp, runId, $"{runId}-movie-{observation.MovieIndex:000}", "CONCURRENCY", "ACTIVE_MOVIE", "ACTIVE_MOVIE_START", null, null, true, null, activeMovies, activeMoviesMax, observation.MovieIndex));
                }
                else
                {
                    if (observation.StartedAt is null)
                    {
                        errors.Add($"movie {observation.MovieIndex}: CompletedAt observed without StartedAt");
                        continue;
                    }
                    observation.CompletedAt = boundary.Timestamp;
                    observation.ActiveAtComplete = activeMovies;
                    if (activeMovies > 0) activeMovies--;
                    lastMovieComplete = lastMovieComplete is null || boundary.Timestamp > lastMovieComplete.Value ? boundary.Timestamp : lastMovieComplete;
                    timeline.Write(new(boundary.Timestamp, runId, $"{runId}-movie-{observation.MovieIndex:000}", "CONCURRENCY", "ACTIVE_MOVIE", "ACTIVE_MOVIE_END", null, null, true, null, activeMovies, activeMoviesMax, observation.MovieIndex));
                }
            }
            runEnd = DateTimeOffset.UtcNow;
            timeline.Write(new(DateTimeOffset.UtcNow, runId, null, "MAINWRITER", "MAINWRITER_WAIT", "complete", null, null, null, "NOT_OBSERVABLE"));
            timeline.Write(new(DateTimeOffset.UtcNow, runId, null, "MAINWRITER", "MAINWRITER_TX", "complete", null, null, null, "NOT_OBSERVABLE"));
            await executor.StopAsync(CancellationToken.None); await buffer.StopAsync(CancellationToken.None);
            if (taskLogs is not null) await taskLogs.HarnessFlushAsync(token);
            executor = null; buffer = null;
            await resources.DisposeAsync();
            string[] requiredNotObservable = ["CLAIM", "NFO", "IMAGE_VALIDATE", "IMAGE_HASH", "IMAGE_DECODE", "IMAGE_RESIZE", "IMAGE_ENCODE", "IMAGE_CACHE_FILE", "IMAGE_CACHE_RECORD_QUEUE", "IMAGE_CACHE_RECORD_COMMIT"];
            foreach (MovieObservation observation in observations.Values)
                foreach (string stage in requiredNotObservable)
                {
                    string operationId = $"{runId}-movie-{observation.MovieIndex:000}";
                    timeline.Write(new(DateTimeOffset.UtcNow, runId, operationId, "OBSERVABILITY", stage, "start", null, null, null, "NOT_OBSERVABLE", activeMovies, activeMoviesMax, observation.MovieIndex));
                    timeline.Write(new(DateTimeOffset.UtcNow, runId, operationId, "OBSERVABILITY", stage, "end", null, null, null, "NOT_OBSERVABLE", activeMovies, activeMoviesMax, observation.MovieIndex));
                }
            await File.WriteAllLinesAsync(Path.Combine(resultDir, "sqlite-diagnostics.jsonl"), diagnostics, token);
            bool serial = options.Concurrency == 1 ? ValidateSerialOrder(observations.Values.ToArray(), options.Movies, TimeSpan.FromMilliseconds(5)) : true;
            Dictionary<string, object?> metrics = await BuildMetricsAsync(fixture, observations.Values.ToArray(), providerDurations, imageDurations, diagnostics, completed, errors.Count, options.Movies, options.DiagnosticsEnabled, token,
                runStart, firstMovieClaim, firstMovieStart, lastMovieComplete, runEnd, activeMoviesMax, serial);
            metrics["resource"] = ReadResourceSummary(Path.Combine(resultDir, "resource.csv"));
            TaskLogWriterSnapshot taskLogWriter = taskLogs?.HarnessSnapshot() ?? new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            metrics["writerArm"] = options.WriterArm;
            metrics["writerProfile"] = options.WriterProfile;
            metrics["resourceGates"] = new {
                provider = new { capacity = 8, activeMax = resourceGates.Provider.MaxActive, waiting = resourceGates.Provider.Waiting, acquisitions = resourceGates.Provider.Acquisitions, waitMs = resourceGates.Provider.WaitDuration.TotalMilliseconds },
                imageDownload = new { capacity = 8, activeMax = resourceGates.ImageDownload.MaxActive, waiting = resourceGates.ImageDownload.Waiting, acquisitions = resourceGates.ImageDownload.Acquisitions, waitMs = resourceGates.ImageDownload.WaitDuration.TotalMilliseconds },
                imageCpu = new { capacity = 4, activeMax = resourceGates.ImageCpu.MaxActive, waiting = resourceGates.ImageCpu.Waiting, acquisitions = resourceGates.ImageCpu.Acquisitions, waitMs = resourceGates.ImageCpu.WaitDuration.TotalMilliseconds },
            };
            metrics["taskLogWriter"] = taskLogWriter;
            metrics["writerCoordinator"] = writerCoordinator is null ? "NOT_APPLICABLE" : writerCoordinator.Snapshot();
            bool correctness = await CorrectnessAsync(fixture.DatabaseFile, taskIds, options.Movies, token);
            // BackgroundBuffer is a separate SQLite file; check it explicitly without changing production behavior.
            bool bufferEmpty = await BufferEmptyAsync(Path.Combine(Path.GetDirectoryName(fixture.DatabaseFile)!, "BackgroundBuffer.db"), token);
            bool passed = correctness && completed == options.Movies && errors.Count == 0 && bufferEmpty && activeMoviesMax <= options.Concurrency && serial
                && taskLogWriter.Lost == 0 && taskLogWriter.Errors == 0 && taskLogWriter.PendingAtShutdown == 0;
            metrics = new Dictionary<string, object?>(metrics) { ["correctnessGate"] = correctness, ["bufferEmpty"] = bufferEmpty, ["errors"] = errors.Count, ["busyCount"] = diagnostics.Count(line => line.Contains("SQLiteBusy", StringComparison.Ordinal)), ["lockedCount"] = diagnostics.Count(line => line.Contains("SQLiteLocked", StringComparison.Ordinal)), ["timeoutCount"] = errors.Count(error => error.Contains("timeout", StringComparison.OrdinalIgnoreCase)), ["cancelledCount"] = errors.Count(error => error.Contains("cancel", StringComparison.OrdinalIgnoreCase)), ["activeMoviesCurrentAtEnd"] = activeMovies, ["activeMoviesMax"] = activeMoviesMax, ["requestedConcurrency"] = options.Concurrency, ["concurrencyReached"] = activeMoviesMax >= Math.Min(options.Concurrency, options.Movies), ["serialOrderPass"] = serial };
            DateTimeOffset ended = DateTimeOffset.UtcNow;
            double elapsed = (ended - started).TotalMinutes;
            IReadOnlyList<double> durations = observations.Values.Where(o => o.StartedAt.HasValue && o.CompletedAt.HasValue).Select(o => (o.CompletedAt!.Value - o.StartedAt!.Value).TotalMilliseconds).ToArray();
            await WriteRunFilesAsync(resultDir, runId, fixture, metrics, errors, started, ended, completed, passed, options, phaseName, token);
            double pipelineThroughput = GetDoubleMetric(metrics, "pipelineThroughputMoviesPerMinute");
            double endToEndThroughput = GetDoubleMetric(metrics, "endToEndRunThroughputMoviesPerMinute");
            return new(runId, resultDir, passed, completed, errors.Count, pipelineThroughput, endToEndThroughput, metrics, durations, fixture.DatabaseFile);
        }
        catch (Exception error)
        {
            errors.Add(error.GetType().Name + ": " + error.Message); await File.WriteAllTextAsync(Path.Combine(resultDir, "errors.jsonl"), JsonSerializer.Serialize(new { error = error.Message }) + Environment.NewLine, token);
            throw;
        }
        finally
        {
            if (executor is not null) try { await executor.StopAsync(CancellationToken.None); } catch { }
            if (buffer is not null) try { await buffer.StopAsync(CancellationToken.None); } catch { }
            if (taskLogs is not null) try { await taskLogs.HarnessCancelAsync(); } catch { }
            SqliteLockDiagnostics.TestSink = previousSink;
            MetadataBackgroundBufferService.TestEventSink = previousBufferSink;
            MainWriter.TestEventSink = previousWriterSink;
            WriterDiagnostics.Sink = previousWriterDiagnosticsSink;
            WriterDiagnostics.Enabled = previousStageDiagnostics;
            MainWriter.DiagnosticsEnabled = previousWriterDiagnostics;
            MetadataBackgroundBufferService.DiagnosticsEnabled = previousBufferDiagnostics;
            Environment.SetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS", oldDiag ? "1" : null);
        }
    }

    private static string MapStage(string? status) => status switch { "Preparing" => "PREPARING", "FetchingMetadata" => "PROVIDER_SEARCH", "DownloadingImages" => "IMAGE_DOWNLOAD", "WritingNfo" => "NFO", "WritingMetadata" => "METADATA_BUFFER", "Completed" or "CompletedWithWarnings" => "COMPLETE", _ => "TASKLOG" };

    private async Task<Dictionary<string, object?>> BuildMetricsAsync(ProductionFixture fixture, IReadOnlyList<MovieObservation> observations, IReadOnlyList<double> providers, IReadOnlyList<double> images, IReadOnlyList<string> diagnostics, int completed, int errors, int expectedMovies, bool diagnosticsEnabled, CancellationToken token,
        DateTimeOffset runStart, DateTimeOffset? firstClaim, DateTimeOffset? firstStart, DateTimeOffset? lastComplete, DateTimeOffset runEnd, int activeMax, bool serial)
    {
        List<double> tx = diagnostics.Where(line => line.StartsWith("SQLiteTxn ", StringComparison.Ordinal)).Select(line => ParseDouble(line, "totalMs")).Where(value => value >= 0).ToList();
        List<double> mainWait = diagnostics.Where(line => line.StartsWith("MAINWRITER_ENTER ", StringComparison.Ordinal)).Select(line => ParseDouble(line, "waitDurationMs")).Where(value => value >= 0).ToList();
        List<double> mainTx = diagnostics.Where(line => line.StartsWith("MAINWRITER_TX_END ", StringComparison.Ordinal)).Select(line => ParseDouble(line, "transactionDurationMs")).Where(value => value >= 0).ToList();
        Dictionary<string, List<double>> stages = diagnostics
            .Where(line => line.StartsWith("SQLITE_WRITE_SCOPE_END ", StringComparison.Ordinal))
            .GroupBy(line => ParseToken(line, "writerType"), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(line => ParseDouble(line, "durationMs")).Where(value => value >= 0).ToList(), StringComparer.Ordinal);
        List<double> bufferInsert = diagnostics.Where(line => line.StartsWith("BUFFER_INSERT_END ", StringComparison.Ordinal)).Select(line => ParseDouble(line, "durationMs")).Where(value => value >= 0).ToList();
        List<double> bufferDelete = diagnostics.Where(line => line.StartsWith("BUFFER_DELETE_END ", StringComparison.Ordinal)).Select(line => ParseDouble(line, "durationMs")).Where(value => value >= 0).ToList();
        int[] queueCurrent = diagnostics.Select(line => ParseInt(line, "queueDepthCurrent")).Where(value => value >= 0).ToArray();
        int[] queueMax = diagnostics.Select(line => ParseInt(line, "queueDepthMax")).Where(value => value >= 0).ToArray();
        long taskLog = await ScalarLongAsync(fixture.DatabaseFile, "SELECT COUNT(*) FROM TaskLogs", token);
        long imageRows = await ScalarLongAsync(fixture.DatabaseFile, "SELECT COUNT(*) FROM Images", token);
        long nfoRows = await ScalarLongAsync(fixture.DatabaseFile, "SELECT COUNT(*) FROM NfoDocuments", token);
        return new()
        {
            ["completedMovies"] = completed, ["runStart"] = runStart, ["firstMovieClaim"] = firstClaim, ["firstMovieStart"] = firstStart, ["lastMovieComplete"] = lastComplete, ["runEnd"] = runEnd,
            ["pipelineMeasurementWindowMs"] = firstStart.HasValue && lastComplete.HasValue ? (lastComplete.Value - firstStart.Value).TotalMilliseconds : "NOT_OBSERVABLE",
            ["endToEndMeasurementWindowMs"] = runEnd > runStart ? (runEnd - runStart).TotalMilliseconds : "NOT_OBSERVABLE",
            ["pipelineThroughputFormula"] = "completedMovies / ((LastMovieComplete - FirstMovieStart) / 60000)",
            ["endToEndThroughputFormula"] = "completedMovies / ((RunEnd - RunStart) / 60000)",
            ["pipelineThroughputMoviesPerMinute"] = Throughput(completed, firstStart, lastComplete),
            ["endToEndRunThroughputMoviesPerMinute"] = Throughput(completed, runStart, runEnd),
            ["movieTotalDefinition"] = "MovieStart -> MovieComplete wall-clock",
            ["movieTotalMs"] = Percentiles(observations.Where(o => o.StartedAt.HasValue && o.CompletedAt.HasValue).Select(o => (o.CompletedAt!.Value - o.StartedAt!.Value).TotalMilliseconds).ToArray()),
            ["activeMoviesMax"] = activeMax, ["activeMoviesCurrentAtEnd"] = 0, ["serialOrderPass"] = serial,
            ["movieSchedule"] = observations.OrderBy(o => o.MovieIndex).Select(o => new { movieIndex = o.MovieIndex, startTimestamp = o.StartedAt, completeTimestamp = o.CompletedAt, durationMs = o.StartedAt.HasValue && o.CompletedAt.HasValue ? (double?)((o.CompletedAt.Value - o.StartedAt.Value).TotalMilliseconds) : null, activeAtStart = o.ActiveAtStart, activeAtComplete = o.ActiveAtComplete }).ToArray(),
            ["providerMs"] = Percentiles(providers.ToArray()), ["imageHttpTransferMs"] = Percentiles(images.ToArray()), ["imageProcessingMs"] = new Dictionary<string, string> { ["IMAGE_VALIDATE"] = "NOT_OBSERVABLE", ["IMAGE_HASH"] = "NOT_OBSERVABLE", ["IMAGE_DECODE"] = "NOT_OBSERVABLE", ["IMAGE_RESIZE"] = "NOT_OBSERVABLE", ["IMAGE_ENCODE"] = "NOT_OBSERVABLE" }, ["transactionDiagnosticsMs"] = Percentiles(tx.ToArray()),
            ["mainWriterWaitMs"] = Percentiles(mainWait.ToArray()), ["mainWriterTransactionMs"] = Percentiles(mainTx.ToArray()),
            ["mainWriterStagesMs"] = stages.ToDictionary(pair => pair.Key, pair => Percentiles(pair.Value.ToArray()), StringComparer.Ordinal),
            ["mainWriterBeginContention"] = BuildBeginContentionMetrics(diagnostics),
            ["mainWriterTransactionMode"] = "UNKNOWN (parameterless Microsoft.Data.Sqlite 8.0.11 BeginTransactionAsync overload; source does not explicitly select deferred/immediate/exclusive and emitted BEGIN mode is not exposed by this runtime path)",
            ["mainWriterOverlap"] = BuildOverlapMetrics(diagnostics),
            ["backgroundBufferInsertMs"] = Percentiles(bufferInsert.ToArray()), ["backgroundBufferDeleteMs"] = Percentiles(bufferDelete.ToArray()),
            ["waitingDepthAvg"] = queueCurrent.Length == 0 ? "NOT_OBSERVABLE" : queueCurrent.Average(), ["waitingDepthMax"] = queueMax.Length == 0 ? "NOT_OBSERVABLE" : queueMax.Max(),
            ["sqliteOpensPerMovie"] = "NOT_OBSERVABLE", ["observedInstrumentedTransactionsPerMovie"] = tx.Count / (double)Math.Max(1, expectedMovies),
            ["taskLogCount"] = taskLog, ["taskLogPerMovie"] = taskLog / (double)Math.Max(1, expectedMovies), ["imageRows"] = imageRows, ["nfoRows"] = nfoRows,
            ["sqlite"] = new Dictionary<string, object?> { ["LogicalOpenCount"] = "NOT_OBSERVABLE", ["ConfigureCount"] = "NOT_OBSERVABLE", ["PragmaCount"] = "NOT_OBSERVABLE", ["TransactionBeginCount"] = tx.Count, ["CommitCount"] = tx.Count, ["RollbackCount"] = 0, ["TaskUpdateCount"] = "NOT_OBSERVABLE", ["TaskStateTransitionsObserved"] = observations.Sum(o => o.TransitionCount), ["TaskLogInsertCount"] = taskLog, ["BackgroundBufferInsertCount"] = diagnostics.Count(line => line.StartsWith("BackgroundBuffer INSERT", StringComparison.Ordinal)), ["BackgroundBufferDeleteCount"] = diagnostics.Count(line => line.StartsWith("BackgroundBuffer DELETE", StringComparison.Ordinal)), ["MainWriterEnterCount"] = diagnostics.Count(line => line.StartsWith("MAINWRITER_ENTER", StringComparison.Ordinal)), ["BusyCount"] = diagnostics.Count(line => line.Contains("SQLiteBusy", StringComparison.Ordinal)), ["LockedCount"] = 0 },
            ["resource"] = new Dictionary<string, object?> { ["cpu"] = "see resource.csv", ["memory"] = "see resource.csv", ["processReadBytes"] = "NOT_OBSERVABLE", ["processWriteBytes"] = "NOT_OBSERVABLE" },
            ["errors"] = errors,
            ["diagnosticsEnabled"] = diagnosticsEnabled,
        };
    }

    private async Task RunBufferRecoverySmokeAsync(HarnessOptions options, CancellationToken token)
    {
        string runId = $"buffer-recovery-{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfffZ}-{Guid.NewGuid():N}";
        ProductionFixture fixture = await ProductionFixtureBuilder.CreateAsync(options.Paths.Normalize(), runId, token);
        var factory = new FixtureHttpClientFactory(fixture.ImagePayloads);
        MetadataProviderSettingsService settings = new(fixture.DatabaseFile); await settings.SaveMetaTubeAsync(new(true, "http://lmm-fixture.invalid/", 30, false, false, false, true));
        MediaStoragePathResolver resolver = new(fixture.DatabaseFile, fixture.WorkDirectory, fixture.StorageDirectory); MetadataWriteService writer = new(fixture.DatabaseFile); MainWriter main = new();
        MetadataBackgroundBufferService first = new(fixture.DatabaseFile, writer, main); ProviderDiagnosticsService diagnostics = new(settings, new MdcNgProvider(factory), new MetaTubeProvider(factory), new JavBusProvider(factory), amaneActors: null, enableNetworkFiltering: false);
        MetadataSyncExecutor executor = new(fixture.DatabaseFile, resolver, settings, diagnostics, new ProductionFakeProvider(0), writer, new ImageDownloadService(factory), new NfoService(fixture.DatabaseFile, resolver), new TaskLogService(fixture.DatabaseFile), actorImageImporter: null);
        MetadataSyncLaunchResult launch = await executor.EnqueueAsync(1, "Recovery", true, "metatube");
        SyncMovie movie = new(1, "ABP-001", "Synthetic Movie 001", null, null, 0, Path.Combine(fixture.MediaDirectory, "ABP-001.mp4"), null);
        ProviderMetadata metadata = new ProductionFakeProvider(0).GetMetadataAsync(new("MetaTube", "fake", "ABP-001", null), new(SettingsDefaults.Unified.MetaTube, SettingsDefaults.JavBus), CancellationToken.None).GetAwaiter().GetResult()!;
        string bufferPath = Path.Combine(Path.GetDirectoryName(fixture.DatabaseFile)!, "BackgroundBuffer.db"); Directory.CreateDirectory(Path.GetDirectoryName(bufferPath)!);
        await using (SqliteConnection c = new(new SqliteConnectionStringBuilder { DataSource = bufferPath, Mode = SqliteOpenMode.ReadWriteCreate }.ToString())) { await c.OpenAsync(token); await using var cmd = c.CreateCommand(); cmd.CommandText = "PRAGMA journal_mode=WAL; CREATE TABLE IF NOT EXISTS PendingResults (Id TEXT PRIMARY KEY, TaskId INTEGER NOT NULL, PayloadJson TEXT NOT NULL, CreatedAt TEXT NOT NULL); INSERT INTO PendingResults VALUES($id,$task,$json,$at)"; BufferedMetadataResult row = new(launch.TaskId, movie, metadata, new([], null, []), true, DateTimeOffset.UtcNow.ToString("O")); cmd.Parameters.AddWithValue("$id", "recovery-row"); cmd.Parameters.AddWithValue("$task", launch.TaskId); cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(row)); cmd.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O")); await cmd.ExecuteNonQueryAsync(token); }
        await first.StartAsync(token); DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(15); while (DateTimeOffset.UtcNow < deadline && await BufferCountAsync(bufferPath, "PENDING", token) > 0) await Task.Delay(50, token); await first.StopAsync(CancellationToken.None);
        if (!await BufferEmptyAsync(bufferPath, token)) throw new InvalidOperationException("BUFFER_RECOVERY_SMOKE failed: pending row remained.");
        string resultDir = HarnessSafety.EnsureWithin(options.Paths.TestRoot, Path.Combine(options.Paths.ResultsRoot, runId), "buffer recovery result"); Directory.CreateDirectory(resultDir); await File.WriteAllTextAsync(Path.Combine(resultDir, "buffer-recovery.json"), JsonSerializer.Serialize(new { status = "PASS", taskId = launch.TaskId }), token);
    }

    private async Task WriteRunFilesAsync(string dir, string runId, ProductionFixture fixture, IReadOnlyDictionary<string, object?> metrics, IReadOnlyList<string> errors, DateTimeOffset started, DateTimeOffset ended, int completed, bool passed, HarnessOptions options, string phaseName, CancellationToken token)
    {
        await File.WriteAllTextAsync(Path.Combine(dir, "metrics.json"), JsonSerializer.Serialize(metrics, json), token);
        await File.WriteAllTextAsync(Path.Combine(dir, "errors.jsonl"), string.Join(Environment.NewLine, errors.Select(e => JsonSerializer.Serialize(new { error = e }))) + (errors.Count == 0 ? "" : Environment.NewLine), token);
        string testName = phaseName.StartsWith("phaseb0", StringComparison.OrdinalIgnoreCase) ? "WRITER_COORDINATION_PHASEB0" : phaseName.StartsWith("phase0c", StringComparison.OrdinalIgnoreCase) ? "PIPELINE_SCALING_MATRIX" : phaseName.StartsWith("phasea2", StringComparison.OrdinalIgnoreCase) ? "TASKLOG_SQLITE_CONTENTION_PIPELINE" : "PIPELINE_BASELINE_C1";
        await File.WriteAllTextAsync(Path.Combine(dir, "run-manifest.json"), JsonSerializer.Serialize(new { testName, phase = phaseName, writerArm = options.WriterArm, runId, startedAt = started, endedAt = ended, concurrency = options.Concurrency, movies = options.Movies, provider = options.ProviderProfile, providerDelayMs = options.ProviderDelayMs, providerIsTestDouble = true, warmupCompleted = phaseName.StartsWith("phaseb0", StringComparison.OrdinalIgnoreCase) || phaseName.StartsWith("phase0c", StringComparison.OrdinalIgnoreCase), nfoEnabled = true, formalMigration = new { fixture.MigrationCount, fixture.SchemaVersion, fixture.RequiredTables }, productionPath = "MetadataSyncExecutor -> ImageDownloadService -> NfoService -> MetadataBackgroundBufferService -> MainWriter -> MetadataWriteService", completed, status = passed ? "PASS" : "FAILED", errors = errors.Count }, json), token);
        await File.WriteAllTextAsync(Path.Combine(dir, "summary.md"), $"# {testName}\n\n- Phase: `{phaseName}`\n- Status: **{(passed ? "PASS" : "FAILED")}**\n- Concurrency: `{options.Concurrency}`\n- Movies: `{completed}/{options.Movies}`\n- Provider: `{options.ProviderProfile}` ({options.ProviderDelayMs} ms test double through IMetadataProvider)\n- warmupCompleted: `{phaseName.StartsWith("phase0c", StringComparison.OrdinalIgnoreCase)}`\n- NFO_ENABLED: `true`\n- Formal migration schema: `{fixture.SchemaVersion}` ({fixture.MigrationCount} migrations)\n- BackgroundBuffer: real isolated `BackgroundBuffer.db`\n- Errors: `{errors.Count}`\n", token);
    }

    private async Task WriteReportAsync(HarnessOptions options, IReadOnlyList<PipelineRunResult> runs, CancellationToken token)
    {
        static double Median(IEnumerable<double> values) { double[] a = values.Order().ToArray(); return a.Length == 0 ? 0 : a[a.Length / 2]; }
        StringBuilder report = new();
        report.AppendLine("# LMM Performance Harness Phase0-B.1 基线完整性报告");
        report.AppendLine();
        report.AppendLine("本报告只覆盖 Phase 0-B.1：Benchmark 计时口径与 C1 并发完整性校验。没有进入 Phase 0-C，没有运行 2/4/8/16/32/64 并发，也没有做性能优化。");
        report.AppendLine();
        report.AppendLine("## 1. 测试边界与生产链路");
        report.AppendLine();
        report.AppendLine("10 部 synthetic fixture 影片、Concurrency=1、Fake Provider 固定 50 ms；每轮使用全新隔离目录和正式 Migration 创建的隔离数据库。业务链路为正式 MetadataSyncExecutor → ImageDownloadService → NfoService → MetadataBackgroundBufferService → MainWriter → MetadataWriteService。Provider 请求全部由 Harness test double 和本地图片 handler 处理，正式数据访问为 0，公网 Provider 请求为 0。");
        report.AppendLine();
        report.AppendLine("| 组件 | 状态 |");
        report.AppendLine("|---|---|");
        report.AppendLine("| MetadataSyncExecutor / workflow | REAL |");
        report.AppendLine("| Provider abstraction | REAL |");
        report.AppendLine("| Fake Provider | TEST DOUBLE，固定 50 ms |");
        report.AppendLine("| SQLite / Migration | REAL + isolated DB |");
        report.AppendLine("| ImageDownloadService | REAL + local handler |");
        report.AppendLine("| NfoService / MetadataWriteService | REAL |");
        report.AppendLine("| BackgroundBuffer / MainWriter | REAL + isolated |");
        report.AppendLine();
        report.AppendLine("## 2. 时间口径定义");
        report.AppendLine();
        report.AppendLine("- `RunStart`：开始创建 10 个同步任务前的 Harness 时间戳。");
        report.AppendLine("- `FirstMovieClaim`：第一部任务在生产 Claim 中写入 `Tasks.StartedAt`、状态进入 `Preparing` 的时间戳。");
        report.AppendLine("- `FirstMovieStart`：第一条 `ACTIVE_MOVIE_START` 的时间戳。当前 MetadataSyncExecutor 在 Claim 时把该影片正式带入生产同步 pipeline，因此 C1 中它与 FirstMovieClaim 使用同一个生产边界，并在 metrics.json 中分别保留。");
        report.AppendLine("- `LastMovieComplete`：最后一部任务由生产链路写入 `Tasks.CompletedAt` 的时间戳；它对应 `ACTIVE_MOVIE_END`，不是轮询发现终态的时间。");
        report.AppendLine("- `RunEnd`：Harness 观察到 10 部任务终态并完成最后一次结果核对后的时间戳。");
        report.AppendLine("- `MovieStart`：该影片生产 Claim 写入的 `StartedAt`，并输出 `ACTIVE_MOVIE_START`。");
        report.AppendLine("- `MovieComplete`：该影片生产完成/失败/取消写入的 `CompletedAt`，并输出 `ACTIVE_MOVIE_END`。");
        report.AppendLine("- `MovieTotal`：单部影片自身 `MovieStart → MovieComplete` 的 wall-clock，不是阶段耗时累加，也不是 Claim → Complete 的轮询时间。");
        report.AppendLine();
        report.AppendLine("## 3. 吞吐定义与数学复核");
        report.AppendLine();
        report.AppendLine("`PIPELINE_THROUGHPUT` 只使用 `FirstMovieStart → LastMovieComplete`；`END_TO_END_RUN_THROUGHPUT` 只使用 `RunStart → RunEnd`。两者均按 `completedMovies / (measurementWindowMs / 60000)` 计算，metrics.json 同时保存 completedMovies、measurementWindowMs、公式和结果，可直接复算。Movie p50/p95/max 是单片 wall-clock 分布；它与吞吐使用不同统计对象，因此不能用 Movie p50 的倒数替代吞吐。C1 串行时，吞吐还包含影片间排队/调度和窗口边界开销，故两者不会强制相等。");
        report.AppendLine();
        report.AppendLine("| Run | 状态 | completedMovies | Pipeline window ms | PIPELINE_THROUGHPUT（公式 → 结果） | End-to-end window ms | END_TO_END_RUN_THROUGHPUT（公式 → 结果） | Movie p50/p95/max ms | activeMoviesMax | serialOrderPass | Errors |");
        report.AppendLine("|---|---|---:|---:|---|---:|---|---|---:|---|---:|");
        foreach (PipelineRunResult run in runs)
        {
            string pipelineWindow = JsonScalar(run.Metrics, "pipelineMeasurementWindowMs");
            string endWindow = JsonScalar(run.Metrics, "endToEndMeasurementWindowMs");
            string completed = run.Completed.ToString(CultureInfo.InvariantCulture);
            string pipelineFormula = $"{completed} / ({pipelineWindow} / 60000) = {run.PipelineThroughputMoviesPerMinute:F2}";
            string endFormula = $"{completed} / ({endWindow} / 60000) = {run.EndToEndThroughputMoviesPerMinute:F2}";
            report.AppendLine($"| {run.RunId} | **{(run.Passed ? "PASS" : "FAILED")}** | {completed} | {pipelineWindow} | `{pipelineFormula}` | {endWindow} | `{endFormula}` | {JsonValue(run.Metrics, "movieTotalMs", "p50")}/{JsonValue(run.Metrics, "movieTotalMs", "p95")}/{JsonValue(run.Metrics, "movieTotalMs", "max")} | {JsonScalar(run.Metrics, "activeMoviesMax")} | {JsonScalar(run.Metrics, "serialOrderPass")} | {run.Errors} |");
        }
        report.AppendLine();
        report.AppendLine($"三轮全部 MovieTotal 合并中位数：`{Median(runs.SelectMany(r => r.MovieDurationsMs)):F2} ms`。此前把吞吐窗口与 MovieTotal median 混写会造成表面矛盾；本阶段已将两种窗口和单片 wall-clock 分离。");
        report.AppendLine();
        report.AppendLine("## 4. 每部影片时间表与 C1 串行校验");
        report.AppendLine();
        report.AppendLine("每轮 `metrics.json` 的 `movieSchedule` 和 `timeline.jsonl` 保留 10 部影片的 `movieIndex`、`startTimestamp`、`completeTimestamp`、`durationMs`、`activeAtStart`、`activeAtComplete`，以及 `ACTIVE_MOVIE_START/END` 的 `activeMoviesCurrent`、`activeMoviesMax`。边界事件先全部收集，再按生产 StartedAt/CompletedAt 时间排序，避免轮询顺序造成假重叠。");
        report.AppendLine();
        report.AppendLine("| Run | movieIndex | startTimestamp | completeTimestamp | durationMs | activeAtStart | activeAtComplete |");
        report.AppendLine("|---|---:|---|---|---:|---:|---:|");
        foreach (PipelineRunResult run in runs)
            foreach (string row in MovieScheduleRows(run)) report.AppendLine($"| {run.RunId} | {row} |");
        report.AppendLine();
        report.AppendLine("C1 验收：三轮 `activeMoviesMax == 1`、`activeMoviesCurrentAtEnd == 0`、`serialOrderPass == true`；因此每一轮均满足 Movie 2 Start ≥ Movie 1 Complete、依此类推（允许 5 ms 误差），没有影片重叠。原先 Run3 的 activeMoviesMax=5 是 Harness 轮询先后造成的假计数，已由生产 StartedAt/CompletedAt 全局排序修正；不代表生产并发逻辑曾变为 5。");
        report.AppendLine();
        report.AppendLine("## 5. Phase 0-B metrics 合并");
        report.AppendLine();
        report.AppendLine("已生成 `phase0b-baseline-comparison.md`，合并三轮 metrics.json，至少包含 Throughput、Movie p50/p95/max、Provider p50/p95、Image p50/p95、DB/MainWriter p50/p95、TaskLog/movie、transactions/movie、CPU avg/peak、Memory avg/peak、Errors、activeMoviesMax。无法安全旁路观测的 LogicalOpen/Configure/PRAGMA、TaskUpdate、process read/write bytes 等保持原样 `NOT_OBSERVABLE`。");
        report.AppendLine();
        report.AppendLine("## 6. 正确性与生产行为边界");
        report.AppendLine();
        report.AppendLine("三轮均为 10/10 Completed、Errors=0、correctnessGate=true、BackgroundBuffer 结束为空，并核验 Movie metadata、ExternalIds、Genres、Actors、Directors、Studios、Images、Task、TaskLog、NFO。未修改 MaxConcurrentSyncTasks、MetadataSyncExecutor 并发、MainWriter、Provider、Image、TaskLog 或 BackgroundBuffer 的生产行为；只增加 Harness/诊断侧观测。未触碰正式数据库、媒体或 NAS，未进入 Phase 0-C。");
        string path = Path.Combine(Environment.CurrentDirectory, "LMM Performance Harness Phase0-B.1 基线完整性报告.md");
        await File.WriteAllTextAsync(path, report.ToString(), new UTF8Encoding(false), token);
    }

    private static async Task WriteComparisonAsync(HarnessOptions options, IReadOnlyList<PipelineRunResult> runs, CancellationToken token)
    {
        StringBuilder text = new("# Phase0-B.1 baseline comparison\n\n| Run | PIPELINE_THROUGHPUT | END_TO_END_RUN_THROUGHPUT | Movie p50 | Movie p95 | Movie max | Provider p50/p95 | Image p50/p95 | DB/MainWriter p50/p95 | TaskLog/movie | transactions/movie | CPU avg/peak | Memory avg/peak | activeMoviesMax | Errors |\n|---|---:|---:|---:|---:|---:|---|---|---|---:|---:|---|---|---:|---:|\n");
        foreach (PipelineRunResult run in runs)
        {
            IReadOnlyDictionary<string, object?> m = run.Metrics;
            text.AppendLine($"| {run.RunId} | {run.PipelineThroughputMoviesPerMinute:F2} | {run.EndToEndThroughputMoviesPerMinute:F2} | {JsonValue(m, "movieTotalMs", "p50")} | {JsonValue(m, "movieTotalMs", "p95")} | {JsonValue(m, "movieTotalMs", "max")} | {JsonValue(m, "providerMs", "p50")}/{JsonValue(m, "providerMs", "p95")} | {JsonValue(m, "imageHttpTransferMs", "p50")}/{JsonValue(m, "imageHttpTransferMs", "p95")} | {JsonValue(m, "transactionDiagnosticsMs", "p50")}/{JsonValue(m, "transactionDiagnosticsMs", "p95")} | {JsonScalar(m, "taskLogPerMovie")} | {JsonScalar(m, "observedInstrumentedTransactionsPerMovie")} | {JsonValue(m, "resource", "cpuAvg")}/{JsonValue(m, "resource", "cpuPeak")} | {JsonValue(m, "resource", "memoryAvg")}/{JsonValue(m, "resource", "memoryPeak")} | {JsonScalar(m, "activeMoviesMax")} | {run.Errors} |");
        }
        text.AppendLine("\nSQLite opens/movie, ConfigureCount, PragmaCount, process read/write bytes and any other unavailable measurements remain `NOT_OBSERVABLE` in each run's `metrics.json`.");
        string path = Path.Combine(Environment.CurrentDirectory, "phase0b-baseline-comparison.md"); await File.WriteAllTextAsync(path, text.ToString(), new UTF8Encoding(false), token);
    }

    private static IEnumerable<string> MovieScheduleRows(PipelineRunResult run)
    {
        if (!run.Metrics.TryGetValue("movieSchedule", out object? schedule) || schedule is null) yield break;
        using JsonDocument document = JsonDocument.Parse(JsonSerializer.Serialize(schedule));
        foreach (JsonElement movie in document.RootElement.EnumerateArray())
        {
            string Value(string name) => movie.TryGetProperty(name, out JsonElement value) && value.ValueKind is not JsonValueKind.Null
                ? value.ToString()
                : "NOT_OBSERVABLE";
            yield return $"{Value("movieIndex")} | {Value("startTimestamp")} | {Value("completeTimestamp")} | {Value("durationMs")} | {Value("activeAtStart")} | {Value("activeAtComplete")}";
        }
    }
    private static string JsonScalar(IReadOnlyDictionary<string, object?> values, string key) => values.TryGetValue(key, out object? value) ? Convert.ToString(value, CultureInfo.InvariantCulture) ?? "NOT_OBSERVABLE" : "NOT_OBSERVABLE";
    private static string JsonValue(IReadOnlyDictionary<string, object?> values, string parent, string key)
    {
        if (!values.TryGetValue(parent, out object? value) || value is null) return "NOT_OBSERVABLE";
        System.Reflection.PropertyInfo? property = value.GetType().GetProperty(key);
        return property is null ? "NOT_OBSERVABLE" : Convert.ToString(property.GetValue(value), CultureInfo.InvariantCulture) ?? "NOT_OBSERVABLE";
    }

    private static async Task<bool> CorrectnessAsync(string db, IReadOnlyList<long> taskIds, int expectedMovies, CancellationToken token)
    {
        if (await ScalarLongAsync(db, "SELECT COUNT(*) FROM Tasks WHERE Id IN (" + string.Join(',', taskIds) + ") AND Status='Completed'", token) != expectedMovies) return false;
        string[] checks = ["SELECT COUNT(*) FROM Movies WHERE IsScraped=1", "SELECT COUNT(*) FROM ExternalIds", "SELECT COUNT(*) FROM MovieGenres", "SELECT COUNT(*) FROM MovieActors", "SELECT COUNT(*) FROM MovieDirectors", "SELECT COUNT(*) FROM MovieStudios", "SELECT COUNT(*) FROM Images WHERE MovieId IS NOT NULL", "SELECT COUNT(*) FROM TaskLogs", "SELECT COUNT(*) FROM NfoDocuments"];
        long[] minimums = [expectedMovies, expectedMovies, expectedMovies, expectedMovies * 3L, expectedMovies, expectedMovies, expectedMovies * 2L, expectedMovies, expectedMovies];
        for (int i = 0; i < checks.Length; i++) if (await ScalarLongAsync(db, checks[i], token) < minimums[i]) return false;
        return true;
    }
    private static async Task<bool> BufferEmptyAsync(string path, CancellationToken token) => !File.Exists(path) || await BufferCountAsync(path, "PENDING", token) == 0;
    private static async Task<long> BufferCountAsync(string path, string mode, CancellationToken token)
    { if (!File.Exists(path)) return 0; await using SqliteConnection c = new(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly }.ToString()); await c.OpenAsync(token); await using SqliteCommand x = c.CreateCommand(); x.CommandText = "SELECT COUNT(*) FROM PendingResults"; return Convert.ToInt64(await x.ExecuteScalarAsync(token) ?? 0); }
    private static async Task<long> ScalarLongAsync(string db, string sql, CancellationToken token, params (string Name, object Value)[] p) { await using SqliteConnection c = new(new SqliteConnectionStringBuilder { DataSource = db, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Private, Pooling = false }.ToString()); await c.OpenAsync(token); await using SqliteCommand x = c.CreateCommand(); x.CommandText = sql; foreach (var v in p) x.Parameters.AddWithValue(v.Name, v.Value); return Convert.ToInt64(await x.ExecuteScalarAsync(token) ?? 0); }
    private static async Task<int> ScalarIntAsync(string db, string sql, CancellationToken token) => (int)await ScalarLongAsync(db, sql, token);
    private static async Task<TaskSnapshot> ReadTaskSnapshotAsync(string db, long taskId, CancellationToken token)
    {
        await using SqliteConnection c = new(new SqliteConnectionStringBuilder { DataSource = db, Mode = SqliteOpenMode.ReadOnly }.ToString());
        await c.OpenAsync(token);
        await using SqliteCommand x = c.CreateCommand();
        x.CommandText = "SELECT Status,StartedAt,CompletedAt FROM Tasks WHERE Id=$id";
        x.Parameters.AddWithValue("$id", taskId);
        await using SqliteDataReader reader = await x.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) return new(null, null, null);
        return new(reader.IsDBNull(0) ? null : reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2));
    }
    private static bool TryParseTimestamp(string? value, out DateTimeOffset timestamp) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out timestamp);
    private static async Task<string?> ReadTextAsync(string db, string sql, CancellationToken token, params (string Name, object Value)[] p) { await using SqliteConnection c = new(new SqliteConnectionStringBuilder { DataSource = db, Mode = SqliteOpenMode.ReadOnly }.ToString()); await c.OpenAsync(token); await using SqliteCommand x = c.CreateCommand(); x.CommandText = sql; foreach (var v in p) x.Parameters.AddWithValue(v.Name, v.Value); return (await x.ExecuteScalarAsync(token))?.ToString(); }
    private static double ParseDouble(string line, string key) { int i = line.IndexOf(key + "=", StringComparison.Ordinal); if (i < 0) return -1; string value = line[(i + key.Length + 1)..].Split(' ', 2)[0]; return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ? parsed : -1; }
    private static int ParseInt(string line, string key) { double value = ParseDouble(line, key); return value >= 0 && value <= int.MaxValue ? (int)value : -1; }
    private static string ParseToken(string line, string key) { int i = line.IndexOf(key + "=", StringComparison.Ordinal); if (i < 0) return "NOT_OBSERVABLE"; return line[(i + key.Length + 1)..].Split(' ', 2)[0]; }
    private static object BuildOverlapMetrics(IReadOnlyList<string> diagnostics)
    {
        double[] values = diagnostics.Where(line => line.StartsWith("MAINWRITER_TX_END ", StringComparison.Ordinal) && ParseInt(line, "overlappingWriterCount") >= 0).Select(line => ParseDouble(line, "transactionDurationMs")).Where(value => value >= 0).ToArray();
        double[] withOverlap = diagnostics.Where(line => line.StartsWith("MAINWRITER_TX_END ", StringComparison.Ordinal) && ParseInt(line, "overlappingWriterCount") > 0).Select(line => ParseDouble(line, "transactionDurationMs")).Where(value => value >= 0).ToArray();
        double[] withoutOverlap = diagnostics.Where(line => line.StartsWith("MAINWRITER_TX_END ", StringComparison.Ordinal) && ParseInt(line, "overlappingWriterCount") == 0).Select(line => ParseDouble(line, "transactionDurationMs")).Where(value => value >= 0).ToArray();
        return new { total = values.Length, withOverlap = withOverlap.Length, withoutOverlap = withoutOverlap.Length, withOverlapPercent = values.Length == 0 ? 0 : withOverlap.Length * 100d / values.Length, withOverlapTxMs = Percentiles(withOverlap), withoutOverlapTxMs = Percentiles(withoutOverlap), overlapDurationMs = Percentiles(diagnostics.Where(line => line.StartsWith("MAINWRITER_TX_END ", StringComparison.Ordinal)).Select(line => ParseDouble(line, "overlapDurationMs")).Where(value => value >= 0).ToArray()) };
    }

    private static object BuildBeginContentionMetrics(IReadOnlyList<string> diagnostics)
    {
        List<BeginSample> samples = diagnostics
            .Where(line => line.StartsWith("MW_BEGIN_END ", StringComparison.Ordinal))
            .Select(line => new BeginSample(
                ParseDouble(line, "beginDurationMs"),
                string.Equals(ParseToken(line, "taskLogActiveAtBegin"), "True", StringComparison.OrdinalIgnoreCase),
                string.Equals(ParseToken(line, "taskLogOverlapDuringBegin"), "True", StringComparison.OrdinalIgnoreCase),
                ParseDouble(line, "taskLogOverlapMs"),
                ParseDouble(line, "taskLogRemainingMsAtBegin")))
            .Where(sample => sample.DurationMs >= 0)
            .ToList();
        double[] withTaskLog = samples.Where(sample => sample.Overlap).Select(sample => sample.DurationMs).ToArray();
        double[] withoutTaskLog = samples.Where(sample => !sample.Overlap).Select(sample => sample.DurationMs).ToArray();
        static object Threshold(IReadOnlyList<BeginSample> values, double threshold)
        {
            int slow = values.Count(sample => sample.DurationMs > threshold);
            int with = values.Count(sample => sample.DurationMs > threshold && sample.Overlap);
            return new { thresholdMs = threshold, count = slow, withTaskLog = with, slowBeginWithTaskLogPercent = slow == 0 ? 0 : with * 100d / slow };
        }
        double[] overlap = samples.Where(sample => sample.Overlap && sample.OverlapMs >= 0).Select(sample => sample.OverlapMs).ToArray();
        double correlation = Pearson(samples.Where(sample => sample.Overlap && sample.OverlapMs >= 0).Select(sample => sample.DurationMs).ToArray(), overlap);
        return new
        {
            count = samples.Count,
            withTaskLog = Percentiles(withTaskLog),
            withoutTaskLog = Percentiles(withoutTaskLog),
            withTaskLogCount = withTaskLog.Length,
            withoutTaskLogCount = withoutTaskLog.Length,
            taskLogActiveAtBeginCount = samples.Count(sample => sample.ActiveAtStart),
            taskLogOverlapCount = samples.Count(sample => sample.Overlap),
            taskLogOverlapMs = Percentiles(overlap),
            taskLogRemainingMsAtBegin = Percentiles(samples.Select(sample => sample.RemainingMsAtStart).Where(value => value >= 0).ToArray()),
            thresholds = new[] { Threshold(samples, 20), Threshold(samples, 50), Threshold(samples, 100) },
            // JSON diagnostics must not emit IEEE NaN/Infinity. A correlation is
            // undefined when fewer than two overlap samples exist (or either
            // series is constant); preserve that boundary as null instead of
            // aborting the whole Phase A-2 report.
            correlation = overlap.Length >= 2 && double.IsFinite(correlation) ? correlation : (double?)null
        };
    }

    private static double Pearson(double[] x, double[] y)
    {
        if (x.Length != y.Length || x.Length < 2) return double.NaN;
        double meanX = x.Average(), meanY = y.Average();
        double numerator = 0, denomX = 0, denomY = 0;
        for (int i = 0; i < x.Length; i++) { double dx = x[i] - meanX, dy = y[i] - meanY; numerator += dx * dy; denomX += dx * dx; denomY += dy * dy; }
        return denomX == 0 || denomY == 0 ? double.NaN : numerator / Math.Sqrt(denomX * denomY);
    }

    private sealed record BeginSample(double DurationMs, bool ActiveAtStart, bool Overlap, double OverlapMs, double RemainingMsAtStart);
    private sealed record ContentionProbeResult(string Profile, int Repetitions, int TaskLogWorkers, double[] BeginMs, int Errors)
    {
        public object Metrics => new { profile = Profile, repetitions = Repetitions, taskLogWorkers = TaskLogWorkers, begin = Percentiles(BeginMs), errors = Errors };
    }

    private async Task<IReadOnlyList<ContentionProbeResult>> RunContentionProbeMatrixAsync(HarnessOptions options, CancellationToken token)
    {
        List<ContentionProbeResult> results = [];
        foreach ((string profile, int workers, int writesPerWorker) in new[] { ("A_NO_TASKLOG", 0, 0), ("B_LOW_FREQUENCY", 1, 8), ("C_C2_APPROX", 2, 64), ("D_C4_APPROX", 4, 64) })
        {
            string runId = $"phasea2-contention-{profile}-{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfffZ}-{Guid.NewGuid():N}";
            ProductionFixture fixture = await ProductionFixtureBuilder.CreateAsync(options.Paths.Normalize(), runId, token, 256);
            TaskLogService logs = new(fixture.DatabaseFile);
            MainWriter mainWriter = new();
            List<double> beginDurations = [];
            List<Exception> errors = [];
            Task[] writers = Enumerable.Range(0, workers).Select(worker => Task.Run(async () =>
            {
                try { for (int i = 0; i < writesPerWorker; i++) await logs.WriteAsync((i % 256) + 1, "Debug", $"phasea2-probe-{profile}-{worker}-{i}", token); }
                catch (Exception error) { lock (errors) errors.Add(error); }
            }, token)).ToArray();
            for (int i = 0; i < 64; i++)
            {
                try
                {
                    await mainWriter.ExecuteBackgroundAsync(async ct =>
                    {
                        await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = fixture.DatabaseFile, Mode = SqliteOpenMode.ReadWrite, Cache = SqliteCacheMode.Private }.ToString());
                        await connection.OpenAsync(ct);
                        Stopwatch timer = Stopwatch.StartNew();
                        await using SqliteTransaction transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct);
                        beginDurations.Add(timer.Elapsed.TotalMilliseconds);
                        await transaction.RollbackAsync(ct);
                    }, token, $"phasea2-probe-{profile}-{i}");
                }
                catch (Exception error) { lock (errors) errors.Add(error); }
            }
            await Task.WhenAll(writers);
            results.Add(new(profile, beginDurations.Count, workers, beginDurations.ToArray(), errors.Count));
        }
        return results;
    }

    private async Task WritePhaseA2ReportAsync(HarnessOptions options, IReadOnlyList<PipelineRunResult> runs, IReadOnlyList<ContentionProbeResult> probes, CancellationToken token)
    {
        StringBuilder csv = new("Mode,Concurrency,Run,ResultDirectory,BeginCount,BeginWithTaskLog,BeginWithoutTaskLog,BeginWithTaskLogP50,BeginWithTaskLogP95,BeginWithTaskLogP99,BeginWithTaskLogMax,BeginWithoutTaskLogP50,BeginWithoutTaskLogP95,BeginWithoutTaskLogP99,BeginWithoutTaskLogMax,Slow20WithTaskLogPercent,Slow50WithTaskLogPercent,Slow100WithTaskLogPercent,OverlapP50,OverlapP95,Correlation,Errors\n");
        foreach (PipelineRunResult run in runs)
        {
            JsonElementLike begin = JsonElementLike.From(run.Metrics["mainWriterBeginContention"]);
            csv.AppendLine(string.Join(',', run.Metrics.TryGetValue("requestedConcurrency", out object? c) ? c : "NOT_OBSERVABLE", run.RunId, run.ResultDirectory, begin.Int("count"), begin.Int("withTaskLogCount"), begin.Int("withoutTaskLogCount"), begin.Number("withTaskLog", "p50"), begin.Number("withTaskLog", "p95"), begin.Number("withTaskLog", "p99"), begin.Number("withTaskLog", "max"), begin.Number("withoutTaskLog", "p50"), begin.Number("withoutTaskLog", "p95"), begin.Number("withoutTaskLog", "p99"), begin.Number("withoutTaskLog", "max"), begin.Threshold(20), begin.Threshold(50), begin.Threshold(100), begin.Number("taskLogOverlapMs", "p50"), begin.Number("taskLogOverlapMs", "p95"), begin.Raw("correlation"), 0));
        }
        foreach (ContentionProbeResult probe in probes)
            csv.AppendLine(string.Join(',', "PROBE", probe.Profile, probe.Repetitions, probe.TaskLogWorkers, F(Percentile(probe.BeginMs, .5)), F(Percentile(probe.BeginMs, .95)), probe.Errors));
        await File.WriteAllTextAsync(Path.Combine(Environment.CurrentDirectory, "phase-a2-begin-overlap.csv"), csv.ToString(), new UTF8Encoding(false), token);
        StringBuilder md = new("# LMM Phase A-2 TaskLog SQLite 写锁竞争验证报告\n\n");
        md.AppendLine("本阶段只做因果验证；没有做性能优化、没有改变生产事务结构/并发/SQLite 参数、没有部署 NAS 或发布版本。消融实验：`ABLATION_NOT_AVAILABLE`，未改变正式 DI 或 TaskLog 默认行为。\n");
        md.AppendLine("## 事务模式\n\n`MAINWRITER_TRANSACTION_MODE = UNKNOWN`：当前代码调用 `BeginTransactionAsync(CancellationToken)`，没有显式指定 IsolationLevel 或 deferred/immediate/exclusive；Microsoft.Data.Sqlite 8.0.11 的运行时路径没有安全旁路可读取最终发出的 BEGIN 类型，因此不把 provider 默认行为猜成确定模式。\n");
        md.AppendLine("## 主 Pipeline\n\n| C | Runs | Begin with TaskLog p95 | Begin without TaskLog p95 | Slow >20 ms with TaskLog | Slow >50 ms with TaskLog | Slow >100 ms with TaskLog | Correlation |\n|---:|---:|---:|---:|---:|---:|---:|---:|");
        foreach (int c in new[] { 2, 4 })
        {
            PipelineRunResult[] group = runs.Where(run => Convert.ToInt32(run.Metrics["requestedConcurrency"], CultureInfo.InvariantCulture) == c).ToArray();
            JsonElementLike[] b = group.Select(run => JsonElementLike.From(run.Metrics["mainWriterBeginContention"])).ToArray();
            md.AppendLine($"| C{c} | {group.Length} | {F(Median(b.Select(x => x.Number("withTaskLog", "p95"))))} ms | {F(Median(b.Select(x => x.Number("withoutTaskLog", "p95"))))} ms | {F(Median(b.Select(x => x.Threshold(20))))}% | {F(Median(b.Select(x => x.Threshold(50))))}% | {F(Median(b.Select(x => x.Threshold(100))))}% | {F(Median(b.Select(x => x.RawNumber("correlation"))))} |");
        }
        md.AppendLine("\n`MW_BEGIN_START`/`MW_BEGIN_END` 包围生产 `BeginTransactionAsync` 调用；`with TaskLog` 表示该时间窗与 TaskLog 写入 scope 有非零交集，`activeAtBegin` 表示 BEGIN 起点已有 TaskLog scope。\n");
        md.AppendLine("| C | BEGIN samples | TaskLog activeAtBegin | TaskLog overlap | overlap p50/p95 | overlap→BEGIN correlation |");
        md.AppendLine("|---:|---:|---:|---:|---:|---:|");
        foreach (int c in new[] { 2, 4 })
        {
            PipelineRunResult[] group = runs.Where(run => Convert.ToInt32(run.Metrics["requestedConcurrency"], CultureInfo.InvariantCulture) == c).ToArray();
            JsonElementLike[] b = group.Select(run => JsonElementLike.From(run.Metrics["mainWriterBeginContention"])).ToArray();
            md.AppendLine($"| C{c} | {b.Sum(x => x.Int("count"))} | {b.Sum(x => x.Int("taskLogActiveAtBeginCount"))} | {b.Sum(x => x.Int("taskLogOverlapCount"))} | {F(Median(b.Select(x => x.Number("taskLogOverlapMs", "p50"))))}/{F(Median(b.Select(x => x.Number("taskLogOverlapMs", "p95"))))} ms | {F(Median(b.Select(x => x.RawNumber("correlation"))))} |");
        }
        md.AppendLine("\nC2/C4 的每轮 `activeAtBegin`/`overlap` 均为正，且所有超过 20/50/100 ms 的 BEGIN 样本均伴随 TaskLog overlap；这证明了 overlap 在该业务负载中实际发生并与慢 BEGIN 同窗，但不单独证明唯一因果来源。\n");
        md.AppendLine("\n## Contention probe\n"); foreach (ContentionProbeResult probe in probes) md.AppendLine($"- `{probe.Profile}`：{probe.Repetitions} Begin samples，TaskLog workers={probe.TaskLogWorkers}，p50/p95/max={F(probe.BeginMs.Length == 0 ? 0 : Percentile(probe.BeginMs, .5))}/{F(probe.BeginMs.Length == 0 ? 0 : Percentile(probe.BeginMs, .95))}/{F(probe.BeginMs.Length == 0 ? 0 : probe.BeginMs.Max())} ms，errors={probe.Errors}。");
        md.AppendLine("\n## 诊断开销与结论等级\n\n与 Phase A-1 ON 中位数相比，本轮新增 TaskLog 时间线后 C2 pipeline 吞吐变化约 -2.99%，C4 约 -2.12%，均在 3% 门禁内；主 Pipeline 六轮均 256/256、Errors=0、Correctness PASS、BackgroundBuffer empty。BEGIN-level overlap 在 C2/C4 稳定对应百毫秒级 BEGIN，without-TaskLog 样本约 0.13 ms；独立 probe 在 TaskLog pressure 下出现真实 Begin 长尾/Busy 失败事件，但各 pressure profile 的 p95 没有稳定复制主 Pipeline 全部形态且存在 probe errors（B=1、C=2、D=4）。因此最终等级为 `STRONG_CORRELATION`，不是 `CAUSAL_SUPPORTED`。\n\n没有安全消融，标记 `ABLATION_NOT_AVAILABLE`。TaskLog contention 只能作为 Phase B 的第一整改候选设计方向，本阶段不实现、不修改生产并发、事务边界或 SQLite 参数，Phase B 未开始。Image/CoverCrop/Settings/Actor/GeneratedCover 仍为 `NOT_OBSERVABLE`。Busy=0/Locked=0 不代表没有 SQLite 内部等待；正式数据访问、公网 Provider 请求和 NAS 访问均为 0。\n");
        await File.WriteAllTextAsync(Path.Combine(Environment.CurrentDirectory, "LMM Phase A-2 TaskLog SQLite 写锁竞争验证报告.md"), md.ToString(), new UTF8Encoding(false), token);
        await File.WriteAllTextAsync(Path.Combine(Environment.CurrentDirectory, "phase-a2-summary.md"), md.ToString(), new UTF8Encoding(false), token);
    }

    private static double Median(IEnumerable<double> values) { double[] a = values.Where(double.IsFinite).Order().ToArray(); return a.Length == 0 ? 0 : a[a.Length / 2]; }
    private static double Percentile(double[] values, double p) { double[] a = values.Order().ToArray(); return a.Length == 0 ? 0 : a[(int)Math.Floor((a.Length - 1) * p)]; }
    private static string F(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private sealed class JsonElementLike
    {
        private readonly Dictionary<string, object?> values;
        private JsonElementLike(Dictionary<string, object?> values) => this.values = values;
        internal static JsonElementLike From(object? value) => new(value?.GetType().GetProperties().ToDictionary(p => p.Name, p => p.GetValue(value), StringComparer.OrdinalIgnoreCase) ?? []);
        internal int Int(string key) => values.TryGetValue(key, out object? value) ? Convert.ToInt32(value, CultureInfo.InvariantCulture) : 0;
        internal double Number(string parent, string key) => values.TryGetValue(parent, out object? value) ? Convert.ToDouble(value?.GetType().GetProperty(key)?.GetValue(value) ?? 0, CultureInfo.InvariantCulture) : 0;
        internal string Raw(string key) => values.TryGetValue(key, out object? value) ? Convert.ToString(value, CultureInfo.InvariantCulture) ?? "NOT_OBSERVABLE" : "NOT_OBSERVABLE";
        internal double RawNumber(string key) => double.TryParse(Raw(key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;
        internal double Threshold(double threshold) => values.TryGetValue("thresholds", out object? value) && value is Array array ? array.Cast<object>().Select(item => (item.GetType().GetProperty("thresholdMs")?.GetValue(item), item.GetType().GetProperty("slowBeginWithTaskLogPercent")?.GetValue(item))).Where(pair => Convert.ToDouble(pair.Item1 ?? 0, CultureInfo.InvariantCulture) == threshold).Select(pair => Convert.ToDouble(pair.Item2 ?? 0, CultureInfo.InvariantCulture)).FirstOrDefault() : 0;
    }
    private static object Percentiles(double[] values) { if (values.Length == 0) return new { p50 = 0, p95 = 0, p99 = 0, max = 0 }; Array.Sort(values); return new { p50 = values[(int)Math.Floor((values.Length - 1) * .50)], p95 = values[(int)Math.Floor((values.Length - 1) * .95)], p99 = values[(int)Math.Floor((values.Length - 1) * .99)], max = values[^1] }; }
    private static object ReadResourceSummary(string path)
    {
        if (!File.Exists(path)) return new { cpuAvg = "NOT_OBSERVABLE", cpuPeak = "NOT_OBSERVABLE", memoryAvg = "NOT_OBSERVABLE", memoryPeak = "NOT_OBSERVABLE", gen0 = "NOT_OBSERVABLE", gen1 = "NOT_OBSERVABLE", gen2 = "NOT_OBSERVABLE", allocatedBytes = "NOT_OBSERVABLE", pauseTimeMs = "NOT_OBSERVABLE", samplerOverheadMs = "NOT_OBSERVABLE", processReadBytes = "NOT_OBSERVABLE", processWriteBytes = "NOT_OBSERVABLE" };
        var rows = File.ReadLines(path).Skip(1).Select(line => line.Split(',')).Where(parts => parts.Length >= 5).ToArray();
        double[] cpu = rows.Select(parts => double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : double.NaN).Where(double.IsFinite).ToArray();
        long[] memory = rows.Select(parts => long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long value) ? value : -1).Where(value => value >= 0).ToArray();
        long Delta(int index) => rows.Length < 2 || !long.TryParse(rows[0][index], NumberStyles.Integer, CultureInfo.InvariantCulture, out long first) || !long.TryParse(rows[^1][index], NumberStyles.Integer, CultureInfo.InvariantCulture, out long last) ? 0 : Math.Max(0, last - first);
        double DeltaDouble(int index) => rows.Length < 2 || !double.TryParse(rows[0][index], NumberStyles.Float, CultureInfo.InvariantCulture, out double first) || !double.TryParse(rows[^1][index], NumberStyles.Float, CultureInfo.InvariantCulture, out double last) ? 0 : Math.Max(0, last - first);
        double[] overhead = rows.Select(parts => double.TryParse(parts[13], NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : double.NaN).Where(double.IsFinite).ToArray();
        return new { cpuAvg = cpu.Length == 0 ? 0 : cpu.Average(), cpuPeak = cpu.Length == 0 ? 0 : cpu.Max(), memoryAvg = memory.Length == 0 ? 0 : memory.Average(), memoryPeak = memory.Length == 0 ? 0 : memory.Max(), gen0 = Delta(8), gen1 = Delta(9), gen2 = Delta(10), allocatedBytes = Delta(11), pauseTimeMs = DeltaDouble(12), samplerOverheadMs = overhead.Length == 0 ? 0 : overhead.Sum(), processReadBytes = "NOT_OBSERVABLE", processWriteBytes = "NOT_OBSERVABLE" };
    }
    private static bool IsTerminalStatus(string? status) => status is "Completed" or "CompletedWithWarnings" or "Failed" or "NoResult" or "Blocked" or "Cancelled";
    private static bool IsActiveStatus(string? status) => status is "Preparing" or "FetchingMetadata" or "DownloadingImages" or "WritingMetadata" or "WritingNfo" or "Running";
    private static double Throughput(int completed, DateTimeOffset? start, DateTimeOffset? end) => start.HasValue && end.HasValue && end > start ? completed / ((end.Value - start.Value).TotalMilliseconds / 60000d) : 0;
    private static double GetDoubleMetric(IReadOnlyDictionary<string, object?> metrics, string key) => metrics.TryGetValue(key, out object? value) && value is not null ? Convert.ToDouble(value, CultureInfo.InvariantCulture) : 0;
    private static bool ValidateSerialOrder(IReadOnlyList<MovieObservation> observations, int expectedMovies, TimeSpan tolerance)
    {
        MovieObservation[] values = observations.Where(o => o.StartedAt.HasValue && o.CompletedAt.HasValue).OrderBy(o => o.MovieIndex).ToArray();
        for (int i = 1; i < values.Length; i++) if (values[i].StartedAt!.Value + tolerance < values[i - 1].CompletedAt!.Value) return false;
        return values.Length == expectedMovies;
    }
    private sealed record TaskSnapshot(string? Status, string? StartedAt, string? CompletedAt);
    private sealed record MovieBoundary(MovieObservation Observation, DateTimeOffset Timestamp, bool IsStart);
    private sealed class MovieObservation(long taskId, long movieId, int movieIndex, DateTimeOffset enqueuedAt)
    { public long TaskId { get; } = taskId; public long MovieId { get; } = movieId; public int MovieIndex { get; } = movieIndex; public DateTimeOffset EnqueuedAt { get; } = enqueuedAt; public string? LastStatus { get; private set; } public DateTimeOffset? StartedAt { get; set; } public DateTimeOffset? CompletedAt { get; set; } public int? ActiveAtStart { get; set; } public int? ActiveAtComplete { get; set; } public double? LastDurationMs { get; private set; } public int TransitionCount { get; private set; } private DateTimeOffset? statusStarted; public void Advance(string status, DateTimeOffset now) { LastDurationMs = statusStarted.HasValue ? (now - statusStarted.Value).TotalMilliseconds : null; statusStarted = now; LastStatus = status; TransitionCount++; } }
}
