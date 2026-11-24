using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed partial class SafeDeleteWorkflowService
{
    private string OrphanImageRoot => Path.GetFullPath(orphanImageRoot ?? Environment.GetEnvironmentVariable("LMM_IMAGE_ROOT") ?? Path.Combine(Path.GetDirectoryName(databasePath)!,"MediaStorage"));

    private async Task RunOrphanScanAsync(long taskId,CancellationToken token)
    {
        if(permanentFiles is null) throw new PlatformNotSupportedException("受控文件能力未配置，不能把未验证路径列为可清理。");
        await using var db=await OpenAsync(SqliteOpenMode.ReadWrite,token);
        long revision=await ScalarLongAsync(db,"SELECT Revision FROM OrphanResourceScan WHERE Id=1",token);
        await ExecuteAsync(db,"UPDATE OrphanResourceScan SET Status='Running',LastTaskId=$id,StartedAt=$at,IsStale=1 WHERE Id=1",token,("$id",taskId),("$at",Now()));
        // Reuse the existing maintenance scope: application image/cache storage,
        // plus authoritative retained paths. No whole-NAS media traversal.
        int discovered=0;
        long lastRunnableCheck=System.Diagnostics.Stopwatch.GetTimestamp();
        if(Directory.Exists(OrphanImageRoot)) {
            var stack=new Stack<string>();stack.Push(OrphanImageRoot);
            var pendingInserts=new List<(string Kind,string Path,string Key)>(500);
            async Task FlushDiscoveredAsync() {
                if(pendingInserts.Count==0) return;
                await SqlitePriority.WaitForBackgroundTurnAsync(token);
                string at=Now();
                await using var insertTx=db.BeginTransaction(deferred:false);
                await using var insertCmd=db.CreateCommand();
                insertCmd.Transaction=insertTx;
                insertCmd.CommandText="INSERT OR IGNORE INTO RetainedResources(Kind,Path,PathKey,UpdatedAt) VALUES($kind,$path,$key,$at)";
                var pKind=insertCmd.Parameters.Add("$kind",SqliteType.Text);
                var pPath=insertCmd.Parameters.Add("$path",SqliteType.Text);
                var pKey=insertCmd.Parameters.Add("$key",SqliteType.Text);
                insertCmd.Parameters.AddWithValue("$at",at);
                foreach(var row in pendingInserts) {
                    pKind.Value=row.Kind;pPath.Value=row.Path;pKey.Value=row.Key;
                    await insertCmd.ExecuteNonQueryAsync(token);
                }
                await insertTx.CommitAsync(token);
                pendingInserts.Clear();
            }
            while(stack.Count>0) {
                if(System.Diagnostics.Stopwatch.GetElapsedTime(lastRunnableCheck).TotalMilliseconds>=250) {
                    await EnsureRunnableAsync(taskId,token);
                    lastRunnableCheck=System.Diagnostics.Stopwatch.GetTimestamp();
                }
                string directory=stack.Pop();
                IEnumerable<FileSystemInfo> entries;
                try {
                    entries=new DirectoryInfo(directory).EnumerateFileSystemInfos();
                } catch(Exception ex) when (ex is UnauthorizedAccessException or DirectoryNotFoundException or IOException) {
                    continue;
                }
                foreach(var entry in entries) {
                    token.ThrowIfCancellationRequested();
                    if(entry.Name.StartsWith(".lmm-delete",StringComparison.Ordinal)) continue;
                    if((entry.Attributes&FileAttributes.ReparsePoint)!=0) continue;
                    if(entry is DirectoryInfo) { stack.Push(entry.FullName);continue; }
                    string extension=Path.GetExtension(entry.Name).ToLowerInvariant();
                    if(extension is not (".jpg" or ".jpeg" or ".png" or ".webp" or ".gif" or ".avif" or ".bmp" or ".nfo" or ".json")) continue;
                    discovered++;
                    pendingInserts.Add((extension==".nfo"?"NFO":extension==".json"?"MetadataFile":"Image",entry.FullName,ReferenceKey(entry.FullName)));
                    if(pendingInserts.Count>=500) {
                        await FlushDiscoveredAsync();
                        await EnsureRunnableAsync(taskId,token);
                        lastRunnableCheck=System.Diagnostics.Stopwatch.GetTimestamp();
                    }
                    else if(discovered%64==0) await Task.Yield();
                }
            }
            await FlushDiscoveredAsync();
        }
        var known=new List<OrphanResourceItem>();
        await using(var q=db.CreateCommand()) {
            q.CommandText="SELECT Id,OriginalMovieId,Kind,Path,Size,Classification,COALESCE(Reason,''),IdentityTicket,MetadataJson FROM RetainedResources WHERE Classification<>'Deleted' ORDER BY Id";
            await using var rows=await q.ExecuteReaderAsync(token);
            while(await rows.ReadAsync(token)) known.Add(ReadOrphan(rows));
        }
        var existingMovies=new HashSet<long>();
        await using(var mq=db.CreateCommand()) {
            mq.CommandText="SELECT Id FROM Movies";
            await using var mrows=await mq.ExecuteReaderAsync(token);
            while(await mrows.ReadAsync(token)) existingMovies.Add(mrows.GetInt64(0));
        }
        var references=await SharedPathsAsync(db,-1,token);
        var pendingMovies=await PendingResourceMoviesAsync(db,taskId,token);
        var pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var protectedPaths = new Dictionary<string, (long TaskId, string TaskType, string TaskStatus, long? ResourceId)>(pathComparer);
        if (await HasTableAsync(db, "DeleteProtectedPaths", token) && await HasTableAsync(db, "DeleteProtections", token)) {
            await using var fpq = db.CreateCommand();
            fpq.CommandText = """
                SELECT dpp.Path, dp.TaskId, COALESCE(t.TaskType,''), COALESCE(t.Status,'Unknown'), dp.ResourceId
                  FROM DeleteProtectedPaths dpp
                  JOIN DeleteProtections dp ON dp.ProtectionKey = dpp.ProtectionKey
                  LEFT JOIN Tasks t ON t.Id = dp.TaskId
                """;
            await using var frows = await fpq.ExecuteReaderAsync(token);
            while (await frows.ReadAsync(token)) {
                if (frows.IsDBNull(0)) continue;
                string rawPath = frows.GetString(0);
                var info = (frows.GetInt64(1), frows.GetString(2), frows.GetString(3), frows.IsDBNull(4) ? (long?)null : frows.GetInt64(4));
                protectedPaths.TryAdd(rawPath, info);
                protectedPaths.TryAdd(ReferenceKey(rawPath), info);
            }
        }
        bool TryGetFence(string path, out (long TaskId, string TaskType, string TaskStatus, long? ResourceId) fence)
        {
            if (protectedPaths.Count == 0) { fence = default; return false; }
            if (protectedPaths.TryGetValue(ReferenceKey(path), out fence)) return true;
            foreach (string alias in MediaMutationGuard.Aliases(path)) {
                if (protectedPaths.TryGetValue(alias, out fence)) return true;
            }
            fence = default;
            return false;
        }
        int done=0,confirmed=0,possible=0,unknown=0;long bytes=0;
        var batch=new List<(long Id,string Status,string Reason,long Size,string? Identity)>(64);
        foreach(OrphanResourceItem[] chunk in known.Chunk(64)) {
            await EnsureRunnableAsync(taskId,token);
            var toInspect=new List<OrphanResourceItem>(chunk.Length);
            var resumableFence=new Dictionary<long,long>();
            var resolvedChunk=new Dictionary<long,(string Status,string Reason,long Size,string? Identity)>(chunk.Length);
            foreach(var item in chunk) {
                try {
                    bool movieExists=item.OriginalMovieId.HasValue && existingMovies.Contains(item.OriginalMovieId.Value);
                    if(movieExists) { resolvedChunk[item.Id]=("Referenced","原影片仍存在，禁止清理。",0,null); }
                    else if(item.OriginalMovieId.HasValue && pendingMovies.Contains(item.OriginalMovieId.Value)) { resolvedChunk[item.Id]=("Possible","未完成任务仍可能使用此资源，请在任务结束后重新扫描。",0,null); }
                    else if(item.Kind=="Metadata" && item.MetadataJson is not null) {
                        string idTicket=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(item.MetadataJson)));
                        long mdSize=Encoding.UTF8.GetByteCount(item.MetadataJson);
                        resolvedChunk[item.Id]=("Confirmed","已删除影片的独立元数据存档，无有效影片关联。",mdSize,idTicket);
                    } else if(item.Path is not null && references.Contains(ReferenceKey(item.Path))) { resolvedChunk[item.Id]=("Referenced","有效影片、演员或共享资源仍登记引用，保留。",0,null); }
                    else if(item.Path is not null) {
                        if (TryGetFence(item.Path, out var fence)) {
                            if (fence.TaskStatus is "Pending" or "Running" or "Paused") {
                                resolvedChunk[item.Id]=("Possible",$"删除任务 #{fence.TaskId} 正在处理中，请在任务结束后重新扫描。",0,null);
                                continue;
                            }
                            if (fence.TaskStatus == "Completed") {
                                toInspect.Add(item);
                                continue;
                            }
                            if (fence.TaskType == "DeleteResources" && fence.ResourceId == item.Id && fence.TaskStatus is "Failed" or "Cancelled" or "CompletedWithErrors") {
                                resumableFence[item.Id] = fence.TaskId;
                                toInspect.Add(item);
                                continue;
                            }
                            resolvedChunk[item.Id]=("Unknown",$"文件受未完成删除任务 #{fence.TaskId} 保护，请在任务中心重试或处理原任务。",0,null);
                            continue;
                        }
                        toInspect.Add(item);
                    }
                    else { resolvedChunk[item.Id]=("Unknown","无法证明归属，保留待确认。",0,null); }
                } catch(Exception error) when(error is not OperationCanceledException) {
                    resolvedChunk[item.Id]=("Unknown",error.Message,0,null);
                }
            }
            if(toInspect.Count>0) {
                IDisposable? scanPermit=null;
                IReadOnlyDictionary<string,(PermanentFileIdentity? Identity,Exception? Error)>? inspected=null;
                try {
                    scanPermit=await MediaMutationGuard.AdmissionAsync(databasePath,false,token);
                    inspected=await permanentFiles.InspectBatchAsync(toInspect.Select(i=>(i.Path!,Math.Max(1L,i.OriginalMovieId??i.Id))).ToArray(),token);
                }
                catch(Exception batchErr) when(batchErr is not OperationCanceledException) {
                    foreach(var item in toInspect) resolvedChunk[item.Id]=("Unknown",batchErr.Message,0,null);
                    inspected=null;
                }
                finally { scanPermit?.Dispose(); }
                if(inspected is not null) {
                    foreach(var item in toInspect) {
                        if(inspected.TryGetValue(item.Path!,out var entry) && entry.Error is null && entry.Identity is not null) {
                            string idTicket=entry.Identity.Ticket;long sz=entry.Identity.Size;
                            if(idTicket=="missing") resolvedChunk[item.Id]=("Missing","文件缺失或媒体离线，不据此认定可删除。",sz,idTicket);
                            else if(item.OriginalMovieId is >0) {
                                string confirmedReason = resumableFence.TryGetValue(item.Id, out long prevTaskId)
                                    ? $"原清理任务 #{prevTaskId} 未完成（已保留保护），勾选清理将自动复用并重试原任务。"
                                    : "来自已删除影片的持久资源清单，当前无有效引用或使用任务。";
                                resolvedChunk[item.Id]=("Confirmed",confirmedReason,sz,idTicket);
                            }
                            else resolvedChunk[item.Id]=("Possible","未发现登记引用，但缺少可靠归属记录，禁止自动清理。",sz,idTicket);
                        } else {
                            resolvedChunk[item.Id]=("Unknown",entry.Error?.Message ?? "无法证明归属，保留待确认。",0,null);
                        }
                    }
                }
            }
            foreach(var item in chunk) {
                var r=resolvedChunk[item.Id];
                batch.Add((item.Id,r.Status,r.Reason,r.Size,r.Identity));
                confirmed+=r.Status=="Confirmed"?1:0;possible+=r.Status=="Possible"?1:0;unknown+=r.Status=="Unknown"?1:0;bytes+=r.Status=="Confirmed"?r.Size:0;done++;
            }
            await SqlitePriority.WaitForBackgroundTurnAsync(token);
            await using var saveBatch=db.BeginTransaction(deferred:false);
            await using(var save=db.CreateCommand()) {
                save.Transaction=saveBatch;
                save.CommandText="INSERT OR REPLACE INTO OrphanResourceScanItems(ScanTaskId,ResourceId,Classification,Reason,Size,IdentityTicket) VALUES($task,$id,$class,$reason,$size,$identity)";
                save.Parameters.AddWithValue("$task",taskId);
                var pId=save.Parameters.Add("$id",SqliteType.Integer);
                var pClass=save.Parameters.Add("$class",SqliteType.Text);
                var pReason=save.Parameters.Add("$reason",SqliteType.Text);
                var pSize=save.Parameters.Add("$size",SqliteType.Integer);
                var pIdentity=save.Parameters.Add("$identity",SqliteType.Text);
                foreach(var row in batch) {
                    pId.Value=row.Id;pClass.Value=row.Status;pReason.Value=row.Reason;pSize.Value=row.Size;pIdentity.Value=(object?)row.Identity??DBNull.Value;
                    await save.ExecuteNonQueryAsync(token);
                }
            }
            await using var progress=db.CreateCommand();progress.Transaction=saveBatch;
            progress.CommandText="UPDATE Tasks SET TotalItems=$total,CompletedItems=$done,Progress=$progress,ResultSummary=$summary,UpdatedAt=$at WHERE Id=$id";
            foreach(var (name,value) in new (string,object)[]{("$total",known.Count),("$done",done),("$progress",100d*done/known.Count),("$summary",$"资源扫描 {done}/{known.Count}；已确认 {confirmed}，可能 {possible}，无法确认 {unknown}。"),("$at",Now()),("$id",taskId)}) progress.Parameters.AddWithValue(name,value);
            await progress.ExecuteNonQueryAsync(token);await saveBatch.CommitAsync(token);batch.Clear();
        }
        await using var tx=db.BeginTransaction(deferred:false);
        await using var finish=db.CreateCommand();finish.Transaction=tx;
        finish.CommandText="DELETE FROM OrphanResourceScanItems WHERE ScanTaskId<>$id; UPDATE OrphanResourceScan SET Status='Completed',CompletedTaskId=$id,CompletedAt=$at,Total=$total,Confirmed=$confirmed,Possible=$possible,Unknown=$unknown,EstimatedBytes=$bytes,ScanRevision=$revision,IsStale=CASE WHEN Revision=$revision THEN 0 ELSE 1 END WHERE Id=1; UPDATE Tasks SET Status='Completed',Stage='Completed',Progress=100,TotalItems=$total,CompletedItems=$total,CompletedAt=$at,UpdatedAt=$at WHERE Id=$id";
        foreach(var (name,value) in new (string,object)[]{("$id",taskId),("$at",Now()),("$total",known.Count),("$confirmed",confirmed),("$possible",possible),("$unknown",unknown),("$bytes",bytes),("$revision",revision)}) finish.Parameters.AddWithValue(name,value);
        await finish.ExecuteNonQueryAsync(token);await tx.CommitAsync(token);
    }

    private static async Task<HashSet<long>> PendingResourceMoviesAsync(SqliteConnection db,long ownTask,CancellationToken token,SqliteTransaction? tx=null)
    {
        var ids=new HashSet<long>();
        await using var q=db.CreateCommand();q.Transaction=tx;
        q.CommandText="SELECT CurrentMovieId,PayloadJson FROM Tasks WHERE Id<>$id AND Status NOT IN ('Completed','CompletedWithErrors','CompletedWithWarnings','Failed','Cancelled','NoResult','Blocked') AND TaskType<>'OrphanResourceScan'";q.Parameters.AddWithValue("$id",ownTask);
        await using var rows=await q.ExecuteReaderAsync(token);
        while(await rows.ReadAsync(token)) {
            if(!rows.IsDBNull(0)) ids.Add(rows.GetInt64(0));
            if(rows.IsDBNull(1)) continue;
            using var payload=JsonDocument.Parse(rows.GetString(1));
            Collect(payload.RootElement,null,ids);
        }
        return ids;

        static void Collect(JsonElement value,string? key,HashSet<long> ids) {
            if(value.ValueKind==JsonValueKind.Object) foreach(var property in value.EnumerateObject()) Collect(property.Value,property.Name,ids);
            else if(value.ValueKind==JsonValueKind.Array) foreach(var element in value.EnumerateArray()) Collect(element,key,ids);
            else if(value.ValueKind==JsonValueKind.Number && key is not null && (key.Equals("MovieId",StringComparison.OrdinalIgnoreCase)||key.Equals("MovieIds",StringComparison.OrdinalIgnoreCase)||key.Equals("OriginalMovieId",StringComparison.OrdinalIgnoreCase)) && value.TryGetInt64(out long id) && id>0) ids.Add(id);
        }
    }
}
