using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class MigrationChecksumTests
{
    [Theory]
    [InlineData("\n", "\r\n")]
    [InlineData("\r\n", "\n")]
    public async Task AppliedMigrationAcceptsEquivalentLineEndings(string recordedLineEnding, string fileLineEnding)
    {
        const string sql = "CREATE TABLE Sample(\n    Id INTEGER PRIMARY KEY\n);\n";
        await WithDatabaseAsync(async (connection, directory) => {
            string recordedSql = sql.Replace("\n", recordedLineEnding);
            await RecordMigrationAsync(connection, 14, Hash(recordedSql));
            await File.WriteAllTextAsync(Path.Combine(directory, "0014_Sample.sql"), sql.Replace("\n", fileLineEnding));

            IReadOnlyList<int> applied = await DatabaseUpgradeRunner.ApplyPendingAsync(connection, directory);

            Assert.Empty(applied);
        });
    }

    [Fact]
    public async Task AppliedMigrationStillRejectsSqlContentChanges()
    {
        const string original = "CREATE TABLE Sample(Id INTEGER PRIMARY KEY);\n";
        await WithDatabaseAsync(async (connection, directory) => {
            await RecordMigrationAsync(connection, 14, Hash(original));
            await File.WriteAllTextAsync(Path.Combine(directory, "0014_Sample.sql"),
                "CREATE TABLE Sample(Id TEXT PRIMARY KEY);\r\n");

            await Assert.ThrowsAsync<InvalidDataException>(() =>
                DatabaseUpgradeRunner.ApplyPendingAsync(connection, directory));
        });
    }

    [Theory]
    [InlineData("1e9a4ddf3c8d13e876c16bc07aa47055f624e5e80f47bf40d5a36d990cb0c850")]
    [InlineData("4195bae9f21a0a72742388ab9f4b56b4eaf80e922a9a4286efb3902351ace89d")]
    public async Task Migration0024AcceptsOnlyConfirmedHistoricalChecksums(string checksum)
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-0024-compatibility-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "data"));
        try {
            await DatabaseUpgradeRunner.InitializeFreshAsync(root);
            string database = Path.Combine(root, "data", "LocalMediaManager.db");
            await using (var connection = new SqliteConnection($"Data Source={database}")) {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = "DELETE FROM SchemaMigrations WHERE Version=25; UPDATE SchemaMigrations SET Checksum=$checksum WHERE Version=24; UPDATE DatabaseMetadata SET Value=$schema WHERE Key='SchemaVersion';";
                command.Parameters.AddWithValue("$checksum", checksum);
                command.Parameters.AddWithValue("$schema", checksum.StartsWith("4195", StringComparison.Ordinal) ? "24" : "23");
                await command.ExecuteNonQueryAsync();
            }
            DatabaseUpgradeReport report = await DatabaseUpgradeRunner.UpgradeAsync(root, confirm: true);
            Assert.Equal([25], report.AppliedVersions);
            await using var verify = new SqliteConnection($"Data Source={database};Mode=ReadOnly");
            await verify.OpenAsync();
            Assert.Equal("23", await ScalarAsync(verify, "SELECT Value FROM DatabaseMetadata WHERE Key='SchemaVersion'"));
            Assert.Equal(2, Convert.ToInt32(await ScalarAsync(verify, "SELECT COUNT(*) FROM sqlite_master WHERE type='index' AND name IN ('IX_Movies_NormalizedCodeExpression','IX_MediaFiles_NormalizedFileHashExpression')")));
        } finally {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Migration0024RejectsUnknownChecksumWithoutWriting()
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-0024-unknown-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "data"));
        try {
            await DatabaseUpgradeRunner.InitializeFreshAsync(root);
            string database = Path.Combine(root, "data", "LocalMediaManager.db");
            await using (var connection = new SqliteConnection($"Data Source={database}")) {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = "UPDATE SchemaMigrations SET Checksum='aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa' WHERE Version=24";
                await command.ExecuteNonQueryAsync();
            }
            SqliteConnection.ClearAllPools();
            string before = Convert.ToHexString(await File.ReadAllBytesAsync(database));
            await Assert.ThrowsAsync<InvalidDataException>(() => DatabaseUpgradeRunner.UpgradeAsync(root, confirm: true));
            string after = Convert.ToHexString(await File.ReadAllBytesAsync(database));
            Assert.Equal(before, after);
        } finally {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task NewMigrationStoresCanonicalLineEndingChecksum()
    {
        const string sql = "CREATE TABLE Sample(\n    Id INTEGER PRIMARY KEY\n);\n";
        await WithDatabaseAsync(async (connection, directory) => {
            await File.WriteAllTextAsync(Path.Combine(directory, "0014_Sample.sql"), sql.Replace("\n", "\r\n"));

            IReadOnlyList<int> applied = await DatabaseUpgradeRunner.ApplyPendingAsync(connection, directory);

            Assert.Equal([14], applied);
            Assert.Equal(Hash(sql), await ScalarAsync(connection, "SELECT Checksum FROM SchemaMigrations WHERE Version=14"));
        });
    }

    [Fact]
    public async Task RepeatedConfirmedUpgradeWithoutPendingMigrationsDoesNotCreateAnotherBackup()
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-upgrade-noop-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try {
            await DatabaseUpgradeRunner.InitializeFreshAsync(root);

            DatabaseUpgradeReport report = await DatabaseUpgradeRunner.UpgradeAsync(root, confirm: true);

            Assert.Equal("Completed", report.Status);
            Assert.Null(report.Backup);
            Assert.Empty(report.AppliedVersions);
            Assert.Equal("No pending migrations.", report.Validation);
        } finally {
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task WalDatabaseCanBeOpenedRepeatedlyWithoutReapplyingMigrationsOrChangingData()
    {
        string fixtureRoot = Path.Combine(Path.GetTempPath(), "lmm-upgrade-wal-fixture", Guid.NewGuid().ToString("N"));
        string testRoot = Path.Combine(Path.GetTempPath(), "lmm-upgrade-wal-tests", Guid.NewGuid().ToString("N"));
        string fixtureDatabase = Path.Combine(fixtureRoot, "data", "LocalMediaManager.db");
        string testDataDirectory = Path.Combine(testRoot, "data");
        string testDatabase = Path.Combine(testDataDirectory, "LocalMediaManager.db");
        Directory.CreateDirectory(testDataDirectory);
        try {
            await DatabaseUpgradeRunner.InitializeFreshAsync(fixtureRoot);
            await using (var writer = new SqliteConnection($"Data Source={fixtureDatabase};Mode=ReadWrite")) {
                await writer.OpenAsync();
                await ExecuteAsync(writer, "PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0;");
                await ExecuteAsync(writer, "INSERT OR REPLACE INTO DatabaseMetadata(Key,Value) VALUES('WalRecoveryProbe','preserved')");

                File.Copy(fixtureDatabase, testDatabase);
                File.Copy(fixtureDatabase + "-wal", testDatabase + "-wal");
            }
            SqliteConnection.ClearAllPools();

            Assert.True(File.Exists(testDatabase + "-wal"));
            for (int attempt = 0; attempt < 3; attempt++) {
                DatabaseUpgradeReport report = await DatabaseUpgradeRunner.UpgradeAsync(testRoot, confirm: true);
                Assert.Equal("Completed", report.Status);
                Assert.Null(report.Backup);
                Assert.Empty(report.AppliedVersions);
            }

            await using var verify = new SqliteConnection($"Data Source={testDatabase};Mode=ReadOnly");
            await verify.OpenAsync();
            Assert.Equal("preserved", await ScalarAsync(verify,
                "SELECT Value FROM DatabaseMetadata WHERE Key='WalRecoveryProbe'"));
            Assert.Equal("23", await ScalarAsync(verify,
                "SELECT Value FROM DatabaseMetadata WHERE Key='SchemaVersion'"));
            Assert.Equal("27", await ScalarAsync(verify,
                "SELECT MAX(Version) FROM SchemaMigrations"));
            Assert.Equal(
                Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "migrations"), "*.sql").Length.ToString(),
                await ScalarAsync(verify, "SELECT COUNT(*) FROM SchemaMigrations"));
        } finally {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(fixtureRoot)) Directory.Delete(fixtureRoot, recursive: true);
            if (Directory.Exists(testRoot)) Directory.Delete(testRoot, recursive: true);
        }
    }

    [Fact]
    public async Task ConfirmedUpgradeFromSchema18CreatesBackupAndAppliesIdentityMigrations()
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-upgrade-18-to-19-tests", Guid.NewGuid().ToString("N"));
        string dataDirectory = Path.Combine(root, "data");
        string database = Path.Combine(dataDirectory, "LocalMediaManager.db");
        Directory.CreateDirectory(dataDirectory);
        try {
            await using (var connection = new SqliteConnection($"Data Source={database}")) {
                await connection.OpenAsync();
                string migrations = Path.Combine(AppContext.BaseDirectory, "migrations");
                for (int version = 1; version <= 18; version++) {
                    string file = Directory.GetFiles(migrations, $"{version:0000}_*.sql").Single();
                    string sql = await File.ReadAllTextAsync(file);
                    await ExecuteAsync(connection, sql);
                    await RecordMigrationAsync(connection, version, MigrationChecksum.Canonical(sql));
                }
                await ExecuteAsync(connection, "INSERT INTO Libraries(Name,IsEnabled,SortOrder,CreatedAt,UpdatedAt,LibraryType) VALUES('Existing',1,0,'now','now','Standard')");
            }
            SqliteConnection.ClearAllPools();

            DatabaseUpgradeReport report = await DatabaseUpgradeRunner.UpgradeAsync(root, confirm: true);

            Assert.Equal([19, 20, 21, 22, 23, 24, 25, 26, 27], report.AppliedVersions);
            Assert.NotNull(report.Backup);
            Assert.True(File.Exists(report.Backup));
            await using var verify = new SqliteConnection($"Data Source={database};Mode=ReadOnly");
            await verify.OpenAsync();
            Assert.Equal("LocalStorage", await ScalarAsync(verify, "SELECT SourceType FROM Libraries"));
            Assert.Equal("Online", await ScalarAsync(verify, "SELECT AvailabilityStatus FROM Libraries"));
            Assert.Equal("23", await ScalarAsync(verify, "SELECT Value FROM DatabaseMetadata WHERE Key='SchemaVersion'"));
            Assert.Equal(string.Empty, await ScalarAsync(verify, "SELECT RenamedByLmm FROM MediaFiles LIMIT 1"));
        } finally {
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    private static async Task WithDatabaseAsync(Func<SqliteConnection, string, Task> action)
    {
        string directory = Path.Combine(Path.GetTempPath(), "lmm-migration-checksum-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            await ExecuteAsync(connection, "CREATE TABLE SchemaMigrations(Version INTEGER PRIMARY KEY, Name TEXT NOT NULL, AppliedAt TEXT NOT NULL, Checksum TEXT NOT NULL);");
            await action(connection, directory);
        } finally {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task RecordMigrationAsync(SqliteConnection connection, int version, string checksum)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO SchemaMigrations(Version,Name,AppliedAt,Checksum) VALUES($version,'0014_Sample','now',$checksum)";
        command.Parameters.AddWithValue("$version", version);
        command.Parameters.AddWithValue("$checksum", checksum);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string?> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(await command.ExecuteScalarAsync());
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}
