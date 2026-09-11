using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

internal static class SqliteBusyRetry
{
    private const int MaxAttempts = 4;

    public static async Task ExecuteAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
    {
        for (int attempt = 1; ; attempt++) {
            cancellationToken.ThrowIfCancellationRequested();
            try {
                await operation(cancellationToken);
                return;
            } catch (SqliteException error) when (IsBusy(error) && attempt < MaxAttempts) {
                SqliteLockDiagnostics.ObserveException(error, "busy retry");
                await SqlitePriority.WaitForBackgroundTurnAsync(cancellationToken);
                await Task.Delay(TimeSpan.FromMilliseconds(100 * (1 << (attempt - 1))), cancellationToken);
            }
        }
    }

    public static async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default)
    {
        for (int attempt = 1; ; attempt++) {
            cancellationToken.ThrowIfCancellationRequested();
            try {
                return await operation(cancellationToken);
            } catch (SqliteException error) when (IsBusy(error) && attempt < MaxAttempts) {
                SqliteLockDiagnostics.ObserveException(error, "busy retry");
                await SqlitePriority.WaitForBackgroundTurnAsync(cancellationToken);
                await Task.Delay(TimeSpan.FromMilliseconds(100 * (1 << (attempt - 1))), cancellationToken);
            }
        }
    }

    public static bool IsBusy(SqliteException error) => error.SqliteErrorCode is 5 or 6;
}
