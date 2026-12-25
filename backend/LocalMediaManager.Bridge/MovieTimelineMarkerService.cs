using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record MovieTimelineMarkerDto(
    long Id,
    long MovieId,
    long? MediaFileId,
    double PositionSeconds,
    string Label,
    string Color,
    string CreatedAt,
    string UpdatedAt);

public sealed record CreateMovieTimelineMarkerCommand(
    double PositionSeconds,
    string Label,
    long? MediaFileId = null,
    string? Color = null);

public sealed record UpdateMovieTimelineMarkerCommand(
    double? PositionSeconds = null,
    string? Label = null,
    string? Color = null);

public sealed class MovieTimelineMarkerService(string databasePath)
{
    private static readonly HashSet<string> AllowedColors = new(StringComparer.OrdinalIgnoreCase)
    {
        "", "primary", "amber", "rose", "emerald", "violet", "cyan"
    };

    public async Task<IReadOnlyList<MovieTimelineMarkerDto>> ListAsync(long movieId, CancellationToken token = default)
    {
        if (movieId <= 0) return [];
        await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadOnly, token);
        if (!await SqlitePriority.TableExistsAsync(connection, "MovieTimelineMarkers", token))
            return [];

        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, MovieId, MediaFileId, PositionSeconds, Label, Color, CreatedAt, UpdatedAt
              FROM MovieTimelineMarkers
             WHERE MovieId=$movie
             ORDER BY PositionSeconds ASC, Id ASC
            """;
        command.Parameters.AddWithValueSafe("$movie", movieId);
        var items = new List<MovieTimelineMarkerDto>();
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token))
        {
            items.Add(ReadMarker(reader));
        }
        return items;
    }

    public async Task<MovieTimelineMarkerDto> CreateAsync(
        long movieId,
        CreateMovieTimelineMarkerCommand input,
        CancellationToken token = default)
    {
        if (movieId <= 0) throw new ArgumentException("无效的影片 ID。");
        double pos = NormalizePosition(input.PositionSeconds);
        string label = NormalizeLabel(input.Label);
        string color = NormalizeColor(input.Color);

        await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadWrite, token);
        await EnsureTableExistsAsync(connection, token);
        if (await ScalarLongAsync(connection, "SELECT COUNT(*) FROM Movies WHERE Id=$movie", token, ("$movie", movieId)) == 0)
            throw new KeyNotFoundException("影片不存在。");

        long? mediaFileId = input.MediaFileId is > 0 ? input.MediaFileId : null;
        if (mediaFileId is > 0)
        {
            long existsFile = await ScalarLongAsync(connection,
                "SELECT COUNT(*) FROM MediaFiles WHERE Id=$file AND MovieId=$movie",
                token, ("$file", mediaFileId.Value), ("$movie", movieId));
            if (existsFile == 0) mediaFileId = null;
        }

        string now = DateTimeOffset.UtcNow.ToString("O");
        await using SqliteCommand insert = connection.CreateCommand();
        insert.CommandText = """
            INSERT INTO MovieTimelineMarkers(MovieId, MediaFileId, PositionSeconds, Label, Color, CreatedAt, UpdatedAt)
            VALUES($movie, $mediaFile, $pos, $label, $color, $at, $at);
            SELECT last_insert_rowid();
            """;
        insert.Parameters.AddWithValueSafe("$movie", movieId);
        insert.Parameters.AddWithValueSafe("$mediaFile", mediaFileId is > 0 ? mediaFileId.Value : DBNull.Value);
        insert.Parameters.AddWithValueSafe("$pos", pos);
        insert.Parameters.AddWithValueSafe("$label", label);
        insert.Parameters.AddWithValueSafe("$color", color);
        insert.Parameters.AddWithValueSafe("$at", now);
        long id = Convert.ToInt64(await insert.ExecuteScalarAsync(token));
        return new(id, movieId, mediaFileId, pos, label, color, now, now);
    }

    public async Task<MovieTimelineMarkerDto> UpdateAsync(
        long movieId,
        long markerId,
        UpdateMovieTimelineMarkerCommand input,
        CancellationToken token = default)
    {
        if (movieId <= 0 || markerId <= 0) throw new ArgumentException("无效的标注 ID。");
        await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadWrite, token);
        if (!await SqlitePriority.TableExistsAsync(connection, "MovieTimelineMarkers", token))
            throw new KeyNotFoundException("时间轴标注不存在。");

        MovieTimelineMarkerDto? existing = null;
        await using (SqliteCommand read = connection.CreateCommand())
        {
            read.CommandText = """
                SELECT Id, MovieId, MediaFileId, PositionSeconds, Label, Color, CreatedAt, UpdatedAt
                  FROM MovieTimelineMarkers
                 WHERE Id=$id AND MovieId=$movie
                """;
            read.Parameters.AddWithValueSafe("$id", markerId);
            read.Parameters.AddWithValueSafe("$movie", movieId);
            await using SqliteDataReader reader = await read.ExecuteReaderAsync(token);
            if (await reader.ReadAsync(token))
                existing = ReadMarker(reader);
        }
        if (existing is null)
            throw new KeyNotFoundException("时间轴标注不存在。");

        double pos = input.PositionSeconds.HasValue ? NormalizePosition(input.PositionSeconds.Value) : existing.PositionSeconds;
        string label = input.Label is not null ? NormalizeLabel(input.Label) : existing.Label;
        string color = input.Color is not null ? NormalizeColor(input.Color) : existing.Color;
        string now = DateTimeOffset.UtcNow.ToString("O");

        await using SqliteCommand update = connection.CreateCommand();
        update.CommandText = """
            UPDATE MovieTimelineMarkers
               SET PositionSeconds=$pos, Label=$label, Color=$color, UpdatedAt=$at
             WHERE Id=$id AND MovieId=$movie
            """;
        update.Parameters.AddWithValueSafe("$pos", pos);
        update.Parameters.AddWithValueSafe("$label", label);
        update.Parameters.AddWithValueSafe("$color", color);
        update.Parameters.AddWithValueSafe("$at", now);
        update.Parameters.AddWithValueSafe("$id", markerId);
        update.Parameters.AddWithValueSafe("$movie", movieId);
        await update.ExecuteNonQueryAsync(token);
        return existing with { PositionSeconds = pos, Label = label, Color = color, UpdatedAt = now };
    }

    public async Task<bool> DeleteAsync(long movieId, long markerId, CancellationToken token = default)
    {
        if (movieId <= 0 || markerId <= 0) throw new ArgumentException("无效的标注 ID。");
        await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadWrite, token);
        if (!await SqlitePriority.TableExistsAsync(connection, "MovieTimelineMarkers", token))
            return false;

        await using SqliteCommand del = connection.CreateCommand();
        del.CommandText = "DELETE FROM MovieTimelineMarkers WHERE Id=$id AND MovieId=$movie";
        del.Parameters.AddWithValueSafe("$id", markerId);
        del.Parameters.AddWithValueSafe("$movie", movieId);
        return await del.ExecuteNonQueryAsync(token) > 0;
    }

    internal static async Task DeleteForMovieAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        long movieId,
        CancellationToken token = default)
    {
        if (movieId <= 0) return;
        if (!await SqlitePriority.TableExistsAsync(connection, "MovieTimelineMarkers", token, transaction))
            return;
        await using SqliteCommand del = connection.CreateCommand();
        del.Transaction = transaction;
        del.CommandText = "DELETE FROM MovieTimelineMarkers WHERE MovieId=$movie";
        del.Parameters.AddWithValueSafe("$movie", movieId);
        await del.ExecuteNonQueryAsync(token);
    }

    internal static double NormalizePosition(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0)
            throw new ArgumentException("时间点必须为非负秒数。");
        return Math.Round(Math.Clamp(seconds, 0, 86400 * 7), 3);
    }

    internal static string NormalizeLabel(string? raw)
    {
        string trimmed = (raw ?? string.Empty).Trim();
        if (trimmed.Length == 0)
            throw new ArgumentException("请输入时间轴标注名称。");
        if (trimmed.Length > 80)
            trimmed = trimmed[..80];
        return trimmed;
    }

    internal static string NormalizeColor(string? raw)
    {
        string trimmed = (raw ?? string.Empty).Trim().ToLowerInvariant();
        return AllowedColors.Contains(trimmed) ? trimmed : "primary";
    }

    private static MovieTimelineMarkerDto ReadMarker(SqliteDataReader reader) => new(
        reader.GetInt64(0),
        reader.GetInt64(1),
        reader.IsDBNull(2) ? null : reader.GetInt64(2),
        reader.GetDouble(3),
        reader.IsDBNull(4) ? string.Empty : reader.GetString(4),
        reader.IsDBNull(5) ? string.Empty : reader.GetString(5),
        reader.IsDBNull(6) ? string.Empty : reader.GetString(6),
        reader.IsDBNull(7) ? string.Empty : reader.GetString(7));

    private static async Task EnsureTableExistsAsync(SqliteConnection connection, CancellationToken token)
    {
        if (await SqlitePriority.TableExistsAsync(connection, "MovieTimelineMarkers", token))
            return;
        await using SqliteCommand create = connection.CreateCommand();
        create.CommandText = """
            CREATE TABLE IF NOT EXISTS MovieTimelineMarkers(
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                MovieId INTEGER NOT NULL REFERENCES Movies(Id) ON DELETE CASCADE,
                MediaFileId INTEGER REFERENCES MediaFiles(Id) ON DELETE SET NULL,
                PositionSeconds REAL NOT NULL CHECK(PositionSeconds >= 0),
                Label TEXT NOT NULL DEFAULT '',
                Color TEXT NOT NULL DEFAULT '',
                CreatedAt TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_MovieTimelineMarkers_MovieId_Position
                ON MovieTimelineMarkers(MovieId, PositionSeconds, Id);
            """;
        await create.ExecuteNonQueryAsync(token);
    }

    private async Task<SqliteConnection> OpenAsync(SqliteOpenMode mode, CancellationToken token)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = mode,
            Cache = SqliteCacheMode.Private,
        }.ToString());
        await connection.OpenAsync(token);
        await SqlitePriority.ConfigureForegroundConnectionAsync(connection, mode, token,
            busyTimeoutOverrideMs: mode == SqliteOpenMode.ReadOnly ? null : 5000);
        return connection;
    }

    private static async Task<long> ScalarLongAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken token,
        params (string Name, object Value)[] parameters)
    {
        await using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        foreach ((string name, object value) in parameters)
            cmd.Parameters.AddWithValueSafe(name, value);
        object? scalar = await cmd.ExecuteScalarAsync(token);
        return scalar is null or DBNull ? 0 : Convert.ToInt64(scalar);
    }
}
