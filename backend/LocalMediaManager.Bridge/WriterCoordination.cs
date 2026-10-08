using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

internal enum WriterLane { MainWriter, TaskLog }

internal sealed record WriterCoordinatorSnapshot(
    int MainWriterWaitCount,
    int TaskLogWaitCount,
    double MainWriterWaitP95Ms,
    double TaskLogWaitP95Ms,
    int QueueDepthMax,
    bool StarvationObserved);

internal interface IWriterCoordinator
{
    ValueTask<IAsyncDisposable> EnterAsync(WriterLane lane, CancellationToken token);
    WriterCoordinatorSnapshot Snapshot();
}

/// <summary>Harness-only two-lane writer gate. MainWriter requests have priority over queued TaskLog requests.</summary>
internal sealed class PriorityWriterCoordinator : IWriterCoordinator
{
    private sealed class Request(WriterLane lane)
    {
        internal readonly WriterLane Lane = lane;
        internal readonly TaskCompletionSource<WriterLease> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal CancellationTokenRegistration Cancellation;
        internal bool Cancelled;
    }

    private readonly object sync = new();
    private readonly LinkedList<Request> pending = [];
    private readonly AsyncLocal<int> depth = new();
    private bool held;
    private int mainWaiters;
    private int queueMax;
    private int mainWaitCount;
    private int taskLogWaitCount;
    private readonly ConcurrentBag<double> mainWaits = [];
    private readonly ConcurrentBag<double> taskLogWaits = [];

    public ValueTask<IAsyncDisposable> EnterAsync(WriterLane lane, CancellationToken token)
    {
        if (depth.Value > 0)
        {
            depth.Value++;
            return ValueTask.FromResult<IAsyncDisposable>(new WriterLease(this, reentrant: true));
        }
        Request request = new(lane);
        Stopwatch timer = Stopwatch.StartNew();
        lock (sync)
        {
            if (!held && (lane == WriterLane.MainWriter || mainWaiters == 0))
            {
                held = true;
                depth.Value = 1;
                IAsyncDisposable lease = new WriterLease(this, reentrant: false);
                return ValueTask.FromResult(lease);
            }
            pending.AddLast(request);
            if (lane == WriterLane.MainWriter) { mainWaiters++; mainWaitCount++; }
            else taskLogWaitCount++;
            queueMax = Math.Max(queueMax, pending.Count);
        }
        request.Cancellation = token.Register(() => Cancel(request));
        return AwaitRequestAsync(request, timer, lane, token);
    }

    private async ValueTask<IAsyncDisposable> AwaitRequestAsync(Request request, Stopwatch timer, WriterLane lane, CancellationToken token)
    {
        WriterLease lease = await request.Completion.Task.WaitAsync(token).ConfigureAwait(false);
        request.Cancellation.Dispose();
        double wait = timer.Elapsed.TotalMilliseconds;
        if (lane == WriterLane.MainWriter) mainWaits.Add(wait); else taskLogWaits.Add(wait);
        depth.Value = 1;
        return lease;
    }

    private void Cancel(Request request)
    {
        lock (sync)
        {
            if (request.Cancelled) return;
            request.Cancelled = true;
            LinkedListNode<Request>? node = pending.Find(request);
            if (node is not null) pending.Remove(node);
            if (request.Lane == WriterLane.MainWriter) mainWaiters = Math.Max(0, mainWaiters - 1);
            request.Completion.TrySetCanceled();
            GrantNextLocked();
        }
    }

    private void Release(bool reentrant)
    {
        if (reentrant)
        {
            depth.Value = Math.Max(0, depth.Value - 1);
            return;
        }
        lock (sync)
        {
            depth.Value = 0;
            held = false;
            GrantNextLocked();
        }
    }

    private void GrantNextLocked()
    {
        if (held) return;
        LinkedListNode<Request>? selected = pending.First;
        while (selected is not null && selected.Value.Cancelled) selected = selected.Next;
        LinkedListNode<Request>? main = pending.First;
        while (main is not null && (main.Value.Cancelled || main.Value.Lane != WriterLane.MainWriter)) main = main.Next;
        selected = main ?? selected;
        if (selected is null) return;
        Request request = selected.Value;
        pending.Remove(selected);
        if (request.Lane == WriterLane.MainWriter) mainWaiters = Math.Max(0, mainWaiters - 1);
        held = true;
        request.Completion.TrySetResult(new WriterLease(this, reentrant: false));
    }

    public WriterCoordinatorSnapshot Snapshot() => new(
        mainWaitCount,
        taskLogWaitCount,
        Percentile(mainWaits, .95),
        Percentile(taskLogWaits, .95),
        queueMax,
        false);

    private static double Percentile(IEnumerable<double> values, double p)
    {
        double[] sorted = values.Order().ToArray();
        return sorted.Length == 0 ? 0 : sorted[(int)Math.Floor((sorted.Length - 1) * p)];
    }

    private sealed class WriterLease(PriorityWriterCoordinator owner, bool reentrant) : IAsyncDisposable
    {
        private int disposed;
        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0) owner.Release(reentrant);
            return ValueTask.CompletedTask;
        }
    }
}

internal sealed record TaskLogEntry(long Sequence, long TaskId, string Level, string Message, long SubmittedTicks);

internal sealed record TaskLogWriterSnapshot(
    long Submitted,
    long Enqueued,
    long Persisted,
    long PendingAtShutdown,
    long Lost,
    long Errors,
    long Transactions,
    int QueueDepthMax,
    double QueueDepthAverage,
    double FlushBatchAverage,
    int FlushBatchMax,
    double VisibilityP50Ms,
    double VisibilityP95Ms,
    double VisibilityP99Ms,
    double VisibilityMaxMs,
    double WaitP95Ms);

internal interface ITaskLogSink
{
    Task WriteAsync(TaskLogEntry entry, CancellationToken token);
    Task FlushAsync(CancellationToken token);
    Task CancelAsync();
    TaskLogWriterSnapshot Snapshot();
}

internal sealed class TaskLogMetrics
{
    private long submitted, enqueued, persisted, pendingAtShutdown, lost, errors, transactions;
    private int queueDepth, queueDepthMax;
    private long queueDepthSamples, queueDepthSum;
    private readonly ConcurrentBag<double> visibility = [];
    private readonly ConcurrentBag<double> waits = [];
    private readonly ConcurrentBag<int> batches = [];
    internal void Submitted() => Interlocked.Increment(ref submitted);
    internal void Enqueued(int depth) { Interlocked.Increment(ref enqueued); Interlocked.Increment(ref queueDepthSamples); Interlocked.Add(ref queueDepthSum, depth); UpdateMax(ref queueDepthMax, depth); }
    internal void QueueDelta(int delta) { int value = Interlocked.Add(ref queueDepth, delta); Interlocked.Increment(ref queueDepthSamples); Interlocked.Add(ref queueDepthSum, value); UpdateMax(ref queueDepthMax, value); }
    internal void Persisted(long submittedTicks) { Interlocked.Increment(ref persisted); visibility.Add(Stopwatch.GetElapsedTime(submittedTicks).TotalMilliseconds); }
    internal void Lost(long count = 1) => Interlocked.Add(ref lost, count);
    internal void Error() => Interlocked.Increment(ref errors);
    internal void Transaction(int batchSize) { Interlocked.Increment(ref transactions); batches.Add(batchSize); }
    internal void Wait(double ms) => waits.Add(ms);
    internal void PendingAtShutdown(long count) => Interlocked.Exchange(ref pendingAtShutdown, count);
    internal TaskLogWriterSnapshot Snapshot() => new(submitted, enqueued, persisted, pendingAtShutdown, lost, errors, transactions,
        queueDepthMax, queueDepthSamples == 0 ? 0 : (double)queueDepthSum / queueDepthSamples,
        batches.IsEmpty ? 0 : batches.Average(), batches.IsEmpty ? 0 : batches.Max(), Percentile(visibility, .5), Percentile(visibility, .95), Percentile(visibility, .99), visibility.IsEmpty ? 0 : visibility.Max(), Percentile(waits, .95));
    private static void UpdateMax(ref int target, int value) { int current; do { current = Volatile.Read(ref target); if (value <= current) return; } while (Interlocked.CompareExchange(ref target, value, current) != current); }
    private static double Percentile(IEnumerable<double> values, double p) { double[] sorted = values.Order().ToArray(); return sorted.Length == 0 ? 0 : sorted[(int)Math.Floor((sorted.Length - 1) * p)]; }
}

internal class SqliteTaskLogSink : ITaskLogSink
{
    private readonly string databasePath;
    private readonly IWriterCoordinator? coordinator;
    private readonly bool explicitTransaction;
    protected readonly TaskLogMetrics metrics = new();
    private long sequence;
    internal SqliteTaskLogSink(string databasePath, IWriterCoordinator? coordinator = null, bool explicitTransaction = false) { this.databasePath = databasePath; this.coordinator = coordinator; this.explicitTransaction = explicitTransaction; }
    public virtual async Task WriteAsync(TaskLogEntry entry, CancellationToken token)
    {
        metrics.Submitted();
        metrics.Enqueued(0);
        try { await PersistBatchAsync([entry], token).ConfigureAwait(false); }
        catch { metrics.Lost(); metrics.Error(); throw; }
    }
    internal TaskLogEntry Create(long taskId, string level, string message) => new(Interlocked.Increment(ref sequence), taskId, level, message, Stopwatch.GetTimestamp());
    public virtual Task FlushAsync(CancellationToken token) => Task.CompletedTask;
    public virtual Task CancelAsync() => Task.CompletedTask;
    public TaskLogWriterSnapshot Snapshot() => metrics.Snapshot();
    protected async Task PersistBatchAsync(IReadOnlyList<TaskLogEntry> batch, CancellationToken token)
    {
        IAsyncDisposable? lease = null;
        Stopwatch wait = Stopwatch.StartNew();
        try
        {
            if (coordinator is not null) lease = await coordinator.EnterAsync(WriterLane.TaskLog, token).ConfigureAwait(false);
            if (coordinator is not null) metrics.Wait(wait.Elapsed.TotalMilliseconds);
            using WriterDiagnostics.Scope writerScope = WriterDiagnostics.BeginScope("TaskLog", $"task-{batch[0].TaskId}", "TaskLogs");
            await SqliteBusyRetry.ExecuteAsync(async retryToken =>
            {
                await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadWrite, Cache = SqliteCacheMode.Private }.ToString());
                await connection.OpenAsync(retryToken).ConfigureAwait(false);
                await SqlitePriority.ConfigureConnectionAsync(connection, SqliteOpenMode.ReadWrite, retryToken).ConfigureAwait(false);
                SqliteTransaction? transaction = explicitTransaction ? (SqliteTransaction)await connection.BeginTransactionAsync(retryToken).ConfigureAwait(false) : null;
                try
                {
                    foreach (TaskLogEntry entry in batch)
                    {
                        await using SqliteCommand command = connection.CreateCommand();
                        command.Transaction = transaction;
                        command.CommandText = "INSERT INTO TaskLogs(TaskId,Level,Message,CreatedAt) VALUES($task,$level,$message,$at)";
                        command.Parameters.AddWithValue("$task", entry.TaskId); command.Parameters.AddWithValue("$level", entry.Level); command.Parameters.AddWithValue("$message", entry.Message); command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
                        SqliteLockDiagnostics.RecordWrite("TaskLogService", "TaskLogs");
                        try { await command.ExecuteNonQueryAsync(retryToken).ConfigureAwait(false); }
                        catch (Exception error) { SqliteLockDiagnostics.ObserveException(error, "task log", worker: "TaskLogService"); throw; }
                    }
                    if (transaction is not null) await transaction.CommitAsync(retryToken).ConfigureAwait(false);
                    metrics.Transaction(batch.Count);
                    foreach (TaskLogEntry entry in batch) metrics.Persisted(entry.SubmittedTicks);
                }
                catch { if (transaction is not null) try { await transaction.RollbackAsync(CancellationToken.None); } catch { } throw; }
                finally { transaction?.Dispose(); }
            }, token).ConfigureAwait(false);
        }
        finally { if (lease is not null) await lease.DisposeAsync().ConfigureAwait(false); }
    }
}

internal sealed class QueuedTaskLogSink : SqliteTaskLogSink
{
    private readonly Channel<TaskLogEntry> channel;
    private readonly CancellationTokenSource stop = new();
    private readonly Task worker;
    private readonly int batchSize;
    private readonly int batchWindowMs;
    private int queueCount;
    internal QueuedTaskLogSink(string databasePath, int capacity, int batchSize, int batchWindowMs, bool coalesce, IWriterCoordinator? coordinator = null)
        : base(databasePath, coordinator, explicitTransaction: coalesce)
    {
        this.batchSize = Math.Max(1, coalesce ? batchSize : 1); this.batchWindowMs = Math.Max(0, coalesce ? batchWindowMs : 0);
        channel = Channel.CreateBounded<TaskLogEntry>(new BoundedChannelOptions(Math.Max(1, capacity)) { SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait });
        worker = Task.Run(ConsumeAsync);
    }
    public override async Task WriteAsync(TaskLogEntry entry, CancellationToken token)
    {
        try
        {
            metrics.Submitted();
            await channel.Writer.WriteAsync(entry, token).ConfigureAwait(false);
            int depth = Interlocked.Increment(ref queueCount); metrics.Enqueued(depth); metrics.QueueDelta(1);
        }
        catch { metrics.Lost(); throw; }
    }
    private async Task ConsumeAsync()
    {
        try
        {
            while (await channel.Reader.WaitToReadAsync(stop.Token).ConfigureAwait(false))
            {
                List<TaskLogEntry> batch = [];
                if (channel.Reader.TryRead(out TaskLogEntry? first)) { Interlocked.Decrement(ref queueCount); metrics.QueueDelta(-1); batch.Add(first); }
                if (batchWindowMs > 0) await Task.Delay(batchWindowMs, stop.Token).ConfigureAwait(false);
                while (batch.Count < batchSize && channel.Reader.TryRead(out TaskLogEntry? next)) { Interlocked.Decrement(ref queueCount); metrics.QueueDelta(-1); batch.Add(next); }
                if (batch.Count == 0) continue;
                try { await PersistBatchAsync(batch, stop.Token).ConfigureAwait(false); }
                catch { metrics.Error(); metrics.Lost(batch.Count); }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally { metricsHackPending(Math.Max(0, Volatile.Read(ref queueCount))); }
    }
    public override async Task FlushAsync(CancellationToken token)
    {
        channel.Writer.TryComplete();
        await worker.WaitAsync(token).ConfigureAwait(false);
    }
    public override async Task CancelAsync()
    {
        channel.Writer.TryComplete(); stop.Cancel(); try { await worker.ConfigureAwait(false); } catch { }
        metricsHackPending(Math.Max(0, Volatile.Read(ref queueCount)));
    }
    private void metricsHackPending(int count) => metrics.PendingAtShutdown(count);
}

internal static class TaskLogSinkFactory
{
    internal static (TaskLogService Service, ITaskLogSink Sink) Create(string databasePath, string arm, IWriterCoordinator? coordinator)
    {
        ITaskLogSink sink = arm switch
        {
            "B_SHARED_WRITE_COORDINATOR" => new SqliteTaskLogSink(databasePath, coordinator),
            "C_TASKLOG_BUFFERED_SINGLE_WRITER" => new QueuedTaskLogSink(databasePath, 64, 1, 0, false),
            "D_TASKLOG_COALESCED_BATCH" => new QueuedTaskLogSink(databasePath, 64, 16, 10, true),
            _ => new SqliteTaskLogSink(databasePath),
        };
        return (TaskLogService.CreateForHarness(databasePath, sink), sink);
    }
}
