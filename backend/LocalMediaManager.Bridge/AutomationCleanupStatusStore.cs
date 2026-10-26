using System.Text.Json;

namespace LocalMediaManager.Bridge;

public sealed record AutomationCleanupItem(
    string Key, string Name, string Content, string Retention,
    DateTimeOffset? LastExecutedAt, int? CheckedCount, int? DeletedCount,
    string? Status, string? FailureReason);

/// <summary>Latest real outcome for each fixed cleanup rule. The automation run table
/// remains the authoritative history; this small application-data file feeds the modal.</summary>
public sealed class AutomationCleanupStatusStore(string root)
{
    private readonly string path = Path.Combine(root, "automation-cleanup-status.json");
    private readonly SemaphoreSlim gate = new(1, 1);
    private static readonly (string Key, string Name, string Content, string Retention)[] Rules = [
        ("completed_tasks", "已完成任务记录", "到期的任务及任务日志；保留恢复依赖", "24 小时；每次最多 250 条任务"),
        ("failed_tasks", "失败任务记录", "到期的失败、阻塞、取消任务及任务日志；保留恢复依赖", "48 小时；与成功任务共享每次 250 条上限"),
        ("metadata_reports", "元数据补全报告", "服务端生成的过期 CSV、Markdown 报告；用户下载文件不受影响", "90 天；每次最多 250 个文件")
    ];

    public async Task<IReadOnlyList<AutomationCleanupItem>> ReadAsync(CancellationToken token = default)
    {
        await gate.WaitAsync(token);
        try
        {
            var saved = await ReadSavedAsync(token);
            return Rules.Select(rule => saved.TryGetValue(rule.Key, out var outcome)
                ? new AutomationCleanupItem(rule.Key, rule.Name, rule.Content, rule.Retention,
                    outcome.LastExecutedAt, outcome.CheckedCount, outcome.DeletedCount, outcome.Status, outcome.FailureReason)
                : new AutomationCleanupItem(rule.Key, rule.Name, rule.Content, rule.Retention, null, null, null, null, null)).ToArray();
        }
        finally { gate.Release(); }
    }

    public async Task RecordAsync(string key, int? checkedCount, int? deletedCount, string? failureReason, CancellationToken token = default)
    {
        if (!Rules.Any(rule => rule.Key == key)) throw new ArgumentOutOfRangeException(nameof(key));
        await gate.WaitAsync(token);
        try
        {
            var saved = await ReadSavedAsync(token);
            saved[key] = new Outcome(DateTimeOffset.UtcNow, checkedCount, deletedCount,
                failureReason is null ? "Completed" : "Failed", failureReason);
            string? directory = Path.GetDirectoryName(path);
            if (directory is not null) Directory.CreateDirectory(directory);
            string temporaryPath = path + ".tmp";
            try
            {
                await File.WriteAllTextAsync(temporaryPath, JsonSerializer.Serialize(saved), token);
                File.Move(temporaryPath, path, true);
            }
            finally { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
        }
        finally { gate.Release(); }
    }

    private async Task<Dictionary<string, Outcome>> ReadSavedAsync(CancellationToken token)
    {
        if (!File.Exists(path)) return new(StringComparer.Ordinal);
        string json = await File.ReadAllTextAsync(path, token);
        return JsonSerializer.Deserialize<Dictionary<string, Outcome>>(json)
            ?? throw new InvalidDataException("自动清理执行记录格式无效。");
    }

    private sealed record Outcome(DateTimeOffset LastExecutedAt, int? CheckedCount, int? DeletedCount,
        string Status, string? FailureReason);
}
