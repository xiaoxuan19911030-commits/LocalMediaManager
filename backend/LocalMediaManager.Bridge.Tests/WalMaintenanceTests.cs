using Microsoft.Data.Sqlite;
using System.Collections.Concurrent;
using System.Diagnostics;
using Xunit;
using Xunit.Abstractions;

namespace LocalMediaManager.Bridge.Tests;

public sealed class WalMaintenanceTests
{
    private readonly ITestOutputHelper _output;

    public WalMaintenanceTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task FreshDatabaseIsCreatedInPersistentWalMode()
    {
        string root = NewRoot("fresh-wal");
        try {
            await DatabaseUpgradeRunner.InitializeFreshAsync(root);
            string database = Database(root);

            await using var connection = Open(database, SqliteOpenMode.ReadWrite);
            await connection.OpenAsync();
            Assert.Equal("wal", await ScalarAsync(connection, "PRAGMA journal_mode"));
            (byte readVersion, byte writeVersion) = SqliteDatabaseMaintenance.ReadHeaderModes(database);
            Assert.Equal((byte)2, readVersion);
            Assert.Equal((byte)2, writeVersion);
            Assert.Equal("ok", (await SqliteDatabaseMaintenance.ValidateDatabaseAsync(database)).Integrity);
        } finally { Cleanup(root); }
    }

    [Fact]
    public async Task VerifiedBackupIncludesCommittedRowsStillInWal()
    {
        string root = NewRoot("backup-wal");
        string source = Database(root);
        string backup = Path.Combine(root, "backup", "LocalMediaManager.db");
        try {
            await DatabaseUpgradeRunner.InitializeFreshAsync(root);
            await using var writer = Open(source, SqliteOpenMode.ReadWrite);
            await writer.OpenAsync();
            await ExecuteAsync(writer, "PRAGMA wal_autocheckpoint=0");
            await ExecuteAsync(writer, "INSERT OR REPLACE INTO DatabaseMetadata(Key,Value) VALUES('BackupWalProbe','committed-in-wal')");
            Assert.True(File.Exists(source + "-wal"));

            await SqliteDatabaseMaintenance.CreateVerifiedBackupAsync(source, backup);

            await using var restored = Open(backup, SqliteOpenMode.ReadOnly);
            await restored.OpenAsync();
            Assert.Equal("committed-in-wal", await ScalarAsync(restored,
                "SELECT Value FROM DatabaseMetadata WHERE Key='BackupWalProbe'"));
            Assert.Equal("ok", await ScalarAsync(restored, "PRAGMA integrity_check"));
        } finally { Cleanup(root); }
    }

    [Fact]
    public async Task VerifiedBackupNeverOverwritesExistingHistory()
    {
        string root = NewRoot("backup-no-overwrite");
        string backup = Path.Combine(root, "backup", "LocalMediaManager.db");
        try {
            await DatabaseUpgradeRunner.InitializeFreshAsync(root);
            Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
            await File.WriteAllTextAsync(backup, "protected-history");

            await Assert.ThrowsAsync<IOException>(() =>
                SqliteDatabaseMaintenance.CreateVerifiedBackupAsync(Database(root), backup));
            Assert.Equal("protected-history", await File.ReadAllTextAsync(backup));
        } finally { Cleanup(root); }
    }

    [Fact]
    public async Task VerifiedBackupDuringContinuousWalWritesRemainsValidWithoutStoppingWriter()
    {
        string root = NewRoot("backup-concurrent-writes");
        string source = Database(root);
        string backup = Path.Combine(root, "backup", "LocalMediaManager.db");
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var writeDurations = new ConcurrentQueue<double>();
        int completedWrites = 0;
        try {
            await DatabaseUpgradeRunner.InitializeFreshAsync(root);
            await using (var seed = Open(source, SqliteOpenMode.ReadWrite)) {
                await seed.OpenAsync();
                await ExecuteAsync(seed, "CREATE TABLE BackupLoad(Id INTEGER PRIMARY KEY, Payload BLOB NOT NULL)");
                await ExecuteAsync(seed, "INSERT INTO BackupLoad(Id,Payload) VALUES(1,zeroblob(16777216))");
            }

            Task writer = Task.Run(async () => {
                await using var connection = Open(source, SqliteOpenMode.ReadWrite);
                await connection.OpenAsync(stop.Token);
                while (!stop.IsCancellationRequested) {
                    int next = Volatile.Read(ref completedWrites) + 1;
                    var elapsed = Stopwatch.StartNew();
                    await ExecuteAsync(connection,
                        $"INSERT OR REPLACE INTO DatabaseMetadata(Key,Value) VALUES('BackupConcurrentProbe','{next}')",
                        stop.Token);
                    elapsed.Stop();
                    Volatile.Write(ref completedWrites, next);
                    writeDurations.Enqueue(elapsed.Elapsed.TotalMilliseconds);
                    await Task.Delay(2, stop.Token);
                }
            }, stop.Token);

            await WaitForWritesAsync(() => Volatile.Read(ref completedWrites), 5, stop.Token);
            int writesBeforeBackup = Volatile.Read(ref completedWrites);
            var backupElapsed = Stopwatch.StartNew();
            await SqliteDatabaseMaintenance.CreateVerifiedBackupAsync(source, backup, stop.Token);
            backupElapsed.Stop();
            await WaitForWritesAsync(() => Volatile.Read(ref completedWrites), writesBeforeBackup + 5, stop.Token);
            stop.Cancel();
            try { await writer; } catch (OperationCanceledException) { }

            DatabaseValidation validation = await SqliteDatabaseMaintenance.ValidateDatabaseAsync(backup);
            Assert.Equal("ok", validation.Integrity);
            Assert.True(Volatile.Read(ref completedWrites) >= writesBeforeBackup + 5);
            double maxWriteMs = writeDurations.DefaultIfEmpty(0).Max();
            Assert.True(maxWriteMs < 10_000, $"Backup caused an excessive writer delay: {maxWriteMs:F1} ms.");
            _output.WriteLine(
                "backupElapsedMs={0:F1}; writesBefore={1}; writesAfter={2}; maxWriterMs={3:F1}",
                backupElapsed.Elapsed.TotalMilliseconds, writesBeforeBackup,
                Volatile.Read(ref completedWrites), maxWriteMs);
        } finally { stop.Cancel(); Cleanup(root); }
    }

    [Fact]
    public async Task WalEnableRequiresBothExplicitConfirmations()
    {
        string root = NewRoot("wal-preview");
        try {
            await CreateDeleteDatabaseAsync(root);

            WalMaintenanceReport report = await WalMaintenanceRunner.EnableAsync(root, confirm: true, offlineAcknowledged: false);

            Assert.Equal("Preview", report.Status);
            await using var connection = Open(Database(root), SqliteOpenMode.ReadWrite);
            await connection.OpenAsync();
            Assert.Equal("delete", await ScalarAsync(connection, "PRAGMA journal_mode"));
            Assert.False(Directory.Exists(Path.Combine(root, "data", "backups")));
        } finally { Cleanup(root); }
    }

    [Fact]
    public async Task ConfirmedOfflineWalEnableCreatesBackupAndPreservesKeyCounts()
    {
        string root = NewRoot("wal-enable");
        try {
            await CreateDeleteDatabaseAsync(root);

            WalMaintenanceReport report = await WalMaintenanceRunner.EnableAsync(root, confirm: true, offlineAcknowledged: true);

            Assert.Equal("Completed", report.Status);
            Assert.Equal("delete", report.JournalModeBefore);
            Assert.Equal("wal", report.JournalModeAfter);
            Assert.Equal((byte)2, report.HeaderReadVersion);
            Assert.Equal((byte)2, report.HeaderWriteVersion);
            Assert.NotNull(report.Backup);
            Assert.True(File.Exists(report.Backup));
            Assert.NotNull(report.Audit);
            Assert.True(File.Exists(report.Audit));
            Assert.Equal(report.Before!.KeyTableCounts, report.After!.KeyTableCounts);
            Assert.Equal("ok", (await SqliteDatabaseMaintenance.ValidateDatabaseAsync(report.Backup!)).Integrity);
        } finally { Cleanup(root); }
    }

    [Fact]
    public async Task AlreadyWalDatabaseIsVerifiedWithoutCreatingAnotherBackup()
    {
        string root = NewRoot("wal-existing");
        try {
            await DatabaseUpgradeRunner.InitializeFreshAsync(root);

            WalMaintenanceReport report = await WalMaintenanceRunner.EnableAsync(root, confirm: true, offlineAcknowledged: true);

            Assert.Equal("Completed", report.Status);
            Assert.Equal("wal", report.JournalModeAfter);
            Assert.Null(report.Backup);
            Assert.Contains("already uses WAL", report.Message, StringComparison.OrdinalIgnoreCase);
        } finally { Cleanup(root); }
    }

    [Fact]
    public async Task WalEnableStopsWhenAnotherConnectionHoldsAReadTransaction()
    {
        string root = NewRoot("wal-active-reader");
        try {
            await CreateDeleteDatabaseAsync(root);
            await using var reader = Open(Database(root), SqliteOpenMode.ReadWrite);
            await reader.OpenAsync();
            await using var transaction = await reader.BeginTransactionAsync();
            await using var command = reader.CreateCommand();
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = "SELECT COUNT(*) FROM Movies";
            _ = await command.ExecuteScalarAsync();

            WalMaintenanceException exception = await Assert.ThrowsAsync<WalMaintenanceException>(() =>
                WalMaintenanceRunner.EnableAsync(root, confirm: true, offlineAcknowledged: true));

            Assert.Equal("Failed", exception.Report.Status);
            Assert.Contains("locked", exception.Report.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("delete", exception.Report.JournalModeAfter);
            Assert.Equal((byte)1, exception.Report.HeaderReadVersion);
            Assert.Equal((byte)1, exception.Report.HeaderWriteVersion);
            Assert.True(File.Exists(exception.Report.Audit));
            Assert.NotNull(exception.Report.Backup);
            Assert.True(File.Exists(exception.Report.Backup));
            Assert.Equal("delete", await ScalarAsync(reader, "PRAGMA journal_mode"));
            await transaction.RollbackAsync();
        } finally { Cleanup(root); }
    }

    private static async Task CreateDeleteDatabaseAsync(string root)
    {
        await DatabaseUpgradeRunner.InitializeFreshAsync(root);
        string database = Database(root);
        SqliteConnection.ClearAllPools();
        await using var connection = Open(database, SqliteOpenMode.ReadWrite);
        await connection.OpenAsync();
        Assert.Equal("delete", await ScalarAsync(connection, "PRAGMA journal_mode=DELETE"));
    }

    private static SqliteConnection Open(string database, SqliteOpenMode mode) =>
        new(SqliteDatabaseMaintenance.MaintenanceConnection(database, mode).ToString());

    private static async Task ExecuteAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken = default)
    {
        await using var command = connection.CreateCommand(); command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task WaitForWritesAsync(Func<int> count, int expected, CancellationToken cancellationToken)
    {
        while (count() < expected) await Task.Delay(5, cancellationToken);
    }

    private static async Task<string?> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand(); command.CommandText = sql;
        return Convert.ToString(await command.ExecuteScalarAsync())?.ToLowerInvariant();
    }

    private static string NewRoot(string name)
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-wal-maintenance-tests", name, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static string Database(string root) => Path.Combine(root, "data", "LocalMediaManager.db");

    private static void Cleanup(string root)
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}
