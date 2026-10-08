using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace LocalMediaManager.PerformanceHarness;

public sealed class ResourceSampler : IAsyncDisposable
{
    private readonly Process process = Process.GetCurrentProcess();
    private readonly StreamWriter writer;
    private readonly CancellationTokenSource stop = new();
    private readonly Task loop;
    private readonly int intervalMs;
    private int disposed;
    private DateTimeOffset previousAt;
    private TimeSpan previousCpu;

    public ResourceSampler(string path, int intervalMs = 1000)
    {
        this.intervalMs = Math.Clamp(intervalMs, 100, 5000);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        writer = new StreamWriter(path, append: false, new UTF8Encoding(false)) { AutoFlush = true };
        writer.WriteLine("timestamp,processCpuPercent,workingSetBytes,gcMemoryBytes,threadCount,totalCpuPercent,processReadBytes,processWriteBytes,gen0Collections,gen1Collections,gen2Collections,allocatedBytes,totalPauseTimeMs,samplerOverheadMs");
        process.Refresh();
        previousAt = DateTimeOffset.UtcNow;
        previousCpu = process.TotalProcessorTime;
        loop = SampleLoopAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        stop.Cancel();
        try { await loop.ConfigureAwait(false); } catch (OperationCanceledException) { }
        writer.Dispose();
        process.Dispose();
        stop.Dispose();
    }

    private async Task SampleLoopAsync()
    {
        await SampleOnceAsync().ConfigureAwait(false);
        while (!stop.IsCancellationRequested)
        {
            try { await Task.Delay(intervalMs, stop.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            await SampleOnceAsync().ConfigureAwait(false);
        }
        await SampleOnceAsync().ConfigureAwait(false);
    }

    private Task SampleOnceAsync()
    {
        process.Refresh();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        TimeSpan cpu = process.TotalProcessorTime;
        double elapsedMs = Math.Max(1, (now - previousAt).TotalMilliseconds);
        double processCpu = Math.Max(0, (cpu - previousCpu).TotalMilliseconds / elapsedMs / Environment.ProcessorCount * 100);
        Stopwatch overhead = Stopwatch.StartNew();
        string totalCpu = "NOT_OBSERVABLE";
        string readBytes = "NOT_OBSERVABLE";
        string writeBytes = "NOT_OBSERVABLE";
        previousAt = now;
        previousCpu = cpu;
        string line = string.Join(',',
            now.ToString("O", CultureInfo.InvariantCulture),
            processCpu.ToString("F3", CultureInfo.InvariantCulture),
            process.WorkingSet64.ToString(CultureInfo.InvariantCulture),
            GC.GetTotalMemory(forceFullCollection: false).ToString(CultureInfo.InvariantCulture),
            process.Threads.Count.ToString(CultureInfo.InvariantCulture),
            totalCpu,
            readBytes,
            writeBytes,
            GC.CollectionCount(0).ToString(CultureInfo.InvariantCulture),
            GC.CollectionCount(1).ToString(CultureInfo.InvariantCulture),
            GC.CollectionCount(2).ToString(CultureInfo.InvariantCulture),
            GC.GetTotalAllocatedBytes(false).ToString(CultureInfo.InvariantCulture),
            GC.GetTotalPauseDuration().TotalMilliseconds.ToString("F3", CultureInfo.InvariantCulture),
            overhead.Elapsed.TotalMilliseconds.ToString("F3", CultureInfo.InvariantCulture));
        writer.WriteLine(line);
        return Task.CompletedTask;
    }
}
