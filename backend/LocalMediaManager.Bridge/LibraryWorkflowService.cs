using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Enumeration;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Hosting;

namespace LocalMediaManager.Bridge;

#pragma warning disable CS0162 // Legacy scan control branches are bypassed by persistent Task state handling.

public sealed record LibraryFolderCommand(
    string Path,
    bool IncludeSubfolders = true,
    bool Enabled = true,
    string ScanMode = "normal",
    IReadOnlyList<string>? ExcludePatterns = null);

public sealed record LibraryCommand(
    string Name,
    string? Description,
    bool Enabled,
    IReadOnlyList<LibraryFolderCommand> Folders,
    string LibraryType = nameof(LocalMediaManager.Bridge.LibraryType.Standard),
    string SourceType = nameof(LibrarySourceType.LocalStorage));

public sealed record LibraryMutationResult(long Id, bool Changed, long AuditId, string Message);
public sealed record LibraryDeletePreview(
    long LibraryId,
    string Name,
    long FolderCount,
    long LinkedFiles,
    string ConfirmationToken,
    IReadOnlyList<string> Warnings);
public sealed record LibraryMissingCleanupPreview(
    long LibraryId,
    string Name,
    long MissingFileCount,
    long AffectedMovies,
    string ConfirmationToken,
    IReadOnlyList<string> Warnings);
public sealed record LibraryMissingCleanupResult(long LibraryId, long RemovedFiles, long AffectedMovies, long AuditId, string Message);
public sealed record ScanLibraryCommand(bool FullScan = false, bool AutoSync = true);
public sealed record ScanLaunchResult(long TaskId, string Status, string Message);
public sealed record TaskMutationResult(long TaskId, string Status, string Message);

public sealed class LibraryWorkflowService(string databasePath, IMovieNumberExtractor? movieNumberExtractor = null,
    MetadataProviderSettingsService? metadataSettings = null,
    FfmpegPluginSettingsService? ffmpegSettings = null,
    ImageGenerationTaskService? imageTasks = null,
    string? allowedLibraryRoot = null,
    Action<TimeSpan>? transactionTiming = null,
    Action? progressUpdate = null) : BackgroundService
{
    // Progress is a persisted UI hint, not a per-file journal. Real scan logs
    // showed 43 progress writes taking 26 seconds for 2694 files. Bound writes
    // for fast scans while still reporting progress during slow scans.
    private const int ProgressUpdateBatchSize = 256;
    private static readonly TimeSpan ProgressUpdateInterval = TimeSpan.FromSeconds(5);
    private const int ForegroundProgressUpdateBatchSize = 512;
    private static readonly TimeSpan ForegroundProgressUpdateInterval = TimeSpan.FromSeconds(10);

    private sealed record ExistingMediaFile(long MovieId, long? LibraryId, string? FileHash, long FileSize, string? ExistsState);

    private readonly ConcurrentDictionary<string, PreviewGrant> grants = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<long, ScanControl> scanControls = new();
    internal bool IsExecuting(long id) => scanControls.ContainsKey(id);
    internal Task SignalCancellation(long id) => scanControls.TryGetValue(id, out var control) ? control.Cancellation.CancelAsync() : Task.CompletedTask;
    private readonly SemaphoreSlim scanLock = new(1, 1);
    private static string Now() => DateTimeOffset.UtcNow.ToString("O");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await RecoverInterruptedScansAsync(stoppingToken); }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
        catch (Exception error) { Console.Error.WriteLine($"Library scan recovery skipped: {error}"); }
        while (!stoppingToken.IsCancellationRequested) {
            try {
                await SqlitePriority.WaitForBackgroundTurnAsync(stoppingToken);
                long wakeVersion = TaskQueueWakeup.Capture(TaskQueueWakeup.LibraryScan);
                long? taskId = await SqliteBusyRetry.ExecuteAsync(ClaimScanAsync, stoppingToken);
                if (taskId is null) {
                    await TaskQueueWakeup.WaitAsync(TaskQueueWakeup.LibraryScan, wakeVersion, TimeSpan.FromSeconds(3), stoppingToken);
                    continue;
                }
                await RunClaimedScanAsync(taskId.Value, stoppingToken);
            } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) {
                break;
            } catch (Exception error) {
                SqliteLockDiagnostics.ObserveException(error, "claim scan", module: "Library", method: nameof(ClaimScanAsync), worker: "LibraryWorkflowService");
                Console.Error.WriteLine($"Library scan runner: {error}");
                await Task.Delay(1000, stoppingToken);
            }
        }
    }

    public async Task<LibraryMutationResult> CreateLibraryAsync(LibraryCommand input)
    {
        LibraryCommand clean = Validate(input);
        await using var connection = await OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        long id = await InsertLibraryAsync(connection, transaction, clean);
        await ReplaceFoldersAsync(connection, transaction, id, clean.Folders);
        long auditId = await AuditAsync(connection, transaction, "LibraryCreate", "Library", id, null, clean);
        await transaction.CommitAsync();
        return new(id, true, auditId, "媒体库已创建。");
    }

    public async Task<LibraryMutationResult> UpdateLibraryAsync(long libraryId, LibraryCommand input)
    {
        LibraryCommand clean = Validate(input);
        await using var connection = await OpenAsync();
        object before = await ReadLibrarySnapshotAsync(connection, libraryId)
            ?? throw new KeyNotFoundException("媒体库不存在。");
        await using var transaction = await connection.BeginTransactionAsync();
        bool hasFolderColumn = await HasColumnAsync(connection, "Libraries", "IsFolder");
        string folderSet = hasFolderColumn ? ",IsFolder=$folder" : string.Empty;
        var values = new List<(string Name, object? Value)> {
            ("$name", clean.Name), ("$description", clean.Description),
            ("$enabled", clean.Enabled ? 1 : 0), ("$type", MediaLibraryType.StorageValue(MediaLibraryType.Parse(clean.LibraryType))), ("$source", clean.SourceType),
            ("$at", Now()), ("$id", libraryId)
        };
        if (hasFolderColumn) values.Add(("$folder", string.Equals(clean.LibraryType, nameof(LibraryType.Folder), StringComparison.OrdinalIgnoreCase) ? 1 : 0));
        await ExecuteAsync(connection, transaction, $"""
            UPDATE Libraries
               SET Name=$name,Description=$description,IsEnabled=$enabled,LibraryType=$type{folderSet},SourceType=$source,
                   AvailabilityStatus=CASE WHEN SourceType=$source THEN AvailabilityStatus ELSE 'Online' END,
                   LastAvailabilityCheckAt=CASE WHEN SourceType=$source THEN LastAvailabilityCheckAt ELSE NULL END,
                   LastAvailabilityError=CASE WHEN SourceType=$source THEN LastAvailabilityError ELSE NULL END,
                   UpdatedAt=$at
             WHERE Id=$id
            """, values.ToArray());
        await ReplaceFoldersAsync(connection, transaction, libraryId, clean.Folders);
        long auditId = await AuditAsync(connection, transaction, "LibraryUpdate", "Library", libraryId, before, clean);
        await transaction.CommitAsync();
        return new(libraryId, true, auditId, "媒体库已保存。");
    }

    public async Task<LibraryDeletePreview> PreviewDeleteLibraryAsync(long libraryId)
    {
        await using var connection = await OpenAsync();
        string? name = await ScalarTextAsync(connection, null, "SELECT Name FROM Libraries WHERE Id=$id", ("$id", libraryId));
        if (name is null) throw new KeyNotFoundException("媒体库不存在。");
        long folders = await ScalarLongAsync(connection, null, "SELECT COUNT(*) FROM LibraryFolders WHERE LibraryId=$id", ("$id", libraryId));
        long files = await ScalarLongAsync(connection, null, "SELECT COUNT(*) FROM MediaFiles WHERE LibraryId=$id", ("$id", libraryId));
        string token = Grant("LibraryDelete", libraryId);
        return new(libraryId, name, folders, files, token, [
            "只删除媒体库定义和来源文件夹，不删除影片记录或媒体文件。",
            files > 0 ? $"{files} 个媒体文件将解除媒体库关联，影片仍保留在数据库中。" : "当前没有关联媒体文件。",
            "确认后立即处理媒体库定义。"
        ]);
    }

    public async Task<LibraryMutationResult> DeleteLibraryAsync(long libraryId, ConfirmCommand input)
    {
        Consume(input.ConfirmationToken, "LibraryDelete", libraryId);
        await using var connection = await OpenAsync();
        object before = await ReadLibrarySnapshotAsync(connection, libraryId)
            ?? throw new KeyNotFoundException("媒体库不存在。");
        await using var transaction = await connection.BeginTransactionAsync();
        await ExecuteAsync(connection, transaction, "DELETE FROM Libraries WHERE Id=$id", ("$id", libraryId));
        long auditId = await AuditAsync(connection, transaction, "LibraryDelete", "Library", libraryId, before, new { });
        await transaction.CommitAsync();
        return new(libraryId, true, auditId, "媒体库定义已删除；影片记录和媒体文件未删除。");
    }

    private async Task EnsureNotFolderLibraryAsync(SqliteConnection connection, long libraryId)
    {
        bool hasFolderColumn = await HasColumnAsync(connection, "Libraries", "IsFolder");
        string folderPredicate = MetadataHealthDefinition.NonFolderLibrary("Libraries", hasFolderColumn);
        long folder = await ScalarLongAsync(connection, null,
            $"SELECT COUNT(*) FROM Libraries WHERE Id=$id AND NOT ({folderPredicate})", ("$id", libraryId));
        if (folder > 0) throw new InvalidOperationException("文件夹媒体库不参与缺失文件统计和清理。");
    }

    public async Task<LibraryMissingCleanupPreview> PreviewMissingCleanupAsync(long libraryId)
    {
        await using var connection = await OpenAsync();
        await EnsureNotFolderLibraryAsync(connection, libraryId);
        string? name = await ScalarTextAsync(connection, null, "SELECT Name FROM Libraries WHERE Id=$id", ("$id", libraryId));
        if (name is null) throw new KeyNotFoundException("媒体库不存在。");
        long missingFiles = await ScalarLongAsync(connection, null,
            "SELECT COUNT(*) FROM MediaFiles WHERE LibraryId=$id AND IsPrimary=1 AND MediaType='Video' AND ExistsState='Missing'", ("$id", libraryId));
        long affectedMovies = await ScalarLongAsync(connection, null,
            "SELECT COUNT(DISTINCT MovieId) FROM MediaFiles WHERE LibraryId=$id AND IsPrimary=1 AND MediaType='Video' AND ExistsState='Missing'", ("$id", libraryId));
        string token = Grant("LibraryMissingCleanup", libraryId);
        return new(libraryId, name, missingFiles, affectedMovies, token, [
            $"将从数据库移除 {missingFiles} 条已确认缺失的文件关联，涉及 {affectedMovies} 部影片。",
            "不会删除磁盘上的任何文件，也不会删除影片元数据、评分、收藏或标签。",
            "确认后立即清理关联；重新出现的文件可通过扫描再次关联。"
        ]);
    }

    public async Task<LibraryMissingCleanupResult> CleanupMissingAsync(long libraryId, ConfirmCommand input)
    {
        Consume(input.ConfirmationToken, "LibraryMissingCleanup", libraryId);
        await using var connection = await OpenAsync();
        await EnsureNotFolderLibraryAsync(connection, libraryId);
        await using var transaction = await connection.BeginTransactionAsync();
        long affectedMovies = await ScalarLongAsync(connection, transaction,
            "SELECT COUNT(DISTINCT MovieId) FROM MediaFiles WHERE LibraryId=$id AND IsPrimary=1 AND MediaType='Video' AND ExistsState='Missing'", ("$id", libraryId));
        long missingFiles = await ScalarLongAsync(connection, transaction,
            "SELECT COUNT(*) FROM MediaFiles WHERE LibraryId=$id AND IsPrimary=1 AND MediaType='Video' AND ExistsState='Missing'", ("$id", libraryId));
        await ExecuteAsync(connection, transaction,
            "DELETE FROM MediaFiles WHERE LibraryId=$id AND IsPrimary=1 AND MediaType='Video' AND ExistsState='Missing'", ("$id", libraryId));
        long auditId = await AuditAsync(connection, transaction, "LibraryMissingCleanup", "Library", libraryId,
            new { MissingFiles = missingFiles, AffectedMovies = affectedMovies }, new { RemovedFiles = missingFiles });
        await transaction.CommitAsync();
        return new(libraryId, missingFiles, affectedMovies, auditId, $"已清理 {missingFiles} 条缺失文件记录，涉及 {affectedMovies} 部影片。");
    }

    public async Task<ScanLaunchResult> StartScanAsync(long libraryId, ScanLibraryCommand input)
    {
        await using var connection = await OpenAsync();
        long exists = await ScalarLongAsync(connection, null,
            "SELECT COUNT(*) FROM Libraries WHERE Id=$id AND IsEnabled=1", ("$id", libraryId));
        if (exists == 0) throw new KeyNotFoundException("媒体库不存在或已停用。");
        long activeScanId = await ScalarLongAsync(connection, null,
            "SELECT COALESCE(MAX(Id),0) FROM Tasks WHERE TaskType='Scan' AND Status IN ('Pending','Preparing','Running','Retrying') AND json_valid(PayloadJson) AND json_extract(PayloadJson,'$.LibraryId')=$id",
            ("$id", libraryId));
        if (activeScanId > 0) return new(activeScanId, "Running", "该媒体库已有正在进行的扫描任务，已复用当前任务。");
        string at = Now();
        long taskId = await InsertIdAsync(connection, null, """
            INSERT INTO Tasks(TaskType,Status,Stage,Progress,TotalItems,CompletedItems,PayloadJson,CreatedAt,UpdatedAt)
            VALUES('Scan','Pending','Pending',0,0,0,$payload,$at,$at);
            SELECT last_insert_rowid();
            """, ("$payload", JsonSerializer.Serialize(new { LibraryId = libraryId, input.FullScan, input.AutoSync })), ("$at", at));
        await LogAsync(connection, null, taskId, "Info", "扫描任务已进入队列。");
        TaskQueueWakeup.Signal(TaskQueueWakeup.LibraryScan);
        return new(taskId, "Pending", "扫描任务已创建，可在任务中心查看进度。");
    }

    public async Task<TaskMutationResult> PauseTaskAsync(long taskId)
    {
        await using var persistentConnection = await OpenAsync();
        if (await ScalarLongAsync(persistentConnection, null, "SELECT COUNT(*) FROM Tasks WHERE Id=$id AND TaskType='Scan'", ("$id", taskId)) == 0)
            throw new KeyNotFoundException("任务不存在。");
        if (scanControls.TryGetValue(taskId, out ScanControl? persistentControl)) persistentControl.Paused = true;
        await ExecuteAsync(persistentConnection, null, """
            UPDATE Tasks
               SET Status='Paused',Stage='Paused',UpdatedAt=$at
             WHERE Id=$id AND Status IN ('Pending','Retrying','Preparing','Running')
            """, ("$at", Now()), ("$id", taskId));
        await LogAsync(persistentConnection, null, taskId, "Info", "任务已暂停。");
        return new(taskId, "Paused", "任务已暂停。");

        if (!scanControls.TryGetValue(taskId, out ScanControl? control))
            throw new InvalidOperationException("该任务不在当前会话中运行，无法暂停。");
        control.Paused = true;
        await using var connection = await OpenAsync();
        await ExecuteAsync(connection, null, "UPDATE Tasks SET Status='Paused' WHERE Id=$id AND Status IN ('Pending','Running')", ("$id", taskId));
        await LogAsync(connection, null, taskId, "Info", "任务已暂停。");
        return new(taskId, "Paused", "任务已暂停。");
    }

    public async Task<TaskMutationResult> ResumeTaskAsync(long taskId)
    {
        await using var persistentConnection = await OpenAsync();
        if (await ScalarLongAsync(persistentConnection, null, "SELECT COUNT(*) FROM Tasks WHERE Id=$id AND TaskType='Scan'", ("$id", taskId)) == 0)
            throw new KeyNotFoundException("任务不存在。");
        if (scanControls.TryGetValue(taskId, out ScanControl? persistentControl)) persistentControl.Paused = false;
        await ExecuteAsync(persistentConnection, null, """
            UPDATE Tasks
               SET Status='Pending',Stage='Pending',UpdatedAt=$at
             WHERE Id=$id AND Status='Paused'
            """, ("$at", Now()), ("$id", taskId));
        await LogAsync(persistentConnection, null, taskId, "Info", "任务已继续。");
        TaskQueueWakeup.Signal(TaskQueueWakeup.LibraryScan);
        return new(taskId, "Pending", "任务已继续。");

        if (!scanControls.TryGetValue(taskId, out ScanControl? control))
            throw new InvalidOperationException("该任务不在当前会话中运行，无法继续。");
        control.Paused = false;
        await using var connection = await OpenAsync();
        await ExecuteAsync(connection, null, "UPDATE Tasks SET Status='Running' WHERE Id=$id AND Status='Paused'", ("$id", taskId));
        await LogAsync(connection, null, taskId, "Info", "任务已继续。");
        return new(taskId, "Running", "任务已继续。");
    }

    public async Task<TaskMutationResult> CancelTaskAsync(long taskId)
    {
        await using var persistentConnection = await OpenAsync();
        string? persistentStatus = await ScalarTextAsync(persistentConnection, null, "SELECT Status FROM Tasks WHERE Id=$id AND TaskType='Scan'", ("$id", taskId));
        if (persistentStatus is null) throw new KeyNotFoundException("任务不存在。");
        if (persistentStatus is "Completed" or "Failed" or "Cancelled") throw new InvalidOperationException("该任务已经结束。");
        if (scanControls.TryGetValue(taskId, out ScanControl? persistentControl)) persistentControl.Cancellation.Cancel();
        await ExecuteAsync(persistentConnection, null, """
            UPDATE Tasks
               SET Status='Cancelled',Stage='Cancelled',CancellationRequested=1,CompletedAt=$at,UpdatedAt=$at
             WHERE Id=$id
            """, ("$at", Now()), ("$id", taskId));
        await LogAsync(persistentConnection, null, taskId, "Warning", "任务已由用户取消。");
        return new(taskId, "Cancelled", "任务已取消；已经提交的单项导入不会回滚。");

        await using var connection = await OpenAsync();
        string? status = await ScalarTextAsync(connection, null, "SELECT Status FROM Tasks WHERE Id=$id", ("$id", taskId));
        if (status is null) throw new KeyNotFoundException("任务不存在。");
        if (status is "Completed" or "Failed" or "Cancelled") throw new InvalidOperationException("该任务已经结束。");
        if (scanControls.TryGetValue(taskId, out ScanControl? control)) control.Cancellation.Cancel();
        await ExecuteAsync(connection, null, "UPDATE Tasks SET Status='Cancelled',CompletedAt=$at WHERE Id=$id", ("$at", Now()), ("$id", taskId));
        await LogAsync(connection, null, taskId, "Warning", "任务已由用户取消。");
        return new(taskId, "Cancelled", "任务已取消；已经提交的单项导入不会回滚。");
    }

    public async Task<ScanLaunchResult> RetryTaskAsync(long taskId)
    {
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT TaskType,Status,PayloadJson FROM Tasks WHERE Id=$id";
        command.Parameters.AddWithValue("$id", taskId);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) throw new KeyNotFoundException("任务不存在。");
        string type = reader.GetString(0);
        string status = reader.GetString(1);
        string payload = reader.IsDBNull(2) ? "" : reader.GetString(2);
        if (type != "Scan") throw new InvalidOperationException("当前仅扫描任务支持重试。");
        if (status is not ("Failed" or "Cancelled")) throw new InvalidOperationException("只有失败或已取消的任务可以重试。");
        _ = payload;
        await ExecuteAsync(connection, null, """
            UPDATE Tasks
               SET Status='Retrying',Stage='Retrying',Progress=0,CompletedItems=0,ErrorMessage=NULL,
                   CompletedAt=NULL,CancellationRequested=0,RetryCount=RetryCount+1,UpdatedAt=$at
             WHERE Id=$id
            """, ("$at", Now()), ("$id", taskId));
        await LogAsync(connection, null, taskId, "Info", "扫描任务已进入重试队列。");
        TaskQueueWakeup.Signal(TaskQueueWakeup.LibraryScan);
        return new(taskId, "Retrying", "扫描任务已进入重试队列。");
    }

    public async Task<bool> RunQueuedScanForTestsAsync(long taskId, CancellationToken cancellationToken = default)
    {
        if (!await ClaimSpecificScanAsync(taskId, cancellationToken)) return false;
        await RunClaimedScanAsync(taskId, cancellationToken);
        return true;
    }

    public Task RecoverInterruptedScansForTestsAsync(CancellationToken cancellationToken = default) =>
        RecoverInterruptedScansAsync(cancellationToken);

    private async Task RunClaimedScanAsync(long taskId, CancellationToken cancellationToken)
    {
        ScanTaskPayload payload = await ReadScanTaskPayloadAsync(taskId, cancellationToken);
        scanControls[taskId] = new ScanControl();
        using CancellationTokenRegistration registration = cancellationToken.Register(() => {
            if (scanControls.TryGetValue(taskId, out ScanControl? control)) control.Cancellation.Cancel();
        });
        await ExecuteScanAsync(taskId, payload.LibraryId, new(payload.FullScan, payload.AutoSync));
    }

    private async Task RecoverInterruptedScansAsync(CancellationToken token)
    {
        await using var connection = await OpenAsync();
        var recovered = new List<long>();
        await using (var command = connection.CreateCommand()) {
            command.CommandText = "SELECT Id FROM Tasks WHERE TaskType='Scan' AND Status IN ('Preparing','Running')";
            await using var reader = await command.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token)) recovered.Add(reader.GetInt64(0));
        }
        await ExecuteAsync(connection, null, """
            UPDATE Tasks
               SET Status='Retrying',Stage='Retrying',RetryCount=RetryCount+1,
                   ErrorMessage='上次扫描异常中断，已恢复到可重试队列。',UpdatedAt=$at
             WHERE TaskType='Scan' AND Status IN ('Preparing','Running')
            """, ("$at", Now()));
        foreach (long id in recovered)
            await LogAsync(connection, null, id, "Warning", "上次扫描异常中断，任务已恢复到可重试队列。");
    }

    private async Task<long?> ClaimScanAsync(CancellationToken token)
    {
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE Tasks
               SET Status='Preparing',Stage='Preparing',StartedAt=COALESCE(StartedAt,$at),
                   UpdatedAt=$at,CancellationRequested=0
             WHERE Id=(
                SELECT Id FROM Tasks
                 WHERE TaskType='Scan' AND Status IN ('Pending','Retrying')
                 ORDER BY Id
                 LIMIT 1
             )
             RETURNING Id
            """;
        command.Parameters.AddWithValue("$at", Now());
        object? result = await command.ExecuteScalarAsync(token);
        return result is null or DBNull ? null : Convert.ToInt64(result);
    }

    private async Task<bool> ClaimSpecificScanAsync(long taskId, CancellationToken token)
    {
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE Tasks
               SET Status='Preparing',Stage='Preparing',StartedAt=COALESCE(StartedAt,$at),
                   UpdatedAt=$at,CancellationRequested=0
             WHERE Id=$id AND TaskType='Scan' AND Status IN ('Pending','Retrying')
             RETURNING Id
            """;
        command.Parameters.AddWithValue("$at", Now());
        command.Parameters.AddWithValue("$id", taskId);
        object? result = await command.ExecuteScalarAsync(token);
        return result is not null and not DBNull;
    }

    private async Task<ScanTaskPayload> ReadScanTaskPayloadAsync(long taskId, CancellationToken token)
    {
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT PayloadJson FROM Tasks WHERE Id=$id AND TaskType='Scan'";
        command.Parameters.AddWithValue("$id", taskId);
        string payload = Convert.ToString(await command.ExecuteScalarAsync(token)) ?? "{}";
        using JsonDocument json = JsonDocument.Parse(payload);
        long libraryId = json.RootElement.GetProperty("LibraryId").GetInt64();
        bool fullScan = json.RootElement.TryGetProperty("FullScan", out JsonElement full) && full.GetBoolean();
        bool autoSync = !json.RootElement.TryGetProperty("AutoSync", out JsonElement sync) || sync.GetBoolean();
        return new(libraryId, fullScan, autoSync);
    }

    private async Task ExecuteScanAsync(long taskId, long libraryId, ScanLibraryCommand input)
    {
        if (!scanControls.TryGetValue(taskId, out ScanControl? control)) return;
        using IDisposable? performanceOperation = PerformanceDiagnosticsRuntime.Service?.PushOperation($"scan-task-{taskId}");
        using IDisposable scanTotal = PerformanceDiagnosticsRuntime.BeginSpan("Scan", "LibraryScan", "SCAN_TOTAL", null,
            new Dictionary<string, object?> { ["taskId"] = taskId, ["libraryId"] = libraryId, ["directoryConcurrency"] = 1, ["fileConcurrency"] = 1, ["probeConcurrency"] = 1, ["dbConcurrency"] = 1 });
        using PerformanceStageAggregation scanMetrics = PerformanceDiagnosticsRuntime.BeginAggregation("Scan", "LibraryScan");
        bool lockAcquired = false;
        int completed = 0;
        int totalCandidates = 0;
        try {
            await scanLock.WaitAsync(control.Cancellation.Token);
            lockAcquired = true;
            await using var connection = await OpenAsync();
            await ExecuteAsync(connection, null,
                "UPDATE Tasks SET Status='Running',Stage='Running',StartedAt=COALESCE(StartedAt,$at),UpdatedAt=$at WHERE Id=$id", ("$at", Now()), ("$id", taskId));
            await LogAsync(connection, null, taskId, "Info", input.FullScan ? "开始全量扫描。" : "开始增量扫描。");

            LibraryType libraryType = MediaLibraryType.Parse(await ScalarTextAsync(connection, null,
                "SELECT LibraryType FROM Libraries WHERE Id=$id", ("$id", libraryId)));
            if (await HasColumnAsync(connection, "Libraries", "IsFolder")
                && await ScalarLongAsync(connection, null, "SELECT COALESCE(IsFolder,0) FROM Libraries WHERE Id=$id", ("$id", libraryId)) == 1)
                libraryType = LibraryType.Folder;
            LibrarySourceType sourceType = MediaLibrarySourceType.Parse(await ScalarTextAsync(connection, null,
                "SELECT SourceType FROM Libraries WHERE Id=$id", ("$id", libraryId)));
            bool autoSyncEnabled = metadataSettings is null || (await metadataSettings.ReadMetaTubeAsync()).AutoExecute;
            bool autoSync = libraryType == LibraryType.Standard && input.AutoSync && autoSyncEnabled;
            bool autoScreenshotAfterLocalImport = (libraryType == LibraryType.Local || libraryType == LibraryType.Folder)
                && ffmpegSettings is not null
                && (await ffmpegSettings.ReadAsync(control.Cancellation.Token)).AutoScreenshotAfterLocalImport;
            await LogAsync(connection, null, taskId, "Info", $"媒体库类型：{libraryType}；来源类型：{sourceType}；元数据自动同步：{autoSync}。");

            IReadOnlyList<ScanFolder> folders;
            using (scanMetrics.Measure("MEDIA_ROOT_ENUM"))
                folders = await ReadScanFoldersAsync(connection, libraryId);
            if (folders.Count == 0) throw new InvalidOperationException("媒体库没有启用的来源文件夹。");
            long minimumFileSizeBytes = await ReadMinimumFileSizeBytesAsync(connection);

            var candidates = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var folderErrors = new List<string>();
            if (sourceType == LibrarySourceType.RemoteMount) {
                foreach (ScanFolder folder in folders) {
                    string? availabilityError = ProbeDirectory(folder.Path);
                    if (availabilityError is not null) folderErrors.Add(availabilityError);
                }
                if (folderErrors.Count > 0) {
                    await SetLibraryAvailabilityAsync(connection, libraryId, LibraryAvailabilityStatus.Offline, string.Join("；", folderErrors));
                    await CompleteOfflineScanAsync(connection, taskId, folderErrors);
                    return;
                }
            }
            foreach (ScanFolder folder in folders) {
                using (scanMetrics.Measure("CONTROL_WAIT")) await WaitIfPausedAsync(connection, taskId, control);
                control.Cancellation.Token.ThrowIfCancellationRequested();
                bool directoryExists;
                using (scanMetrics.Measure("DIRECTORY_ENUM"))
                    directoryExists = Directory.Exists(folder.Path);
                if (!directoryExists) {
                    string error = $"来源文件夹不存在：{folder.Path}";
                    folderErrors.Add(error);
                    await LogAsync(connection, null, taskId, "Warning", error);
                    continue;
                }
                try {
                    var options = new EnumerationOptions {
                        RecurseSubdirectories = folder.IncludeSubfolders,
                        IgnoreInaccessible = sourceType != LibrarySourceType.RemoteMount,
                        ReturnSpecialDirectories = false,
                        AttributesToSkip = FileAttributes.System
                    };
                    var enumerable = new FileSystemEnumerable<(string FullPath, long Length)>(
                        folder.Path,
                        (ref FileSystemEntry entry) => (entry.ToFullPath(), entry.Length),
                        options) {
                        ShouldRecursePredicate = (ref FileSystemEntry entry) => {
                            ReadOnlySpan<char> name = entry.FileName;
                            return !name.Equals("@eaDir", StringComparison.OrdinalIgnoreCase)
                                && !name.Equals("#recycle", StringComparison.OrdinalIgnoreCase)
                                && !name.Equals(".Trash", StringComparison.OrdinalIgnoreCase)
                                && !name.StartsWith(".Trash-", StringComparison.OrdinalIgnoreCase)
                                && !name.Equals(".lmm-cache", StringComparison.OrdinalIgnoreCase)
                                && !name.Equals(".lmm-temp", StringComparison.OrdinalIgnoreCase)
                                && !name.StartsWith(".lmm-delete", StringComparison.OrdinalIgnoreCase);
                        },
                        ShouldIncludePredicate = (ref FileSystemEntry entry) =>
                            !entry.IsDirectory && entry.Length >= minimumFileSizeBytes,
                    };
                    using (scanMetrics.Measure("FILE_DISCOVERY"))
                        foreach ((string file, long length) in enumerable) {
                            bool accepted;
                            using (scanMetrics.Measure("FILE_FILTER"))
                                accepted = MediaFileExtensions.IsLibraryVideoFile(file)
                                    && !IsExcluded(folder.Path, file, folder.ExcludePatterns);
                            if (accepted) candidates[Path.GetFullPath(file)] = length;
                        }
                } catch (Exception error) {
                    string message = $"扫描来源失败：{folder.Path}；{error.Message}";
                    folderErrors.Add(message);
                    await LogAsync(connection, null, taskId, "Error", message);
                }
            }

            if (folderErrors.Count > 0) {
                await SetLibraryAvailabilityAsync(connection, libraryId, LibraryAvailabilityStatus.Offline, string.Join("；", folderErrors));
                if (sourceType == LibrarySourceType.RemoteMount) {
                    await CompleteOfflineScanAsync(connection, taskId, folderErrors);
                    return;
                }
            } else {
                await SetLibraryAvailabilityAsync(connection, libraryId, LibraryAvailabilityStatus.Online, null);
            }

            await ExecuteAsync(connection, null, "UPDATE Tasks SET TotalItems=$total WHERE Id=$id",
                ("$total", candidates.Count), ("$id", taskId));
            totalCandidates = candidates.Count;
            Dictionary<string, ExistingMediaFile[]> existingMediaFilesByPath;
            using (scanMetrics.Measure("DB_LOOKUP"))
                existingMediaFilesByPath = await LoadExistingMediaFilesForScanAsync(connection, candidates.Keys, control.Cancellation.Token);

            // Identify files that actually require fingerprinting/DB work so unchanged scans skip code-index loading & lock creation.
            var filesNeedingFingerprint = new List<(string Path, long Length)>();
            foreach ((string candidatePath, long candidateLength) in candidates) {
                if (!IsUnchangedExistingFile(NormalizePath(candidatePath), candidateLength, libraryId, existingMediaFilesByPath))
                    filesNeedingFingerprint.Add((candidatePath, candidateLength));
            }
            Dictionary<string, List<long>> normalizedCodeIndex = libraryType != LibraryType.Folder && filesNeedingFingerprint.Count > 0
                ? await LoadMovieCodeIndexAsync(connection)
                : new Dictionary<string, List<long>>(StringComparer.OrdinalIgnoreCase);
            var precomputedFingerprints = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (filesNeedingFingerprint.Count >= 4) {
                using (scanMetrics.Measure("MEDIA_PROBE")) {
                    await Parallel.ForEachAsync(filesNeedingFingerprint,
                        new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = control.Cancellation.Token },
                        async (entry, fpToken) => {
                            try {
                                string normalized = NormalizePath(entry.Path);
                                if (existingMediaFilesByPath.TryGetValue(normalized, out ExistingMediaFile[]? rows)
                                    && rows.Length > 0
                                    && !string.IsNullOrWhiteSpace(rows[0].FileHash)
                                    && rows[0].FileHash!.StartsWith("sample-v1:", StringComparison.OrdinalIgnoreCase)
                                    && rows[0].FileSize == entry.Length) {
                                    precomputedFingerprints[entry.Path] = rows[0].FileHash!;
                                    return;
                                }
                                precomputedFingerprints[entry.Path] = await ComputeMediaFingerprintAsync(entry.Path, entry.Length, fpToken);
                            } catch (OperationCanceledException) when (fpToken.IsCancellationRequested) { throw; }
                            catch { /* Individual file errors will be reported accurately inside ImportFileAsync. */ }
                        });
                }
            }

            int imported = 0, skipped = 0, restored = 0, failed = 0;
            int lastProgressUpdate = 0;
            long lastProgressUpdateAt = Stopwatch.GetTimestamp();
            foreach ((string path, long fileLength) in candidates) {
                using (scanMetrics.Measure("CONTROL_WAIT")) await WaitIfPausedAsync(connection, taskId, control);
                control.Cancellation.Token.ThrowIfCancellationRequested();
                try {
                    ImportOutcome outcome;
                    string? folderRelativePath = libraryType == LibraryType.Folder
                            ? folders.Where(folder => IsWithinRoot(path, folder.Path))
                                .OrderByDescending(folder => folder.Path.Length)
                                .Select(folder => Path.GetRelativePath(folder.Path, path).Replace(Path.DirectorySeparatorChar, '/'))
                                .FirstOrDefault()
                            : null;
                    precomputedFingerprints.TryGetValue(path, out string? precomputedFingerprint);
                    using (scanMetrics.Measure("MOVIE_IDENTIFICATION"))
                        outcome = await ImportFileAsync(connection, taskId, libraryId, path, fileLength, precomputedFingerprint, folderRelativePath, autoSync, autoScreenshotAfterLocalImport, libraryType, scanMetrics, normalizedCodeIndex, existingMediaFilesByPath, control.Cancellation.Token);
                    imported += outcome.Imported ? 1 : 0;
                    skipped += outcome.Imported ? 0 : 1;
                    restored += outcome.RatingRestored ? 1 : 0;
                } catch (OperationCanceledException) when (control.Cancellation.IsCancellationRequested) {
                    throw;
                } catch (Exception error) {
                    failed++;
                    await LogAsync(connection, null, taskId, "Error", $"导入失败：{Path.GetFileName(path)}；{error.Message}");
                }
                completed++;
                double progress = candidates.Count == 0 ? 100 : completed * 100d / candidates.Count;
                // A progress row is a UI hint. During foreground traffic,
                // coalesce more of these short background writes; the final
                // result is still persisted at scan completion.
                bool foregroundActive = SqlitePriority.ForegroundActive;
                int progressBatchSize = foregroundActive ? ForegroundProgressUpdateBatchSize : ProgressUpdateBatchSize;
                TimeSpan progressInterval = foregroundActive ? ForegroundProgressUpdateInterval : ProgressUpdateInterval;
                if (completed == candidates.Count || completed - lastProgressUpdate >= progressBatchSize
                    || Stopwatch.GetElapsedTime(lastProgressUpdateAt) >= progressInterval) {
                    using (scanMetrics.Measure("PROGRESS_UPDATE"))
                    {
                        progressUpdate?.Invoke();
                        await ExecuteAsync(connection, null,
                            "UPDATE Tasks SET Progress=$progress,CompletedItems=$completed,UpdatedAt=$at WHERE Id=$id",
                            control.Cancellation.Token,
                            ("$progress", progress), ("$completed", completed), ("$at", Now()), ("$id", taskId));
                    }
                    lastProgressUpdate = completed;
                    lastProgressUpdateAt = Stopwatch.GetTimestamp();
                }
            }

            int missing = 0;
            using (scanMetrics.Measure("POST_PROCESSING"))
                if (input.FullScan && folderErrors.Count == 0)
                    missing = await RefreshMissingStatesAsync(connection, libraryId, candidates.Keys, scanMetrics);

            control.Cancellation.Token.ThrowIfCancellationRequested();

            string finished = Now();
            foreach (ScanFolder folder in folders)
                await ExecuteAsync(connection, null, "UPDATE LibraryFolders SET LastScannedAt=$at,UpdatedAt=$at WHERE Id=$id",
                    ("$at", finished), ("$id", folder.Id));
            string result = JsonSerializer.Serialize(new { Imported = imported, Skipped = skipped, Failed = failed, RatingRestored = restored, Missing = missing, FolderErrors = folderErrors.Count });
            string status = failed > 0 || folderErrors.Count > 0 ? "Failed" : "Completed";
            string? errorMessage = status == "Failed" ? $"{failed + folderErrors.Count} 项失败；其余项目已安全完成。" : null;
            await ExecuteAsync(connection, null, """
                UPDATE Tasks SET Status=$status,Stage=$status,Progress=100,CompletedItems=$completed,ResultJson=$result,
                                 ErrorMessage=$error,CompletedAt=$at,UpdatedAt=$at WHERE Id=$id
                """, ("$status", status), ("$completed", completed), ("$result", result),
                ("$error", errorMessage), ("$at", finished), ("$id", taskId));
            await LogAsync(connection, null, taskId, status == "Completed" ? "Info" : "Warning",
                $"扫描结束：新增 {imported}，跳过 {skipped}，失败 {failed}，恢复评分 {restored}。");
        } catch (OperationCanceledException) {
            try {
                await using var connection = await OpenAsync();
                double progress = totalCandidates == 0 ? 0 : completed * 100d / totalCandidates;
                await ExecuteAsync(connection, null, "UPDATE Tasks SET Status='Cancelled',Stage='Cancelled',Progress=$progress,CompletedItems=$completed,CompletedAt=COALESCE(CompletedAt,$at),UpdatedAt=$at WHERE Id=$id",
                    ("$progress", progress), ("$completed", completed), ("$at", Now()), ("$id", taskId));
            } catch (Exception persistenceError) { Console.Error.WriteLine($"Could not persist cancellation for task {taskId}: {persistenceError}"); }
        } catch (Exception error) {
            try {
                await using var connection = await OpenAsync();
                await ExecuteAsync(connection, null, "UPDATE Tasks SET Status='Failed',Stage='Failed',Progress=$progress,CompletedItems=$completed,ErrorMessage=$error,CompletedAt=$at,UpdatedAt=$at WHERE Id=$id",
                    ("$progress", totalCandidates == 0 ? 0 : completed * 100d / totalCandidates), ("$completed", completed), ("$error", error.Message), ("$at", Now()), ("$id", taskId));
                await LogAsync(connection, null, taskId, "Error", error.Message);
            } catch (Exception persistenceError) {
                Console.Error.WriteLine($"Scan task {taskId} failed and could not persist its error: {persistenceError}");
            }
        } finally {
            if (lockAcquired) scanLock.Release();
            scanControls.TryRemove(taskId, out _);
            control.Cancellation.Dispose();
        }
    }

    private async Task WaitIfPausedAsync(SqliteConnection connection, long taskId, ScanControl control)
    {
        control.Cancellation.Token.ThrowIfCancellationRequested();
        // User controls update the in-process token/flag immediately. Persisted
        // state is still checked for external commands, without opening and
        // configuring another connection for every discovered media file.
        if (!control.Paused && Environment.TickCount64 < control.NextStateCheckAt) return;
        while (true) {
            control.Cancellation.Token.ThrowIfCancellationRequested();
            string? status = await ScalarTextAsync(connection, null, "SELECT Status FROM Tasks WHERE Id=$id", ("$id", taskId));
            if (status == "Cancelled") throw new OperationCanceledException(control.Cancellation.Token);
            if (status != "Paused" && !control.Paused) {
                if (status == "Pending")
                    await ExecuteAsync(connection, null, "UPDATE Tasks SET Status='Running',Stage='Running',UpdatedAt=$at WHERE Id=$id AND Status='Pending'", ("$at", Now()), ("$id", taskId));
                control.NextStateCheckAt = Environment.TickCount64 + 250;
                return;
            }
            await Task.Delay(100, control.Cancellation.Token);
        }
    }

    private static bool IsUnchangedExistingFile(string normalizedPath, long fileLength, long libraryId,
        IReadOnlyDictionary<string, ExistingMediaFile[]> existingMediaFilesByPath)
    {
        if (!existingMediaFilesByPath.TryGetValue(normalizedPath, out ExistingMediaFile[]? rows) || rows.Length != 1)
            return false;
        ExistingMediaFile existing = rows[0];
        return existing.MovieId > 0
            && existing.LibraryId == libraryId
            && string.Equals(existing.ExistsState, "Present", StringComparison.OrdinalIgnoreCase)
            && existing.FileSize == fileLength
            && !string.IsNullOrWhiteSpace(existing.FileHash)
            && existing.FileHash.StartsWith("sample-v1:", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<ImportOutcome> ImportFileAsync(SqliteConnection connection, long scanTaskId, long libraryId, string path, long fileLength,
        string? precomputedFingerprint, string? folderRelativePath, bool autoSync,
        bool autoScreenshotAfterLocalImport, LibraryType libraryType, PerformanceStageAggregation scanMetrics,
        Dictionary<string, List<long>> normalizedCodeIndex, IReadOnlyDictionary<string, ExistingMediaFile[]> existingMediaFilesByPath,
        CancellationToken cancellationToken)
    {
        string normalized = NormalizePath(path);
        // Unchanged registered files perform zero DB/disk mutations: skip before acquiring MediaMutationGuard
        // so incremental scans never spawn thousands of .delete-scopes lock files or SQLite reads.
        if (IsUnchangedExistingFile(normalized, fileLength, libraryId, existingMediaFilesByPath))
            return new(false, false);

        IDisposable deletePermit;
        try { deletePermit = await MediaMutationGuard.EnterAsync(databasePath, null, [path], cancellationToken); }
        catch (MediaDeletionConflictException) { return new(false, false); }
        using var deletePermitLifetime = deletePermit;
        string fileName = Path.GetFileName(path);
        string fileExtension = Path.GetExtension(path);
        ExistingMediaFile[] existingRows = existingMediaFilesByPath.TryGetValue(normalized, out ExistingMediaFile[]? cachedRows)
            ? cachedRows
            : [];
        ExistingMediaFile? existing = existingRows.FirstOrDefault();
        string? existingFingerprint = existing?.FileHash;
        long existingSize = existing?.FileSize ?? 0;
        string preparedFingerprint;
        if (!string.IsNullOrWhiteSpace(precomputedFingerprint))
            preparedFingerprint = precomputedFingerprint;
        else
            using (scanMetrics.Measure("MEDIA_PROBE"))
                preparedFingerprint = !string.IsNullOrWhiteSpace(existingFingerprint)
                    && existingFingerprint.StartsWith("sample-v1:", StringComparison.OrdinalIgnoreCase)
                    && existingSize == fileLength
                    ? existingFingerprint
                    : await ComputeMediaFingerprintAsync(path, fileLength, cancellationToken);

        // File probing is finished; yield before taking the per-file write lock.
        // Never wait inside a transaction, where that would retain the lock.
        await SqlitePriority.WaitForBackgroundTurnAsync(cancellationToken);
        Stopwatch transactionStopwatch = Stopwatch.StartNew();
        await using var transaction = await connection.BeginTransactionAsync();
        using var diagnostics = SqliteLockDiagnostics.Begin("Library", nameof(ImportFileAsync), scanTaskId, null, transaction);
        long existingInTransaction;
        using (scanMetrics.Measure("DB_LOOKUP"))
            existingInTransaction = await ScalarLongAsync(connection, transaction,
                "SELECT COALESCE(MAX(MovieId),0) FROM MediaFiles WHERE NormalizedPath=$path", ("$path", normalized));
        if (existingInTransaction > 0) {
            using (scanMetrics.Measure("DB_UPDATE"))
                await ExecuteAsync(connection, transaction,
                    "UPDATE MediaFiles SET LibraryId=$library,FileHash=$hash,FileSize=$size,FolderRelativePath=$relative,ExistsState='Present',LastSeenAt=$at,UpdatedAt=$at WHERE NormalizedPath=$path",
                    ("$library", libraryId), ("$hash", preparedFingerprint), ("$size", Math.Max(0, fileLength)), ("$relative", folderRelativePath), ("$at", Now()), ("$path", normalized));
            using (scanMetrics.Measure("SAVE_CHANGES")) await CommitTransactionAsync(transaction, transactionStopwatch, transactionTiming);
            diagnostics?.Complete("commit");
            return new(false, false);
        }

        string fingerprint = preparedFingerprint;
        string baseName = Path.GetFileNameWithoutExtension(path).Trim();
        string title = string.IsNullOrWhiteSpace(baseName) ? fileName : baseName;
        bool isFolderLibrary = libraryType == LibraryType.Folder;
        MovieNumberExtractionResult? extraction = libraryType == LibraryType.Standard
            ? movieNumberExtractor?.Extract(fileName)
            : null;
        string code = extraction?.NormalizedNumber ?? (movieNumberExtractor is null && libraryType == LibraryType.Standard ? title : string.Empty);
        bool numberAllowsSync = extraction is null || (extraction.Confidence >= (movieNumberExtractor?.MinimumAutoSyncConfidence ?? 1)
            && !string.IsNullOrWhiteSpace(extraction.NormalizedNumber));
        // Folder libraries are a directory view, not an identity-import library.
        // Every discovered path is an independent item, even when two files have
        // the same name, number, or bytes.  Exact-path reconciliation above is
        // still retained so rescanning the same file updates its existing row.
        IReadOnlyList<MediaIdentityCandidate> identityCandidates = [];
        if (!isFolderLibrary)
            using (scanMetrics.Measure("DUPLICATE_CHECK")) identityCandidates = await FindIdentityCandidatesAsync(connection, transaction, fingerprint);
        MediaIdentityCandidate[] missingCandidates;
        using (scanMetrics.Measure("EXISTENCE_CHECK")) missingCandidates = identityCandidates.Where(candidate => !File.Exists(candidate.Path)).ToArray();
        if (!isFolderLibrary && identityCandidates.Count == 0)
        {
            IReadOnlyList<MediaIdentityCandidate> managedMatches;
            using (scanMetrics.Measure("DUPLICATE_CHECK")) managedMatches = await FindManagedFileCandidatesAsync(connection, transaction, fileName);
            if (managedMatches.Count == 1)
            {
                identityCandidates = managedMatches;
                using (scanMetrics.Measure("EXISTENCE_CHECK")) missingCandidates = managedMatches.Where(candidate => !File.Exists(candidate.Path)).ToArray();
            }
        }
        if (!isFolderLibrary && identityCandidates.Count == 1 && missingCandidates.Length == 1) {
            MediaIdentityCandidate match = missingCandidates[0];
            string relinkSourceType = path.StartsWith("\\\\", StringComparison.Ordinal) ? "NAS" : "Local";
            string relinkAt = Now();
            string? edition = FilenameSuffixTagService.DetectFileEdition(path, FilenameSuffixTagService.ExtractDedicatedFolderHint(path), isStandardScraped: false, movieCode: code).EditionLabel;
            using (scanMetrics.Measure("DB_UPDATE"))
                await ExecuteAsync(connection, transaction, """
                    UPDATE MediaFiles
                       SET LibraryId=$library,FilePath=$path,NormalizedPath=$normalized,FileName=$name,Extension=$extension,
                           FileSize=$size,FileHash=$hash,PartIndex=$part,Edition=$edition,FolderRelativePath=$relative,SourceType=$source,ExistsState='Present',LastSeenAt=$at,UpdatedAt=$at
                     WHERE Id=$id
                    """, ("$library", libraryId), ("$path", path), ("$normalized", normalized), ("$name", fileName),
                    ("$extension", fileExtension.ToLowerInvariant()), ("$size", Math.Max(0, fileLength)), ("$hash", fingerprint), ("$part", extraction?.PartIndex), ("$edition", edition), ("$relative", folderRelativePath),
                    ("$source", relinkSourceType), ("$at", relinkAt), ("$id", match.Id));
            await FilenameSuffixTagService.ReconcileMovieEditionsAndPrimaryAsync(connection, transaction, match.MovieId, cancellationToken);
            await FilenameSuffixTagService.ApplyForMovieAsync(connection, transaction, match.MovieId, path,
                FilenameSuffixTagService.ExtractDedicatedFolderHint(path), cancellationToken);
            await LogAsync(connection, transaction, scanTaskId, "Info",
                $"[Media Identity] MovieId={match.MovieId}; previous={match.Path}; current={path}; fingerprint={fingerprint}; action=Relink");
            using (scanMetrics.Measure("SAVE_CHANGES")) await CommitTransactionAsync(transaction, transactionStopwatch, transactionTiming);
            diagnostics?.Complete("commit");
            return new(false, false);
        }
        if (!isFolderLibrary && missingCandidates.Length > 1) {
            await LogAsync(connection, transaction, scanTaskId, "Warning",
                $"[Media Identity] 文件指纹匹配到 {missingCandidates.Length} 个缺失记录，未自动合并：{path}");
        }
        long matchedMovieId = !isFolderLibrary && identityCandidates.Count == 1 && missingCandidates.Length == 0
            ? identityCandidates[0].MovieId
            : 0;
        if (!isFolderLibrary && matchedMovieId == 0 && !string.IsNullOrWhiteSpace(code))
        {
            long[] codeMatches;
            using (scanMetrics.Measure("DUPLICATE_CHECK")) codeMatches = FindMoviesByNormalizedCode(normalizedCodeIndex, code);
            if (codeMatches.Length == 1) matchedMovieId = codeMatches[0];
            else if (codeMatches.Length > 1)
                await LogAsync(connection, transaction, scanTaskId, "Warning", $"[Media Identity] 标准番号 {code} 存在多个影片，未自动选择：{path}");
        }
        string at = Now();
        if (matchedMovieId > 0)
        {
            if (extraction is not null)
            {
                string extractionWarnings = extraction.Warnings.Count == 0 ? "无" : string.Join(',', extraction.Warnings.Select(warning => warning == "NoCandidate" ? "未找到可识别番号" : warning));
                await LogAsync(connection, transaction, scanTaskId, numberAllowsSync ? "Info" : "Warning",
                    $"影片番号识别：原始文件名：{extraction.OriginalFileName}；匹配规则：{extraction.MatchedRule ?? "无"}；识别结果：{extraction.DetectedNumber ?? "无"}；标准番号：{extraction.NormalizedNumber ?? "无"}；置信度：{extraction.Confidence:0.00}；分集：{extraction.PartIndex?.ToString() ?? "无"}；提示：{extractionWarnings}");
            }
            string copySourceType = path.StartsWith("\\\\", StringComparison.Ordinal) ? "NAS" : "Local";
            long[] missingForMovie;
            using (scanMetrics.Measure("DB_LOOKUP")) missingForMovie = await FindMissingMediaFileIdsAsync(connection, transaction, matchedMovieId);
            string? edition = FilenameSuffixTagService.DetectFileEdition(path, FilenameSuffixTagService.ExtractDedicatedFolderHint(path), isStandardScraped: false, movieCode: code).EditionLabel;
            if (missingForMovie.Length == 1)
            {
                using (scanMetrics.Measure("DB_UPDATE"))
                    await ExecuteAsync(connection, transaction, """
                        UPDATE MediaFiles SET LibraryId=$library,FilePath=$path,NormalizedPath=$normalized,FileName=$name,Extension=$extension,
                            FileSize=$size,FileHash=$hash,PartIndex=$part,Edition=$edition,FolderRelativePath=$relative,SourceType=$source,ExistsState='Present',LastSeenAt=$at,UpdatedAt=$at WHERE Id=$id
                        """, ("$library", libraryId), ("$path", path), ("$normalized", normalized), ("$name", fileName),
                        ("$extension", fileExtension.ToLowerInvariant()), ("$size", Math.Max(0, fileLength)), ("$hash", fingerprint), ("$part", extraction?.PartIndex), ("$edition", edition), ("$relative", folderRelativePath),
                        ("$source", copySourceType), ("$at", at), ("$id", missingForMovie[0]));
                await FilenameSuffixTagService.ReconcileMovieEditionsAndPrimaryAsync(connection, transaction, matchedMovieId, cancellationToken);
                await FilenameSuffixTagService.ApplyForMovieAsync(connection, transaction, matchedMovieId, path,
                    FilenameSuffixTagService.ExtractDedicatedFolderHint(path), cancellationToken);
                await LogAsync(connection, transaction, scanTaskId, "Info", $"[Media Identity] MovieId={matchedMovieId}; current={path}; action=RestoreMissing");
                using (scanMetrics.Measure("SAVE_CHANGES")) await CommitTransactionAsync(transaction, transactionStopwatch, transactionTiming);
                diagnostics?.Complete("commit");
                return new(false, false);
            }
            using (scanMetrics.Measure("DB_INSERT"))
                await ExecuteAsync(connection, transaction, """
                    INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,FileHash,MediaType,SourceType,IsPrimary,PartIndex,Edition,FolderRelativePath,ExistsState,DurationSeconds,LastSeenAt,CreatedAt,UpdatedAt)
                    VALUES($movie,$library,$path,$normalized,$name,$extension,$size,$hash,'Video',$source,0,$part,$edition,$relative,'Present',0,$at,$at,$at)
                    """, ("$movie", matchedMovieId), ("$library", libraryId), ("$path", path), ("$normalized", normalized),
                    ("$name", fileName), ("$extension", fileExtension.ToLowerInvariant()), ("$size", Math.Max(0, fileLength)),
                    ("$hash", fingerprint), ("$source", copySourceType), ("$part", extraction?.PartIndex), ("$edition", edition), ("$relative", folderRelativePath), ("$at", at));
            await FilenameSuffixTagService.ReconcileMovieEditionsAndPrimaryAsync(connection, transaction, matchedMovieId, cancellationToken);
            await FilenameSuffixTagService.ApplyForMovieAsync(connection, transaction, matchedMovieId, path,
                FilenameSuffixTagService.ExtractDedicatedFolderHint(path), cancellationToken);
            await LogAsync(connection, transaction, scanTaskId, "Info", $"[Media Identity] MovieId={matchedMovieId}; current={path}; action={(identityCandidates.Count == 1 ? "Copy" : "CodeReuse")}");
            using (scanMetrics.Measure("SAVE_CHANGES")) await CommitTransactionAsync(transaction, transactionStopwatch, transactionTiming);
                diagnostics?.Complete("commit");
            return new(true, false);
        }
        long movieId;
        using (scanMetrics.Measure("DB_INSERT"))
            movieId = await InsertIdAsync(connection, transaction, """
                INSERT INTO Movies(Code,Title,SortTitle,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt,ImportedAt)
                VALUES($code,$title,$title,0,0,'pending','LMM.Scan',$at,$at,$at);
                SELECT last_insert_rowid();
                """, ("$code", code), ("$title", title), ("$at", at));
        string sourceType = path.StartsWith("\\\\", StringComparison.Ordinal) ? "NAS" : "Local";
        string? newEdition = FilenameSuffixTagService.DetectFileEdition(path, FilenameSuffixTagService.ExtractDedicatedFolderHint(path), isStandardScraped: false, movieCode: code).EditionLabel;
        using (scanMetrics.Measure("DB_INSERT"))
            await ExecuteAsync(connection, transaction, """
                INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,FileHash,MediaType,SourceType,IsPrimary,PartIndex,Edition,FolderRelativePath,ExistsState,DurationSeconds,LastSeenAt,CreatedAt,UpdatedAt)
                VALUES($movie,$library,$path,$normalized,$name,$extension,$size,$hash,'Video',$source,1,$part,$edition,$relative,'Present',0,$at,$at,$at)
                """, ("$movie", movieId), ("$library", libraryId), ("$path", path), ("$normalized", normalized),
                ("$name", fileName), ("$extension", fileExtension.ToLowerInvariant()), ("$size", Math.Max(0, fileLength)),
                ("$hash", fingerprint), ("$source", sourceType), ("$part", extraction?.PartIndex), ("$edition", newEdition), ("$relative", folderRelativePath), ("$at", at));

        if (extraction is not null) {
            string warnings = extraction.Warnings.Count == 0 ? "无" : string.Join(',', extraction.Warnings.Select(warning => warning == "NoCandidate" ? "未找到可识别番号" : warning));
            await LogAsync(connection, transaction, scanTaskId, numberAllowsSync ? "Info" : "Warning",
                $"影片番号识别：原始文件名：{extraction.OriginalFileName}；匹配规则：{extraction.MatchedRule ?? "无"}；识别结果：{extraction.DetectedNumber ?? "无"}；标准番号：{extraction.NormalizedNumber ?? "无"}；置信度：{extraction.Confidence:0.00}；分集：{extraction.PartIndex?.ToString() ?? "无"}；提示：{warnings}");
        }

        await FilenameSuffixTagService.ApplyForMovieAsync(connection, transaction, movieId, path,
            FilenameSuffixTagService.ExtractDedicatedFolderHint(path), cancellationToken);

        const bool restored = false;
        if (autoSync && numberAllowsSync) {
            long syncTaskId = await InsertIdAsync(connection, transaction, """
                INSERT INTO Tasks(TaskType,Status,Stage,Provider,Progress,TotalItems,CompletedItems,PayloadJson,CreatedAt,UpdatedAt,CurrentMovieId)
                VALUES('Sync','Pending','Pending','MetaTube',0,1,0,$payload,$at,$at,$movie); SELECT last_insert_rowid();
                """, ("$payload", JsonSerializer.Serialize(new { MovieId = movieId, Trigger = "ScanImport" })), ("$at", at), ("$movie", movieId));
            await LogAsync(connection, transaction, syncTaskId, "Info", "影片导入完成，等待元数据同步执行器处理。");
        }
        using (scanMetrics.Measure("SAVE_CHANGES")) await CommitTransactionAsync(transaction, transactionStopwatch, transactionTiming);
        diagnostics?.Complete("commit");
        AddMovieCode(normalizedCodeIndex, code, movieId);
        // A standard import with an automatic sync task must wait for sync to
        // reach a terminal state before scheduling a cover fallback. Local
        // imports (and imports where no sync task was created) keep their
        // existing post-import screenshot behavior.
        bool syncScheduled = autoSync && numberAllowsSync;
        if (syncScheduled) TaskQueueWakeup.Signal(TaskQueueWakeup.MetadataSync);
        if (autoScreenshotAfterLocalImport && !syncScheduled && imageTasks is not null)
        {
            try
            {
                await imageTasks.EnqueueAsync(movieId, "Screenshot", cancellationToken);
                await LogAsync(connection, null, scanTaskId, "Info", $"普通媒体导入完成，已创建截图任务：MovieId={movieId}。");
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // Optional post-import work must never make a successful import fail.
                await LogAsync(connection, null, scanTaskId, "Warning", $"普通媒体导入完成，但创建自动截图任务失败：{error.Message}");
            }
        }
        return new(true, restored);
    }

    private static async Task<IReadOnlyList<MediaIdentityCandidate>> FindIdentityCandidatesAsync(SqliteConnection connection,
        System.Data.Common.DbTransaction transaction, string fingerprint)
    {
        var result = new List<MediaIdentityCandidate>();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction as SqliteTransaction;
        command.CommandText = "SELECT Id,MovieId,FilePath FROM MediaFiles WHERE FileHash=$hash AND MediaType='Video'";
        command.Parameters.AddWithValue("$hash", fingerprint);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) result.Add(new(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2)));
        return result;
    }

    private static async Task<IReadOnlyList<MediaIdentityCandidate>> FindManagedFileCandidatesAsync(SqliteConnection connection,
        System.Data.Common.DbTransaction transaction, string fileName)
    {
        var result = new List<MediaIdentityCandidate>();
        await using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction as SqliteTransaction;
        command.CommandText = "SELECT Id,MovieId,FilePath FROM MediaFiles WHERE ManagedFileName=$name COLLATE NOCASE AND MediaType='Video'";
        command.Parameters.AddWithValue("$name", fileName);
        try
        {
            await using SqliteDataReader reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) result.Add(new(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2)));
        }
        catch (SqliteException error) when (error.SqliteErrorCode == 1)
        {
            // Databases before Migration 0020 have no rename history; fingerprint/number matching still applies.
        }
        return result;
    }

    private static async Task<long[]> FindMissingMediaFileIdsAsync(SqliteConnection connection,
        System.Data.Common.DbTransaction transaction, long movieId)
    {
        var ids = new List<long>();
        await using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction as SqliteTransaction;
        command.CommandText = "SELECT Id FROM MediaFiles WHERE MovieId=$movie AND MediaType='Video' AND ExistsState='Missing' ORDER BY Id";
        command.Parameters.AddWithValue("$movie", movieId);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) ids.Add(reader.GetInt64(0));
        return ids.ToArray();
    }

    private static Task<string> ComputeMediaFingerprintAsync(string path, long length, CancellationToken cancellationToken) =>
        MediaFileIdentity.ComputeStableFingerprintAsync(path, length, cancellationToken);

    private static async Task CommitTransactionAsync(System.Data.Common.DbTransaction transaction, Stopwatch stopwatch, Action<TimeSpan>? timing)
    {
        await transaction.CommitAsync();
        timing?.Invoke(stopwatch.Elapsed);
    }

    private static async Task<Dictionary<string, ExistingMediaFile[]>> LoadExistingMediaFilesForScanAsync(
        SqliteConnection connection, IEnumerable<string> candidatePaths, CancellationToken cancellationToken)
    {
        const int pathsPerQuery = 400;
        string[] paths = candidatePaths.Select(NormalizePath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var rowsByPath = new Dictionary<string, List<ExistingMediaFile>>(StringComparer.OrdinalIgnoreCase);
        for (int offset = 0; offset < paths.Length; offset += pathsPerQuery)
        {
            string[] batch = paths.Skip(offset).Take(pathsPerQuery).ToArray();
            await using SqliteCommand command = connection.CreateCommand();
            string[] parameterNames = Enumerable.Range(0, batch.Length).Select(index => "$path" + index).ToArray();
            command.CommandText = $"SELECT NormalizedPath,MovieId,LibraryId,FileHash,COALESCE(FileSize,0),ExistsState FROM MediaFiles WHERE NormalizedPath IN ({string.Join(',', parameterNames)}) ORDER BY NormalizedPath,Id";
            for (int index = 0; index < batch.Length; index++)
                command.Parameters.AddWithValue(parameterNames[index], batch[index]);
            await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                string normalizedPath = reader.GetString(0);
                if (!rowsByPath.TryGetValue(normalizedPath, out List<ExistingMediaFile>? rows))
                    rowsByPath[normalizedPath] = rows = [];
                rows.Add(new(reader.GetInt64(1), reader.IsDBNull(2) ? null : reader.GetInt64(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3), reader.GetInt64(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5)));
            }
        }
        return rowsByPath.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
    }

    private static async Task<Dictionary<string, List<long>>> LoadMovieCodeIndexAsync(SqliteConnection connection)
    {
        var index = new Dictionary<string, List<long>>(StringComparer.OrdinalIgnoreCase);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT Id,Code FROM Movies WHERE trim(COALESCE(Code,''))<>''";
        await using SqliteDataReader reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            AddMovieCode(index, reader.GetString(1), reader.GetInt64(0));
        return index;
    }

    private static void AddMovieCode(Dictionary<string, List<long>> index, string? code, long movieId)
    {
        string normalized = MetadataNamingPolicy.NormalizeMovieNumberOrEmpty(code ?? string.Empty);
        if (string.IsNullOrWhiteSpace(normalized)) return;
        if (!index.TryGetValue(normalized, out List<long>? matches))
            index[normalized] = matches = [];
        if (!matches.Contains(movieId)) matches.Add(movieId);
    }

    private static long[] FindMoviesByNormalizedCode(Dictionary<string, List<long>> index, string code)
    {
        string normalized = MetadataNamingPolicy.NormalizeMovieNumberOrEmpty(code);
        return index.TryGetValue(normalized, out List<long>? matches) ? matches.ToArray() : [];
    }

    private static async Task<int> RefreshMissingStatesAsync(SqliteConnection connection, long libraryId,
        IEnumerable<string> discoveredPaths, PerformanceStageAggregation scanMetrics)
    {
        var discoveredNormalized = new HashSet<string>(
            discoveredPaths.Select(NormalizePath),
            StringComparer.OrdinalIgnoreCase);
        var files = new List<(long Id, string Path, string? ExistsState)>();
        await using (var command = connection.CreateCommand()) {
            command.CommandText = "SELECT Id,FilePath,ExistsState FROM MediaFiles WHERE LibraryId=$library AND MediaType='Video'";
            command.Parameters.AddWithValue("$library", libraryId);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) files.Add((reader.GetInt64(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2)));
        }
        int missing = 0;
        var updates = new List<(long Id, string DesiredState)>();
        var directoryExistsCache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach ((long id, string path, string? currentState) in files) {
            bool exists;
            if (discoveredNormalized.Contains(NormalizePath(path)))
                exists = true;
            else
                using (scanMetrics.Measure("EXISTENCE_CHECK")) {
                    string? parentDir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrWhiteSpace(parentDir)) {
                        if (!directoryExistsCache.TryGetValue(parentDir, out bool dirExists))
                            directoryExistsCache[parentDir] = dirExists = Directory.Exists(parentDir);
                        exists = dirExists && File.Exists(path);
                    } else {
                        exists = File.Exists(path);
                    }
                }
            if (!exists) missing++;
            string desiredState = exists ? "Present" : "Missing";
            if (!string.Equals(currentState, desiredState, StringComparison.OrdinalIgnoreCase))
                updates.Add((id, desiredState));
        }
        if (updates.Count > 0) {
            string at = Now();
            using (scanMetrics.Measure("DB_UPDATE")) {
                await using var tx = await connection.BeginTransactionAsync();
                foreach ((long id, string desiredState) in updates)
                    await ExecuteAsync(connection, tx,
                        "UPDATE MediaFiles SET ExistsState=$state,UpdatedAt=$at WHERE Id=$id",
                        ("$state", desiredState), ("$at", at), ("$id", id));
                await tx.CommitAsync();
            }
        }
        return missing;
    }

    private static async Task<IReadOnlyList<ScanFolder>> ReadScanFoldersAsync(SqliteConnection connection, long libraryId)
    {
        var result = new List<ScanFolder>();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id,FolderPath,IncludeSubfolders,ExcludePatternsJson
              FROM LibraryFolders WHERE LibraryId=$library AND IsEnabled=1 ORDER BY Id
            """;
        command.Parameters.AddWithValue("$library", libraryId);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) {
            string json = reader.IsDBNull(3) ? "[]" : reader.GetString(3);
            IReadOnlyList<string> patterns;
            try { patterns = JsonSerializer.Deserialize<string[]>(json) ?? []; }
            catch (JsonException) { patterns = []; }
            result.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2) == 1, patterns));
        }
        return result;
    }

    private static async Task<long> ReadMinimumFileSizeBytesAsync(SqliteConnection connection)
    {
        string? raw = await ScalarTextAsync(connection, null, "SELECT ValueJson FROM AppSettings WHERE Key='scan.minFileSizeMb'");
        double mb = 0;
        if (!string.IsNullOrWhiteSpace(raw)) {
            try { mb = JsonSerializer.Deserialize<double>(raw); }
            catch (JsonException) { mb = 0; }
        }
        if (double.IsNaN(mb) || double.IsInfinity(mb) || mb < 0) mb = 0;
        mb = Math.Min(mb, 1024 * 1024);
        return (long)Math.Round(mb * 1024d * 1024d, MidpointRounding.AwayFromZero);
    }

    private static string? ProbeDirectory(string path)
    {
        if (!Directory.Exists(path)) return $"来源文件夹不存在：{path}";
        try {
            using IEnumerator<string> entries = Directory.EnumerateFileSystemEntries(path, "*", new EnumerationOptions {
                RecurseSubdirectories = false,
                IgnoreInaccessible = false,
                ReturnSpecialDirectories = false,
                AttributesToSkip = FileAttributes.System,
            }).GetEnumerator();
            _ = entries.MoveNext();
            return null;
        } catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException) {
            return $"来源文件夹不可访问：{path}；{error.Message}";
        }
    }

    private static async Task SetLibraryAvailabilityAsync(SqliteConnection connection, long libraryId,
        LibraryAvailabilityStatus status, string? error)
    {
        await ExecuteAsync(connection, null, """
            UPDATE Libraries
               SET AvailabilityStatus=$status,LastAvailabilityCheckAt=$at,LastAvailabilityError=$error,UpdatedAt=$at
             WHERE Id=$id
            """, ("$status", status.ToString()), ("$at", Now()), ("$error", error), ("$id", libraryId));
    }

    private static async Task CompleteOfflineScanAsync(SqliteConnection connection, long taskId, IReadOnlyList<string> folderErrors)
    {
        string at = Now();
        string result = JsonSerializer.Serialize(new {
            SkippedOffline = true,
            Imported = 0,
            Skipped = 0,
            Failed = 0,
            RatingRestored = 0,
            Missing = 0,
            FolderErrors = folderErrors.Count,
        });
        await ExecuteAsync(connection, null, """
            UPDATE Tasks
               SET Status='Completed',Stage='Completed',Progress=100,TotalItems=0,CompletedItems=0,
                   ResultJson=$result,ErrorMessage=NULL,CompletedAt=$at,UpdatedAt=$at
             WHERE Id=$id
            """, ("$result", result), ("$at", at), ("$id", taskId));
        await LogAsync(connection, null, taskId, "Warning", "远程媒体库当前不可访问，已跳过扫描，现有影片不会删除。");
    }

    private static bool IsExcluded(string root, string path, IReadOnlyList<string> patterns)
    {
        string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
        string[] segments = relative.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (string raw in patterns) {
            string pattern = raw.Trim().Replace('\\', '/');
            if (pattern.Length == 0) continue;
            if (FileSystemName.MatchesSimpleExpression(pattern, relative, ignoreCase: true)) return true;
            if (!pattern.Contains('/') && segments.Any(segment => FileSystemName.MatchesSimpleExpression(pattern, segment, ignoreCase: true))) return true;
        }
        return false;
    }

    private LibraryCommand Validate(LibraryCommand input)
    {
        string name = input.Name?.Trim() ?? string.Empty;
        if (name.Length is < 1 or > 100) throw new ArgumentException("媒体库名称长度必须为 1 到 100 个字符。");
        if (input.Folders is null || input.Folders.Count is 0) throw new ArgumentException("媒体库至少需要一个来源文件夹。");
        if (input.Folders.Count > 64) throw new ArgumentException("单个媒体库最多支持 64 个来源文件夹。");
        var normalized = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folders = new List<LibraryFolderCommand>();
        foreach (LibraryFolderCommand folder in input.Folders) {
            string path = folder.Path?.Trim() ?? string.Empty;
            if (path.Length == 0) continue;
            if (!Path.IsPathFullyQualified(path)) throw new ArgumentException($"来源文件夹必须是绝对路径：{path}");
            string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string[] roots = (allowedLibraryRoot ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (roots.Length > 0 && !roots.Any(root => IsWithinRoot(full, root)))
                throw new ArgumentException($"服务器媒体库目录必须位于已授权的媒体根目录下：{full}");
            if (!normalized.Add(NormalizePath(full))) throw new ArgumentException($"来源文件夹重复：{full}");
            string scanMode = folder.ScanMode?.Trim().ToLowerInvariant() ?? "normal";
            if (scanMode is not ("normal" or "watch" or "manual")) throw new ArgumentException("扫描模式只支持 normal、watch 或 manual。");
            string[] exclusions = (folder.ExcludePatterns ?? []).Select(value => value.Trim()).Where(value => value.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(100).ToArray();
            folders.Add(new(full, folder.IncludeSubfolders, folder.Enabled, scanMode, exclusions));
        }
        if (folders.Count == 0) throw new ArgumentException("媒体库至少需要一个来源文件夹。");
        string libraryType = MediaLibraryType.Parse(input.LibraryType).ToString();
        string sourceType = MediaLibrarySourceType.Parse(input.SourceType).ToString();
        return new(name, input.Description?.Trim(), input.Enabled, folders, libraryType, sourceType);
    }

    private static bool IsWithinRoot(string candidate, string root)
    {
        string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string relative = Path.GetRelativePath(fullRoot, candidate);
        if (relative == ".") return true;
        if (Path.IsPathRooted(relative) || relative == "..") return false;
        return !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && !relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static async Task<long> InsertLibraryAsync(SqliteConnection connection, System.Data.Common.DbTransaction transaction, LibraryCommand input)
    {
        string at = Now();
        bool hasFolderColumn = await HasColumnAsync(connection, "Libraries", "IsFolder");
        if (!hasFolderColumn)
            return await InsertIdAsync(connection, transaction, """
                INSERT INTO Libraries(Name,Description,IsEnabled,SortOrder,CreatedAt,UpdatedAt,LibraryType,SourceType,AvailabilityStatus)
                VALUES($name,$description,$enabled,COALESCE((SELECT MAX(SortOrder)+1 FROM Libraries),0),$at,$at,$type,$source,'Online');
                SELECT last_insert_rowid();
                """, ("$name", input.Name), ("$description", input.Description), ("$enabled", input.Enabled ? 1 : 0), ("$at", at),
                ("$type", MediaLibraryType.StorageValue(MediaLibraryType.Parse(input.LibraryType))), ("$source", input.SourceType));
        return await InsertIdAsync(connection, transaction, """
            INSERT INTO Libraries(Name,Description,IsEnabled,SortOrder,CreatedAt,UpdatedAt,LibraryType,IsFolder,SourceType,AvailabilityStatus)
            VALUES($name,$description,$enabled,COALESCE((SELECT MAX(SortOrder)+1 FROM Libraries),0),$at,$at,$type,$folder,$source,'Online');
            SELECT last_insert_rowid();
            """, ("$name", input.Name), ("$description", input.Description), ("$enabled", input.Enabled ? 1 : 0), ("$at", at),
            ("$type", MediaLibraryType.StorageValue(MediaLibraryType.Parse(input.LibraryType))),
            ("$folder", string.Equals(input.LibraryType, nameof(LibraryType.Folder), StringComparison.OrdinalIgnoreCase) ? 1 : 0), ("$source", input.SourceType));
    }

    private static async Task ReplaceFoldersAsync(SqliteConnection connection, System.Data.Common.DbTransaction transaction,
        long libraryId, IReadOnlyList<LibraryFolderCommand> folders)
    {
        var existing = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        await using (var read = connection.CreateCommand()) {
            read.Transaction = (SqliteTransaction)transaction;
            read.CommandText = "SELECT Id,NormalizedPath FROM LibraryFolders WHERE LibraryId=$library";
            read.Parameters.AddWithValue("$library", libraryId);
            await using var reader = await read.ExecuteReaderAsync();
            while (await reader.ReadAsync()) existing[reader.GetString(1)] = reader.GetInt64(0);
        }
        foreach (LibraryFolderCommand folder in folders) {
            string at = Now();
            string normalized = NormalizePath(folder.Path);
            try {
                if (existing.Remove(normalized, out long folderId))
                    await ExecuteAsync(connection, transaction, """
                        UPDATE LibraryFolders SET FolderPath=$path,IncludeSubfolders=$subfolders,IsEnabled=$enabled,
                            ScanMode=$mode,ExcludePatternsJson=$exclude,UpdatedAt=$at WHERE Id=$id
                        """, ("$path", folder.Path), ("$subfolders", folder.IncludeSubfolders ? 1 : 0),
                        ("$enabled", folder.Enabled ? 1 : 0), ("$mode", folder.ScanMode),
                        ("$exclude", JsonSerializer.Serialize(folder.ExcludePatterns ?? [])), ("$at", at), ("$id", folderId));
                else
                    await ExecuteAsync(connection, transaction, """
                        INSERT INTO LibraryFolders(LibraryId,FolderPath,NormalizedPath,IncludeSubfolders,IsEnabled,ScanMode,ExcludePatternsJson,CreatedAt,UpdatedAt)
                        VALUES($library,$path,$normalized,$subfolders,$enabled,$mode,$exclude,$at,$at)
                        """, ("$library", libraryId), ("$path", folder.Path), ("$normalized", normalized),
                        ("$subfolders", folder.IncludeSubfolders ? 1 : 0), ("$enabled", folder.Enabled ? 1 : 0),
                        ("$mode", folder.ScanMode), ("$exclude", JsonSerializer.Serialize(folder.ExcludePatterns ?? [])), ("$at", at));
            } catch (SqliteException error) when (error.SqliteErrorCode == 19) {
                throw new InvalidOperationException($"来源文件夹已被其他媒体库使用：{folder.Path}");
            }
        }
        foreach (long removedId in existing.Values)
            await ExecuteAsync(connection, transaction, "DELETE FROM LibraryFolders WHERE Id=$id", ("$id", removedId));
    }

    private static async Task<object?> ReadLibrarySnapshotAsync(SqliteConnection connection, long libraryId)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Name,Description,IsEnabled,LibraryType,SourceType,AvailabilityStatus FROM Libraries WHERE Id=$id";
        command.Parameters.AddWithValue("$id", libraryId);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;
        return new { Name = reader.GetString(0), Description = reader.IsDBNull(1) ? null : reader.GetString(1), Enabled = reader.GetInt64(2) == 1,
            LibraryType = reader.GetString(3), SourceType = reader.GetString(4), AvailabilityStatus = reader.GetString(5) };
    }

    private async Task<string> BackupDatabaseAsync(string operation)
    {
        string directory = Path.GetDirectoryName(databasePath) ?? throw new InvalidOperationException("无法确定数据库目录。");
        string backupDirectory = Path.Combine(directory, "backups", "operations", DateTimeOffset.Now.ToString("yyyyMMdd_HHmmss_fff"));
        Directory.CreateDirectory(backupDirectory);
        string backupPath = Path.Combine(backupDirectory, $"{operation}-LocalMediaManager.db");
        await using var source = await OpenAsync();
        await using var destination = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = backupPath, Mode = SqliteOpenMode.ReadWriteCreate }.ToString());
        await destination.OpenAsync();
        source.BackupDatabase(destination);
        return backupPath;
    }

    private async Task<SqliteConnection> OpenAsync()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = databasePath, Mode = SqliteOpenMode.ReadWrite, Cache = SqliteCacheMode.Private
        }.ToString());
        await connection.OpenAsync();
        SqliteLockDiagnostics.AttachConnection(connection, "Library", "write");
        await SqlitePriority.ConfigureForegroundConnectionAsync(connection, SqliteOpenMode.ReadWrite, busyTimeoutOverrideMs: 750);
        return connection;
    }

    private static async Task<bool> HasColumnAsync(SqliteConnection connection, string table, string column)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM pragma_table_info($table) WHERE name=$column";
        command.Parameters.AddWithValue("$table", table);
        command.Parameters.AddWithValue("$column", column);
        return Convert.ToInt64(await command.ExecuteScalarAsync() ?? 0L) > 0;
    }

    private string Grant(string operation, long entityId)
    {
        string token = Convert.ToHexString(Guid.NewGuid().ToByteArray());
        grants[token] = new(operation, entityId, DateTimeOffset.UtcNow.AddMinutes(5));
        return token;
    }

    private void Consume(string token, string operation, long entityId)
    {
        if (!grants.TryRemove(token, out PreviewGrant? grant) || grant.Operation != operation || grant.EntityId != entityId || grant.ExpiresAt < DateTimeOffset.UtcNow)
            throw new UnauthorizedAccessException("确认令牌无效或已过期，请重新预览影响范围。");
    }

    private static string NormalizePath(string path) => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant();
    private static async Task LogAsync(SqliteConnection connection, System.Data.Common.DbTransaction? transaction, long taskId, string level, string message) =>
        await ExecuteAsync(connection, transaction, "INSERT INTO TaskLogs(TaskId,Level,Message,CreatedAt) VALUES($task,$level,$message,$at)",
            ("$task", taskId), ("$level", level), ("$message", message), ("$at", Now()));
    private static async Task<long> AuditAsync(SqliteConnection connection, System.Data.Common.DbTransaction transaction, string operation, string entity, long? id, object? before, object? after) =>
        await InsertIdAsync(connection, transaction, """
            INSERT INTO OperationAudit(OperationType,EntityType,EntityId,BeforeJson,AfterJson,CreatedAt)
            VALUES($operation,$entity,$id,$before,$after,$at); SELECT last_insert_rowid();
            """, ("$operation", operation), ("$entity", entity), ("$id", id),
            ("$before", before is null ? null : JsonSerializer.Serialize(before)), ("$after", after is null ? null : JsonSerializer.Serialize(after)), ("$at", Now()));
    private static Task ExecuteAsync(SqliteConnection connection, System.Data.Common.DbTransaction? transaction, string sql, params (string Name, object? Value)[] values)
        => ExecuteAsync(connection, transaction, sql, CancellationToken.None, values);

    private static async Task ExecuteAsync(SqliteConnection connection, System.Data.Common.DbTransaction? transaction, string sql,
        CancellationToken cancellationToken, params (string Name, object? Value)[] values)
    {
        // Scan progress, logs and final status use this autocommit path. Let an
        // active interactive read run before starting a background write.
        if (transaction is null && !SqlitePriority.IsForegroundRequestContext
            && !sql.StartsWith("PRAGMA", StringComparison.OrdinalIgnoreCase))
            await SqlitePriority.WaitForBackgroundTurnAsync(cancellationToken);
        using var commandDiagnostics = transaction is null ? SqliteLockDiagnostics.Begin("Library", "AutocommitCommand") : null;
        SqliteLockDiagnostics.AttachConnection(connection, "Library", "write");
        SqliteLockDiagnostics.ObserveSql(transaction, sql, "library");
        await using var command = connection.CreateCommand();
        command.Transaction = transaction as SqliteTransaction;
        command.CommandText = sql;
        foreach ((string name, object? value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        try { await command.ExecuteNonQueryAsync(cancellationToken); commandDiagnostics?.Complete("success"); }
        catch (Exception error) { SqliteLockDiagnostics.ObserveException(error, "library command"); throw; }
    }
    private static async Task<long> InsertIdAsync(SqliteConnection connection, System.Data.Common.DbTransaction? transaction, string sql, params (string Name, object? Value)[] values)
    {
        SqliteLockDiagnostics.ObserveSql(transaction, sql, "library");
        await using var command = connection.CreateCommand();
        command.Transaction = transaction as SqliteTransaction;
        command.CommandText = sql;
        foreach ((string name, object? value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        try { return Convert.ToInt64(await command.ExecuteScalarAsync()); }
        catch (Exception error) { SqliteLockDiagnostics.ObserveException(error, "library scalar"); throw; }
    }
    private static async Task<long> ScalarLongAsync(SqliteConnection connection, System.Data.Common.DbTransaction? transaction, string sql, params (string Name, object? Value)[] values)
    {
        SqliteLockDiagnostics.ObserveSql(transaction, sql, "library");
        await using var command = connection.CreateCommand();
        command.Transaction = transaction as SqliteTransaction;
        command.CommandText = sql;
        foreach ((string name, object? value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        try { return Convert.ToInt64(await command.ExecuteScalarAsync() ?? 0L); }
        catch (Exception error) { SqliteLockDiagnostics.ObserveException(error, "library scalar"); throw; }
    }
    private static async Task<string?> ScalarTextAsync(SqliteConnection connection, System.Data.Common.DbTransaction? transaction, string sql, params (string Name, object? Value)[] values)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction as SqliteTransaction;
        command.CommandText = sql;
        foreach ((string name, object? value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return (await command.ExecuteScalarAsync())?.ToString();
    }

    private sealed record PreviewGrant(string Operation, long EntityId, DateTimeOffset ExpiresAt);
    private sealed record ScanFolder(long Id, string Path, bool IncludeSubfolders, IReadOnlyList<string> ExcludePatterns);
    private sealed record ScanTaskPayload(long LibraryId, bool FullScan, bool AutoSync);
    private sealed record ImportOutcome(bool Imported, bool RatingRestored);
    private sealed record MediaIdentityCandidate(long Id, long MovieId, string Path);
    private sealed class ScanControl
    {
        public CancellationTokenSource Cancellation { get; } = new();
        public volatile bool Paused;
        public long NextStateCheckAt;
    }
}
