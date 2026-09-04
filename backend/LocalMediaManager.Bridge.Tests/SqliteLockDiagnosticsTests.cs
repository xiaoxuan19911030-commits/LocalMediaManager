using Microsoft.Data.Sqlite;
using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class SqliteLockDiagnosticsTests
{
    [Fact]
    public void Disabled_does_not_create_scope_or_output()
    {
        string? previous = Environment.GetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS");
        var lines = new List<string>();
        try
        {
            Environment.SetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS", null);
            SqliteLockDiagnostics.TestSink = lines.Add;
            using SqliteLockDiagnostics.TransactionScope? scope = SqliteLockDiagnostics.Begin("Test", "Disabled");
            Assert.Null(scope);
            Assert.Empty(lines);
        }
        finally
        {
            SqliteLockDiagnostics.TestSink = null;
            Environment.SetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS", previous);
        }
    }

    [Fact]
    public void Transaction_records_begin_first_write_and_commit_with_one_id()
    {
        string? previous = Environment.GetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS");
        var lines = new List<string>();
        try
        {
            Environment.SetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS", "1");
            SqliteLockDiagnostics.TestSink = lines.Add;
            using (SqliteLockDiagnostics.TransactionScope scope = SqliteLockDiagnostics.Begin("Test", "Commit", 7, 9)!)
            {
                scope.MarkRead();
                scope.MarkWrite("movie write", "Movies");
                scope.Complete("commit");
            }
            string line = Assert.Single(lines, value => value.StartsWith("SQLiteTxn ", StringComparison.Ordinal));
            Assert.Contains("module=Test", line);
            Assert.Contains("method=Commit", line);
            Assert.Contains("taskId=7", line);
            Assert.Contains("movieId=9", line);
            Assert.Contains("result=commit", line);
            Assert.Contains("writes=1", line);
            Assert.Contains("reads=1", line);
            Assert.Matches("txnId=[0-9]+", line);
            Assert.Contains("firstWrite=", line);
            Assert.Contains("writeHoldMs=", line);
        }
        finally
        {
            SqliteLockDiagnostics.TestSink = null;
            Environment.SetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS", previous);
        }
    }

    [Fact]
    public void Busy_exception_is_classified_without_changing_exception()
    {
        string? previous = Environment.GetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS");
        var lines = new List<string>();
        try
        {
            Environment.SetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS", "1");
            SqliteLockDiagnostics.TestSink = lines.Add;
            using (SqliteLockDiagnostics.TransactionScope scope = SqliteLockDiagnostics.Begin("Test", "Busy", 11, 12)!)
            {
                SqliteLockDiagnostics.ObserveException(new InvalidOperationException("database is locked"), "task update", worker: "TestWorker");
                scope.Complete("exception");
            }
            string line = Assert.Single(lines, value => value.StartsWith("SQLiteBusy ", StringComparison.Ordinal));
            Assert.Contains("module=Test", line);
            Assert.Contains("method=Busy", line);
            Assert.Contains("operation=task_update", line);
            Assert.Contains("worker=TestWorker", line);
        }
        finally
        {
            SqliteLockDiagnostics.TestSink = null;
            Environment.SetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS", previous);
        }
    }
}
