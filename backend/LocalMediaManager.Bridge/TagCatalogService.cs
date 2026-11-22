using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record TagCategoryCommand(string Name);
public sealed record TagCategoryMoveCommand(string Direction);
public sealed record TagCategoryOrderCommand(int SortOrder);
public sealed record TagCategoryDeleteCommand(bool Confirm = false);
public sealed record TagCategoryDto(long Id, string Name, int SortOrder, bool IsSystem, IReadOnlyList<TagOptionDto> Tags);
public sealed record TagOptionDto(long Id, string Name, long MovieCount, bool IsRating, long CategoryId);
public sealed record TagCategoryAssignmentCommand(long CategoryId);
public sealed record TagMergeCommand(IReadOnlyList<long> SourceTagIds, string TargetName, long CategoryId);
public sealed record TagMergeMutationResult(bool Changed, long AuditId, string Message, long TargetId, long MovieCount);

public sealed class TagCatalogService(string databasePath)
{
    private static readonly string[] RatingNames = ["五星", "四星", "三星", "二星", "一星"];
    private static string Now() => DateTimeOffset.UtcNow.ToString("O");
    private static string Normalize(string value) => value.Trim().ToLowerInvariant();
    private const string UserTagPredicate = "Source IN ('User','LegacyLabel') AND Name NOT IN ('已收藏','我的收藏','新加入')";

    public async Task<IReadOnlyList<TagSuggestionDto>> ReadSuggestionsAsync(long movieId)
    {
        // Recommendations never update associations or the daily management-order cache.
        await using var connection = await OpenAsync(SqliteOpenMode.ReadOnly);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            WITH Related(MovieId,Reason) AS (
                SELECT DISTINCT peer.MovieId,'同演员' FROM MovieActors own JOIN MovieActors peer ON peer.ActorId=own.ActorId WHERE own.MovieId=$movie AND peer.MovieId<>$movie
                UNION SELECT DISTINCT peer.MovieId,'同系列' FROM MovieSeries own JOIN MovieSeries peer ON peer.SeriesId=own.SeriesId WHERE own.MovieId=$movie AND peer.MovieId<>$movie
                UNION SELECT DISTINCT peer.MovieId,'相同刮削标签' FROM MovieGenres own JOIN MovieGenres peer ON peer.GenreId=own.GenreId WHERE own.MovieId=$movie AND peer.MovieId<>$movie
            ), Totals AS (
                SELECT Reason,COUNT(DISTINCT MovieId) AS Total FROM Related GROUP BY Reason
            ), Qualified AS (
                SELECT mt.TagId,r.Reason FROM Related r
                JOIN MovieTags mt ON mt.MovieId=r.MovieId
                JOIN Tags t ON t.Id=mt.TagId
                JOIN Totals total ON total.Reason=r.Reason
                WHERE t.Source IN ('User','LegacyLabel')
                  AND t.Name NOT IN ('已收藏','我的收藏','新加入','五星','四星','三星','二星','一星')
                GROUP BY mt.TagId,r.Reason,total.Total
                HAVING COUNT(DISTINCT r.MovieId)>=2 AND COUNT(DISTINCT r.MovieId)*2>=total.Total
            ), Evidence AS (
                SELECT DISTINCT q.TagId,r.MovieId,r.Reason FROM Qualified q
                JOIN Related r ON r.Reason=q.Reason
                JOIN MovieTags mt ON mt.MovieId=r.MovieId AND mt.TagId=q.TagId
            )
            SELECT t.Id,t.Name,COUNT(DISTINCT e.MovieId),GROUP_CONCAT(DISTINCT e.Reason)
            FROM Evidence e JOIN Tags t ON t.Id=e.TagId
            GROUP BY t.Id,t.Name
            ORDER BY COUNT(DISTINCT e.MovieId) DESC,t.Name COLLATE NOCASE,t.Id LIMIT 30
            """;
        command.Parameters.AddWithValue("$movie", movieId);
        string[] reasonOrder = ["同演员", "同系列", "相同刮削标签"];
        var result = new List<TagSuggestionDto>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            string[] reasons = reader.GetString(3).Split(',');
            result.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetInt32(2),
                string.Join("、", reasonOrder.Where(reasons.Contains))));
        }
        return result;
    }

    public async Task<IReadOnlyList<TagCategoryDto>> ReadGroupsAsync()
    {
        string today = DateTimeOffset.Now.ToString("yyyy-MM-dd");
        bool needsRefresh;
        await using (var readCheck = await OpenAsync(SqliteOpenMode.ReadOnly))
        {
            long tagCount = await ScalarAsync(readCheck, null, $"SELECT COUNT(*) FROM Tags WHERE {UserTagPredicate} AND CategoryId IS NOT NULL");
            long cachedCount = await ScalarAsync(readCheck, null, $"SELECT COUNT(*) FROM TagSortCache c JOIN Tags t ON t.Id=c.TagId WHERE c.SortDate=$date AND {UserTagPredicate.Replace("Source", "t.Source").Replace("Name", "t.Name")} AND t.CategoryId IS NOT NULL", ("$date", today));
            needsRefresh = cachedCount < tagCount;
            if (!needsRefresh) return await ReadGroupsCoreAsync(readCheck, today);
        }
        await using (var writeConn = await OpenAsync(SqliteOpenMode.ReadWrite))
        {
            await ExecuteAsync(writeConn, null, """
                INSERT INTO TagSortCache(TagId,MovieCount,SortDate)
                SELECT t.Id,COUNT(mt.MovieId),$date FROM Tags t LEFT JOIN MovieTags mt ON mt.TagId=t.Id
                WHERE t.Source IN ('User','LegacyLabel') AND t.Name NOT IN ('已收藏','我的收藏','新加入') AND t.CategoryId IS NOT NULL GROUP BY t.Id
                ON CONFLICT(TagId) DO UPDATE SET MovieCount=excluded.MovieCount,SortDate=excluded.SortDate
                """, ("$date", today));
            return await ReadGroupsCoreAsync(writeConn, today);
        }
    }

    private static async Task<IReadOnlyList<TagCategoryDto>> ReadGroupsCoreAsync(SqliteConnection connection, string today)
    {
        var categories = new List<(long Id, string Name, int Sort, bool System)>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT Id,Name,SortOrder,IsSystem FROM TagCategories ORDER BY SortOrder,Id";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) categories.Add((reader.GetInt64(0), reader.GetString(1), reader.GetInt32(2), reader.GetInt64(3) == 1));
        }
        var tags = new Dictionary<long, List<TagOptionDto>>();
        foreach (var category in categories) tags[category.Id] = [];
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT t.Id,t.Name,t.CategoryId,COALESCE(c.MovieCount,0)
                FROM Tags t LEFT JOIN TagSortCache c ON c.TagId=t.Id AND c.SortDate=$date
                WHERE t.Source IN ('User','LegacyLabel') AND t.Name NOT IN ('已收藏','我的收藏','新加入') AND t.CategoryId IS NOT NULL
                GROUP BY t.Id,t.Name,t.CategoryId,c.MovieCount
                """;
            command.Parameters.AddWithValue("$date", today);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                long id = reader.GetInt64(0); string name = reader.GetString(1); long categoryId = reader.GetInt64(2);
                if (!tags.TryGetValue(categoryId, out var list)) continue;
                list.Add(new(id, name, reader.GetInt64(3), RatingNames.Contains(name, StringComparer.Ordinal), categoryId));
            }
        }
        return categories.Select(category => new TagCategoryDto(category.Id, category.Name, category.Sort, category.System,
            tags[category.Id].OrderBy(tag => tag.IsRating ? Array.IndexOf(RatingNames, tag.Name) : 99)
                .ThenByDescending(tag => tag.MovieCount).ThenBy(tag => tag.Name, StringComparer.Ordinal).ToArray())).ToArray();
    }

    public async Task<(long Id, MutationResult Result)> CreateCategoryAsync(TagCategoryCommand input)
    {
        string name = Validate(input.Name);
        await using var connection = await OpenAsync(); await using var tx = await connection.BeginTransactionAsync();
        long sort = await ScalarAsync(connection, tx, "SELECT COALESCE(MAX(SortOrder),-1)+1 FROM TagCategories");
        long id;
        try { id = await ScalarAsync(connection, tx, "INSERT INTO TagCategories(Name,NormalizedName,SortOrder,IsSystem,CreatedAt,UpdatedAt) VALUES($name,$normalized,$sort,0,$at,$at);SELECT last_insert_rowid();", ("$name", name), ("$normalized", Normalize(name)), ("$sort", sort), ("$at", Now())); }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19) { throw new InvalidOperationException("同名分类已存在。"); }
        await tx.CommitAsync(); return (id, new(true, 0, "分类已创建。"));
    }

    public async Task<MutationResult> UpdateCategoryAsync(long id, TagCategoryCommand input)
    {
        string name = Validate(input.Name); await using var connection = await OpenAsync(); await using var tx = await connection.BeginTransactionAsync();
        long system = await ScalarAsync(connection, tx, "SELECT IsSystem FROM TagCategories WHERE Id=$id", ("$id", id));
        if (system == 0 && await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM TagCategories WHERE Id=$id", ("$id", id)) == 0) throw new KeyNotFoundException("分类不存在。");
        if (system == 1) throw new InvalidOperationException("评分分类不能重命名。");
        try { await ExecuteAsync(connection, tx, "UPDATE TagCategories SET Name=$name,NormalizedName=$normalized,UpdatedAt=$at WHERE Id=$id", ("$name", name), ("$normalized", Normalize(name)), ("$at", Now()), ("$id", id)); }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19) { throw new InvalidOperationException("同名分类已存在。"); }
        await tx.CommitAsync(); return new(true, 0, "分类已更新。");
    }

    public async Task<MutationResult> MoveCategoryAsync(long id, TagCategoryMoveCommand input)
    {
        int delta = input.Direction.Equals("up", StringComparison.OrdinalIgnoreCase) ? -1 : 1;
        await using var connection = await OpenAsync(); await using var tx = await connection.BeginTransactionAsync();
        if (await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM TagCategories WHERE Id=$id", ("$id", id)) == 0) throw new KeyNotFoundException("分类不存在。");
        long system = await ScalarAsync(connection, tx, "SELECT IsSystem FROM TagCategories WHERE Id=$id", ("$id", id));
        if (system == 1) throw new InvalidOperationException("评分分类不能移动。");
        long current = await ScalarAsync(connection, tx, "SELECT SortOrder FROM TagCategories WHERE Id=$id", ("$id", id));
        long other = await ScalarAsync(connection, tx, delta < 0 ? "SELECT Id FROM TagCategories WHERE IsSystem=0 AND SortOrder < $sort ORDER BY SortOrder DESC LIMIT 1" : "SELECT Id FROM TagCategories WHERE IsSystem=0 AND SortOrder > $sort ORDER BY SortOrder LIMIT 1", ("$sort", current));
        if (other > 0) { long otherSort = await ScalarAsync(connection, tx, "SELECT SortOrder FROM TagCategories WHERE Id=$id", ("$id", other)); await ExecuteAsync(connection, tx, "UPDATE TagCategories SET SortOrder=$sort,UpdatedAt=$at WHERE Id=$id", ("$sort", otherSort), ("$at", Now()), ("$id", id)); await ExecuteAsync(connection, tx, "UPDATE TagCategories SET SortOrder=$sort,UpdatedAt=$at WHERE Id=$id", ("$sort", current), ("$at", Now()), ("$id", other)); }
        await tx.CommitAsync(); return new(other > 0, 0, other > 0 ? "分类顺序已更新。" : "分类已在边界位置。");
    }

    public async Task<MutationResult> ReorderCategoryAsync(long id, TagCategoryOrderCommand input)
    {
        await using var connection = await OpenAsync(); await using var tx = await connection.BeginTransactionAsync();
        if (await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM TagCategories WHERE Id=$id", ("$id", id)) == 0) throw new KeyNotFoundException("分类不存在。");
        long system = await ScalarAsync(connection, tx, "SELECT IsSystem FROM TagCategories WHERE Id=$id", ("$id", id));
        if (system == 1) throw new InvalidOperationException("评分分类不能移动。");
        long count = await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM TagCategories WHERE IsSystem=0");
        int target = Math.Clamp(input.SortOrder, 0, Math.Max(0, (int)count - 1));
        long current = await ScalarAsync(connection, tx, "SELECT SortOrder FROM TagCategories WHERE Id=$id", ("$id", id));
        long baseSort = await ScalarAsync(connection, tx, "SELECT COALESCE(MAX(SortOrder),-1)+1 FROM TagCategories WHERE IsSystem=1");
        var ids = new List<long>();
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = (SqliteTransaction)tx;
            command.CommandText = "SELECT Id FROM TagCategories WHERE IsSystem=0 ORDER BY SortOrder,Id";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) ids.Add(reader.GetInt64(0));
        }
        ids.Remove(id); target = Math.Min(target, ids.Count); ids.Insert(target, id);
        for (int index = 0; index < ids.Count; index++) await ExecuteAsync(connection, tx, "UPDATE TagCategories SET SortOrder=$sort,UpdatedAt=$at WHERE Id=$id", ("$sort", baseSort + index), ("$at", Now()), ("$id", ids[index]));
        await tx.CommitAsync(); return new(current != target, 0, current == target ? "分类顺序未改变。" : "分类顺序已更新。");
    }

    public async Task<MutationResult> DeleteCategoryAsync(long id, TagCategoryDeleteCommand input)
    {
        await using var connection = await OpenAsync(); await using var tx = await connection.BeginTransactionAsync();
        long system = await ScalarAsync(connection, tx, "SELECT IsSystem FROM TagCategories WHERE Id=$id", ("$id", id));
        if (system == 1) throw new InvalidOperationException("评分分类不能删除。");
        if (await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM TagCategories WHERE Id=$id", ("$id", id)) == 0) throw new KeyNotFoundException("分类不存在。");
        long count = await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM Tags WHERE CategoryId=$id", ("$id", id));
        if (count > 0) throw new InvalidOperationException($"分类仍包含 {count} 个标签，请先移动或合并标签。");
        await ExecuteAsync(connection, tx, "DELETE FROM TagCategories WHERE Id=$id", ("$id", id)); await tx.CommitAsync(); return new(true, 0, "分类已删除。");
    }

    public async Task<MutationResult> AssignTagAsync(long tagId, TagCategoryAssignmentCommand input)
    {
        await using var connection = await OpenAsync(); await using var tx = await connection.BeginTransactionAsync();
        if (await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM Tags WHERE Id=$id AND Source IN ('User','LegacyLabel') AND Name NOT IN ('已收藏','我的收藏','新加入')", ("$id", tagId)) == 0) throw new InvalidOperationException("系统标签不能移动。");
        if (await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM TagCategories WHERE Id=$id", ("$id", input.CategoryId)) == 0) throw new KeyNotFoundException("分类不存在。");
        string name = await ScalarStringAsync(connection, tx, "SELECT Name FROM Tags WHERE Id=$id", ("$id", tagId));
        if (RatingNames.Contains(name, StringComparer.Ordinal)) throw new InvalidOperationException("评分标签不能移动。");
        await ExecuteAsync(connection, tx, "UPDATE Tags SET CategoryId=$category,UpdatedAt=$at WHERE Id=$id", ("$category", input.CategoryId), ("$at", Now()), ("$id", tagId)); await tx.CommitAsync(); return new(true, 0, "标签分类已更新。");
    }

    public async Task<TagMergeMutationResult> MergeAsync(TagMergeCommand input)
    {
        long[] sources = input.SourceTagIds.Distinct().Where(id => id > 0).ToArray(); if (sources.Length < 2) throw new ArgumentException("至少选择两个普通标签合并。");
        string name = Validate(input.TargetName); await using var connection = await OpenAsync(); await using var tx = await connection.BeginTransactionAsync();
        if (await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM TagCategories WHERE Id=$id AND IsSystem=0", ("$id", input.CategoryId)) == 0) throw new InvalidOperationException("合并目标必须是可管理的普通分类。");
        foreach (long id in sources)
        {
            long isOrdinary = await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM Tags WHERE Id=$id AND Source IN ('User','LegacyLabel') AND Name NOT IN ('已收藏','我的收藏','新加入')", ("$id", id));
            if (isOrdinary == 0) throw new InvalidOperationException("只能合并普通自定义标签。");
            string sourceName = await ScalarStringAsync(connection, tx, "SELECT Name FROM Tags WHERE Id=$id", ("$id", id));
            if (RatingNames.Contains(sourceName, StringComparer.Ordinal)) throw new InvalidOperationException("评分标签不能合并。");
        }
        long target = await ScalarAsync(connection, tx, "SELECT Id FROM Tags WHERE NormalizedName=$name", ("$name", Normalize(name)));
        if (target == 0) target = await ScalarAsync(connection, tx, "INSERT INTO Tags(Name,NormalizedName,Source,CategoryId,CreatedAt,UpdatedAt) VALUES($name,$normalized,'User',$category,$at,$at);SELECT last_insert_rowid();", ("$name", name), ("$normalized", Normalize(name)), ("$category", input.CategoryId), ("$at", Now()));
        else
        {
            if (await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM Tags WHERE Id=$id AND Source IN ('User','LegacyLabel') AND Name NOT IN ('已收藏','我的收藏','新加入','五星','四星','三星','二星','一星')", ("$id", target)) == 0) throw new InvalidOperationException("不能将合并结果覆盖到受保护的系统标签。");
            await ExecuteAsync(connection, tx, "UPDATE Tags SET CategoryId=$category,UpdatedAt=$at WHERE Id=$id", ("$category", input.CategoryId), ("$at", Now()), ("$id", target));
        }
        foreach (long source in sources)
        {
            await ExecuteAsync(connection, tx, "INSERT OR IGNORE INTO MovieTags(MovieId,TagId,CreatedAt) SELECT MovieId,$target,$at FROM MovieTags WHERE TagId=$source", ("$target", target), ("$source", source), ("$at", Now()));
            if (source != target) await ExecuteAsync(connection, tx, "DELETE FROM Tags WHERE Id=$id", ("$id", source));
        }
        long movieCount = await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM MovieTags WHERE TagId=$id", ("$id", target));
        await ExecuteAsync(connection, tx, "DELETE FROM TagSortCache WHERE TagId=$target", ("$target", target));
        foreach (long source in sources)
            await ExecuteAsync(connection, tx, "DELETE FROM TagSortCache WHERE TagId=$source", ("$source", source));
        await tx.CommitAsync(); return new(true, 0, "标签已合并，重复关系已去重。", target, movieCount);
    }

    private async Task<SqliteConnection> OpenAsync(SqliteOpenMode mode = SqliteOpenMode.ReadWrite)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = mode, Cache = SqliteCacheMode.Private }.ToString());
        await c.OpenAsync();
        await SqlitePriority.ConfigureForegroundConnectionAsync(c, mode);
        return c;
    }
    private static string Validate(string? value) { string result = value?.Trim() ?? ""; if (result.Length is < 1 or > 100) throw new ArgumentException("分类或标签名称不能为空且不能超过 100 个字符。"); return result; }
    private static async Task<long> ScalarAsync(SqliteConnection c, System.Data.Common.DbTransaction? tx, string sql, params (string Name, object? Value)[] args) { await using var cmd = c.CreateCommand(); cmd.Transaction = (SqliteTransaction?)tx; cmd.CommandText = sql; foreach (var a in args) cmd.Parameters.AddWithValue(a.Name, a.Value ?? DBNull.Value); return Convert.ToInt64(await cmd.ExecuteScalarAsync() ?? 0); }
    private static async Task<string> ScalarStringAsync(SqliteConnection c, System.Data.Common.DbTransaction? tx, string sql, params (string Name, object? Value)[] args) { await using var cmd = c.CreateCommand(); cmd.Transaction = (SqliteTransaction?)tx; cmd.CommandText = sql; foreach (var a in args) cmd.Parameters.AddWithValue(a.Name, a.Value ?? DBNull.Value); return Convert.ToString(await cmd.ExecuteScalarAsync()) ?? ""; }
    private static async Task ExecuteAsync(SqliteConnection c, System.Data.Common.DbTransaction? tx, string sql, params (string Name, object? Value)[] args) { await using var cmd = c.CreateCommand(); cmd.Transaction = (SqliteTransaction?)tx; cmd.CommandText = sql; foreach (var a in args) cmd.Parameters.AddWithValue(a.Name, a.Value ?? DBNull.Value); await cmd.ExecuteNonQueryAsync(); }
}
