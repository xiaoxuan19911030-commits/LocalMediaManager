using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record SmartOrganizationCategoryDto(string Key, string Label, long Count);
public sealed record SmartOrganizationIssueDto(string Category, string Severity, string Title, string Detail, long? MovieId, long? TaskId);
public sealed record SmartImageRepairBreakdownDto(long MissingPoster, long MissingFanart, long NoNumber, long WithNumber, long MissingLocalCover = 0);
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

    public static void Invalidate(string databasePath) =>
        Cache.TryRemove(Path.GetFullPath(databasePath), out _);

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
        var groups = new Dictionary<string, List<SmartOrganizationIssueDto>>(StringComparer.Ordinal);
        var movieIndex = new Dictionary<(string Category, long MovieId), int>();
        List<(long Id, string Code, bool HasSource, bool[] DbRequired, bool IsStandard, bool IsLocalOrFolder)> movieRows;
        List<(long MovieId, string ImageType, string FilePath)> imageRows;
        List<(long MovieId, string NfoPath)> nfoRows;
        bool hasNfo;
        bool hasFolderColumn;

        await using (var connection = await OpenAsync(databasePath)) {
            await AddMissingMediaAsync(connection, groups, movieIndex);
            hasNfo = await TableExistsAsync(connection, "NfoDocuments");
            hasFolderColumn = await ColumnExistsAsync(connection, "Libraries", "IsFolder");
            movieRows = await ReadMoviesForAnalysisAsync(connection, hasNfo, hasFolderColumn);
            imageRows = await ReadActiveMovieImagesAsync(connection);
            nfoRows = await ReadStandardMovieNfosAsync(connection, hasNfo, hasFolderColumn);
            await AddTasksAsync(connection, groups, movieIndex);
        }

        // Duplicate analysis opens its own short-lived read connection and performs
        // batch filesystem probes; run it after closing the outer SQLite snapshot.
        await AddDuplicatesAsync(databasePath, groups, movieIndex);

        // Batch-check all unique image and NFO paths outside SQLite (one readdir per unique directory).
        var uniquePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach ((_, _, string path) in imageRows) if (!string.IsNullOrWhiteSpace(path)) uniquePaths.Add(path);
        foreach ((_, string path) in nfoRows) if (MetadataHealthDefinition.ValidNfoPath(path)) uniquePaths.Add(path);
        Dictionary<string, bool> existsMap = MaintenanceReader.CheckPathsBatch(uniquePaths, null, CancellationToken.None);

        var hasPoster = new HashSet<long>();
        var hasFanart = new HashSet<long>();
        var hasAnyLocalVisual = new HashSet<long>();
        var hasExactPoster = new HashSet<long>();
        var hasExactFanart = new HashSet<long>();
        var brokenExactImageMovies = new HashSet<(long MovieId, string ExactType)>();
        foreach ((long movieId, string imageType, string path) in imageRows) {
            bool exists = !string.IsNullOrWhiteSpace(path) && existsMap.GetValueOrDefault(path);
            if (exists) {
                hasAnyLocalVisual.Add(movieId);
                if (imageType.Equals("Poster", StringComparison.OrdinalIgnoreCase)) { hasPoster.Add(movieId); hasExactPoster.Add(movieId); }
                else if (imageType.Equals("Fanart", StringComparison.OrdinalIgnoreCase)) { hasFanart.Add(movieId); hasExactFanart.Add(movieId); }
                else if (imageType.Equals("BigPic", StringComparison.OrdinalIgnoreCase)
                    || imageType.Equals("Thumbnail", StringComparison.OrdinalIgnoreCase)) hasFanart.Add(movieId);
            } else if (imageType.Equals("Poster", StringComparison.OrdinalIgnoreCase)
                || imageType.Equals("Fanart", StringComparison.OrdinalIgnoreCase)) {
                brokenExactImageMovies.Add((movieId, imageType.Equals("Poster", StringComparison.OrdinalIgnoreCase) ? "Poster" : "Fanart"));
            }
        }
        var hasNfoPhysical = new HashSet<long>();
        foreach ((long movieId, string path) in nfoRows)
            if (MetadataHealthDefinition.ValidNfoPath(path) && existsMap.GetValueOrDefault(path))
                hasNfoPhysical.Add(movieId);

        string[] dbLabels = ["标准化番号", "标题", "发行日期", "片商", "演员", "Provider 标签"];
        long missingPoster = 0, missingFanart = 0, noNumber = 0, withNumber = 0, missingLocalCover = 0;
        var standardActiveIds = new HashSet<long>(movieRows.Count);
        foreach ((long id, string code, bool hasSource, bool[] dbRequired, bool isStandard, bool isLocalOrFolder) in movieRows) {
            bool posterOk = hasPoster.Contains(id);
            bool fanartOk = hasFanart.Contains(id);
            if (isStandard) {
                bool nfoOk = hasNfoPhysical.Contains(id);
                if (!(dbRequired[0] && dbRequired[1] && dbRequired[2] && dbRequired[3] && dbRequired[4] && dbRequired[5] && posterOk && fanartOk && nfoOk)) {
                    var missing = new List<string>(9);
                    for (int i = 0; i < dbLabels.Length; i++) if (!dbRequired[i]) missing.Add(dbLabels[i]);
                    if (!posterOk) missing.Add("Poster");
                    if (!fanartOk) missing.Add("Fanart");
                    if (!nfoOk) missing.Add("NFO");
                    string displayCode = string.IsNullOrWhiteSpace(code) ? "未识别番号" : code;
                    string detail = $"番号：{displayCode}；缺少：{string.Join("、", missing)}。"
                        + (hasSource ? "已有同步或 NFO 记录。" : "尚无成功的同步或 NFO 导入记录。");
                    Add(groups, movieIndex, new("metadata", "warning", hasSource ? "缺少核心资料" : "未刮削", detail, id, null));
                }
            }
            if (isLocalOrFolder) {
                // 普通媒体库 / 文件夹媒体库没有番号和海报体系：只要有有效截图或封面图即视为正常。
                if (!hasAnyLocalVisual.Contains(id)) {
                    missingLocalCover++;
                    Add(groups, movieIndex, new("images", "warning", "缺少截图或封面",
                        "普通/文件夹媒体库影片尚未生成截图或封面，可在影片详情生成截图或挑选封面。", id, null));
                }
                continue;
            }
            standardActiveIds.Add(id);
            if (!posterOk || !fanartOk) {
                if (!posterOk) missingPoster++;
                if (!fanartOk) missingFanart++;
                string missing = !posterOk && !fanartOk ? "Poster、Fanart" : posterOk ? "Fanart" : "Poster";
                bool hasNumber = !string.IsNullOrWhiteSpace(code);
                if (hasNumber) withNumber++; else noNumber++;
                string numberHint = !hasNumber
                    ? " 未保存番号，此图片修复入口会跳过；请先在影片详情核对番号，或上传图片。"
                    : string.Empty;
                Add(groups, movieIndex, new("images", "warning", posterOk ? "缺少 Fanart" : "缺少 Poster",
                    $"没有可访问的 {missing} 文件。{numberHint}", id, null));
            }
        }
        var reportedBrokenMovies = new HashSet<long>();
        foreach ((long movieId, string exactType) in brokenExactImageMovies) {
            if (!standardActiveIds.Contains(movieId) || reportedBrokenMovies.Contains(movieId)) continue;
            bool hasUsable = exactType == "Poster" ? hasExactPoster.Contains(movieId) : hasExactFanart.Contains(movieId);
            if (!hasUsable) {
                reportedBrokenMovies.Add(movieId);
                Add(groups, movieIndex, new("images", "warning", "图片文件丢失", "数据库已有 Poster 或 Fanart 记录，但对应图片文件不存在。", movieId, null));
            }
        }

        SmartImageRepairBreakdownDto imageRepairBreakdown = new(missingPoster, missingFanart, noNumber, withNumber, missingLocalCover);
        var categories = new[] {
            Category("duplicates", "重复影片", groups),
            Category("missing-media", "缺失文件", groups),
            Category("metadata", "资料不完整", groups),
            Category("images", "图片异常", groups),
            Category("tasks", "失败任务", groups),
        };
        return new(categories, groups.Values.SelectMany(value => value).ToList(), imageRepairBreakdown);
    }

    private static async Task<List<(long Id, string Code, bool HasSource, bool[] DbRequired, bool IsStandard, bool IsLocalOrFolder)>> ReadMoviesForAnalysisAsync(
        SqliteConnection connection, bool hasNfo, bool hasFolderColumn)
    {
        string active = MetadataHealthDefinition.ActiveMovie("m");
        string standard = MetadataHealthDefinition.StandardMovie("m", hasFolderColumn);
        string localOrFolder = MetadataHealthDefinition.LocalOrFolderOnlyMovie("m", hasFolderColumn);
        string source = hasNfo ? "(COALESCE(m.IsScraped,0)=1 OR EXISTS(SELECT 1 FROM NfoDocuments n WHERE n.MovieId=m.Id))" : "COALESCE(m.IsScraped,0)=1";
        string[] predicates = [
            MetadataHealthDefinition.Number("m"),
            MetadataHealthDefinition.Title("m"),
            MetadataHealthDefinition.ReleaseDate("m"),
            MetadataHealthDefinition.Studios("m"),
            MetadataHealthDefinition.Actors("m"),
            MetadataHealthDefinition.ProviderTags("m"),
        ];
        var rows = new List<(long, string, bool, bool[], bool, bool)>();
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT m.Id, COALESCE(TRIM(m.Code),''),
                   CASE WHEN {source} THEN 1 ELSE 0 END,
                   CASE WHEN {standard} THEN 1 ELSE 0 END,
                   CASE WHEN {localOrFolder} THEN 1 ELSE 0 END,
                   {string.Join(",", predicates.Select(p => $"CASE WHEN {p} THEN 1 ELSE 0 END"))}
              FROM Movies m
             WHERE {active}
             ORDER BY m.Id
            """;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) {
            var dbRequired = new bool[predicates.Length];
            for (int i = 0; i < predicates.Length; i++) dbRequired[i] = reader.GetInt64(i + 5) == 1;
            rows.Add((reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2) == 1, dbRequired, reader.GetInt64(3) == 1, reader.GetInt64(4) == 1));
        }
        return rows;
    }

    private static async Task<List<(long MovieId, string ImageType, string FilePath)>> ReadActiveMovieImagesAsync(SqliteConnection connection)
    {
        var rows = new List<(long, string, string)>();
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT i.MovieId, i.ImageType, i.FilePath
              FROM Images i JOIN Movies m ON m.Id=i.MovieId
             WHERE {MetadataHealthDefinition.ActiveMovie("m")}
               AND trim(COALESCE(i.FilePath,''))<>''
               AND i.ImageType IN ('Poster','Fanart','BigPic','Thumbnail','Screenshot','GeneratedCard')
            """;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) rows.Add((reader.GetInt64(0), reader.GetString(1), reader.GetString(2)));
        return rows;
    }

    private static async Task<List<(long MovieId, string NfoPath)>> ReadStandardMovieNfosAsync(SqliteConnection connection, bool hasNfo, bool hasFolderColumn)
    {
        var rows = new List<(long, string)>();
        string standard = MetadataHealthDefinition.StandardMovie("m", hasFolderColumn);
        await using (var command = connection.CreateCommand()) {
            command.CommandText = $"SELECT m.Id, m.NfoPath FROM Movies m WHERE {standard} AND trim(COALESCE(m.NfoPath,''))<>''";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) rows.Add((reader.GetInt64(0), reader.GetString(1)));
        }
        if (hasNfo) {
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT d.MovieId, d.FilePath FROM NfoDocuments d JOIN Movies m ON m.Id=d.MovieId WHERE {standard} AND trim(COALESCE(d.FilePath,''))<>''";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) rows.Add((reader.GetInt64(0), reader.GetString(1)));
        }
        return rows;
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

    private static async Task AddDuplicatesAsync(string databasePath, IDictionary<string, List<SmartOrganizationIssueDto>> groups, Dictionary<(string Category, long MovieId), int> movieIndex)
    {
        // Use the same eligibility and grouping rules as the duplicate handling page.
        DuplicateResultsDto report = await ProductReader.ReadDuplicateResultsAsync(databasePath, "all", 100);
        foreach (var movie in report.Groups.SelectMany(group => group.Items).GroupBy(item => item.MovieId))
            Add(groups, movieIndex, new("duplicates", "warning", "发现重复影片", "符合重复影片处理页的番号、路径或 hash 规则。", movie.Key, null));
    }
    private static async Task AddMissingMediaAsync(SqliteConnection connection, IDictionary<string, List<SmartOrganizationIssueDto>> groups, Dictionary<(string Category, long MovieId), int> movieIndex)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT m.Id,
                   COALESCE(NULLIF(trim(m.Code), ''), ''),
                   COALESCE(NULLIF(trim(m.Title), ''), ''),
                   COALESCE((SELECT pf.FileName FROM MediaFiles pf WHERE pf.MovieId=m.Id AND pf.MediaType='Video' ORDER BY pf.IsPrimary DESC, pf.Id LIMIT 1), '')
              FROM Movies m
             WHERE NOT EXISTS(SELECT 1 FROM MediaFiles pf WHERE pf.MovieId=m.Id AND pf.IsPrimary=1 AND pf.MediaType='Video' AND COALESCE(pf.ExistsState,'')<>'Missing')
            """;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) {
            long id = reader.GetInt64(0);
            string code = reader.GetString(1);
            string title = reader.GetString(2);
            string fileName = reader.GetString(3);
            string label = code.Length > 0 && title.Length > 0 && !string.Equals(code, title, StringComparison.OrdinalIgnoreCase)
                ? $"{code} · {title}"
                : code.Length > 0 ? code
                : title.Length > 0 ? title
                : fileName.Length > 0 ? fileName
                : $"影片 #{id}";
            Add(groups, movieIndex, new("missing-media", "error", "媒体文件不存在",
                $"{label} — 数据库中已无磁盘现存的主视频文件（已删除、移动或标记为 Missing）。", id, null));
        }
    }

    public static async Task<long[]> ReadImageIssueIdsAsync(string path, CancellationToken token = default)
    {
        var activeIds = new List<long>();
        List<(long MovieId, string ImageType, string FilePath)> imageRows;
        await using (var db = await OpenAsync(path)) {
            bool hasFolderColumn = await ColumnExistsAsync(db, "Libraries", "IsFolder");
            string localOrFolder = MetadataHealthDefinition.LocalOrFolderOnlyMovie("m", hasFolderColumn);
            await using (var read = db.CreateCommand()) {
                // Only Standard (and unassigned legacy) movies participate in Poster/Fanart scraping repair.
                read.CommandText = $"SELECT m.Id FROM Movies m WHERE {MetadataHealthDefinition.ActiveMovie("m")} AND NOT ({localOrFolder})";
                await using var rows = await read.ExecuteReaderAsync(token);
                while (await rows.ReadAsync(token)) activeIds.Add(rows.GetInt64(0));
            }
            imageRows = await ReadActiveMovieImagesAsync(db);
        }
        var uniquePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach ((_, _, string filePath) in imageRows) if (!string.IsNullOrWhiteSpace(filePath)) uniquePaths.Add(filePath);
        Dictionary<string, bool> existsMap = MaintenanceReader.CheckPathsBatch(uniquePaths, null, token);
        var hasPoster = new HashSet<long>();
        var hasFanart = new HashSet<long>();
        foreach ((long movieId, string imageType, string filePath) in imageRows) {
            if (!existsMap.GetValueOrDefault(filePath)) continue;
            if (imageType.Equals("Poster", StringComparison.OrdinalIgnoreCase)) hasPoster.Add(movieId);
            else if (imageType.Equals("Fanart", StringComparison.OrdinalIgnoreCase)
                || imageType.Equals("BigPic", StringComparison.OrdinalIgnoreCase)
                || imageType.Equals("Thumbnail", StringComparison.OrdinalIgnoreCase)) hasFanart.Add(movieId);
        }
        return activeIds.Where(id => !hasPoster.Contains(id) || !hasFanart.Contains(id)).ToArray();
    }

    private static Task AddTasksAsync(SqliteConnection connection, IDictionary<string, List<SmartOrganizationIssueDto>> groups, Dictionary<(string Category, long MovieId), int> movieIndex) =>
        AddTasksAsync(connection, groups, movieIndex, "tasks", "需处理的任务", "任务处于 Failed、Blocked 或 NoResult 状态，符合现有重试条件。", "Status IN ('Failed','Blocked','NoResult')");

    private static async Task AddMoviesAsync(SqliteConnection connection, IDictionary<string, List<SmartOrganizationIssueDto>> groups, Dictionary<(string Category, long MovieId), int> movieIndex, string category, string severity, string title, string detail, string sql)
    {
        await using var command = connection.CreateCommand(); command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) Add(groups, movieIndex, new(category, severity, title, detail, reader.GetInt64(0), null));
    }

    private static async Task AddTasksAsync(SqliteConnection connection, IDictionary<string, List<SmartOrganizationIssueDto>> groups, Dictionary<(string Category, long MovieId), int> movieIndex, string category, string title, string detail, string predicate)
    {
        bool hasDismissals = await TableExistsAsync(connection, "TaskHistoryDismissals");
        string visible = hasDismissals ? " AND NOT EXISTS (SELECT 1 FROM TaskHistoryDismissals h WHERE h.TaskId=Tasks.Id)" : "";
        await using var command = connection.CreateCommand(); command.CommandText = $"SELECT Id,Status,CurrentMovieId FROM Tasks WHERE {predicate}{visible} ORDER BY Id DESC LIMIT 500";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) {
            string status = reader.GetString(1);
            Add(groups, movieIndex, new(category, status == "Failed" ? "error" : "warning", title, $"{detail} 当前状态：{status}。", reader.IsDBNull(2) ? null : reader.GetInt64(2), reader.GetInt64(0)));
        }
    }

    private static void Add(IDictionary<string, List<SmartOrganizationIssueDto>> groups, Dictionary<(string Category, long MovieId), int> movieIndex, SmartOrganizationIssueDto issue)
    {
        if (!groups.TryGetValue(issue.Category, out var items)) groups[issue.Category] = items = [];
        if (issue.MovieId.HasValue && issue.TaskId is null) {
            var key = (issue.Category, issue.MovieId.Value);
            if (movieIndex.TryGetValue(key, out int existing)) {
                items[existing] = items[existing] with { Detail = $"{items[existing].Detail}；{issue.Title}：{issue.Detail}" };
                return;
            }
            movieIndex[key] = items.Count;
        }
        items.Add(issue);
    }

    private static string NormalizeCategory(string? category) => category?.Trim().ToLowerInvariant() switch { "duplicates" or "missing-media" or "metadata" or "images" or "tasks" => category.Trim().ToLowerInvariant(), _ => "all" };
    private static Task<bool> TableExistsAsync(SqliteConnection connection, string table) =>
        SqlitePriority.TableExistsAsync(connection, table);
    private static Task<bool> ColumnExistsAsync(SqliteConnection connection, string table, string column) =>
        SqlitePriority.ColumnExistsAsync(connection, table, column);
    private static long DatabaseMainStamp(string path)
    {
        try { return File.GetLastWriteTimeUtc(path).Ticks; }
        catch { return 0; }
    }
    private static long DatabaseStamp(string path) => SqlitePriority.ComputeDatabaseTicksStamp(path);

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
