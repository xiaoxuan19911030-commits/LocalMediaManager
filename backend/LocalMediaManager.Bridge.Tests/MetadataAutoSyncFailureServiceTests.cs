using System.Text.Json;
using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class MetadataAutoSyncFailureServiceTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-auto-sync-failure-tests", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "test.db");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(root);
        await using SqliteConnection connection = await OpenAsync();
        await ExecuteAsync(connection, """
            CREATE TABLE Movies(Id INTEGER PRIMARY KEY);
            CREATE TABLE AppSettings(Key TEXT PRIMARY KEY, ValueJson TEXT NOT NULL, ValueType TEXT NOT NULL, UpdatedAt TEXT NOT NULL);
            CREATE TABLE MetadataAutoSyncFailureStats (
                MovieId INTEGER PRIMARY KEY REFERENCES Movies(Id) ON DELETE CASCADE,
                AutoSyncAttemptCount INTEGER NOT NULL DEFAULT 0,
                ResourceFailureCount INTEGER NOT NULL DEFAULT 0,
                ConsecutiveFailureKind TEXT,
                ConsecutiveSameReasonCount INTEGER NOT NULL DEFAULT 0,
                LastFailureMessage TEXT,
                LastAutoSyncAt TEXT,
                CreatedAt TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL
            );
            INSERT INTO Movies(Id) VALUES(1);
            """);
    }

    [Fact]
    public async Task SameResourceFailureIsSuppressedAfterThirdAutomaticAttempt()
    {
        var service = new MetadataAutoSyncFailureService(Database);

        await service.RecordAutomaticAttemptAsync(1);
        await service.RecordResourceFailureAsync(1, "ProviderNoResult", "not found");
        await service.RecordAutomaticAttemptAsync(1);
        await service.RecordResourceFailureAsync(1, "ProviderNoResult", "not found");
        await service.RecordAutomaticAttemptAsync(1);
        await service.RecordResourceFailureAsync(1, "ProviderNoResult", "not found");

        Assert.True(await service.ShouldSkipAsync(1));
        await using SqliteConnection connection = await OpenAsync();
        Assert.Equal(3, await ScalarAsync(connection, "SELECT AutoSyncAttemptCount FROM MetadataAutoSyncFailureStats WHERE MovieId=1"));
        Assert.Equal(3, await ScalarAsync(connection, "SELECT ResourceFailureCount FROM MetadataAutoSyncFailureStats WHERE MovieId=1"));
        Assert.Equal(3, await ScalarAsync(connection, "SELECT ConsecutiveSameReasonCount FROM MetadataAutoSyncFailureStats WHERE MovieId=1"));
    }

    [Fact]
    public async Task DifferentFailureReasonAndSuccessfulSyncClearTheConsecutiveBlock()
    {
        var service = new MetadataAutoSyncFailureService(Database);
        for (int index = 0; index < 3; index++)
            await service.RecordResourceFailureAsync(1, "ProviderNoResult", "not found");
        Assert.True(await service.ShouldSkipAsync(1));

        await service.RecordResourceFailureAsync(1, "InvalidNumber", "invalid number");
        Assert.False(await service.ShouldSkipAsync(1));
        await service.RecordSuccessfulAutomaticSyncAsync(1);

        await using SqliteConnection connection = await OpenAsync();
        Assert.Equal(0, await ScalarAsync(connection, "SELECT ConsecutiveSameReasonCount FROM MetadataAutoSyncFailureStats WHERE MovieId=1"));
        Assert.True(string.IsNullOrEmpty(await TextAsync(connection, "SELECT ConsecutiveFailureKind FROM MetadataAutoSyncFailureStats WHERE MovieId=1")));
    }

    [Fact]
    public async Task DisabledSettingNeverSuppressesAutomaticSync()
    {
        await using SqliteConnection connection = await OpenAsync();
        await ExecuteAsync(connection, "INSERT INTO AppSettings(Key,ValueJson,ValueType,UpdatedAt) VALUES($key,$value,'boolean',$at)",
            ("$key", "metadata.metatube.skipRepeatedResourceFailures"), ("$value", JsonSerializer.Serialize(false)), ("$at", DateTimeOffset.UtcNow.ToString("O")));
        var service = new MetadataAutoSyncFailureService(Database);
        for (int index = 0; index < 3; index++)
            await service.RecordResourceFailureAsync(1, "ProviderNoResult", "not found");

        Assert.False(await service.ShouldSkipAsync(1));
    }

    public Task DisposeAsync()
    {
        try { Directory.Delete(root, true); } catch { }
        return Task.CompletedTask;
    }

    private async Task<SqliteConnection> OpenAsync()
    {
        var connection = new SqliteConnection($"Data Source={Database}");
        await connection.OpenAsync();
        return connection;
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql, params (string Name, object? Value)[] values)
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        foreach ((string name, object? value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static async Task<string?> TextAsync(SqliteConnection connection, string sql)
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        return (await command.ExecuteScalarAsync())?.ToString();
    }
}
