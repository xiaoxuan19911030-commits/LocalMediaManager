using Microsoft.Data.Sqlite;
using LocalMediaManager.Bridge;
using System.IO.Compression;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

[Collection(RuntimeDiagnosticsCollection.Name)]
public sealed class SqliteLockDiagnosticsTests
{
    [Fact]
    public void Runtime_session_enables_and_disables_without_environment_variable()
    {
        string? previous = Environment.GetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS");
        try
        {
            Environment.SetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS", null);
            SqliteLockDiagnostics.EndRuntimeSession("missing");
            Assert.False(SqliteLockDiagnostics.Enabled);
            SqliteLockDiagnostics.BeginRuntimeSession("session-test");
            Assert.True(SqliteLockDiagnostics.Enabled);
            Assert.Equal("session-test", SqliteLockDiagnostics.RuntimeSessionId);
            SqliteLockDiagnostics.EndRuntimeSession("wrong");
            Assert.True(SqliteLockDiagnostics.Enabled);
            SqliteLockDiagnostics.EndRuntimeSession("session-test");
            Assert.False(SqliteLockDiagnostics.Enabled);
        }
        finally
        {
            SqliteLockDiagnostics.EndRuntimeSession("session-test");
            Environment.SetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS", previous);
        }
    }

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
            string line = Assert.Single(lines, value => value.StartsWith("SQLiteTxn ", StringComparison.Ordinal)
                && value.Contains("module=Test", StringComparison.Ordinal)
                && value.Contains("method=Commit", StringComparison.Ordinal)
                && value.Contains("taskId=7", StringComparison.Ordinal)
                && value.Contains("movieId=9", StringComparison.Ordinal));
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

    [Fact]
    public void Enabled_transaction_links_operation_connection_and_begin_event()
    {
        string? previous = Environment.GetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS");
        var lines = new List<string>();
        string path = Path.Combine(Path.GetTempPath(), $"lmm-lock-diagnostics-{Guid.NewGuid():N}.db");
        try
        {
            Environment.SetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS", "1");
            SqliteLockDiagnostics.TestSink = lines.Add;
            using SqliteConnection connection = new($"Data Source={path};Mode=ReadWriteCreate;Cache=Private");
            connection.Open();
            SqliteLockDiagnostics.AttachConnection(connection, "Test", "write");
            using SqliteTransaction transaction = connection.BeginTransaction();
            using (SqliteLockDiagnostics.TransactionScope scope = SqliteLockDiagnostics.Begin("Test", "Linked", 21, 22, transaction)!)
            {
                scope.MarkWrite("update", "Movies");
                scope.Complete("commit");
            }
            Assert.Contains(lines, value => value.StartsWith("SQLiteTxnBegin ", StringComparison.Ordinal)
                && value.Contains("connectionId=") && value.Contains("transactionId="));
            Assert.Contains(lines, value => value.StartsWith("SQLiteTxn ", StringComparison.Ordinal)
                && value.Contains("operationId=-"));
        }
        finally
        {
            SqliteLockDiagnostics.TestSink = null;
            Environment.SetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS", previous);
            try { File.Delete(path); } catch { }
        }
    }

    [Fact]
    public void Busy_attempt_and_cancellation_are_distinct_and_do_not_change_control_flow()
    {
        string? previous = Environment.GetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS");
        var lines = new List<string>();
        try
        {
            Environment.SetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS", "1");
            SqliteLockDiagnostics.TestSink = lines.Add;
            SqliteLockDiagnostics.ObserveBusyAttempt("update", 2, 12.5, false, 5);
            SqliteLockDiagnostics.ObserveBusyAttempt("update", 4, 31.5, true, 5);
            SqliteLockDiagnostics.ObserveCancellation("update", "TestWorker", 3);
            Assert.Contains(lines, value => value.StartsWith("SQLiteBusyAttempt ", StringComparison.Ordinal)
                && value.Contains("attempt=2") && value.Contains("result" ) && value.Contains("sqliteErrorCode=5"));
            Assert.Contains(lines, value => value.StartsWith("SQLiteBusyAttempt ", StringComparison.Ordinal)
                && value.Contains("attempt=4") && value.Contains("final=True"));
            Assert.Contains(lines, value => value.StartsWith("SQLiteCancelled ", StringComparison.Ordinal)
                && value.Contains("cancelled=True"));
        }
        finally
        {
            SqliteLockDiagnostics.TestSink = null;
            Environment.SetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS", previous);
        }
    }

    [Fact]
    public async Task Performance_export_contains_correlated_sqlite_events()
    {
        string? previous = Environment.GetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS");
        string root = Path.Combine(Path.GetTempPath(), "lmm-sqlite-export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var service = new PerformanceDiagnosticsService(root, Path.Combine(root, "missing.db"));
        try
        {
            Environment.SetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS", "1");
            PerformanceSessionInfo started = await service.StartAsync(new("test", null, null, null));
            PerformanceDiagnosticsRuntime.Service = service;
            using (service.PushOperation("sqlite-export-operation"))
            {
                using SqliteLockDiagnostics.TransactionScope scope = SqliteLockDiagnostics.Begin("Export", "Write", 31, 41)!;
                scope.MarkWrite("update", "Movies");
                scope.Complete("commit");
                SqliteLockDiagnostics.ObserveBusyAttempt("update", 1, 3.5, false, 5);
                SqliteLockDiagnostics.ObserveBusyAttempt("update", 2, 4.5, true, 5);
                SqliteLockDiagnostics.ObserveCancellation("update", "test-worker", 3);
            }
            service.Stop();
            PerformanceExportResult export = service.CreateExport(true);
            using ZipArchive archive = ZipFile.OpenRead(export.Path);
            string log = string.Join("\n", archive.Entries
                .Where(entry => entry.Name.StartsWith("performance-", StringComparison.OrdinalIgnoreCase))
                .Select(entry =>
                {
                    using StreamReader reader = new(entry.Open());
                    return reader.ReadToEnd();
                }));
            Assert.Contains("SQLiteTxn", log);
            Assert.Contains("SQLiteBusyAttempt", log);
            Assert.Contains("SQLiteCancelled", log);
            Assert.Contains("sqlite-export-operation", log);
            Assert.Contains("transactionId", log);
            Assert.Contains("connectionId", log);
            Assert.Contains("operationId", log);
            Assert.DoesNotContain("Authorization", log, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Cookie", log, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Token", log, StringComparison.OrdinalIgnoreCase);
            Assert.True(started.SessionId.Length > 0);
        }
        finally
        {
            PerformanceDiagnosticsRuntime.Service = null;
            Environment.SetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS", previous);
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public async Task Isolated_two_connection_write_conflict_links_busy_to_transactions()
    {
        string? previous = Environment.GetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS");
        string path = Path.Combine(Path.GetTempPath(), $"lmm-lock-contention-{Guid.NewGuid():N}.db");
        var lines = new List<string>();
        try
        {
            Environment.SetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS", "1");
            SqliteLockDiagnostics.TestSink = lines.Add;
            await using (SqliteConnection setup = new($"Data Source={path};Cache=Private;Mode=ReadWriteCreate"))
            {
                await setup.OpenAsync();
                await using SqliteCommand create = setup.CreateCommand();
                create.CommandText = "CREATE TABLE Items(Id INTEGER PRIMARY KEY, Value TEXT);";
                await create.ExecuteNonQueryAsync();
            }
            await using SqliteConnection holder = new($"Data Source={path};Cache=Private;Mode=ReadWriteCreate;Default Timeout=1");
            await using SqliteConnection waiter = new($"Data Source={path};Cache=Private;Mode=ReadWriteCreate;Default Timeout=1");
            await holder.OpenAsync();
            await waiter.OpenAsync();
            await using SqliteTransaction holderTransaction = (SqliteTransaction)await holder.BeginTransactionAsync();
            SqliteLockDiagnostics.AttachConnection(holder, "Contention", "write");
            using (SqliteLockDiagnostics.TransactionScope holderScope = SqliteLockDiagnostics.Begin("Contention", "Holder", transaction: holderTransaction)!)
            {
                await using SqliteCommand hold = holder.CreateCommand();
                hold.Transaction = holderTransaction;
                hold.CommandText = "INSERT INTO Items(Value) VALUES ('holder');";
                await hold.ExecuteNonQueryAsync();
                holderScope.MarkWrite("insert", "Other");

                SqliteLockDiagnostics.AttachConnection(waiter, "Contention", "write");
                using (SqliteLockDiagnostics.TransactionScope waiterScope = SqliteLockDiagnostics.Begin("Contention", "Waiter")!)
                {
                    await using SqliteCommand blocked = waiter.CreateCommand();
                    blocked.CommandTimeout = 1;
                    blocked.CommandText = "INSERT INTO Items(Value) VALUES ('waiter');";
                    SqliteException error = await Assert.ThrowsAsync<SqliteException>(() => blocked.ExecuteNonQueryAsync());
                    Assert.True(SqliteLockDiagnostics.IsBusy(error));
                    SqliteLockDiagnostics.ObserveBusyAttempt("insert", 1, 1, true, error.SqliteErrorCode);
                    SqliteLockDiagnostics.ObserveException(error, "insert");
                    waiterScope.Complete("failed");
                }
                holderScope.Complete("commit");
            }
            await holderTransaction.CommitAsync();
            string busy = lines.First(line => line.StartsWith("SQLiteBusy ", StringComparison.Ordinal));
            Assert.Contains("transactionId=", busy);
            Assert.Contains("connectionId=", busy);
            Assert.Contains(lines, line => line.StartsWith("SQLiteBusyAttempt ", StringComparison.Ordinal) && line.Contains("final=True"));
            Assert.Contains(lines, line => line.StartsWith("SQLiteTxn ", StringComparison.Ordinal) && line.Contains("result=failed"));
            Assert.Contains(lines, line => line.StartsWith("SQLiteTxn ", StringComparison.Ordinal) && line.Contains("result=commit"));
        }
        finally
        {
            SqliteLockDiagnostics.TestSink = null;
            Environment.SetEnvironmentVariable("LMM_SQLITE_LOCK_DIAGNOSTICS", previous);
            try { File.Delete(path); } catch { }
        }
    }
}
