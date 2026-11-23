using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record FilenameSuffixBackfillResult(
    int CheckedMovies,
    int UpdatedMovies,
    int TagsAdded,
    int MergedDuplicateCategories,
    string Message);

public sealed class FilenameSuffixTagService
{
    private const string SubtitleTag = "字幕";
    private const string SubtitleCategory = "其他";
    private const string UncensoredTag = "无码";
    private const string UncensoredCategory = "骑兵 / 步兵";
    private const string CrackedTag = "AI-破解";
    private const string CrackedCategory = "骑兵 / 步兵";

    // CJK and long explicit keywords can safely match anywhere in the filename or dedicated folder name,
    // including inside brackets ([中文字幕], 【无码破解】) or compound CJK phrases (无码破解, 无码流出).
    private static readonly Regex GlobalSubtitlePattern = new(
        @"(?:中文字幕|中字|简中|繁中|硬字幕|内封字幕)|(?<![A-Z0-9])(?:SUBBED|CHINESE[-_. ]?SUB)(?![A-Z0-9])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));

    private static readonly Regex GlobalUncensoredPattern = new(
        @"(?:无码|無碼|无修正|無修正|流出|步兵|去码|去碼)|(?<![A-Z0-9])(?:UNCENSORED|UNCUT|LEAKED|DECENSORED)(?![A-Z0-9])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));

    private static readonly Regex GlobalCrackedPattern = new(
        @"(?:AI[-_. ]?破解|无码破解|無碼破解|破解|去码|去碼)|(?<![A-Z0-9])(?:CRACKED|HACKED|DECODED)(?![A-Z0-9])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));

    // Short ASCII suffix tokens are ONLY checked in the tail AFTER the movie code (or after a clear token boundary
    // when no code was found), preventing false positives on prefixes like C-2237 or U-123.
    private static readonly Regex TailBothUcPattern = new(
        @"(?:^|(?<=\d)|[-_. \[\]【】()（）+])(?:UC|CU)(?=$|[-_. \[\]【】()（）+]|[^A-Z0-9])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));

    private static readonly Regex TailSubtitlePattern = new(
        @"(?:^|(?<=\d)|[-_. \[\]【】()（）+])(?:CH|CHS|CHT|SUB)(?=$|[-_. \[\]【】()（）+]|[^A-Z0-9])|(?:^|(?<=\d)|[-_. \[\]【】()（）+])C(?=$|[-_. \[\]【】()（）+]|[^A-Z0-9])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));

    private static readonly Regex TailUncensoredPattern = new(
        @"(?:^|(?<=\d)|[-_. \[\]【】()（）+])(?:UN|UNC|LEAK|WM)(?=$|[-_. \[\]【】()（）+]|[^A-Z0-9])|(?:^|[-_. \[\]【】()（）+])U(?=$|[-_. \[\]【】()（）+]|[^A-Z0-9])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));

    private static readonly Regex TailCrackedPattern = new(
        @"(?:^|[-_. \[\]【】()（）+])(?:LTX(?:MAX)?|LXT|UMR|PJ)(?=$|[-_. \[\]【】()（）+]|[^A-Z0-9])|(?<=[0-9A-Za-z])LTX(?:MAX)?(?=$|[-_. \[\]【】()（）+]|[^A-Z0-9])|(?<=\p{IsCJKUnifiedIdeographs})LTX(?:MAX)?(?=$|[-_. \[\]【】()（）+]|[^A-Z0-9])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));

    // Locate the end of a movie number in a filename so short ASCII tokens (C, U, UC, CH, UN) only scan after it.
    private static readonly Regex CodeSpanPattern = new(
        @"(?i)(?<![A-Z0-9])(?:FC2[\s._-]*(?:PPV[\s._-]*)?\d{5,9}|(?:\d{2,4})?[A-Z]{2,12}[-_. ]+(?:[A-Z]\d{2,4}|\d{2,12})|(?:\d{2,4})?[A-Z]{2,12}\d{3,6})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    private static readonly ConcurrentDictionary<string, bool> TableExistsCache = new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<(string Tag, string Category)> DetectTags(string? filePathOrName, string? parentFolderName = null)
    {
        var tags = new List<(string Tag, string Category)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string tag, string category)
        {
            if (seen.Add(tag)) tags.Add((tag, category));
        }

        string stem = ExtractStem(filePathOrName);
        if (stem.Length > 0) {
            AnalyzeText(stem, allowBareShortTokens: false, Add);
        }

        if (!string.IsNullOrWhiteSpace(parentFolderName)) {
            string folder = parentFolderName.Trim();
            if (folder.Length > 0 && !folder.Equals(stem, StringComparison.OrdinalIgnoreCase)) {
                AnalyzeText(folder, allowBareShortTokens: false, Add);
            }
        }

        return tags;
    }

    private static void AnalyzeText(string text, bool allowBareShortTokens, Action<string, string> add)
    {
        if (GlobalSubtitlePattern.IsMatch(text)) add(SubtitleTag, SubtitleCategory);
        if (GlobalUncensoredPattern.IsMatch(text)) add(UncensoredTag, UncensoredCategory);
        if (GlobalCrackedPattern.IsMatch(text)) add(CrackedTag, CrackedCategory);

        // Determine the tail segment after the movie number so prefixes like C-2237 or U-123 never false-positive.
        string tail = string.Empty;
        MatchCollection codeMatches = CodeSpanPattern.Matches(text);
        if (codeMatches.Count > 0) {
            // Skip any domain/TLD match (e.g. "com 322835" from madoubt.com 322835.xyz) by picking the last non-TLD code match.
            Match? chosen = null;
            for (int i = codeMatches.Count - 1; i >= 0; i--) {
                Match candidate = codeMatches[i];
                if (candidate.Index > 0 && text[candidate.Index - 1] == '.') continue;
                chosen = candidate;
                break;
            }
            chosen ??= codeMatches[^1];
            tail = text[(chosen.Index + chosen.Length)..];
        } else if (allowBareShortTokens) {
            tail = text;
        }

        if (tail.Length == 0) return;

        // Cut tail at '+' user-managed tag separator only for single-letter ambiguity? No, user tags after '+' may also say +中字/+无码 (already handled by global CJK rules).
        // For ASCII short tokens, strip anything after '+' so "+四星" or user notes don't interfere, while keeping everything before '+'.
        int plusIndex = tail.IndexOf('+');
        string asciiTail = plusIndex >= 0 ? tail[..plusIndex] : tail;

        if (TailBothUcPattern.IsMatch(asciiTail)) {
            add(UncensoredTag, UncensoredCategory);
            add(SubtitleTag, SubtitleCategory);
        }
        if (TailSubtitlePattern.IsMatch(asciiTail)) add(SubtitleTag, SubtitleCategory);
        if (TailUncensoredPattern.IsMatch(asciiTail)) add(UncensoredTag, UncensoredCategory);
        if (TailCrackedPattern.IsMatch(asciiTail)) add(CrackedTag, CrackedCategory);
    }

    public static async Task<int> ApplyForMovieAsync(
        SqliteConnection connection,
        System.Data.Common.DbTransaction? transaction,
        long movieId,
        string? primaryFile,
        string? parentFolderName = null,
        CancellationToken cancellationToken = default)
    {
        if (movieId <= 0 || string.IsNullOrWhiteSpace(primaryFile)) return 0;
        IReadOnlyList<(string Tag, string Category)> detected = DetectTags(primaryFile, parentFolderName);
        if (detected.Count == 0) return 0;

        if (!await TableExistsAsync(connection, transaction, "Tags", cancellationToken)
            || !await TableExistsAsync(connection, transaction, "MovieTags", cancellationToken))
            return 0;

        bool hasTagCategories = await TableExistsAsync(connection, transaction, "TagCategories", cancellationToken);
        bool hasTagSortCache = await TableExistsAsync(connection, transaction, "TagSortCache", cancellationToken);
        string at = DateTimeOffset.UtcNow.ToString("O");
        int inserted = 0;
        var touchedTagIds = new List<long>(detected.Count);

        foreach ((string tagName, string categoryName) in detected) {
            long? categoryId = null;
            if (hasTagCategories)
                categoryId = await EnsureCategoryAsync(connection, transaction, categoryName, at, cancellationToken);

            long tagId = await EnsureCustomTagAsync(connection, transaction, tagName, categoryId, at, cancellationToken);
            int affected = await ExecuteNonQueryAsync(connection, transaction,
                "INSERT OR IGNORE INTO MovieTags(MovieId,TagId,CreatedAt) VALUES($movie,$tag,$at)",
                cancellationToken, ("$movie", movieId), ("$tag", tagId), ("$at", at));
            if (affected > 0) {
                inserted += affected;
                touchedTagIds.Add(tagId);
            }
        }

        if (hasTagSortCache && touchedTagIds.Count > 0) {
            foreach (long tagId in touchedTagIds) {
                await ExecuteNonQueryAsync(connection, transaction,
                    "DELETE FROM TagSortCache WHERE TagId=$tag",
                    cancellationToken, ("$tag", tagId));
            }
        }

        return inserted;
    }

    public static async Task<FilenameSuffixBackfillResult> BackfillAllMoviesAsync(
        string databasePath,
        long? libraryId = null,
        CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
        }.ToString());
        await connection.OpenAsync(cancellationToken);
        await SqlitePriority.ConfigureForegroundConnectionAsync(connection, SqliteOpenMode.ReadWrite, cancellationToken);

        int mergedCategories = await ReconcileDuplicateSlashCategoriesAsync(connection, cancellationToken);

        var rows = new List<(long MovieId, string FilePath, string FileName)>();
        await using (SqliteCommand read = connection.CreateCommand()) {
            read.CommandText = """
                SELECT f.MovieId, COALESCE(f.FilePath,''), COALESCE(f.FileName,'')
                  FROM MediaFiles f
                 WHERE f.MediaType='Video'
                   AND COALESCE(f.ExistsState,'')<>'Missing'
                   AND ($library IS NULL OR f.LibraryId=$library)
                 ORDER BY f.MovieId, f.IsPrimary DESC, f.Id
                """;
            read.Parameters.AddWithValue("$library", libraryId.HasValue ? libraryId.Value : DBNull.Value);
            await using SqliteDataReader reader = await read.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                rows.Add((reader.GetInt64(0), reader.GetString(1), reader.GetString(2)));
        }

        int checkedMovies = 0;
        int updatedMovies = 0;
        int tagsAdded = 0;

        foreach (IGrouping<long, (long MovieId, string FilePath, string FileName)> group in rows.GroupBy(r => r.MovieId)) {
            cancellationToken.ThrowIfCancellationRequested();
            checkedMovies++;
            var candidatePairs = new List<(string File, string? Parent)>();
            foreach (var entry in group) {
                string file = !string.IsNullOrWhiteSpace(entry.FileName) ? entry.FileName : entry.FilePath;
                string? parent = ExtractDedicatedFolderHint(entry.FilePath);
                if (DetectTags(file, parent).Count > 0)
                    candidatePairs.Add((file, parent));
            }
            if (candidatePairs.Count == 0) continue;

            await using var tx = await connection.BeginTransactionAsync(cancellationToken);
            int movieAdded = 0;
            foreach ((string file, string? parent) in candidatePairs)
                movieAdded += await ApplyForMovieAsync(connection, tx, group.Key, file, parent, cancellationToken);
            await tx.CommitAsync(cancellationToken);
            if (movieAdded > 0) {
                updatedMovies++;
                tagsAdded += movieAdded;
            }
        }

        if (tagsAdded > 0 || mergedCategories > 0)
            LibraryCacheVersion.BumpMetadata(databasePath);

        return new(
            checkedMovies,
            updatedMovies,
            tagsAdded,
            mergedCategories,
            $"已检查 {checkedMovies} 部影片，为 {updatedMovies} 部影片补打 {tagsAdded} 个自定义标签" + (mergedCategories > 0 ? $"，并合并 {mergedCategories} 个重复分类。" : "。"));
    }

    private static async Task<int> ReconcileDuplicateSlashCategoriesAsync(SqliteConnection connection, CancellationToken token)
    {
        if (!await TableExistsAsync(connection, null, "TagCategories", token)) return 0;
        // Merge accidental "骑兵/步兵" (no spaces) into seeded "骑兵 / 步兵" (with spaces).
        long canonicalId = await ScalarLongAsync(connection, null,
            "SELECT COALESCE(MAX(Id),0) FROM TagCategories WHERE Name='骑兵 / 步兵'", token);
        long duplicateId = await ScalarLongAsync(connection, null,
            "SELECT COALESCE(MAX(Id),0) FROM TagCategories WHERE Name='骑兵/步兵'", token);
        if (canonicalId <= 0 || duplicateId <= 0 || canonicalId == duplicateId) return 0;

        await using var tx = await connection.BeginTransactionAsync(token);
        await ExecuteNonQueryAsync(connection, tx,
            "UPDATE Tags SET CategoryId=$canonical WHERE CategoryId=$dup",
            token, ("$canonical", canonicalId), ("$dup", duplicateId));
        await ExecuteNonQueryAsync(connection, tx,
            "DELETE FROM TagCategories WHERE Id=$dup",
            token, ("$dup", duplicateId));
        await tx.CommitAsync(token);
        return 1;
    }

    private static async Task<long> EnsureCategoryAsync(
        SqliteConnection c, System.Data.Common.DbTransaction? tx, string categoryName, string at, CancellationToken token)
    {
        string normalized = Normalize(categoryName);
        string compact = Regex.Replace(normalized, @"\s+", "");
        long existing = await ScalarLongAsync(c, tx,
            "SELECT COALESCE(MAX(Id),0) FROM TagCategories WHERE NormalizedName=$name OR replace(NormalizedName,' ','')=$compact",
            token, ("$name", normalized), ("$compact", compact));
        if (existing > 0) return existing;
        return await ScalarLongAsync(c, tx,
            "INSERT INTO TagCategories(Name,NormalizedName,SortOrder,IsSystem,CreatedAt,UpdatedAt) VALUES($name,$normalized,COALESCE((SELECT MAX(SortOrder)+1 FROM TagCategories),0),0,$at,$at); SELECT last_insert_rowid();",
            token, ("$name", categoryName), ("$normalized", normalized), ("$at", at));
    }

    private static async Task<long> EnsureCustomTagAsync(
        SqliteConnection c, System.Data.Common.DbTransaction? tx, string tagName, long? categoryId, string at, CancellationToken token)
    {
        string normalized = Normalize(tagName);
        await using (SqliteCommand check = c.CreateCommand()) {
            check.Transaction = tx as SqliteTransaction;
            check.CommandText = "SELECT Id, COALESCE(Source,''), CategoryId FROM Tags WHERE NormalizedName=$name ORDER BY CASE WHEN Source IN ('User','LegacyLabel') THEN 0 ELSE 1 END, Id LIMIT 1";
            check.Parameters.AddWithValue("$name", normalized);
            await using SqliteDataReader reader = await check.ExecuteReaderAsync(token);
            if (await reader.ReadAsync(token)) {
                long id = reader.GetInt64(0);
                string source = reader.GetString(1);
                bool missingCategory = reader.IsDBNull(2);
                await reader.DisposeAsync();
                // Upgrade NFO/uncategorized matching tags so they appear in Custom Tag management & filters.
                if ((!source.Equals("User", StringComparison.OrdinalIgnoreCase) && !source.Equals("LegacyLabel", StringComparison.OrdinalIgnoreCase))
                    || (missingCategory && categoryId.HasValue)) {
                    await ExecuteNonQueryAsync(c, tx,
                        "UPDATE Tags SET Source=CASE WHEN Source IN ('User','LegacyLabel') THEN Source ELSE 'User' END, CategoryId=COALESCE(CategoryId,$category), UpdatedAt=$at WHERE Id=$id",
                        token, ("$category", categoryId.HasValue ? categoryId.Value : DBNull.Value), ("$at", at), ("$id", id));
                }
                return id;
            }
        }
        return await ScalarLongAsync(c, tx,
            "INSERT INTO Tags(Name,NormalizedName,Source,CategoryId,CreatedAt,UpdatedAt) VALUES($name,$normalized,'User',$category,$at,$at); SELECT last_insert_rowid();",
            token, ("$name", tagName), ("$normalized", normalized),
            ("$category", categoryId.HasValue ? categoryId.Value : DBNull.Value), ("$at", at));
    }

    internal static string? ExtractDedicatedFolderHint(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;
        string normalized = filePath.Replace('\\', '/').TrimEnd('/');
        int lastSlash = normalized.LastIndexOf('/');
        if (lastSlash <= 0) return null;
        string parentPath = normalized[..lastSlash];
        int prevSlash = parentPath.LastIndexOf('/');
        string folderName = prevSlash >= 0 ? parentPath[(prevSlash + 1)..] : parentPath;
        if (string.IsNullOrWhiteSpace(folderName) || folderName.StartsWith("media-roots", StringComparison.OrdinalIgnoreCase))
            return null;
        // Only treat folder name as a hint if it explicitly carries CJK/long explicit keywords or looks like a single-movie folder with a movie code.
        if (GlobalSubtitlePattern.IsMatch(folderName) || GlobalUncensoredPattern.IsMatch(folderName)
            || GlobalCrackedPattern.IsMatch(folderName) || CodeSpanPattern.IsMatch(folderName))
            return folderName;
        return null;
    }

    private static string ExtractStem(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : MediaFileExtensions.StripKnownExtension(value);

    private static string Normalize(string value) =>
        string.Join(' ', (value ?? string.Empty).Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    private static async Task<bool> TableExistsAsync(SqliteConnection c, System.Data.Common.DbTransaction? tx, string table, CancellationToken token)
    {
        string key = $"{c.DataSource}|{table}";
        if (TableExistsCache.TryGetValue(key, out bool cached)) return cached;
        bool exists = await SqlitePriority.TableExistsAsync(c, table, token, tx as SqliteTransaction);
        TableExistsCache[key] = exists;
        return exists;
    }

    private static async Task<int> ExecuteNonQueryAsync(SqliteConnection c, System.Data.Common.DbTransaction? tx, string sql, CancellationToken token, params (string, object?)[] parameters)
    {
        await using SqliteCommand cmd = c.CreateCommand();
        cmd.Transaction = tx as SqliteTransaction;
        cmd.CommandText = sql;
        foreach ((string k, object? v) in parameters) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value);
        return await cmd.ExecuteNonQueryAsync(token);
    }

    private static async Task<long> ScalarLongAsync(SqliteConnection c, System.Data.Common.DbTransaction? tx, string sql, CancellationToken token, params (string, object?)[] parameters)
    {
        await using SqliteCommand cmd = c.CreateCommand();
        cmd.Transaction = tx as SqliteTransaction;
        cmd.CommandText = sql;
        foreach ((string k, object? v) in parameters) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(token) ?? 0L);
    }
}
