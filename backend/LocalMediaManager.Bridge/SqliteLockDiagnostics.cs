using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

internal static class SqliteLockDiagnostics
{
    private const string EnvironmentVariable = "LMM_SQLITE_LOCK_DIAGNOSTICS";
    private static int runtimeEnabled;
    private static string? runtimeSessionId;
    private static readonly AsyncLocal<TransactionScope?> CurrentScope = new();
    private static readonly AsyncLocal<ConnectionInfo?> CurrentConnection = new();
    private static readonly ConditionalWeakTable<SqliteConnection, ConnectionInfo> Connections = new();
    private static readonly ConcurrentDictionary<string, long> WriteCounts = new(StringComparer.Ordinal);
    private static long nextSummaryAt = Environment.TickCount64 + 10_000;
    private static long nextTransactionId;
    private static long nextConnectionId;
    private static int emittedEvents;
    private static int droppedEvents;
    private const int MaxEvents = 10_000;

    internal static Action<string>? TestSink { get; set; }
    internal static bool EnvironmentEnabled => string.Equals(Environment.GetEnvironmentVariable(EnvironmentVariable), "1", StringComparison.Ordinal);
    internal static bool RuntimeEnabled => Volatile.Read(ref runtimeEnabled) == 1;
    internal static string? RuntimeSessionId => Volatile.Read(ref runtimeSessionId);
    internal static bool Enabled => EnvironmentEnabled || RuntimeEnabled;

    internal static void BeginRuntimeSession(string sessionId)
    {
        Interlocked.Exchange(ref emittedEvents, 0);
        Interlocked.Exchange(ref droppedEvents, 0);
        WriteCounts.Clear();
        runtimeSessionId = sessionId;
        Volatile.Write(ref runtimeEnabled, 1);
    }

    internal static void EndRuntimeSession(string sessionId)
    {
        if (!string.Equals(RuntimeSessionId, sessionId, StringComparison.Ordinal)) return;
        runtimeSessionId = null;
        Volatile.Write(ref runtimeEnabled, 0);
    }

    internal static TransactionScope? Begin(string module, string method, long? taskId = null, long? movieId = null,
        System.Data.Common.DbTransaction? transaction = null, string connectionRole = "write")
    {
        if (!Enabled) return null;
        ConnectionInfo? previousConnection = CurrentConnection.Value;
        if (transaction?.Connection is SqliteConnection sqlite)
            AttachConnection(sqlite, module, connectionRole);
        var scope = new TransactionScope(module, method, Interlocked.Increment(ref nextTransactionId), taskId, movieId, CurrentScope.Value, previousConnection);
        scope.AttachConnection(CurrentConnection.Value);
        CurrentScope.Value = scope;
        scope.EmitStart();
        if (transaction is not null) scope.TransactionStarted(transaction);
        return scope;
    }

    internal static string? AttachConnection(SqliteConnection connection, string module, string role)
    {
        if (!Enabled) return null;
        ConnectionInfo info = Connections.GetValue(connection, _ => new ConnectionInfo(
            Interlocked.Increment(ref nextConnectionId), module, role));
        CurrentConnection.Value = info;
        CurrentScope.Value?.AttachConnection(info);
        return info.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    internal static void ObserveSql(System.Data.Common.DbTransaction? transaction, string sql, string operation = "sql")
    {
        if (!Enabled || transaction is null) return;
        TransactionScope? scope = CurrentScope.Value;
        if (scope is null) return;
        if (transaction.Connection is SqliteConnection connection)
            AttachConnection(connection, scope.Module, scope.ConnectionRole ?? "unknown");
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
        if (!Enabled) return;
        if (exception is OperationCanceledException)
        {
            ObserveCancellation(operation, worker);
            return;
        }
        if (!IsBusy(exception)) return;
        TransactionScope? scope = CurrentScope.Value;
        int code = exception is SqliteException sqlite ? sqlite.SqliteErrorCode : 0;
        ConnectionInfo? connection = scope is null ? CurrentConnection.Value : null;
        Emit("SQLiteBusy", 0, "Busy", new Dictionary<string, object?> {
            ["module"] = module ?? scope?.Module, ["method"] = method ?? scope?.Method,
            ["operationId"] = scope?.OperationId ?? PerformanceDiagnosticsRuntime.OperationId.Value,
            ["connectionId"] = scope?.ConnectionId ?? connection?.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["connectionRole"] = scope?.ConnectionRole ?? connection?.Role,
            ["transactionId"] = scope?.TransactionId, ["taskId"] = taskId ?? scope?.TaskId,
            ["movieId"] = movieId ?? scope?.MovieId, ["sqliteErrorCode"] = code,
            ["operation"] = operation, ["worker"] = worker, ["cancelled"] = false,
        });
    }

    internal static void ObserveCancellation(string operation, string? worker = null, int? attempt = null)
    {
        if (!Enabled) return;
        TransactionScope? scope = CurrentScope.Value;
        ConnectionInfo? connection = scope is null ? CurrentConnection.Value : null;
        Emit("SQLiteCancelled", 0, "Cancelled", new Dictionary<string, object?> {
            ["module"] = scope?.Module, ["method"] = scope?.Method,
            ["operationId"] = scope?.OperationId ?? PerformanceDiagnosticsRuntime.OperationId.Value,
            ["connectionId"] = scope?.ConnectionId ?? connection?.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["connectionRole"] = scope?.ConnectionRole ?? connection?.Role,
            ["transactionId"] = scope?.TransactionId, ["taskId"] = scope?.TaskId,
            ["movieId"] = scope?.MovieId, ["operation"] = operation,
            ["worker"] = worker, ["attempt"] = attempt, ["cancelled"] = true,
        });
    }

    internal static void ObserveBusyAttempt(string operation, int attempt, double waitMs, bool final, int sqliteCode)
    {
        if (!Enabled) return;
        TransactionScope? scope = CurrentScope.Value;
        ConnectionInfo? connection = scope is null ? CurrentConnection.Value : null;
        Emit("SQLiteBusyAttempt", waitMs, final ? "Failed" : "Retry", new Dictionary<string, object?> {
            ["module"] = scope?.Module, ["method"] = scope?.Method,
            ["operationId"] = scope?.OperationId ?? PerformanceDiagnosticsRuntime.OperationId.Value,
            ["connectionId"] = scope?.ConnectionId ?? connection?.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["connectionRole"] = scope?.ConnectionRole ?? connection?.Role,
            ["transactionId"] = scope?.TransactionId, ["taskId"] = scope?.TaskId,
            ["movieId"] = scope?.MovieId, ["operation"] = operation,
            ["attempt"] = attempt, ["waitMs"] = waitMs,
            ["sqliteErrorCode"] = sqliteCode, ["final"] = final, ["cancelled"] = false,
        });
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
        SafeWrite($"SQLiteWriteSummary intervalMs=10000 {values}");
    }

    private static string Value(object? value) => value?.ToString()?.Replace(' ', '_') ?? "-";

    private static void Emit(string name, double durationMs, string result, IReadOnlyDictionary<string, object?> fields)
    {
        if (Interlocked.Increment(ref emittedEvents) > MaxEvents)
        {
            if (Interlocked.Exchange(ref droppedEvents, 1) == 0)
                SafeWrite("SQLiteDiagnosticsDropped reason=capacity_limit maxEvents=10000");
            return;
        }
        if (RuntimeSessionId is string sessionId && !fields.ContainsKey("diagnosticSessionId"))
            fields = new Dictionary<string, object?>(fields) { ["diagnosticSessionId"] = sessionId };
        string line = name + " result=" + Value(result) + " " + string.Join(' ', fields.OrderBy(item => item.Key, StringComparer.Ordinal)
            .Select(item => $"{item.Key}={Value(item.Value)}"));
        SafeWrite(line + $" time={DateTimeOffset.UtcNow:O}");
        try
        {
            PerformanceDiagnosticsRuntime.Service?.Record("Database", "SQLite", name, durationMs, result, null, fields);
        }
        catch { /* diagnostics must never affect the database path */ }
    }

    private static void SafeWrite(string message)
    {
        try { (TestSink ?? Console.WriteLine)(message); } catch { /* diagnostics must never affect the database path */ }
    }

    internal sealed class ConnectionInfo
    {
        internal ConnectionInfo(long id, string module, string role) { Id = id; Module = module; Role = role; }
        internal long Id { get; }
        internal string Module { get; }
        internal string Role { get; }
    }

    internal sealed class TransactionScope : IDisposable
    {
        private readonly long beginTimestamp = Stopwatch.GetTimestamp();
        private readonly DateTimeOffset beginTime = DateTimeOffset.UtcNow;
        private readonly TransactionScope? previous;
        private readonly ConnectionInfo? previousConnection;
        private long? firstWriteTimestamp;
        private int reads;
        private int writes;
        private bool completed;
        private bool transactionConfirmed;
        private ConnectionInfo? connection;

        internal TransactionScope(string module, string method, long transactionId, long? taskId, long? movieId, TransactionScope? previous, ConnectionInfo? previousConnection)
        {
            Module = module;
            Method = method;
            TransactionId = transactionId;
            TaskId = taskId;
            MovieId = movieId;
            this.previous = previous;
            this.previousConnection = previousConnection;
        }

        internal string Module { get; }
        internal string Method { get; }
        internal long TransactionId { get; }
        internal long? TaskId { get; }
        internal long? MovieId { get; }
        internal string? OperationId { get; } = PerformanceDiagnosticsRuntime.OperationId.Value;
        internal string? ConnectionId => connection?.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        internal string? ConnectionRole => connection?.Role;

        internal void AttachConnection(ConnectionInfo? value) => connection ??= value;

        internal void EmitStart() => Emit("SQLiteTxnStart", 0, "Started", new Dictionary<string, object?> {
            ["module"] = Module, ["method"] = Method, ["operationId"] = OperationId,
            ["connectionId"] = ConnectionId, ["connectionRole"] = ConnectionRole,
            ["transactionId"] = TransactionId, ["taskId"] = TaskId, ["movieId"] = MovieId,
            ["transactionConfirmed"] = false, ["holderRelationship"] = "Unknown", ["state"] = "operation-start", ["cancelled"] = false,
        });

        internal void TransactionStarted(System.Data.Common.DbTransaction transaction)
        {
            transactionConfirmed = true;
            if (transaction.Connection is SqliteConnection sqlite) AttachConnection(Connections.GetValue(sqlite,
                _ => new ConnectionInfo(Interlocked.Increment(ref nextConnectionId), Module, ConnectionRole ?? "unknown")));
            Emit("SQLiteTxnBegin", 0, "Started", new Dictionary<string, object?> {
                ["module"] = Module, ["method"] = Method, ["operationId"] = OperationId,
                ["connectionId"] = ConnectionId, ["connectionRole"] = ConnectionRole,
                ["transactionId"] = TransactionId, ["taskId"] = TaskId, ["movieId"] = MovieId,
                ["state"] = "begun", ["cancelled"] = false,
            });
        }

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
            Emit("SQLiteTxn", totalMs, result, new Dictionary<string, object?> {
                ["module"] = Module, ["method"] = Method, ["operationId"] = OperationId,
                ["connectionId"] = ConnectionId, ["connectionRole"] = ConnectionRole,
                ["txnId"] = TransactionId, ["transactionId"] = TransactionId,
                ["taskId"] = TaskId, ["movieId"] = MovieId,
                ["threadId"] = Environment.CurrentManagedThreadId, ["begin"] = beginTime,
                ["firstWrite"] = firstWriteTimestamp is null ? null : beginTime.AddMilliseconds(beginToFirstWriteMs!.Value),
                ["beginToFirstWriteMs"] = Format(beginToFirstWriteMs), ["writeHoldMs"] = Format(writeHoldMs),
                ["totalMs"] = totalMs.ToString("F3", System.Globalization.CultureInfo.InvariantCulture),
                ["transactionConfirmed"] = transactionConfirmed, ["holderRelationship"] = "Unknown", ["result"] = result, ["writes"] = writes, ["reads"] = reads,
                ["cancelled"] = result is "cancelled" or "canceled",
            });
            if (writeHoldMs > 100) {
                int threshold = writeHoldMs > 1000 ? 1000 : writeHoldMs > 500 ? 500 : 100;
                Emit("SQLiteLongWriteTransaction", writeHoldMs.Value, "Slow", new Dictionary<string, object?> {
                    ["module"] = Module, ["method"] = Method, ["operationId"] = OperationId,
                    ["connectionId"] = ConnectionId, ["connectionRole"] = ConnectionRole,
                    ["transactionId"] = TransactionId, ["taskId"] = TaskId, ["movieId"] = MovieId,
                    ["thresholdMs"] = threshold, ["writeHoldMs"] = writeHoldMs, ["totalMs"] = totalMs,
                });
            }
        }

        public void Dispose()
        {
            Complete("rollback");
            if (ReferenceEquals(CurrentScope.Value, this)) CurrentScope.Value = previous;
            if (ReferenceEquals(CurrentConnection.Value, connection)) CurrentConnection.Value = previousConnection;
        }

        private static string Format(double? value) => value is null ? "-" : value.Value.ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
    }
}
