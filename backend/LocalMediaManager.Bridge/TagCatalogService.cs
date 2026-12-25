using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record TagCategoryCommand(string Name);
public sealed record TagCategoryMoveCommand(string Direction);
public sealed record TagCategoryOrderCommand(int SortOrder);
public sealed record TagCategoryDeleteCommand(bool Confirm = false);
public sealed record TagCategoryDto(long Id, string Name, int SortOrder, bool IsSystem, IReadOnlyList<TagOptionDto> Tags);
public sealed record TagOptionDto(long Id, string Name, long MovieCount, bool IsRating, long CategoryId);
public sealed record TagCategoryAssignmentCommand(long CategoryId);
public sealed record TagCategoryTagsOrderCommand(IReadOnlyList<long> TagIds);
public sealed record TagMergeCommand(IReadOnlyList<long> SourceTagIds, string TargetName, long CategoryId);
public sealed record TagMergeMutationResult(bool Changed, long AuditId, string Message, long TargetId, long MovieCount);
public sealed record TagMergeSourceRef(string Kind, long Id);
public sealed record TagCrossMergeCommand(IReadOnlyList<TagMergeSourceRef> Sources, string TargetKind, string TargetName, long? TargetCategoryId = null);
public sealed record TagCrossMergeResult(bool Changed, string Message, string TargetKind, long TargetId, long MovieCount, int MergedSources);
public sealed record TagDuplicateItemDto(
    string Kind,
    long Id,
    string Name,
    long MovieCount,
    long? CategoryId,
    string? CategoryName,
    string SourceKind = "genre");
public sealed record TagDuplicateGroupDto(
    string GroupKey,
    string Reason,
    string ReasonLabel,
    string SuggestedTargetKind,
    long SuggestedTargetId,
    string SuggestedTargetName,
    long? SuggestedTargetCategoryId,
    bool DefaultSelected,
    IReadOnlyList<TagDuplicateItemDto> Items,
    string Scope = "synced");
public sealed record TagDuplicatePreviewDto(
    IReadOnlyList<TagDuplicateGroupDto> Groups,
    int TotalGroups,
    int TotalRedundantItems);
public sealed record TagDuplicateApplyGroupCommand(
    IReadOnlyList<TagMergeSourceRef> Sources,
    string TargetKind,
    string TargetName,
    long? TargetCategoryId = null);
public sealed record TagDuplicateApplyCommand(IReadOnlyList<TagDuplicateApplyGroupCommand> Groups);
public sealed record TagDuplicateApplyResult(
    int MergedGroups,
    int MergedSources,
    int FailedGroups,
    IReadOnlyList<string> Errors,
    string Message);
public sealed record TagMergeRedirectRule(string TargetKind, string TargetName, long? TargetCategoryId = null);
public sealed record TagGovernanceRules(
    HashSet<string> DeletedGenres,
    HashSet<string> DeletedNfoTags,
    Dictionary<string, TagMergeRedirectRule> MergeRedirects)
{
    public static TagGovernanceRules Empty => new(
        new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        new Dictionary<string, TagMergeRedirectRule>(StringComparer.OrdinalIgnoreCase));
}

public static class TagGovernanceStore
{
    public const string DeletedGenresKey = "tagCatalog.deletedGenres";
    public const string DeletedNfoTagsKey = "tagCatalog.deletedNfoTags";
    public const string MergeRedirectsKey = "tagCatalog.mergeRedirects";

    public static string NormalizeName(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : string.Join(' ', value.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    public static string RedirectKey(string kind, string normalizedName) =>
        $"{(string.Equals(kind, "genre", StringComparison.OrdinalIgnoreCase) ? "genre" : "tag")}:{normalizedName}";

    public static async Task<TagGovernanceRules> ReadRulesAsync(
        SqliteConnection connection,
        System.Data.Common.DbTransaction? tx = null,
        CancellationToken token = default)
    {
        if (!await SqlitePriority.TableExistsAsync(connection, "AppSettings", token, tx as SqliteTransaction))
            return TagGovernanceRules.Empty;
        var deletedGenres = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var deletedNfoTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var redirects = new Dictionary<string, TagMergeRedirectRule>(StringComparer.OrdinalIgnoreCase);
        await using SqliteCommand cmd = connection.CreateCommand();
        cmd.Transaction = tx as SqliteTransaction;
        cmd.CommandText = "SELECT Key, ValueJson FROM AppSettings WHERE Key IN ($k1, $k2, $k3)";
        cmd.Parameters.AddWithValueSafe("$k1", DeletedGenresKey);
        cmd.Parameters.AddWithValueSafe("$k2", DeletedNfoTagsKey);
        cmd.Parameters.AddWithValueSafe("$k3", MergeRedirectsKey);
        await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token))
        {
            string key = reader.GetString(0);
            string json = reader.IsDBNull(1) ? "" : reader.GetString(1);
            if (string.IsNullOrWhiteSpace(json)) continue;
            try
            {
                if (string.Equals(key, DeletedGenresKey, StringComparison.Ordinal))
                {
                    foreach (string item in JsonSerializer.Deserialize<string[]>(json) ?? [])
                    {
                        string n = NormalizeName(item);
                        if (n.Length > 0) deletedGenres.Add(n);
                    }
                }
                else if (string.Equals(key, DeletedNfoTagsKey, StringComparison.Ordinal))
                {
                    foreach (string item in JsonSerializer.Deserialize<string[]>(json) ?? [])
                    {
                        string n = NormalizeName(item);
                        if (n.Length > 0) deletedNfoTags.Add(n);
                    }
                }
                else if (string.Equals(key, MergeRedirectsKey, StringComparison.Ordinal))
                {
                    var parsed = JsonSerializer.Deserialize<Dictionary<string, TagMergeRedirectRule>>(json);
                    if (parsed is not null)
                    {
                        foreach (var kv in parsed)
                        {
                            if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value is not null && !string.IsNullOrWhiteSpace(kv.Value.TargetName))
                                redirects[kv.Key] = kv.Value;
                        }
                    }
                }
            }
            catch (JsonException) { }
        }
        return new TagGovernanceRules(deletedGenres, deletedNfoTags, redirects);
    }

    public static async Task SaveRulesAsync(
        SqliteConnection connection,
        System.Data.Common.DbTransaction tx,
        TagGovernanceRules rules,
        CancellationToken token = default)
    {
        if (!await SqlitePriority.TableExistsAsync(connection, "AppSettings", token, tx as SqliteTransaction))
            return;
        string now = DateTimeOffset.UtcNow.ToString("O");
        await UpsertSettingAsync(connection, tx, DeletedGenresKey, JsonSerializer.Serialize(rules.DeletedGenres.OrderBy(v => v, StringComparer.OrdinalIgnoreCase).ToArray()), now, token);
        await UpsertSettingAsync(connection, tx, DeletedNfoTagsKey, JsonSerializer.Serialize(rules.DeletedNfoTags.OrderBy(v => v, StringComparer.OrdinalIgnoreCase).ToArray()), now, token);
        await UpsertSettingAsync(connection, tx, MergeRedirectsKey, JsonSerializer.Serialize(rules.MergeRedirects), now, token);
    }

    public static (string Action, string Name, long? CategoryId) ResolveIncoming(TagGovernanceRules rules, string incomingKind, string rawName)
    {
        string clean = (rawName ?? string.Empty).Trim();
        string norm = NormalizeName(clean);
        if (norm.Length == 0) return ("skip", string.Empty, null);
        string kind = string.Equals(incomingKind, "genre", StringComparison.OrdinalIgnoreCase) ? "genre" : "tag";

        string curKind = kind;
        string curName = clean;
        string curNorm = norm;
        long? curCategoryId = null;
        for (int hop = 0; hop < 3; hop++)
        {
            if (curKind == "genre" && rules.DeletedGenres.Contains(curNorm))
                return ("skip", string.Empty, null);
            if (curKind == "tag" && rules.DeletedNfoTags.Contains(curNorm))
                return ("skip", string.Empty, null);
            if (!rules.MergeRedirects.TryGetValue(RedirectKey(curKind, curNorm), out TagMergeRedirectRule? redirect))
                break;
            curKind = string.Equals(redirect.TargetKind, "genre", StringComparison.OrdinalIgnoreCase) ? "genre" : "tag";
            curName = redirect.TargetName.Trim();
            curNorm = NormalizeName(curName);
            curCategoryId = redirect.TargetCategoryId;
            if (curNorm.Length == 0) return ("skip", string.Empty, null);
        }
        if (curKind == "genre" && rules.DeletedGenres.Contains(curNorm))
            return ("skip", string.Empty, null);
        if (curKind == "tag" && rules.DeletedNfoTags.Contains(curNorm))
            return ("skip", string.Empty, null);
        return (curKind, curName, curCategoryId);
    }

    public static async Task<long> EnsureTagAndLinkMovieAsync(
        SqliteConnection connection,
        System.Data.Common.DbTransaction tx,
        long movieId,
        string tagName,
        long? categoryId,
        string defaultSource,
        HashSet<long>? excludedTagIds,
        CancellationToken token = default)
    {
        string clean = tagName.Trim();
        string norm = NormalizeName(clean);
        if (norm.Length == 0) return 0;
        long id;
        await using (SqliteCommand lookup = connection.CreateCommand())
        {
            lookup.Transaction = (SqliteTransaction)tx;
            lookup.CommandText = "SELECT COALESCE(MAX(Id),0) FROM Tags WHERE NormalizedName=$name";
            lookup.Parameters.AddWithValueSafe("$name", norm);
            id = Convert.ToInt64(await lookup.ExecuteScalarAsync(token) ?? 0L);
        }
        string now = DateTimeOffset.UtcNow.ToString("O");
        if (id == 0)
        {
            long? validCategory = null;
            if (categoryId is > 0)
            {
                await using SqliteCommand catCheck = connection.CreateCommand();
                catCheck.Transaction = (SqliteTransaction)tx;
                catCheck.CommandText = "SELECT COUNT(*) FROM TagCategories WHERE Id=$cid AND IsSystem=0";
                catCheck.Parameters.AddWithValueSafe("$cid", categoryId.Value);
                if (Convert.ToInt64(await catCheck.ExecuteScalarAsync(token) ?? 0L) > 0)
                    validCategory = categoryId.Value;
            }
            await using SqliteCommand insert = connection.CreateCommand();
            insert.Transaction = (SqliteTransaction)tx;
            insert.CommandText = "INSERT INTO Tags(Name,NormalizedName,Source,CategoryId,CreatedAt,UpdatedAt) VALUES($name,$norm,$source,$cat,$at,$at);SELECT last_insert_rowid();";
            insert.Parameters.AddWithValueSafe("$name", clean);
            insert.Parameters.AddWithValueSafe("$norm", norm);
            insert.Parameters.AddWithValueSafe("$source", validCategory.HasValue ? "User" : defaultSource);
            insert.Parameters.AddWithValueSafe("$cat", (object?)validCategory ?? DBNull.Value);
            insert.Parameters.AddWithValueSafe("$at", now);
            id = Convert.ToInt64(await insert.ExecuteScalarAsync(token) ?? 0L);
        }
        if (id <= 0 || (excludedTagIds is not null && excludedTagIds.Contains(id))) return id;
        await using SqliteCommand link = connection.CreateCommand();
        link.Transaction = (SqliteTransaction)tx;
        link.CommandText = "INSERT OR IGNORE INTO MovieTags(MovieId,TagId,CreatedAt) VALUES($movie,$tag,$at)";
        link.Parameters.AddWithValueSafe("$movie", movieId);
        link.Parameters.AddWithValueSafe("$tag", id);
        link.Parameters.AddWithValueSafe("$at", now);
        await link.ExecuteNonQueryAsync(token);
        return id;
    }

    public static async Task<bool> EnsureGenreAndLinkMovieAsync(
        SqliteConnection connection,
        System.Data.Common.DbTransaction tx,
        long movieId,
        string genreName,
        CancellationToken token = default)
    {
        string clean = genreName.Trim();
        string norm = NormalizeName(clean);
        if (norm.Length == 0) return false;
        long id;
        await using (SqliteCommand lookup = connection.CreateCommand())
        {
            lookup.Transaction = (SqliteTransaction)tx;
            lookup.CommandText = "SELECT COALESCE(MAX(Id),0) FROM Genres WHERE NormalizedName=$name";
            lookup.Parameters.AddWithValueSafe("$name", norm);
            id = Convert.ToInt64(await lookup.ExecuteScalarAsync(token) ?? 0L);
        }
        if (id == 0)
        {
            await using SqliteCommand insert = connection.CreateCommand();
            insert.Transaction = (SqliteTransaction)tx;
            insert.CommandText = "INSERT INTO Genres(Name,NormalizedName) VALUES($name,$norm);SELECT last_insert_rowid();";
            insert.Parameters.AddWithValueSafe("$name", clean);
            insert.Parameters.AddWithValueSafe("$norm", norm);
            id = Convert.ToInt64(await insert.ExecuteScalarAsync(token) ?? 0L);
        }
        if (id <= 0) return false;
        await using SqliteCommand link = connection.CreateCommand();
        link.Transaction = (SqliteTransaction)tx;
        link.CommandText = "INSERT OR IGNORE INTO MovieGenres(MovieId,GenreId) VALUES($movie,$genre)";
        link.Parameters.AddWithValueSafe("$movie", movieId);
        link.Parameters.AddWithValueSafe("$genre", id);
        return await link.ExecuteNonQueryAsync(token) > 0;
    }

    private static async Task UpsertSettingAsync(SqliteConnection connection, System.Data.Common.DbTransaction tx, string key, string json, string now, CancellationToken token)
    {
        await using SqliteCommand cmd = connection.CreateCommand();
        cmd.Transaction = (SqliteTransaction)tx;
        cmd.CommandText = """
            INSERT INTO AppSettings(Key, ValueJson, ValueType, UpdatedAt)
            VALUES($key, $val, 'json', $at)
            ON CONFLICT(Key) DO UPDATE SET ValueJson=excluded.ValueJson, ValueType='json', UpdatedAt=excluded.UpdatedAt
            """;
        cmd.Parameters.AddWithValueSafe("$key", key);
        cmd.Parameters.AddWithValueSafe("$val", json);
        cmd.Parameters.AddWithValueSafe("$at", now);
        await cmd.ExecuteNonQueryAsync(token);
    }
}

public sealed class TagCatalogService(string databasePath)
{
    private static readonly string[] RatingNames = ["五星", "四星", "三星", "二星", "一星"];
    private static string Now() => DateTimeOffset.UtcNow.ToString("O");
    private static string Normalize(string value) => value.Trim().ToLowerInvariant();
    private const string UserTagPredicate = "Source IN ('User','LegacyLabel','NFO') AND Name NOT IN ('已收藏','我的收藏','新加入')";
    public const long UncategorizedCategoryId = 0;
    public const string UncategorizedCategoryName = "未分类（NFO 导入）";

    public async Task<IReadOnlyList<TagSuggestionDto>> ReadSuggestionsAsync(long movieId)
    {
        // Recommendations never update associations or the daily management-order cache.
        await using var connection = await OpenAsync(SqliteOpenMode.ReadOnly);
        bool hasExclusions = await SqlitePriority.TableExistsAsync(connection, "MovieTagExclusions");
        bool hasDirectors = await SqlitePriority.TableExistsAsync(connection, "MovieDirectors");

        string title = string.Empty;
        string description = string.Empty;
        await using (var meta = connection.CreateCommand()) {
            meta.CommandText = "SELECT COALESCE(Title,''), COALESCE(Description,'') FROM Movies WHERE Id=$movie LIMIT 1";
            meta.Parameters.AddWithValueSafe("$movie", movieId);
            await using var r = await meta.ExecuteReaderAsync();
            if (await r.ReadAsync()) {
                title = r.GetString(0);
                description = r.GetString(1);
            }
        }

        var existingTagIds = new HashSet<long>();
        await using (var ownTags = connection.CreateCommand()) {
            ownTags.CommandText = "SELECT TagId FROM MovieTags WHERE MovieId=$movie";
            ownTags.Parameters.AddWithValueSafe("$movie", movieId);
            await using var r = await ownTags.ExecuteReaderAsync();
            while (await r.ReadAsync()) existingTagIds.Add(r.GetInt64(0));
        }
        if (hasExclusions) {
            await using var excl = connection.CreateCommand();
            excl.CommandText = "SELECT TagId FROM MovieTagExclusions WHERE MovieId=$movie";
            excl.Parameters.AddWithValueSafe("$movie", movieId);
            await using var r = await excl.ExecuteReaderAsync();
            while (await r.ReadAsync()) existingTagIds.Add(r.GetInt64(0));
        }

        var candidateTags = new Dictionary<long, string>();
        await using (var tagCmd = connection.CreateCommand()) {
            tagCmd.CommandText = """
                SELECT Id, Name
                  FROM Tags
                 WHERE Source IN ('User','LegacyLabel')
                   AND Name NOT IN ('已收藏','我的收藏','新加入','五星','四星','三星','二星','一星')
                """;
            await using var r = await tagCmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) {
                long id = r.GetInt64(0);
                if (!existingTagIds.Contains(id))
                    candidateTags[id] = r.GetString(1).Trim();
            }
        }
        if (candidateTags.Count == 0) return [];

        const string eligibleTagPredicate = "t.Source IN ('User','LegacyLabel') AND t.Name NOT IN ('已收藏','我的收藏','新加入','五星','四星','三星','二星','一星')";
        long totalTaggedMovies = Math.Max(1L, await ScalarAsync(connection, null,
            $"SELECT COUNT(DISTINCT mt.MovieId) FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId WHERE {eligibleTagPredicate}"));

        var tagDocFreq = new Dictionary<long, long>();
        await using (var freqCmd = connection.CreateCommand()) {
            freqCmd.CommandText = $"""
                SELECT mt.TagId, COUNT(DISTINCT mt.MovieId)
                  FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId
                 WHERE {eligibleTagPredicate}
                 GROUP BY mt.TagId
                """;
            await using var r = await freqCmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) tagDocFreq[r.GetInt64(0)] = r.GetInt64(1);
        }

        var scores = new Dictionary<long, (double Score, int Evidence, List<(double Weight, string Label)> Reasons)>();
        void AddSignal(long tagId, double weight, int evidence, string reason)
        {
            if (!candidateTags.ContainsKey(tagId)) return;
            if (!scores.TryGetValue(tagId, out var entry))
                entry = (0, 0, []);
            entry.Score += weight;
            entry.Evidence = Math.Max(entry.Evidence, evidence);
            entry.Reasons.Add((weight, reason));
            scores[tagId] = entry;
        }

        // 1. Direct text / objective genre hints (for user tags that already exist).
        var ownGenres = new List<string>();
        await using (var genreCmd = connection.CreateCommand()) {
            genreCmd.CommandText = "SELECT g.Name FROM MovieGenres mg JOIN Genres g ON g.Id=mg.GenreId WHERE mg.MovieId=$movie";
            genreCmd.Parameters.AddWithValueSafe("$movie", movieId);
            await using var r = await genreCmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) ownGenres.Add(r.GetString(0).Trim());
        }
        foreach ((long tagId, string tagName) in candidateTags) {
            if (tagName.Length >= 2 && (title.Contains(tagName, StringComparison.OrdinalIgnoreCase)
                || description.Contains(tagName, StringComparison.OrdinalIgnoreCase))) {
                AddSignal(tagId, 34, 1, "标题/简介提及");
            }
            if (FilenameSuffixTagService.ObjectiveGenreToCustomTagMap.TryGetValue(tagName, out var keywords)) {
                string? hit = ownGenres.FirstOrDefault(g => keywords.Contains(g));
                if (hit is not null)
                    AddSignal(tagId, 48, 2, $"匹配同步词「{hit}」");
            }
        }

        // 2. Learned Genre -> CustomTag co-occurrence & Lift (denominator = tagged movies only).
        if (ownGenres.Count > 0) {
            await using var coCmd = connection.CreateCommand();
            coCmd.CommandText = $"""
                WITH TaggedMovies AS (
                    SELECT DISTINCT mt.MovieId
                      FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId
                     WHERE {eligibleTagPredicate}
                ), MovieTagSet AS (
                    SELECT DISTINCT mt.MovieId, mt.TagId
                      FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId
                     WHERE {eligibleTagPredicate}
                ), OwnGenres AS (
                    SELECT mg.GenreId, g.Name AS GenreName
                      FROM MovieGenres mg JOIN Genres g ON g.Id=mg.GenreId
                     WHERE mg.MovieId=$movie
                ), GenreTotals AS (
                    SELECT og.GenreId, og.GenreName, COUNT(DISTINCT mg.MovieId) AS TaggedTotal
                      FROM OwnGenres og
                      JOIN MovieGenres mg ON mg.GenreId=og.GenreId
                      JOIN TaggedMovies tm ON tm.MovieId=mg.MovieId
                     WHERE mg.MovieId<>$movie
                     GROUP BY og.GenreId, og.GenreName
                )
                SELECT gt.GenreName, mts.TagId, COUNT(DISTINCT mg.MovieId) AS CoCount, gt.TaggedTotal
                  FROM GenreTotals gt
                  JOIN MovieGenres mg ON mg.GenreId=gt.GenreId
                  JOIN MovieTagSet mts ON mts.MovieId=mg.MovieId
                 WHERE mg.MovieId<>$movie
                 GROUP BY gt.GenreName, mts.TagId, gt.TaggedTotal
                HAVING CoCount >= 2
                """;
            coCmd.Parameters.AddWithValueSafe("$movie", movieId);
            await using var r = await coCmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) {
                string genreName = r.GetString(0);
                long tagId = r.GetInt64(1);
                int co = r.GetInt32(2);
                int gTotal = Math.Max(1, r.GetInt32(3));
                double p = (double)co / gTotal;
                double baseRate = tagDocFreq.TryGetValue(tagId, out long df) ? (double)df / totalTaggedMovies : 0.05;
                double lift = p / Math.Max(0.01, baseRate);
                bool genreNotTooBroad = totalTaggedMovies < 10 || gTotal <= totalTaggedMovies * 0.75;
                if (p >= 0.25 && (lift >= 1.35 || (baseRate >= 0.45 && p >= 0.50 && genreNotTooBroad))) {
                    double weight = p * Math.Min(Math.Max(lift, 1.5), 4.5) * 10.0 + Math.Min(co, 8) * 0.5;
                    AddSignal(tagId, weight, co, $"习惯关联「{genreName}」({co}/{gTotal})");
                }
            }
        }

        // 3. Same Actor / Series / Director / Studio among TAGGED peers only (untapped movies no longer dilute denominator).
        string directorBranch = hasDirectors
            ? "UNION ALL SELECT DISTINCT peer.MovieId,'导演' FROM MovieDirectors own JOIN MovieDirectors peer ON peer.DirectorId=own.DirectorId JOIN TaggedMovies tm ON tm.MovieId=peer.MovieId WHERE own.MovieId=$movie AND peer.MovieId<>$movie "
            : string.Empty;
        await using (var peerCmd = connection.CreateCommand()) {
            peerCmd.CommandText = $"""
                WITH TaggedMovies AS (
                    SELECT DISTINCT mt.MovieId
                      FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId
                     WHERE {eligibleTagPredicate}
                ), Related(MovieId,Reason) AS (
                    SELECT DISTINCT peer.MovieId,'演员' FROM MovieActors own JOIN MovieActors peer ON peer.ActorId=own.ActorId JOIN TaggedMovies tm ON tm.MovieId=peer.MovieId WHERE own.MovieId=$movie AND peer.MovieId<>$movie
                    UNION ALL SELECT DISTINCT peer.MovieId,'系列' FROM MovieSeries own JOIN MovieSeries peer ON peer.SeriesId=own.SeriesId JOIN TaggedMovies tm ON tm.MovieId=peer.MovieId WHERE own.MovieId=$movie AND peer.MovieId<>$movie
                    UNION ALL SELECT DISTINCT peer.MovieId,'片商' FROM MovieStudios own JOIN MovieStudios peer ON peer.StudioId=own.StudioId JOIN TaggedMovies tm ON tm.MovieId=peer.MovieId WHERE own.MovieId=$movie AND peer.MovieId<>$movie
                    {directorBranch}
                ), Totals AS (
                    SELECT Reason, COUNT(DISTINCT MovieId) AS Total FROM Related GROUP BY Reason
                )
                SELECT r.Reason, mt.TagId, COUNT(DISTINCT r.MovieId) AS CoCount, tot.Total
                  FROM Related r
                  JOIN Totals tot ON tot.Reason=r.Reason
                  JOIN MovieTags mt ON mt.MovieId=r.MovieId
                  JOIN Tags t ON t.Id=mt.TagId
                 WHERE {eligibleTagPredicate}
                 GROUP BY r.Reason, mt.TagId, tot.Total
                """;
            peerCmd.Parameters.AddWithValueSafe("$movie", movieId);
            await using var r = await peerCmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) {
                string kind = r.GetString(0);
                long tagId = r.GetInt64(1);
                int co = r.GetInt32(2);
                int total = Math.Max(1, r.GetInt32(3));
                double ratio = (double)co / total;
                bool qualified = kind is "演员" or "系列"
                    ? ((co >= 2 && ratio >= 0.30) || (co >= 1 && ratio >= 0.45))
                    : (co >= 2 && ratio >= 0.30);
                if (!qualified) continue;
                double baseMult = kind switch { "系列" => 36.0, "演员" => 32.0, "导演" => 22.0, _ => 18.0 };
                double weight = baseMult * ratio + Math.Min(co, 8) * 1.2;
                AddSignal(tagId, weight, co, $"同{kind} ({co}/{total}部)");
            }
        }

        return scores
            .Select(kvp => new {
                Id = kvp.Key,
                Name = candidateTags[kvp.Key],
                kvp.Value.Score,
                kvp.Value.Evidence,
                Reason = string.Join(" · ", kvp.Value.Reasons
                    .OrderByDescending(r => r.Weight)
                    .Select(r => r.Label)
                    .Distinct()
                    .Take(3))
            })
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Evidence)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Take(15)
            .Select(x => new TagSuggestionDto(x.Id, x.Name, x.Evidence, x.Reason))
            .ToArray();
    }

    public async Task<IReadOnlyList<TagCategoryDto>> ReadGroupsAsync()
    {
        string today = DateTimeOffset.Now.ToString("yyyy-MM-dd");
        bool hasLegacyMosaic = false;
        await using (var readCheck = await OpenAsync(SqliteOpenMode.ReadOnly))
        {
            long tagCount = await ScalarAsync(readCheck, null, $"SELECT COUNT(*) FROM Tags WHERE {UserTagPredicate}");
            long cachedCount = await ScalarAsync(readCheck, null, $"SELECT COUNT(*) FROM TagSortCache c JOIN Tags t ON t.Id=c.TagId WHERE c.SortDate=$date AND {UserTagPredicate.Replace("Source", "t.Source").Replace("Name", "t.Name")}", ("$date", today));
            hasLegacyMosaic = await ScalarAsync(readCheck, null, "SELECT COUNT(*) FROM TagCategories WHERE Name IN ('骑兵 / 步兵','骑兵/步兵') OR NormalizedName IN ('骑兵 / 步兵','骑兵/步兵')") > 0;
            if (cachedCount >= tagCount && !hasLegacyMosaic) return await ReadGroupsCoreAsync(readCheck, today);
        }
        await using (var writeConn = await OpenAsync(SqliteOpenMode.ReadWrite))
        {
            if (hasLegacyMosaic) {
                await FilenameSuffixTagService.ReconcileLegacyMosaicCategoriesAsync(writeConn, CancellationToken.None);
            }
            await ExecuteAsync(writeConn, null, """
                INSERT INTO TagSortCache(TagId,MovieCount,SortDate)
                SELECT t.Id,COUNT(mt.MovieId),$date FROM Tags t LEFT JOIN MovieTags mt ON mt.TagId=t.Id
                WHERE t.Source IN ('User','LegacyLabel','NFO') AND t.Name NOT IN ('已收藏','我的收藏','新加入') GROUP BY t.Id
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
        var uncategorizedTags = new List<TagOptionDto>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT t.Id,t.Name,t.CategoryId,COALESCE(c.MovieCount,0)
                FROM Tags t LEFT JOIN TagSortCache c ON c.TagId=t.Id AND c.SortDate=$date
                WHERE t.Source IN ('User','LegacyLabel','NFO') AND t.Name NOT IN ('已收藏','我的收藏','新加入')
                GROUP BY t.Id,t.Name,t.CategoryId,c.MovieCount
                """;
            command.Parameters.AddWithValueSafe("$date", today);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                long id = reader.GetInt64(0);
                string name = reader.GetString(1);
                long categoryId = reader.IsDBNull(2) ? UncategorizedCategoryId : reader.GetInt64(2);
                var dto = new TagOptionDto(id, name, reader.GetInt64(3), RatingNames.Contains(name, StringComparer.Ordinal), categoryId);
                if (categoryId == UncategorizedCategoryId || !tags.TryGetValue(categoryId, out var list))
                {
                    if (!dto.IsRating)
                        uncategorizedTags.Add(dto with { CategoryId = UncategorizedCategoryId });
                }
                else
                {
                    list.Add(dto);
                }
            }
        }
        if (uncategorizedTags.Count > 0)
        {
            categories.Add((UncategorizedCategoryId, UncategorizedCategoryName, 9999, false));
            tags[UncategorizedCategoryId] = uncategorizedTags;
        }
        Dictionary<string, long[]> customTagOrder = await ReadCustomTagOrderAsync(connection);
        return categories.Select(category =>
        {
            customTagOrder.TryGetValue(category.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), out long[]? orderedIds);
            Dictionary<long, int>? orderLookup = null;
            if (!category.System && orderedIds is { Length: > 0 })
            {
                orderLookup = new Dictionary<long, int>(orderedIds.Length);
                for (int i = 0; i < orderedIds.Length; i++)
                    orderLookup.TryAdd(orderedIds[i], i);
            }
            return new TagCategoryDto(category.Id, category.Name, category.Sort, category.System,
                tags[category.Id].OrderBy(tag => tag.IsRating ? Array.IndexOf(RatingNames, tag.Name) : 99)
                    .ThenBy(tag => orderLookup is not null && orderLookup.TryGetValue(tag.Id, out int idx) ? idx : int.MaxValue)
                    .ThenByDescending(tag => tag.MovieCount)
                    .ThenBy(tag => tag.Name, StringComparer.Ordinal)
                    .ToArray());
        }).ToArray();
    }

    private const string CustomTagOrderSettingKey = "tagCatalog.customTagOrder";

    private static async Task<Dictionary<string, long[]>> ReadCustomTagOrderAsync(SqliteConnection connection, System.Data.Common.DbTransaction? tx = null)
    {
        if (!await SqlitePriority.TableExistsAsync(connection, "AppSettings", transaction: (SqliteTransaction?)tx))
            return [];
        string json = await ScalarStringAsync(connection, tx, "SELECT COALESCE(ValueJson,'') FROM AppSettings WHERE Key=$key", ("$key", CustomTagOrderSettingKey));
        if (string.IsNullOrWhiteSpace(json))
            return [];
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, long[]>>(json) ?? [];
        }
        catch
        {
            return [];
        }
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

    public async Task<MutationResult> ReorderCategoryTagsAsync(long categoryId, TagCategoryTagsOrderCommand input)
    {
        await using var connection = await OpenAsync(); await using var tx = await connection.BeginTransactionAsync();
        if (await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM TagCategories WHERE Id=$id", ("$id", categoryId)) == 0) throw new KeyNotFoundException("分类不存在。");
        long system = await ScalarAsync(connection, tx, "SELECT IsSystem FROM TagCategories WHERE Id=$id", ("$id", categoryId));
        if (system == 1) throw new InvalidOperationException("评分分类标签顺序不能修改。");
        var validIds = new HashSet<long>();
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = (SqliteTransaction)tx;
            command.CommandText = "SELECT Id FROM Tags WHERE CategoryId=$category";
            command.Parameters.AddWithValueSafe("$category", categoryId);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) validIds.Add(reader.GetInt64(0));
        }
        long[] cleanIds = (input.TagIds ?? []).Distinct().Where(tagId => tagId > 0 && validIds.Contains(tagId)).ToArray();
        if (await SqlitePriority.TableExistsAsync(connection, "AppSettings", transaction: (SqliteTransaction)tx))
        {
            Dictionary<string, long[]> map = await ReadCustomTagOrderAsync(connection, tx);
            string key = categoryId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (cleanIds.Length > 0) map[key] = cleanIds;
            else map.Remove(key);
            string serialized = System.Text.Json.JsonSerializer.Serialize(map);
            await ExecuteAsync(connection, tx,
                "INSERT INTO AppSettings(Key,ValueJson,ValueType,UpdatedAt) VALUES($key,$val,'json',$at) ON CONFLICT(Key) DO UPDATE SET ValueJson=excluded.ValueJson,UpdatedAt=excluded.UpdatedAt",
                ("$key", CustomTagOrderSettingKey), ("$val", serialized), ("$at", Now()));
        }
        await tx.CommitAsync();
        return new(true, 0, "标签顺序已更新。");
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
        if (await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM Tags WHERE Id=$id AND Source IN ('User','LegacyLabel','NFO') AND Name NOT IN ('已收藏','我的收藏','新加入')", ("$id", tagId)) == 0) throw new InvalidOperationException("系统标签不能移动。");
        object targetCategoryValue = DBNull.Value;
        if (input.CategoryId != UncategorizedCategoryId)
        {
            if (await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM TagCategories WHERE Id=$id", ("$id", input.CategoryId)) == 0) throw new KeyNotFoundException("分类不存在。");
            targetCategoryValue = input.CategoryId;
        }
        string name = await ScalarStringAsync(connection, tx, "SELECT Name FROM Tags WHERE Id=$id", ("$id", tagId));
        if (RatingNames.Contains(name, StringComparer.Ordinal)) throw new InvalidOperationException("评分标签不能移动。");
        await ExecuteAsync(connection, tx,
            input.CategoryId != UncategorizedCategoryId
                ? "UPDATE Tags SET CategoryId=$category,Source=CASE WHEN Source='NFO' THEN 'User' ELSE Source END,UpdatedAt=$at WHERE Id=$id"
                : "UPDATE Tags SET CategoryId=NULL,UpdatedAt=$at WHERE Id=$id",
            ("$category", targetCategoryValue), ("$at", Now()), ("$id", tagId));
        await tx.CommitAsync();
        LibraryCacheVersion.BumpMetadata(databasePath);
        return new(true, 0, "标签分类已更新。");
    }

    public async Task<TagMergeMutationResult> MergeAsync(TagMergeCommand input)
    {
        long[] sources = input.SourceTagIds.Distinct().Where(id => id > 0).ToArray(); if (sources.Length < 2) throw new ArgumentException("至少选择两个普通标签合并。");
        string name = Validate(input.TargetName); await using var connection = await OpenAsync(); await using var tx = await connection.BeginTransactionAsync();
        object targetCategoryValue = DBNull.Value;
        if (input.CategoryId != UncategorizedCategoryId)
        {
            if (await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM TagCategories WHERE Id=$id AND IsSystem=0", ("$id", input.CategoryId)) == 0) throw new InvalidOperationException("合并目标必须是可管理的普通分类。");
            targetCategoryValue = input.CategoryId;
        }
        foreach (long id in sources)
        {
            long isOrdinary = await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM Tags WHERE Id=$id AND Source IN ('User','LegacyLabel','NFO') AND Name NOT IN ('已收藏','我的收藏','新加入')", ("$id", id));
            if (isOrdinary == 0) throw new InvalidOperationException("只能合并普通自定义标签。");
            string sourceName = await ScalarStringAsync(connection, tx, "SELECT Name FROM Tags WHERE Id=$id", ("$id", id));
            if (RatingNames.Contains(sourceName, StringComparer.Ordinal)) throw new InvalidOperationException("评分标签不能合并。");
        }
        long target = await ScalarAsync(connection, tx, "SELECT Id FROM Tags WHERE NormalizedName=$name", ("$name", Normalize(name)));
        if (target == 0) target = await ScalarAsync(connection, tx, "INSERT INTO Tags(Name,NormalizedName,Source,CategoryId,CreatedAt,UpdatedAt) VALUES($name,$normalized,'User',$category,$at,$at);SELECT last_insert_rowid();", ("$name", name), ("$normalized", Normalize(name)), ("$category", targetCategoryValue), ("$at", Now()));
        else
        {
            if (await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM Tags WHERE Id=$id AND Source IN ('User','LegacyLabel','NFO') AND Name NOT IN ('已收藏','我的收藏','新加入','五星','四星','三星','二星','一星')", ("$id", target)) == 0) throw new InvalidOperationException("不能将合并结果覆盖到受保护的系统标签。");
            await ExecuteAsync(connection, tx, "UPDATE Tags SET CategoryId=$category,Source=CASE WHEN Source='NFO' THEN 'User' ELSE Source END,UpdatedAt=$at WHERE Id=$id", ("$category", targetCategoryValue), ("$at", Now()), ("$id", target));
        }
        bool hasExclusions = await SqlitePriority.TableExistsAsync(connection, "MovieTagExclusions", transaction: (SqliteTransaction)tx);
        string insertMergedSql = hasExclusions
            ? """
                INSERT OR IGNORE INTO MovieTags(MovieId,TagId,CreatedAt)
                SELECT mt.MovieId,$target,$at
                  FROM MovieTags mt
                 WHERE mt.TagId=$source
                   AND NOT EXISTS(SELECT 1 FROM MovieTagExclusions e WHERE e.MovieId=mt.MovieId AND e.TagId=$target)
                """
            : "INSERT OR IGNORE INTO MovieTags(MovieId,TagId,CreatedAt) SELECT MovieId,$target,$at FROM MovieTags WHERE TagId=$source";
        foreach (long source in sources)
        {
            await ExecuteAsync(connection, tx, insertMergedSql, ("$target", target), ("$source", source), ("$at", Now()));
            if (source != target) await ExecuteAsync(connection, tx, "DELETE FROM Tags WHERE Id=$id", ("$id", source));
        }
        long movieCount = await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM MovieTags WHERE TagId=$id", ("$id", target));
        await ExecuteAsync(connection, tx, "DELETE FROM TagSortCache WHERE TagId=$target", ("$target", target));
        foreach (long source in sources)
            await ExecuteAsync(connection, tx, "DELETE FROM TagSortCache WHERE TagId=$source", ("$source", source));
        await tx.CommitAsync();
        LibraryCacheVersion.BumpMetadata(databasePath);
        return new(true, 0, "标签已合并，重复关系已去重。", target, movieCount);
    }

    public async Task<MutationResult> DeleteGenreAsync(long genreId, CancellationToken token = default)
    {
        if (genreId <= 0) throw new ArgumentException("标签编号无效。");
        await using var connection = await OpenAsync();
        await using var tx = await connection.BeginTransactionAsync(token);
        string name = await ScalarStringAsync(connection, tx, "SELECT Name FROM Genres WHERE Id=$id", ("$id", genreId));
        if (string.IsNullOrWhiteSpace(name)) throw new KeyNotFoundException("该标签不存在。");
        long movieCount = await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM MovieGenres WHERE GenreId=$id", ("$id", genreId));
        await ExecuteAsync(connection, tx, "DELETE FROM MovieGenres WHERE GenreId=$id", ("$id", genreId));
        await ExecuteAsync(connection, tx, "DELETE FROM Genres WHERE Id=$id", ("$id", genreId));
        if (await SqlitePriority.TableExistsAsync(connection, "EntityFavorites", token, (SqliteTransaction)tx))
            await ExecuteAsync(connection, tx, "DELETE FROM EntityFavorites WHERE EntityType='genre' AND EntityId=$id", ("$id", genreId));
        TagGovernanceRules rules = await TagGovernanceStore.ReadRulesAsync(connection, tx, token);
        string norm = TagGovernanceStore.NormalizeName(name);
        if (norm.Length > 0)
        {
            rules.DeletedGenres.Add(norm);
            rules.MergeRedirects.Remove(TagGovernanceStore.RedirectKey("genre", norm));
            await TagGovernanceStore.SaveRulesAsync(connection, tx, rules, token);
        }
        await tx.CommitAsync(token);
        LibraryCacheVersion.BumpMetadata(databasePath);
        SmartOrganizationReader.Invalidate(databasePath);
        return new(true, 0, movieCount > 0
            ? $"已删除标签「{name}」（已解除 {movieCount} 部影片关联），后续同步与 NFO 导入不会再自动复活。"
            : $"已删除标签「{name}」，后续同步与 NFO 导入不会再自动复活。");
    }

    public async Task<MutationResult> DeleteManagedTagAsync(long tagId, CancellationToken token = default)
    {
        if (tagId <= 0) throw new ArgumentException("标签编号无效。");
        await using var connection = await OpenAsync();
        await using var tx = await connection.BeginTransactionAsync(token);
        string name = await ScalarStringAsync(connection, tx, "SELECT Name FROM Tags WHERE Id=$id", ("$id", tagId));
        string source = await ScalarStringAsync(connection, tx, "SELECT Source FROM Tags WHERE Id=$id", ("$id", tagId));
        if (string.IsNullOrWhiteSpace(name)) throw new KeyNotFoundException("自定义标签不存在。");
        if (source is not ("User" or "LegacyLabel" or "NFO")
            || name is "已收藏" or "我的收藏" or "新加入"
            || RatingNames.Contains(name, StringComparer.Ordinal))
            throw new InvalidOperationException("系统或评分标签不能删除。");
        long movieCount = await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM MovieTags WHERE TagId=$id", ("$id", tagId));
        await ExecuteAsync(connection, tx, "DELETE FROM MovieTags WHERE TagId=$id", ("$id", tagId));
        await ExecuteAsync(connection, tx, "DELETE FROM TagSortCache WHERE TagId=$id", ("$id", tagId));
        await ExecuteAsync(connection, tx, "DELETE FROM Tags WHERE Id=$id", ("$id", tagId));
        if (await SqlitePriority.TableExistsAsync(connection, "EntityFavorites", token, (SqliteTransaction)tx))
            await ExecuteAsync(connection, tx, "DELETE FROM EntityFavorites WHERE EntityType='tag' AND EntityId=$id", ("$id", tagId));
        if (string.Equals(source, "NFO", StringComparison.OrdinalIgnoreCase))
        {
            TagGovernanceRules rules = await TagGovernanceStore.ReadRulesAsync(connection, tx, token);
            string norm = TagGovernanceStore.NormalizeName(name);
            if (norm.Length > 0)
            {
                rules.DeletedNfoTags.Add(norm);
                rules.MergeRedirects.Remove(TagGovernanceStore.RedirectKey("tag", norm));
                await TagGovernanceStore.SaveRulesAsync(connection, tx, rules, token);
            }
        }
        await tx.CommitAsync(token);
        LibraryCacheVersion.BumpMetadata(databasePath);
        SmartOrganizationReader.Invalidate(databasePath);
        return new(true, 0, movieCount > 0
            ? $"已删除自定义标签「{name}」（已解除 {movieCount} 部影片关联）。"
            : $"已删除自定义标签「{name}」。");
    }

    public async Task<TagCrossMergeResult> CrossMergeAsync(TagCrossMergeCommand input, CancellationToken token = default)
    {
        TagMergeSourceRef[] sources = (input.Sources ?? [])
            .Where(s => s.Id > 0 && (string.Equals(s.Kind, "genre", StringComparison.OrdinalIgnoreCase) || string.Equals(s.Kind, "tag", StringComparison.OrdinalIgnoreCase)))
            .Select(s => new TagMergeSourceRef(string.Equals(s.Kind, "genre", StringComparison.OrdinalIgnoreCase) ? "genre" : "tag", s.Id))
            .DistinctBy(s => $"{s.Kind}:{s.Id}")
            .ToArray();
        if (sources.Length < 2)
            throw new ArgumentException("请至少选择 2 个标签进行合并。");
        string targetKind = string.Equals(input.TargetKind, "genre", StringComparison.OrdinalIgnoreCase)
            ? "genre"
            : string.Equals(input.TargetKind, "tag", StringComparison.OrdinalIgnoreCase)
                ? "tag"
                : throw new ArgumentException("目标归属仅支持主标签（genre）或自定义标签（tag）。");
        string targetName = Validate(input.TargetName);
        string targetNorm = TagGovernanceStore.NormalizeName(targetName);

        await using var connection = await OpenAsync();
        await using var tx = await connection.BeginTransactionAsync(token);

        long? resolvedCategoryId = null;
        if (targetKind == "tag" && input.TargetCategoryId is > 0)
        {
            if (await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM TagCategories WHERE Id=$id AND IsSystem=0", ("$id", input.TargetCategoryId.Value)) == 0)
                throw new InvalidOperationException("目标自定义分类不存在或为系统分类。");
            resolvedCategoryId = input.TargetCategoryId.Value;
        }

        var loadedSources = new List<(string Kind, long Id, string Name, string Norm)>();
        var movieIds = new HashSet<long>();
        foreach (TagMergeSourceRef src in sources)
        {
            if (src.Kind == "genre")
            {
                string srcName = await ScalarStringAsync(connection, tx, "SELECT Name FROM Genres WHERE Id=$id", ("$id", src.Id));
                if (string.IsNullOrWhiteSpace(srcName)) throw new KeyNotFoundException($"待合并的主标签 #{src.Id} 不存在。");
                loadedSources.Add(("genre", src.Id, srcName, TagGovernanceStore.NormalizeName(srcName)));
                await using SqliteCommand q = connection.CreateCommand();
                q.Transaction = (SqliteTransaction)tx;
                q.CommandText = "SELECT MovieId FROM MovieGenres WHERE GenreId=$id";
                q.Parameters.AddWithValueSafe("$id", src.Id);
                await using SqliteDataReader r = await q.ExecuteReaderAsync(token);
                while (await r.ReadAsync(token)) movieIds.Add(r.GetInt64(0));
            }
            else
            {
                string srcName = await ScalarStringAsync(connection, tx, "SELECT Name FROM Tags WHERE Id=$id", ("$id", src.Id));
                string srcSource = await ScalarStringAsync(connection, tx, "SELECT Source FROM Tags WHERE Id=$id", ("$id", src.Id));
                if (string.IsNullOrWhiteSpace(srcName)) throw new KeyNotFoundException($"待合并的自定义标签 #{src.Id} 不存在。");
                if (srcSource is not ("User" or "LegacyLabel" or "NFO")
                    || srcName is "已收藏" or "我的收藏" or "新加入"
                    || RatingNames.Contains(srcName, StringComparer.Ordinal))
                    throw new InvalidOperationException($"受保护的系统或评分标签「{srcName}」不能合并。");
                loadedSources.Add(("tag", src.Id, srcName, TagGovernanceStore.NormalizeName(srcName)));
                await using SqliteCommand q = connection.CreateCommand();
                q.Transaction = (SqliteTransaction)tx;
                q.CommandText = "SELECT MovieId FROM MovieTags WHERE TagId=$id";
                q.Parameters.AddWithValueSafe("$id", src.Id);
                await using SqliteDataReader r = await q.ExecuteReaderAsync(token);
                while (await r.ReadAsync(token)) movieIds.Add(r.GetInt64(0));
            }
        }

        long targetId;
        if (targetKind == "genre")
        {
            targetId = await ScalarAsync(connection, tx, "SELECT COALESCE(MAX(Id),0) FROM Genres WHERE NormalizedName=$name", ("$name", targetNorm));
            if (targetId == 0)
                targetId = await ScalarAsync(connection, tx, "INSERT INTO Genres(Name,NormalizedName) VALUES($name,$norm);SELECT last_insert_rowid();", ("$name", targetName), ("$norm", targetNorm));
            foreach (long movieId in movieIds)
                await ExecuteAsync(connection, tx, "INSERT OR IGNORE INTO MovieGenres(MovieId,GenreId) VALUES($movie,$genre)", ("$movie", movieId), ("$genre", targetId));
        }
        else
        {
            targetId = await ScalarAsync(connection, tx, "SELECT COALESCE(MAX(Id),0) FROM Tags WHERE NormalizedName=$name", ("$name", targetNorm));
            object catParam = resolvedCategoryId.HasValue ? resolvedCategoryId.Value : DBNull.Value;
            if (targetId == 0)
            {
                targetId = await ScalarAsync(connection, tx,
                    "INSERT INTO Tags(Name,NormalizedName,Source,CategoryId,CreatedAt,UpdatedAt) VALUES($name,$norm,'User',$cat,$at,$at);SELECT last_insert_rowid();",
                    ("$name", targetName), ("$norm", targetNorm), ("$cat", catParam), ("$at", Now()));
            }
            else
            {
                long validTarget = await ScalarAsync(connection, tx,
                    "SELECT COUNT(*) FROM Tags WHERE Id=$id AND Source IN ('User','LegacyLabel','NFO') AND Name NOT IN ('已收藏','我的收藏','新加入','五星','四星','三星','二星','一星')",
                    ("$id", targetId));
                if (validTarget == 0) throw new InvalidOperationException("不能将合并结果覆盖到受保护的系统标签。");
                await ExecuteAsync(connection, tx,
                    "UPDATE Tags SET CategoryId=$cat,Source=CASE WHEN $cat IS NULL AND Source='NFO' THEN 'NFO' ELSE 'User' END,UpdatedAt=$at WHERE Id=$id",
                    ("$cat", catParam), ("$at", Now()), ("$id", targetId));
            }
            bool hasExclusions = await SqlitePriority.TableExistsAsync(connection, "MovieTagExclusions", token, (SqliteTransaction)tx);
            string at = Now();
            foreach (long movieId in movieIds)
            {
                if (hasExclusions && await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM MovieTagExclusions WHERE MovieId=$m AND TagId=$t", ("$m", movieId), ("$t", targetId)) > 0)
                    continue;
                await ExecuteAsync(connection, tx, "INSERT OR IGNORE INTO MovieTags(MovieId,TagId,CreatedAt) VALUES($movie,$tag,$at)", ("$movie", movieId), ("$tag", targetId), ("$at", at));
            }
        }

        TagGovernanceRules rules = await TagGovernanceStore.ReadRulesAsync(connection, tx, token);
        if (targetKind == "genre") rules.DeletedGenres.Remove(targetNorm);
        else rules.DeletedNfoTags.Remove(targetNorm);
        rules.MergeRedirects.Remove(TagGovernanceStore.RedirectKey(targetKind, targetNorm));

        bool hasFavorites = await SqlitePriority.TableExistsAsync(connection, "EntityFavorites", token, (SqliteTransaction)tx);
        foreach (var src in loadedSources)
        {
            bool isTargetSelf = src.Kind == targetKind && src.Id == targetId;
            if (!isTargetSelf)
            {
                if (src.Kind == "genre")
                {
                    await ExecuteAsync(connection, tx, "DELETE FROM MovieGenres WHERE GenreId=$id", ("$id", src.Id));
                    await ExecuteAsync(connection, tx, "DELETE FROM Genres WHERE Id=$id", ("$id", src.Id));
                    if (hasFavorites) await ExecuteAsync(connection, tx, "DELETE FROM EntityFavorites WHERE EntityType='genre' AND EntityId=$id", ("$id", src.Id));
                }
                else
                {
                    await ExecuteAsync(connection, tx, "DELETE FROM MovieTags WHERE TagId=$id", ("$id", src.Id));
                    await ExecuteAsync(connection, tx, "DELETE FROM TagSortCache WHERE TagId=$id", ("$id", src.Id));
                    await ExecuteAsync(connection, tx, "DELETE FROM Tags WHERE Id=$id", ("$id", src.Id));
                    if (hasFavorites) await ExecuteAsync(connection, tx, "DELETE FROM EntityFavorites WHERE EntityType='tag' AND EntityId=$id", ("$id", src.Id));
                }
                if (src.Norm.Length > 0 && !(src.Kind == targetKind && string.Equals(src.Norm, targetNorm, StringComparison.OrdinalIgnoreCase)))
                {
                    rules.MergeRedirects[TagGovernanceStore.RedirectKey(src.Kind, src.Norm)] =
                        new TagMergeRedirectRule(targetKind, targetName, targetKind == "tag" ? resolvedCategoryId : null);
                }
            }
        }
        if (targetKind == "tag")
            await ExecuteAsync(connection, tx, "DELETE FROM TagSortCache WHERE TagId=$id", ("$id", targetId));
        await TagGovernanceStore.SaveRulesAsync(connection, tx, rules, token);

        long finalCount = targetKind == "genre"
            ? await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM MovieGenres WHERE GenreId=$id", ("$id", targetId))
            : await ScalarAsync(connection, tx, "SELECT COUNT(*) FROM MovieTags WHERE TagId=$id", ("$id", targetId));
        await tx.CommitAsync(token);
        LibraryCacheVersion.BumpMetadata(databasePath);
        SmartOrganizationReader.Invalidate(databasePath);
        return new(true, $"已将 {loadedSources.Count} 个标签合并到「{targetName}」（共关联 {finalCount} 部影片），后续同步与 NFO 导入将自动归并防复活。", targetKind, targetId, finalCount, loadedSources.Count);
    }

    public async Task<TagDuplicatePreviewDto> PreviewDuplicateTagsAsync(CancellationToken token = default, bool includeCustomTagsInCrossSource = false)
    {
        var genreItems = new List<TagDuplicateItemDto>();
        var nfoItems = new List<TagDuplicateItemDto>();
        var customItems = new List<TagDuplicateItemDto>();

        await using (var connection = await OpenAsync(SqliteOpenMode.ReadOnly))
        {
            await using (var gCmd = connection.CreateCommand())
            {
                gCmd.CommandText = """
                    SELECT g.Id, g.Name, COUNT(DISTINCT mg.MovieId)
                      FROM Genres g
                      LEFT JOIN MovieGenres mg ON mg.GenreId = g.Id
                     GROUP BY g.Id, g.Name
                     ORDER BY g.Id
                    """;
                await using var reader = await gCmd.ExecuteReaderAsync(token);
                while (await reader.ReadAsync(token))
                {
                    string name = (reader.IsDBNull(1) ? "" : reader.GetString(1)).Trim();
                    if (name.Length == 0) continue;
                    genreItems.Add(new("genre", reader.GetInt64(0), name, reader.GetInt64(2), null, "同步标签", "genre"));
                }
            }

            bool hasCategories = await SqlitePriority.TableExistsAsync(connection, "TagCategories", token);
            bool hasCategoryIdCol = hasCategories && await SqlitePriority.ColumnExistsAsync(connection, "Tags", "CategoryId", token);
            await using (var tCmd = connection.CreateCommand())
            {
                tCmd.CommandText = hasCategoryIdCol
                    ? """
                        SELECT t.Id, t.Name, COUNT(DISTINCT mt.MovieId), t.CategoryId, COALESCE(c.Name, ''), COALESCE(c.IsSystem, 0), COALESCE(t.Source, '')
                          FROM Tags t
                          LEFT JOIN MovieTags mt ON mt.TagId = t.Id
                          LEFT JOIN TagCategories c ON c.Id = t.CategoryId
                         WHERE t.Source IN ('User','LegacyLabel','NFO')
                           AND t.Name NOT IN ('已收藏','我的收藏','新加入')
                         GROUP BY t.Id, t.Name, t.CategoryId, c.Name, c.IsSystem, t.Source
                         ORDER BY t.Id
                        """
                    : """
                        SELECT t.Id, t.Name, COUNT(DISTINCT mt.MovieId), NULL, '', 0, COALESCE(t.Source, '')
                          FROM Tags t
                          LEFT JOIN MovieTags mt ON mt.TagId = t.Id
                         WHERE t.Source IN ('User','LegacyLabel','NFO')
                           AND t.Name NOT IN ('已收藏','我的收藏','新加入')
                         GROUP BY t.Id, t.Name, t.Source
                         ORDER BY t.Id
                        """;
                await using var reader = await tCmd.ExecuteReaderAsync(token);
                while (await reader.ReadAsync(token))
                {
                    string name = (reader.IsDBNull(1) ? "" : reader.GetString(1)).Trim();
                    if (name.Length == 0) continue;
                    long isSystem = reader.IsDBNull(5) ? 0 : reader.GetInt64(5);
                    if (isSystem == 1 || name is "一星" or "二星" or "三星" or "四星" or "五星")
                        continue;
                    long? rawCatId = reader.IsDBNull(3) ? null : reader.GetInt64(3);
                    string catName = reader.IsDBNull(4) ? "" : reader.GetString(4).Trim();
                    bool hasValidCategory = rawCatId is > 0 && catName.Length > 0;
                    if (hasValidCategory)
                    {
                        customItems.Add(new("tag", reader.GetInt64(0), name, reader.GetInt64(2), rawCatId, catName, "custom_tag"));
                    }
                    else
                    {
                        nfoItems.Add(new("tag", reader.GetInt64(0), name, reader.GetInt64(2), null, "NFO 导入（未分类）", "nfo_tag"));
                    }
                }
            }
        }

        var groups = new List<TagDuplicateGroupDto>();
        groups.AddRange(BuildDuplicateGroupsForScope(genreItems, "synced", requireCrossSource: false));
        groups.AddRange(BuildDuplicateGroupsForScope(nfoItems, "nfo", requireCrossSource: false));
        var crossItems = new List<TagDuplicateItemDto>(genreItems.Count + nfoItems.Count + (includeCustomTagsInCrossSource ? customItems.Count : 0));
        if (includeCustomTagsInCrossSource)
            crossItems.AddRange(customItems);
        crossItems.AddRange(genreItems);
        crossItems.AddRange(nfoItems);
        groups.AddRange(BuildDuplicateGroupsForScope(crossItems, "cross_source", requireCrossSource: true));

        int redundant = groups.Sum(g => Math.Max(0, g.Items.Count - 1));
        return new(groups, groups.Count, redundant);
    }

    private static List<TagDuplicateGroupDto> BuildDuplicateGroupsForScope(
        IReadOnlyList<TagDuplicateItemDto> pool,
        string scope,
        bool requireCrossSource)
    {
        int n = pool.Count;
        if (n < 2) return [];

        int[] parent = Enumerable.Range(0, n).ToArray();
        int Find(int x)
        {
            while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; }
            return x;
        }
        void Union(int a, int b)
        {
            int ra = Find(a), rb = Find(b);
            if (ra != rb) parent[rb] = ra;
        }

        void RegisterBuckets(Func<TagDuplicateItemDto, string?> keySelector)
        {
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < n; i++)
            {
                string? k = keySelector(pool[i]);
                if (string.IsNullOrWhiteSpace(k)) continue;
                if (map.TryGetValue(k, out int first))
                    Union(first, i);
                else
                    map[k] = i;
            }
        }

        RegisterBuckets(item => TagGovernanceStore.NormalizeName(item.Name));
        RegisterBuckets(item => CanonicalScriptKey(item.Name));
        RegisterBuckets(item => LookupSynonymKey(item.Name));

        var clusters = new Dictionary<int, List<int>>();
        for (int i = 0; i < n; i++)
        {
            int r = Find(i);
            if (!clusters.TryGetValue(r, out var list)) clusters[r] = list = [];
            list.Add(i);
        }

        var groups = new List<TagDuplicateGroupDto>();
        foreach (List<int> indices in clusters.Values)
        {
            if (indices.Count < 2) continue;
            var groupItems = indices
                .Select(idx => pool[idx])
                .OrderByDescending(i => SourcePriority(i.SourceKind))
                .ThenByDescending(i => i.MovieCount)
                .ThenBy(i => i.Id)
                .ToList();

            if (requireCrossSource)
            {
                int distinctSources = groupItems.Select(i => i.SourceKind).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                if (distinctSources < 2) continue;
            }

            string reason = ResolveClusterReason(groupItems);
            string reasonLabel = scope == "cross_source"
                ? reason switch
                {
                    "exact_cross_type" => "跨源同名",
                    "script_variant" => "跨源简繁等价",
                    _ => "跨源中日同义",
                }
                : reason switch
                {
                    "exact_cross_type" => "同名重复",
                    "script_variant" => "简繁/异体等价",
                    _ => "中日同义词",
                };

            TagDuplicateItemDto suggested = scope == "cross_source"
                ? PickSuggestedCrossSourceTarget(groupItems)
                : PickSuggestedTarget(groupItems);
            string groupKey = $"{scope}:{reason}:{suggested.Kind}:{suggested.Id}:{string.Join(",", groupItems.Select(x => $"{x.Kind[0]}{x.Id}"))}";
            // Tab 1 (synced) & Tab 2 (nfo) default checked; Tab 3 (cross_source) default UNCHECKED to protect custom tags.
            bool defaultSelected = scope != "cross_source";
            groups.Add(new(
                groupKey,
                reason,
                reasonLabel,
                suggested.Kind,
                suggested.Id,
                suggested.Name,
                suggested.Kind == "tag" ? suggested.CategoryId : null,
                defaultSelected,
                groupItems,
                scope));
        }

        return groups
            .OrderBy(g => g.Reason == "exact_cross_type" ? 0 : g.Reason == "script_variant" ? 1 : 2)
            .ThenByDescending(g => g.Items.Sum(i => i.MovieCount))
            .ToList();
    }

    private static int SourcePriority(string sourceKind) => sourceKind switch
    {
        "custom_tag" => 3,
        "genre" => 2,
        _ => 1,
    };

    private static TagDuplicateItemDto PickSuggestedCrossSourceTarget(IReadOnlyList<TagDuplicateItemDto> items)
    {
        // Safe default for cross-source merge: ALWAYS keep custom_tag over genre over nfo_tag,
        // so user-organized custom tags are never overwritten by synced/NFO tags by default.
        return items
            .OrderByDescending(i => SourcePriority(i.SourceKind))
            .ThenByDescending(i => ScoreDisplayName(i.Name))
            .ThenByDescending(i => i.MovieCount)
            .ThenBy(i => i.Id)
            .First();
    }

    public async Task<TagDuplicateApplyResult> ApplyDuplicateTagsAsync(TagDuplicateApplyCommand input, CancellationToken token = default)
    {
        IReadOnlyList<TagDuplicateApplyGroupCommand> groups = input?.Groups ?? [];
        if (groups.Count == 0)
            return new(0, 0, 0, [], "未选择需要合并的重复标签组。");

        int mergedGroups = 0;
        int mergedSources = 0;
        int failedGroups = 0;
        var errors = new List<string>();
        foreach (TagDuplicateApplyGroupCommand group in groups)
        {
            try
            {
                TagCrossMergeResult res = await CrossMergeAsync(
                    new TagCrossMergeCommand(group.Sources, group.TargetKind, group.TargetName, group.TargetCategoryId),
                    token);
                if (res.Changed)
                {
                    mergedGroups++;
                    mergedSources += res.MergedSources;
                }
            }
            catch (Exception ex)
            {
                failedGroups++;
                errors.Add($"「{group.TargetName}」：{ex.Message}");
            }
        }

        string msg = failedGroups == 0
            ? $"已完成 {mergedGroups} 组重复标签合并（共归并 {mergedSources} 个标签），并写入防复活规则。"
            : $"已合并 {mergedGroups} 组，{failedGroups} 组失败。";
        return new(mergedGroups, mergedSources, failedGroups, errors, msg);
    }

    private static string ResolveClusterReason(IReadOnlyList<TagDuplicateItemDto> items)
    {
        var exactKeys = items.Select(i => TagGovernanceStore.NormalizeName(i.Name)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        if (exactKeys == 1) return "exact_cross_type";
        var scriptKeys = items.Select(i => CanonicalScriptKey(i.Name)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        if (scriptKeys == 1) return "script_variant";
        return "jp_cn_synonym";
    }

    private static TagDuplicateItemDto PickSuggestedTarget(IReadOnlyList<TagDuplicateItemDto> items)
    {
        // Prefer: (1) Simplified Chinese over Japanese kana/Traditional, (2) higher movie count, (3) user tag if tied.
        return items
            .OrderByDescending(i => ScoreDisplayName(i.Name))
            .ThenByDescending(i => i.MovieCount)
            .ThenBy(i => i.Kind == "tag" ? 0 : 1)
            .ThenBy(i => i.Id)
            .First();
    }

    private static int ScoreDisplayName(string name)
    {
        bool hasKana = name.Any(c => (c >= '\u3040' && c <= '\u309F') || (c >= '\u30A0' && c <= '\u30FF'));
        bool hasTrad = name.Any(c => ScriptFoldMap.ContainsKey(c));
        if (!hasKana && !hasTrad) return 3;
        if (!hasKana) return 2;
        return 1;
    }

    internal static string CanonicalScriptKey(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string trimmed = raw.Trim().Normalize(System.Text.NormalizationForm.FormKC);
        var sb = new System.Text.StringBuilder(trimmed.Length);
        foreach (char c in trimmed)
        {
            if (char.IsWhiteSpace(c) || c is '・' or '·' or '-' or '_' or '/' or '（' or '）' or '(' or ')')
                continue;
            char mapped = ScriptFoldMap.TryGetValue(c, out char folded) ? folded : char.ToLowerInvariant(c);
            sb.Append(mapped);
        }
        return sb.ToString();
    }

    private static string? LookupSynonymKey(string raw)
    {
        string key = CanonicalScriptKey(raw);
        if (key.Length == 0) return null;
        return CuratedSynonymGroups.TryGetValue(key, out string? group) ? group : null;
    }

    private static readonly Dictionary<char, char> ScriptFoldMap = new()
    {
        ['単'] = '单', ['單'] = '单', ['體'] = '体', ['時'] = '时', ['間'] = '间',
        ['無'] = '无', ['碼'] = '码', ['顔'] = '颜', ['顏'] = '颜', ['畫'] = '画',
        ['質'] = '质', ['實'] = '实', ['學'] = '学', ['戲'] = '戏', ['劇'] = '剧',
        ['連'] = '连', ['褲'] = '裤', ['襪'] = '袜', ['觀'] = '观', ['視'] = '视',
        ['稱'] = '称', ['攝'] = '摄', ['撮'] = '摄', ['婦'] = '妇', ['馬'] = '马',
        ['賽'] = '赛', ['數'] = '数', ['藝'] = '艺', ['裝'] = '装', ['戀'] = '恋',
        ['電'] = '电', ['獨'] = '独', ['專'] = '专', ['條'] = '条', ['餘'] = '余',
        ['長'] = '长', ['姉'] = '姐', ['黒'] = '黑', ['変'] = '变', ['処'] = '处',
        ['嬢'] = '娘', ['満'] = '满', ['広'] = '广', ['楽'] = '乐', ['売'] = '卖',
        ['発'] = '发', ['経'] = '经', ['総'] = '总', ['編'] = '编', ['歳'] = '岁',
        ['愛'] = '爱', ['夢'] = '梦', ['輪'] = '轮', ['姦'] = '奸', ['亂'] = '乱',
        ['濫'] = '滥', ['絲'] = '丝', ['內'] = '内', ['腳'] = '脚', ['雙'] = '双',
        ['對'] = '对', ['國'] = '国', ['産'] = '产', ['錄'] = '录', ['紀'] = '纪',
        ['網'] = '网', ['紅'] = '红', ['綁'] = '绑', ['縛'] = '缚', ['調'] = '调',
        ['蕩'] = '荡', ['癡'] = '痴', ['絕'] = '绝', ['頂'] = '顶', ['極'] = '极',
        ['開'] = '开', ['關'] = '关', ['門'] = '门', ['問'] = '问', ['題'] = '题',
        ['點'] = '点', ['線'] = '线', ['頭'] = '头', ['髮'] = '发', ['臉'] = '脸',
        ['陰'] = '阴', ['陽'] = '阳', ['氣'] = '气', ['聲'] = '声', ['聽'] = '听',
        ['說'] = '说', ['話'] = '话', ['語'] = '语', ['讀'] = '读', ['寫'] = '写',
        ['書'] = '书', ['圖'] = '图', ['頻'] = '频', ['號'] = '号', ['頁'] = '页',
        ['檔'] = '档', ['資'] = '资', ['庫'] = '库', ['區'] = '区', ['組'] = '组',
        ['類'] = '类', ['種'] = '种', ['樣'] = '样', ['標'] = '标', ['籤'] = '签',
        ['記'] = '记', ['誌'] = '志', ['詳'] = '详', ['簡'] = '简', ['備'] = '备',
        ['註'] = '注', ['詞'] = '词', ['節'] = '节', ['場'] = '场', ['鏡'] = '镜',
        ['幀'] = '帧', ['鐘'] = '钟', ['週'] = '周', ['後'] = '后', ['裏'] = '里',
        ['雜'] = '杂', ['舊'] = '旧', ['寬'] = '宽', ['淺'] = '浅', ['濃'] = '浓',
        ['輕'] = '轻', ['遠'] = '远', ['強'] = '强', ['軟'] = '软', ['熱'] = '热',
        ['溫'] = '温', ['涼'] = '凉', ['乾'] = '干', ['濕'] = '湿', ['藍'] = '蓝',
        ['綠'] = '绿', ['黃'] = '黄', ['銀'] = '银', ['騎'] = '骑', ['乗'] = '乘',
        ['軌'] = '轨', ['嬌'] = '娇', ['癮'] = '瘾', ['競'] = '竞', ['業'] = '业',
        ['偽'] = '伪', ['僅'] = '仅',
    };

    private static readonly Dictionary<string, string> CuratedSynonymGroups = BuildSynonymMap(
    [
        ("syn:creampie", ["中出し", "中出"]),
        ("syn:squirt", ["潮吹き", "潮吹"]),
        ("syn:slender", ["スレンダー", "苗条"]),
        ("syn:jk", ["女子校生", "高中女生"]),
        ("syn:jd", ["女子大生", "女大学生"]),
        ("syn:drama", ["ドラマ", "剧情", "戏剧"]),
        ("syn:documentary", ["ドキュメンタリー", "纪录片"]),
        ("syn:cosplay", ["コスプレ", "角色扮演"]),
        ("syn:pantyhose", ["パンストタイツ", "丝袜", "连裤袜"]),
        ("syn:oral", ["フェラ", "口交"]),
        ("syn:paizuri", ["パイズリ", "乳交"]),
        ("syn:shaved", ["パイパン", "バイパン", "白虎", "无毛"]),
        ("syn:toy", ["おもちゃ", "玩具"]),
        ("syn:solo", ["オナニー", "自慰"]),
        ("syn:handjob", ["手コキ", "打手枪"]),
        ("syn:best", ["ベスト総集編", "合集"]),
        ("syn:debut", ["デビュー作品", "首次亮相"]),
        ("syn:married", ["人妻主婦", "人妻", "已婚妇女"]),
        ("syn:older_sister", ["お姉さん", "姐姐"]),
        ("syn:swimsuit", ["競泳スクール水着", "学校泳装"]),
        ("syn:idol", ["アイドル芸能人", "偶像艺人"]),
        ("syn:group", ["3p4p", "多p", "多人"]),
        ("syn:mature", ["熟女", "成熟的女人"]),
        ("syn:hd", ["ハイビジョン", "高清", "高画质"]),
        ("syn:pov", ["主観", "主观视角", "第一人称摄影"]),
        ("syn:cunnilingus", ["クンニ", "舔阴"]),
        ("syn:deepthroat", ["イラマチオ", "深喉"]),
        ("syn:cowgirl", ["騎乗位", "女上位"]),
        ("syn:kiss", ["キス接吻", "接吻"]),
        ("syn:voyeur", ["盗撮のぞき", "偷拍"]),
        ("syn:bondage", ["拘束", "捆绑"]),
        ("syn:amateur", ["素人", "业余"]),
        ("syn:uncensored", ["無修正", "无码"]),
        ("syn:hours4", ["4時間以上作品", "4小时以上作品"]),
    ]);

    private static Dictionary<string, string> BuildSynonymMap((string Group, string[] Terms)[] defs)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach ((string group, string[] terms) in defs)
        {
            foreach (string term in terms)
            {
                string folded = CanonicalScriptKey(term);
                if (folded.Length > 0) map[folded] = group;
            }
        }
        return map;
    }

    public async Task<long[]> ReadTagMovieIdsAsync(long tagId, CancellationToken token = default)
    {
        if (tagId <= 0) return [];
        await using var connection = await OpenAsync(SqliteOpenMode.ReadOnly);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT MovieId FROM MovieTags WHERE TagId=$id ORDER BY MovieId";
        command.Parameters.AddWithValueSafe("$id", tagId);
        var ids = new List<long>();
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) ids.Add(reader.GetInt64(0));
        return ids.ToArray();
    }

    private async Task<SqliteConnection> OpenAsync(SqliteOpenMode mode = SqliteOpenMode.ReadWrite)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = mode, Cache = SqliteCacheMode.Private }.ToString());
        await c.OpenAsync();
        await SqlitePriority.ConfigureForegroundConnectionAsync(c, mode);
        return c;
    }
    private static string Validate(string? value) { string result = value?.Trim() ?? ""; if (result.Length is < 1 or > 100) throw new ArgumentException("分类或标签名称不能为空且不能超过 100 个字符。"); return result; }
    private static async Task<long> ScalarAsync(SqliteConnection c, System.Data.Common.DbTransaction? tx, string sql, params (string Name, object? Value)[] args) { await using var cmd = c.CreateCommand(); cmd.Transaction = (SqliteTransaction?)tx; cmd.CommandText = sql; foreach (var a in args) cmd.Parameters.AddWithValueSafe(a.Name, a.Value ?? DBNull.Value); return Convert.ToInt64(await cmd.ExecuteScalarAsync() ?? 0); }
    private static async Task<string> ScalarStringAsync(SqliteConnection c, System.Data.Common.DbTransaction? tx, string sql, params (string Name, object? Value)[] args) { await using var cmd = c.CreateCommand(); cmd.Transaction = (SqliteTransaction?)tx; cmd.CommandText = sql; foreach (var a in args) cmd.Parameters.AddWithValueSafe(a.Name, a.Value ?? DBNull.Value); return Convert.ToString(await cmd.ExecuteScalarAsync()) ?? ""; }
    private static async Task ExecuteAsync(SqliteConnection c, System.Data.Common.DbTransaction? tx, string sql, params (string Name, object? Value)[] args) { await using var cmd = c.CreateCommand(); cmd.Transaction = (SqliteTransaction?)tx; cmd.CommandText = sql; foreach (var a in args) cmd.Parameters.AddWithValueSafe(a.Name, a.Value ?? DBNull.Value); await cmd.ExecuteNonQueryAsync(); }
}
