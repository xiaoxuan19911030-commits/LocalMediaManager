using Microsoft.Data.Sqlite;
using System.Diagnostics;
using System.Collections.Concurrent;

namespace LocalMediaManager.Bridge;

public sealed record MaintenanceStatsDto(long TotalMovies, long HealthyMovies, long ProblemMovies, long DuplicateMovies,
    long MissingImages, long MissingNfo, long MissingMetadata, long OrphanFiles, long EmptyDirectories, long CacheProblems);
public sealed record MaintenanceIssueDto(string Category, string Severity, string Title, string Detail, long? MovieId, string? Path, long? ActorId = null);
public sealed record MaintenancePathDto(string Kind, string Path, string Reason);
public sealed record MaintenanceReportDto(MaintenanceStatsDto Stats, IReadOnlyList<MaintenanceIssueDto> Issues,
    IReadOnlyList<MaintenancePathDto> OrphanFiles, IReadOnlyList<MaintenancePathDto> Directories, DuplicateResultsDto Duplicates,
    int Limit, int Offset);

public static class MaintenanceReader
{
    private static readonly string[] VideoExtensions = [".mp4",".mkv",".avi",".wmv",".mov",".ts",".m2ts",".flv",".webm",".vob",".mpg",".mpeg"];
    private static readonly string[] SidecarExtensions = [".jpg",".jpeg",".png",".webp",".gif",".nfo",".srt",".ass",".ssa",".vtt"];
    private const int FileSystemScanBudgetMs = 3500;
    private static string ActiveImageSql(string alias) => $"COALESCE({alias}.SourceProvider,'')<>'LegacyFile' AND NOT (COALESCE({alias}.FilePath,'') LIKE '%JVDIO%' OR COALESCE({alias}.FilePath,'') LIKE '%Jvedio%' OR COALESCE({alias}.FilePath,'') LIKE '%BigPic%' OR COALESCE({alias}.FilePath,'') LIKE '%SmallPic%' OR COALESCE({alias}.FilePath,'') LIKE '%ExtraPic%')";
    private static string ActiveMovieSql(string alias, bool excludeFolderLibraries = false) =>
        $"EXISTS(SELECT 1 FROM MediaFiles af {(excludeFolderLibraries ? "LEFT JOIN Libraries afl ON afl.Id=af.LibraryId" : "")} WHERE af.MovieId={alias}.Id AND af.IsPrimary=1 AND af.MediaType='Video' AND COALESCE(af.ExistsState,'')<>'Missing'{(excludeFolderLibraries ? " AND (af.LibraryId IS NULL OR COALESCE(afl.IsFolder,0)=0)" : "")})";

    public static async Task<MaintenanceReportDto> ReadAsync(string databasePath, string imageRoot, string bridgeUrl, int limit, int offset)
    {
        await using var connection = await OpenAsync(databasePath);
        bool hasFolderColumn = await ColumnExistsAsync(connection, "Libraries", "IsFolder");
        bool excludeFolders = hasFolderColumn;
        bool hasNfoDocuments = await TableExistsAsync(connection, "NfoDocuments");
        var issues = new List<MaintenanceIssueDto>();
        var fileSystemBudget = Stopwatch.StartNew();
        long total = await ScalarAsync(connection, $"SELECT COUNT(*) FROM Movies m WHERE {ActiveMovieSql("m", excludeFolders)}");
        await AddMovieIssuesAsync(connection, issues, excludeFolders);
        var orphans = await ReadOrphanFilesAsync(connection, imageRoot, limit, offset, fileSystemBudget);
        var directories = await ReadDirectoryIssuesAsync(connection, imageRoot, limit, offset, fileSystemBudget);
        long cacheProblems = await CountInvalidCacheAsync(connection, fileSystemBudget);
        foreach (var cache in await ReadInvalidCacheAsync(connection, limit, fileSystemBudget))
            issues.Add(new("图片缓存失效", "warning", "图片缓存失效", "缓存记录对应的文件不存在或超出缓存目录。", null, cache));
        DuplicateResultsDto duplicates = await ProductReader.ReadDuplicateResultsAsync(databasePath, "all", 100);
        long duplicateMovies = duplicates.Groups.SelectMany(group => group.Items.Select(item => item.MovieId)).Distinct().LongCount();
        string activeMovie = ActiveMovieSql("m", excludeFolders);
        string poster = MetadataHealthDefinition.ImagePhysical("m", "Poster");
        string fanart = MetadataHealthDefinition.ImagePhysical("m", "Fanart");
        string nfo = MetadataHealthDefinition.NfoPhysical("m", hasNfoDocuments);
        long missingImages = await ScalarAsync(connection, $"SELECT COUNT(*) FROM Movies m WHERE {activeMovie} AND (NOT ({poster}) OR NOT ({fanart}))");
        long missingNfo = await ScalarAsync(connection, $"SELECT COUNT(*) FROM Movies m WHERE {activeMovie} AND NOT ({nfo})");
        long missingMetadata = await ScalarAsync(connection, $"SELECT COUNT(*) FROM Movies m WHERE {ActiveMovieSql("m", excludeFolders)} AND (COALESCE(IsScraped,0)=0 OR trim(COALESCE(Description,''))='')");
        HashSet<long> activeMovieIds = await ReadLongSetAsync(connection, $"SELECT Id FROM Movies m WHERE {ActiveMovieSql("m", excludeFolders)}");
        long problemMovies = issues.Where(item => item.MovieId.HasValue && activeMovieIds.Contains(item.MovieId.Value)).Select(item => item.MovieId!.Value).Distinct().LongCount();
        var stats = new MaintenanceStatsDto(total, Math.Max(0, total - problemMovies), problemMovies, duplicateMovies,
            missingImages, missingNfo, missingMetadata, orphans.Count, directories.Count, cacheProblems);
        return new(stats, issues.Skip(offset).Take(limit).ToList(), orphans, directories, duplicates, limit, offset);
    }

    public static async Task<IReadOnlyList<MaintenanceIssueDto>> ReadActorProfileIssuesAsync(string databasePath)
    {
        await using var connection = await OpenAsync(databasePath);
        if (!await ColumnExistsAsync(connection, "Actors", "ProfileFieldSourcesJson")) return [];
        return await ActorProfileIssuesAsync(connection);
    }

    public static async Task<IReadOnlyList<MaintenanceIssueDto>> ReadMovieIssuesAsync(string databasePath, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(databasePath);
        var fileExists = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var nfoExists = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        connection.CreateFunction("lmm_file_exists", (string? path) => {
            string key = path ?? string.Empty;
            if (!fileExists.TryGetValue(key, out bool exists)) fileExists[key] = exists = MetadataHealthDefinition.FileExists(path);
            return exists ? 1L : 0L;
        });
        connection.CreateFunction("lmm_nfo_exists", (string? path) => {
            string key = path ?? string.Empty;
            if (!nfoExists.TryGetValue(key, out bool exists)) nfoExists[key] = exists = MetadataHealthDefinition.ValidNfoPath(path) && MetadataHealthDefinition.FileExists(path);
            return exists ? 1L : 0L;
        });
        bool hasNfoDocuments = await TableExistsAsync(connection, "NfoDocuments");
        bool hasDirectors = await TableExistsAsync(connection, "Directors") && await TableExistsAsync(connection, "MovieDirectors");
        (string Category, string Condition)[] fields = [
            ("番号缺失或未规范", MetadataHealthDefinition.Number("m")),
            ("标题缺失", MetadataHealthDefinition.Title("m")),
            ("发行日期缺失", MetadataHealthDefinition.ReleaseDate("m")),
            ("厂商缺失", MetadataHealthDefinition.Studios("m")),
            ("演员缺失", MetadataHealthDefinition.Actors("m")),
            ("Provider 标签缺失", MetadataHealthDefinition.ProviderTags("m")),
            ("封面缺失", MetadataHealthDefinition.ImagePhysical("m", "Poster")),
            ("背景图缺失", MetadataHealthDefinition.ImagePhysical("m", "Fanart")),
            ("NFO 缺失", MetadataHealthDefinition.NfoPhysical("m", hasNfoDocuments)),
            ("预览图缺失", MetadataHealthDefinition.ImagePhysical("m", "Preview")),
            ("截图缺失", MetadataHealthDefinition.ImagePhysical("m", "Screenshot")),
            ("GIF 缺失", "EXISTS(SELECT 1 FROM Images i WHERE i.MovieId=m.Id AND i.ImageType='GIF' AND lmm_file_exists(i.FilePath)=1)"),
            ("导演缺失", MetadataHealthDefinition.Directors("m", hasDirectors)),
            ("简介缺失", MetadataHealthDefinition.Description("m")),
            ("系列缺失", MetadataHealthDefinition.Series("m")),
        ];
        var issues = new List<MaintenanceIssueDto>();
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT m.Id, COALESCE(m.Code,''), COALESCE(m.Title,''),
                   COALESCE((SELECT mf.FilePath FROM MediaFiles mf WHERE mf.MovieId=m.Id AND mf.IsPrimary=1 AND mf.MediaType='Video' LIMIT 1),''),
                   {string.Join(",", fields.Select(field => $"CASE WHEN ({field.Condition}) THEN 1 ELSE 0 END"))}
              FROM Movies m
             WHERE {MetadataHealthDefinition.StandardMovie("m")}
             ORDER BY m.Id
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) {
            cancellationToken.ThrowIfCancellationRequested();
            long id = reader.GetInt64(0);
            string name = reader.GetString(1);
            if (string.IsNullOrWhiteSpace(name)) name = reader.GetString(2);
            string path = reader.GetString(3);
            for (int index = 0; index < fields.Length; index++) {
                if (reader.GetInt64(index + 4) == 0)
                    issues.Add(new(fields[index].Category, "warning", fields[index].Category, name, id, path.Length == 0 ? null : path));
            }
        }
        await reader.DisposeAsync();
        await using var missingFiles = connection.CreateCommand();
        missingFiles.CommandText = $"""
            SELECT i.MovieId, COALESCE(m.Code,''), COALESCE(m.Title,''), i.FilePath
              FROM Images i JOIN Movies m ON m.Id=i.MovieId
             WHERE {MetadataHealthDefinition.StandardMovie("m")}
               AND {ActiveImageSql("i")}
               AND trim(COALESCE(i.FilePath,''))<>'' AND lmm_file_exists(i.FilePath)=0
             ORDER BY i.MovieId, i.Id
            """;
        await using var missingReader = await missingFiles.ExecuteReaderAsync(cancellationToken);
        while (await missingReader.ReadAsync(cancellationToken)) {
            cancellationToken.ThrowIfCancellationRequested();
            string name = missingReader.GetString(1);
            if (string.IsNullOrWhiteSpace(name)) name = missingReader.GetString(2);
            issues.Add(new("图片文件不存在", "warning", "图片文件不存在", name, missingReader.GetInt64(0), missingReader.GetString(3)));
        }
        return issues;
    }

    private static async Task AddMovieIssuesAsync(SqliteConnection connection, List<MaintenanceIssueDto> issues, bool excludeFolderLibraries, bool includeActorProfiles = true)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT m.Id,COALESCE(m.Code,''),COALESCE(m.Title,''),COALESCE(f.FilePath,''),COALESCE(f.ExistsState,''),
                   COALESCE(m.NfoPath,''),COALESCE(m.IsScraped,0),COALESCE(m.Description,''),
                   EXISTS(SELECT 1 FROM Images i WHERE i.MovieId=m.Id AND {ActiveImageSql("i")} AND i.ImageType IN ('Poster','GeneratedCard','Thumbnail')),
                   EXISTS(SELECT 1 FROM Images i WHERE i.MovieId=m.Id AND {ActiveImageSql("i")} AND i.ImageType IN ('Fanart','BigPic')),
                   EXISTS(SELECT 1 FROM Images i WHERE i.MovieId=m.Id AND {ActiveImageSql("i")} AND i.ImageType IN ('Preview','ExtraPic','Screenshot')),
                   EXISTS(SELECT 1 FROM MovieActors ma WHERE ma.MovieId=m.Id),
                   EXISTS(SELECT 1 FROM MovieTags mt WHERE mt.MovieId=m.Id)
              FROM Movies m LEFT JOIN MediaFiles f ON f.MovieId=m.Id AND f.IsPrimary=1 AND f.MediaType='Video'
             WHERE {ActiveMovieSql("m", excludeFolderLibraries)}
             ORDER BY m.Id
            """;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) {
            long id = reader.GetInt64(0);
            string name = reader.GetString(1); if (string.IsNullOrWhiteSpace(name)) name = reader.GetString(2);
            string path = reader.GetString(3);
            if (path.Length == 0) issues.Add(new("数据库记录不存在", "error", "缺少主视频文件记录", name, id, null));
            else if (reader.GetString(4) == "Missing") issues.Add(new("视频文件不存在", "error", "视频文件不存在", name, id, path));
            if (reader.GetString(5).Length == 0) issues.Add(new("NFO 缺失", "warning", "NFO 缺失", name, id, path));
            if (reader.GetInt64(6) == 0 || reader.GetString(7).Trim().Length == 0) issues.Add(new("Metadata 状态异常", "warning", "Metadata 状态异常", name, id, path));
            if (reader.GetInt64(8) == 0) issues.Add(new("封面缺失", "warning", "封面缺失", name, id, path));
            if (reader.GetInt64(9) == 0) issues.Add(new("背景图缺失", "warning", "背景图缺失", name, id, path));
            if (reader.GetInt64(10) == 0) issues.Add(new("预览图缺失", "warning", "预览图缺失", name, id, path));
            if (reader.GetInt64(11) == 0) issues.Add(new("演员缺失", "warning", "演员缺失", name, id, path));
            if (reader.GetInt64(12) == 0) issues.Add(new("标签缺失", "warning", "标签缺失", name, id, path));
        }
        await reader.DisposeAsync();
        if (includeActorProfiles && await ColumnExistsAsync(connection, "Actors", "ProfileFieldSourcesJson"))
            foreach (var issue in await ActorProfileIssuesAsync(connection)) issues.Add(issue);
    }

    private static async Task<IReadOnlyList<MaintenanceIssueDto>> ActorProfileIssuesAsync(SqliteConnection connection)
    {
        var result = new List<MaintenanceIssueDto>();
        connection.CreateFunction("lmm_file_exists", (string? path) => !string.IsNullOrWhiteSpace(path) && File.Exists(path) ? 1L : 0L);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT a.Id,a.Name FROM Actors a WHERE {ActorProfileProviderService.MissingActorPredicate} ORDER BY a.Name";
        command.Parameters.AddWithValue("$search", "");
        command.Parameters.AddWithValue("$like", "%");
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) result.Add(new("演员资料缺失", "info", "演员资料缺失", reader.GetString(1), null, null, reader.GetInt64(0)));
        return result;
    }

    private static async Task<IReadOnlyList<MaintenancePathDto>> ReadOrphanFilesAsync(SqliteConnection connection, string imageRoot, int limit, int offset, Stopwatch budget)
    {
        var knownCodes = await ReadSetAsync(connection, "SELECT lower(Code) FROM Movies WHERE trim(COALESCE(Code,''))<>''");
        var knownPaths = await ReadSetAsync(connection, "SELECT lower(FilePath) FROM MediaFiles");
        var result = new List<MaintenancePathDto>();
        foreach (string root in CandidateRoots(connection, imageRoot).Distinct(StringComparer.OrdinalIgnoreCase)) {
            if (!Directory.Exists(root)) continue;
            foreach (string file in EnumerateFilesBounded(root, budget, maxDirectories: 400, maxFiles: 5000)) {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (!SidecarExtensions.Contains(ext) || knownPaths.Contains(file.ToLowerInvariant())) continue;
                string name = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
                if (!knownCodes.Any(code => name.Contains(code))) result.Add(new("孤立文件", file, "没有匹配的影片番号或媒体记录"));
            }
        }
        return result.Skip(offset).Take(limit).ToList();
    }

    private static async Task<IReadOnlyList<MaintenancePathDto>> ReadDirectoryIssuesAsync(SqliteConnection connection, string imageRoot, int limit, int offset, Stopwatch budget)
    {
        var result = new List<MaintenancePathDto>();
        foreach (string root in CandidateRoots(connection, imageRoot).Distinct(StringComparer.OrdinalIgnoreCase)) {
            if (!Directory.Exists(root)) continue;
            foreach (string directory in EnumerateDirectoriesBounded(root, budget, maxDirectories: 3000)) {
                string[] files;
                try { files = Directory.GetFiles(directory); } catch { continue; }
                if (files.Length == 0) result.Add(new("空目录", directory, "空目录"));
                else if (!files.Any(file => VideoExtensions.Contains(Path.GetExtension(file).ToLowerInvariant()))) {
                    bool image = files.Any(file => new[] { ".jpg",".jpeg",".png",".webp" }.Contains(Path.GetExtension(file).ToLowerInvariant()));
                    bool nfo = files.Any(file => Path.GetExtension(file).Equals(".nfo", StringComparison.OrdinalIgnoreCase));
                    bool sub = files.Any(file => new[] { ".srt",".ass",".ssa",".vtt" }.Contains(Path.GetExtension(file).ToLowerInvariant()));
                    result.Add(new("无视频目录", directory, image ? "只有图片或附属文件，没有视频" : nfo ? "只有 NFO，没有视频" : sub ? "只有字幕，没有视频" : "没有视频"));
                }
            }
        }
        return result.Skip(offset).Take(limit).ToList();
    }

    private static IEnumerable<string> EnumerateFilesBounded(string root, Stopwatch budget, int maxDirectories, int maxFiles)
    {
        int fileCount = 0;
        foreach (string directory in EnumerateDirectoriesBounded(root, budget, maxDirectories)) {
            if (budget.ElapsedMilliseconds > FileSystemScanBudgetMs || fileCount >= maxFiles) yield break;
            string[] files;
            try { files = Directory.GetFiles(directory); } catch { continue; }
            foreach (string file in files) {
                if (budget.ElapsedMilliseconds > FileSystemScanBudgetMs || fileCount++ >= maxFiles) yield break;
                yield return file;
            }
        }
    }

    private static IEnumerable<string> EnumerateDirectoriesBounded(string root, Stopwatch budget, int maxDirectories)
    {
        var pending = new Queue<string>();
        pending.Enqueue(root);
        int visited = 0;
        while (pending.Count > 0 && visited < maxDirectories && budget.ElapsedMilliseconds <= FileSystemScanBudgetMs) {
            string directory = pending.Dequeue();
            visited++;
            yield return directory;
            string[] children;
            try { children = Directory.GetDirectories(directory); } catch { continue; }
            foreach (string child in children) {
                if (visited + pending.Count >= maxDirectories || budget.ElapsedMilliseconds > FileSystemScanBudgetMs) break;
                pending.Enqueue(child);
            }
        }
    }

    private static IEnumerable<string> CandidateRoots(SqliteConnection connection, string imageRoot)
    {
        if (!string.IsNullOrWhiteSpace(imageRoot)) yield return imageRoot;
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT FolderPath FROM LibraryFolders WHERE IsEnabled=1 LIMIT 16";
        using var reader = command.ExecuteReader();
        while (reader.Read()) yield return reader.GetString(0);
    }

    private static async Task<long> CountInvalidCacheAsync(SqliteConnection connection, Stopwatch budget) => (await ReadInvalidCacheAsync(connection, 200, budget)).Count;
    private static async Task<IReadOnlyList<string>> ReadInvalidCacheAsync(SqliteConnection connection, int limit, Stopwatch budget)
    {
        var result = new List<string>();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CachePath FROM ImageCacheEntries LIMIT $limit";
        command.Parameters.AddWithValue("$limit", limit);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) {
            if (budget.ElapsedMilliseconds > FileSystemScanBudgetMs) break;
            string path = reader.GetString(0);
            if (!File.Exists(path)) result.Add(path);
        }
        return result;
    }

    private static async Task<HashSet<string>> ReadSetAsync(SqliteConnection connection, string sql)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var command = connection.CreateCommand(); command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) if (!reader.IsDBNull(0)) result.Add(reader.GetString(0));
        return result;
    }

    private static async Task<bool> ColumnExistsAsync(SqliteConnection connection, string table, string column)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table.Replace("'", "''")}') WHERE name=$column";
        command.Parameters.AddWithValue("$column", column);
        return Convert.ToInt64(await command.ExecuteScalarAsync()) > 0;
    }

    private static async Task<HashSet<long>> ReadLongSetAsync(SqliteConnection connection, string sql)
    {
        var result = new HashSet<long>();
        await using var command = connection.CreateCommand(); command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) if (!reader.IsDBNull(0)) result.Add(reader.GetInt64(0));
        return result;
    }

    private static async Task<bool> TableExistsAsync(SqliteConnection connection, string table)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$table";
        command.Parameters.AddWithValue("$table", table);
        return Convert.ToInt64(await command.ExecuteScalarAsync() ?? 0L) > 0;
    }

    private static async Task<long> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand(); command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync() ?? 0L);
    }

    private static async Task<SqliteConnection> OpenAsync(string path)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Shared }.ToString());
        MetadataHealthDefinition.RegisterFileFunctions(connection);
        var fileExistsMemo = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var nfoExistsMemo = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        connection.CreateFunction("lmm_file_exists", (string? value) =>
            fileExistsMemo.GetOrAdd(value ?? string.Empty, static value => MetadataHealthDefinition.FileExists(value)) ? 1L : 0L);
        connection.CreateFunction("lmm_nfo_exists", (string? value) =>
            nfoExistsMemo.GetOrAdd(value ?? string.Empty, static value => MetadataHealthDefinition.ValidNfoPath(value) && MetadataHealthDefinition.FileExists(value)) ? 1L : 0L);
        await connection.OpenAsync();
        return connection;
    }
}
