namespace LocalMediaManager.Bridge;

/// <summary>Serializes background writes that are ready to be committed to the main database.</summary>
public sealed class MainWriter
{
    private readonly SemaphoreSlim gate = new(1, 1);

    public async Task<T> ExecuteBackgroundAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken token)
    {
        await SqlitePriority.WaitForBackgroundTurnAsync(token);
        await gate.WaitAsync(token);
        try
        {
            // A foreground request may have arrived while the worker was waiting
            // for the gate. Re-check before opening a write transaction.
            await SqlitePriority.WaitForBackgroundTurnAsync(token);
            return await operation(token);
        }
        finally { gate.Release(); }
    }

    public async Task ExecuteBackgroundAsync(Func<CancellationToken, Task> operation, CancellationToken token)
        => await ExecuteBackgroundAsync(async ct => { await operation(ct); return true; }, token);
}
