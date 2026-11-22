using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record SmartOrganizationCategoryDto(string Key, string Label, long Count);
public sealed record SmartOrganizationIssueDto(string Category, string Severity, string Title, string Detail, long? MovieId, long? TaskId);
public sealed record SmartImageRepairBreakdownDto(long MissingPoster, long MissingFanart, long NoNumber, long WithNumber);
public sealed record SmartOrganizationReportDto(IReadOnlyList<SmartOrganizationCategoryDto> Categories, IReadOnlyList<SmartOrganizationIssueDto> Issues,
    SmartImageRepairBreakdownDto? ImageRepairBreakdown = null);

public static class SmartOrganizationReader
{
    private sealed class CacheEntry
    {
        internal readonly object Gate = new();
        internal long Stamp;
        internal long MainStamp;
        internal DateTimeOffset BuiltAt;
        internal SmartOrganizationReportDto? Report;
        internal Task<SmartOrganizationReportDto>? InFlight;
        internal int BuildCount;
    }

    private static readonly ConcurrentDictionary<string, CacheEntry> Cache = new(StringComparer.OrdinalIgnoreCase);
    // Background sync/scan writes touch the WAL continuously. The report is an
    // overview, not a transactional read model, so cap rebuild frequency rather
    // than rebuilding for every WAL revision while the user is browsing.
    private static readonly TimeSpan MinimumRebuildInterval = TimeSpan.FromSeconds(60);

    public static Task<SmartOrganizationReportDto> ReadAsync(string databasePath, string? category, int limit,
        CancellationToken cancellationToken = default, bool forceRefresh = false)
    {
        string path = Path.GetFullPath(databasePath);
        long stamp = DatabaseStamp(path);
        long mainStamp = DatabaseMainStamp(path);
        CacheEntry entry = Cache.GetOrAdd(path, static _ => new CacheEntry());
        Task<SmartOrganizationReportDto> inFlight;
        lock (entry.Gate) {
            if (!forceRefresh && entry.Report is not null) {
                if (entry.Stamp == stamp) return Task.FromResult(Project(entry.Report, category, limit));
                // WAL-only writes during scanning/sync are high-frequency. Keep
                // the overview stable for a bounded interval; a main-database
                // change (migration/checkpoint) still invalidates immediately.
                if (entry.MainStamp == mainStamp && DateTimeOffset.UtcNow - entry.BuiltAt < MinimumRebuildInterval)
                    return Task.FromResult(Project(entry.Report, category, limit));
            }

            if (entry.InFlight is null) {
                var completion = new TaskCompletionSource<SmartOrganizationReportDto>(TaskCreationOptions.RunContinuationsAsynchronously);
                entry.InFlight = completion.Task;
                entry.Stamp = stamp;
                entry.MainStamp = mainStamp;
                entry.BuildCount++;
                inFlight = completion.Task;
                _ = PopulateAsync(path, entry, stamp, completion);
            } else inFlight = entry.InFlight;
        }
        return AwaitReportAsync(inFlight, category, limit, cancellationToken);
    }

    internal static int BuildCountForTests(string databasePath) =>
        Cache.TryGetValue(Path.GetFullPath(databasePath), out CacheEntry? entry) ? entry.BuildCount : 0;

    private static async Task<SmartOrganizationReportDto> AwaitReportAsync(Task<SmartOrganizationReportDto> task,
        string? category, int limit, CancellationToken cancellationToken)
    {
        SmartOrganizationReportDto report = await task.WaitAsync(cancellationToken);
        return Project(report, category, limit);
    }

    private static async Task PopulateAsync(string databasePath, CacheEntry entry, long stamp,
        TaskCompletionSource<SmartOrganizationReportDto> completion)
    {
        try {
            SmartOrganizationReportDto report = await BuildAsync(databasePath);
            lock (entry.Gate) {
                if (entry.Stamp == stamp) {
                    entry.Report = report;
                    entry.BuiltAt = DateTimeOffset.UtcNow;
                }
                if (ReferenceEquals(entry.InFlight, completion.Task)) entry.InFlight = null;
            }
            completion.TrySetResult(report);
        } catch (Exception error) {
            lock (entry.Gate) {
                if (ReferenceEquals(entry.InFlight, completion.Task)) entry.InFlight = null;
            }
            completion.TrySetException(error);
        }
    }

    private static async Task<SmartOrganizationReportDto> BuildAsync(string databasePath)
    {
        await using var connection = await OpenAsync(databasePath);
        var groups = new Dictionary<string, List<SmartOrganizationIssueDto>>(StringComparer.Ordinal);
        await AddDuplicatesAsync(connection, groups);
        await AddMissingMediaAsync(connection, groups);
        await AddMetadataAsync(connection, groups);
        SmartImageRepairBreakdownDto imageRepairBreakdown = await AddImagesAsync(connection, groups);
        await AddTasksAsync(connection, groups);
        var categories = new[] {
            Category("duplicates", "重复影片", groups),
            Category("missing-media", "缺失文件", groups),
            Category("metadata", "资料不完整", groups),
            Category("images", "图片异常", groups),
            Category("tasks", "失败任务", groups),
        };
        return new(categories, groups.Values.SelectMany(value => value).ToList(), imageRepairBreakdown);
    }

    private static SmartOrganizationReportDto Project(SmartOrganizationReportDto report, string? category, int limit)
    {
        string selected = NormalizeCategory(category);
        IEnumerable<SmartOrganizationIssueDto> issues = selected == "all"
            ? report.Issues
            : report.Issues.Where(item => item.Category.Equals(selected, StringComparison.Ordinal));
        return report with { Issues = issues.Take(Math.Clamp(limit, 1, 500)).ToList() };
    }

    private static SmartOrganizationCategoryDto Category(string key, string label, IReadOnlyDictionary<string, List<SmartOrganizationIssueDto>> groups) =>
        new(key, label, groups.TryGetValue(key, out var items) ? items.Count : 0);

    private static async Task AddDuplicatesAsync(SqliteConnection connection, IDictionary<string, List<SmartOrganizationIssueDto>> groups)
    {
        // Use the same eligibility and grouping rules as the duplicate handling page.
        DuplicateResultsDto report = await ProductReader.ReadDuplicateResultsAsync(connection.DataSource, "all", 100);
        foreach (var movie in report.Groups.SelectMany(group => group.Items).GroupBy(item => item.MovieId))
            Add(groups, new("duplicates", "warning", "发现重复影片", "符合重复影片处理页的番号、路径或 hash 规则。", movie.Key, null));
    }
    private static async Task AddMissingMediaAsync(SqliteConnection connection, IDictionary<string, List<SmartOrganizationIssueDto>> groups)
    {
        bool hasFolderColumn = await ColumnExistsAsync(connection, "Libraries", "IsFolder");
        string folderFilter = MetadataHealthDefinition.NonFolderLibrary("l", hasFolderColumn);
        await AddMoviesAsync(connection, groups, "missing-media", "error", "媒体文件不存在", "数据库有视频文件记录，但扫描状态为 Missing。",
            $"SELECT DISTINCT m.Id FROM Movies m JOIN MediaFiles f ON f.MovieId=m.Id LEFT JOIN Libraries l ON l.Id=f.LibraryId WHERE f.IsPrimary=1 AND f.MediaType='Video' AND f.ExistsState='Missing' AND {folderFilter}");
    }

    private static async Task AddMetadataAsync(SqliteConnection connection, IDictionary<string, List<SmartOrganizationIssueDto>> groups)
    {
        bool hasNfo = await TableExistsAsync(connection, "NfoDocuments");
        string standard = MetadataHealthDefinition.StandardMovie("m");
        string source = hasNfo ? "(COALESCE(m.IsScraped,0)=1 OR EXISTS(SELECT 1 FROM NfoDocuments n WHERE n.MovieId=m.Id))" : "COALESCE(m.IsScraped,0)=1";
        string complete = MetadataHealthDefinition.Complete("m", hasNfo);
        (string Label, string Predicate)[] required = [
            ("标准化番号", MetadataHealthDefinition.Number("m")),
            ("标题", MetadataHealthDefinition.Title("m")),
            ("发行日期", MetadataHealthDefinition.ReleaseDate("m")),
            ("片商", MetadataHealthDefinition.Studios("m")),
            ("演员", MetadataHealthDefinition.Actors("m")),
            ("Provider 标签", MetadataHealthDefinition.ProviderTags("m")),
            ("Poster", MetadataHealthDefinition.ImagePhysical("m", "Poster")),
            ("Fanart", MetadataHealthDefinition.ImagePhysical("m", "Fanart")),
            ("NFO", MetadataHealthDefinition.NfoPhysical("m", hasNfo)),
        ];
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT m.Id,COALESCE(NULLIF(TRIM(m.Code),''),'未识别番号'),CASE WHEN {source} THEN 1 ELSE 0 END,"
            + string.Join(",", required.Select(field => $"CASE WHEN {field.Predicate} THEN 1 ELSE 0 END"))
            + $" FROM Movies m WHERE {standard} AND NOT ({complete}) ORDER BY m.Id";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) {
            string[] missing = required.Where((_, index) => reader.GetInt64(index + 3) == 0)
                .Select(field => field.Label).ToArray();
            bool hasSource = reader.GetInt64(2) == 1;
            string detail = $"番号：{reader.GetString(1)}；缺少：{string.Join("、", missing)}。"
                + (hasSource ? "已有同步或 NFO 记录。" : "尚无成功的同步或 NFO 导入记录。");
            Add(groups, new("metadata", "warning", hasSource ? "缺少核心资料" : "未刮削",
                detail, reader.GetInt64(0), null));
        }
    }

    private static async Task<SmartImageRepairBreakdownDto> AddImagesAsync(SqliteConnection connection, IDictionary<string, List<SmartOrganizationIssueDto>> groups)
    {
        string active = MetadataHealthDefinition.ActiveMovie("m");
        string poster = MetadataHealthDefinition.ImagePhysical("m", "Poster");
        string fanart = MetadataHealthDefinition.ImagePhysical("m", "Fanart");
        long missingPoster = 0, missingFanart = 0, noNumber = 0, withNumber = 0;
        await using (var read = connection.CreateCommand()) {
            read.CommandText = $"SELECT m.Id,COALESCE(TRIM(m.Code),''),CASE WHEN {poster} THEN 1 ELSE 0 END,CASE WHEN {fanart} THEN 1 ELSE 0 END FROM Movies m WHERE {active} ORDER BY m.Id";
            await using var rows = await read.ExecuteReaderAsync();
            while (await rows.ReadAsync()) {
                bool hasPoster = rows.GetInt64(2) == 1;
                bool hasFanart = rows.GetInt64(3) == 1;
                if (hasPoster && hasFanart) continue;
                if (!hasPoster) missingPoster++;
                if (!hasFanart) missingFanart++;
                string missing = !hasPoster && !hasFanart ? "Poster、Fanart" : hasPoster ? "Fanart" : "Poster";
                bool hasNumber = !string.IsNullOrWhiteSpace(rows.GetString(1));
                if (hasNumber) withNumber++; else noNumber++;
                string numberHint = !hasNumber
                    ? " 未保存番号，此图片修复入口会跳过；请先在影片详情核对番号，或上传图片。"
                    : string.Empty;
                Add(groups, new("images", "warning", hasPoster ? "缺少 Fanart" : "缺少 Poster",
                    $"没有可访问的 {missing} 文件。{numberHint}", rows.GetInt64(0), null));
            }
        }
        await AddMoviesAsync(connection, groups, "images", "warning", "图片文件丢失", "数据库已有 Poster 或 Fanart 记录，但对应图片文件不存在。", $"SELECT DISTINCT m.Id FROM Movies m JOIN Images i ON i.MovieId=m.Id WHERE {active} AND i.ImageType IN ('Poster','Fanart') AND trim(COALESCE(i.FilePath,''))<>'' AND lmm_file_exists(i.FilePath)=0 AND NOT EXISTS(SELECT 1 FROM Images usable WHERE usable.MovieId=m.Id AND usable.ImageType=i.ImageType AND lmm_file_exists(usable.FilePath)=1)");
        return new(missingPoster, missingFanart, noNumber, withNumber);
    }

    public static async Task<long[]> ReadImageIssueIdsAsync(string path, CancellationToken token = default)
    {
        await using var db = await OpenAsync(path);
        await using var read = db.CreateCommand();
        read.CommandText = $"SELECT m.Id FROM Movies m WHERE {MetadataHealthDefinition.ActiveMovie("m")} AND (NOT ({MetadataHealthDefinition.ImagePhysical("m", "Poster")}) OR NOT ({MetadataHealthDefinition.ImagePhysical("m", "Fanart")}))";
        var ids = new List<long>();
        await using var rows = await read.ExecuteReaderAsync(token);
        while (await rows.ReadAsync(token)) ids.Add(rows.GetInt64(0));
        return ids.ToArray();
    }

    private static Task AddTasksAsync(SqliteConnection connection, IDictionary<string, List<SmartOrganizationIssueDto>> groups) =>
        AddTasksAsync(connection, groups, "tasks", "需处理的任务", "任务处于 Failed、Blocked 或 NoResult 状态，符合现有重试条件。", "Status IN ('Failed','Blocked','NoResult')");

    private static async Task AddMoviesAsync(SqliteConnection connection, IDictionary<string, List<SmartOrganizationIssueDto>> groups, string category, string severity, string title, string detail, string sql)
    {
        await using var command = connection.CreateCommand(); command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) Add(groups, new(category, severity, title, detail, reader.GetInt64(0), null));
    }

    private static async Task AddTasksAsync(SqliteConnection connection, IDictionary<string, List<SmartOrganizationIssueDto>> groups, string category, string title, string detail, string predicate)
    {
        await using var command = connection.CreateCommand(); command.CommandText = $"SELECT Id,Status,CurrentMovieId FROM Tasks WHERE {predicate} ORDER BY Id DESC";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) {
            string status = reader.GetString(1);
            Add(groups, new(category, status == "Failed" ? "error" : "warning", title, $"{detail} 当前状态：{status}。", reader.IsDBNull(2) ? null : reader.GetInt64(2), reader.GetInt64(0)));
        }
    }

    private static void Add(IDictionary<string, List<SmartOrganizationIssueDto>> groups, SmartOrganizationIssueDto issue)
    {
        if (!groups.TryGetValue(issue.Category, out var items)) groups[issue.Category] = items = [];
        int existing = issue.MovieId.HasValue && issue.TaskId is null ? items.FindIndex(item => item.MovieId == issue.MovieId && item.TaskId is null) : -1;
        if (existing >= 0) { items[existing] = items[existing] with { Detail = $"{items[existing].Detail}；{issue.Title}：{issue.Detail}" }; return; }
        items.Add(issue);
    }

    private static string NormalizeCategory(string? category) => category?.Trim().ToLowerInvariant() switch { "duplicates" or "missing-media" or "metadata" or "images" or "tasks" => category.Trim().ToLowerInvariant(), _ => "all" };
    private static async Task<bool> TableExistsAsync(SqliteConnection connection, string table) { await using var command = connection.CreateCommand(); command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$table"; command.Parameters.AddWithValue("$table", table); return Convert.ToInt64(await command.ExecuteScalarAsync() ?? 0L) > 0; }
    private static async Task<bool> ColumnExistsAsync(SqliteConnection connection, string table, string column)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info([{table.Replace("]", "]]", StringComparison.Ordinal)}])";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
    private static long DatabaseMainStamp(string path)
    {
        try { return File.GetLastWriteTimeUtc(path).Ticks; }
        catch { return 0; }
    }
    private static long DatabaseStamp(string path) => new[] { path, path + "-wal", path + "-shm" }
        .Where(File.Exists)
        .Select(File.GetLastWriteTimeUtc)
        .Select(value => value.Ticks)
        .DefaultIfEmpty(0)
        .Max();

    private static async Task<SqliteConnection> OpenAsync(string path) {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            Pooling = true,
            DefaultTimeout = 1,
        }.ToString());
        MetadataHealthDefinition.RegisterMemoizedFileFunctions(connection);
        await connection.OpenAsync();
        await SqlitePriority.ConfigureConnectionAsync(connection, SqliteOpenMode.ReadOnly);
        return connection;
    }
}
