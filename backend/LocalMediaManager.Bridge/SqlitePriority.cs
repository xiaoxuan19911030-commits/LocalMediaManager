using Microsoft.Data.Sqlite;
using System.Diagnostics;

namespace LocalMediaManager.Bridge;

/// <summary>
/// Keeps interactive requests ahead of automatic maintenance work.
/// Background workers wait before claiming new work and back off when a
/// foreground request is active. It is intentionally process-local: SQLite
/// remains the source of truth and no task is discarded or permanently paused.
/// </summary>
internal static class SqlitePriority
{
    private const int QuietWindowMilliseconds = 750;
    private const int BackgroundPollMilliseconds = 100;
    private const int MaximumBackgroundDeferralMilliseconds = 2000;
    internal const int ReadOnlyBusyTimeoutMilliseconds = 750;
    private static readonly AsyncLocal<bool> foregroundRequestContext = new();
    private static int foregroundRequests;
    private static long quietUntil;

    internal static IDisposable EnterForeground()
    {
        Interlocked.Increment(ref foregroundRequests);
        Volatile.Write(ref quietUntil, Environment.TickCount64 + QuietWindowMilliseconds);
        bool previous = foregroundRequestContext.Value;
        foregroundRequestContext.Value = true;
        return new ForegroundLease(previous);
    }

    internal static bool IsForegroundRequestContext => foregroundRequestContext.Value;

    internal static bool ForegroundActive
        => Volatile.Read(ref foregroundRequests) > 0 || Environment.TickCount64 < Volatile.Read(ref quietUntil);

    internal static async Task WaitForBackgroundTurnAsync(CancellationToken token)
    {
        long started = Stopwatch.GetTimestamp();
        long deadline = Environment.TickCount64 + MaximumBackgroundDeferralMilliseconds;
        while (ForegroundActive && Environment.TickCount64 < deadline)
            await Task.Delay(BackgroundPollMilliseconds, token);
        double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (elapsed >= BackgroundPollMilliseconds)
            PerformanceDiagnosticsRuntime.Service?.Record("Database", "SQLite", "TASK_QUEUE_WAIT", elapsed,
                "Deferred", null, new Dictionary<string, object?> { ["queue"] = "background-sqlite" });
    }

    internal static async Task ConfigureConnectionAsync(SqliteConnection connection, SqliteOpenMode mode,
        CancellationToken token = default, IReadOnlyDictionary<string, object?>? diagnostics = null)
    {
        // A short bounded timeout prevents a maintenance writer from making
        // an interactive request wait for seconds. Worker-level retry handles
        // SQLITE_BUSY; reads get a small grace period and are retried by the
        // caller where the operation is naturally repeatable.
        await using SqliteCommand command = connection.CreateCommand();
        // Keep the read-only value below 1000 ms. The bundled Linux e_sqlite3
        // busy handler sleeps in whole seconds, so any value >= 1000 turns a
        // millisecond WAL collision into a fixed one-second stall.
        command.CommandText = mode == SqliteOpenMode.ReadOnly
            ? $"PRAGMA busy_timeout={ReadOnlyBusyTimeoutMilliseconds};"
            : "PRAGMA foreign_keys=ON; PRAGMA busy_timeout=250;";
        long started = Stopwatch.GetTimestamp();
        if (diagnostics is not null)
            PerformanceDiagnosticsRuntime.Service?.Record("Image", "Database", "SQLITE_PRAGMA_START", 0, "Started", null, diagnostics);
        try {
            await command.ExecuteNonQueryAsync(token);
            if (diagnostics is not null)
                PerformanceDiagnosticsRuntime.Service?.Record("Image", "Database", "SQLITE_PRAGMA_END",
                    Stopwatch.GetElapsedTime(started).TotalMilliseconds, "Success", null, diagnostics);
        } catch {
            if (diagnostics is not null)
                PerformanceDiagnosticsRuntime.Service?.Record("Image", "Database", "SQLITE_PRAGMA_END",
                    Stopwatch.GetElapsedTime(started).TotalMilliseconds, "Error", null, diagnostics);
            throw;
        }
    }

    internal static async Task ConfigureForegroundConnectionAsync(SqliteConnection connection,
        SqliteOpenMode mode, CancellationToken token = default)
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "PRAGMA foreign_keys=ON; PRAGMA busy_timeout=750;";
        await command.ExecuteNonQueryAsync(token);
    }

    private sealed class ForegroundLease(bool previous) : IDisposable
    {
        private int disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            foregroundRequestContext.Value = previous;
            Interlocked.Decrement(ref foregroundRequests);
            Volatile.Write(ref quietUntil, Environment.TickCount64 + QuietWindowMilliseconds);
        }
    }
}
