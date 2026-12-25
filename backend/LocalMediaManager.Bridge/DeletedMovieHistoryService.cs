using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record DeletedMovieHistoryItemDto(
    long Id,
    string NormalizedCode,
    string DisplayCode,
    string Title,
    string Actors,
    double? LastRating,
    string LibraryName,
    string SourceLibraryType,
    string Reason,
    string DeletedAt,
    string UpdatedAt);

public sealed record DeletedMovieHistoryPageDto(
    int Total,
    IReadOnlyList<DeletedMovieHistoryItemDto> Items);

public sealed record AddDeletedMovieHistoryCommand(
    string Code,
    string? Title = null,
    string? Actors = null,
    double? LastRating = null,
    string? Reason = null);

public sealed record CodeCheckRequest(IReadOnlyList<string> Codes);

public sealed record CodeCheckItemDto(
    string InputCode,
    string NormalizedCode,
    string Status,
    long? MovieId = null,
    double? Rating = null,
    string? Title = null,
    string? Actors = null,
    string? DeletedAt = null,
    double? LastRating = null,
    string? Reason = null,
    string? LibraryName = null,
    bool HasSubtitle = false,
    bool IsUncensored = false,
    bool Is4k = false);

public sealed record CodeCheckResponseDto(
    IReadOnlyList<CodeCheckItemDto> Items,
    int OwnedCount,
    int DeletedCount,
    int NotOwnedCount);

public sealed record ImportHistoricalDeletedCommand(
    bool PreviewOnly = true,
    bool IncludeAuditLogs = true,
    bool IncludeLegacyRatingMemory = false);

public sealed record ImportHistoricalDeletedResultDto(
    bool PreviewOnly,
    int AuditCandidates,
    int LegacyRatingCandidates,
    int TotalImportable,
    int ImportedCount,
    int SkippedOwnedCount,
    int SkippedExistingCount,
    int SkippedNonCodeCount,
    IReadOnlyList<string> SampleCodes,
    string Message);

public sealed partial class DeletedMovieHistoryService(string databasePath, IMovieNumberExtractor? numberExtractor = null)
{
    public const string TableName = "DeletedMovieHistory";

    [GeneratedRegex(@"[\s\-_]+", RegexOptions.Compiled)]
    private static partial Regex CompactRegex();

    [GeneratedRegex(@"[A-Za-z0-9]", RegexOptions.Compiled)]
    private static partial Regex HasAlphaNumRegex();

    public static string NormalizeCode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string trimmed = raw.Trim().Trim('[', ']', '(', ')', '【', '】', '《', '》');
        trimmed = Regex.Replace(trimmed, @"\s+", " ").Trim();
        return trimmed.ToUpperInvariant();
    }

    public static string CompactCode(string? raw)
    {
        string normalized = NormalizeCode(raw);
        if (normalized.Length == 0) return string.Empty;
        return CompactRegex().Replace(normalized, "");
    }

    public static bool IsValidRecordableCode(string? code)
    {
        string norm = NormalizeCode(code);
        if (norm.Length < 2 || norm.Length > 64) return false;
        if (norm.StartsWith('#')) return false;
        if (norm is "UNKNOWN" or "NONE" or "NULL" or "N/A") return false;
        return HasAlphaNumRegex().IsMatch(norm);
    }

    public static async Task<int> CountRecordableMoviesAsync(
        SqliteConnection connection,
        IReadOnlyList<long> movieIds,
        string mode,
        CancellationToken token = default)
    {
        if (movieIds.Count == 0) return 0;
        if (!await SqlitePriority.TableExistsAsync(connection, "Movies", token)) return 0;
        bool hasLibraries = await SqlitePriority.TableExistsAsync(connection, "Libraries", token);
        if (!hasLibraries) return 0;

        bool hasLibraryType = await SqlitePriority.ColumnExistsAsync(connection, "Libraries", "LibraryType", token);
        bool hasReadOnlyCol = await SqlitePriority.ColumnExistsAsync(connection, "Libraries", "IsReadOnlySidecar", token);
        bool hasFolderCol = await SqlitePriority.ColumnExistsAsync(connection, "Libraries", "IsFolderCollection", token);
        bool isReadOnlyRemoval = string.Equals(mode, "metadata", StringComparison.OrdinalIgnoreCase);

        string libTypeExpr = hasLibraryType ? "COALESCE(l.LibraryType, 'Standard')" : "'Standard'";
        string readOnlyExpr = hasReadOnlyCol ? "COALESCE(l.IsReadOnlySidecar, 0)" : "0";
        string folderExpr = hasFolderCol ? "COALESCE(l.IsFolderCollection, 0)" : "0";

        await using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText = $"""
            SELECT DISTINCT m.Id, COALESCE(m.Code, ''), {libTypeExpr}, {folderExpr}, {readOnlyExpr}
              FROM Movies m
              JOIN MediaFiles mf ON mf.MovieId = m.Id AND mf.MediaType = 'Video'
              JOIN Libraries l ON l.Id = mf.LibraryId
             WHERE m.Id IN (SELECT value FROM json_each($ids))
            """;
        cmd.Parameters.AddWithValueSafe("$ids", JsonSerializer.Serialize(movieIds));
        var eligibleMovieIds = new HashSet<long>();
        await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) {
            long mid = reader.GetInt64(0);
            string code = reader.IsDBNull(1) ? "" : reader.GetString(1);
            if (!IsValidRecordableCode(code)) continue;
            LibraryType effectiveType = MediaLibraryType.ResolveEffectiveType(
                reader.IsDBNull(2) ? "Standard" : reader.GetString(2),
                reader.GetInt64(3) == 1,
                reader.GetInt64(4) == 1);
            bool matches = isReadOnlyRemoval
                ? effectiveType == LibraryType.Imported
                : effectiveType == LibraryType.Standard;
            if (matches) eligibleMovieIds.Add(mid);
        }
        return eligibleMovieIds.Count;
    }

    public static async Task<int> RecordMoviesBeforeDeleteInTransactionAsync(
        SqliteConnection connection,
        SqliteTransaction? tx,
        IReadOnlyList<long> movieIds,
        string mode,
        CancellationToken token = default,
        string? defaultReason = null)
    {
        if (movieIds.Count == 0) return 0;
        if (!await SqlitePriority.TableExistsAsync(connection, TableName, token, tx)) return 0;

        bool hasLibraryType = await SqlitePriority.ColumnExistsAsync(connection, "Libraries", "LibraryType", token, tx);
        bool hasReadOnlyCol = await SqlitePriority.ColumnExistsAsync(connection, "Libraries", "IsReadOnlySidecar", token, tx);
        bool hasFolderCol = await SqlitePriority.ColumnExistsAsync(connection, "Libraries", "IsFolderCollection", token, tx);
        bool isReadOnlyRemoval = string.Equals(mode, "metadata", StringComparison.OrdinalIgnoreCase);

        string libTypeExpr = hasLibraryType ? "COALESCE(l.LibraryType, 'Standard')" : "'Standard'";
        string readOnlyExpr = hasReadOnlyCol ? "COALESCE(l.IsReadOnlySidecar, 0)" : "0";
        string folderExpr = hasFolderCol ? "COALESCE(l.IsFolderCollection, 0)" : "0";

        bool hasUserState = await SqlitePriority.TableExistsAsync(connection, "UserMovieState", token, tx);
        string userStateJoin = hasUserState ? "LEFT JOIN UserMovieState s ON s.MovieId = m.Id" : "";
        string ratingExpr = hasUserState
            ? "CASE WHEN COALESCE(s.HasUserRating, 0) = 1 AND COALESCE(s.UserRating, 0) > 0 THEN s.UserRating ELSE NULL END"
            : "NULL";

        var snapshots = new Dictionary<long, (string Code, string Title, double? Rating, string LibName, string LibType)>();
        await using (SqliteCommand q = connection.CreateCommand()) {
            q.Transaction = tx;
            q.CommandText = $"""
                SELECT m.Id,
                       COALESCE(m.Code, ''),
                       COALESCE(m.Title, ''),
                       {ratingExpr},
                       COALESCE(l.Name, ''),
                       {libTypeExpr},
                       {folderExpr},
                       {readOnlyExpr}
                  FROM Movies m
                  {userStateJoin}
                  JOIN MediaFiles mf ON mf.MovieId = m.Id AND mf.MediaType = 'Video'
                  JOIN Libraries l ON l.Id = mf.LibraryId
                 WHERE m.Id IN (SELECT value FROM json_each($ids))
                 ORDER BY mf.IsPrimary DESC, mf.Id ASC
                """;
            q.Parameters.AddWithValueSafe("$ids", JsonSerializer.Serialize(movieIds));
            await using SqliteDataReader r = await q.ExecuteReaderAsync(token);
            while (await r.ReadAsync(token)) {
                long movieId = r.GetInt64(0);
                if (snapshots.ContainsKey(movieId)) continue;
                string code = r.IsDBNull(1) ? "" : r.GetString(1);
                if (!IsValidRecordableCode(code)) continue;
                LibraryType effectiveType = MediaLibraryType.ResolveEffectiveType(
                    r.IsDBNull(5) ? "Standard" : r.GetString(5),
                    r.GetInt64(6) == 1,
                    r.GetInt64(7) == 1);
                bool matches = isReadOnlyRemoval
                    ? effectiveType == LibraryType.Imported
                    : effectiveType == LibraryType.Standard;
                if (!matches) continue;
                string title = r.IsDBNull(2) ? "" : r.GetString(2).Trim();
                double? rating = r.IsDBNull(3) ? null : r.GetDouble(3);
                string libName = r.IsDBNull(4) ? "" : r.GetString(4).Trim();
                snapshots[movieId] = (code.Trim(), title, rating is > 0 ? rating : null, libName, effectiveType.ToString());
            }
        }

        if (snapshots.Count == 0) return 0;

        var actorsByMovie = new Dictionary<long, List<string>>();
        if (await SqlitePriority.TableExistsAsync(connection, "MovieActors", token, tx)
            && await SqlitePriority.TableExistsAsync(connection, "Actors", token, tx)) {
            await using SqliteCommand aq = connection.CreateCommand();
            aq.Transaction = tx;
            aq.CommandText = """
                SELECT ma.MovieId, COALESCE(a.Name, '')
                  FROM MovieActors ma
                  JOIN Actors a ON a.Id = ma.ActorId
                 WHERE ma.MovieId IN (SELECT value FROM json_each($ids))
                 ORDER BY ma.MovieId, ma.SortOrder, ma.ActorId
                """;
            aq.Parameters.AddWithValueSafe("$ids", JsonSerializer.Serialize(snapshots.Keys.ToArray()));
            await using SqliteDataReader ar = await aq.ExecuteReaderAsync(token);
            while (await ar.ReadAsync(token)) {
                long mid = ar.GetInt64(0);
                string name = ar.IsDBNull(1) ? "" : ar.GetString(1).Trim();
                if (name.Length == 0) continue;
                if (!actorsByMovie.TryGetValue(mid, out var list)) actorsByMovie[mid] = list = [];
                if (list.Count < 4 && !list.Contains(name, StringComparer.OrdinalIgnoreCase))
                    list.Add(name);
            }
        }

        string now = DateTimeOffset.UtcNow.ToString("O");
        string reason = string.IsNullOrWhiteSpace(defaultReason)
            ? (isReadOnlyRemoval ? "只读资料库移除" : "删除影片")
            : defaultReason.Trim();

        int written = 0;
        foreach ((long movieId, var snap) in snapshots) {
            string norm = NormalizeCode(snap.Code);
            if (norm.Length == 0) continue;
            string actors = actorsByMovie.TryGetValue(movieId, out var actorList) && actorList.Count > 0
                ? string.Join("、", actorList)
                : "";
            string shortTitle = snap.Title.Length > 120 ? snap.Title[..120] : snap.Title;
            await using SqliteCommand upsert = connection.CreateCommand();
            upsert.Transaction = tx;
            upsert.CommandText = """
                INSERT INTO DeletedMovieHistory(
                    NormalizedCode, DisplayCode, Title, Actors, LastRating,
                    LibraryName, SourceLibraryType, Reason, DeletedAt, UpdatedAt)
                VALUES($norm, $display, $title, $actors, $rating, $libName, $libType, $reason, $at, $at)
                ON CONFLICT(NormalizedCode) DO UPDATE SET
                    DisplayCode = excluded.DisplayCode,
                    Title = CASE WHEN excluded.Title <> '' THEN excluded.Title ELSE DeletedMovieHistory.Title END,
                    Actors = CASE WHEN excluded.Actors <> '' THEN excluded.Actors ELSE DeletedMovieHistory.Actors END,
                    LastRating = COALESCE(excluded.LastRating, DeletedMovieHistory.LastRating),
                    LibraryName = CASE WHEN excluded.LibraryName <> '' THEN excluded.LibraryName ELSE DeletedMovieHistory.LibraryName END,
                    SourceLibraryType = excluded.SourceLibraryType,
                    Reason = CASE WHEN excluded.Reason <> '' THEN excluded.Reason ELSE DeletedMovieHistory.Reason END,
                    DeletedAt = excluded.DeletedAt,
                    UpdatedAt = excluded.UpdatedAt
                """;
            upsert.Parameters.AddWithValueSafe("$norm", norm);
            upsert.Parameters.AddWithValueSafe("$display", snap.Code);
            upsert.Parameters.AddWithValueSafe("$title", shortTitle);
            upsert.Parameters.AddWithValueSafe("$actors", actors);
            upsert.Parameters.AddWithValueSafe("$rating", (object?)snap.Rating ?? DBNull.Value);
            upsert.Parameters.AddWithValueSafe("$libName", snap.LibName);
            upsert.Parameters.AddWithValueSafe("$libType", snap.LibType);
            upsert.Parameters.AddWithValueSafe("$reason", reason);
            upsert.Parameters.AddWithValueSafe("$at", now);
            await upsert.ExecuteNonQueryAsync(token);
            written++;
        }
        return written;
    }

    public static async Task RemoveByCodeInTransactionAsync(
        SqliteConnection connection,
        SqliteTransaction? tx,
        string? code,
        CancellationToken token = default)
    {
        string norm = NormalizeCode(code);
        if (norm.Length == 0) return;
        if (!await SqlitePriority.TableExistsAsync(connection, TableName, token, tx)) return;
        await using SqliteCommand cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM DeletedMovieHistory WHERE NormalizedCode = $norm";
        cmd.Parameters.AddWithValueSafe("$norm", norm);
        await cmd.ExecuteNonQueryAsync(token);
    }

    public async Task<DeletedMovieHistoryPageDto> ListAsync(string? query, int limit = 100, int offset = 0, CancellationToken token = default)
    {
        int safeLimit = Math.Clamp(limit, 1, 500);
        int safeOffset = Math.Max(0, offset);
        await using SqliteConnection conn = await OpenAsync(SqliteOpenMode.ReadOnly, token);
        if (!await SqlitePriority.TableExistsAsync(conn, TableName, token))
            return new(0, []);

        string trimmed = (query ?? "").Trim();
        string like = $"%{trimmed}%";
        string normLike = $"%{NormalizeCode(trimmed)}%";
        string where = trimmed.Length == 0
            ? ""
            : "WHERE NormalizedCode LIKE $normLike OR DisplayCode LIKE $like OR Title LIKE $like OR Actors LIKE $like OR Reason LIKE $like OR LibraryName LIKE $like";

        int total;
        await using (SqliteCommand countCmd = conn.CreateCommand()) {
            countCmd.CommandText = $"SELECT COUNT(*) FROM DeletedMovieHistory {where}";
            if (trimmed.Length > 0) {
                countCmd.Parameters.AddWithValueSafe("$like", like);
                countCmd.Parameters.AddWithValueSafe("$normLike", normLike);
            }
            total = Convert.ToInt32(await countCmd.ExecuteScalarAsync(token));
        }

        var items = new List<DeletedMovieHistoryItemDto>();
        await using (SqliteCommand listCmd = conn.CreateCommand()) {
            listCmd.CommandText = $"""
                SELECT Id, NormalizedCode, DisplayCode, Title, Actors, LastRating,
                       LibraryName, SourceLibraryType, Reason, DeletedAt, UpdatedAt
                  FROM DeletedMovieHistory
                  {where}
                 ORDER BY DeletedAt DESC, Id DESC
                 LIMIT $limit OFFSET $offset
                """;
            if (trimmed.Length > 0) {
                listCmd.Parameters.AddWithValueSafe("$like", like);
                listCmd.Parameters.AddWithValueSafe("$normLike", normLike);
            }
            listCmd.Parameters.AddWithValueSafe("$limit", safeLimit);
            listCmd.Parameters.AddWithValueSafe("$offset", safeOffset);
            await using SqliteDataReader r = await listCmd.ExecuteReaderAsync(token);
            while (await r.ReadAsync(token))
                items.Add(ReadItem(r));
        }
        return new(total, items);
    }

    public async Task<IReadOnlyList<DeletedMovieHistoryItemDto>> MatchQueryAsync(string? query, CancellationToken token = default)
    {
        string norm = NormalizeCode(query);
        string compact = CompactCode(query);
        if (norm.Length < 2 || compact.Length < 2) return [];

        await using SqliteConnection conn = await OpenAsync(SqliteOpenMode.ReadOnly, token);
        if (!await SqlitePriority.TableExistsAsync(conn, TableName, token))
            return [];

        var matches = new List<DeletedMovieHistoryItemDto>();
        await using (SqliteCommand cmd = conn.CreateCommand()) {
            cmd.CommandText = """
                SELECT Id, NormalizedCode, DisplayCode, Title, Actors, LastRating,
                       LibraryName, SourceLibraryType, Reason, DeletedAt, UpdatedAt
                  FROM DeletedMovieHistory
                 WHERE NormalizedCode = $norm
                    OR REPLACE(REPLACE(REPLACE(NormalizedCode, '-', ''), '_', ''), ' ', '') = $compact
                 ORDER BY DeletedAt DESC, Id DESC
                 LIMIT 5
                """;
            cmd.Parameters.AddWithValueSafe("$norm", norm);
            cmd.Parameters.AddWithValueSafe("$compact", compact);
            await using SqliteDataReader r = await cmd.ExecuteReaderAsync(token);
            while (await r.ReadAsync(token))
                matches.Add(ReadItem(r));
        }

        if (matches.Count == 0) return [];

        // If the query explicitly contains '-' or '_', preserve strict separator separation for uncensored codes (e.g. 052721-001 vs 052721_001).
        bool queryHasSep = norm.Contains('-') || norm.Contains('_');
        if (queryHasSep) {
            var exactOnly = matches.Where(m => string.Equals(m.NormalizedCode, norm, StringComparison.OrdinalIgnoreCase)).ToList();
            if (exactOnly.Count > 0) matches = exactOnly;
            else if (Regex.IsMatch(norm, @"^\d{6}[-_]\d{3}$")) return [];
        }

        // Exclude any code that is currently owned in Movies.
        var filtered = new List<DeletedMovieHistoryItemDto>(matches.Count);
        foreach (DeletedMovieHistoryItemDto item in matches) {
            await using SqliteCommand owned = conn.CreateCommand();
            owned.CommandText = "SELECT EXISTS(SELECT 1 FROM Movies WHERE UPPER(TRIM(COALESCE(Code,''))) = $code)";
            owned.Parameters.AddWithValueSafe("$code", item.NormalizedCode);
            bool isOwned = Convert.ToInt64(await owned.ExecuteScalarAsync(token)) != 0;
            if (!isOwned) filtered.Add(item);
        }
        return filtered;
    }

    public async Task<DeletedMovieHistoryItemDto> AddManualAsync(AddDeletedMovieHistoryCommand command, CancellationToken token = default)
    {
        if (!IsValidRecordableCode(command.Code))
            throw new ArgumentException("请输入有效的番号（例如 SSIS-001 或 FC2-PPV-123456）。");
        string display = command.Code.Trim();
        string norm = NormalizeCode(display);
        string title = (command.Title ?? "").Trim();
        if (title.Length > 120) title = title[..120];
        string actors = (command.Actors ?? "").Trim();
        if (actors.Length > 120) actors = actors[..120];
        double? rating = command.LastRating is >= 0.5 and <= 5.0 ? Math.Round(command.LastRating.Value, 1) : null;
        string reason = string.IsNullOrWhiteSpace(command.Reason) ? "手动添加避雷" : command.Reason.Trim();
        if (reason.Length > 120) reason = reason[..120];
        string now = DateTimeOffset.UtcNow.ToString("O");

        await using SqliteConnection conn = await OpenAsync(SqliteOpenMode.ReadWrite, token);
        await using SqliteCommand upsert = conn.CreateCommand();
        upsert.CommandText = """
            INSERT INTO DeletedMovieHistory(
                NormalizedCode, DisplayCode, Title, Actors, LastRating,
                LibraryName, SourceLibraryType, Reason, DeletedAt, UpdatedAt)
            VALUES($norm, $display, $title, $actors, $rating, '', 'Manual', $reason, $at, $at)
            ON CONFLICT(NormalizedCode) DO UPDATE SET
                DisplayCode = excluded.DisplayCode,
                Title = CASE WHEN excluded.Title <> '' THEN excluded.Title ELSE DeletedMovieHistory.Title END,
                Actors = CASE WHEN excluded.Actors <> '' THEN excluded.Actors ELSE DeletedMovieHistory.Actors END,
                LastRating = COALESCE(excluded.LastRating, DeletedMovieHistory.LastRating),
                Reason = excluded.Reason,
                UpdatedAt = excluded.UpdatedAt;
            SELECT Id, NormalizedCode, DisplayCode, Title, Actors, LastRating,
                   LibraryName, SourceLibraryType, Reason, DeletedAt, UpdatedAt
              FROM DeletedMovieHistory WHERE NormalizedCode = $norm LIMIT 1;
            """;
        upsert.Parameters.AddWithValueSafe("$norm", norm);
        upsert.Parameters.AddWithValueSafe("$display", display);
        upsert.Parameters.AddWithValueSafe("$title", title);
        upsert.Parameters.AddWithValueSafe("$actors", actors);
        upsert.Parameters.AddWithValueSafe("$rating", (object?)rating ?? DBNull.Value);
        upsert.Parameters.AddWithValueSafe("$reason", reason);
        upsert.Parameters.AddWithValueSafe("$at", now);
        await using SqliteDataReader r = await upsert.ExecuteReaderAsync(token);
        if (!await r.ReadAsync(token))
            throw new InvalidOperationException("写入已删番号记录失败。");
        return ReadItem(r);
    }

    public async Task<bool> DeleteByIdAsync(long id, CancellationToken token = default)
    {
        if (id <= 0) return false;
        await using SqliteConnection conn = await OpenAsync(SqliteOpenMode.ReadWrite, token);
        if (!await SqlitePriority.TableExistsAsync(conn, TableName, token)) return false;
        await using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM DeletedMovieHistory WHERE Id = $id";
        cmd.Parameters.AddWithValueSafe("$id", id);
        return await cmd.ExecuteNonQueryAsync(token) > 0;
    }

    public async Task<int> ClearAllAsync(CancellationToken token = default)
    {
        await using SqliteConnection conn = await OpenAsync(SqliteOpenMode.ReadWrite, token);
        if (!await SqlitePriority.TableExistsAsync(conn, TableName, token)) return 0;
        await using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM DeletedMovieHistory";
        return await cmd.ExecuteNonQueryAsync(token);
    }

    /// <summary>
    /// Batch status check endpoint designed for browser extensions and external tools:
    /// resolves each requested code into "owned" | "deleted" | "not_owned".
    /// </summary>
    public async Task<CodeCheckResponseDto> CheckCodesAsync(IReadOnlyList<string>? codes, CancellationToken token = default)
    {
        string[] rawList = (codes ?? [])
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim())
            .Take(500)
            .ToArray();
        if (rawList.Length == 0)
            return new([], 0, 0, 0);

        await using SqliteConnection conn = await OpenAsync(SqliteOpenMode.ReadOnly, token);
        var normalizedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var compactSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in rawList) {
            string norm = NormalizeCode(raw);
            if (norm.Length > 0) normalizedSet.Add(norm);
            string compact = CompactCode(raw);
            if (compact.Length > 0) compactSet.Add(compact);
        }

        // 1. Load matching owned movies (exact normalized + compact), preferring
        // active movies with present media files and user ratings over stale duplicates.
        bool hasUserState = await SqlitePriority.TableExistsAsync(conn, "UserMovieState", token);
        bool hasMediaFiles = await SqlitePriority.TableExistsAsync(conn, "MediaFiles", token);
        string userStateJoin = hasUserState ? "LEFT JOIN UserMovieState s ON s.MovieId = m.Id" : "";
        string ratingExpr = hasUserState
            ? "CASE WHEN COALESCE(s.HasUserRating, CASE WHEN COALESCE(s.UserRating, 0) > 0 THEN 1 ELSE 0 END) = 1 AND COALESCE(s.UserRating, 0) > 0 THEN s.UserRating ELSE NULL END"
            : "NULL";
        string presentOrderExpr = hasMediaFiles
            ? "EXISTS(SELECT 1 FROM MediaFiles mf WHERE mf.MovieId = m.Id AND COALESCE(mf.ExistsState,'') <> 'Missing')"
            : "1";
        var ownedByNorm = new Dictionary<string, (long Id, double? Rating, string Title)>(StringComparer.OrdinalIgnoreCase);
        var ownedByCompact = new Dictionary<string, (long Id, double? Rating, string Title, string Norm)>(StringComparer.OrdinalIgnoreCase);
        await using (SqliteCommand mq = conn.CreateCommand()) {
            mq.CommandText = $"""
                SELECT m.Id, UPPER(TRIM(COALESCE(m.Code,''))), {ratingExpr} AS EffectiveRating, COALESCE(m.Title,'')
                  FROM Movies m
                  {userStateJoin}
                 WHERE UPPER(TRIM(COALESCE(m.Code,''))) IN (SELECT value FROM json_each($norms))
                    OR REPLACE(REPLACE(REPLACE(UPPER(TRIM(COALESCE(m.Code,''))), '-', ''), '_', ''), ' ', '') IN (SELECT value FROM json_each($compacts))
                 ORDER BY {presentOrderExpr} DESC, COALESCE(EffectiveRating, 0) DESC, m.Id DESC
                """;
            mq.Parameters.AddWithValueSafe("$norms", JsonSerializer.Serialize(normalizedSet.ToArray()));
            mq.Parameters.AddWithValueSafe("$compacts", JsonSerializer.Serialize(compactSet.ToArray()));
            await using SqliteDataReader r = await mq.ExecuteReaderAsync(token);
            while (await r.ReadAsync(token)) {
                long id = r.GetInt64(0);
                string code = r.IsDBNull(1) ? "" : r.GetString(1);
                double? rating = r.IsDBNull(2) ? null : r.GetDouble(2);
                string title = r.IsDBNull(3) ? "" : r.GetString(3);
                if (code.Length == 0) continue;
                ownedByNorm.TryAdd(code, (id, rating is > 0 ? rating : null, title));
                string c = CompactCode(code);
                if (c.Length > 0) ownedByCompact.TryAdd(c, (id, rating is > 0 ? rating : null, title, code));
            }
        }

        // 1b. Batch load feature badges (subtitle / uncensored / 4K) for matched owned movies
        var ownedMovieIds = ownedByNorm.Values.Select(v => v.Id)
            .Concat(ownedByCompact.Values.Select(v => v.Id))
            .Distinct()
            .ToArray();
        var subMovies = new HashSet<long>();
        var uncensoredMovies = new HashSet<long>();
        var fourKMovies = new HashSet<long>();
        if (ownedMovieIds.Length > 0) {
            string idsJson = JsonSerializer.Serialize(ownedMovieIds);
            if (await SqlitePriority.TableExistsAsync(conn, "MovieTags", token)
                && await SqlitePriority.TableExistsAsync(conn, "Tags", token)) {
                await using SqliteCommand tq = conn.CreateCommand();
                tq.CommandText = """
                    SELECT mt.MovieId, LOWER(TRIM(COALESCE(t.Name,'')))
                      FROM MovieTags mt
                      JOIN Tags t ON t.Id = mt.TagId
                     WHERE mt.MovieId IN (SELECT value FROM json_each($ids))
                    """;
                tq.Parameters.AddWithValueSafe("$ids", idsJson);
                await using SqliteDataReader tr = await tq.ExecuteReaderAsync(token);
                while (await tr.ReadAsync(token)) {
                    long mid = tr.GetInt64(0);
                    string tag = tr.IsDBNull(1) ? "" : tr.GetString(1);
                    if (tag is "字幕" or "中字" or "中文字幕" or "subtitle" or "sub") subMovies.Add(mid);
                    if (tag is "无码" or "无码破解" or "ai-破解" or "破解" or "uncensored") uncensoredMovies.Add(mid);
                    if (tag is "4k" or "uhd" or "2160p") fourKMovies.Add(mid);
                }
            }
            if (await SqlitePriority.TableExistsAsync(conn, "MediaFiles", token)) {
                await using SqliteCommand fq = conn.CreateCommand();
                fq.CommandText = """
                    SELECT MovieId, MediaType, COALESCE(FileName,''), COALESCE(ResolutionHeight, 0)
                      FROM MediaFiles
                     WHERE MovieId IN (SELECT value FROM json_each($ids))
                       AND COALESCE(ExistsState,'') <> 'Missing'
                    """;
                fq.Parameters.AddWithValueSafe("$ids", idsJson);
                await using SqliteDataReader fr = await fq.ExecuteReaderAsync(token);
                while (await fr.ReadAsync(token)) {
                    long mid = fr.GetInt64(0);
                    string mediaType = fr.IsDBNull(1) ? "" : fr.GetString(1);
                    string fileName = fr.IsDBNull(2) ? "" : fr.GetString(2);
                    int height = fr.IsDBNull(3) ? 0 : fr.GetInt32(3);
                    if (mediaType.Equals("Subtitle", StringComparison.OrdinalIgnoreCase)) subMovies.Add(mid);
                    if (height >= 2000 || fileName.Contains("4K", StringComparison.OrdinalIgnoreCase) || fileName.Contains("2160p", StringComparison.OrdinalIgnoreCase))
                        fourKMovies.Add(mid);
                }
            }
        }

        // 2. Load matching deleted history records
        var deletedByNorm = new Dictionary<string, DeletedMovieHistoryItemDto>(StringComparer.OrdinalIgnoreCase);
        var deletedByCompact = new Dictionary<string, DeletedMovieHistoryItemDto>(StringComparer.OrdinalIgnoreCase);
        if (await SqlitePriority.TableExistsAsync(conn, TableName, token)) {
            await using SqliteCommand dq = conn.CreateCommand();
            dq.CommandText = """
                SELECT Id, NormalizedCode, DisplayCode, Title, Actors, LastRating,
                       LibraryName, SourceLibraryType, Reason, DeletedAt, UpdatedAt
                  FROM DeletedMovieHistory
                 WHERE NormalizedCode IN (SELECT value FROM json_each($norms))
                    OR REPLACE(REPLACE(REPLACE(NormalizedCode, '-', ''), '_', ''), ' ', '') IN (SELECT value FROM json_each($compacts))
                """;
            dq.Parameters.AddWithValueSafe("$norms", JsonSerializer.Serialize(normalizedSet.ToArray()));
            dq.Parameters.AddWithValueSafe("$compacts", JsonSerializer.Serialize(compactSet.ToArray()));
            await using SqliteDataReader r = await dq.ExecuteReaderAsync(token);
            while (await r.ReadAsync(token)) {
                DeletedMovieHistoryItemDto item = ReadItem(r);
                deletedByNorm.TryAdd(item.NormalizedCode, item);
                string c = CompactCode(item.NormalizedCode);
                if (c.Length > 0) deletedByCompact.TryAdd(c, item);
            }
        }

        var results = new List<CodeCheckItemDto>(rawList.Length);
        int ownedCount = 0, deletedCount = 0, notOwnedCount = 0;
        foreach (string raw in rawList) {
            string norm = NormalizeCode(raw);
            string compact = CompactCode(raw);
            bool strictUncensored = Regex.IsMatch(norm, @"^\d{6}[-_]\d{3}$");

            if (ownedByNorm.TryGetValue(norm, out var ownedExact)) {
                ownedCount++;
                results.Add(new(raw, norm, "owned", MovieId: ownedExact.Id, Rating: ownedExact.Rating, Title: ownedExact.Title,
                    HasSubtitle: subMovies.Contains(ownedExact.Id),
                    IsUncensored: uncensoredMovies.Contains(ownedExact.Id),
                    Is4k: fourKMovies.Contains(ownedExact.Id)));
                continue;
            }
            if (!strictUncensored && ownedByCompact.TryGetValue(compact, out var ownedFuzzy)) {
                ownedCount++;
                results.Add(new(raw, norm, "owned", MovieId: ownedFuzzy.Id, Rating: ownedFuzzy.Rating, Title: ownedFuzzy.Title,
                    HasSubtitle: subMovies.Contains(ownedFuzzy.Id),
                    IsUncensored: uncensoredMovies.Contains(ownedFuzzy.Id),
                    Is4k: fourKMovies.Contains(ownedFuzzy.Id)));
                continue;
            }
            if (deletedByNorm.TryGetValue(norm, out var delExact)) {
                deletedCount++;
                results.Add(new(raw, norm, "deleted", Title: delExact.Title, Actors: delExact.Actors, DeletedAt: delExact.DeletedAt, LastRating: delExact.LastRating, Reason: delExact.Reason, LibraryName: delExact.LibraryName));
                continue;
            }
            if (!strictUncensored && deletedByCompact.TryGetValue(compact, out var delFuzzy)) {
                deletedCount++;
                results.Add(new(raw, norm, "deleted", Title: delFuzzy.Title, Actors: delFuzzy.Actors, DeletedAt: delFuzzy.DeletedAt, LastRating: delFuzzy.LastRating, Reason: delFuzzy.Reason, LibraryName: delFuzzy.LibraryName));
                continue;
            }
            notOwnedCount++;
            results.Add(new(raw, norm, "not_owned"));
        }
        return new(results, ownedCount, deletedCount, notOwnedCount);
    }

    public async Task<ImportHistoricalDeletedResultDto> ImportHistoricalAsync(
        ImportHistoricalDeletedCommand? command,
        CancellationToken token = default)
    {
        bool previewOnly = command?.PreviewOnly ?? true;
        bool includeAudit = command?.IncludeAuditLogs ?? true;
        bool includeLegacy = command?.IncludeLegacyRatingMemory ?? false;

        await using SqliteConnection conn = await OpenAsync(previewOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite, token);
        if (!await SqlitePriority.TableExistsAsync(conn, TableName, token))
            return new(previewOnly, 0, 0, 0, 0, 0, 0, 0, [], "当前数据库尚未升级已删番号簿表。");

        // Load currently owned normalized codes and existing deleted history codes so we never import owned/duplicate rows.
        var ownedCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (SqliteCommand oq = conn.CreateCommand()) {
            oq.CommandText = "SELECT UPPER(TRIM(COALESCE(Code,''))) FROM Movies WHERE trim(COALESCE(Code,''))<>''";
            await using SqliteDataReader r = await oq.ExecuteReaderAsync(token);
            while (await r.ReadAsync(token)) {
                string c = r.GetString(0);
                if (c.Length > 0) ownedCodes.Add(c);
            }
        }
        var existingDeleted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (SqliteCommand eq = conn.CreateCommand()) {
            eq.CommandText = "SELECT NormalizedCode FROM DeletedMovieHistory";
            await using SqliteDataReader r = await eq.ExecuteReaderAsync(token);
            while (await r.ReadAsync(token)) {
                string c = r.IsDBNull(0) ? "" : r.GetString(0);
                if (c.Length > 0) existingDeleted.Add(c);
            }
        }

        IMovieNumberExtractor? extractor = numberExtractor;
        if (extractor is null) {
            string rulesPath = Path.Combine(AppContext.BaseDirectory, "movie-number-rules.json");
            if (File.Exists(rulesPath)) extractor = new MovieNumberExtractor(rulesPath);
        }
        int skippedOwned = 0, skippedExisting = 0, skippedNonCode = 0;

        string? TryExtractStandardCode(string? rawCode, string? rawFileName)
        {
            foreach (string? candidate in new[] { rawCode, rawFileName }) {
                if (string.IsNullOrWhiteSpace(candidate)) continue;
                string trimmed = candidate.Trim();
                // Reject obvious test placeholders or abnormal synthetic prefixes
                if (trimmed.StartsWith("RC004-", StringComparison.OrdinalIgnoreCase)
                    || trimmed.StartsWith("AAAAAA", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (extractor is not null) {
                    MovieNumberExtractionResult extracted = extractor.Extract(trimmed);
                    if (string.IsNullOrWhiteSpace(extracted.NormalizedNumber)) continue;
                    string norm = NormalizeCode(extracted.NormalizedNumber);
                    if (!IsValidRecordableCode(norm) || norm.Length > 24) continue;
                    return norm;
                }
                if (Regex.IsMatch(trimmed, @"^[A-Za-z0-9]{2,12}[-_][A-Za-z0-9]{2,10}$")) {
                    string norm = NormalizeCode(trimmed);
                    if (IsValidRecordableCode(norm)) return norm;
                }
            }
            return null;
        }

        var auditEntries = new Dictionary<string, (string DisplayCode, double? Rating, string DeletedAt, string Reason)>(StringComparer.OrdinalIgnoreCase);
        if (await SqlitePriority.TableExistsAsync(conn, "OperationAudit", token)) {
            await using SqliteCommand aq = conn.CreateCommand();
            aq.CommandText = """
                SELECT BeforeJson, CreatedAt
                  FROM OperationAudit
                 WHERE OperationType = 'MovieDelete' AND trim(COALESCE(BeforeJson,'')) <> ''
                 ORDER BY Id DESC
                """;
            await using SqliteDataReader r = await aq.ExecuteReaderAsync(token);
            while (await r.ReadAsync(token)) {
                string rawJson = r.IsDBNull(0) ? "" : r.GetString(0);
                string createdAt = r.IsDBNull(1) ? "" : r.GetString(1);
                string? rawCode = null;
                string? rawFile = null;
                double? rating = null;
                try {
                    using JsonDocument doc = JsonDocument.Parse(rawJson);
                    JsonElement root = doc.RootElement;
                    if (root.TryGetProperty("Code", out JsonElement cEl) && cEl.ValueKind == JsonValueKind.String) rawCode = cEl.GetString();
                    if (root.TryGetProperty("FileName", out JsonElement fEl) && fEl.ValueKind == JsonValueKind.String) rawFile = fEl.GetString();
                    if (root.TryGetProperty("Rating", out JsonElement rEl) && rEl.ValueKind == JsonValueKind.Number) {
                        double rv = rEl.GetDouble();
                        if (rv is > 0 and <= 5) rating = Math.Round(rv, 1);
                    }
                } catch (JsonException) {
                    continue;
                }
                string? norm = TryExtractStandardCode(rawCode, rawFile);
                if (norm is null) { skippedNonCode++; continue; }
                if (ownedCodes.Contains(norm)) { skippedOwned++; continue; }
                if (existingDeleted.Contains(norm)) { skippedExisting++; continue; }
                auditEntries.TryAdd(norm, (norm, rating, createdAt, "历史删除导入"));
            }
        }

        var legacyEntries = new Dictionary<string, (string DisplayCode, double? Rating, string DeletedAt, string Reason)>(StringComparer.OrdinalIgnoreCase);
        if (await SqlitePriority.TableExistsAsync(conn, "DeletedRatingMemory", token)) {
            await using SqliteCommand lq = conn.CreateCommand();
            lq.CommandText = "SELECT FileName, Rating, RememberedAt FROM DeletedRatingMemory ORDER BY Id DESC";
            await using SqliteDataReader r = await lq.ExecuteReaderAsync(token);
            while (await r.ReadAsync(token)) {
                string? fileName = r.IsDBNull(0) ? null : r.GetString(0);
                double? rating = r.IsDBNull(1) ? null : r.GetDouble(1);
                string at = r.IsDBNull(2) ? "" : r.GetString(2);
                string? norm = TryExtractStandardCode(null, fileName);
                if (norm is null) continue;
                if (ownedCodes.Contains(norm) || existingDeleted.Contains(norm) || auditEntries.ContainsKey(norm)) continue;
                legacyEntries.TryAdd(norm, (norm, rating is > 0 and <= 5 ? Math.Round(rating.Value, 1) : null, at, "早期评分记忆导入"));
            }
        }
        if (await SqlitePriority.TableExistsAsync(conn, "DeletedMovieRatings", token)) {
            await using SqliteCommand lq = conn.CreateCommand();
            lq.CommandText = "SELECT NormalizedMovieCode, Rating, UpdatedAt FROM DeletedMovieRatings";
            await using SqliteDataReader r = await lq.ExecuteReaderAsync(token);
            while (await r.ReadAsync(token)) {
                string? rawCode = r.IsDBNull(0) ? null : r.GetString(0);
                double? rating = r.IsDBNull(1) ? null : r.GetDouble(1);
                string at = r.IsDBNull(2) ? "" : r.GetString(2);
                string? norm = TryExtractStandardCode(rawCode, null);
                if (norm is null) continue;
                if (ownedCodes.Contains(norm) || existingDeleted.Contains(norm) || auditEntries.ContainsKey(norm)) continue;
                legacyEntries.TryAdd(norm, (norm, rating is > 0 and <= 5 ? Math.Round(rating.Value, 1) : null, at, "早期评分记忆导入"));
            }
        }

        var selected = new Dictionary<string, (string DisplayCode, double? Rating, string DeletedAt, string Reason)>(StringComparer.OrdinalIgnoreCase);
        if (includeAudit) {
            foreach (var kv in auditEntries) selected.TryAdd(kv.Key, kv.Value);
        }
        if (includeLegacy) {
            foreach (var kv in legacyEntries) selected.TryAdd(kv.Key, kv.Value);
        }

        string[] sampleCodes = selected.Keys.Take(20).ToArray();
        if (previewOnly || selected.Count == 0) {
            string msg = selected.Count > 0
                ? $"共检测到 {selected.Count} 条可导入的历史已删番号（已自动过滤 {skippedNonCode} 条无番号项、{skippedOwned} 条现库已有影片及 {skippedExisting} 条已记录项）。"
                : "没有可导入的新历史已删番号（历史删除记录均已在当前片库中或已记录）。";
            return new(true, auditEntries.Count, legacyEntries.Count, selected.Count, 0, skippedOwned, skippedExisting, skippedNonCode, sampleCodes, msg);
        }

        string now = DateTimeOffset.UtcNow.ToString("O");
        int imported = 0;
        await using SqliteTransaction tx = conn.BeginTransaction(deferred: false);
        foreach ((string norm, var entry) in selected) {
            string deletedAt = string.IsNullOrWhiteSpace(entry.DeletedAt) ? now : entry.DeletedAt;
            await using SqliteCommand ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = """
                INSERT OR IGNORE INTO DeletedMovieHistory(
                    NormalizedCode, DisplayCode, Title, Actors, LastRating,
                    LibraryName, SourceLibraryType, Reason, DeletedAt, UpdatedAt)
                VALUES($norm, $display, '', '', $rating, '', 'Standard', $reason, $deletedAt, $now)
                """;
            ins.Parameters.AddWithValueSafe("$norm", norm);
            ins.Parameters.AddWithValueSafe("$display", entry.DisplayCode);
            ins.Parameters.AddWithValueSafe("$rating", (object?)entry.Rating ?? DBNull.Value);
            ins.Parameters.AddWithValueSafe("$reason", entry.Reason);
            ins.Parameters.AddWithValueSafe("$deletedAt", deletedAt);
            ins.Parameters.AddWithValueSafe("$now", now);
            imported += await ins.ExecuteNonQueryAsync(token);
        }
        await tx.CommitAsync(token);
        return new(
            false,
            auditEntries.Count,
            legacyEntries.Count,
            selected.Count,
            imported,
            skippedOwned,
            skippedExisting,
            skippedNonCode,
            sampleCodes,
            $"已成功导入 {imported} 条历史已删番号到已删番号簿。");
    }

    private static DeletedMovieHistoryItemDto ReadItem(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.IsDBNull(1) ? "" : r.GetString(1),
        r.IsDBNull(2) ? "" : r.GetString(2),
        r.IsDBNull(3) ? "" : r.GetString(3),
        r.IsDBNull(4) ? "" : r.GetString(4),
        r.IsDBNull(5) ? null : r.GetDouble(5),
        r.IsDBNull(6) ? "" : r.GetString(6),
        r.IsDBNull(7) ? "Standard" : r.GetString(7),
        r.IsDBNull(8) ? "" : r.GetString(8),
        r.IsDBNull(9) ? "" : r.GetString(9),
        r.IsDBNull(10) ? "" : r.GetString(10));

    private async Task<SqliteConnection> OpenAsync(SqliteOpenMode mode, CancellationToken token)
    {
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = databasePath,
            Mode = mode,
            Cache = SqliteCacheMode.Private,
            DefaultTimeout = 10,
        }.ToString());
        await conn.OpenAsync(token);
        await SqlitePriority.ConfigureForegroundConnectionAsync(conn, mode, token);
        return conn;
    }
}
