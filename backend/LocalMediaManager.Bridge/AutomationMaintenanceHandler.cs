using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

/// <summary>Adapters for the backup and cleanup plans. Cleanup removes only safe,
/// expired task history and generated metadata-completion reports.</summary>
public sealed class AutomationMaintenanceHandler
{
    private readonly DataSafetyService safety;
    private readonly string databasePath;
    private readonly AutomationCleanupStatusStore? cleanupStatus;
    private readonly string? reportsRoot;
    public AutomationMaintenanceHandler(DataSafetyService safety, string databasePath,
        AutomationCleanupStatusStore? cleanupStatus = null, string? reportsRoot = null)
    { this.safety = safety; this.databasePath = databasePath; this.cleanupStatus = cleanupStatus; this.reportsRoot = reportsRoot; }

    public async Task<long?> BackupAsync(AutomationPlan plan, AutomationSchedule schedule, CancellationToken token)
    {
        Validate(plan, schedule, "database_backup", "DatabaseBackup");
        await safety.CreateBackupAsync(new BackupCreateCommand(IncludeConfig: true, IncludeGeneratedCache: false, Kind: "automatic"), token);
        return null;
    }

    public async Task<long?> CleanupAsync(AutomationPlan plan, AutomationSchedule schedule, CancellationToken token)
    {
        Validate(plan, schedule, "cleanup", "Cleanup");
        var errors = new List<string>();
        (int Completed, int Failed)? taskCounts = null;
        try
        {
            taskCounts = await CleanupTaskHistoryAsync(token);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            string reason = $"任务历史清理失败：{error.Message}";
            errors.Add(reason);
            if (cleanupStatus is not null)
            {
                await cleanupStatus.RecordAsync("completed_tasks", null, null, reason, token);
                await cleanupStatus.RecordAsync("failed_tasks", null, null, reason, token);
            }
        }
        if (taskCounts is { } counts && cleanupStatus is not null)
        {
            await cleanupStatus.RecordAsync("completed_tasks", counts.Completed, counts.Completed, null, token);
            await cleanupStatus.RecordAsync("failed_tasks", counts.Failed, counts.Failed, null, token);
        }
        if (reportsRoot is not null)
        {
            MetadataCompletionReportCleanup? result = null;
            try
            {
                result = MetadataCompletionReportRetention.CleanupExpired(reportsRoot);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                string reason = $"补全报告清理失败：{error.Message}";
                errors.Add(reason);
                if (cleanupStatus is not null)
                    await cleanupStatus.RecordAsync("metadata_reports", null, null, reason, token);
            }
            if (result is not null)
            {
                string? reason = result.FailedFiles > 0
                    ? $"{result.FailedFiles} 个文件清理失败：{string.Join("；", result.FailureReasons.Take(3))}" : null;
                if (cleanupStatus is not null)
                    await cleanupStatus.RecordAsync("metadata_reports", result.CheckedFiles, result.DeletedFiles, reason, token);
                if (reason is not null) errors.Add(reason);
            }
        }
        if (errors.Count > 0) throw new InvalidOperationException(string.Join("；", errors));
        return null;
    }

    private async Task<(int Completed, int Failed)> CleanupTaskHistoryAsync(CancellationToken token)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
        }.ToString());
        await connection.OpenAsync(token);
        await SqlitePriority.ConfigureConnectionAsync(connection, SqliteOpenMode.ReadWrite, token);
        await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(token);
        string now = DateTimeOffset.UtcNow.ToString("O");
        // Keep the daily transaction bounded and use the same recovery fences as
        // manual task-history cleanup. ISO timestamps include 'T' and offsets,
        // so a direct text comparison with SQLite datetime() is not reliable.
        const string select = """
            CREATE TEMP TABLE EligibleMaintenanceTaskIds AS
            SELECT Id FROM Tasks WHERE
                ((Status IN ('Completed','CompletedWithErrors','CompletedWithWarnings','NoResult')
                    AND julianday(COALESCE(CompletedAt,CreatedAt)) < julianday($now,'-24 hours')) OR
                 (Status IN ('Failed','Blocked','Cancelled')
                    AND julianday(COALESCE(CompletedAt,CreatedAt)) < julianday($now,'-48 hours')))
                AND NOT EXISTS (SELECT 1 FROM DeleteProtections p WHERE p.TaskId=Tasks.Id)
                AND NOT EXISTS (SELECT 1 FROM FileOperationJournal j WHERE j.TaskId=Tasks.Id
                    AND j.Status IN ('Planned','Moved','RecoveryRequired','Failed'))
            ORDER BY Id LIMIT 250;
            """;
        const string delete = """
            UPDATE OrphanResourceScan SET LastTaskId=NULL
                WHERE LastTaskId IN (SELECT Id FROM EligibleMaintenanceTaskIds);
            DELETE FROM TaskLogs WHERE TaskId IN (SELECT Id FROM EligibleMaintenanceTaskIds);
            DELETE FROM Tasks WHERE Id IN (SELECT Id FROM EligibleMaintenanceTaskIds);
            DROP TABLE EligibleMaintenanceTaskIds;
            """;
        await using var selectCommand = connection.CreateCommand(); selectCommand.Transaction = tx; selectCommand.CommandText = select; selectCommand.Parameters.AddWithValue("$now", now);
        await selectCommand.ExecuteNonQueryAsync(token);
        int completed = 0, failed = 0;
        await using (var counts = connection.CreateCommand())
        {
            counts.Transaction = tx;
            counts.CommandText = """
                SELECT CASE WHEN t.Status IN ('Failed','Blocked','Cancelled') THEN 'failed' ELSE 'completed' END,
                    COUNT(*) FROM Tasks t JOIN EligibleMaintenanceTaskIds e ON e.Id=t.Id GROUP BY 1
                """;
            await using var reader = await counts.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token))
            {
                if (reader.GetString(0) == "failed") failed = reader.GetInt32(1);
                else completed = reader.GetInt32(1);
            }
        }
        await using var deleteCommand = connection.CreateCommand(); deleteCommand.Transaction = tx; deleteCommand.CommandText = delete;
        await deleteCommand.ExecuteNonQueryAsync(token);
        await tx.CommitAsync(token);
        return (completed, failed);
    }

    private static void Validate(AutomationPlan plan, AutomationSchedule schedule, string key, string type)
    { if (!plan.PlanKey.Equals(key, StringComparison.OrdinalIgnoreCase) || !schedule.TaskType.Equals(type, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("自动化维护处理器绑定错误。"); }
}
