using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

// Tracks only stable metadata-resource failures. Network and local write failures never enter this state.
public sealed class MetadataAutoSyncFailureService(string databasePath)
{
    public const int ConsecutiveFailureLimit = 3;

    public async Task<bool> ShouldSkipAsync(long movieId, CancellationToken token = default)
    {
        try
        {
            await using SqliteConnection connection = await OpenReadOnlyAsync(token);
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = """
                SELECT COALESCE((SELECT ValueJson FROM AppSettings WHERE Key='metadata.metatube.skipRepeatedResourceFailures'), 'true'),
                       COALESCE((SELECT ConsecutiveSameReasonCount FROM MetadataAutoSyncFailureStats WHERE MovieId=$movie), 0)
                """;
            command.Parameters.AddWithValue("$movie", movieId);
            await using SqliteDataReader reader = await command.ExecuteReaderAsync(token);
            if (!await reader.ReadAsync(token)) return false;
            bool enabled = !reader.IsDBNull(0) && ParseBoolean(reader.GetString(0), true);
            return enabled && reader.GetInt32(1) >= ConsecutiveFailureLimit;
        }
        catch (SqliteException)
        {
            // An older database is upgraded before normal task execution. Do not block sync if it is not yet upgraded.
            return false;
        }
    }

    public async Task RecordAutomaticAttemptAsync(long movieId, CancellationToken token = default)
    {
        await ExecuteAsync(movieId, """
            INSERT INTO MetadataAutoSyncFailureStats(MovieId,AutoSyncAttemptCount,ResourceFailureCount,ConsecutiveFailureKind,ConsecutiveSameReasonCount,CreatedAt,UpdatedAt,LastAutoSyncAt)
            VALUES($movie,1,0,NULL,0,$at,$at,$at)
            ON CONFLICT(MovieId) DO UPDATE SET AutoSyncAttemptCount=MetadataAutoSyncFailureStats.AutoSyncAttemptCount+1,LastAutoSyncAt=excluded.LastAutoSyncAt,UpdatedAt=excluded.UpdatedAt
            """, token);
    }

    public async Task RecordResourceFailureAsync(long movieId, string failureKind, string message, CancellationToken token = default)
    {
        string kind = string.IsNullOrWhiteSpace(failureKind) ? "ProviderNoResult" : failureKind;
        await ExecuteAsync(movieId, """
            INSERT INTO MetadataAutoSyncFailureStats(MovieId,AutoSyncAttemptCount,ResourceFailureCount,ConsecutiveFailureKind,ConsecutiveSameReasonCount,LastFailureMessage,CreatedAt,UpdatedAt,LastAutoSyncAt)
            VALUES($movie,0,1,$kind,1,$message,$at,$at,$at)
            ON CONFLICT(MovieId) DO UPDATE SET
                ResourceFailureCount=MetadataAutoSyncFailureStats.ResourceFailureCount+1,
                ConsecutiveSameReasonCount=CASE WHEN MetadataAutoSyncFailureStats.ConsecutiveFailureKind=excluded.ConsecutiveFailureKind THEN MetadataAutoSyncFailureStats.ConsecutiveSameReasonCount+1 ELSE 1 END,
                ConsecutiveFailureKind=excluded.ConsecutiveFailureKind,
                LastFailureMessage=excluded.LastFailureMessage,
                LastAutoSyncAt=excluded.LastAutoSyncAt,
                UpdatedAt=excluded.UpdatedAt
            """, token, ("$kind", kind), ("$message", message));
    }

    public async Task RecordSuccessfulAutomaticSyncAsync(long movieId, CancellationToken token = default)
    {
        await ExecuteAsync(movieId, """
            INSERT INTO MetadataAutoSyncFailureStats(MovieId,AutoSyncAttemptCount,ResourceFailureCount,ConsecutiveFailureKind,ConsecutiveSameReasonCount,CreatedAt,UpdatedAt,LastAutoSyncAt)
            VALUES($movie,0,0,NULL,0,$at,$at,$at)
            ON CONFLICT(MovieId) DO UPDATE SET ConsecutiveFailureKind=NULL,ConsecutiveSameReasonCount=0,LastFailureMessage=NULL,LastAutoSyncAt=excluded.LastAutoSyncAt,UpdatedAt=excluded.UpdatedAt
            """, token);
    }

    private async Task ExecuteAsync(long movieId, string sql, CancellationToken token, params (string Name, object? Value)[] values)
    {
        try
        {
            await using SqliteConnection connection = await OpenAsync(token);
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = sql;
            command.Parameters.AddWithValue("$movie", movieId);
            command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
            foreach ((string name, object? value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
            await command.ExecuteNonQueryAsync(token);
        }
        catch (SqliteException)
        {
            // Statistics must never make a metadata task fail, especially while an installation is being upgraded.
        }
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken token)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
        }.ToString());
        await connection.OpenAsync(token);
        await SqlitePriority.ConfigureConnectionAsync(connection, SqliteOpenMode.ReadWrite, token);
        return connection;
    }

    private async Task<SqliteConnection> OpenReadOnlyAsync(CancellationToken token)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
        }.ToString());
        await connection.OpenAsync(token);
        await SqlitePriority.ConfigureConnectionAsync(connection, SqliteOpenMode.ReadOnly, token);
        return connection;
    }

    private static bool ParseBoolean(string value, bool fallback)
    {
        try { return System.Text.Json.JsonSerializer.Deserialize<bool>(value); }
        catch (System.Text.Json.JsonException) { return fallback; }
    }
}
