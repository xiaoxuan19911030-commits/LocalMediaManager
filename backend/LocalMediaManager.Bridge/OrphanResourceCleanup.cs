using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record OrphanCleanupItem(long ResourceId,string Status,string Message);
public sealed record OrphanCleanupResult(int Total,int Success,int Failed,IReadOnlyList<OrphanCleanupItem> Items);

public sealed partial class SafeDeleteWorkflowService
{
    private static async Task<bool> HasResourceReferenceAsync(SqliteConnection db,SqliteTransaction? tx,string path,CancellationToken token)
    {
        string[] aliases=MediaMutationGuard.Aliases(path).Distinct(StringComparer.Ordinal).ToArray();
        await using var q=db.CreateCommand();q.Transaction=tx;
        string names=string.Join(',',aliases.Select((_,i)=>"$p"+i));
        for(int i=0;i<aliases.Length;i++) q.Parameters.AddWithValue("$p"+i,aliases[i]);
        q.CommandText=string.Join(" UNION ALL ",new[]{("Movies","NfoPath"),("MediaFiles","FilePath"),("Images","FilePath"),("NfoDocuments","FilePath"),("ImageCacheEntries","CachePath"),("ImageCacheEntries","SourceImagePath")}.Select(p=>$"SELECT 1 FROM {p.Item1} WHERE {p.Item2} IN ({names})"))+" LIMIT 1";
        return await q.ExecuteScalarAsync(token) is not null;
    }

    private async Task RunOrphanCleanupAsync(long taskId,OrphanTaskPayload payload,CancellationToken token)
    {
        using var taskDiagnostic = new DeleteDiagnosticStage("ORPHAN_CLEANUP_EXECUTION", taskId, count: payload.Items.Count);
        if(permanentFiles is null) throw new PlatformNotSupportedException("受控文件能力未配置。");
        var results=new List<OrphanCleanupItem>();
        await using(var db=await OpenAsync(SqliteOpenMode.ReadOnly,token)) {
            string? json=await ScalarTextAsync(db,"SELECT ResultJson FROM Tasks WHERE Id=$id",token,("$id",taskId));
            if(!string.IsNullOrWhiteSpace(json)) results.AddRange(JsonSerializer.Deserialize<OrphanCleanupResult>(json)!.Items.Where(i=>i.Status=="Success"));
        }
        string? backup=null;
        foreach(var item in payload.Items.Where(i=>!results.Any(r=>r.ResourceId==i.Id))) {
            await EnsureRunnableAsync(taskId,token);
            OrphanCleanupItem outcome;
            string key="resource:"+item.Id;
            try {
                await using(var completed=await OpenAsync(SqliteOpenMode.ReadWrite,token)) {
                    string? classification=await ScalarTextAsync(completed,"SELECT Classification FROM RetainedResources WHERE Id=$id",token,("$id",item.Id));
                    if(classification=="Deleted") {
                        // Another confirmed task may have completed while this one
                        // was interrupted. Do not touch a newly recreated path.
                        results.Add(new(item.Id,"Success","资源已完成清理，跳过重复处理。"));
                        await using var receipt=completed.BeginTransaction(deferred:false);
                        await SaveOrphanReceiptAsync(completed,receipt,taskId,payload.Items.Count,results,token);
                        await receipt.CommitAsync(token);
                        continue;
                    }
                }
                string plan=JsonSerializer.Serialize(item);
                bool resume=false;
                await using(var db=await OpenAsync(SqliteOpenMode.ReadOnly,token)) {
                    await using var q=db.CreateCommand();q.CommandText="SELECT TaskId,PlanJson,BackupPath FROM DeleteProtections WHERE ProtectionKey=$key";q.Parameters.AddWithValue("$key",key);
                    await using var row=await q.ExecuteReaderAsync(token);
                    if(await row.ReadAsync(token)) {
                        if(row.GetInt64(0)!=taskId || row.GetString(1)!=plan) throw new IOException($"资源由任务 #{row.GetInt64(0)} 保护，禁止替换原清理计划，请继续原任务。");
                        backup=row.GetString(2);resume=true;
                    }
                }
                if(!resume) {
                    // Durable protection rows and per-item receipts make cleanup resumable;
                    // a confirmed cleanup must not wait for a full database copy.
                    backup ??= "";
                    using var admission=await MediaMutationGuard.DeletionAdmissionAsync(databasePath,item.OriginalMovieId??0,item.Path is null?[]:[item.Path],token);
                    await using var db=await OpenAsync(SqliteOpenMode.ReadWrite,token);
                    var pending=await PendingResourceMoviesAsync(db,taskId,token);
                    if(item.OriginalMovieId.HasValue && pending.Contains(item.OriginalMovieId.Value)) throw new IOException("未完成任务仍可能使用资源，未执行清理。");
                    using var prepareDiagnostic = new DeleteDiagnosticStage("ORPHAN_PREPARE_TRANSACTION", taskId, count: 1);
                    await using var tx=db.BeginTransaction(deferred:false);
                    prepareDiagnostic.Acquired();
                    await ValidateOrphanAsync(db,tx,item,token);
                    await using var protect=db.CreateCommand();protect.Transaction=tx;
                    protect.CommandText="INSERT INTO DeleteProtections(ProtectionKey,ResourceId,TaskId,PlanJson,BackupPath,CreatedAt) VALUES($key,$resource,$task,$plan,$backup,$at)";
                    protect.Parameters.AddWithValue("$key",key);protect.Parameters.AddWithValue("$resource",item.Id);protect.Parameters.AddWithValue("$task",taskId);protect.Parameters.AddWithValue("$plan",plan);protect.Parameters.AddWithValue("$backup",backup);protect.Parameters.AddWithValue("$at",Now());
                    await protect.ExecuteNonQueryAsync(token);
                    if(item.Path is not null) foreach(string alias in MediaMutationGuard.Aliases(item.Path).Distinct(StringComparer.Ordinal)) {
                        await using var path=db.CreateCommand();path.Transaction=tx;
                        path.CommandText="INSERT INTO DeleteProtectedPaths(Path,ProtectionKey) VALUES($path,$key)";path.Parameters.AddWithValue("$path",alias);path.Parameters.AddWithValue("$key",key);await path.ExecuteNonQueryAsync(token);
                    }
                    await tx.CommitAsync(token);
                    prepareDiagnostic.Complete();
                }
                // Existing engine, identity receipt and task ID; no SQLite write
                // transaction spans the actual rename/unlink/fsync operations.
                await EnsureRunnableAsync(taskId,token);
                if(item.Path is not null) {
                    using var fileDiagnostic = new DeleteDiagnosticStage("ORPHAN_DELETE_FILE", taskId, count: 1);
                    try {
                        await permanentFiles.DeleteAsync(item.Path,item.IdentityTicket??throw new IOException("资源缺少扫描身份。"),taskId,Math.Max(1,item.OriginalMovieId??item.Id),token);
                        fileDiagnostic.Complete();
                    } catch (Exception error) { fileDiagnostic.Failed(error); throw; }
                }
                await using(var db=await OpenAsync(SqliteOpenMode.ReadWrite,token)) {
                    using var finalDiagnostic = new DeleteDiagnosticStage("ORPHAN_FINAL_TRANSACTION", taskId, count: 1);
                    await using var tx=db.BeginTransaction(deferred:false);
                    finalDiagnostic.Acquired();
                    await ValidateOrphanAsync(db,tx,item,token);
                    await using var finish=db.CreateCommand();finish.Transaction=tx;
                    finish.CommandText="SELECT COUNT(*) FROM DeleteProtections WHERE ProtectionKey=$key AND TaskId=$task AND PlanJson=$plan";
                    finish.Parameters.AddWithValue("$key",key);finish.Parameters.AddWithValue("$task",taskId);finish.Parameters.AddWithValue("$plan",plan);finish.Parameters.AddWithValue("$id",item.Id);finish.Parameters.AddWithValue("$at",Now());
                    if(Convert.ToInt64(await finish.ExecuteScalarAsync(token))!=1) throw new IOException("资源保护归属已改变，保留恢复依据。");
                    finish.CommandText="""
                        DELETE FROM DeleteProtectedPaths WHERE ProtectionKey=$key;
                        DELETE FROM DeleteProtections WHERE ProtectionKey=$key AND TaskId=$task;
                        UPDATE RetainedResources SET Classification='Deleted',MetadataJson=NULL,UpdatedAt=$at WHERE Id=$id;
                        UPDATE OrphanResourceScan SET IsStale=1,
                            Total=MAX(0, Total - 1),
                            Confirmed=CASE WHEN $class='Confirmed' THEN MAX(0, Confirmed - 1) ELSE Confirmed END,
                            Possible=CASE WHEN $class='Possible' THEN MAX(0, Possible - 1) ELSE Possible END,
                            Unknown=CASE WHEN $class='Unknown' THEN MAX(0, Unknown - 1) ELSE Unknown END,
                            EstimatedBytes=CASE WHEN $class='Confirmed' THEN MAX(0, EstimatedBytes - $size) ELSE EstimatedBytes END
                        WHERE Id=1
                        """;
                    finish.Parameters.AddWithValue("$class", item.Classification);
                    finish.Parameters.AddWithValue("$size", item.Size);
                    await finish.ExecuteNonQueryAsync(token);
                    outcome=new(item.Id,"Success",item.Kind=="Metadata"?"孤立元数据存档已清理。":"孤立文件已安全删除。");
                    results.Add(outcome);
                    await SaveOrphanReceiptAsync(db,tx,taskId,payload.Items.Count,results,token);
                    await tx.CommitAsync(token);
                    if(item.Path is not null && !string.IsNullOrWhiteSpace(item.IdentityTicket))
                        await permanentFiles.CleanupCompletedReceiptAsync(item.Path,item.IdentityTicket,taskId,CancellationToken.None);
                    finalDiagnostic.Complete();
                }
            } catch(OperationCanceledException) { throw; }
            catch(Exception error) {
                bool released = error is IOException && error.Message.StartsWith("文件身份已改变或未经本任务删除", StringComparison.Ordinal)
                    && await TryReleaseStaleIdentityProtectionAsync(taskId, item, token);
                string recovery = released
                    ? "已确认原任务没有隔离中的文件，旧身份计划已安全终止并解除保护；请重新扫描后再清理当前文件。"
                    : "未完成资源及保护状态保留；请查看保护任务及文件收据后重试原任务。";
                outcome=new(item.Id,released?"Superseded":"Failed",error.Message+" "+recovery);
                results.Add(outcome);
                await using var db=await OpenAsync(SqliteOpenMode.ReadWrite);
                await using var tx=db.BeginTransaction(deferred:false);
                await SaveOrphanReceiptAsync(db,tx,taskId,payload.Items.Count,results,default);await tx.CommitAsync();
            }
            if (outcome.Status == "Success")
                await logs.EnqueueDetachedAsync(taskId, "Info", $"资源 #{item.Id}：{outcome.Message}", token);
            else
                await logs.WriteAsync(taskId, "Error", $"资源 #{item.Id}：{outcome.Message}", token);
        }
        int failed=results.Count(r=>r.Status!="Success");
        string status=failed==0?"Completed":results.Any(r=>r.Status=="Success")?"CompletedWithErrors":"Failed";
        await using var last=await OpenAsync(SqliteOpenMode.ReadWrite,token);
        await using (var finalTx=last.BeginTransaction(deferred:false)) {
            await using var reconcile=last.CreateCommand(); reconcile.Transaction=finalTx;
            reconcile.CommandText="""
                UPDATE OrphanResourceScan SET
                    Total=(SELECT COUNT(*) FROM OrphanResourceScanItems s JOIN RetainedResources r ON r.Id=s.ResourceId WHERE s.ScanTaskId=OrphanResourceScan.CompletedTaskId AND r.Classification<>'Deleted'),
                    Confirmed=(SELECT COUNT(*) FROM OrphanResourceScanItems s JOIN RetainedResources r ON r.Id=s.ResourceId WHERE s.ScanTaskId=OrphanResourceScan.CompletedTaskId AND r.Classification<>'Deleted' AND s.Classification='Confirmed'),
                    Possible=(SELECT COUNT(*) FROM OrphanResourceScanItems s JOIN RetainedResources r ON r.Id=s.ResourceId WHERE s.ScanTaskId=OrphanResourceScan.CompletedTaskId AND r.Classification<>'Deleted' AND s.Classification='Possible'),
                    Unknown=(SELECT COUNT(*) FROM OrphanResourceScanItems s JOIN RetainedResources r ON r.Id=s.ResourceId WHERE s.ScanTaskId=OrphanResourceScan.CompletedTaskId AND r.Classification<>'Deleted' AND s.Classification='Unknown'),
                    EstimatedBytes=(SELECT COALESCE(SUM(s.Size),0) FROM OrphanResourceScanItems s JOIN RetainedResources r ON r.Id=s.ResourceId WHERE s.ScanTaskId=OrphanResourceScan.CompletedTaskId AND r.Classification<>'Deleted' AND s.Classification='Confirmed')
                WHERE Id=1;
                UPDATE Tasks SET Status=$status,Stage=$status,Progress=100,CompletedAt=$at,UpdatedAt=$at,ErrorMessage=$error WHERE Id=$id;
                """;
            reconcile.Parameters.AddWithValue("$status",status);
            reconcile.Parameters.AddWithValue("$at",Now());
            reconcile.Parameters.AddWithValue("$error",(object?)(failed==0?null:$"{failed} 项资源清理未完成，请查看逐项结果并重试。")??DBNull.Value);
            reconcile.Parameters.AddWithValue("$id",taskId);
            await reconcile.ExecuteNonQueryAsync(token);
            await finalTx.CommitAsync(token);
        }
        taskDiagnostic.Complete(failed == 0 ? "Success" : "Failed");
    }

    private async Task<bool> TryReleaseStaleIdentityProtectionAsync(long taskId, OrphanResourceItem item, CancellationToken token)
    {
        if (item.Path is null || string.IsNullOrWhiteSpace(item.IdentityTicket) || permanentFiles is null) return false;
        try {
            // File identity and task receipt checks happen without a SQLite write lock.
            var current = await permanentFiles.InspectAsync(item.Path, Math.Max(1, item.OriginalMovieId ?? item.Id), token);
            if (string.Equals(current.Ticket, item.IdentityTicket, StringComparison.Ordinal)) return false;
            var receipt = await permanentFiles.InspectDeleteStateAsync(item.Path, item.IdentityTicket, taskId, token);
            if (!receipt.IsConclusive || receipt.HasStagedFile) return false;

            using var admission = await MediaMutationGuard.DeletionAdmissionAsync(databasePath, item.OriginalMovieId ?? 0, [item.Path], token);
            await using var db = await OpenAsync(SqliteOpenMode.ReadWrite, token);
            await using var tx = db.BeginTransaction(deferred: false);
            string plan = JsonSerializer.Serialize(item);
            await using (var owner = db.CreateCommand()) {
                owner.Transaction = tx;
                owner.CommandText = "SELECT COUNT(*) FROM DeleteProtections WHERE ProtectionKey=$key AND ResourceId=$resource AND TaskId=$task AND PlanJson=$plan";
                owner.Parameters.AddWithValue("$key", "resource:" + item.Id); owner.Parameters.AddWithValue("$resource", item.Id);
                owner.Parameters.AddWithValue("$task", taskId); owner.Parameters.AddWithValue("$plan", plan);
                if (Convert.ToInt64(await owner.ExecuteScalarAsync(token)) != 1) return false;
            }
            // Recheck resource ownership and every live DB reference before releasing its fence.
            await ValidateOrphanAsync(db, tx, item, token);
            await using (var release = db.CreateCommand()) {
                release.Transaction = tx;
                release.CommandText = "DELETE FROM DeleteProtectedPaths WHERE ProtectionKey=$key; DELETE FROM DeleteProtections WHERE ProtectionKey=$key AND ResourceId=$resource AND TaskId=$task AND PlanJson=$plan; UPDATE RetainedResources SET Classification='PendingScan',IdentityTicket=NULL,ScanTaskId=NULL,Reason=$reason,UpdatedAt=$at WHERE Id=$resource AND Classification<>'Deleted'; UPDATE OrphanResourceScan SET IsStale=1,Revision=Revision+1 WHERE Id=1";
                release.Parameters.AddWithValue("$key", "resource:" + item.Id); release.Parameters.AddWithValue("$resource", item.Id);
                release.Parameters.AddWithValue("$task", taskId); release.Parameters.AddWithValue("$plan", plan);
                release.Parameters.AddWithValue("$reason", "文件身份与已确认计划不同；旧计划已在无隔离文件且无共享引用后终止，需重新扫描。");
                release.Parameters.AddWithValue("$at", Now());
                await release.ExecuteNonQueryAsync(token);
            }
            await tx.CommitAsync(token);
            return true;
        } catch (OperationCanceledException) { throw; }
        catch (Exception error) {
            await logs.WriteAsync(taskId, "Warning", $"资源 #{item.Id} 的旧身份保护未解除：{error.Message}", CancellationToken.None);
            return false;
        }
    }

    private static async Task ValidateOrphanAsync(SqliteConnection db,SqliteTransaction? tx,OrphanResourceItem item,CancellationToken token)
    {
        await using var q=db.CreateCommand();q.Transaction=tx;
        q.CommandText="SELECT Path,MetadataJson,Classification,OriginalMovieId FROM RetainedResources WHERE Id=$id";q.Parameters.AddWithValue("$id",item.Id);
        await using(var row=await q.ExecuteReaderAsync(token)) {
            if(!await row.ReadAsync(token) || row.GetString(2)=="Deleted") throw new IOException("资源已被其他任务处理，请刷新资源结果。");
            if((row.IsDBNull(0)?null:row.GetString(0))!=item.Path || (row.IsDBNull(3)?(long?)null:row.GetInt64(3))!=item.OriginalMovieId) throw new IOException("资源归属或路径已改变，禁止清理。");
            if(item.Kind=="Metadata" && (row.IsDBNull(1) || Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(row.GetString(1))))!=item.IdentityTicket)) throw new IOException("元数据存档身份已改变，禁止清理。");
        }
        q.CommandText="SELECT COUNT(*) FROM Movies WHERE Id=$movie";q.Parameters.AddWithValue("$movie",item.OriginalMovieId??-1);
        if(Convert.ToInt64(await q.ExecuteScalarAsync(token))>0) throw new IOException("影片仍然有效，禁止清理关联资源。");
        if(item.Path is not null && await HasResourceReferenceAsync(db,tx,item.Path,token)) throw new IOException("资源出现新的共享引用，禁止清理。");
    }

    private static async Task SaveOrphanReceiptAsync(SqliteConnection db,SqliteTransaction tx,long taskId,int total,IReadOnlyList<OrphanCleanupItem> results,CancellationToken token)
    {
        await using var q=db.CreateCommand();q.Transaction=tx;
        int success=results.Count(r=>r.Status=="Success"),failed=results.Count-success;
        q.CommandText="UPDATE Tasks SET ResultJson=$result,CompletedItems=$done,Progress=$progress,ResultSummary=$summary,UpdatedAt=$at WHERE Id=$id";
        q.Parameters.AddWithValue("$result",JsonSerializer.Serialize(new OrphanCleanupResult(total,success,failed,results)));
        q.Parameters.AddWithValue("$done",results.Count);q.Parameters.AddWithValue("$progress",total==0?100:100d*results.Count/total);
        q.Parameters.AddWithValue("$summary",$"资源清理：{success} 成功，{failed} 失败，{Math.Max(0,total-results.Count)} 剩余；并发上限 1。");
        q.Parameters.AddWithValue("$at",Now());q.Parameters.AddWithValue("$id",taskId);await q.ExecuteNonQueryAsync(token);
    }
}
