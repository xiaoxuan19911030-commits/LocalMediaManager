using System.Collections.Concurrent;
using System.Diagnostics;

namespace LocalMediaManager.Bridge;

public enum MetadataConcurrencyLane
{
    AmanePolling,
    LocalMetadataParse,
    ImageDownload,
    MetaTubeSupplement,
    JavBusSupplement,
}

/// <summary>
/// Independent adaptive gates for the network/result, local parsing, and
/// image-download stages. Each lane grows through the agreed tiers and backs
/// off immediately on throttling, timeout, or resource pressure.
/// </summary>
public sealed class AdaptiveMetadataConcurrency
{
    private static readonly int[] Tiers = [1, 2, 4, 6, 8, 10, 12, 15, 20, 25];
    private readonly ConcurrentDictionary<MetadataConcurrencyLane, LaneState> lanes = new();
    private readonly TimeSpan stableWindow;

    public AdaptiveMetadataConcurrency(TimeSpan? stableWindow = null)
    {
        this.stableWindow = stableWindow ?? TimeSpan.FromSeconds(20);
        lanes[MetadataConcurrencyLane.AmanePolling] = new(4, 20);
        lanes[MetadataConcurrencyLane.LocalMetadataParse] = new(4, 20);
        lanes[MetadataConcurrencyLane.ImageDownload] = new(12, 25);
        lanes[MetadataConcurrencyLane.MetaTubeSupplement] = new(6, 20);
        lanes[MetadataConcurrencyLane.JavBusSupplement] = new(4, 20);
    }

    public int Capacity(MetadataConcurrencyLane lane) => lanes[lane].Gate.Capacity;

    /// <summary>
    /// True for a short hysteresis window after a lane reports a timeout,
    /// throttling response or other resource failure. The workflow scheduler
    /// uses this signal to reduce whole-movie concurrency as well as the
    /// individual stage gate.
    /// </summary>
    public bool HasRecentPressure => lanes.Values.Any(state => state.HasRecentFailure(stableWindow));

    public async ValueTask<IDisposable> EnterAsync(MetadataConcurrencyLane lane, CancellationToken token)
    {
        LaneState state = lanes[lane];
        IDisposable lease = await state.Gate.EnterAsync(token).ConfigureAwait(false);
        state.MarkStarted();
        return new Lease(state, lease);
    }

    public void ReportSuccess(MetadataConcurrencyLane lane)
    {
        LaneState state = lanes[lane];
        state.MarkSuccess();
        if (state.ShouldScaleUp(stableWindow))
        {
            int next = NextTier(state.Gate.Capacity, state.Maximum);
            if (next > state.Gate.Capacity)
            {
                state.Gate.SetCapacity(next);
                state.MarkScaledUp();
            }
        }
    }

    public void ReportFailure(MetadataConcurrencyLane lane, bool pressure = true)
    {
        LaneState state = lanes[lane];
        state.MarkFailure();
        if (pressure)
            state.Gate.SetCapacity(PreviousTier(state.Gate.Capacity));
    }

    private static int NextTier(int current, int maximum) => Tiers.FirstOrDefault(value => value > current && value <= maximum) is int next && next > 0 ? next : current;
    private static int PreviousTier(int current) => Tiers.LastOrDefault(value => value < current) is int previous && previous > 0 ? previous : current;

    private sealed class LaneState( int initial, int maximum)
    {
        public AdaptiveLaneGate Gate { get; } = new(initial);
        public int Maximum { get; } = maximum;
        private long started;
        private long failures;
        private long lastFailureTicks;
        private long lastScaleUpTicks = Stopwatch.GetTimestamp();

        public void MarkStarted() => Interlocked.Increment(ref started);
        public void MarkSuccess() { Interlocked.Increment(ref successes); }
        public void MarkFailure() { Interlocked.Increment(ref failures); Interlocked.Exchange(ref lastFailureTicks, Stopwatch.GetTimestamp()); }
        private long successes;
        public bool ShouldScaleUp(TimeSpan window)
        {
            return Stopwatch.GetElapsedTime(Volatile.Read(ref lastFailureTicks)) >= window
                && Stopwatch.GetElapsedTime(Volatile.Read(ref lastScaleUpTicks)) >= window
                && Volatile.Read(ref successes) > 0
                && Interlocked.Exchange(ref successes, 0) > 0;
        }

        public void MarkScaledUp() => Interlocked.Exchange(ref lastScaleUpTicks, Stopwatch.GetTimestamp());
        public bool HasRecentFailure(TimeSpan window)
        {
            long failure = Volatile.Read(ref lastFailureTicks);
            return failure != 0 && Stopwatch.GetElapsedTime(failure) < window;
        }
    }

    private sealed class Lease(LaneState state, IDisposable inner) : IDisposable
    {
        private int disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0) { inner.Dispose(); }
        }
    }
}

public sealed class AdaptiveLaneGate
{
    private readonly object sync = new();
    private readonly Queue<TaskCompletionSource<IDisposable>> waiters = new();
    private int capacity;
    private int active;
    public int Capacity { get { lock (sync) return capacity; } }

    public AdaptiveLaneGate(int initial) => capacity = Math.Clamp(initial, 1, 64);

    public async ValueTask<IDisposable> EnterAsync(CancellationToken token)
    {
        Task<IDisposable>? pending = null;
        TaskCompletionSource<IDisposable>? completion = null;
        lock (sync)
        {
            if (active < capacity) { active++; return new Lease(this); }
            completion = new TaskCompletionSource<IDisposable>(TaskCreationOptions.RunContinuationsAsynchronously);
            waiters.Enqueue(completion);
            pending = completion.Task;
        }
        using CancellationTokenRegistration registration = token.Register(() => completion.TrySetCanceled());
        return await pending.ConfigureAwait(false);
    }

    public void SetCapacity(int value)
    {
        lock (sync) { capacity = Math.Clamp(value, 1, 64); Pump(); }
    }

    private void Release()
    {
        lock (sync) { active--; Pump(); }
    }

    private void Pump()
    {
        while (active < capacity && waiters.Count > 0)
        {
            TaskCompletionSource<IDisposable> waiter = waiters.Dequeue();
            if (waiter.Task.IsCanceled || waiter.Task.IsCompleted) continue;
            active++;
            if (!waiter.TrySetResult(new Lease(this))) active--;
        }
    }

    private sealed class Lease(AdaptiveLaneGate owner) : IDisposable { public void Dispose() => owner.Release(); }
}
