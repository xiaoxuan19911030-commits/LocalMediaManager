using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record ImageRepairCommand(IReadOnlyList<long>? MovieIds = null, bool All = false);
public sealed record ImageRepairTask(long TaskId, long MovieId, string Status, string? Message);
public sealed record ImageRepairControl(IReadOnlyList<long> TaskIds, string Action);

public sealed partial class MetadataSyncExecutor
{
    public async Task<BatchTaskMutationResult> ControlQueuedImageRepairsAsync(ImageRepairControl command, CancellationToken token = default)
    {
        if (command.TaskIds.Count is 0 or > 10000) throw new ArgumentException("请选择图片修复任务。");
        (string status, string[] from, string message) = command.Action switch {
            "pause" => ("Paused", new[] { "Pending", "Retrying" }, "未开始的图片修复已暂停。"),
            "resume" => ("Pending", new[] { "Paused" }, "图片修复已重新排队。"),
            "cancel" => ("Cancelled", new[] { "Pending", "Retrying", "Paused" }, "未开始的图片修复已取消。"),
            _ => throw new ArgumentException("不支持的图片修复任务操作。"),
        };
        await using var db = await OpenAsync();
        await using var update = db.CreateCommand();
        update.CommandText = """
            UPDATE Tasks SET Status=$state,Stage=$state,CancellationRequested=$cancel,ResultSummary=$message,
              CompletedAt=CASE WHEN $cancel=1 THEN $at ELSE NULL END,UpdatedAt=$at
            WHERE Id IN (SELECT value FROM json_each($ids)) AND Status IN (SELECT value FROM json_each($from))
              AND TaskType='Sync' AND json_extract(PayloadJson,'$.Trigger')='ImageRepair'
            """;
        update.Parameters.AddWithValue("$state", status); update.Parameters.AddWithValue("$cancel", status == "Cancelled" ? 1 : 0);
        update.Parameters.AddWithValue("$message", message); update.Parameters.AddWithValue("$at", Now());
        update.Parameters.AddWithValue("$ids", JsonSerializer.Serialize(command.TaskIds)); update.Parameters.AddWithValue("$from", JsonSerializer.Serialize(from));
        int affected = await update.ExecuteNonQueryAsync(token);
        if (status == "Pending" && affected > 0) TaskQueueWakeup.Signal(TaskQueueWakeup.MetadataSync);
        if (status is "Paused" or "Cancelled" && affected > 0)
            _ = amaneConfigSync?.RestorePendingSnapshotIfAnyAsync(CancellationToken.None);
        return new(affected, message);
    }

    public async Task<IReadOnlyList<ImageRepairTask>> EnqueueImageRepairAsync(ImageRepairCommand input, CancellationToken token = default)
    {
        if (!input.All && (input.MovieIds is null || input.MovieIds.Count is 0 or > 10000)) throw new ArgumentException("请选择需要修复的影片。");
        var ids = input.All ? await SmartOrganizationReader.ReadImageIssueIdsAsync(databasePath, token) : input.MovieIds!.Where(id => id > 0).Distinct().ToArray();
        if (ids.Length > 10000) throw new ArgumentException("单批最多修复10000部影片。");
        await using var db = await OpenAsync();
        await using var tx = db.BeginTransaction(deferred: false);
        bool hasAvailabilityColumn = await SqlitePriority.ColumnExistsAsync(db, "Libraries", "AvailabilityStatus", token, tx);
        string queuedAt = Now();
        await using var insert = db.CreateCommand(); insert.Transaction = tx;
        insert.CommandText = $"""
            INSERT INTO Tasks(TaskType,Status,Stage,Progress,TotalItems,CompletedItems,PayloadJson,CreatedAt,UpdatedAt,CurrentMovieId)
            SELECT 'Sync','Pending','Pending',0,1,0,json_object('MovieId',m.Id,'Trigger','ImageRepair','DeepRetry',json('true'),'Overwrite',json('false'),'TargetFields',json('["Poster","Fanart"]')),$at,$at,m.Id
            FROM Movies m WHERE m.Id IN (SELECT value FROM json_each($ids))
            AND NULLIF(TRIM(COALESCE(m.Code,'')),'') IS NOT NULL
            AND EXISTS(
                SELECT 1 FROM MediaFiles f LEFT JOIN Libraries l ON l.Id=f.LibraryId
                 WHERE f.MovieId=m.Id AND f.IsPrimary=1 AND f.MediaType='Video'
                   AND COALESCE(f.ExistsState,'')<>'Missing'
                   AND (l.Id IS NULL OR (l.IsEnabled=1{(hasAvailabilityColumn ? " AND COALESCE(l.AvailabilityStatus,'Online')='Online'" : string.Empty)}))
            )
            AND NOT EXISTS(SELECT 1 FROM Tasks t WHERE t.TaskType='Sync' AND t.CurrentMovieId=m.Id AND t.Status NOT IN ('Completed','CompletedWithErrors','CompletedWithWarnings','NoResult','Blocked','Failed','Cancelled'))
            """;
        insert.Parameters.AddWithValue("$ids", JsonSerializer.Serialize(ids)); insert.Parameters.AddWithValue("$at", queuedAt);
        int inserted = await insert.ExecuteNonQueryAsync(token);
        await tx.CommitAsync(token);
        if (inserted > 0) TaskQueueWakeup.Signal(TaskQueueWakeup.MetadataSync);
        // Include an already queued image repair, but never claim an unrelated Sync
        // task as an image repair. Conflicts are explicit per-movie results.
        var results = new List<ImageRepairTask>();
        await using var read = db.CreateCommand();
        read.CommandText = """
            SELECT m.Id,t.Id FROM Movies m LEFT JOIN Tasks t ON t.Id=(
              SELECT MAX(Id) FROM Tasks WHERE TaskType='Sync' AND CurrentMovieId=m.Id
                AND json_extract(PayloadJson,'$.Trigger')='ImageRepair'
                AND (CreatedAt=$at OR Status NOT IN ('Completed','CompletedWithErrors','CompletedWithWarnings','NoResult','Blocked','Failed','Cancelled')))
            WHERE m.Id IN (SELECT value FROM json_each($ids))
            """;
        read.Parameters.AddWithValue("$ids", JsonSerializer.Serialize(ids));
        read.Parameters.AddWithValue("$at", queuedAt);
        var found = new Dictionary<long, long>();
        await using (var rows = await read.ExecuteReaderAsync(token)) while (await rows.ReadAsync(token)) if (!rows.IsDBNull(1)) found[rows.GetInt64(0)] = rows.GetInt64(1);
        var withoutNumber = new HashSet<long>();
        await using (var query = db.CreateCommand()) {
            query.CommandText = "SELECT Id FROM Movies WHERE Id IN (SELECT value FROM json_each($ids)) AND NULLIF(TRIM(COALESCE(Code,'')),'') IS NULL";
            query.Parameters.AddWithValue("$ids", JsonSerializer.Serialize(ids));
            await using var rows = await query.ExecuteReaderAsync(token);
            while (await rows.ReadAsync(token)) withoutNumber.Add(rows.GetInt64(0));
        }
        var states = (await ReadImageRepairStatesAsync(found.Values.ToArray(), token)).ToDictionary(state => state.MovieId);
        foreach (long id in ids) results.Add(states.GetValueOrDefault(id)
            ?? (withoutNumber.Contains(id)
                ? new(0, id, "Skipped", "影片没有番号，已跳过图片修复。")
                : new(0, id, "Failed", "影片不存在或已有同步任务，请在任务中心核实后重试。")));
        return results;
    }

    public async Task<IReadOnlyList<ImageRepairTask>> ReadImageRepairStatesAsync(IReadOnlyList<long> ids, CancellationToken token = default)
    {
        if (ids.Count > 10000) throw new ArgumentException("任务数量超限。");
        await using var db = await OpenReadOnlyAsync(token);
        await using var read = db.CreateCommand();
        read.CommandText = "SELECT Id,COALESCE(CurrentMovieId,json_extract(PayloadJson,'$.MovieId')),Status,COALESCE(ErrorMessage,ResultSummary) FROM Tasks WHERE Id IN (SELECT value FROM json_each($ids)) AND TaskType='Sync' AND json_extract(PayloadJson,'$.Trigger')='ImageRepair'";
        read.Parameters.AddWithValue("$ids", JsonSerializer.Serialize(ids));
        var states = new List<ImageRepairTask>();
        await using var rows = await read.ExecuteReaderAsync(token);
        while (await rows.ReadAsync(token)) states.Add(new(rows.GetInt64(0), rows.GetInt64(1), rows.GetString(2), rows.IsDBNull(3) ? null : rows.GetString(3)));
        return states;
    }

    private async Task<bool> IsImageRepairAsync(long id)
    {
        await using var db = await OpenAsync();
        return await ScalarLongAsync(db, "SELECT COUNT(*) FROM Tasks WHERE Id=$id AND json_valid(PayloadJson) AND json_extract(PayloadJson,'$.Trigger')='ImageRepair'", ("$id", id)) > 0;
    }

    private async Task RunImageRepairAsync(long taskId, MetadataProviderContext settings, CancellationToken token)
    {
        try {
            SyncMovie movie = await ReadMovieAsync(taskId, token);
            using var permit = await MediaMutationGuard.EnterAsync(databasePath, movie.Id, [movie.PrimaryFile], token);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(240));
            var operation = deadline.Token;
            var storage = await pathResolver.GetSettingsAsync(operation);
            var assets = new ImageWorkflowService(databasePath, storage.RootPath, pathResolver);
            await StageAsync(taskId, "Preparing", 10, "检查并恢复已有图片", operation);
            var notes = (await assets.RecoverRepairImagesAsync(movie, operation)).ToList();
            string[] missing = await assets.MissingRepairImagesAsync(movie.Id, operation);
            var errors = new List<string>();
            if (missing.Length > 0) {
                await using var db = await OpenAsync();
                var protectedTypes = new HashSet<string>(StringComparer.Ordinal);
                await using (var read = db.CreateCommand()) {
                    read.CommandText = "SELECT DISTINCT ImageType FROM Images WHERE MovieId=$id AND (IsLocked=1 OR Ownership='User')";
                    read.Parameters.AddWithValue("$id", movie.Id);
                    await using var rows = await read.ExecuteReaderAsync(operation);
                    while (await rows.ReadAsync(operation)) protectedTypes.Add(
                        MediaStoragePathResolver.NormalizeResourceType(rows.GetString(0)));
                }
                var requested = missing.Where(type => !protectedTypes.Contains(type)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                bool hasFolderCol = await HasLibraryFolderColumnAsync(db, operation);
                bool localOnly = await ScalarLongAsync(db,
                    $"SELECT COUNT(*) FROM Movies m WHERE m.Id=$id AND {MetadataHealthDefinition.LocalOrFolderOnlyMovie("m", hasFolderCol)}",
                    ("$id", movie.Id)) > 0;
                if (requested.Count > 0 && !localOnly) {
                    MovieNumberExtractionResult? extraction = movieNumberExtractor?.Extract(movie.Code);
                    string? code = extraction?.NormalizedNumber ?? NormalizeSyncCode(movie.Code);
                    if (!string.IsNullOrWhiteSpace(extraction?.NormalizedNumber)
                        && extraction.Confidence < movieNumberExtractor!.MinimumAutoSyncConfidence)
                        errors.Add($"番号识别置信度 {extraction.Confidence:0.00} 低于自动同步阈值 {movieNumberExtractor.MinimumAutoSyncConfidence:0.00}，未请求图片来源。");
                    else if (string.IsNullOrWhiteSpace(code)) errors.Add("没有可用于图片同步的番号。");
                    else {
                        MetadataProviderContext configuredSettings = settings with {
                            CurrentMoviePath = movie.PrimaryFile,
                            ForceRefresh = false,
                            DeepRetry = false,
                            RequestedFields = requested,
                            ProviderLog = (source, message, logToken) => logs.WriteAsync(taskId, "Info", $"【{source}】{message}", logToken),
                            ProviderFailure = diagnostics.ReportRuntimeFailureAsync,
                            ProviderSuccess = diagnostics.ReportRuntimeSuccessAsync,
                        };
                        settings = await diagnostics.FilterMovieProvidersAsync(configuredSettings, operation);
                        var uncheckedSources = new List<string>();
                        bool selectedSource(string name) => string.IsNullOrWhiteSpace(configuredSettings.PreferredSource)
                            || configuredSettings.PreferredSource.Equals(name, StringComparison.OrdinalIgnoreCase);
                        if (selectedSource("Amane") && configuredSettings.Amane.Enabled && !settings.Amane.Enabled) uncheckedSources.Add("Amane");
                        if (selectedSource("MetaTube") && configuredSettings.MetaTube.Enabled && !settings.MetaTube.Enabled) uncheckedSources.Add("MetaTube");
                        if (selectedSource("JavBus") && configuredSettings.JavBus.Enabled && !settings.JavBus.Enabled) uncheckedSources.Add("JavBus");
                        bool useAmaneDeepScope = amaneConfigSync is not null
                            && settings.Amane.Enabled
                            && (string.IsNullOrWhiteSpace(settings.PreferredSource) || settings.PreferredSource.Equals("Amane", StringComparison.OrdinalIgnoreCase));

                        async Task RunRepairStageAsync(MetadataProviderContext stageSettings, bool isDeepStage)
                        {
                            await StageAsync(taskId, "FetchingMetadata", isDeepStage ? 45 : 30,
                                isDeepStage ? "全站深度查找缺失图片" : "常规来源查漏补缺缺失图片", operation);
                            IReadOnlyList<MetadataSearchResult> matches = provider is CompositeMetadataProvider
                                ? await provider.SearchAsync(code, stageSettings, operation)
                                : await RunProviderCallAsync(() => provider.SearchAsync(code, stageSettings, operation), operation);
                            foreach (var match in matches.Take(5)) {
                                await EnsureRunnableAsync(taskId, operation);
                                ProviderMetadata? metadata = provider is CompositeMetadataProvider
                                    ? await provider.GetMetadataAsync(match, stageSettings, operation)
                                    : await RunProviderCallAsync(() => provider.GetMetadataAsync(match, stageSettings, operation), operation);
                                if (metadata is null || !(movieNumberExtractor?.AreEquivalent(code, metadata.Code, metadata.ExternalId)
                                    ?? Comparable(metadata.Code).Equals(Comparable(code), StringComparison.OrdinalIgnoreCase))) continue;
                                var candidates = (await provider.GetImagesAsync(metadata, operation)).Where(image => requested.Contains(MediaStoragePathResolver.NormalizeResourceType(image.Type))).ToArray();
                                if (candidates.Length == 0)
                                    errors.Add($"来源 {metadata.Provider} 未提供 {string.Join("、", requested)} 图片地址。");
                                await StageAsync(taskId, "DownloadingImages", isDeepStage ? 70 : 55, "下载缺失图片", operation);
                                var failed = new List<ImageDownloadFailure>();
                                async Task TryCandidateAsync(MetadataImage candidate)
                                {
                                    string type = MediaStoragePathResolver.NormalizeResourceType(candidate.Type);
                                    if (!requested.Contains(type)) return;
                                    string source = candidate.Provider?.Split('/')[0] ?? metadata.Provider;
                                    if (!stageSettings.DownloadImages(source)) {
                                        errors.Add($"来源 {source} 的图片下载已关闭。");
                                        return;
                                    }
                                    ImageDownloadOptions options = RepairImageOptions(stageSettings, source) with {
                                        UniqueSuffix = $"repair-{taskId}-{Guid.NewGuid():N}"
                                    };
                                    try {
                                        ImageDownloadBatchResult result = await images.DownloadBatchAsync(pathResolver,
                                            new(movie.Id, movie.Code, movie.Title), [candidate], stageSettings.TimeoutSeconds(source), false, operation, options,
                                            network: stageSettings.NetworkSettings);
                                        foreach (SavedImage image in result.Images) {
                                            await EnsureRunnableAsync(taskId, operation);
                                            await assets.AttachRepairImageAsync(movie.Id, image.Type, image.Path, source, operation);
                                            requested.Remove(image.Type);
                                        }
                                        failed.AddRange(result.Failures);
                                    } catch (Exception error) when (error is not OperationCanceledException) {
                                        failed.Add(new(type, source, candidate.Url, false, error));
                                    }
                                }
                                foreach (MetadataImage candidate in candidates) await TryCandidateAsync(candidate);
                                if (requested.Count > 0 && provider is IImageFallbackProvider fallback
                                    && string.IsNullOrWhiteSpace(stageSettings.PreferredSource)) {
                                    foreach (string type in requested.Where(type => failed.All(failure =>
                                                 !MediaStoragePathResolver.NormalizeResourceType(failure.Type).Equals(type, StringComparison.OrdinalIgnoreCase))))
                                        failed.Add(new(type, metadata.Provider, string.Empty, false,
                                            new InvalidOperationException("当前来源没有可用图片地址。")));
                                    IReadOnlyList<MetadataImage> alternatives = provider is CompositeMetadataProvider
                                        ? await fallback.FindAlternateImagesAsync(code, stageSettings, failed, operation)
                                        : await RunProviderCallAsync(() => fallback.FindAlternateImagesAsync(code, stageSettings, failed, operation), operation);
                                    foreach (MetadataImage alternative in alternatives) await TryCandidateAsync(alternative);
                                }
                                errors.AddRange(failed.Where(failure => requested.Contains(MediaStoragePathResolver.NormalizeResourceType(failure.Type)))
                                    .Select(failure => ImageFailureSummary([failure])));
                                if (requested.Count == 0) break;
                            }
                            if (matches.Count == 0 && isDeepStage) errors.Add("图片数据源没有返回匹配结果。");
                        }

                        // Stage 1: Fast baseline lookup reusing Amane cache and default routes.
                        await RunRepairStageAsync(settings, isDeepStage: false);

                        // Stage 2: Escalate to full-site deep sync only when Stage 1 still leaves requested images missing.
                        if (requested.Count > 0) {
                            errors.Clear();
                            await logs.WriteAsync(taskId, "Info", $"常规来源未补齐缺失图片（{string.Join("、", requested)}），升级至全站深度检索。", operation);
                            await using IAsyncDisposable? amaneDeepScope = useAmaneDeepScope
                                ? await amaneConfigSync!.EnterDeepSyncAsync(settings.Amane, settings.NetworkSettings,
                                    (msg, ct) => logs.WriteAsync(taskId, "Info", $"【Amane 深度模式】{msg}", ct), operation)
                                : null;
                            await RunRepairStageAsync(settings with { ForceRefresh = true, DeepRetry = true }, isDeepStage: true);
                        } else {
                            await logs.WriteAsync(taskId, "Info", "【两段式深度补缺】常规来源已补齐缺失图片，跳过全站深度扩展。", operation);
                        }

                        if (requested.Count > 0 && uncheckedSources.Count == 0 && string.IsNullOrWhiteSpace(settings.PreferredSource) && errors.Count == 0)
                            errors.Add($"找到候选，但当前来源未提供可下载的 {string.Join("、", requested)} 图片。");
                        if (requested.Count > 0 && uncheckedSources.Count > 0)
                            errors.Add($"来源 {string.Join("、", uncheckedSources)} 未完成健康或路径核查，不能认定全部来源均无可用图片。");
                    }
                } else if (localOnly) errors.Add("普通媒体库没有可用的现有图片，不执行番号同步。");
            }
            var remaining = await assets.MissingRepairImagesAsync(movie.Id, operation);
            await EnsureRunnableAsync(taskId, operation);
            string status = remaining.Length == 0 ? "Completed" : remaining.Length < missing.Length ? "CompletedWithErrors" : "Failed";
            // Local restoration may have repaired one type before the first missing snapshot.
            if (status == "Failed" && notes.Any(note => note.Contains("已恢复"))) status = "CompletedWithErrors";
            string message = remaining.Length == 0 ? "Poster 和 Fanart 均已正常。" : $"仍缺少 {string.Join("、", remaining)}。{string.Join(" ", notes.Concat(errors))}";
            await using var finish = await OpenAsync();
            await ExecuteAsync(finish, "UPDATE Tasks SET Status=$status,Stage=$status,Progress=100,CompletedItems=1,ResultSummary=$summary,ErrorMessage=$error,CompletedAt=$at,UpdatedAt=$at WHERE Id=$id",
                ("$status", status), ("$summary", message), ("$error", status == "Completed" ? null : message), ("$at", Now()), ("$id", taskId));
            await logs.WriteAsync(taskId, status == "Completed" ? "Info" : "Warning", message, operation);
            health?.Invalidate();
            SmartOrganizationReader.Invalidate(databasePath);
            LibraryCacheVersion.BumpMetadata(databasePath);
        } catch (OperationCanceledException) {
            await using var db = await OpenAsync();
            string? state = await ScalarTextAsync(db, "SELECT Status FROM Tasks WHERE Id=$id", ("$id", taskId));
            if (token.IsCancellationRequested || state is "Cancelled" or "Paused") await MarkInterruptedAsync(taskId);
            else await FailAsync(taskId, new TimeoutException("图片修复请求超时，已有图片和已完成的关联保留，可稍后重试。"));
        }
        catch (Exception error) { await FailAsync(taskId, error); }
    }

    private static Task<bool> HasLibraryFolderColumnAsync(SqliteConnection db, CancellationToken token) =>
        SqlitePriority.ColumnExistsAsync(db, "Libraries", "IsFolder", token);

    private static ImageDownloadOptions RepairImageOptions(MetadataProviderContext settings, string source)
    {
        if (source.Equals("Amane", StringComparison.OrdinalIgnoreCase)
            && Uri.TryCreate(settings.Amane.BaseUrl, UriKind.Absolute, out Uri? amaneUri))
            return new(RestrictedHost: amaneUri.Host, BearerToken: settings.Amane.ApiToken,
                UseKnownSourceReferer: true, AmaneCacheBaseUrl: settings.Amane.BaseUrl);
        return source.Equals("JavBus", StringComparison.OrdinalIgnoreCase)
            ? JavBusImageOptions(settings.JavBus) ?? new()
            : new();
    }
}
