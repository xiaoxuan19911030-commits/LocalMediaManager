using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record ActorCategoryCommand(string Name);
public sealed record ActorCategoryOrderCommand(int SortOrder);
public sealed record ActorCategoryAssignmentCommand(long CategoryId);
public sealed record CustomActorCreateCommand(
    string Name,
    string? Alias = null,
    int? Gender = null,
    string? BirthDate = null,
    string? Description = null,
    long? CategoryId = null,
    IReadOnlyList<long>? LinkMovieIds = null);
public sealed record CustomActorOptionDto(long Id, string Name, string? Alias, long MovieCount, long CategoryId, string? ImageUrl);
public sealed record ActorCategoryDto(long Id, string Name, int SortOrder, bool IsSystem, IReadOnlyList<CustomActorOptionDto> Actors);
public sealed record ActorMergeCommand(IReadOnlyList<long> SourceActorIds, string TargetName, long CategoryId);
public sealed record ActorMergeMutationResult(bool Changed, long AuditId, string Message, long TargetId, long MovieCount);
public sealed record ActorRecommendationDto(
    string Name,
    string Source,
    string SourceLabel,
    string SuggestedCategory,
    long MovieCount,
    IReadOnlyList<long> MovieIds,
    IReadOnlyList<string> SampleTitles,
    long? ExistingActorId = null,
    bool AlreadyLinked = false);
public sealed record ActorRecommendationAdoptItem(
    string Name,
    string? Alias,
    long CategoryId,
    bool LinkMatchedMovies,
    IReadOnlyList<long>? MovieIds = null);
public sealed record ActorRecommendationAdoptCommand(IReadOnlyList<ActorRecommendationAdoptItem> Items);
public sealed record ActorRecommendationIgnoreCommand(IReadOnlyList<string> Names);
public sealed record ActorRecommendationAdoptResult(int CreatedCount, int PromotedCount, int LinkedRelations, string Message);

public sealed class ActorCatalogService(string databasePath)
{
    private const string IgnoredRecommendationsKey = "actor.recommendations.ignored";
    private readonly ConcurrentDictionary<string, PreviewGrant> deleteGrants = new(StringComparer.Ordinal);
    private static string Now() => DateTimeOffset.UtcNow.ToString("O");
    private static string Normalize(string value) => value.Trim().ToLowerInvariant();

    public async Task<IReadOnlyList<ActorCategoryDto>> ReadGroupsAsync(string bridgeUrl = "")
    {
        await using var connection = await OpenAsync(SqliteOpenMode.ReadOnly);
        if (!await SqlitePriority.TableExistsAsync(connection, "ActorCategories"))
            return [];

        var categories = new List<(long Id, string Name, int Sort, bool System)>();
        await using (var command = connection.CreateCommand()) {
            command.CommandText = "SELECT Id,Name,SortOrder,IsSystem FROM ActorCategories ORDER BY SortOrder,Id";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                categories.Add((reader.GetInt64(0), reader.GetString(1), reader.GetInt32(2), reader.GetInt64(3) == 1));
        }

        if (categories.Count == 0) return [];
        long fallbackCategoryId = categories.FirstOrDefault(c => c.Name == "其他").Id;
        if (fallbackCategoryId == 0) fallbackCategoryId = categories[^1].Id;

        var actorsByCategory = new Dictionary<long, List<CustomActorOptionDto>>();
        foreach (var category in categories) actorsByCategory[category.Id] = [];

        bool hasImageAssets = await SqlitePriority.TableExistsAsync(connection, "ImageAssets");
        string prefix = string.IsNullOrWhiteSpace(bridgeUrl) ? string.Empty : bridgeUrl.TrimEnd('/');
        await using (var command = connection.CreateCommand()) {
            command.CommandText = """
                SELECT a.Id, a.Name, a.Alias, a.CategoryId, COUNT(DISTINCT ma.MovieId) AS MovieCount
                  FROM Actors a
                  LEFT JOIN MovieActors ma ON ma.ActorId=a.Id
                 WHERE a.Id>0 AND a.Source='User'
                 GROUP BY a.Id, a.Name, a.Alias, a.CategoryId
                """;
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) {
                long id = reader.GetInt64(0);
                string name = reader.GetString(1);
                string? alias = reader.IsDBNull(2) ? null : reader.GetString(2);
                long categoryId = reader.IsDBNull(3) ? fallbackCategoryId : reader.GetInt64(3);
                long movieCount = reader.GetInt64(4);
                if (!actorsByCategory.TryGetValue(categoryId, out var list))
                    list = actorsByCategory[fallbackCategoryId];
                string? imageUrl = hasImageAssets || !string.IsNullOrEmpty(prefix)
                    ? $"{prefix}/api/actors/{id}/image?variant=thumbnail"
                    : null;
                list.Add(new(id, name, alias, movieCount, categoryId, imageUrl));
            }
        }

        return categories.Select(category => new ActorCategoryDto(
            category.Id,
            category.Name,
            category.Sort,
            category.System,
            actorsByCategory[category.Id]
                .OrderByDescending(actor => actor.MovieCount)
                .ThenBy(actor => actor.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray())).ToArray();
    }

    public async Task<(long Id, MutationResult Result)> CreateCategoryAsync(ActorCategoryCommand input)
    {
        string name = ValidateName(input.Name, "分类");
        await using var connection = await OpenAsync();
        await EnsureSchemaReadyAsync(connection);
        await using var tx = await connection.BeginTransactionAsync();
        long sort = await ScalarAsync(connection, tx, "SELECT COALESCE(MAX(SortOrder),-1)+1 FROM ActorCategories");
        long id;
        try {
            id = await ScalarAsync(connection, tx,
                "INSERT INTO ActorCategories(Name,NormalizedName,SortOrder,IsSystem,CreatedAt,UpdatedAt) VALUES($name,$normalized,$sort,0,$at,$at);SELECT last_insert_rowid();",
                ("$name", name), ("$normalized", Normalize(name)), ("$sort", sort), ("$at", Now()));
        } catch (SqliteException ex) when (ex.SqliteErrorCode == 19) {
            throw new InvalidOperationException("同名演员分类已存在。");
        }
        await tx.CommitAsync();
        return (id, new(true, 0, "演员分类已创建。"));
    }

    public async Task<MutationResult> UpdateCategoryAsync(long id, ActorCategoryCommand input)
    {
        string name = ValidateName(input.Name, "分类");
        await using var connection = await OpenAsync();
        await EnsureSchemaReadyAsync(connection);
        await using var tx = await connection.BeginTransactionAsync();
        if (await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM ActorCategories WHERE Id=$id", ("$id", id)) == 0)
            throw new KeyNotFoundException("演员分类不存在。");
        try {
            await ExecuteAsync(connection, tx,
                "UPDATE ActorCategories SET Name=$name,NormalizedName=$normalized,UpdatedAt=$at WHERE Id=$id",
                ("$name", name), ("$normalized", Normalize(name)), ("$at", Now()), ("$id", id));
        } catch (SqliteException ex) when (ex.SqliteErrorCode == 19) {
            throw new InvalidOperationException("同名演员分类已存在。");
        }
        await tx.CommitAsync();
        return new(true, 0, "演员分类已更新。");
    }

    public async Task<MutationResult> ReorderCategoryAsync(long id, ActorCategoryOrderCommand input)
    {
        await using var connection = await OpenAsync();
        await EnsureSchemaReadyAsync(connection);
        await using var tx = await connection.BeginTransactionAsync();
        if (await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM ActorCategories WHERE Id=$id", ("$id", id)) == 0)
            throw new KeyNotFoundException("演员分类不存在。");
        var ids = new List<long>();
        await using (var command = connection.CreateCommand()) {
            command.Transaction = (SqliteTransaction)tx;
            command.CommandText = "SELECT Id FROM ActorCategories ORDER BY SortOrder,Id";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) ids.Add(reader.GetInt64(0));
        }
        int current = ids.IndexOf(id);
        int target = Math.Clamp(input.SortOrder, 0, Math.Max(0, ids.Count - 1));
        ids.Remove(id);
        ids.Insert(target, id);
        for (int index = 0; index < ids.Count; index++)
            await ExecuteAsync(connection, tx, "UPDATE ActorCategories SET SortOrder=$sort,UpdatedAt=$at WHERE Id=$id",
                ("$sort", index), ("$at", Now()), ("$id", ids[index]));
        await tx.CommitAsync();
        return new(current != target, 0, current == target ? "分类顺序未改变。" : "分类顺序已更新。");
    }

    public async Task<MutationResult> DeleteCategoryAsync(long id)
    {
        await using var connection = await OpenAsync();
        await EnsureSchemaReadyAsync(connection);
        await using var tx = await connection.BeginTransactionAsync();
        if (await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM ActorCategories WHERE Id=$id", ("$id", id)) == 0)
            throw new KeyNotFoundException("演员分类不存在。");
        long count = await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM Actors WHERE CategoryId=$id", ("$id", id));
        if (count > 0)
            throw new InvalidOperationException($"该分类仍包含 {count} 位演员，请先移动或合并演员后再删除。");
        await ExecuteAsync(connection, tx, "DELETE FROM ActorCategories WHERE Id=$id", ("$id", id));
        await tx.CommitAsync();
        return new(true, 0, "演员分类已删除。");
    }

    public async Task<(long Id, bool Promoted, int LinkedMovies, MutationResult Result)> CreateCustomActorAsync(CustomActorCreateCommand input)
    {
        string name = ValidateName(input.Name, "演员");
        string normalized = Normalize(name);
        string? alias = string.IsNullOrWhiteSpace(input.Alias) ? null : input.Alias.Trim();
        string? birthDate = string.IsNullOrWhiteSpace(input.BirthDate) ? null : input.BirthDate.Trim();
        string? description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
        long[] movieIds = (input.LinkMovieIds ?? []).Where(id => id > 0).Distinct().ToArray();

        await using var connection = await OpenAsync();
        await EnsureSchemaReadyAsync(connection);
        await using var tx = await connection.BeginTransactionAsync();
        long categoryId = await ResolveCategoryIdAsync(connection, (SqliteTransaction)tx, input.CategoryId);

        (long existingId, string? existingSource, string? existingAlias) = await FindActorByNormalizedNameAsync(connection, (SqliteTransaction)tx, normalized);
        string now = Now();
        long actorId;
        bool promoted = false;
        long auditId;
        if (existingId > 0) {
            if (string.Equals(existingSource, "User", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("同名自定义演员已存在。");

            promoted = true;
            string? mergedAlias = MergeAliasStrings(existingAlias, alias);
            await ExecuteAsync(connection, tx, """
                UPDATE Actors
                   SET Source='User',
                       CategoryId=$category,
                       Alias=COALESCE($alias, Alias),
                       Gender=COALESCE($gender, Gender),
                       BirthDate=COALESCE($birth, BirthDate),
                       Description=COALESCE($desc, Description),
                       UpdatedAt=$at
                 WHERE Id=$id
                """, ("$category", categoryId), ("$alias", mergedAlias), ("$gender", input.Gender),
                ("$birth", birthDate), ("$desc", description), ("$at", now), ("$id", existingId));
            actorId = existingId;
            auditId = await AuditAsync(connection, tx, "ActorPromoteCustom", "Actor", actorId,
                new { Source = existingSource, Alias = existingAlias },
                new { Name = name, CategoryId = categoryId, Alias = mergedAlias });
        } else {
            actorId = await ScalarAsync(connection, tx, """
                INSERT INTO Actors(Name,NormalizedName,SortName,Alias,Gender,BirthDate,Description,ExternalId,LegacySource,LegacyId,Source,CategoryId,CreatedAt,UpdatedAt)
                VALUES($name,$normalized,$name,$alias,$gender,$birth,$desc,NULL,'User',NULL,'User',$category,$at,$at);
                SELECT last_insert_rowid();
                """, ("$name", name), ("$normalized", normalized), ("$alias", alias), ("$gender", input.Gender),
                ("$birth", birthDate), ("$desc", description), ("$category", categoryId), ("$at", now));
            auditId = await AuditAsync(connection, tx, "ActorCreate", "Actor", actorId, null,
                new { Id = actorId, Name = name, Alias = alias, CategoryId = categoryId });
        }

        int linked = await LinkMoviesToActorAsync(connection, (SqliteTransaction)tx, actorId, movieIds, now);
        await tx.CommitAsync();
        LibraryCacheVersion.BumpMetadata(databasePath);
        string msg = promoted ? $"已将「{name}」纳入自定义演员分类。" : "自定义演员已创建。";
        if (linked > 0) msg += $" 并关联 {linked} 部影片。";
        return (actorId, promoted, linked, new(true, auditId, msg));
    }

    public async Task<MutationResult> AssignCategoryAsync(long actorId, ActorCategoryAssignmentCommand input)
    {
        await using var connection = await OpenAsync();
        await EnsureSchemaReadyAsync(connection);
        await using var tx = await connection.BeginTransactionAsync();
        if (await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM Actors WHERE Id=$id AND Id>0", ("$id", actorId)) == 0)
            throw new KeyNotFoundException("演员不存在。");
        if (await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM ActorCategories WHERE Id=$id", ("$id", input.CategoryId)) == 0)
            throw new KeyNotFoundException("演员分类不存在。");
        await ExecuteAsync(connection, tx,
            "UPDATE Actors SET CategoryId=$category, Source='User', UpdatedAt=$at WHERE Id=$id",
            ("$category", input.CategoryId), ("$at", Now()), ("$id", actorId));
        long audit = await AuditAsync(connection, tx, "ActorCategoryAssign", "Actor", actorId, null, new { input.CategoryId });
        await tx.CommitAsync();
        LibraryCacheVersion.BumpMetadata(databasePath);
        return new(true, audit, "演员分类已更新。");
    }

    public async Task<ActorMergeMutationResult> MergeAsync(ActorMergeCommand input)
    {
        long[] sources = input.SourceActorIds.Distinct().Where(id => id > 0).ToArray();
        if (sources.Length < 2)
            throw new ArgumentException("至少选择两位演员合并。");
        string name = ValidateName(input.TargetName, "演员");
        string normalized = Normalize(name);

        await using var connection = await OpenAsync();
        await EnsureSchemaReadyAsync(connection);
        await using var tx = await connection.BeginTransactionAsync();
        if (await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM ActorCategories WHERE Id=$id", ("$id", input.CategoryId)) == 0)
            throw new KeyNotFoundException("合并目标分类不存在。");

        var sourceRows = new List<(long Id, string Name, string? Alias)>();
        foreach (long id in sources) {
            await using var cmd = connection.CreateCommand();
            cmd.Transaction = (SqliteTransaction)tx;
            cmd.CommandText = "SELECT Id, Name, Alias FROM Actors WHERE Id=$id AND Id>0";
            cmd.Parameters.AddWithValue("$id", id);
            await using var r = await cmd.ExecuteReaderAsync();
            if (!await r.ReadAsync())
                throw new KeyNotFoundException($"演员 {id} 不存在。");
            sourceRows.Add((r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2)));
        }

        string? mergedAliases = null;
        foreach (var row in sourceRows) {
            if (!string.Equals(row.Name, name, StringComparison.OrdinalIgnoreCase))
                mergedAliases = MergeAliasStrings(mergedAliases, row.Name);
            mergedAliases = MergeAliasStrings(mergedAliases, row.Alias);
        }

        string now = Now();
        long targetId = await ScalarAsync(connection, tx,
            "SELECT COALESCE(MAX(Id),0) FROM Actors WHERE Id>0 AND NormalizedName=$name",
            ("$name", normalized));
        if (targetId == 0) {
            targetId = await ScalarAsync(connection, tx, """
                INSERT INTO Actors(Name,NormalizedName,SortName,Alias,ExternalId,LegacySource,LegacyId,Source,CategoryId,CreatedAt,UpdatedAt)
                VALUES($name,$normalized,$name,$alias,NULL,'User',NULL,'User',$category,$at,$at);
                SELECT last_insert_rowid();
                """, ("$name", name), ("$normalized", normalized), ("$alias", mergedAliases),
                ("$category", input.CategoryId), ("$at", now));
        } else {
            string? targetAlias = await ScalarStringAsync(connection, tx, "SELECT COALESCE(Alias,'') FROM Actors WHERE Id=$id", ("$id", targetId));
            string? combinedAlias = MergeAliasStrings(targetAlias, mergedAliases);
            await ExecuteAsync(connection, tx,
                "UPDATE Actors SET Name=$name,NormalizedName=$normalized,Alias=$alias,Source='User',CategoryId=$category,UpdatedAt=$at WHERE Id=$id",
                ("$name", name), ("$normalized", normalized), ("$alias", combinedAlias), ("$category", input.CategoryId), ("$at", now), ("$id", targetId));
        }

        foreach (long sourceId in sources) {
            if (sourceId == targetId) continue;
            await ExecuteAsync(connection, tx, """
                INSERT OR IGNORE INTO MovieActors(MovieId, ActorId, RoleName, SortOrder)
                SELECT MovieId, $target, RoleName, SortOrder FROM MovieActors WHERE ActorId=$source
                """, ("$target", targetId), ("$source", sourceId));
            await ExecuteAsync(connection, tx, "DELETE FROM MovieActors WHERE ActorId=$source", ("$source", sourceId));
            await ExecuteAsync(connection, tx, "DELETE FROM Actors WHERE Id=$source", ("$source", sourceId));
        }

        long movieCount = await ScalarAsync(connection, tx, "SELECT COUNT(DISTINCT MovieId) FROM MovieActors WHERE ActorId=$id", ("$id", targetId));
        long audit = await AuditAsync(connection, tx, "ActorMerge", "Actor", targetId,
            new { SourceActorIds = sources, Names = sourceRows.Select(s => s.Name).ToArray() },
            new { TargetId = targetId, Name = name, Alias = mergedAliases, CategoryId = input.CategoryId });
        await tx.CommitAsync();
        LibraryCacheVersion.BumpMetadata(databasePath);
        return new(true, audit, $"已合并为「{name}」，保留 {movieCount} 部关联影片并汇总别名。", targetId, movieCount);
    }

    public async Task<ImpactPreview> PreviewDeleteAsync(long actorId)
    {
        await using var connection = await OpenAsync(SqliteOpenMode.ReadOnly);
        await EnsureSchemaReadyAsync(connection);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT Name, Source FROM Actors WHERE Id=$id AND Id>0";
        cmd.Parameters.AddWithValue("$id", actorId);
        await using var r = await cmd.ExecuteReaderAsync();
        if (!await r.ReadAsync()) throw new KeyNotFoundException("演员不存在。");
        string name = r.GetString(0);
        string source = r.IsDBNull(1) ? "Scraper" : r.GetString(1);
        await r.DisposeAsync();
        if (!string.Equals(source, "User", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("仅支持删除自定义演员，系统/刮削演员请保留。");
        long count = await ScalarAsync(connection, null, "SELECT COUNT(DISTINCT MovieId) FROM MovieActors WHERE ActorId=$id", ("$id", actorId));
        string token = GrantDelete(actorId);
        return new("DeleteCustomActor", actorId, name, count, token,
            count > 0 ? [$"该自定义演员当前关联 {count} 部影片，请先取消关联或合并后再删除。"] : []);
    }

    public async Task<MutationResult> DeleteAsync(long actorId, ConfirmCommand input)
    {
        ConsumeDelete(input.ConfirmationToken, actorId);
        await using var connection = await OpenAsync();
        await EnsureSchemaReadyAsync(connection);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT Name, Source FROM Actors WHERE Id=$id AND Id>0";
        cmd.Parameters.AddWithValue("$id", actorId);
        await using var r = await cmd.ExecuteReaderAsync();
        if (!await r.ReadAsync()) throw new KeyNotFoundException("演员不存在。");
        string name = r.GetString(0);
        string source = r.IsDBNull(1) ? "Scraper" : r.GetString(1);
        await r.DisposeAsync();
        if (!string.Equals(source, "User", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("仅支持删除自定义演员。");
        long relationCount = await ScalarAsync(connection, null, "SELECT COUNT(*) FROM MovieActors WHERE ActorId=$id", ("$id", actorId));
        if (relationCount > 0)
            throw new InvalidOperationException($"演员“{name}”仍关联 {relationCount} 部影片，请先移除关联或使用合并；不会强制删除。");

        await using var tx = await connection.BeginTransactionAsync();
        await ExecuteAsync(connection, tx, "DELETE FROM Actors WHERE Id=$id", ("$id", actorId));
        long audit = await AuditAsync(connection, tx, "CustomActorDelete", "Actor", actorId, new { Id = actorId, Name = name }, new { });
        await tx.CommitAsync();
        LibraryCacheVersion.BumpMetadata(databasePath);
        return new(true, audit, $"已删除自定义演员「{name}」。");
    }

    public async Task<IReadOnlyList<ActorRecommendationDto>> ReadRecommendationsAsync(long? movieId = null, int limit = 80)
    {
        limit = Math.Clamp(limit, 1, 200);
        await using var connection = await OpenAsync(SqliteOpenMode.ReadOnly);
        bool hasActorSource = await ColumnExistsAsync(connection, "Actors", "Source");
        HashSet<string> ignored = await ReadIgnoredAsync(connection);

        var knownNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var customActors = new List<CustomActorMatchInfo>();
        await using (var actorCmd = connection.CreateCommand()) {
            actorCmd.CommandText = hasActorSource
                ? "SELECT Id, Name, COALESCE(Alias,''), COALESCE(Source,'Scraper') FROM Actors WHERE Id>0"
                : "SELECT Id, Name, COALESCE(Alias,''), 'Scraper' FROM Actors WHERE Id>0";
            await using var r = await actorCmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) {
                long id = r.GetInt64(0);
                string name = r.GetString(1).Trim();
                string[] aliases = SplitAliases(r.GetString(2));
                bool isUser = string.Equals(r.GetString(3), "User", StringComparison.OrdinalIgnoreCase);
                if (!string.IsNullOrEmpty(name)) knownNames.Add(name);
                foreach (string alias in aliases) knownNames.Add(alias);
                if (isUser) customActors.Add(new(id, name, aliases, true));
            }
        }

        if (movieId.HasValue) {
            return await ReadSingleMovieRecommendationsAsync(connection, movieId.Value, knownNames, customActors, ignored, limit);
        }

        var foldersByLibrary = await LoadLibraryFoldersAsync(connection);
        bool hasIsFolder = await ColumnExistsAsync(connection, "Libraries", "IsFolder");
        bool hasLibType = await ColumnExistsAsync(connection, "Libraries", "LibraryType");
        string libTypeExpr = hasIsFolder
            ? (hasLibType ? "CASE WHEN COALESCE(l.IsFolder,0)=1 THEN 'Folder' ELSE COALESCE(l.LibraryType,'Standard') END" : "CASE WHEN COALESCE(l.IsFolder,0)=1 THEN 'Folder' ELSE 'Standard' END")
            : (hasLibType ? "COALESCE(l.LibraryType,'Standard')" : "'Standard'");

        // Global catalog scan across uncoded movies & Folder-type/Local library movies
        var buckets = new Dictionary<string, RecommendationBucket>(StringComparer.OrdinalIgnoreCase);
        await using (var movieCmd = connection.CreateCommand()) {
            movieCmd.CommandText = $"""
                SELECT m.Id, COALESCE(m.Title,''), COALESCE(m.Code,''), COALESCE(f.FilePath,''),
                       COALESCE(f.LibraryId,0), {libTypeExpr}
                  FROM Movies m
                  LEFT JOIN MediaFiles f ON f.MovieId=m.Id AND f.IsPrimary=1 AND f.MediaType='Video'
                  LEFT JOIN Libraries l ON l.Id=f.LibraryId
                 WHERE trim(COALESCE(m.Code,''))=''
                    OR {libTypeExpr} IN ('Folder','Local')
                """;
            await using var r = await movieCmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) {
                long mId = r.GetInt64(0);
                string title = r.GetString(1).Trim();
                string filePath = r.GetString(3);
                long libId = r.GetInt64(4);
                string libRoot = ResolveLibraryRootForFile(filePath, libId, foldersByLibrary);
                string libType = r.GetString(5);
                string stem = string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(filePath)
                    ? Path.GetFileNameWithoutExtension(filePath)
                    : title;

                string? folderCand = UncodedTitleCleaner.ExtractFolderCreator(filePath, libRoot, libType);
                if (!string.IsNullOrWhiteSpace(folderCand))
                    AddCandidate(buckets, knownNames, ignored, folderCand, "folder", mId, stem);

                var bracketCand = UncodedTitleCleaner.ExtractBracketedProtagonistCandidate(stem);
                if (bracketCand is not null)
                    AddCandidate(buckets, knownNames, ignored, bracketCand.Value.Candidate, "title_bracket", mId, stem);

                string? westernCand = UncodedTitleCleaner.ExtractWesternActorCandidate(stem);
                if (!string.IsNullOrWhiteSpace(westernCand))
                    AddCandidate(buckets, knownNames, ignored, westernCand, "western_pattern", mId, stem);
            }
        }

        return buckets.Values
            .OrderByDescending(b => b.MovieIds.Count)
            .ThenBy(b => SourcePriority(b.BestSource))
            .ThenBy(b => b.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .Select(b => new ActorRecommendationDto(
                b.DisplayName,
                b.BestSource,
                SourceLabel(b.BestSource),
                SuggestCategory(b.DisplayName),
                b.MovieIds.Count,
                b.MovieIds.Take(500).ToArray(),
                b.SampleTitles.ToArray()))
            .ToArray();
    }

    public async Task<ActorRecommendationAdoptResult> AdoptRecommendationsAsync(ActorRecommendationAdoptCommand input)
    {
        if (input.Items.Count == 0)
            throw new ArgumentException("至少选择一项推荐演员。");

        await using var connection = await OpenAsync();
        await EnsureSchemaReadyAsync(connection);
        await using var tx = await connection.BeginTransactionAsync();
        int created = 0, promoted = 0, linked = 0;
        string now = Now();

        foreach (ActorRecommendationAdoptItem item in input.Items) {
            string name = ValidateName(item.Name, "演员");
            string normalized = Normalize(name);
            string? alias = string.IsNullOrWhiteSpace(item.Alias) ? null : item.Alias.Trim();
            long categoryId = await ResolveCategoryIdAsync(connection, (SqliteTransaction)tx, item.CategoryId);

            (long existingId, string? existingSource, string? existingAlias) = await FindActorByNormalizedNameAsync(connection, (SqliteTransaction)tx, normalized);
            long actorId;
            if (existingId > 0) {
                actorId = existingId;
                string? mergedAlias = MergeAliasStrings(existingAlias, alias);
                await ExecuteAsync(connection, tx,
                    "UPDATE Actors SET Source='User', CategoryId=$category, Alias=COALESCE($alias, Alias), UpdatedAt=$at WHERE Id=$id",
                    ("$category", categoryId), ("$alias", mergedAlias), ("$at", now), ("$id", actorId));
                if (!string.Equals(existingSource, "User", StringComparison.OrdinalIgnoreCase))
                    promoted++;
            } else {
                actorId = await ScalarAsync(connection, tx, """
                    INSERT INTO Actors(Name,NormalizedName,SortName,Alias,ExternalId,LegacySource,LegacyId,Source,CategoryId,CreatedAt,UpdatedAt)
                    VALUES($name,$normalized,$name,$alias,NULL,'User',NULL,'User',$category,$at,$at);
                    SELECT last_insert_rowid();
                    """, ("$name", name), ("$normalized", normalized), ("$alias", alias), ("$category", categoryId), ("$at", now));
                created++;
            }

            if (item.LinkMatchedMovies && item.MovieIds is { Count: > 0 }) {
                linked += await LinkMoviesToActorAsync(connection, (SqliteTransaction)tx, actorId, item.MovieIds.Distinct().Where(id => id > 0), now);
            }
        }

        await tx.CommitAsync();
        LibraryCacheVersion.BumpMetadata(databasePath);
        return new(created, promoted, linked, $"已添加 {created + promoted} 位自定义演员，关联 {linked} 条影片关系。");
    }

    public async Task<MutationResult> IgnoreRecommendationsAsync(ActorRecommendationIgnoreCommand input)
    {
        string[] additions = input.Names.Select(n => n.Trim()).Where(n => n.Length > 0).ToArray();
        if (additions.Length == 0) return new(false, 0, "没有需要忽略的项。");
        await using var connection = await OpenAsync();
        HashSet<string> ignored = await ReadIgnoredAsync(connection);
        int added = 0;
        foreach (string name in additions) {
            if (ignored.Add(name)) added++;
        }
        if (added > 0)
            await WriteIgnoredAsync(connection, ignored);
        return new(added > 0, 0, added > 0 ? $"已忽略 {added} 项推荐。" : "推荐项已在忽略列表中。");
    }

    public async Task<MutationResult> ClearIgnoredRecommendationsAsync()
    {
        await using var connection = await OpenAsync();
        await ExecuteAsync(connection, null, "DELETE FROM AppSettings WHERE Key=$key", ("$key", IgnoredRecommendationsKey));
        return new(true, 0, "已恢复全部已忽略的演员推荐。");
    }

    private static async Task<IReadOnlyList<ActorRecommendationDto>> ReadSingleMovieRecommendationsAsync(
        SqliteConnection connection,
        long movieId,
        HashSet<string> knownNames,
        List<CustomActorMatchInfo> customActors,
        HashSet<string> ignored,
        int limit)
    {
        string title = string.Empty;
        string filePath = string.Empty;
        long libId = 0;
        string libType = "Standard";
        var foldersByLibrary = await LoadLibraryFoldersAsync(connection);
        bool hasIsFolder = await ColumnExistsAsync(connection, "Libraries", "IsFolder");
        bool hasLibType = await ColumnExistsAsync(connection, "Libraries", "LibraryType");
        string libTypeExpr = hasIsFolder
            ? (hasLibType ? "CASE WHEN COALESCE(l.IsFolder,0)=1 THEN 'Folder' ELSE COALESCE(l.LibraryType,'Standard') END" : "CASE WHEN COALESCE(l.IsFolder,0)=1 THEN 'Folder' ELSE 'Standard' END")
            : (hasLibType ? "COALESCE(l.LibraryType,'Standard')" : "'Standard'");
        await using (var cmd = connection.CreateCommand()) {
            cmd.CommandText = $"""
                SELECT COALESCE(m.Title,''), COALESCE(f.FilePath,''), COALESCE(f.LibraryId,0), {libTypeExpr}
                  FROM Movies m
                  LEFT JOIN MediaFiles f ON f.MovieId=m.Id AND f.IsPrimary=1 AND f.MediaType='Video'
                  LEFT JOIN Libraries l ON l.Id=f.LibraryId
                 WHERE m.Id=$id LIMIT 1
                """;
            cmd.Parameters.AddWithValue("$id", movieId);
            await using var r = await cmd.ExecuteReaderAsync();
            if (!await r.ReadAsync()) return [];
            title = r.GetString(0).Trim();
            filePath = r.GetString(1);
            libId = r.GetInt64(2);
            libType = r.GetString(3);
        }
        string libRoot = ResolveLibraryRootForFile(filePath, libId, foldersByLibrary);

        var linkedIds = new HashSet<long>();
        await using (var linkedCmd = connection.CreateCommand()) {
            linkedCmd.CommandText = "SELECT ActorId FROM MovieActors WHERE MovieId=$id";
            linkedCmd.Parameters.AddWithValue("$id", movieId);
            await using var r = await linkedCmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) linkedIds.Add(r.GetInt64(0));
        }

        string stem = string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(filePath)
            ? Path.GetFileNameWithoutExtension(filePath)
            : title;
        string? folderCand = UncodedTitleCleaner.ExtractFolderCreator(filePath, libRoot, libType);

        var results = new List<ActorRecommendationDto>();
        // 1. Existing unlinked custom actors whose Name or Alias matches title or folder
        foreach (CustomActorMatchInfo actor in customActors) {
            if (linkedIds.Contains(actor.Id)) continue;
            bool hit = new[] { actor.Name }.Concat(actor.Aliases)
                .Where(t => t.Length >= 2)
                .Any(t => stem.Contains(t, StringComparison.OrdinalIgnoreCase)
                       || (!string.IsNullOrWhiteSpace(folderCand) && folderCand.Contains(t, StringComparison.OrdinalIgnoreCase)));
            if (hit) {
                results.Add(new(actor.Name, "existing_custom", "已有自定义演员", SuggestCategory(actor.Name),
                    1, [movieId], [stem], ExistingActorId: actor.Id, AlreadyLinked: false));
            }
        }

        // 2. Unregistered candidates
        var buckets = new Dictionary<string, RecommendationBucket>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(folderCand))
            AddCandidate(buckets, knownNames, ignored, folderCand, "folder", movieId, stem);
        var bracket = UncodedTitleCleaner.ExtractBracketedProtagonistCandidate(stem);
        if (bracket is not null)
            AddCandidate(buckets, knownNames, ignored, bracket.Value.Candidate, "title_bracket", movieId, stem);
        string? western = UncodedTitleCleaner.ExtractWesternActorCandidate(stem);
        if (!string.IsNullOrWhiteSpace(western))
            AddCandidate(buckets, knownNames, ignored, western, "western_pattern", movieId, stem);

        foreach (var b in buckets.Values) {
            results.Add(new(b.DisplayName, b.BestSource, SourceLabel(b.BestSource),
                SuggestCategory(b.DisplayName), 1, [movieId], b.SampleTitles.ToArray()));
        }

        return results.Take(limit).ToArray();
    }

    private static void AddCandidate(
        Dictionary<string, RecommendationBucket> buckets,
        HashSet<string> knownNames,
        HashSet<string> ignored,
        string rawName,
        string source,
        long movieId,
        string sampleTitle)
    {
        string name = rawName.Trim();
        if (name.Length is < 2 or > 40) return;
        if (knownNames.Contains(name) || ignored.Contains(name)) return;
        if (!buckets.TryGetValue(name, out RecommendationBucket? bucket)) {
            bucket = new RecommendationBucket(name, source);
            buckets[name] = bucket;
        }
        bucket.Add(movieId, source, sampleTitle);
    }

    private static int SourcePriority(string source) => source switch {
        "folder" => 0,
        "title_bracket" => 1,
        "western_pattern" => 2,
        _ => 3,
    };

    private static string SourceLabel(string source) => source switch {
        "folder" => "文件夹名识别",
        "title_bracket" => "标题主角识别",
        "western_pattern" => "欧美片名识别",
        "existing_custom" => "已有自定义演员",
        _ => "库内识别",
    };

    private static string SuggestCategory(string name)
    {
        if (name.Contains("探花", StringComparison.Ordinal) || name.Contains("俱乐部", StringComparison.Ordinal)
            || name.Contains("系列", StringComparison.Ordinal) || name.Contains("传媒", StringComparison.Ordinal))
            return "探花 / 厂牌";
        if (name.All(ch => ch < 128))
            return "欧美博主 / 演员";
        return "国产网红 / 博主";
    }

    private static async Task<long> ResolveCategoryIdAsync(SqliteConnection connection, SqliteTransaction tx, long? requestedCategoryId)
    {
        if (requestedCategoryId is > 0) {
            long exists = await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM ActorCategories WHERE Id=$id", ("$id", requestedCategoryId.Value));
            if (exists == 0) throw new KeyNotFoundException("指定的演员分类不存在。");
            return requestedCategoryId.Value;
        }
        long fallback = await ScalarAsync(connection, tx, "SELECT COALESCE((SELECT Id FROM ActorCategories WHERE Name='其他'), (SELECT Id FROM ActorCategories ORDER BY SortOrder,Id LIMIT 1), 0)");
        if (fallback == 0)
            throw new InvalidOperationException("请先创建至少一个演员分类。");
        return fallback;
    }

    private static async Task<(long Id, string? Source, string? Alias)> FindActorByNormalizedNameAsync(SqliteConnection connection, SqliteTransaction tx, string normalizedName)
    {
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT Id, COALESCE(Source,'Scraper'), Alias FROM Actors WHERE Id>0 AND NormalizedName=$name ORDER BY CASE WHEN Source='User' THEN 0 ELSE 1 END, Id LIMIT 1";
        cmd.Parameters.AddWithValue("$name", normalizedName);
        await using var r = await cmd.ExecuteReaderAsync();
        return await r.ReadAsync()
            ? (r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2))
            : (0, null, null);
    }

    private static async Task<int> LinkMoviesToActorAsync(SqliteConnection connection, SqliteTransaction tx, long actorId, IEnumerable<long> movieIds, string now)
    {
        bool hasManualEdits = await SqlitePriority.TableExistsAsync(connection, "MovieManualEdits", transaction: tx);
        int linked = 0;
        foreach (long movieId in movieIds) {
            if (await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM Movies WHERE Id=$id", ("$id", movieId)) == 0) continue;
            long nextOrder = await ScalarAsync(connection, tx, "SELECT COALESCE(MAX(SortOrder),-1)+1 FROM MovieActors WHERE MovieId=$m", ("$m", movieId));
            await using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR IGNORE INTO MovieActors(MovieId, ActorId, RoleName, SortOrder) VALUES($movie, $actor, '', $order)";
            cmd.Parameters.AddWithValue("$movie", movieId);
            cmd.Parameters.AddWithValue("$actor", actorId);
            cmd.Parameters.AddWithValue("$order", nextOrder);
            int rows = await cmd.ExecuteNonQueryAsync();
            if (rows > 0) {
                linked++;
                if (hasManualEdits)
                    await ExecuteAsync(connection, tx, "INSERT OR REPLACE INTO MovieManualEdits(MovieId,FieldName,UpdatedAt) VALUES($m,'Actors',$at)", ("$m", movieId), ("$at", now));
            }
        }
        return linked;
    }

    internal static string[] SplitAliases(string? raw) =>
        string.IsNullOrWhiteSpace(raw)
            ? []
            : raw.Split([',', '，', '/', '／'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    internal static string? MergeAliasStrings(string? first, string? second)
    {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string item in SplitAliases(first).Concat(SplitAliases(second))) {
            if (seen.Add(item)) list.Add(item);
        }
        return list.Count == 0 ? null : string.Join(", ", list);
    }

    private async Task<HashSet<string>> ReadIgnoredAsync(SqliteConnection connection)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!await SqlitePriority.TableExistsAsync(connection, "AppSettings")) return set;
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT ValueJson FROM AppSettings WHERE Key=$key";
        cmd.Parameters.AddWithValue("$key", IgnoredRecommendationsKey);
        string? raw = Convert.ToString(await cmd.ExecuteScalarAsync());
        if (string.IsNullOrWhiteSpace(raw)) return set;
        try {
            string[]? items = JsonSerializer.Deserialize<string[]>(raw);
            if (items is not null) {
                foreach (string item in items) {
                    string clean = item.Trim();
                    if (clean.Length > 0) set.Add(clean);
                }
            }
        } catch (JsonException) { }
        return set;
    }

    private async Task WriteIgnoredAsync(SqliteConnection connection, HashSet<string> ignored)
    {
        await ExecuteAsync(connection, null, """
            INSERT INTO AppSettings(Key,ValueJson,ValueType,UpdatedAt) VALUES($key,$val,'json',$at)
            ON CONFLICT(Key) DO UPDATE SET ValueJson=excluded.ValueJson,UpdatedAt=excluded.UpdatedAt
            """, ("$key", IgnoredRecommendationsKey), ("$val", JsonSerializer.Serialize(ignored.OrderBy(x => x).ToArray())), ("$at", Now()));
    }

    private string GrantDelete(long actorId)
    {
        string token = Convert.ToHexString(Guid.NewGuid().ToByteArray());
        deleteGrants[token] = new(actorId, DateTimeOffset.UtcNow.AddMinutes(5));
        return token;
    }

    private void ConsumeDelete(string token, long actorId)
    {
        if (!deleteGrants.TryRemove(token, out var grant) || grant.ActorId != actorId || grant.ExpiresAt < DateTimeOffset.UtcNow)
            throw new UnauthorizedAccessException("确认令牌无效或已过期，请重新获取删除预览。");
    }

    private async Task EnsureSchemaReadyAsync(SqliteConnection connection)
    {
        if (!await SqlitePriority.TableExistsAsync(connection, "ActorCategories") || !await ColumnExistsAsync(connection, "Actors", "Source"))
            throw new InvalidOperationException("数据库尚未升级到包含自定义演员分类的版本 (0040)。");
    }

    private static async Task<Dictionary<long, List<string>>> LoadLibraryFoldersAsync(SqliteConnection connection)
    {
        var map = new Dictionary<long, List<string>>();
        if (!await SqlitePriority.TableExistsAsync(connection, "LibraryFolders"))
            return map;
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT LibraryId, FolderPath FROM LibraryFolders";
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) {
            long libId = r.GetInt64(0);
            string path = r.GetString(1);
            if (!map.TryGetValue(libId, out var list)) map[libId] = list = [];
            if (!string.IsNullOrWhiteSpace(path)) list.Add(path);
        }
        return map;
    }

    private static string ResolveLibraryRootForFile(string filePath, long libraryId, Dictionary<long, List<string>> foldersByLibrary)
    {
        if (string.IsNullOrWhiteSpace(filePath) || libraryId <= 0) return string.Empty;
        if (!foldersByLibrary.TryGetValue(libraryId, out List<string>? roots) || roots.Count == 0) return string.Empty;
        string fullFile = Path.GetFullPath(filePath);
        return roots
            .Select(r => Path.GetFullPath(r).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            .Where(r => fullFile.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                     || fullFile.StartsWith(r + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(r => r.Length)
            .FirstOrDefault() ?? string.Empty;
    }

    private static async Task<bool> ColumnExistsAsync(SqliteConnection connection, string table, string column)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name=$col";
        cmd.Parameters.AddWithValue("$col", column);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync() ?? 0L) > 0;
    }

    private async Task<SqliteConnection> OpenAsync(SqliteOpenMode mode = SqliteOpenMode.ReadWrite)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = mode, Cache = SqliteCacheMode.Private }.ToString());
        await c.OpenAsync();
        await SqlitePriority.ConfigureForegroundConnectionAsync(c, mode);
        return c;
    }

    private static string ValidateName(string? value, string label)
    {
        string result = value?.Trim() ?? string.Empty;
        if (result.Length is < 1 or > 100)
            throw new ArgumentException($"{label}名称长度必须为 1 到 100 个字符。");
        return result;
    }

    private static async Task<long> AuditAsync(SqliteConnection c, System.Data.Common.DbTransaction tx, string op, string entity, long? id, object? before, object? after) =>
        await ScalarAsync(c, tx,
            "INSERT INTO OperationAudit(OperationType,EntityType,EntityId,BeforeJson,AfterJson,CreatedAt) VALUES($op,$entity,$id,$before,$after,$at);SELECT last_insert_rowid();",
            ("$op", op), ("$entity", entity), ("$id", id),
            ("$before", before is null ? null : JsonSerializer.Serialize(before)),
            ("$after", after is null ? null : JsonSerializer.Serialize(after)),
            ("$at", Now()));

    private static async Task<long> ScalarAsync(SqliteConnection c, System.Data.Common.DbTransaction? tx, string sql, params (string Name, object? Value)[] args)
    {
        await using var cmd = c.CreateCommand();
        cmd.Transaction = (SqliteTransaction?)tx;
        cmd.CommandText = sql;
        foreach (var a in args) cmd.Parameters.AddWithValue(a.Name, a.Value ?? DBNull.Value);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync() ?? 0);
    }

    private static async Task<string> ScalarStringAsync(SqliteConnection c, System.Data.Common.DbTransaction? tx, string sql, params (string Name, object? Value)[] args)
    {
        await using var cmd = c.CreateCommand();
        cmd.Transaction = (SqliteTransaction?)tx;
        cmd.CommandText = sql;
        foreach (var a in args) cmd.Parameters.AddWithValue(a.Name, a.Value ?? DBNull.Value);
        return Convert.ToString(await cmd.ExecuteScalarAsync()) ?? string.Empty;
    }

    private static async Task ExecuteAsync(SqliteConnection c, System.Data.Common.DbTransaction? tx, string sql, params (string Name, object? Value)[] args)
    {
        await using var cmd = c.CreateCommand();
        cmd.Transaction = (SqliteTransaction?)tx;
        cmd.CommandText = sql;
        foreach (var a in args) cmd.Parameters.AddWithValue(a.Name, a.Value ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync();
    }

    private sealed record PreviewGrant(long ActorId, DateTimeOffset ExpiresAt);

    private sealed class RecommendationBucket(string displayName, string bestSource)
    {
        public string DisplayName { get; } = displayName;
        public string BestSource { get; private set; } = bestSource;
        public List<long> MovieIds { get; } = [];
        private readonly HashSet<long> movieSet = [];
        public List<string> SampleTitles { get; } = [];

        public void Add(long movieId, string source, string sampleTitle)
        {
            if (movieSet.Add(movieId)) {
                MovieIds.Add(movieId);
                if (SampleTitles.Count < 3 && !string.IsNullOrWhiteSpace(sampleTitle) && !SampleTitles.Contains(sampleTitle))
                    SampleTitles.Add(sampleTitle);
            }
            if (SourcePriority(source) < SourcePriority(BestSource))
                BestSource = source;
        }
    }
}
