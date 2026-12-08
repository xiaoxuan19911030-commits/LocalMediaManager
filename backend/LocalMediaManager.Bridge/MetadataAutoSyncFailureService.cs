using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record SyncFailureSummary(string Category, string Label, string Advice, string? Detail, string? FailedAt = null, long? TaskId = null);

public static class MetadataSyncFailureCatalog
{
    public static SyncFailureSummary Classify(string? status, string? errorMessage, Exception? error = null, string? failedAt = null, long? taskId = null)
    {
        string text = errorMessage?.Trim() ?? error?.Message?.Trim() ?? "";
        if (ContainsAny(text, "没有可用于同步的番号", "低于自动同步阈值", "没有番号"))
            return new("InvalidNumber", "番号无法识别", "请核对文件名或在详情页手动修改番号后重试。", NullIfEmpty(text), failedAt, taskId);

        if (ContainsAny(text, "geo_restricted", "地域受限", "not-available-in-your-region", "日本节点"))
            return new("GeoRestricted", "日本站点锁区/受限", "检测到 DMM/MGStage 地域受限或 403，请为同步服务代理切换或分流日本节点。", NullIfEmpty(text), failedAt, taskId);

        if (ContainsAny(text, "driver-verify", "cloudflare", "cf-chl", "cf-turnstile", "authentication", "401", "403", "unauthorized", "forbidden", "token", "需要验证", "认证失败")
            || (ContainsAny(text, "cookie") && !ContainsAny(text, "javdb cookie")))
            return new("VerificationBlocked", "需要验证拦截", "触发了站点验证或认证失败，请前往「设置 → 插件」更新 Cookie / API Token 或切换代理节点。", NullIfEmpty(text), failedAt, taskId);

        if (ContainsAny(text, "429", "rate limit", "too many requests", "请求过于频繁", "限流", "限速"))
            return new("RateLimited", "网站限流", "请求过于频繁被暂时限流，稍后会自动重试。", NullIfEmpty(text), failedAt, taskId);

        if (error is TaskCanceledException or TimeoutException
            || ContainsAny(text, "timeout", "timed out", "超时"))
            return new("Timeout", "网络或代理超时", "请求超时，请检查网络连接、代理设置或来源服务是否繁忙。", NullIfEmpty(text), failedAt, taskId);

        if (ContainsAny(text, "图片写入失败", "nfo 写入失败", "写入失败", "unauthorizedaccess", "access to the path", "disk full", "磁盘", "权限"))
            return new("WriteError", "资料写入失败", "远端资料已拉取，但本地保存失败，请检查媒体存储目录权限或磁盘空间。", NullIfEmpty(text), failedAt, taskId);

        if (error is MetadataNoResultException
            || string.Equals(status, "NoResult", StringComparison.OrdinalIgnoreCase)
            || ContainsAny(text, "未找到", "not found", "404", "没有返回匹配结果"))
            return new("NotFound", "查无此片",
                ContainsAny(text, "javdb cookie")
                    ? "已启用来源未收录或受限；可在「设置 → 插件 → Amane」补充 JavDB Cookie 或核对番号后在问题页深度重试。"
                    : "已启用来源未收录该番号，可核对番号或点击「选择候选匹配」手动搜索。",
                NullIfEmpty(text), failedAt, taskId);

        return new("ServiceError", "来源服务异常", "远端服务当前不可用或返回异常，请前往「设置 → 系统诊断」或「设置 → 插件中心」检查服务状态。", NullIfEmpty(text), failedAt, taskId);
    }

    public static string SummarizeForCandidateWarning(Exception error)
    {
        SyncFailureSummary summary = Classify(null, error.Message, error);
        return string.IsNullOrWhiteSpace(summary.Detail) ? summary.Label : $"{summary.Label}（{summary.Detail}）";
    }

    private static string? NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static bool ContainsAny(string text, params string[] needles) =>
        !string.IsNullOrWhiteSpace(text) && needles.Any(needle => text.Contains(needle, StringComparison.OrdinalIgnoreCase));
}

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
