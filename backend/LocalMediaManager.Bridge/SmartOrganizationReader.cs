using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record SmartOrganizationCategoryDto(string Key, string Label, long Count);
public sealed record SmartOrganizationIssueDto(string Category, string Severity, string Title, string Detail, long? MovieId, long? TaskId);
public sealed record SmartOrganizationReportDto(IReadOnlyList<SmartOrganizationCategoryDto> Categories, IReadOnlyList<SmartOrganizationIssueDto> Issues);

public static class SmartOrganizationReader
{
    private sealed class CacheEntry
    {
        internal readonly object Gate = new();
        internal long Stamp;
        internal SmartOrganizationReportDto? Report;
        internal Task<SmartOrganizationReportDto>? InFlight;
        internal int BuildCount;
    }

    private static readonly ConcurrentDictionary<string, CacheEntry> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static Task<SmartOrganizationReportDto> ReadAsync(string databasePath, string? category, int limit,
        CancellationToken cancellationToken = default)
    {
        string path = Path.GetFullPath(databasePath);
        long stamp = DatabaseStamp(path);
        CacheEntry entry = Cache.GetOrAdd(path, static _ => new CacheEntry());
        Task<SmartOrganizationReportDto> inFlight;
        lock (entry.Gate) {
            if (entry.Report is not null && entry.Stamp == stamp)
                return Task.FromResult(Project(entry.Report, category, limit));

            if (entry.InFlight is null) {
                var completion = new TaskCompletionSource<SmartOrganizationReportDto>(TaskCreationOptions.RunContinuationsAsynchronously);
                entry.InFlight = completion.Task;
                entry.Stamp = stamp;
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
                if (entry.Stamp == stamp) entry.Report = report;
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
        await AddImagesAsync(connection, groups);
        await AddTasksAsync(connection, groups);
        var categories = new[] {
            Category("duplicates", "重复影片", groups),
            Category("missing-media", "缺失文件", groups),
            Category("metadata", "资料不完整", groups),
            Category("images", "图片异常", groups),
            Category("tasks", "失败任务", groups),
        };
        return new(categories, groups.Values.SelectMany(value => value).ToList());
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
        const string code = "lower(replace(replace(replace(COALESCE(m.Code,''),'-',''),'_',''),' ',''))";
        var reasons = new Dictionary<long, List<string>>();
        await AddDuplicateReasonsAsync(connection, reasons, $"SELECT DISTINCT m.Id, '相同番号：' || {code} FROM Movies m WHERE trim(COALESCE(m.Code,''))<>'' AND {code} IN (SELECT {code} FROM Movies m GROUP BY {code} HAVING COUNT(*)>1)");
        await AddDuplicateReasonsAsync(connection, reasons, "SELECT DISTINCT f.MovieId, '相同文件 hash：' || lower(trim(f.FileHash)) FROM MediaFiles f WHERE f.MediaType='Video' AND COALESCE(f.ExistsState,'')<>'Missing' AND trim(COALESCE(f.FileHash,''))<>'' AND lower(trim(f.FileHash)) IN (SELECT lower(trim(FileHash)) FROM MediaFiles WHERE MediaType='Video' AND COALESCE(ExistsState,'')<>'Missing' AND trim(COALESCE(FileHash,''))<>'' GROUP BY lower(trim(FileHash)) HAVING COUNT(*)>1)");
        await AddDuplicateReasonsAsync(connection, reasons, "SELECT DISTINCT f.MovieId, '重复媒体路径：' || lower(trim(f.NormalizedPath)) FROM MediaFiles f WHERE f.MediaType='Video' AND COALESCE(f.ExistsState,'')<>'Missing' AND trim(COALESCE(f.NormalizedPath,''))<>'' AND lower(trim(f.NormalizedPath)) IN (SELECT lower(trim(NormalizedPath)) FROM MediaFiles WHERE MediaType='Video' AND COALESCE(ExistsState,'')<>'Missing' AND trim(COALESCE(NormalizedPath,''))<>'' GROUP BY lower(trim(NormalizedPath)) HAVING COUNT(*)>1)");
        foreach ((long movieId, List<string> entries) in reasons) Add(groups, new("duplicates", "warning", "发现重复影片", string.Join("；", entries.Distinct()), movieId, null));
    }

    private static async Task AddDuplicateReasonsAsync(SqliteConnection connection, IDictionary<long, List<string>> reasons, string sql)
    {
        await using var command = connection.CreateCommand(); command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) {
            long id = reader.GetInt64(0);
            if (!reasons.TryGetValue(id, out var entries)) reasons[id] = entries = [];
            entries.Add(reader.GetString(1));
        }
    }

    private static Task AddMissingMediaAsync(SqliteConnection connection, IDictionary<string, List<SmartOrganizationIssueDto>> groups) =>
        AddMoviesAsync(connection, groups, "missing-media", "error", "媒体文件不存在", "数据库有视频文件记录，但扫描状态为 Missing。", "SELECT DISTINCT m.Id FROM Movies m JOIN MediaFiles f ON f.MovieId=m.Id WHERE f.MediaType='Video' AND f.ExistsState='Missing'");

    private static async Task AddMetadataAsync(SqliteConnection connection, IDictionary<string, List<SmartOrganizationIssueDto>> groups)
    {
        bool hasNfo = await TableExistsAsync(connection, "NfoDocuments");
        string standard = MetadataHealthDefinition.StandardMovie("m");
        string source = hasNfo ? "(COALESCE(m.IsScraped,0)=1 OR EXISTS(SELECT 1 FROM NfoDocuments n WHERE n.MovieId=m.Id))" : "COALESCE(m.IsScraped,0)=1";
        string complete = MetadataHealthDefinition.Complete("m", hasNfo);
        await AddMoviesAsync(connection, groups, "metadata", "warning", "未刮削", "从未成功完成 Metadata Sync 或 NFO 导入。", $"SELECT m.Id FROM Movies m WHERE {standard} AND NOT ({source})");
        await AddMoviesAsync(connection, groups, "metadata", "warning", "缺少核心资料", "已刮削或已导入 NFO，但未达到当前资料完整度规则。", $"SELECT m.Id FROM Movies m WHERE {standard} AND ({source}) AND NOT ({complete})");
        await AddTasksAsync(connection, groups, "metadata", "同步任务失败", "Metadata Sync 未成功完成，可在任务中心查看详情。", "TaskType='Sync' AND Status IN ('Failed','Blocked','NoResult')");
    }

    private static async Task AddImagesAsync(SqliteConnection connection, IDictionary<string, List<SmartOrganizationIssueDto>> groups)
    {
        string active = MetadataHealthDefinition.ActiveMovie("m");
        await AddMoviesAsync(connection, groups, "images", "warning", "缺少 Poster", "没有可访问的 Poster 文件。", $"SELECT m.Id FROM Movies m WHERE {active} AND NOT ({MetadataHealthDefinition.ImagePhysical("m", "Poster")})");
        await AddMoviesAsync(connection, groups, "images", "warning", "缺少 Fanart", "没有可访问的 Fanart 文件。", $"SELECT m.Id FROM Movies m WHERE {active} AND NOT ({MetadataHealthDefinition.ImagePhysical("m", "Fanart")})");
        await AddMoviesAsync(connection, groups, "images", "warning", "图片文件丢失", "数据库已有 Poster 或 Fanart 记录，但对应图片文件不存在。", "SELECT DISTINCT m.Id FROM Movies m JOIN Images i ON i.MovieId=m.Id WHERE i.ImageType IN ('Poster','Fanart') AND trim(COALESCE(i.FilePath,''))<>'' AND lmm_file_exists(i.FilePath)=0");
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
    private static long DatabaseStamp(string path) => new[] { path, path + "-wal", path + "-shm" }
        .Where(File.Exists)
        .Select(File.GetLastWriteTimeUtc)
        .Select(value => value.Ticks)
        .DefaultIfEmpty(0)
        .Max();

    private static async Task<SqliteConnection> OpenAsync(string path) { var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Shared }.ToString()); MetadataHealthDefinition.RegisterFileFunctions(connection); await connection.OpenAsync(); return connection; }
}
