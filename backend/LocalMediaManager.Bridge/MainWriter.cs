using System.Diagnostics;

namespace LocalMediaManager.Bridge;

/// <summary>Serializes background writes that are ready to be committed to the main database.</summary>
public sealed class MainWriter
{
    internal static Action<string>? TestEventSink { get; set; }
    internal static bool DiagnosticsEnabled { get; set; }
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly IWriterCoordinator? coordinator;
    private int waitingWriters;
    private int waitingWritersMax;
    private long nextOperationId;

    public MainWriter() { }
    internal MainWriter(IWriterCoordinator coordinator) { this.coordinator = coordinator; }

    public async Task<T> ExecuteBackgroundAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken token, string? operationId = null)
    {
        if (!DiagnosticsEnabled)
        {
            await SqlitePriority.WaitForBackgroundTurnAsync(token);
            bool waitedForGate = !gate.Wait(0);
            if (waitedForGate) await gate.WaitAsync(token);
            try
            {
                if (waitedForGate) await SqlitePriority.WaitForBackgroundTurnAsync(token);
                IAsyncDisposable? lease = coordinator is null ? null : await coordinator.EnterAsync(WriterLane.MainWriter, token);
                try { return await operation(token); }
                finally { if (lease is not null) await lease.DisposeAsync(); }
            }
            finally { gate.Release(); }
        }
        string id = operationId ?? $"mainwriter-{Interlocked.Increment(ref nextOperationId)}";
        Stopwatch waitTimer = Stopwatch.StartNew();
        int current = Interlocked.Increment(ref waitingWriters);
        int max = UpdateMax(current);
        Emit("MAINWRITER_ENQUEUE", id, queueDepthCurrent: current, queueDepthMax: max);
        Emit("MAINWRITER_WAIT_START", id, queueDepthCurrent: current, queueDepthMax: max);
        bool entered = false;
        Stopwatch? transactionTimer = null;
        WriterDiagnostics.Scope? writerScope = null;
        await SqlitePriority.WaitForBackgroundTurnAsync(token);
        try
        {
            await gate.WaitAsync(token);
            entered = true;
            current = Interlocked.Decrement(ref waitingWriters);
            Emit("MAINWRITER_ENTER", id,
                waitDurationMs: waitTimer.Elapsed.TotalMilliseconds, queueDepthCurrent: current,
                queueDepthMax: Volatile.Read(ref waitingWritersMax));
            // A foreground request may have arrived while the worker was waiting
            // for the gate. Re-check before opening a write transaction.
            await SqlitePriority.WaitForBackgroundTurnAsync(token);
            transactionTimer = Stopwatch.StartNew();
            IAsyncDisposable? coordinatorLease = coordinator is null ? null : await coordinator.EnterAsync(WriterLane.MainWriter, token);
            writerScope = WriterDiagnostics.BeginScope("MainWriter", id, "MetadataWrite");
            try
            {
                Emit("MAINWRITER_TX_START", id, queueDepthCurrent: current,
                    queueDepthMax: Volatile.Read(ref waitingWritersMax));
                T result = await operation(token);
                long txEndTicks = Stopwatch.GetTimestamp();
                WriterDiagnostics.OverlapSnapshot overlap = writerScope is null
                    ? WriterDiagnostics.OverlapSnapshot.Empty
                    : WriterDiagnostics.SnapshotOverlap(writerScope.ScopeId, writerScope.StartTicks, txEndTicks);
                Emit("MAINWRITER_TX_END", id,
                    transactionDurationMs: transactionTimer.Elapsed.TotalMilliseconds,
                    queueDepthCurrent: current, queueDepthMax: Volatile.Read(ref waitingWritersMax),
                    overlappingWriterCount: overlap.Count, overlappingWriterTypes: overlap.Types,
                    overlapDurationMs: overlap.DurationMs);
                return result;
            }
            finally { if (coordinatorLease is not null) await coordinatorLease.DisposeAsync(); }
        }
        finally
        {
            if (entered) gate.Release();
            if (!entered) Interlocked.Decrement(ref waitingWriters);
            writerScope?.Dispose();
            Emit("MAINWRITER_EXIT", id,
                waitDurationMs: waitTimer.Elapsed.TotalMilliseconds,
                transactionDurationMs: transactionTimer?.Elapsed.TotalMilliseconds,
                totalDurationMs: waitTimer.Elapsed.TotalMilliseconds,
                queueDepthCurrent: Volatile.Read(ref waitingWriters), queueDepthMax: Volatile.Read(ref waitingWritersMax));
        }
    }

    public async Task ExecuteBackgroundAsync(Func<CancellationToken, Task> operation, CancellationToken token, string? operationId = null)
        => await ExecuteBackgroundAsync(async ct => { await operation(ct); return true; }, token, operationId);

    private int UpdateMax(int current)
    {
        while (true)
        {
            int observed = Volatile.Read(ref waitingWritersMax);
            if (current <= observed) return observed;
            if (Interlocked.CompareExchange(ref waitingWritersMax, current, observed) == observed) return current;
        }
    }

    private static void Emit(string eventName, string operationId,
        double? waitDurationMs = null, double? transactionDurationMs = null, double? totalDurationMs = null,
        int? queueDepthCurrent = null, int? queueDepthMax = null,
        int? overlappingWriterCount = null, string? overlappingWriterTypes = null, double? overlapDurationMs = null)
    {
        if (!DiagnosticsEnabled) return;
        static string Number(double? value) => value?.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) ?? "-";
        string line = $"{eventName} operationId={operationId.Replace(' ', '_')} waitDurationMs={Number(waitDurationMs)} transactionDurationMs={Number(transactionDurationMs)} totalDurationMs={Number(totalDurationMs)} queueDepthCurrent={queueDepthCurrent?.ToString() ?? "-"} queueDepthMax={queueDepthMax?.ToString() ?? "-"} overlappingWriterCount={overlappingWriterCount?.ToString() ?? "-"} overlappingWriterTypes={overlappingWriterTypes ?? "-"} overlapDurationMs={Number(overlapDurationMs)}";
        try { TestEventSink?.Invoke(line); } catch { /* diagnostics must never affect the write path */ }
    }
}
