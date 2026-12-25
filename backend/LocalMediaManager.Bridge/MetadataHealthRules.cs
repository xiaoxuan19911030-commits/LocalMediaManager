using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record MetadataHealthFieldDefinition(string Key, string Label, bool DefaultEnabled);

public sealed record MetadataHealthSettingsDto(
    IReadOnlyList<string> EnabledFields,
    bool HideRepeatedNoResult = false)
{
    public bool Equals(MetadataHealthSettingsDto? other) =>
        other is not null
        && HideRepeatedNoResult == other.HideRepeatedNoResult
        && EnabledFields.SequenceEqual(other.EnabledFields, StringComparer.OrdinalIgnoreCase);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(HideRepeatedNoResult);
        foreach (string field in EnabledFields)
            hash.Add(field, StringComparer.OrdinalIgnoreCase);
        return hash.ToHashCode();
    }
}

public sealed record MetadataHealthNoResultState(int Normal = 0, int Deep = 0, int Ai = 0, string? ResetAt = null);

public sealed record MetadataHealthIgnoreCommand(IReadOnlyList<long> MovieIds);

public sealed record MetadataHealthIgnoreResult(
    bool Changed,
    long UpdatedCount,
    long TotalIgnoredCount,
    IReadOnlyList<long> IgnoredMovieIds,
    string Message);

public static class MetadataHealthRules
{
    public const string EnabledFieldsSettingKey = "metadataHealth.enabledFields";
    public const string IgnoredMovieIdsSettingKey = "metadataHealth.ignoredMovieIds";
    public const string HideRepeatedNoResultSettingKey = "metadataHealth.hideRepeatedNoResult";
    public const string NoResultAttemptsSettingKey = "metadataHealth.noResultAttempts";
    public const int NormalSyncNoResultThreshold = 3;
    public const int DeepSyncNoResultThreshold = 1;
    public const int AiEnrichNoResultThreshold = 1;

    public static readonly IReadOnlyList<MetadataHealthFieldDefinition> AllFields = [
        new("code", "标准化番号", true),
        new("title", "标题", true),
        new("releaseDate", "发行日期", true),
        new("studio", "片商", true),
        new("actors", "演员", true),
        new("officialTags", "来源标签", true),
        new("poster", "封面", true),
        new("fanart", "背景图", true),
        new("nfo", "NFO 文件", true),
        new("director", "导演", false),
        new("series", "系列", false),
        new("description", "剧情简介", false),
        new("duration", "影片时长", false),
        new("userTags", "我的标签", false),
        new("preview", "剧照 / 预览图", false),
        new("screenshot", "视频截图", false),
    ];

    private static readonly Dictionary<string, MetadataHealthFieldDefinition> FieldByKey =
        AllFields.ToDictionary(item => item.Key, StringComparer.OrdinalIgnoreCase);

    public static readonly IReadOnlyList<string> DefaultEnabledFields =
        AllFields.Where(item => item.DefaultEnabled).Select(item => item.Key).ToArray();

    public static readonly IReadOnlyList<string> DefaultLabels =
        AllFields.Where(item => item.DefaultEnabled).Select(item => item.Label).ToArray();

    public static readonly IReadOnlySet<string> ImageFieldKeys =
        new HashSet<string>(["poster", "fanart", "preview", "screenshot"], StringComparer.OrdinalIgnoreCase);

    public static bool IsImageField(string? key) =>
        !string.IsNullOrWhiteSpace(key) && ImageFieldKeys.Contains(key.Trim());

    public static IReadOnlyList<string> NormalizeEnabledFields(IEnumerable<string>? fields)
    {
        if (fields is null) return DefaultEnabledFields;
        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in fields) {
            string trimmed = raw?.Trim() ?? string.Empty;
            if (trimmed.Length == 0) continue;
            if (FieldByKey.TryGetValue(trimmed, out MetadataHealthFieldDefinition? def))
                selected.Add(def.Key);
        }
        IReadOnlyList<string> normalized = AllFields.Where(item => selected.Contains(item.Key)).Select(item => item.Key).ToArray();
        if (normalized.Count == DefaultEnabledFields.Count && normalized.SequenceEqual(DefaultEnabledFields, StringComparer.Ordinal))
            return DefaultEnabledFields;
        return normalized;
    }

    public static IReadOnlyList<string> LabelsFor(IEnumerable<string>? fields)
    {
        var normalized = NormalizeEnabledFields(fields);
        return normalized.Select(key => FieldByKey[key].Label).ToArray();
    }

    public static string LabelFor(string key) =>
        FieldByKey.TryGetValue(key, out MetadataHealthFieldDefinition? def) ? def.Label : key;

    /// <summary>Maps internal provider/field names to end-user Chinese labels.
    /// Keep external service names (Amane/MetaTube/JavBus) untouched.</summary>
    public static string UserLabelFor(string? field) => (field ?? "").Trim() switch
    {
        "Title" => "标题",
        "OriginalTitle" => "原始标题",
        "Description" or "Overview" => "简介",
        "ReleaseDate" => "发行日期",
        "Duration" or "Runtime" => "时长",
        "Director" => "导演",
        "Studio" => "片商",
        "Publisher" => "发行商",
        "Series" => "系列",
        "Rating" => "评分",
        "Actors" => "演员",
        "Genres" or "Tags" => "标签",
        "Poster" or "Cover" => "封面",
        "Fanart" => "背景图",
        "Preview" => "预览图",
        "Thumbnail" => "缩略图",
        "Screenshot" => "截图",
        "NFO" => "NFO",
        "Number" => "番号",
        _ => string.IsNullOrWhiteSpace(field) ? "" : field.Trim(),
    };

    public static string UserStatusFor(string? status) => (status ?? "").Trim().ToLowerInvariant() switch
    {
        "complete" or "completed" => "已完成",
        "partial" => "部分完成",
        "failed" => "失败",
        "blocked" => "已阻止",
        "cancelled" => "已取消",
        "paused" => "已暂停",
        _ => status ?? "",
    };

    public static string SqlConditionForField(string movieAlias, string key, bool hasDirectors, bool hasNfoDocuments, bool allowNetworkAccess) => key switch
    {
        "code" => MetadataHealthDefinition.Number(movieAlias),
        "title" => MetadataHealthDefinition.Title(movieAlias),
        "releaseDate" => MetadataHealthDefinition.ReleaseDate(movieAlias),
        "studio" => MetadataHealthDefinition.Studios(movieAlias),
        "actors" => MetadataHealthDefinition.Actors(movieAlias),
        "officialTags" => MetadataHealthDefinition.ProviderTags(movieAlias),
        "poster" => MetadataHealthDefinition.ImagePhysical(movieAlias, "Poster", allowNetworkAccess),
        "fanart" => MetadataHealthDefinition.CoverBackgroundPhysical(movieAlias, allowNetworkAccess),
        "nfo" => MetadataHealthDefinition.NfoPhysical(movieAlias, hasNfoDocuments, allowNetworkAccess),
        "director" => MetadataHealthDefinition.Directors(movieAlias, hasDirectors),
        "series" => MetadataHealthDefinition.Series(movieAlias),
        "description" => MetadataHealthDefinition.Description(movieAlias),
        "duration" => MetadataHealthDefinition.Duration(movieAlias),
        "userTags" => MetadataHealthDefinition.UserTags(movieAlias),
        "preview" => MetadataHealthDefinition.ImagePhysical(movieAlias, "Preview", allowNetworkAccess),
        "screenshot" => MetadataHealthDefinition.ImagePhysical(movieAlias, "Screenshot", allowNetworkAccess),
        _ => "1=1",
    };

    public static async Task<IReadOnlyList<string>> ReadEnabledFieldsAsync(SqliteConnection connection, CancellationToken token = default)
    {
        if (!await SqlitePriority.TableExistsAsync(connection, "AppSettings", token))
            return DefaultEnabledFields;
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT ValueJson FROM AppSettings WHERE Key=$key";
        command.Parameters.AddWithValueSafe("$key", EnabledFieldsSettingKey);
        string? raw = Convert.ToString(await command.ExecuteScalarAsync(token));
        if (string.IsNullOrWhiteSpace(raw)) return DefaultEnabledFields;
        try {
            string[]? parsed = JsonSerializer.Deserialize<string[]>(raw);
            return parsed is null ? DefaultEnabledFields : NormalizeEnabledFields(parsed);
        } catch (JsonException) {
            return DefaultEnabledFields;
        }
    }

    public static async Task<bool> ReadHideRepeatedNoResultAsync(SqliteConnection connection, CancellationToken token = default, SqliteTransaction? transaction = null)
    {
        if (!await SqlitePriority.TableExistsAsync(connection, "AppSettings", token, transaction))
            return false;
        await using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT ValueJson FROM AppSettings WHERE Key=$key";
        command.Parameters.AddWithValueSafe("$key", HideRepeatedNoResultSettingKey);
        string? raw = Convert.ToString(await command.ExecuteScalarAsync(token));
        if (string.IsNullOrWhiteSpace(raw)) return false;
        try { return JsonSerializer.Deserialize<bool>(raw); }
        catch (JsonException) { return string.Equals(raw.Trim(), "true", StringComparison.OrdinalIgnoreCase); }
    }

    public static async Task WriteHideRepeatedNoResultAsync(SqliteConnection connection, SqliteTransaction? transaction,
        bool hideRepeatedNoResult, CancellationToken token = default)
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO AppSettings(Key,ValueJson,ValueType,UpdatedAt)
            VALUES($key,$json,'boolean',$at)
            ON CONFLICT(Key) DO UPDATE SET
                ValueJson=excluded.ValueJson,
                ValueType=excluded.ValueType,
                UpdatedAt=excluded.UpdatedAt
            """;
        command.Parameters.AddWithValueSafe("$key", HideRepeatedNoResultSettingKey);
        command.Parameters.AddWithValueSafe("$json", JsonSerializer.Serialize(hideRepeatedNoResult));
        command.Parameters.AddWithValueSafe("$at", DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(token);
    }

    public static async Task<HashSet<long>> ReadManualIgnoredMovieIdsAsync(SqliteConnection connection, CancellationToken token = default, SqliteTransaction? transaction = null)
    {
        var result = new HashSet<long>();
        if (!await SqlitePriority.TableExistsAsync(connection, "AppSettings", token, transaction))
            return result;
        await using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT ValueJson FROM AppSettings WHERE Key=$key";
        command.Parameters.AddWithValueSafe("$key", IgnoredMovieIdsSettingKey);
        string? raw = Convert.ToString(await command.ExecuteScalarAsync(token));
        if (string.IsNullOrWhiteSpace(raw)) return result;
        try {
            long[]? parsed = JsonSerializer.Deserialize<long[]>(raw);
            if (parsed is not null) {
                foreach (long id in parsed) {
                    if (id > 0) result.Add(id);
                }
            }
        } catch (JsonException) { }
        return result;
    }

    private static async Task<Dictionary<long, MetadataHealthNoResultState>> ReadNoResultAttemptMapAsync(
        SqliteConnection connection, CancellationToken token = default, SqliteTransaction? transaction = null)
    {
        var result = new Dictionary<long, MetadataHealthNoResultState>();
        if (!await SqlitePriority.TableExistsAsync(connection, "AppSettings", token, transaction))
            return result;
        await using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT ValueJson FROM AppSettings WHERE Key=$key";
        command.Parameters.AddWithValueSafe("$key", NoResultAttemptsSettingKey);
        string? raw = Convert.ToString(await command.ExecuteScalarAsync(token));
        if (string.IsNullOrWhiteSpace(raw)) return result;
        try {
            Dictionary<string, MetadataHealthNoResultState>? parsed =
                JsonSerializer.Deserialize<Dictionary<string, MetadataHealthNoResultState>>(raw);
            if (parsed is not null) {
                foreach (var (key, val) in parsed) {
                    if (long.TryParse(key, out long id) && id > 0 && val is not null)
                        result[id] = val;
                }
            }
        } catch (JsonException) { }
        return result;
    }

    public static async Task<HashSet<long>> ReadAutoSuppressedMovieIdsAsync(SqliteConnection connection, CancellationToken token = default, SqliteTransaction? transaction = null)
    {
        var suppressed = new HashSet<long>();
        Dictionary<long, MetadataHealthNoResultState> map = await ReadNoResultAttemptMapAsync(connection, token, transaction);
        foreach (var (movieId, state) in map) {
            if (state.Normal >= NormalSyncNoResultThreshold
                || state.Deep >= DeepSyncNoResultThreshold
                || state.Ai >= AiEnrichNoResultThreshold) {
                suppressed.Add(movieId);
            }
        }

        // Also incorporate existing historical DB stats (normal sync >=3, deep/web enrich >=1 after last completed sync).
        if (await SqlitePriority.TableExistsAsync(connection, "MetadataAutoSyncFailureStats", token, transaction)) {
            await using SqliteCommand cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = "SELECT MovieId, COALESCE(UpdatedAt,'') FROM MetadataAutoSyncFailureStats WHERE ConsecutiveSameReasonCount >= $limit";
            cmd.Parameters.AddWithValueSafe("$limit", NormalSyncNoResultThreshold);
            await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token)) {
                long id = reader.GetInt64(0);
                string updatedAt = reader.IsDBNull(1) ? "" : reader.GetString(1);
                if (id <= 0) continue;
                if (map.TryGetValue(id, out var st) && !string.IsNullOrWhiteSpace(st.ResetAt)
                    && string.CompareOrdinal(updatedAt, st.ResetAt) <= 0)
                    continue;
                suppressed.Add(id);
            }
        }

        if (await SqlitePriority.TableExistsAsync(connection, "Tasks", token, transaction)) {
            await using SqliteCommand cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = """
                WITH last_ok AS (
                    SELECT CurrentMovieId AS MovieId, MAX(Id) AS LastOkId
                      FROM Tasks
                     WHERE TaskType IN ('Sync','WebEnrich') AND Status='Completed' AND CurrentMovieId IS NOT NULL
                     GROUP BY CurrentMovieId
                )
                SELECT t.CurrentMovieId,
                       SUM(CASE WHEN t.TaskType='Sync' AND COALESCE(json_extract(t.PayloadJson,'$.DeepRetry'),0)=0 THEN 1 ELSE 0 END) AS NormalNoResult,
                       SUM(CASE WHEN (t.TaskType='Sync' AND COALESCE(json_extract(t.PayloadJson,'$.DeepRetry'),0)=1)
                                  OR (t.TaskType='WebEnrich' AND COALESCE(t.ResultSummary,'') NOT LIKE '%图片下载失败%')
                                THEN 1 ELSE 0 END) AS DeepNoResult,
                       MAX(COALESCE(t.UpdatedAt,'')) AS LastAt
                  FROM Tasks t
                  LEFT JOIN last_ok lo ON lo.MovieId=t.CurrentMovieId
                 WHERE t.TaskType IN ('Sync','WebEnrich')
                   AND t.Status='NoResult'
                   AND t.CurrentMovieId IS NOT NULL
                   AND t.Id > COALESCE(lo.LastOkId, 0)
                 GROUP BY t.CurrentMovieId
                """;
            await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token)) {
                long id = reader.GetInt64(0);
                long normalCnt = reader.IsDBNull(1) ? 0 : reader.GetInt64(1);
                long deepCnt = reader.IsDBNull(2) ? 0 : reader.GetInt64(2);
                string lastAt = reader.IsDBNull(3) ? "" : reader.GetString(3);
                if (id <= 0) continue;
                if (map.TryGetValue(id, out var st) && !string.IsNullOrWhiteSpace(st.ResetAt)
                    && string.CompareOrdinal(lastAt, st.ResetAt) <= 0)
                    continue;
                if (normalCnt >= NormalSyncNoResultThreshold || deepCnt >= DeepSyncNoResultThreshold)
                    suppressed.Add(id);
            }
        }

        return suppressed;
    }

    public static async Task<HashSet<long>> ReadIgnoredMovieIdsAsync(SqliteConnection connection, CancellationToken token = default, SqliteTransaction? transaction = null)
    {
        HashSet<long> result = await ReadManualIgnoredMovieIdsAsync(connection, token, transaction);
        if (await ReadHideRepeatedNoResultAsync(connection, token, transaction)) {
            HashSet<long> autoSuppressed = await ReadAutoSuppressedMovieIdsAsync(connection, token, transaction);
            result.UnionWith(autoSuppressed);
        }
        return result;
    }

    public static async Task RecordNoResultAttemptAsync(string databasePath, long movieId, string kind, CancellationToken token = default)
    {
        if (movieId <= 0) return;
        try {
            await SqliteBusyRetry.ExecuteAsync(async ct => {
                await using SqliteConnection connection = await OpenAsync(databasePath, SqliteOpenMode.ReadWrite, ct);
                await using SqliteTransaction tx = (SqliteTransaction)await connection.BeginTransactionAsync(ct);
                Dictionary<long, MetadataHealthNoResultState> map = await ReadNoResultAttemptMapAsync(connection, ct, tx);
                map.TryGetValue(movieId, out MetadataHealthNoResultState? cur);
                cur ??= new MetadataHealthNoResultState();
                map[movieId] = kind switch {
                    "deep" => cur with { Deep = cur.Deep + 1 },
                    "ai" => cur with { Ai = cur.Ai + 1 },
                    _ => cur with { Normal = cur.Normal + 1 },
                };
                await WriteNoResultAttemptMapAsync(connection, tx, map, ct);
                await tx.CommitAsync(ct);
            }, token, maxAttempts: 4);
        } catch (SqliteException) { }
    }

    public static async Task ClearNoResultAttemptsAsync(string databasePath, long movieId, CancellationToken token = default)
    {
        if (movieId <= 0) return;
        try {
            await SqliteBusyRetry.ExecuteAsync(async ct => {
                await using SqliteConnection connection = await OpenAsync(databasePath, SqliteOpenMode.ReadWrite, ct);
                await using SqliteTransaction tx = (SqliteTransaction)await connection.BeginTransactionAsync(ct);
                Dictionary<long, MetadataHealthNoResultState> map = await ReadNoResultAttemptMapAsync(connection, ct, tx);
                map[movieId] = new MetadataHealthNoResultState(0, 0, 0, DateTimeOffset.UtcNow.ToString("O"));
                await WriteNoResultAttemptMapAsync(connection, tx, map, ct);
                await tx.CommitAsync(ct);
            }, token, maxAttempts: 4);
        } catch (SqliteException) { }
    }

    private static async Task WriteNoResultAttemptMapAsync(SqliteConnection connection, SqliteTransaction tx,
        Dictionary<long, MetadataHealthNoResultState> map, CancellationToken token)
    {
        var serialized = map.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value);
        await using SqliteCommand cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO AppSettings(Key,ValueJson,ValueType,UpdatedAt)
            VALUES($key,$json,'json',$at)
            ON CONFLICT(Key) DO UPDATE SET
                ValueJson=excluded.ValueJson,
                ValueType=excluded.ValueType,
                UpdatedAt=excluded.UpdatedAt
            """;
        cmd.Parameters.AddWithValueSafe("$key", NoResultAttemptsSettingKey);
        cmd.Parameters.AddWithValueSafe("$json", JsonSerializer.Serialize(serialized));
        cmd.Parameters.AddWithValueSafe("$at", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(token);
    }

    public static string IgnoredMovieIdsSqlCondition(string movieAlias, IReadOnlyCollection<long> ignoredIds) =>
        ignoredIds.Count == 0 ? "0=1" : $"{movieAlias}.Id IN ({string.Join(',', ignoredIds)})";

    public static async Task WriteEnabledFieldsAsync(SqliteConnection connection, SqliteTransaction? transaction,
        IReadOnlyList<string> enabledFields, CancellationToken token = default)
    {
        IReadOnlyList<string> normalized = NormalizeEnabledFields(enabledFields);
        await using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO AppSettings(Key,ValueJson,ValueType,UpdatedAt)
            VALUES($key,$json,'json',$at)
            ON CONFLICT(Key) DO UPDATE SET
                ValueJson=excluded.ValueJson,
                ValueType=excluded.ValueType,
                UpdatedAt=excluded.UpdatedAt
            """;
        command.Parameters.AddWithValueSafe("$key", EnabledFieldsSettingKey);
        command.Parameters.AddWithValueSafe("$json", JsonSerializer.Serialize(normalized));
        command.Parameters.AddWithValueSafe("$at", DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(token);
    }

    public static async Task<MetadataHealthIgnoreResult> UpdateIgnoredMovieIdsAsync(
        string databasePath,
        IReadOnlyList<long> movieIds,
        bool ignore,
        CancellationToken token = default)
    {
        long[] targetIds = (movieIds ?? []).Where(id => id > 0).Distinct().ToArray();
        if (targetIds.Length == 0) {
            await using var readDb = await OpenAsync(databasePath, SqliteOpenMode.ReadOnly, token);
            HashSet<long> existing = await ReadManualIgnoredMovieIdsAsync(readDb, token);
            long[] sortedExisting = existing.OrderBy(id => id).ToArray();
            return new(false, 0, sortedExisting.Length, sortedExisting, "未选择有效影片。");
        }

        await using SqliteConnection connection = await OpenAsync(databasePath, SqliteOpenMode.ReadWrite, token);
        await using SqliteTransaction transaction = (SqliteTransaction)await connection.BeginTransactionAsync(token);

        HashSet<long> current = await ReadManualIgnoredMovieIdsAsync(connection, token, transaction);
        long changedCount = 0;

        if (ignore) {
            var validIds = new HashSet<long>();
            await using (SqliteCommand checkCmd = connection.CreateCommand()) {
                checkCmd.Transaction = transaction;
                checkCmd.CommandText = "SELECT Id FROM Movies WHERE Id IN (SELECT value FROM json_each($ids))";
                checkCmd.Parameters.AddWithValueSafe("$ids", JsonSerializer.Serialize(targetIds));
                await using SqliteDataReader reader = await checkCmd.ExecuteReaderAsync(token);
                while (await reader.ReadAsync(token)) validIds.Add(reader.GetInt64(0));
            }
            foreach (long id in targetIds) {
                if (validIds.Contains(id) && current.Add(id)) changedCount++;
            }
        } else {
            foreach (long id in targetIds) {
                if (current.Remove(id)) changedCount++;
            }
        }

        long[] sorted = current.OrderBy(id => id).ToArray();
        if (changedCount > 0) {
            await using SqliteCommand writeCmd = connection.CreateCommand();
            writeCmd.Transaction = transaction;
            writeCmd.CommandText = """
                INSERT INTO AppSettings(Key,ValueJson,ValueType,UpdatedAt)
                VALUES($key,$json,'json',$at)
                ON CONFLICT(Key) DO UPDATE SET
                    ValueJson=excluded.ValueJson,
                    ValueType=excluded.ValueType,
                    UpdatedAt=excluded.UpdatedAt
                """;
            writeCmd.Parameters.AddWithValueSafe("$key", IgnoredMovieIdsSettingKey);
            writeCmd.Parameters.AddWithValueSafe("$json", JsonSerializer.Serialize(sorted));
            writeCmd.Parameters.AddWithValueSafe("$at", DateTimeOffset.UtcNow.ToString("O"));
            await writeCmd.ExecuteNonQueryAsync(token);
            await transaction.CommitAsync(token);
        } else {
            await transaction.RollbackAsync(token);
        }

        string msg = ignore
            ? (changedCount > 0 ? $"已忽略 {changedCount} 部影片的资料缺项检查。" : "所选影片已在忽略列表中。")
            : (changedCount > 0 ? $"已恢复 {changedCount} 部影片的资料缺项检查。" : "所选影片当前不在忽略列表中。");

        return new(changedCount > 0, changedCount, sorted.Length, sorted, msg);
    }

    private static async Task<SqliteConnection> OpenAsync(string databasePath, SqliteOpenMode mode, CancellationToken token)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = databasePath,
            Mode = mode,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            DefaultTimeout = 5,
        }.ToString());
        await connection.OpenAsync(token);
        await SqlitePriority.ConfigureConnectionAsync(connection, mode, token);
        return connection;
    }
}
