using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record SmartOrganizationCategoryDto(string Key, string Label, long Count);
public sealed record SmartOrganizationIssueDto(string Category, string Severity, string Title, string Detail, long? MovieId, long? TaskId,
    string? MovieCode = null, string? MovieTitle = null, IReadOnlyList<string>? MissingFields = null, bool? HasSource = null,
    string? WebEnrichStatus = null, string? WebEnrichAttemptedAt = null);
public sealed record SmartImageRepairBreakdownDto(long MissingPoster, long MissingFanart, long NoNumber, long WithNumber, long MissingLocalCover = 0, long MissingPreview = 0, long MissingScreenshot = 0);
public sealed record SmartDuplicateBreakdownDto(long RuleGroups, long MultiFileGroups, long VisualGroups = 0);
public sealed record SmartOrganizationReportDto(IReadOnlyList<SmartOrganizationCategoryDto> Categories, IReadOnlyList<SmartOrganizationIssueDto> Issues,
    SmartImageRepairBreakdownDto? ImageRepairBreakdown = null,
    IReadOnlyList<SmartOrganizationIssueDto>? IgnoredMetadataIssues = null,
    SmartDuplicateBreakdownDto? DuplicateBreakdown = null,
    IReadOnlyList<SmartOrganizationIssueDto>? IgnoredImageIssues = null);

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
        var ignoredMetadataIssues = new List<SmartOrganizationIssueDto>();
        var ignoredImageIssues = new List<SmartOrganizationIssueDto>();
        var movieIndex = new Dictionary<(string Category, long MovieId), int>();
        List<(long Id, string Code, string Title, bool HasSource, Dictionary<string, bool> DbFlags, bool IsStandard, bool IsLocalOrFolder)> movieRows;
        List<(long MovieId, string ImageType, string FilePath, string SourceProvider)> imageRows;
        List<(long MovieId, string NfoPath)> nfoRows;
        IReadOnlyList<string> enabledFields;
        HashSet<long> ignoredMovieIds;
        Dictionary<long, (string Status, string? AttemptedAt)> webEnrichAttempts;
        bool hasNfo;
        bool hasDirectors;
        bool hasFolderColumn;

        await using (var connection = await OpenAsync(databasePath)) {
            await AddMissingMediaAsync(connection, groups, movieIndex);
            hasNfo = await TableExistsAsync(connection, "NfoDocuments");
            hasDirectors = await TableExistsAsync(connection, "Directors") && await TableExistsAsync(connection, "MovieDirectors");
            hasFolderColumn = await ColumnExistsAsync(connection, "Libraries", "IsFolder");
            enabledFields = await MetadataHealthRules.ReadEnabledFieldsAsync(connection);
            ignoredMovieIds = await MetadataHealthRules.ReadIgnoredMovieIdsAsync(connection);
            webEnrichAttempts = await ReadLatestWebEnrichAttemptsAsync(connection);
            movieRows = await ReadMoviesForAnalysisAsync(connection, hasNfo, hasDirectors, hasFolderColumn);
            imageRows = await ReadActiveMovieImagesAsync(connection);
            nfoRows = await ReadStandardMovieNfosAsync(connection, hasNfo, hasFolderColumn);
            await AddTasksAsync(connection, groups, movieIndex);
        }

        // Duplicate analysis opens its own short-lived read connection and performs
        // batch filesystem probes; run it after closing the outer SQLite snapshot.
        SmartDuplicateBreakdownDto duplicateBreakdown = await AddDuplicatesAsync(databasePath, groups, movieIndex);

        // Batch-check all unique image and NFO paths outside SQLite (one readdir per unique directory).
        var uniquePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach ((_, _, string path, _) in imageRows) if (!string.IsNullOrWhiteSpace(path)) uniquePaths.Add(path);
        foreach ((_, string path) in nfoRows) if (MetadataHealthDefinition.ValidNfoPath(path)) uniquePaths.Add(path);
        Dictionary<string, bool> existsMap = MaintenanceReader.CheckPathsBatch(uniquePaths, null, CancellationToken.None);

        var hasPoster = new HashSet<long>();
        var hasFanart = new HashSet<long>();
        var hasPreview = new HashSet<long>();
        var hasScreenshot = new HashSet<long>();
        var hasAnyLocalVisual = new HashSet<long>();
        var hasExactPoster = new HashSet<long>();
        var hasExactFanart = new HashSet<long>();
        var brokenExactImageMovies = new HashSet<(long MovieId, string ExactType)>();
        foreach ((long movieId, string imageType, string path, string sourceProvider) in imageRows) {
            bool exists = !string.IsNullOrWhiteSpace(path) && existsMap.GetValueOrDefault(path);
            if (imageType.Equals("GeneratedCard", StringComparison.OrdinalIgnoreCase)) {
                if (exists && IsManualGeneratedCardProvider(sourceProvider)) {
                    hasPoster.Add(movieId);
                    hasExactPoster.Add(movieId);
                    hasAnyLocalVisual.Add(movieId);
                }
                continue;
            }
            if (exists) {
                hasAnyLocalVisual.Add(movieId);
                if (imageType.Equals("Poster", StringComparison.OrdinalIgnoreCase)) { hasPoster.Add(movieId); hasExactPoster.Add(movieId); }
                else if (imageType.Equals("Fanart", StringComparison.OrdinalIgnoreCase)) { hasFanart.Add(movieId); hasExactFanart.Add(movieId); }
                else if (imageType.Equals("BigPic", StringComparison.OrdinalIgnoreCase)
                    || imageType.Equals("Thumbnail", StringComparison.OrdinalIgnoreCase)) hasFanart.Add(movieId);
                else if (imageType.Equals("Preview", StringComparison.OrdinalIgnoreCase)
                    || imageType.Equals("ExtraPic", StringComparison.OrdinalIgnoreCase)) hasPreview.Add(movieId);
                else if (imageType.Equals("Screenshot", StringComparison.OrdinalIgnoreCase)) hasScreenshot.Add(movieId);
            } else if (imageType.Equals("Poster", StringComparison.OrdinalIgnoreCase)
                || imageType.Equals("Fanart", StringComparison.OrdinalIgnoreCase)) {
                brokenExactImageMovies.Add((movieId, imageType.Equals("Poster", StringComparison.OrdinalIgnoreCase) ? "封面" : "背景图"));
            }
        }
        var hasNfoPhysical = new HashSet<long>();
        foreach ((long movieId, string path) in nfoRows)
            if (MetadataHealthDefinition.ValidNfoPath(path) && existsMap.GetValueOrDefault(path))
                hasNfoPhysical.Add(movieId);

        var enabledSet = new HashSet<string>(enabledFields, StringComparer.OrdinalIgnoreCase);
        long missingPoster = 0, missingFanart = 0, noNumber = 0, withNumber = 0, missingLocalCover = 0, missingPreview = 0, missingScreenshot = 0;
        var standardActiveIds = new HashSet<long>(movieRows.Count);
        var movieInfoById = new Dictionary<long, (string Code, string Title)>(movieRows.Count);
        foreach ((long id, string code, string title, bool hasSource, Dictionary<string, bool> dbFlags, bool isStandard, bool isLocalOrFolder) in movieRows) {
            movieInfoById[id] = (code, title);
            bool posterOk = hasPoster.Contains(id);
            bool fanartOk = hasFanart.Contains(id);
            bool previewOk = hasPreview.Contains(id);
            bool screenshotOk = hasScreenshot.Contains(id);
            bool ignored = ignoredMovieIds.Contains(id);
            string displayCode = string.IsNullOrWhiteSpace(code) ? "未识别番号" : code;
            string? movieCodeValue = string.IsNullOrWhiteSpace(code) ? null : code;
            string? movieTitleValue = string.IsNullOrWhiteSpace(title) ? null : title;
            webEnrichAttempts.TryGetValue(id, out var webEnrichAttempt);
            if (isStandard) {
                bool nfoOk = hasNfoPhysical.Contains(id);
                var missing = new List<string>(enabledFields.Count);
                foreach (string key in enabledFields) {
                    // Metadata issues strictly cover non-image metadata; image deficits live in the "images" category.
                    if (MetadataHealthRules.IsImageField(key)) continue;
                    bool ok = key switch {
                        "nfo" => nfoOk,
                        _ => dbFlags.GetValueOrDefault(key, true),
                    };
                    if (!ok) missing.Add(MetadataHealthRules.LabelFor(key));
                }
                if (ignored) {
                    string missingDesc = missing.Count > 0 ? $"当前缺项：{string.Join("、", missing)}。" : "当前启用规则已完整。";
                    ignoredMetadataIssues.Add(new("metadata", "warning", "已忽略",
                        $"番号：{displayCode}；{missingDesc}已手动忽略，不计入首页缺少信息。", id, null,
                        movieCodeValue, movieTitleValue, missing.ToArray(), hasSource,
                        webEnrichAttempt.Status, webEnrichAttempt.AttemptedAt));
                } else if (missing.Count > 0) {
                    string detail = $"番号：{displayCode}；缺少：{string.Join("、", missing)}。"
                        + (hasSource ? "已有同步或 NFO 记录。" : "尚无成功的同步或 NFO 导入记录。");
                    Add(groups, movieIndex, new("metadata", "warning", hasSource ? "缺少核心资料" : "未同步", detail, id, null,
                        movieCodeValue, movieTitleValue, missing.ToArray(), hasSource,
                        webEnrichAttempt.Status, webEnrichAttempt.AttemptedAt));
                }
            }
            if (isLocalOrFolder) {
                // 普通媒体库 / 文件夹媒体库没有番号和海报体系：只要有有效截图或封面图即视为正常。
                if (!hasAnyLocalVisual.Contains(id)) {
                    string localPrefix = movieCodeValue is not null
                        ? $"番号：{movieCodeValue}；"
                        : movieTitleValue is not null
                            ? $"影片：{movieTitleValue}；"
                            : string.Empty;
                    if (ignored) {
                        ignoredImageIssues.Add(new("images", "warning", "已忽略",
                            $"{localPrefix}当前缺项：截图/封面。已手动忽略。", id, null,
                            movieCodeValue, movieTitleValue, ["截图/封面"], hasSource,
                            webEnrichAttempt.Status, webEnrichAttempt.AttemptedAt));
                    } else {
                        missingLocalCover++;
                        Add(groups, movieIndex, new("images", "warning", "缺少截图或封面",
                            $"{localPrefix}普通/文件夹媒体库影片尚未生成截图或封面，可在影片详情生成截图或挑选封面。", id, null,
                            movieCodeValue, movieTitleValue, ["截图/封面"], hasSource,
                            webEnrichAttempt.Status, webEnrichAttempt.AttemptedAt));
                    }
                }
                continue;
            }
            standardActiveIds.Add(id);
            bool checkPoster = enabledSet.Contains("poster");
            bool checkFanart = enabledSet.Contains("fanart");
            bool checkPreview = enabledSet.Contains("preview");
            bool checkScreenshot = enabledSet.Contains("screenshot");
            bool missPoster = checkPoster && !posterOk;
            bool missFanart = checkFanart && !fanartOk;
            bool missPreview = checkPreview && !previewOk;
            bool missScreenshot = checkScreenshot && !screenshotOk;
            if (missPoster || missFanart || missPreview || missScreenshot) {
                var missingImgFields = new List<string>(4);
                if (missPoster) missingImgFields.Add("封面");
                if (missFanart) missingImgFields.Add("背景图");
                if (missPreview) missingImgFields.Add(MetadataHealthRules.LabelFor("preview"));
                if (missScreenshot) missingImgFields.Add(MetadataHealthRules.LabelFor("screenshot"));
                if (ignored) {
                    string codePrefix = movieCodeValue is not null ? $"番号：{movieCodeValue}；" : string.Empty;
                    ignoredImageIssues.Add(new("images", "warning", "已忽略",
                        $"{codePrefix}当前缺项：{string.Join("、", missingImgFields)}。已手动忽略。", id, null,
                        movieCodeValue, movieTitleValue, missingImgFields.ToArray(), hasSource,
                        webEnrichAttempt.Status, webEnrichAttempt.AttemptedAt));
                } else {
                    if (missPoster) missingPoster++;
                    if (missFanart) missingFanart++;
                    if (missPreview) missingPreview++;
                    if (missScreenshot) missingScreenshot++;
                    bool needsScrape = missPoster || missFanart || missPreview;
                    bool hasNumber = !string.IsNullOrWhiteSpace(code);
                    if (needsScrape) {
                        if (hasNumber) withNumber++; else noNumber++;
                    }
                    string missing = string.Join("、", missingImgFields);
                    string imgTitle = missingImgFields.Count switch {
                        1 => $"缺少{missingImgFields[0]}",
                        2 => $"缺少{missingImgFields[0]}和{missingImgFields[1]}",
                        _ => $"缺少 {missingImgFields.Count} 项图片",
                    };
                    string codePrefix = hasNumber ? $"番号：{code}；" : string.Empty;
                    string detail = !needsScrape
                        ? $"{codePrefix}尚未生成视频截图，点击深度补全将自动发起本地 FFmpeg 截图任务。"
                        : $"{codePrefix}没有可访问的 {missing} 文件。" + (!hasNumber
                            ? " 未保存番号，此图片修复入口会跳过；请先在影片详情核对番号，或上传图片。"
                            : string.Empty);
                    Add(groups, movieIndex, new("images", "warning", imgTitle, detail, id, null,
                        movieCodeValue, movieTitleValue, missingImgFields.ToArray(), hasSource,
                        webEnrichAttempt.Status, webEnrichAttempt.AttemptedAt));
                }
            }
        }
        var reportedBrokenMovies = new HashSet<long>();
        foreach ((long movieId, string exactType) in brokenExactImageMovies) {
            if (!standardActiveIds.Contains(movieId) || reportedBrokenMovies.Contains(movieId)) continue;
            bool hasUsable = exactType == "封面" ? hasPoster.Contains(movieId) : hasFanart.Contains(movieId);
            if (!hasUsable) {
                reportedBrokenMovies.Add(movieId);
                movieInfoById.TryGetValue(movieId, out var info);
                string? codeVal = string.IsNullOrWhiteSpace(info.Code) ? null : info.Code;
                string? titleVal = string.IsNullOrWhiteSpace(info.Title) ? null : info.Title;
                string prefix = codeVal is not null ? $"番号：{codeVal}；" : string.Empty;
                if (ignoredMovieIds.Contains(movieId)) {
                    if (ignoredImageIssues.All(x => x.MovieId != movieId)) {
                        webEnrichAttempts.TryGetValue(movieId, out var brokenAttempt);
                        ignoredImageIssues.Add(new("images", "warning", "已忽略",
                            $"{prefix}当前缺项：图片文件丢失。已手动忽略。", movieId, null,
                            codeVal, titleVal, ["图片文件丢失"], null,
                            brokenAttempt.Status, brokenAttempt.AttemptedAt));
                    }
                    continue;
                }
                Add(groups, movieIndex, new("images", "warning", "图片文件丢失",
                    $"{prefix}数据库已有封面或背景图记录，但对应图片文件不存在。", movieId, null,
                    codeVal, titleVal, ["图片文件丢失"], null));
            }
        }

        SmartImageRepairBreakdownDto imageRepairBreakdown = new(missingPoster, missingFanart, noNumber, withNumber, missingLocalCover, missingPreview, missingScreenshot);
        long totalDuplicateGroups = duplicateBreakdown.RuleGroups + duplicateBreakdown.MultiFileGroups + duplicateBreakdown.VisualGroups;
        var categories = new[] {
            new SmartOrganizationCategoryDto("duplicates", "重复影片", totalDuplicateGroups),
            Category("missing-media", "缺失文件", groups),
            Category("metadata", "资料不完整", groups),
            Category("images", "图片异常", groups),
            Category("tasks", "失败任务", groups),
        };
        return new(categories, groups.Values.SelectMany(value => value).ToList(), imageRepairBreakdown, ignoredMetadataIssues, duplicateBreakdown, ignoredImageIssues);
    }

    public static SmartOrganizationReportDto WithVisualDuplicates(SmartOrganizationReportDto report, int visualGroupCount)
    {
        long visual = Math.Max(0, visualGroupCount);
        SmartDuplicateBreakdownDto breakdown = (report.DuplicateBreakdown ?? new(0, 0, 0)) with { VisualGroups = visual };
        long total = breakdown.RuleGroups + breakdown.MultiFileGroups + breakdown.VisualGroups;
        SmartOrganizationCategoryDto[] updatedCategories = report.Categories
            .Select(c => c.Key == "duplicates" ? c with { Count = total } : c)
            .ToArray();
        return report with { Categories = updatedCategories, DuplicateBreakdown = breakdown };
    }

    private static async Task<List<(long Id, string Code, string Title, bool HasSource, Dictionary<string, bool> DbFlags, bool IsStandard, bool IsLocalOrFolder)>> ReadMoviesForAnalysisAsync(
        SqliteConnection connection, bool hasNfo, bool hasDirectors, bool hasFolderColumn)
    {
        string active = MetadataHealthDefinition.ActiveMovie("m");
        string standard = MetadataHealthDefinition.StandardMovie("m", hasFolderColumn);
        string localOrFolder = MetadataHealthDefinition.LocalOrFolderOnlyMovie("m", hasFolderColumn);
        string source = hasNfo ? "(COALESCE(m.IsScraped,0)=1 OR EXISTS(SELECT 1 FROM NfoDocuments n WHERE n.MovieId=m.Id))" : "COALESCE(m.IsScraped,0)=1";
        (string Key, string Sql)[] predicates = [
            ("code", MetadataHealthDefinition.Number("m")),
            ("title", MetadataHealthDefinition.Title("m")),
            ("releaseDate", MetadataHealthDefinition.ReleaseDate("m")),
            ("studio", MetadataHealthDefinition.Studios("m")),
            ("actors", MetadataHealthDefinition.Actors("m")),
            ("officialTags", MetadataHealthDefinition.ProviderTags("m")),
            ("director", MetadataHealthDefinition.Directors("m", hasDirectors)),
            ("series", MetadataHealthDefinition.Series("m")),
            ("description", MetadataHealthDefinition.Description("m")),
            ("duration", MetadataHealthDefinition.Duration("m")),
            ("userTags", MetadataHealthDefinition.UserTags("m")),
        ];
        var rows = new List<(long, string, string, bool, Dictionary<string, bool>, bool, bool)>();
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT m.Id, COALESCE(TRIM(m.Code),''), COALESCE(NULLIF(TRIM(m.Title),''),''),
                   CASE WHEN {source} THEN 1 ELSE 0 END,
                   CASE WHEN {standard} THEN 1 ELSE 0 END,
                   CASE WHEN {localOrFolder} THEN 1 ELSE 0 END,
                   {string.Join(",", predicates.Select(p => $"CASE WHEN {p.Sql} THEN 1 ELSE 0 END"))}
              FROM Movies m
             WHERE {active}
             ORDER BY m.Id
            """;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) {
            var dbFlags = new Dictionary<string, bool>(predicates.Length, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < predicates.Length; i++) dbFlags[predicates[i].Key] = reader.GetInt64(i + 6) == 1;
            rows.Add((reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3) == 1, dbFlags, reader.GetInt64(4) == 1, reader.GetInt64(5) == 1));
        }
        return rows;
    }

    private static async Task<List<(long MovieId, string ImageType, string FilePath, string SourceProvider)>> ReadActiveMovieImagesAsync(SqliteConnection connection)
    {
        var rows = new List<(long, string, string, string)>();
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT i.MovieId, i.ImageType, i.FilePath, COALESCE(i.SourceProvider,'')
              FROM Images i JOIN Movies m ON m.Id=i.MovieId
             WHERE {MetadataHealthDefinition.ActiveMovie("m")}
               AND trim(COALESCE(i.FilePath,''))<>''
               AND i.ImageType IN ('Poster','Fanart','BigPic','Thumbnail','Preview','ExtraPic','Screenshot','GeneratedCard')
            """;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) rows.Add((reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)));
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
        int safeLimit = limit <= 0 ? int.MaxValue : Math.Clamp(limit, 1, 100_000);
        IEnumerable<SmartOrganizationIssueDto> issues = selected == "all"
            ? report.Issues
            : report.Issues.Where(item => item.Category.Equals(selected, StringComparison.Ordinal));
        IReadOnlyList<SmartOrganizationIssueDto>? ignored = (selected is "all" or "metadata")
            ? (report.IgnoredMetadataIssues ?? []).Take(safeLimit).ToList()
            : [];
        IReadOnlyList<SmartOrganizationIssueDto>? ignoredImages = (selected is "all" or "images")
            ? (report.IgnoredImageIssues ?? []).Take(safeLimit).ToList()
            : [];
        return report with {
            Issues = issues.Take(safeLimit).ToList(),
            IgnoredMetadataIssues = ignored,
            IgnoredImageIssues = ignoredImages,
        };
    }

    private static SmartOrganizationCategoryDto Category(string key, string label, IReadOnlyDictionary<string, List<SmartOrganizationIssueDto>> groups) =>
        new(key, label, groups.TryGetValue(key, out var items) ? items.Count : 0);

    private static async Task<SmartDuplicateBreakdownDto> AddDuplicatesAsync(string databasePath, IDictionary<string, List<SmartOrganizationIssueDto>> groups, Dictionary<(string Category, long MovieId), int> movieIndex)
    {
        // Use the same eligibility and grouping rules as the duplicate handling page.
        DuplicateResultsDto report = await ProductReader.ReadDuplicateResultsAsync(databasePath, "all", 5000);
        foreach (var movie in report.Groups.SelectMany(group => group.Items).GroupBy(item => item.MovieId))
            Add(groups, movieIndex, new("duplicates", "warning", "发现重复影片", "符合重复影片处理页的番号、路径或 hash 规则。", movie.Key, null));
        long multiFileGroups = 0;
        try {
            MultiFileDuplicateResultsDto multi = await ProductReader.ReadMultiFileDuplicatesAsync(databasePath, "all", "quality", 5000);
            multiFileGroups = multi.ActionableGroups;
        } catch {
            // Pre-migration or lightweight schema without multi-file columns.
        }
        return new(report.Groups.Count, multiFileGroups, 0);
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
                $"{label} — 数据库中已无磁盘现存的主视频文件（已删除、移动或标记为 Missing）。", id, null,
                code.Length > 0 ? code : null,
                title.Length > 0 ? title : (fileName.Length > 0 ? fileName : null),
                ["主视频缺失"], null));
        }
    }

    public static async Task<long[]> ReadImageIssueIdsAsync(string path, CancellationToken token = default, bool includeLocalMissingVisual = false)
    {
        var standardIds = new List<long>();
        var localIds = new List<long>();
        List<(long MovieId, string ImageType, string FilePath, string SourceProvider)> imageRows;
        IReadOnlyList<string> enabledFields;
        HashSet<long> ignoredMovieIds;
        await using (var db = await OpenAsync(path)) {
            bool hasFolderColumn = await ColumnExistsAsync(db, "Libraries", "IsFolder");
            string localOrFolder = MetadataHealthDefinition.LocalOrFolderOnlyMovie("m", hasFolderColumn);
            enabledFields = await MetadataHealthRules.ReadEnabledFieldsAsync(db);
            ignoredMovieIds = await MetadataHealthRules.ReadIgnoredMovieIdsAsync(db);
            await using (var read = db.CreateCommand()) {
                read.CommandText = $"SELECT m.Id, CASE WHEN {localOrFolder} THEN 1 ELSE 0 END FROM Movies m WHERE {MetadataHealthDefinition.ActiveMovie("m")} ORDER BY m.Id";
                await using var rows = await read.ExecuteReaderAsync(token);
                while (await rows.ReadAsync(token)) {
                    long id = rows.GetInt64(0);
                    if (ignoredMovieIds.Contains(id)) continue;
                    if (rows.GetInt64(1) == 1) localIds.Add(id);
                    else standardIds.Add(id);
                }
            }
            imageRows = await ReadActiveMovieImagesAsync(db);
        }
        var uniquePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach ((_, _, string filePath, _) in imageRows) if (!string.IsNullOrWhiteSpace(filePath)) uniquePaths.Add(filePath);
        Dictionary<string, bool> existsMap = MaintenanceReader.CheckPathsBatch(uniquePaths, null, token);
        var hasPoster = new HashSet<long>();
        var hasFanart = new HashSet<long>();
        var hasPreview = new HashSet<long>();
        var hasScreenshot = new HashSet<long>();
        var hasAnyLocalVisual = new HashSet<long>();
        foreach ((long movieId, string imageType, string filePath, string sourceProvider) in imageRows) {
            if (!existsMap.GetValueOrDefault(filePath)) continue;
            if (imageType.Equals("GeneratedCard", StringComparison.OrdinalIgnoreCase)) {
                if (IsManualGeneratedCardProvider(sourceProvider)) {
                    hasPoster.Add(movieId);
                    hasAnyLocalVisual.Add(movieId);
                }
                continue;
            }
            hasAnyLocalVisual.Add(movieId);
            if (imageType.Equals("Poster", StringComparison.OrdinalIgnoreCase))
                hasPoster.Add(movieId);
            else if (imageType.Equals("Fanart", StringComparison.OrdinalIgnoreCase)
                || imageType.Equals("BigPic", StringComparison.OrdinalIgnoreCase)
                || imageType.Equals("Thumbnail", StringComparison.OrdinalIgnoreCase))
                hasFanart.Add(movieId);
            else if (imageType.Equals("Preview", StringComparison.OrdinalIgnoreCase)
                || imageType.Equals("ExtraPic", StringComparison.OrdinalIgnoreCase))
                hasPreview.Add(movieId);
            else if (imageType.Equals("Screenshot", StringComparison.OrdinalIgnoreCase))
                hasScreenshot.Add(movieId);
        }
        var enabledSet = new HashSet<string>(enabledFields, StringComparer.OrdinalIgnoreCase);
        bool checkPoster = enabledSet.Contains("poster");
        bool checkFanart = enabledSet.Contains("fanart");
        bool checkPreview = enabledSet.Contains("preview");
        bool checkScreenshot = enabledSet.Contains("screenshot");

        var result = new List<long>();
        foreach (long id in standardIds) {
            if ((checkPoster && !hasPoster.Contains(id))
                || (checkFanart && !hasFanart.Contains(id))
                || (checkPreview && !hasPreview.Contains(id))
                || (checkScreenshot && !hasScreenshot.Contains(id)))
                result.Add(id);
        }
        if (includeLocalMissingVisual) {
            foreach (long id in localIds) {
                if (!hasAnyLocalVisual.Contains(id)) result.Add(id);
            }
        }
        return [.. result];
    }

    private static bool IsManualGeneratedCardProvider(string sourceProvider) =>
        sourceProvider.Equals("ManualDisplay", StringComparison.OrdinalIgnoreCase)
        || sourceProvider.Equals("ManualCrop", StringComparison.OrdinalIgnoreCase)
        || sourceProvider.Equals("LocalReplace", StringComparison.OrdinalIgnoreCase);

    private static async Task<Dictionary<long, (string Status, string? AttemptedAt)>> ReadLatestWebEnrichAttemptsAsync(SqliteConnection connection)
    {
        var result = new Dictionary<long, (string Status, string? AttemptedAt)>();
        if (!await TableExistsAsync(connection, "Tasks"))
            return result;

        var seenLatest = new HashSet<long>();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT CurrentMovieId, Status, COALESCE(CompletedAt, UpdatedAt)
            FROM Tasks
            WHERE TaskType='WebEnrich' AND CurrentMovieId IS NOT NULL
              AND Status IN ('NoResult','Completed','Failed')
            ORDER BY Id DESC
            """;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) {
            long movieId = reader.GetInt64(0);
            if (!seenLatest.Add(movieId))
                continue;
            string status = reader.IsDBNull(1) ? "" : reader.GetString(1);
            if (status is not ("NoResult" or "Completed"))
                continue;
            string? attemptedAt = reader.IsDBNull(2) ? null : reader.GetString(2);
            result[movieId] = (status, string.IsNullOrWhiteSpace(attemptedAt) ? null : attemptedAt);
        }
        return result;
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
        await using var command = connection.CreateCommand(); command.CommandText = $"SELECT Id,Status,CurrentMovieId FROM Tasks WHERE {predicate}{visible} ORDER BY Id DESC LIMIT 5000";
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
