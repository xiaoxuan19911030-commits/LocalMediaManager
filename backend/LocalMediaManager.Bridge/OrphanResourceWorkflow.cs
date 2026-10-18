using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record OrphanResourceSummary(string Status,long? TaskId,string? CompletedAt,long Total,long Confirmed,long Possible,long Unknown,long EstimatedBytes,bool Stale);
public sealed record OrphanResourceItem(long Id,long? OriginalMovieId,string Kind,string? Path,long Size,string Classification,string Reason,string? IdentityTicket,string? MetadataJson);
public sealed record OrphanResourcePage(IReadOnlyList<OrphanResourceItem> Items,long Total,int Limit,int Offset);
public sealed record OrphanCleanCommand(IReadOnlyList<long> ResourceIds);
public sealed record OrphanCleanConfirm(string ConfirmationToken,int ConfirmCount);
public sealed record OrphanCleanPreview(string ConfirmationToken,long EstimatedBytes,IReadOnlyList<OrphanResourceItem> Items);
internal sealed record OrphanTaskPayload(string Mode,IReadOnlyList<OrphanResourceItem> Items);

public sealed partial class SafeDeleteWorkflowService
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string,(DateTimeOffset Expires,OrphanResourceItem[] Items)> orphanGrants = new();

    public async Task<TaskDto> ReadOrphanTaskAsync(long id,CancellationToken token=default)
    {
        await using var db=await OpenAsync(SqliteOpenMode.ReadOnly,token);
        await using var q=db.CreateCommand();
        q.CommandText="SELECT TaskType,Status,Progress,TotalItems,CompletedItems,ErrorMessage,CreatedAt,StartedAt,CompletedAt,Stage,RetryCount,ResultSummary FROM Tasks WHERE Id=$id AND TaskType IN ('OrphanResourceScan','DeleteResources')";
        q.Parameters.AddWithValue("$id",id);
        await using var r=await q.ExecuteReaderAsync(token);
        if(!await r.ReadAsync(token)) throw new KeyNotFoundException("资源任务不存在。");
        string? Text(int n)=>r.IsDBNull(n)?null:r.GetString(n);
        return new(id,r.GetString(0),r.GetString(1),r.GetString(0),r.GetDouble(2),r.GetInt64(3),r.GetInt64(4),Text(5),r.GetString(6),Text(7),Text(8),Text(9),null,r.GetInt64(10),null,Text(11));
    }

    public async Task<OrphanResourceSummary> OrphanSummaryAsync(CancellationToken token = default)
    {
        await using var db=await OpenAsync(SqliteOpenMode.ReadOnly,token);
        await using var q=db.CreateCommand();
        q.CommandText="SELECT Status,LastTaskId,CompletedAt,Total,Confirmed,Possible,Unknown,EstimatedBytes,IsStale FROM OrphanResourceScan WHERE Id=1";
        await using var r=await q.ExecuteReaderAsync(token);
        if(!await r.ReadAsync(token)) throw new InvalidOperationException("孤立资源检查结构尚未初始化。");
        return new(r.GetString(0),r.IsDBNull(1)?null:r.GetInt64(1),r.IsDBNull(2)?null:r.GetString(2),r.GetInt64(3),r.GetInt64(4),r.GetInt64(5),r.GetInt64(6),r.GetInt64(7),r.GetInt64(8)!=0);
    }

    public async Task<OrphanResourcePage> OrphanPageAsync(string? kind,string? classification,int limit,int offset,CancellationToken token=default)
    {
        limit=Math.Clamp(limit,1,200); offset=Math.Max(0,offset);
        await using var db=await OpenAsync(SqliteOpenMode.ReadOnly,token);
        string filter="s.ScanTaskId=(SELECT CompletedTaskId FROM OrphanResourceScan WHERE Id=1) AND r.Classification<>'Deleted'";
        if(!string.IsNullOrWhiteSpace(kind) && kind!="all") filter+=" AND r.Kind=$kind";
        if(!string.IsNullOrWhiteSpace(classification) && classification!="all") filter+=" AND s.Classification=$classification";
        await using var q=db.CreateCommand();
        q.Parameters.AddWithValue("$kind",kind??"all");q.Parameters.AddWithValue("$classification",classification??"all");
        q.CommandText=$"SELECT COUNT(*) FROM OrphanResourceScanItems s JOIN RetainedResources r ON r.Id=s.ResourceId WHERE {filter}";
        long total=Convert.ToInt64(await q.ExecuteScalarAsync(token));
        q.CommandText=$"SELECT r.Id,r.OriginalMovieId,r.Kind,r.Path,s.Size,s.Classification,s.Reason,s.IdentityTicket,r.MetadataJson FROM OrphanResourceScanItems s JOIN RetainedResources r ON r.Id=s.ResourceId WHERE {filter} ORDER BY r.Id LIMIT $limit OFFSET $offset";
        q.Parameters.AddWithValue("$limit",limit);q.Parameters.AddWithValue("$offset",offset);
        var items=new List<OrphanResourceItem>();
        await using var rows=await q.ExecuteReaderAsync(token);
        while(await rows.ReadAsync(token)) items.Add(ReadOrphan(rows));
        return new(items,total,limit,offset);
    }

    private static OrphanResourceItem ReadOrphan(SqliteDataReader r) => new(r.GetInt64(0),r.IsDBNull(1)?null:r.GetInt64(1),r.GetString(2),r.IsDBNull(3)?null:r.GetString(3),r.GetInt64(4),r.GetString(5),r.GetString(6),r.IsDBNull(7)?null:r.GetString(7),r.IsDBNull(8)?null:r.GetString(8));

    public async Task<SafeDeleteLaunchResult> StartOrphanScanAsync(CancellationToken token=default)
    {
        await using var db=await OpenAsync(SqliteOpenMode.ReadWrite,token);
        await using var tx=db.BeginTransaction(deferred:false);
        await using var q=db.CreateCommand();q.Transaction=tx;
        q.CommandText="SELECT COUNT(*) FROM Tasks WHERE TaskType='OrphanResourceScan' AND Status IN ('Pending','Running','Paused')";
        if(Convert.ToInt64(await q.ExecuteScalarAsync(token))>0) throw new InvalidOperationException("已有资源扫描任务，请查看任务中心。");
        q.CommandText="INSERT INTO Tasks(TaskType,Status,Stage,Progress,TotalItems,CompletedItems,PayloadJson,CreatedAt,UpdatedAt) VALUES('OrphanResourceScan','Pending','Pending',0,0,0,$payload,$at,$at); SELECT last_insert_rowid()";
        q.Parameters.AddWithValue("$payload",JsonSerializer.Serialize(new OrphanTaskPayload("orphan-scan",[])));q.Parameters.AddWithValue("$at",Now());
        long id=Convert.ToInt64(await q.ExecuteScalarAsync(token));
        q.CommandText="UPDATE OrphanResourceScan SET Status='Pending',LastTaskId=$id,IsStale=1 WHERE Id=1";q.Parameters.AddWithValue("$id",id);
        await q.ExecuteNonQueryAsync(token);await tx.CommitAsync(token);
        return new(id,"Pending",0,"孤立资源扫描已受理，首页读取快照，不自动全盘扫描。");
    }

    public async Task<OrphanCleanPreview> PreviewOrphanCleanAsync(OrphanCleanCommand command,CancellationToken token=default)
    {
        long[] ids=command.ResourceIds.Distinct().Where(id=>id>0).ToArray();
        if(ids.Length is 0 or >500) throw new ArgumentException("请选择 1 到 500 项已确认孤立资源。");
        var summary=await OrphanSummaryAsync(token);
        if(summary.CompletedAt is null) throw new InvalidOperationException("扫描结果需要更新，请先完成一次资源扫描。");
        var plans=new List<OrphanResourceItem>();
        await using var db=await OpenAsync(SqliteOpenMode.ReadOnly,token);
        foreach(long id in ids) {
            await using var q=db.CreateCommand();q.CommandText="SELECT r.Id,r.OriginalMovieId,r.Kind,r.Path,s.Size,s.Classification,s.Reason,s.IdentityTicket,r.MetadataJson FROM RetainedResources r JOIN OrphanResourceScanItems s ON s.ResourceId=r.Id WHERE r.Id=$id AND s.ScanTaskId=(SELECT CompletedTaskId FROM OrphanResourceScan WHERE Id=1) AND r.Classification<>'Deleted'";q.Parameters.AddWithValue("$id",id);
            await using var rows=await q.ExecuteReaderAsync(token);
            if(!await rows.ReadAsync(token)) throw new InvalidOperationException("资源结果已改变，请重新扫描。");
            var item=ReadOrphan(rows);
            if(item.Classification!="Confirmed") throw new InvalidOperationException("可能孤立或无法确认归属的资源不能自动清理。");
            plans.Add(item);
        }
        foreach(var stale in orphanGrants.Where(p=>p.Value.Expires<DateTimeOffset.UtcNow).ToArray()) orphanGrants.TryRemove(stale.Key,out _);
        if(orphanGrants.Count>=100) throw new InvalidOperationException("资源确认过多，请稍后重试。");
        string nonce=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        orphanGrants[nonce]=(DateTimeOffset.UtcNow.AddMinutes(15),plans.ToArray());
        return new(nonce,plans.Sum(p=>p.Size),plans);
    }

    public async Task<SafeDeleteLaunchResult> ExecuteOrphanCleanAsync(OrphanCleanConfirm confirm,CancellationToken token=default)
    {
        if(!orphanGrants.TryRemove(confirm.ConfirmationToken,out var grant) || grant.Expires<DateTimeOffset.UtcNow || grant.Items.Length!=confirm.ConfirmCount) throw new UnauthorizedAccessException("清理确认已过期或数量不匹配。");
        await using var db=await OpenAsync(SqliteOpenMode.ReadWrite,token);
        await using var q=db.CreateCommand();q.CommandText="INSERT INTO Tasks(TaskType,Status,Stage,Progress,TotalItems,CompletedItems,PayloadJson,CreatedAt,UpdatedAt) VALUES('DeleteResources','Pending','Pending',0,$total,0,$payload,$at,$at);SELECT last_insert_rowid()";
        q.Parameters.AddWithValue("$total",grant.Items.Length);q.Parameters.AddWithValue("$payload",JsonSerializer.Serialize(new OrphanTaskPayload("orphan-clean",grant.Items)));q.Parameters.AddWithValue("$at",Now());
        long id=Convert.ToInt64(await q.ExecuteScalarAsync(token));return new(id,"Pending",grant.Items.Length,"资源清理任务已持久化受理，结果请看任务中心。");
    }

    private async Task<bool> RunResourceTaskAsync(long taskId,CancellationToken token)
    {
        string json;
        await using(var db=await OpenAsync(SqliteOpenMode.ReadOnly,token)) json=(await ScalarTextAsync(db,"SELECT PayloadJson FROM Tasks WHERE Id=$id",token,("$id",taskId)))??"{}";
        using var document=JsonDocument.Parse(json);
        if(!document.RootElement.TryGetProperty("Mode",out var mode) || mode.GetString() is not ("orphan-scan" or "orphan-clean")) return false;
        try {
            if(mode.GetString()=="orphan-scan") await RunOrphanScanAsync(taskId,token);
            else await RunOrphanCleanupAsync(taskId,JsonSerializer.Deserialize<OrphanTaskPayload>(json)!,token);
        } catch(Exception error) {
            await using var db=await OpenAsync(SqliteOpenMode.ReadWrite);
            string? previous=await ScalarTextAsync(db,"SELECT Status FROM Tasks WHERE Id=$id",default,("$id",taskId));
            string status=error is OperationCanceledException?(previous=="Cancelled"?"Cancelled":"Pending"):"Failed";
            await ExecuteAsync(db,"UPDATE Tasks SET Status=$status,Stage=$status,ErrorMessage=$error,UpdatedAt=$at WHERE Id=$id",default,("$status",status),("$error",error.Message),("$at",Now()),("$id",taskId));
            if(mode.GetString()=="orphan-scan") await ExecuteAsync(db,"UPDATE OrphanResourceScan SET Status=$status,IsStale=1 WHERE Id=1",default,("$status",status));
        }
        return true;
    }
}
