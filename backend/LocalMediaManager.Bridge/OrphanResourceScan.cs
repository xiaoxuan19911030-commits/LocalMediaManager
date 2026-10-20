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
        if(Directory.Exists(OrphanImageRoot)) {
            var stack=new Stack<string>();stack.Push(OrphanImageRoot);
            while(stack.Count>0) {
                await EnsureRunnableAsync(taskId,token);
                string directory=stack.Pop();
                foreach(var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos()) {
                    token.ThrowIfCancellationRequested();
                    if(entry.Name.StartsWith(".lmm-delete",StringComparison.Ordinal)) continue;
                    if((entry.Attributes&FileAttributes.ReparsePoint)!=0) continue;
                    if(entry is DirectoryInfo) { stack.Push(entry.FullName);continue; }
                    string extension=Path.GetExtension(entry.Name).ToLowerInvariant();
                    if(extension is not (".jpg" or ".jpeg" or ".png" or ".webp" or ".gif" or ".avif" or ".bmp" or ".nfo" or ".json")) continue;
                    if(++discovered>100_000) throw new IOException("资源扫描达到 100000 文件上限；结果标记为需要更新，未执行清理。");
                    await ExecuteAsync(db,"INSERT OR IGNORE INTO RetainedResources(Kind,Path,PathKey,UpdatedAt) VALUES($kind,$path,$key,$at)",token,
                        ("$kind",extension==".nfo"?"NFO":extension==".json"?"MetadataFile":"Image"),("$path",entry.FullName),("$key",ReferenceKey(entry.FullName)),("$at",Now()));
                    if(discovered%32==0) await Task.Yield();
                }
            }
        }
        var known=new List<OrphanResourceItem>();
        await using(var q=db.CreateCommand()) {
            q.CommandText="SELECT Id,OriginalMovieId,Kind,Path,Size,Classification,COALESCE(Reason,''),IdentityTicket,MetadataJson FROM RetainedResources WHERE Classification<>'Deleted' ORDER BY Id";
            await using var rows=await q.ExecuteReaderAsync(token);
            while(await rows.ReadAsync(token)) known.Add(ReadOrphan(rows));
        }
        var references=await SharedPathsAsync(db,-1,token);
        var pendingMovies=await PendingResourceMoviesAsync(db,taskId,token);
        int done=0,confirmed=0,possible=0,unknown=0;long bytes=0;
        var batch=new List<(long Id,string Status,string Reason,long Size,string? Identity)>();
        foreach(var item in known) {
            await EnsureRunnableAsync(taskId,token);
            string status="Unknown",reason="无法证明归属，保留待确认。";string? identity=null;long size=0;
            try {
                bool movieExists=item.OriginalMovieId.HasValue && await ScalarLongAsync(db,"SELECT COUNT(*) FROM Movies WHERE Id=$id",token,("$id",item.OriginalMovieId.Value))>0;
                if(movieExists) { status="Referenced";reason="原影片仍存在，禁止清理。"; }
                else if(item.OriginalMovieId.HasValue && pendingMovies.Contains(item.OriginalMovieId.Value)) { status="Possible";reason="未完成任务仍可能使用此资源，请在任务结束后重新扫描。"; }
                else if(item.Kind=="Metadata" && item.MetadataJson is not null) {
                    identity=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(item.MetadataJson)));
                    size=Encoding.UTF8.GetByteCount(item.MetadataJson);status="Confirmed";reason="已删除影片的独立元数据存档，无有效影片关联。";
                } else if(item.Path is not null && references.Contains(ReferenceKey(item.Path))) { status="Referenced";reason="有效影片、演员或共享资源仍登记引用，保留。"; }
                else if(item.Path is not null) {
                    using var permit=await MediaMutationGuard.EnterAsync(databasePath,null,[item.Path],token);
                    var inspected=await permanentFiles.InspectAsync(item.Path,Math.Max(1,item.OriginalMovieId??item.Id),token);
                    identity=inspected.Ticket;size=inspected.Size;
                    if(identity=="missing") { status="Missing";reason="文件缺失或媒体离线，不据此认定可删除。"; }
                    else if(item.OriginalMovieId is >0) {
                        status="Confirmed";reason="来自已删除影片的持久资源清单，当前无有效引用或使用任务。";
                    } else { status="Possible";reason="未发现登记引用，但缺少可靠归属记录，禁止自动清理。"; }
                }
            } catch(Exception error) when(error is not OperationCanceledException) { status="Unknown";reason=error.Message; }
            // All stat/hash/permission operations above run outside transactions.
            batch.Add((item.Id,status,reason,size,identity));
            confirmed+=status=="Confirmed"?1:0;possible+=status=="Possible"?1:0;unknown+=status=="Unknown"?1:0;bytes+=status=="Confirmed"?size:0;done++;
            if(batch.Count==16 || done==known.Count) {
                await SqlitePriority.WaitForBackgroundTurnAsync(token);
                await using var saveBatch=db.BeginTransaction(deferred:false);
                foreach(var row in batch) {
                    await using var save=db.CreateCommand();save.Transaction=saveBatch;
                    save.CommandText="INSERT OR REPLACE INTO OrphanResourceScanItems(ScanTaskId,ResourceId,Classification,Reason,Size,IdentityTicket) VALUES($task,$id,$class,$reason,$size,$identity)";
                    foreach(var (name,value) in new (string,object?)[]{("$task",taskId),("$id",row.Id),("$class",row.Status),("$reason",row.Reason),("$size",row.Size),("$identity",row.Identity)}) save.Parameters.AddWithValue(name,value??DBNull.Value);
                    await save.ExecuteNonQueryAsync(token);
                }
                await using var progress=db.CreateCommand();progress.Transaction=saveBatch;
                progress.CommandText="UPDATE Tasks SET TotalItems=$total,CompletedItems=$done,Progress=$progress,ResultSummary=$summary,UpdatedAt=$at WHERE Id=$id";
                foreach(var (name,value) in new (string,object)[]{("$total",known.Count),("$done",done),("$progress",100d*done/known.Count),("$summary",$"资源扫描 {done}/{known.Count}；已确认 {confirmed}，可能 {possible}，无法确认 {unknown}。"),("$at",Now()),("$id",taskId)}) progress.Parameters.AddWithValue(name,value);
                await progress.ExecuteNonQueryAsync(token);await saveBatch.CommitAsync(token);batch.Clear();
            }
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
