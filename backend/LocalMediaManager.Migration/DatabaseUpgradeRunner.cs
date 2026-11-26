using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text;

internal static class DatabaseUpgradeRunner
{
    private const int PersonalRecommendationMigrationVersion = 24;
    private const string PersonalRecommendationMigrationName = "0024_PersonalRecommendationDuplicateIndexes";
    private const string PersonalRecommendationChecksumA = "1e9a4ddf3c8d13e876c16bc07aa47055f624e5e80f47bf40d5a36d990cb0c850";
    private const string PersonalRecommendationChecksumB = "4195bae9f21a0a72742388ab9f4b56b4eaf80e922a9a4286efb3902351ace89d";

    internal static async Task<IReadOnlyList<int>> InitializeFreshAsync(string dataRoot)
    {
        string database = Path.Combine(dataRoot, "data", "LocalMediaManager.db");
        Directory.CreateDirectory(Path.GetDirectoryName(database)!);
        if (File.Exists(database) && new FileInfo(database).Length > 0)
            throw new InvalidOperationException($"Refusing fresh initialization because database already exists: {database}");
        IReadOnlyList<int> applied;
        await using (var connection = new SqliteConnection(SqliteDatabaseMaintenance.MaintenanceConnection(
            database, SqliteOpenMode.ReadWriteCreate).ToString())) {
            await connection.OpenAsync();
            string journalMode = Convert.ToString(await ScalarAsync(connection, "PRAGMA journal_mode=WAL")) ?? "unknown";
            if (!journalMode.Equals("wal", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"New database requires WAL mode, but SQLite returned '{journalMode}'.");
            string first = Path.Combine(AppContext.BaseDirectory, "migrations", "0001_InitialSchema.sql");
            string sql = await File.ReadAllTextAsync(first);
            await using (var command = connection.CreateCommand()) { command.CommandText = sql; await command.ExecuteNonQueryAsync(); }
            await using (var record = connection.CreateCommand()) {
                record.CommandText = "INSERT INTO SchemaMigrations(Version,Name,AppliedAt,Checksum) VALUES(1,'0001_InitialSchema',$at,$checksum)";
                record.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
                record.Parameters.AddWithValue("$checksum", MigrationChecksum.Canonical(sql));
                await record.ExecuteNonQueryAsync();
            }
            applied = await ApplyPendingAsync(connection, Path.Combine(AppContext.BaseDirectory, "migrations"));
            // 0005_MetadataSyncWorkflow.sql seeds MetaTube enabled by historical convention;
            // disable it only on brand-new installations so fresh installs never fail on an unconfigured external service.
            await using (var freshMetaTube = connection.CreateCommand()) {
                freshMetaTube.CommandText = """
                    INSERT INTO AppSettings(Key,ValueJson,ValueType,UpdatedAt)
                    VALUES('metadata.metatube.enabled','false','boolean',$at)
                    ON CONFLICT(Key) DO UPDATE SET ValueJson='false',ValueType='boolean',UpdatedAt=excluded.UpdatedAt
                    """;
                freshMetaTube.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
                await freshMetaTube.ExecuteNonQueryAsync();
            }
        }
        SqliteConnection.ClearAllPools();
        SqliteDatabaseMaintenance.EnsureWalHeader(database);
        await using (var verify = new SqliteConnection(SqliteDatabaseMaintenance.MaintenanceConnection(
            database, SqliteOpenMode.ReadWrite).ToString())) {
            await verify.OpenAsync();
            string persisted = await SqliteDatabaseMaintenance.ReadJournalModeAsync(verify);
            if (!persisted.Equals("wal", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"New database WAL mode did not persist; journal_mode={persisted}.");
        }
        await SqliteDatabaseMaintenance.ValidateDatabaseAsync(database);
        return applied;
    }

    internal static async Task<DatabaseUpgradeReport> UpgradeAsync(
        string dataRoot, bool confirm, bool skipBackupWhenUpToDate = false)
    {
        string database = Path.Combine(dataRoot, "data", "LocalMediaManager.db");
        if (!File.Exists(database)) throw new FileNotFoundException("Local Media Manager database was not found.", database);
        if (!confirm) return new(database, null, [], "Preview", "Use --confirm to apply pending migrations.");

        string migrationDirectory = Path.Combine(AppContext.BaseDirectory, "migrations");
        if (skipBackupWhenUpToDate) {
            await using var preCheck = new SqliteConnection(new SqliteConnectionStringBuilder {
                DataSource = database,
                Mode = SqliteOpenMode.ReadOnly,
                Cache = SqliteCacheMode.Private,
                Pooling = false,
            }.ToString());
            await preCheck.OpenAsync();
            IReadOnlyList<int> fastPending = await ReadPendingVersionsAsync(preCheck, migrationDirectory);
            if (fastPending.Count == 0)
                return new(database, null, [], "Completed", "No pending migrations; startup backup skipped.");
        }

        string stamp = DateTimeOffset.Now.ToString("yyyyMMdd_HHmmss_fff");
        string backupRoot = Path.Combine(dataRoot, "data", "backups", "database");
        string backupDirectory = Path.Combine(backupRoot, $"upgrade_{stamp}");
        Directory.CreateDirectory(backupDirectory);
        string backup = Path.Combine(backupDirectory, "LocalMediaManager.db");
        // A confirmed upgrade always gets a verified snapshot, including the
        // no-pending-migration case unless the caller explicitly opts into
        // fast startup mode (--skip-backup-when-up-to-date).
        await SqliteDatabaseMaintenance.CreateVerifiedBackupAsync(database, backup);

        await using (var inspection = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = database,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
        }.ToString())) {
            await inspection.OpenAsync();
            IReadOnlyList<int> pending = await ReadPendingVersionsAsync(inspection, migrationDirectory);
            if (pending.Count == 0) {
                PruneUpgradeBackups(backupRoot, maxKeep: 10);
                return new(database, backup, [], "Completed", "No pending migrations; verified pre-upgrade backup created.");
            }
        }

        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = database,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
        }.ToString());
        await connection.OpenAsync();
        await ExecuteAsync(connection, "PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;");
        IReadOnlyList<int> applied = await ApplyPendingAsync(connection, migrationDirectory);
        string integrity = Convert.ToString(await ScalarAsync(connection, "PRAGMA integrity_check")) ?? "unknown";
        long foreignKeyErrors = await CountRowsAsync(connection, "PRAGMA foreign_key_check");
        if (!integrity.Equals("ok", StringComparison.OrdinalIgnoreCase) || foreignKeyErrors != 0)
            throw new InvalidDataException($"Database validation failed: integrity={integrity}, foreignKeys={foreignKeyErrors}.");
        PruneUpgradeBackups(backupRoot, maxKeep: 10);
        return new(database, backup, applied, "Completed", $"integrity={integrity}; foreignKeys={foreignKeyErrors}");
    }

    private static void PruneUpgradeBackups(string backupRoot, int maxKeep)
    {
        try {
            if (!Directory.Exists(backupRoot)) return;
            DirectoryInfo[] directories = new DirectoryInfo(backupRoot)
                .EnumerateDirectories("upgrade_*", SearchOption.TopDirectoryOnly)
                .OrderByDescending(dir => dir.LastWriteTimeUtc)
                .ThenByDescending(dir => dir.Name, StringComparer.Ordinal)
                .ToArray();
            foreach (DirectoryInfo stale in directories.Skip(Math.Max(1, maxKeep))) {
                try { stale.Delete(recursive: true); } catch { }
            }
        } catch { /* best-effort retention cleanup */ }
    }

    private static async Task<IReadOnlyList<int>> ReadPendingVersionsAsync(SqliteConnection connection, string migrationDirectory)
    {
        var existing = new Dictionary<int, string>();
        await using (var command = connection.CreateCommand()) {
            command.CommandText = "SELECT Version,Checksum FROM SchemaMigrations ORDER BY Version";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) existing[reader.GetInt32(0)] = reader.GetString(1);
        }

        var pending = new List<int>();
        foreach (string file in Directory.GetFiles(migrationDirectory, "*.sql").OrderBy(path => path, StringComparer.OrdinalIgnoreCase)) {
            string name = Path.GetFileNameWithoutExtension(file);
            if (!int.TryParse(name.Split('_', 2)[0], out int version)) continue;
            string sql = await File.ReadAllTextAsync(file);
            if (existing.TryGetValue(version, out string? recordedChecksum)) {
                if (IsHistoricalPersonalRecommendationChecksum(version, name, recordedChecksum))
                    await ValidatePersonalRecommendationIndexesAsync(connection);
                else if (version >= 14 && !MigrationChecksum.Matches(recordedChecksum, sql))
                    throw new InvalidDataException($"Migration checksum mismatch: version={version}, name={name}.");
            } else {
                pending.Add(version);
            }
        }
        return pending;
    }

    internal static async Task<IReadOnlyList<int>> ApplyPendingAsync(SqliteConnection connection, string migrationDirectory)
    {
        var applied = new List<int>();
        var existing = new Dictionary<int, string>();
        await using (var command = connection.CreateCommand()) {
            command.CommandText = "SELECT Version,Checksum FROM SchemaMigrations ORDER BY Version";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) existing[reader.GetInt32(0)] = reader.GetString(1);
        }

        foreach (string file in Directory.GetFiles(migrationDirectory, "*.sql").OrderBy(path => path, StringComparer.OrdinalIgnoreCase)) {
            string name = Path.GetFileNameWithoutExtension(file);
            if (!int.TryParse(name.Split('_', 2)[0], out int version)) continue;
            string sql = await File.ReadAllTextAsync(file);
            string checksum = MigrationChecksum.Canonical(sql);
            if (existing.TryGetValue(version, out string? recordedChecksum)) {
                // Versions 1-13 predate checksum enforcement and their source snapshots have historical drift.
                // Never rewrite those records; enforce immutability for 0014 and every subsequent migration.
                if (IsHistoricalPersonalRecommendationChecksum(version, name, recordedChecksum))
                    await ValidatePersonalRecommendationIndexesAsync(connection);
                else if (version >= 14 && !MigrationChecksum.Matches(recordedChecksum, sql))
                    throw new InvalidDataException($"Migration checksum mismatch: version={version}, name={name}.");
                continue;
            }
            await using var transaction = await connection.BeginTransactionAsync();
            await using (var migration = connection.CreateCommand()) {
                migration.Transaction = (SqliteTransaction)transaction;
                migration.CommandText = sql;
                await migration.ExecuteNonQueryAsync();
            }
            await using (var record = connection.CreateCommand()) {
                record.Transaction = (SqliteTransaction)transaction;
                record.CommandText = "INSERT INTO SchemaMigrations(Version,Name,AppliedAt,Checksum) VALUES($version,$name,$at,$checksum)";
                record.Parameters.AddWithValue("$version", version);
                record.Parameters.AddWithValue("$name", name);
                record.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
                record.Parameters.AddWithValue("$checksum", checksum);
                await record.ExecuteNonQueryAsync();
            }
            await transaction.CommitAsync();
            existing[version] = checksum;
            applied.Add(version);
        }
        return applied;
    }

    private static bool IsHistoricalPersonalRecommendationChecksum(int version, string name, string recordedChecksum) =>
        version == PersonalRecommendationMigrationVersion
        && name.Equals(PersonalRecommendationMigrationName, StringComparison.Ordinal)
        && (recordedChecksum.Equals(PersonalRecommendationChecksumA, StringComparison.OrdinalIgnoreCase)
            || recordedChecksum.Equals(PersonalRecommendationChecksumB, StringComparison.OrdinalIgnoreCase));

    private static async Task ValidatePersonalRecommendationIndexesAsync(SqliteConnection connection)
    {
        const string sql = """
            SELECT name, sql
            FROM sqlite_master
            WHERE type='index'
              AND name IN ('IX_Movies_NormalizedCodeExpression', 'IX_MediaFiles_NormalizedFileHashExpression')
            ORDER BY name;
            """;
        var definitions = new Dictionary<string, string>(StringComparer.Ordinal);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            definitions[reader.GetString(0)] = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);

        const string movies = "CREATE INDEX IX_Movies_NormalizedCodeExpression ON Movies(lower(trim(Code)))";
        const string mediaFiles = "CREATE INDEX IX_MediaFiles_NormalizedFileHashExpression ON MediaFiles(lower(trim(FileHash)))";
        if (definitions.Count != 2
            || !NormalizeSql(definitions.GetValueOrDefault("IX_Movies_NormalizedCodeExpression", string.Empty)).Equals(NormalizeSql(movies), StringComparison.OrdinalIgnoreCase)
            || !NormalizeSql(definitions.GetValueOrDefault("IX_MediaFiles_NormalizedFileHashExpression", string.Empty)).Equals(NormalizeSql(mediaFiles), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Migration 0024 historical checksum accepted, but expected expression indexes are missing or have unexpected definitions.");
    }

    private static string NormalizeSql(string sql) =>
        string.Join(' ', sql.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static async Task ExecuteAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<object?> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    private static async Task<long> CountRowsAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        long count = 0;
        while (await reader.ReadAsync()) count++;
        return count;
    }
}

internal static class MigrationChecksum
{
    internal static string Canonical(string sql) => Hash(NormalizeLineEndings(sql));

    internal static bool Matches(string recordedChecksum, string sql)
    {
        string normalized = NormalizeLineEndings(sql);
        return recordedChecksum.Equals(Hash(normalized), StringComparison.OrdinalIgnoreCase)
            || recordedChecksum.Equals(Hash(normalized.Replace("\n", "\r\n")), StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeLineEndings(string sql) => sql.Replace("\r\n", "\n").Replace('\r', '\n');

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}

internal sealed record DatabaseUpgradeReport(
    string Database,
    string? Backup,
    IReadOnlyList<int> AppliedVersions,
    string Status,
    string Validation);

