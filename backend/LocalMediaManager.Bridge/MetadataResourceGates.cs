using System.Diagnostics;

namespace LocalMediaManager.Bridge;

public sealed class MetadataResourceGates
{
    public ResourceGate Provider { get; private set; } = new(8);
    // Image downloads are network-bound; keep a larger local gate than the
    // provider gate while still bounding NAS writes and connection pressure.
    public ResourceGate ImageDownload { get; private set; } = new(12);
    public ResourceGate ImageCpu { get; private set; } = new(4);
    public void ConfigureForHarness(int provider, int imageDownload, int imageCpu)
    {
        Provider = new ResourceGate(provider);
        ImageDownload = new ResourceGate(imageDownload);
        ImageCpu = new ResourceGate(imageCpu);
    }
}

public sealed class ResourceGate
{
    private readonly SemaphoreSlim semaphore;
    private int active;
    private int waiting;
    private int maxActive;
    private long waitTicks;
    private long acquisitions;
    public int Capacity { get; }
    public int Active => Volatile.Read(ref active);
    public int Waiting => Volatile.Read(ref waiting);
    public int MaxActive => Volatile.Read(ref maxActive);
    public long Acquisitions => Volatile.Read(ref acquisitions);
    public TimeSpan WaitDuration => TimeSpan.FromSeconds((double)Interlocked.Read(ref waitTicks) / Stopwatch.Frequency);
    public ResourceGate(int capacity)
    {
        Capacity = Math.Clamp(capacity, 1, 64);
        semaphore = new SemaphoreSlim(Capacity, Capacity);
    }
    public async ValueTask<IDisposable> EnterAsync(CancellationToken token)
    {
        Interlocked.Increment(ref waiting);
        long started = Stopwatch.GetTimestamp();
        try { await semaphore.WaitAsync(token).ConfigureAwait(false); }
        finally { Interlocked.Decrement(ref waiting); }
        Interlocked.Add(ref waitTicks, Stopwatch.GetTimestamp() - started);
        int current = Interlocked.Increment(ref active);
        Interlocked.Increment(ref acquisitions);
        int previous;
        do { previous = Volatile.Read(ref maxActive); if (current <= previous) break; }
        while (Interlocked.CompareExchange(ref maxActive, current, previous) != previous);
        return new Releaser(this);
    }
    private void Exit() { Interlocked.Decrement(ref active); semaphore.Release(); }
    private sealed class Releaser(ResourceGate owner) : IDisposable { public void Dispose() => owner.Exit(); }
}
