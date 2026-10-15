using Microsoft.Data.Sqlite;
using System.Text.Json;

internal static class SqliteDatabaseMaintenance
{
    private static readonly string[] KeyTables =
        ["Movies", "MediaFiles", "Actors", "MovieActors", "Libraries", "Tags", "MovieTags", "Images", "Tasks"];

    internal static SqliteConnectionStringBuilder MaintenanceConnection(string database, SqliteOpenMode mode) => new() {
        DataSource = database,
        Mode = mode,
        Cache = SqliteCacheMode.Private,
        Pooling = false,
        DefaultTimeout = 1,
    };

    internal static async Task<string> CreateVerifiedBackupAsync(
        string sourcePath, string targetPath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(sourcePath)) throw new FileNotFoundException("SQLite source database was not found.", sourcePath);
        if (File.Exists(targetPath)) throw new IOException($"Refusing to overwrite an existing database backup: {targetPath}");
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);

        try {
            await using var source = new SqliteConnection(MaintenanceConnection(sourcePath, SqliteOpenMode.ReadWrite).ToString());
            await using var target = new SqliteConnection(MaintenanceConnection(targetPath, SqliteOpenMode.ReadWriteCreate).ToString());
            await source.OpenAsync(cancellationToken);
            await target.OpenAsync(cancellationToken);
            source.BackupDatabase(target);
            await target.CloseAsync();
            await source.CloseAsync();

            await ValidateDatabaseAsync(targetPath, cancellationToken);
            return targetPath;
        } catch {
            SqliteConnection.ClearAllPools();
            TryDeleteIncompleteBackup(targetPath);
            throw;
        }
    }

    internal static async Task<DatabaseValidation> ValidateDatabaseAsync(
        string database, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(MaintenanceConnection(database, SqliteOpenMode.ReadWrite).ToString());
        await connection.OpenAsync(cancellationToken);
        string integrity = Convert.ToString(await ScalarAsync(connection, "PRAGMA integrity_check", cancellationToken)) ?? "unknown";
        long foreignKeyErrors = await CountRowsAsync(connection, "PRAGMA foreign_key_check", cancellationToken);
        if (!integrity.Equals("ok", StringComparison.OrdinalIgnoreCase) || foreignKeyErrors != 0)
            throw new InvalidDataException($"SQLite validation failed: integrity={integrity}; foreignKeys={foreignKeyErrors}.");
        return new(integrity, foreignKeyErrors, await ReadKeyTableCountsAsync(connection, cancellationToken));
    }

    internal static async Task<string> ReadJournalModeAsync(
        SqliteConnection connection, CancellationToken cancellationToken = default) =>
        (Convert.ToString(await ScalarAsync(connection, "PRAGMA journal_mode", cancellationToken)) ?? "unknown").ToLowerInvariant();

    internal static (byte ReadVersion, byte WriteVersion) ReadHeaderModes(string database)
    {
        Span<byte> header = stackalloc byte[20];
        using FileStream stream = new(database, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Read(header) != header.Length) throw new InvalidDataException("SQLite database header is incomplete.");
        return (header[19], header[18]);
    }

    internal static void EnsureWalHeader(string database)
    {
        (byte readVersion, byte writeVersion) = ReadHeaderModes(database);
        if (readVersion != 2 || writeVersion != 2)
            throw new InvalidDataException($"SQLite WAL header verification failed: read={readVersion}; write={writeVersion}.");
    }

    internal static StorageCheck InspectStorage(string database)
    {
        string fullPath = Path.GetFullPath(database);
        string root = Path.GetPathRoot(fullPath) ?? throw new InvalidOperationException("Database storage root could not be resolved.");
        DriveInfo drive = new(root);
        if (OperatingSystem.IsWindows() && drive.DriveType != DriveType.Fixed)
            throw new NotSupportedException($"WAL maintenance requires a local fixed drive; detected {drive.DriveType}.");

        string fileSystem = drive.DriveFormat;
        string mountPoint = root;
        if (OperatingSystem.IsLinux()) {
            (mountPoint, fileSystem) = ReadLinuxMount(fullPath);
            drive = new DriveInfo(mountPoint);
            string normalized = fileSystem.ToLowerInvariant();
            string[] unsupported = ["nfs", "nfs4", "cifs", "smbfs", "sshfs", "9p", "fuse.sshfs"];
            if (unsupported.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                throw new NotSupportedException($"WAL maintenance is not supported on network filesystem '{fileSystem}'.");
        }

        long databaseBytes = new FileInfo(fullPath).Length;
        long requiredBytes = Math.Max(databaseBytes * 2 + 64L * 1024 * 1024, 128L * 1024 * 1024);
        if (drive.AvailableFreeSpace < requiredBytes)
            throw new IOException($"Insufficient free space for verified backup and WAL transition: required={requiredBytes}; available={drive.AvailableFreeSpace}.");
        return new(fileSystem, mountPoint, drive.AvailableFreeSpace, requiredBytes);
    }

    private static async Task<IReadOnlyDictionary<string, long>> ReadKeyTableCountsAsync(
        SqliteConnection connection, CancellationToken cancellationToken)
    {
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (string table in KeyTables) {
            await using var exists = connection.CreateCommand();
            exists.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$name";
            exists.Parameters.AddWithValue("$name", table);
            if (Convert.ToInt64(await exists.ExecuteScalarAsync(cancellationToken)) == 0) continue;
            await using var count = connection.CreateCommand();
            count.CommandText = $"SELECT COUNT(*) FROM \"{table}\"";
            counts[table] = Convert.ToInt64(await count.ExecuteScalarAsync(cancellationToken));
        }
        return counts;
    }

    private static async Task<object?> ScalarAsync(SqliteConnection connection, string sql, CancellationToken token)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(token);
    }

    private static async Task<long> CountRowsAsync(SqliteConnection connection, string sql, CancellationToken token)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(token);
        long count = 0;
        while (await reader.ReadAsync(token)) count++;
        return count;
    }

    private static (string MountPoint, string FileSystem) ReadLinuxMount(string fullPath)
    {
        string? bestMount = null;
        string? bestType = null;
        foreach (string line in File.ReadLines("/proc/self/mountinfo")) {
            string[] halves = line.Split(" - ", 2, StringSplitOptions.None);
            if (halves.Length != 2) continue;
            string[] left = halves[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string[] right = halves[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (left.Length < 5 || right.Length < 1) continue;
            string mount = left[4].Replace("\\040", " ");
            if (!fullPath.StartsWith(mount.TrimEnd('/') + "/", StringComparison.Ordinal) && !fullPath.Equals(mount, StringComparison.Ordinal)) continue;
            if (bestMount is null || mount.Length > bestMount.Length) { bestMount = mount; bestType = right[0]; }
        }
        if (bestMount is null || bestType is null) throw new InvalidOperationException("Database filesystem mount could not be identified.");
        return (bestMount, bestType);
    }

    private static void TryDeleteIncompleteBackup(string targetPath)
    {
        foreach (string path in new[] { targetPath, targetPath + "-wal", targetPath + "-shm" }) {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}

internal sealed record DatabaseValidation(
    string Integrity,
    long ForeignKeyErrors,
    IReadOnlyDictionary<string, long> KeyTableCounts);

internal sealed record StorageCheck(string FileSystem, string MountPoint, long AvailableBytes, long RequiredBytes);

internal static class WalMaintenanceRunner
{
    internal static async Task<WalMaintenanceReport> StatusAsync(string dataRoot, CancellationToken cancellationToken = default)
    {
        string database = ResolveDatabase(dataRoot);
        await using var connection = new SqliteConnection(SqliteDatabaseMaintenance.MaintenanceConnection(database, SqliteOpenMode.ReadWrite).ToString());
        await connection.OpenAsync(cancellationToken);
        string mode = await SqliteDatabaseMaintenance.ReadJournalModeAsync(connection, cancellationToken);
        (byte readVersion, byte writeVersion) = SqliteDatabaseMaintenance.ReadHeaderModes(database);
        return new("Status", database, null, null, mode, mode, readVersion, writeVersion, null, null, null,
            "Status inspection completed; no journal mode change was requested.");
    }

    internal static async Task<WalMaintenanceReport> EnableAsync(
        string dataRoot, bool confirm, bool offlineAcknowledged, CancellationToken cancellationToken = default)
    {
        string database = ResolveDatabase(dataRoot);
        if (!confirm || !offlineAcknowledged)
            return new("Preview", database, null, null, "unknown", "unknown", 0, 0, null, null, null,
                "No change applied. Stop all LMM instances and rerun with --confirm --offline.");

        string stamp = DateTimeOffset.Now.ToString("yyyyMMdd_HHmmss_fff");
        string backup = Path.Combine(dataRoot, "data", "backups", "database", $"wal_enable_{stamp}", "LocalMediaManager.db");
        string auditDirectory = Path.Combine(dataRoot, "data", "reports", $"wal_enable_{stamp}");
        string audit = Path.Combine(auditDirectory, "wal-maintenance.json");
        Directory.CreateDirectory(auditDirectory);
        string beforeMode = "unknown";
        DatabaseValidation? before = null;
        StorageCheck? storage = null;
        try {
            storage = SqliteDatabaseMaintenance.InspectStorage(database);
            SqliteConnection.ClearAllPools();
            before = await SqliteDatabaseMaintenance.ValidateDatabaseAsync(database, cancellationToken);
            await using (var inspection = new SqliteConnection(SqliteDatabaseMaintenance.MaintenanceConnection(database, SqliteOpenMode.ReadWrite).ToString())) {
                await inspection.OpenAsync(cancellationToken);
                beforeMode = await SqliteDatabaseMaintenance.ReadJournalModeAsync(inspection, cancellationToken);
            }
            if (beforeMode.Equals("wal", StringComparison.OrdinalIgnoreCase)) {
                SqliteDatabaseMaintenance.EnsureWalHeader(database);
                (byte existingReadVersion, byte existingWriteVersion) = SqliteDatabaseMaintenance.ReadHeaderModes(database);
                var alreadyWal = new WalMaintenanceReport("Completed", database, null, audit, beforeMode, beforeMode,
                    existingReadVersion, existingWriteVersion, storage, before, before,
                    "Database already uses WAL; no mode switch or backup was necessary.");
                await WriteAuditAsync(audit, alreadyWal, cancellationToken);
                return alreadyWal;
            }
            await SqliteDatabaseMaintenance.CreateVerifiedBackupAsync(database, backup, cancellationToken);

            await using (var connection = new SqliteConnection(SqliteDatabaseMaintenance.MaintenanceConnection(database, SqliteOpenMode.ReadWrite).ToString())) {
                await connection.OpenAsync(cancellationToken);
                await ExecuteAsync(connection, "PRAGMA busy_timeout=0", cancellationToken);
                await ExecuteAsync(connection, "PRAGMA locking_mode=EXCLUSIVE", cancellationToken);
                await ExecuteAsync(connection, "BEGIN EXCLUSIVE", cancellationToken);
                await ExecuteAsync(connection, "ROLLBACK", cancellationToken);
                string result = Convert.ToString(await ScalarAsync(connection, "PRAGMA journal_mode=WAL", cancellationToken)) ?? "unknown";
                if (!result.Equals("wal", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"SQLite refused WAL mode; returned '{result}'.");
            }

            SqliteConnection.ClearAllPools();
            SqliteDatabaseMaintenance.EnsureWalHeader(database);
            DatabaseValidation after = await SqliteDatabaseMaintenance.ValidateDatabaseAsync(database, cancellationToken);
            if (!CountsEqual(before.KeyTableCounts, after.KeyTableCounts))
                throw new InvalidDataException("Key business table counts changed during WAL transition.");

            await using var reopened = new SqliteConnection(SqliteDatabaseMaintenance.MaintenanceConnection(database, SqliteOpenMode.ReadWrite).ToString());
            await reopened.OpenAsync(cancellationToken);
            string persisted = await SqliteDatabaseMaintenance.ReadJournalModeAsync(reopened, cancellationToken);
            if (!persisted.Equals("wal", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"WAL mode did not persist after reconnect; journal_mode={persisted}.");
            (byte readVersion, byte writeVersion) = SqliteDatabaseMaintenance.ReadHeaderModes(database);
            var report = new WalMaintenanceReport("Completed", database, backup, audit, beforeMode, persisted,
                readVersion, writeVersion, storage, before, after, "WAL enabled and verified after reconnect.");
            await WriteAuditAsync(audit, report, cancellationToken);
            return report;
        } catch (Exception exception) {
            (string observedMode, byte observedReadVersion, byte observedWriteVersion) =
                await ObserveDatabaseStateAsync(database);
            var failed = new WalMaintenanceReport("Failed", database, File.Exists(backup) ? backup : null, audit,
                beforeMode, observedMode, observedReadVersion, observedWriteVersion, storage, before, null,
                $"{exception.GetType().Name}: {exception.Message}");
            try { await WriteAuditAsync(audit, failed, CancellationToken.None); }
            catch (Exception auditException) {
                throw new WalMaintenanceException(failed with {
                    Message = $"{failed.Message}; audit write failed: {auditException.GetType().Name}: {auditException.Message}"
                }, exception);
            }
            throw new WalMaintenanceException(failed, exception);
        }
    }

    private static string ResolveDatabase(string dataRoot)
    {
        string database = Path.GetFullPath(Path.Combine(dataRoot, "data", "LocalMediaManager.db"));
        if (!File.Exists(database)) throw new FileNotFoundException("Local Media Manager database was not found.", database);
        return database;
    }

    private static bool CountsEqual(IReadOnlyDictionary<string, long> left, IReadOnlyDictionary<string, long> right) =>
        left.Count == right.Count && left.All(pair => right.TryGetValue(pair.Key, out long value) && value == pair.Value);

    private static async Task ExecuteAsync(SqliteConnection connection, string sql, CancellationToken token)
    {
        await using var command = connection.CreateCommand(); command.CommandText = sql; await command.ExecuteNonQueryAsync(token);
    }

    private static async Task<object?> ScalarAsync(SqliteConnection connection, string sql, CancellationToken token)
    {
        await using var command = connection.CreateCommand(); command.CommandText = sql; return await command.ExecuteScalarAsync(token);
    }

    private static async Task<(string JournalMode, byte ReadVersion, byte WriteVersion)> ObserveDatabaseStateAsync(
        string database)
    {
        string mode = "unknown";
        byte readVersion = 0;
        byte writeVersion = 0;
        try {
            (readVersion, writeVersion) = SqliteDatabaseMaintenance.ReadHeaderModes(database);
        } catch { }
        try {
            await using var connection = new SqliteConnection(
                SqliteDatabaseMaintenance.MaintenanceConnection(database, SqliteOpenMode.ReadWrite).ToString());
            await connection.OpenAsync();
            mode = await SqliteDatabaseMaintenance.ReadJournalModeAsync(connection);
        } catch { }
        return (mode, readVersion, writeVersion);
    }

    private static async Task WriteAuditAsync(string path, WalMaintenanceReport report, CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }), token);
    }
}

internal sealed record WalMaintenanceReport(
    string Status,
    string Database,
    string? Backup,
    string? Audit,
    string JournalModeBefore,
    string JournalModeAfter,
    byte HeaderReadVersion,
    byte HeaderWriteVersion,
    StorageCheck? Storage,
    DatabaseValidation? Before,
    DatabaseValidation? After,
    string Message);

internal sealed class WalMaintenanceException : Exception
{
    internal WalMaintenanceReport Report { get; }
    internal WalMaintenanceException(WalMaintenanceReport report, Exception inner) : base(report.Message, inner) => Report = report;
}
