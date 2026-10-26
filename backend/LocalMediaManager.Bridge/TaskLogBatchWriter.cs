using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

internal sealed record TaskLogBatchWriterOptions(int Capacity, int MaxBatchSize, int MaxWaitMs)
{
    internal static TaskLogBatchWriterOptions ProductionM { get; } = new(128, 8, 5);
    internal static TaskLogBatchWriterOptions S { get; } = new(128, 4, 2);
    internal static TaskLogBatchWriterOptions M { get; } = new(128, 8, 5);
    internal static TaskLogBatchWriterOptions L { get; } = new(128, 16, 10);
}

internal sealed record TaskLogBatchWriterSnapshot(
    long Submitted,
    long Accepted,
    long Persisted,
    long Lost,
    long Errors,
    long Transactions,
    long Retries,
    long PendingAtShutdown,
    int QueueDepthMax,
    double QueueDepthAverage,
    double BatchAverage,
    int BatchMax,
    double VisibilityP50Ms,
    double VisibilityP95Ms,
    double VisibilityP99Ms,
    double VisibilityMaxMs,
    double TransactionP95Ms,
    bool ShutdownDrainPass);

internal sealed class TaskLogBatchWriter : IAsyncDisposable
{
    private sealed class Pending
    {
        internal required long Sequence { get; init; }
        internal required long TaskId { get; init; }
        internal required string Level { get; init; }
        internal required string Message { get; init; }
        internal required string CreatedAt { get; init; }
        internal required long SubmittedTicks { get; init; }
        internal required bool AwaitPersistence { get; init; }
        internal readonly TaskCompletionSource<bool> Ack = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly string databasePath;
    private readonly TaskLogBatchWriterOptions options;
    private readonly Channel<Pending> channel;
    private readonly CancellationTokenSource stop = new();
    private readonly Task worker;
    private readonly object stateLock = new();
    private readonly ConcurrentBag<double> visibility = [];
    private readonly ConcurrentBag<double> transactions = [];
    private readonly ConcurrentBag<int> batches = [];
    private long submitted;
    private long accepted;
    private long persisted;
    private long lost;
    private long errors;
    private long transactionCount;
    private long retries;
    private long pendingAtShutdown;
    private int queueDepth;
    private int queueDepthMax;
    private long queueDepthSamples;
    private long queueDepthSum;
    private bool accepting = true;
    private bool drained;

    internal TaskLogBatchWriter(string databasePath, TaskLogBatchWriterOptions? options = null)
    {
        this.databasePath = databasePath;
        this.options = options ?? TaskLogBatchWriterOptions.ProductionM;
        channel = Channel.CreateBounded<Pending>(new BoundedChannelOptions(Math.Max(1, this.options.Capacity))
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
        });
        worker = Task.Run(ConsumeAsync);
    }

    internal Task WriteAsync(long sequence, long taskId, string level, string message, CancellationToken token) =>
        WriteCoreAsync(sequence, taskId, level, message, token, awaitPersistence: true);

    // Accept a log entry into the same bounded writer without making the
    // foreground API wait for the TaskLogs transaction to commit.  The writer
    // still applies backpressure at its bounded channel and ShutdownAsync
    // drains accepted entries, so this is not an unbounded fire-and-forget
    // queue and does not change persistence ordering.
    internal Task EnqueueAsync(long sequence, long taskId, string level, string message, CancellationToken token) =>
        WriteCoreAsync(sequence, taskId, level, message, token, awaitPersistence: false);

    private async Task WriteCoreAsync(long sequence, long taskId, string level, string message, CancellationToken token, bool awaitPersistence)
    {
        Interlocked.Increment(ref submitted);
        Pending pending = new()
        {
            Sequence = sequence,
            TaskId = taskId,
            Level = level,
            Message = message,
            CreatedAt = DateTimeOffset.UtcNow.ToString("O"),
            SubmittedTicks = Stopwatch.GetTimestamp(),
            AwaitPersistence = awaitPersistence,
        };
        WriterDiagnostics.EmitEvent("TASKLOG_ENQUEUE", $"task-{taskId}", ("taskId", taskId), ("sequence", sequence));
        while (true)
        {
            token.ThrowIfCancellationRequested();
            lock (stateLock)
            {
                if (!accepting) throw new ObjectDisposedException(nameof(TaskLogBatchWriter));
            }
            if (!await channel.Writer.WaitToWriteAsync(token).ConfigureAwait(false))
                throw new ObjectDisposedException(nameof(TaskLogBatchWriter));
            if (!channel.Writer.TryWrite(pending)) continue;
            long depth = Interlocked.Increment(ref queueDepth);
            Interlocked.Increment(ref accepted);
            // The channel itself is bounded; concurrent reader/writer accounting can
            // briefly observe an ordering overshoot, so diagnostics report the
            // configured bounded capacity rather than a transient counter race.
            SampleQueue(Math.Min(depth, Math.Max(1, options.Capacity)));
            break;
        }
        // Once accepted, the caller cancellation token cannot retract the entry.
        if (awaitPersistence) await pending.Ack.Task.ConfigureAwait(false);
    }

    internal async Task ShutdownAsync(CancellationToken token = default)
    {
        lock (stateLock)
        {
            if (!accepting && drained) return;
            accepting = false;
            channel.Writer.TryComplete();
        }
        await worker.WaitAsync(token).ConfigureAwait(false);
        drained = true;
        pendingAtShutdown = Math.Max(0, Volatile.Read(ref queueDepth));
    }

    public async ValueTask DisposeAsync()
    {
        try { await ShutdownAsync().ConfigureAwait(false); }
        catch { stop.Cancel(); try { await worker.ConfigureAwait(false); } catch { } }
        stop.Dispose();
    }

    internal TaskLogBatchWriterSnapshot Snapshot() => new(
        Volatile.Read(ref submitted), Volatile.Read(ref accepted), Volatile.Read(ref persisted),
        Volatile.Read(ref lost), Volatile.Read(ref errors), Volatile.Read(ref transactionCount),
        Volatile.Read(ref retries), Volatile.Read(ref pendingAtShutdown), Volatile.Read(ref queueDepthMax),
        Volatile.Read(ref queueDepthSamples) == 0 ? 0 : (double)Volatile.Read(ref queueDepthSum) / Volatile.Read(ref queueDepthSamples),
        batches.IsEmpty ? 0 : batches.Average(), batches.IsEmpty ? 0 : batches.Max(),
        Percentile(visibility, .5), Percentile(visibility, .95), Percentile(visibility, .99), visibility.IsEmpty ? 0 : visibility.Max(),
        Percentile(transactions, .95), drained && Volatile.Read(ref pendingAtShutdown) == 0 && Volatile.Read(ref lost) == 0);

    private async Task ConsumeAsync()
    {
        try
        {
            while (await channel.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                List<Pending> batch = [];
                if (channel.Reader.TryRead(out Pending? first)) Take(first, batch);
                if (batch.Count == 0) continue;
                Stopwatch window = Stopwatch.StartNew();
                while (batch.Count < Math.Max(1, options.MaxBatchSize) && window.ElapsedMilliseconds < Math.Max(0, options.MaxWaitMs))
                {
                    if (channel.Reader.TryRead(out Pending? next)) { Take(next, batch); continue; }
                    await Task.Delay(1).ConfigureAwait(false);
                }
                while (batch.Count < Math.Max(1, options.MaxBatchSize) && channel.Reader.TryRead(out Pending? trailing)) Take(trailing, batch);
                batch.Sort((a, b) => a.Sequence.CompareTo(b.Sequence));
                await PersistBatchAsync(batch).ConfigureAwait(false);
            }
        }
        catch (Exception error)
        {
            while (channel.Reader.TryRead(out Pending? pending))
            {
                Interlocked.Decrement(ref queueDepth);
                if (pending.AwaitPersistence) pending.Ack.TrySetException(error);
                Interlocked.Increment(ref lost);
            }
            Interlocked.Exchange(ref pendingAtShutdown, Math.Max(0, Volatile.Read(ref queueDepth)));
        }
        finally
        {
            drained = true;
            pendingAtShutdown = Math.Max(0, Volatile.Read(ref queueDepth));
        }
    }

    private void Take(Pending item, List<Pending> batch)
    {
        Interlocked.Decrement(ref queueDepth);
        SampleQueue(Math.Max(0, Volatile.Read(ref queueDepth)));
        batch.Add(item);
    }

    private async Task PersistBatchAsync(IReadOnlyList<Pending> batch)
    {
        WriterDiagnostics.EmitEvent("TASKLOG_BATCH_START", $"task-{batch[0].TaskId}", ("batchSize", batch.Count), ("firstSequence", batch[0].Sequence));
        using WriterDiagnostics.Scope writerScope = WriterDiagnostics.BeginScope("TaskLog", $"task-{batch[0].TaskId}", "TaskLogs");
        Exception? last = null;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                Stopwatch timer = Stopwatch.StartNew();
                await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadWrite, Cache = SqliteCacheMode.Private }.ToString());
                await connection.OpenAsync().ConfigureAwait(false);
                await SqlitePriority.ConfigureConnectionAsync(connection, SqliteOpenMode.ReadWrite).ConfigureAwait(false);
                SqliteLockDiagnostics.AttachConnection(connection, "TaskLogBatchWriter", "write");
                await using SqliteTransaction transaction = (SqliteTransaction)await connection.BeginTransactionAsync().ConfigureAwait(false);
                using var lockDiagnostics = SqliteLockDiagnostics.Begin("TaskLogBatchWriter", nameof(PersistBatchAsync), batch[0].TaskId, null, transaction);
                foreach (Pending entry in batch)
                {
                    await using SqliteCommand command = connection.CreateCommand();
                    command.Transaction = transaction;
                    command.CommandText = "INSERT INTO TaskLogs(TaskId,Level,Message,CreatedAt) VALUES($task,$level,$message,$at)";
                    command.Parameters.AddWithValue("$task", entry.TaskId);
                    command.Parameters.AddWithValue("$level", entry.Level);
                    command.Parameters.AddWithValue("$message", entry.Message);
                    command.Parameters.AddWithValue("$at", entry.CreatedAt);
                    SqliteLockDiagnostics.RecordWrite("TaskLogBatchWriter", "TaskLogs");
                    try { await command.ExecuteNonQueryAsync().ConfigureAwait(false); }
                    catch (Exception error) { SqliteLockDiagnostics.ObserveException(error, "task log batch", worker: "TaskLogBatchWriter"); throw; }
                }
                await transaction.CommitAsync().ConfigureAwait(false);
                lockDiagnostics?.Complete("commit");
                double duration = timer.Elapsed.TotalMilliseconds;
                Interlocked.Increment(ref transactionCount);
                transactions.Add(duration);
                batches.Add(batch.Count);
                WriterDiagnostics.EmitEvent("TASKLOG_BATCH_COMMIT", $"task-{batch[0].TaskId}", ("batchSize", batch.Count), ("durationMs", duration), ("attempt", attempt));
                foreach (Pending entry in batch)
                {
                    Interlocked.Increment(ref persisted);
                    visibility.Add(Stopwatch.GetElapsedTime(entry.SubmittedTicks).TotalMilliseconds);
                    if (entry.AwaitPersistence) entry.Ack.TrySetResult(true);
                    WriterDiagnostics.EmitEvent("TASKLOG_ACK", $"task-{entry.TaskId}", ("taskId", entry.TaskId), ("sequence", entry.Sequence));
                }
                return;
            }
            catch (Exception error) when (IsRetryable(error) && attempt < 3)
            {
                last = error;
                SqliteLockDiagnostics.ObserveException(error, "task log batch", worker: "TaskLogBatchWriter");
                Interlocked.Increment(ref retries);
                await Task.Delay(5 * attempt).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                last = error;
                SqliteLockDiagnostics.ObserveException(error, "task log batch", worker: "TaskLogBatchWriter");
                break;
            }
        }
        Interlocked.Increment(ref errors);
        Interlocked.Add(ref lost, batch.Count);
        foreach (Pending entry in batch)
            if (entry.AwaitPersistence) entry.Ack.TrySetException(last ?? new InvalidOperationException("TaskLog batch failed."));
    }

    private static bool IsRetryable(Exception error) => error.Message.Contains("busy", StringComparison.OrdinalIgnoreCase) || error.Message.Contains("locked", StringComparison.OrdinalIgnoreCase);
    private void SampleQueue(long value)
    {
        Interlocked.Increment(ref queueDepthSamples);
        Interlocked.Add(ref queueDepthSum, value);
        int current;
        do { current = Volatile.Read(ref queueDepthMax); if (value <= current) return; } while (Interlocked.CompareExchange(ref queueDepthMax, (int)value, current) != current);
    }
    private static double Percentile(IEnumerable<double> values, double p)
    {
        double[] sorted = values.Order().ToArray();
        return sorted.Length == 0 ? 0 : sorted[(int)Math.Floor((sorted.Length - 1) * p)];
    }
}
