using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

internal static class SqliteLockDiagnostics
{
    private const string EnvironmentVariable = "LMM_SQLITE_LOCK_DIAGNOSTICS";
    private static readonly AsyncLocal<TransactionScope?> CurrentScope = new();
    private static readonly ConcurrentDictionary<string, long> WriteCounts = new(StringComparer.Ordinal);
    private static long nextSummaryAt = Environment.TickCount64 + 10_000;
    private static long nextTransactionId;

    internal static Action<string>? TestSink { get; set; }
    internal static bool Enabled => string.Equals(Environment.GetEnvironmentVariable(EnvironmentVariable), "1", StringComparison.Ordinal);

    internal static TransactionScope? Begin(string module, string method, long? taskId = null, long? movieId = null)
    {
        if (!Enabled) return null;
        var scope = new TransactionScope(module, method, Interlocked.Increment(ref nextTransactionId), taskId, movieId, CurrentScope.Value);
        CurrentScope.Value = scope;
        return scope;
    }

    internal static void ObserveSql(System.Data.Common.DbTransaction? transaction, string sql, string operation = "sql")
    {
        if (!Enabled || transaction is null) return;
        TransactionScope? scope = CurrentScope.Value;
        if (scope is null) return;
        if (IsWrite(sql)) scope.MarkWrite(operation, Category(sql));
        else scope.MarkRead();
    }

    internal static void MarkWrite(string operation, string category = "Other")
    {
        if (!Enabled) return;
        CurrentScope.Value?.MarkWrite(operation, category);
    }

    internal static void MarkRead()
    {
        if (Enabled) CurrentScope.Value?.MarkRead();
    }

    internal static void RecordWrite(string module, string category)
    {
        if (Enabled) CountWrite(module, category);
    }

    internal static void ObserveException(Exception exception, string operation, string? module = null, string? method = null,
        long? taskId = null, long? movieId = null, string? worker = null)
    {
        if (!Enabled || !IsBusy(exception)) return;
        TransactionScope? scope = CurrentScope.Value;
        int code = exception is SqliteException sqlite ? sqlite.SqliteErrorCode : 0;
        Write($"SQLiteBusy module={Value(module ?? scope?.Module)} method={Value(method ?? scope?.Method)} txnId={Value(scope?.TransactionId)} taskId={Value(taskId ?? scope?.TaskId)} movieId={Value(movieId ?? scope?.MovieId)} sqliteCode={code} operation={Value(operation)} worker={Value(worker)} time={DateTimeOffset.UtcNow:O}");
    }

    internal static bool IsBusy(Exception exception) => exception is SqliteException sqlite
        ? sqlite.SqliteErrorCode is 5 or 6
        : exception.Message.Contains("database is locked", StringComparison.OrdinalIgnoreCase)
          || exception.Message.Contains("database table is locked", StringComparison.OrdinalIgnoreCase);

    private static bool IsWrite(string sql)
    {
        ReadOnlySpan<char> text = sql.AsSpan().TrimStart();
        return text.StartsWith("INSERT", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("DELETE", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("REPLACE", StringComparison.OrdinalIgnoreCase);
    }

    private static string Category(string sql)
    {
        if (sql.Contains("TaskLogs", StringComparison.OrdinalIgnoreCase)) return "TaskLogs";
        if (sql.Contains("Tasks", StringComparison.OrdinalIgnoreCase)) return "Tasks";
        if (sql.Contains("MediaFiles", StringComparison.OrdinalIgnoreCase)) return "MediaFiles";
        if (sql.Contains("Movies", StringComparison.OrdinalIgnoreCase)) return "Movies";
        if (sql.Contains("Images", StringComparison.OrdinalIgnoreCase) || sql.Contains("Image", StringComparison.OrdinalIgnoreCase)) return "Images";
        if (sql.Contains("MovieActors", StringComparison.OrdinalIgnoreCase) || sql.Contains("MovieTags", StringComparison.OrdinalIgnoreCase)
            || sql.Contains("MovieGenres", StringComparison.OrdinalIgnoreCase) || sql.Contains("MovieSeries", StringComparison.OrdinalIgnoreCase)
            || sql.Contains("MovieStudios", StringComparison.OrdinalIgnoreCase) || sql.Contains("MovieDirectors", StringComparison.OrdinalIgnoreCase)) return "Relations";
        return "Other";
    }

    private static void CountWrite(string module, string category)
    {
        WriteCounts.AddOrUpdate($"{module}|{category}", 1, static (_, current) => current + 1);
        long now = Environment.TickCount64;
        long expected = Volatile.Read(ref nextSummaryAt);
        if (now < expected || Interlocked.CompareExchange(ref nextSummaryAt, now + 10_000, expected) != expected) return;
        string values = string.Join(' ', WriteCounts.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => $"{pair.Key.Replace('|', '.')}={pair.Value}"));
        WriteCounts.Clear();
        Write($"SQLiteWriteSummary intervalMs=10000 {values}");
    }

    private static string Value(object? value) => value?.ToString()?.Replace(' ', '_') ?? "-";
    private static void Write(string message) => (TestSink ?? Console.WriteLine)(message);

    internal sealed class TransactionScope : IDisposable
    {
        private readonly long beginTimestamp = Stopwatch.GetTimestamp();
        private readonly DateTimeOffset beginTime = DateTimeOffset.UtcNow;
        private readonly TransactionScope? previous;
        private long? firstWriteTimestamp;
        private int reads;
        private int writes;
        private bool completed;

        internal TransactionScope(string module, string method, long transactionId, long? taskId, long? movieId, TransactionScope? previous)
        {
            Module = module;
            Method = method;
            TransactionId = transactionId;
            TaskId = taskId;
            MovieId = movieId;
            this.previous = previous;
        }

        internal string Module { get; }
        internal string Method { get; }
        internal long TransactionId { get; }
        internal long? TaskId { get; }
        internal long? MovieId { get; }

        internal void MarkRead() => reads++;

        internal void MarkWrite(string operation, string category)
        {
            firstWriteTimestamp ??= Stopwatch.GetTimestamp();
            writes++;
            CountWrite(Module, category);
        }

        internal void Complete(string result)
        {
            if (completed) return;
            completed = true;
            long end = Stopwatch.GetTimestamp();
            double totalMs = Stopwatch.GetElapsedTime(beginTimestamp, end).TotalMilliseconds;
            double? beginToFirstWriteMs = firstWriteTimestamp is long first ? Stopwatch.GetElapsedTime(beginTimestamp, first).TotalMilliseconds : null;
            double? writeHoldMs = firstWriteTimestamp is long write ? Stopwatch.GetElapsedTime(write, end).TotalMilliseconds : null;
            Write($"SQLiteTxn module={Value(Module)} method={Value(Method)} txnId={TransactionId} taskId={Value(TaskId)} movieId={Value(MovieId)} threadId={Environment.CurrentManagedThreadId} begin={beginTime:O} firstWrite={Value(firstWriteTimestamp is null ? null : beginTime.AddMilliseconds(beginToFirstWriteMs!.Value).ToString("O"))} end={DateTimeOffset.UtcNow:O} beginToFirstWriteMs={Format(beginToFirstWriteMs)} writeHoldMs={Format(writeHoldMs)} totalMs={totalMs:F3} result={Value(result)} writes={writes} reads={reads}");
            if (writeHoldMs > 100) {
                int threshold = writeHoldMs > 1000 ? 1000 : writeHoldMs > 500 ? 500 : 100;
                Write($"SQLiteLongWriteTransaction module={Value(Module)} method={Value(Method)} txnId={TransactionId} taskId={Value(TaskId)} movieId={Value(MovieId)} thresholdMs={threshold} writeHoldMs={writeHoldMs:F3} totalMs={totalMs:F3}");
            }
        }

        public void Dispose()
        {
            Complete("exception");
            if (ReferenceEquals(CurrentScope.Value, this)) CurrentScope.Value = previous;
        }

        private static string Format(double? value) => value is null ? "-" : value.Value.ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
    }
}
