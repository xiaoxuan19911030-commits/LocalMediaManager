using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

[Collection(RuntimeDiagnosticsCollection.Name)]
public sealed class SqliteDiagnosticScanServiceTests
{
    [Fact]
    public async Task Existing_performance_session_is_reused_by_diagnostic_scan()
    {
        string root = CreateRoot();
        string database = Path.Combine(root, "app.db");
        await CreateDatabaseAsync(database, activeScan: false);
        using var performance = new PerformanceDiagnosticsService(root, database);
        await performance.StartAsync(new("test", null, null, null));
        using var libraries = new LibraryWorkflowService(database);
        using var diagnostic = new SqliteDiagnosticScanService(database, libraries, performance);
        try
        {
            DiagnosticScanStatus result = await diagnostic.StartAsync(1);
            Assert.Equal("Running", result.State);
            Assert.True(performance.Enabled);
        }
        finally
        {
            diagnostic.Dispose();
            performance.Stop();
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task Active_scan_is_rejected_with_explicit_conflict()
    {
        string root = CreateRoot();
        string database = Path.Combine(root, "app.db");
        await CreateDatabaseAsync(database, activeScan: true);
        using var performance = new PerformanceDiagnosticsService(root, database);
        using var libraries = new LibraryWorkflowService(database);
        using var diagnostic = new SqliteDiagnosticScanService(database, libraries, performance);
        try
        {
            InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => diagnostic.StartAsync(1));
            Assert.Contains("任务 #", error.Message);
            Assert.Contains("正在进行", error.Message);
            Assert.False(performance.Enabled);
        }
        finally { DeleteRoot(root); }
    }

    private static async Task CreateDatabaseAsync(string path, bool activeScan)
    {
        await using var connection = new SqliteConnection($"Data Source={path};Cache=Private");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE Libraries(Id INTEGER PRIMARY KEY, IsEnabled INTEGER NOT NULL);
            CREATE TABLE Tasks(Id INTEGER PRIMARY KEY AUTOINCREMENT, TaskType TEXT NOT NULL, Status TEXT NOT NULL,
              Stage TEXT NOT NULL, Progress REAL NOT NULL, TotalItems INTEGER NOT NULL, CompletedItems INTEGER NOT NULL,
              PayloadJson TEXT NOT NULL, CreatedAt TEXT NOT NULL, UpdatedAt TEXT NOT NULL);
            CREATE TABLE TaskLogs(Id INTEGER PRIMARY KEY AUTOINCREMENT, TaskId INTEGER NOT NULL, Level TEXT NOT NULL,
              Message TEXT NOT NULL, CreatedAt TEXT NOT NULL);
            INSERT INTO Libraries(Id, IsEnabled) VALUES(1, 1);
            """ + (activeScan ? "INSERT INTO Tasks(TaskType,Status,Stage,Progress,TotalItems,CompletedItems,PayloadJson,CreatedAt,UpdatedAt) VALUES('Scan','Running','Running',0,1,0,'{}','now','now');" : string.Empty);
        await command.ExecuteNonQueryAsync();
    }

    private static string CreateRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-diagnostic-scan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void DeleteRoot(string root)
    {
        try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
    }
}
