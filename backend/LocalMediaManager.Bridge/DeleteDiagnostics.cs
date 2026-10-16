using System.Diagnostics;

namespace LocalMediaManager.Bridge;

/// <summary>Opt-in stages exported by the existing performance diagnostic session.</summary>
internal sealed class DeleteDiagnosticStage(string stage, long taskId, long? movieId = null, long? count = null) : IDisposable
{
    private readonly long started = Stopwatch.GetTimestamp();
    private long? acquired;
    private long? ended;
    private string result = "Incomplete";
    private string? errorType;
    private int? sqliteCode;
    private string? errorMessage;
    private string? failedStage;
    private int? nativeErrorCode;
    private int? errorHResult;

    internal void Acquired() => acquired = Stopwatch.GetTimestamp();
    internal void Complete(string status = "Success") { result = status; ended = Stopwatch.GetTimestamp(); }
    internal void Failed(Exception error, string? phase = null)
    {
        result = error is OperationCanceledException ? "Cancelled" : "Failed";
        errorType = error.GetType().Name;
        sqliteCode = (error as Microsoft.Data.Sqlite.SqliteException)?.SqliteErrorCode;
        failedStage = phase ?? stage;
        errorHResult = error.HResult;
        nativeErrorCode = (error as System.ComponentModel.Win32Exception ?? error.InnerException as System.ComponentModel.Win32Exception)?.NativeErrorCode;
        string message = error.Message + (error.InnerException is null ? "" : " " + error.InnerException.Message);
        message = System.Text.RegularExpressions.Regex.Replace(message, @"(?i)(?:authorization\s*[:=]\s*(?:bearer\s+)?|bearer\s+|(?:api[_-]?key|token|password)\s*[:=]\s*)[^\s,;]+", "<redacted>");
        errorMessage = message.Length > 512 ? message[..512] : message;
        ended = Stopwatch.GetTimestamp();
    }

    public void Dispose()
    {
        long end = ended ?? Stopwatch.GetTimestamp();
        Record(stage, taskId, Stopwatch.GetElapsedTime(started, end).TotalMilliseconds, result, count,
            new Dictionary<string, object?> {
                ["movieId"] = movieId,
                ["lockWaitMs"] = acquired is long begin ? Stopwatch.GetElapsedTime(started, begin).TotalMilliseconds : null,
                ["transactionMs"] = acquired is long hold ? Stopwatch.GetElapsedTime(hold, end).TotalMilliseconds : null,
                ["errorType"] = errorType, ["sqliteCode"] = sqliteCode,
                ["failedStage"] = failedStage, ["errorMessage"] = errorMessage,
                ["nativeErrorCode"] = nativeErrorCode, ["errorHResult"] = errorHResult,
            });
    }

    internal static void Record(string stage, long taskId, double durationMs, string result, long? count = null,
        Dictionary<string, object?>? extra = null)
    {
        // Diagnostics must never change a deletion result or expose file paths/tickets.
        try {
            extra ??= new();
            extra["taskId"] = taskId;
            PerformanceDiagnosticsRuntime.Service?.Record("Delete", "DeleteMedia", stage,
                durationMs, result, count, extra, operationId: $"delete-task-{taskId}");
        } catch { /* Optional diagnostic IO cannot fail a business operation. */ }
    }
}
