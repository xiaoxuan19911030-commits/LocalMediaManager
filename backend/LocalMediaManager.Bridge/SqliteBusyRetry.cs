using Microsoft.Data.Sqlite;
using System.Diagnostics;

namespace LocalMediaManager.Bridge;

internal static class SqliteBusyRetry
{
    // Keep the total wait bounded for interactive reads and background work.
    // The provider-level timeout is already finite; a fourth full wait made
    // concurrent task-center requests approach the old 30-second failure tail.
    private const int MaxAttempts = 2;

    public static async Task ExecuteAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
    {
        for (int attempt = 1; ; attempt++) {
            cancellationToken.ThrowIfCancellationRequested();
            using var diagnosticScope = SqliteLockDiagnostics.Begin("SQLiteRetry", "ExecuteAsync", connectionRole: "unknown");
            Stopwatch started = Stopwatch.StartNew();
            try {
                await operation(cancellationToken);
                return;
            } catch (OperationCanceledException) {
                SqliteLockDiagnostics.ObserveCancellation("busy retry", attempt: attempt);
                throw;
            } catch (SqliteException error) when (IsBusy(error)) {
                SqliteLockDiagnostics.ObserveBusyAttempt("busy retry", attempt, started.Elapsed.TotalMilliseconds, attempt >= MaxAttempts, error.SqliteErrorCode);
                PerformanceDiagnosticsRuntime.Service?.Record("Database", "SQLite", "SQLITE_WAIT",
                    started.Elapsed.TotalMilliseconds, attempt < MaxAttempts ? "Retry" : "Failed", null,
                    new Dictionary<string, object?> { ["retryCount"] = attempt, ["sqliteErrorCode"] = error.SqliteErrorCode });
                SqliteLockDiagnostics.ObserveException(error, "busy retry");
                if (attempt >= MaxAttempts) throw;
                // Foreground APIs already hold a lease until the endpoint returns.
                // Waiting for the global foreground window here would make a retry
                // wait on its own lease until the client cancels the request.
                if (!SqlitePriority.IsForegroundRequestContext)
                    await SqlitePriority.WaitForBackgroundTurnAsync(cancellationToken);
                await Task.Delay(TimeSpan.FromMilliseconds(100 * (1 << (attempt - 1))), cancellationToken);
            }
        }
    }

    public static async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default)
    {
        for (int attempt = 1; ; attempt++) {
            cancellationToken.ThrowIfCancellationRequested();
            using var diagnosticScope = SqliteLockDiagnostics.Begin("SQLiteRetry", "ExecuteAsync", connectionRole: "unknown");
            Stopwatch started = Stopwatch.StartNew();
            try {
                return await operation(cancellationToken);
            } catch (OperationCanceledException) {
                SqliteLockDiagnostics.ObserveCancellation("busy retry", attempt: attempt);
                throw;
            } catch (SqliteException error) when (IsBusy(error)) {
                SqliteLockDiagnostics.ObserveBusyAttempt("busy retry", attempt, started.Elapsed.TotalMilliseconds, attempt >= MaxAttempts, error.SqliteErrorCode);
                PerformanceDiagnosticsRuntime.Service?.Record("Database", "SQLite", "SQLITE_WAIT",
                    started.Elapsed.TotalMilliseconds, attempt < MaxAttempts ? "Retry" : "Failed", null,
                    new Dictionary<string, object?> { ["retryCount"] = attempt, ["sqliteErrorCode"] = error.SqliteErrorCode });
                SqliteLockDiagnostics.ObserveException(error, "busy retry");
                if (attempt >= MaxAttempts) throw;
                if (!SqlitePriority.IsForegroundRequestContext)
                    await SqlitePriority.WaitForBackgroundTurnAsync(cancellationToken);
                await Task.Delay(TimeSpan.FromMilliseconds(100 * (1 << (attempt - 1))), cancellationToken);
            }
        }
    }

    public static bool IsBusy(SqliteException error) => error.SqliteErrorCode is 5 or 6;
}
