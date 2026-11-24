using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record MetadataManualImportCommand(string Csv, string? ConfirmationToken = null);
public sealed record MetadataManualImportItem(long MovieId, string Number, string Status,
    IReadOnlyList<string> Fields, string Reason, long? TaskId = null,
    IReadOnlyDictionary<string, string>? Values = null, string? MatchedTitle = null, string? Risk = null);
public sealed record MetadataManualImportPreview(string ConfirmationToken, int Ready,
    int Skipped, int Conflict, IReadOnlyList<MetadataManualImportItem> Items)
{
    public int Failed { get; init; }
    public int Partial { get; init; }
}

public sealed partial class MetadataCompletionWorkflow
{
    private const int MaximumManualWrites = 100;
    private const int MaximumManualCsvBytes = 16_000_000;
    private const string ManualNumberVerified = "番号已人工核对";
    private static readonly byte[] ManualImportKey = RandomNumberGenerator.GetBytes(32);
    private static readonly string[] LegacyManualColumns = [
        "MovieId", "Number", "Result", "StillMissing", "Title", "ReleaseDate", "Studio",
        "Actors", "Genres", "Director", "Series", "Description", "PosterUrl", "FanartUrl", "Notes"
    ];
    private static readonly string[] ManualColumnsV2 = [
        "MovieId", "Number", "Result", "StillMissing", "ExistingFields", "Title", "ReleaseDate", "Studio",
        "Actors", "Genres", "Director", "Series", "Description", "PosterUrl", "FanartUrl", "Notes"
    ];
    private static readonly string[] ManualColumns = [.. ManualColumnsV2[..^1], "NfoAction", "Notes"];
    private static string ExistingManualFields(CompletionMovieState? movie) => movie is null ? string.Empty
        : string.Join('|', new[] {
            movie.HasNumber ? "Number" : null, ManualKnownTitle(movie) is not null ? "Title" : null,
            movie.HasReleaseDate ? "ReleaseDate" : null, movie.Studio ? "Studio" : null,
            movie.Actors ? "Actors" : null, movie.Genres ? "Genres" : null,
            movie.Director ? "Director" : null, movie.Series ? "Series" : null,
            movie.HasDescription ? "Description" : null, movie.Poster ? "Poster" : null,
            movie.Fanart ? "Fanart" : null, !movie.NfoMissing ? "NFO" : null,
        }.Where(value => value is not null));

    private static string? ManualKnownTitle(CompletionMovieState? movie) =>
        movie is { HasTitle: true } && !string.IsNullOrWhiteSpace(movie.Title)
        && !string.Equals(movie.Title.Trim(), movie.Code.Trim(), StringComparison.OrdinalIgnoreCase)
            ? movie.Title : null;

    public async Task<byte[]> ExportManualCatalogAsync(CancellationToken token = default)
    {
        await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadOnly, token, registerFileFunctions: true);
        bool hasDirectors = await TableExistsAsync(connection, "MovieDirectors", token)
            && await TableExistsAsync(connection, "Directors", token);
        List<CompletionMovieState> movies = await ReadMovieStatesAsync(connection, hasDirectors, token);
        Dictionary<long, string[]> knownRelations = await ReadManualCatalogRelationsAsync(connection, hasDirectors, token);
        var builder = new StringBuilder();
        builder.AppendLine(string.Join(',', ManualColumns));
        foreach (CompletionMovieState movie in movies.Where(value => !value.Complete)) {
            token.ThrowIfCancellationRequested();
            string[] missing = RequiredMissingFields(movie).Concat(MissingFields(movie, new()))
                .Concat(ManualKnownTitle(movie) is null ? ["Title"] : [])
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            string status = ManualCatalogStatus(movie);
            string note = status == "待来源补全"
                ? "未证明所有来源均无结果；可先使用定向补全。"
                : $"先在影片详情核对番号；确认正确后将本行 Result 改为「{ManualNumberVerified}」；文件名：{movie.FileName}";
            if (missing.Contains("NFO")) note += " NFO 请在影片详情预览后导出。";
            builder.AppendLine(string.Join(',', new[] {
                movie.MovieId.ToString(CultureInfo.InvariantCulture), Csv(movie.Code), Csv(status),
                Csv(string.Join('|', missing)), Csv(ExistingManualFields(movie)), Csv(ManualKnownTitle(movie)), Csv(movie.ReleaseDate),
                Csv(knownRelations.GetValueOrDefault(movie.MovieId)?[0]),
                Csv(knownRelations.GetValueOrDefault(movie.MovieId)?[1]),
                Csv(knownRelations.GetValueOrDefault(movie.MovieId)?[2]),
                Csv(knownRelations.GetValueOrDefault(movie.MovieId)?[3]),
                Csv(knownRelations.GetValueOrDefault(movie.MovieId)?[4]),
                Csv(movie.Description), Csv(null), Csv(null), Csv(null), Csv(note),
            }));
        }
        return new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(builder.ToString())).ToArray();
    }

    private static async Task<Dictionary<long, string[]>> ReadManualCatalogRelationsAsync(
        SqliteConnection connection, bool hasDirectors, CancellationToken token, long? movieId = null)
    {
        await using SqliteCommand command = connection.CreateCommand();
        string directors = hasDirectors
            ? "(SELECT group_concat(d.Name,'|') FROM MovieDirectors md JOIN Directors d ON d.Id=md.DirectorId WHERE md.MovieId=m.Id)"
            : "NULL";
        command.CommandText = $"""
            SELECT m.Id,
                   (SELECT group_concat(s.Name,'|') FROM MovieStudios ms JOIN Studios s ON s.Id=ms.StudioId WHERE ms.MovieId=m.Id),
                   (SELECT group_concat(a.Name,'|') FROM MovieActors ma JOIN Actors a ON a.Id=ma.ActorId WHERE ma.MovieId=m.Id),
                   (SELECT group_concat(g.Name,'|') FROM MovieGenres mg JOIN Genres g ON g.Id=mg.GenreId WHERE mg.MovieId=m.Id),
                   {directors},
                   (SELECT group_concat(s.Name,'|') FROM MovieSeries ms JOIN Series s ON s.Id=ms.SeriesId WHERE ms.MovieId=m.Id)
              FROM Movies m
             WHERE {MetadataHealthDefinition.StandardMovie("m")}
               AND ($movie IS NULL OR m.Id=$movie)
            """;
        command.Parameters.AddWithValue("$movie", (object?)movieId ?? DBNull.Value);
        var result = new Dictionary<long, string[]>();
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) {
            result[reader.GetInt64(0)] = Enumerable.Range(1, 5)
                .Select(index => reader.IsDBNull(index) ? string.Empty : reader.GetString(index)).ToArray();
        }
        return result;
    }

    private async Task<string[]?> ReadManualRelationsForMovieAsync(long movieId, CancellationToken token)
    {
        await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadOnly, token);
        bool hasDirectors = await TableExistsAsync(connection, "MovieDirectors", token)
            && await TableExistsAsync(connection, "Directors", token);
        return (await ReadManualCatalogRelationsAsync(connection, hasDirectors, token, movieId))
            .GetValueOrDefault(movieId);
    }

    public async Task<MetadataManualImportPreview> PreviewManualImportAsync(long taskId, MetadataManualImportCommand command,
        CancellationToken token = default)
    {
        IReadOnlyList<ManualRow> rows = ParseManualCsv(command.Csv);
        Dictionary<long, MetadataCompletionItem>? allowed = null;
        Dictionary<long, CompletionMovieState>? catalog = null;
        Dictionary<long, string[]>? knownRelations = null;
        if (taskId == 0) {
            await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadOnly, token, registerFileFunctions: true);
            bool hasDirectors = await TableExistsAsync(connection, "MovieDirectors", token)
                && await TableExistsAsync(connection, "Directors", token);
            catalog = (await ReadMovieStatesAsync(connection, hasDirectors, token))
                .ToDictionary(movie => movie.MovieId);
            knownRelations = await ReadManualCatalogRelationsAsync(connection, hasDirectors, token);
        } else {
            MetadataCompletionPreview session = await GetAsync(taskId, token);
            if (session.Status is not ("Completed" or "CompletedWithErrors"))
                throw new InvalidOperationException("定向补全任务尚未结束，不能导入人工资料。");
            allowed = session.Items.Where(item => item.Status is "NoResult" or "Partial")
                .ToDictionary(item => item.MovieId);
            await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadOnly, token);
            bool hasDirectors = await TableExistsAsync(connection, "MovieDirectors", token)
                && await TableExistsAsync(connection, "Directors", token);
            knownRelations = await ReadManualCatalogRelationsAsync(connection, hasDirectors, token);
        }
        HashSet<long> duplicateMovieIds = rows.Where(row => row.MovieId > 0)
            .GroupBy(row => row.MovieId).Where(group => group.Count() > 1)
            .Select(group => group.Key).ToHashSet();
        var results = new List<MetadataManualImportItem>();
        foreach (ManualRow row in rows) {
            token.ThrowIfCancellationRequested();
            if (row.ParseError is not null) {
                results.Add(new(row.MovieId, row.Number, "Conflict", [], row.ParseError));
                continue;
            }
            if (duplicateMovieIds.Contains(row.MovieId)) {
                results.Add(new(row.MovieId, row.Number, "Conflict", [], "文件中重复 MovieId；该影片的所有行均不写入。"));
                continue;
            }
            if (taskId != 0 && (allowed is null || !allowed.TryGetValue(row.MovieId, out MetadataCompletionItem? planned)
                || !string.Equals(planned.Number, row.Number, StringComparison.OrdinalIgnoreCase))) {
                results.Add(new(row.MovieId, row.Number, "Conflict", [], "MovieId 与本次补全记录的番号不匹配。"));
                continue;
            }
            if (taskId == 0 && (catalog is null || !catalog.TryGetValue(row.MovieId, out _))) {
                results.Add(new(row.MovieId, row.Number, "Conflict", [], "影片已退出当前 Standard 补全范围。"));
                continue;
            }
            if (string.IsNullOrWhiteSpace(row.Number)) {
                results.Add(new(row.MovieId, row.Number, "Skipped", [], "番号未填写；无法可靠匹配影片。"));
                continue;
            }
            if (!string.IsNullOrWhiteSpace(row.PosterUrl) || !string.IsNullOrWhiteSpace(row.FanartUrl)) {
                results.Add(new(row.MovieId, row.Number, "Conflict", [], "此 CSV 不回导图片链接；请清空 PosterUrl、FanartUrl。"));
                continue;
            }
            try {
                CompletionMovieState current = taskId == 0 ? catalog![row.MovieId]
                    : await ReadMovieStateAsync(row.MovieId, token);
                if (!string.IsNullOrWhiteSpace(current.Code)
                    && !string.Equals(current.Code, row.Number, StringComparison.OrdinalIgnoreCase)) {
                    results.Add(new(row.MovieId, row.Number, "Conflict", [], "影片番号在导出后发生变化。"));
                    continue;
                }
                if (taskId == 0 && current.Complete) {
                    results.Add(new(row.MovieId, row.Number, "Skipped", [], "影片已达到完整度规则。"));
                    continue;
                }
                if (taskId == 0 && ManualCatalogStatus(current) != "待来源补全"
                    && !string.Equals(row.Result, ManualNumberVerified, StringComparison.Ordinal)) {
                    results.Add(new(row.MovieId, row.Number, "Skipped", [],
                        $"番号仍需核对；确认正确后将 Result 改为「{ManualNumberVerified}」再预检。"));
                    continue;
                }
                if (!current.HasNumber) {
                    string? numberRisk = await ManualNumberRiskAsync(row, current, token);
                    if (numberRisk is not null) {
                        results.Add(new(row.MovieId, row.Number, "Conflict", [], numberRisk));
                        continue;
                    }
                }
                if (ManualKnownValueChanged(row, current, knownRelations?.GetValueOrDefault(row.MovieId))) {
                    results.Add(new(row.MovieId, row.Number, "Conflict", [], "CSV 中的已有资料与当前影片不同；请核对来源和影片匹配，已有资料不会覆盖。"));
                    continue;
                }
                string[] fields = ManualWritableFields(row, current);
                string risk = fields.Contains("Code", StringComparer.Ordinal)
                    ? "番号由用户确认；写入前再次检查格式和重复番号。"
                    : "导入资料来源需由用户确认；不会覆盖已有字段。";
                if (fields.Contains("NFO", StringComparer.Ordinal)) risk += " NFO 将写入应用资源目录。";
                results.Add(fields.Length == 0
                    ? new(row.MovieId, row.Number, "Skipped", [], "没有可填入的空字段；已有资料全部保留。", MatchedTitle: current.Title)
                    : new(row.MovieId, row.Number, "Ready", fields, $"MovieId 与番号匹配；只填入 {string.Join("、", fields)}；已有资料保留。",
                        Values: ManualValues(row, fields), MatchedTitle: current.Title, Risk: risk));
            } catch (InvalidDataException error) {
                results.Add(new(row.MovieId, row.Number, "Conflict", [], error.Message));
            } catch (Exception error) when (error is not OperationCanceledException) {
                results.Add(new(row.MovieId, row.Number, "Conflict", [], $"影片状态无法核对：{error.GetType().Name}。"));
            }
        }
        return new(ManualToken(taskId, command.Csv), results.Count(item => item.Status == "Ready"),
            results.Count(item => item.Status == "Skipped"), results.Count(item => item.Status == "Conflict"), results);
    }

    public async Task<MetadataManualImportPreview> ExecuteManualImportAsync(long taskId, MetadataManualImportCommand command,
        CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(command.Csv) || Encoding.UTF8.GetByteCount(command.Csv) > MaximumManualCsvBytes)
            throw new InvalidDataException("补录 CSV 为空或超过 16 MB。");
        if (command.ConfirmationToken is null || command.ConfirmationToken.Length != 64
            || !command.ConfirmationToken.All(Uri.IsHexDigit)
            || !CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(ManualToken(taskId, command.Csv)),
                Convert.FromHexString(command.ConfirmationToken)))
            throw new InvalidOperationException("补录文件或确认令牌已变化，请重新预检。");
        MetadataManualImportPreview preview = await PreviewManualImportAsync(taskId, command, token);
        if (preview.Ready == 0)
            throw new InvalidOperationException("补录计划没有可写字段，请先修正文件并重新预检。");
        if (preview.Ready > MaximumManualWrites)
            throw new InvalidOperationException($"单次最多补录 {MaximumManualWrites} 部，请分批填写和导入。");
        IReadOnlyList<ManualRow> rows = ParseManualCsv(command.Csv);
        var results = new List<MetadataManualImportItem>();
        for (int index = 0; index < rows.Count; index++) {
            ManualRow row = rows[index];
            if (preview.Items[index].Status != "Ready") {
                results.Add(preview.Items[index]);
                continue;
            }
            long? importTaskId = null;
            try {
                using var permit = await MediaMutationGuard.EnterAsync(databasePath, row.MovieId, [], token);
                CompletionMovieState current = await ReadMovieStateAsync(row.MovieId, token);
                if (taskId == 0 && current.Complete) {
                    results.Add(new(row.MovieId, row.Number, "Skipped", [], "完整度在预检后已变化，请重新导出并核对。"));
                    continue;
                }
                if (!string.IsNullOrWhiteSpace(current.Code)
                    && !string.Equals(current.Code, row.Number, StringComparison.OrdinalIgnoreCase)) {
                    results.Add(new(row.MovieId, row.Number, "Conflict", [], "影片番号在执行前发生变化。"));
                    continue;
                }
                if (taskId == 0 && ManualCatalogStatus(current) != "待来源补全"
                    && !string.Equals(row.Result, ManualNumberVerified, StringComparison.Ordinal)) {
                    results.Add(new(row.MovieId, row.Number, "Skipped", [], "番号核对状态已变化，请重新预检。"));
                    continue;
                }
                if (!current.HasNumber && await ManualNumberRiskAsync(row, current, token) is { } numberRisk) {
                    results.Add(new(row.MovieId, row.Number, "Conflict", [], numberRisk));
                    continue;
                }
                if (ManualKnownValueChanged(row, current, await ReadManualRelationsForMovieAsync(row.MovieId, token))) {
                    results.Add(new(row.MovieId, row.Number, "Conflict", [], "已有资料在预检后发生变化，请重新导出核对。"));
                    continue;
                }
                string[] fields = ManualWritableFields(row, current);
                await using (SqliteConnection lockConn = await OpenAsync(SqliteOpenMode.ReadOnly, token)) {
                    HashSet<string> lockedFields = await MovieManualEditLocks.ReadLockedFieldsAsync(lockConn, null, row.MovieId, token);
                    if (lockedFields.Count > 0)
                        fields = fields.Where(f => !MovieManualEditLocks.IsLocked(lockedFields, f)).ToArray();
                }
                if (fields.Length == 0) {
                    results.Add(new(row.MovieId, row.Number, "Skipped", [], "缺失字段已由其他任务补齐或已手工锁定。"));
                    continue;
                }
                importTaskId = await CreateManualImportTaskAsync(row.MovieId, token);
                ProviderMetadata metadata = ManualProviderMetadata(row, current, fields);
                var movie = new SyncMovie(current.MovieId, current.Code, current.Title, current.Description,
                    current.ReleaseDate, current.DurationSeconds, current.VideoPath, current.NfoPath);
                string[] textFields = fields.Where(field => field != "NFO").ToArray();
                string applied = textFields.Length == 0 ? string.Empty : await writer.ApplyAsync(importTaskId.Value, movie, metadata,
                    new PreparedFiles([], null, []), false, token, markScraped: false);
                var importedFields = textFields.ToList();
                string? nfoFailure = null;
                if (fields.Contains("NFO", StringComparer.Ordinal)) {
                    try {
                        await nfo.WriteFromDatabaseToStorageAsync(row.MovieId, token);
                        if ((await ReadMovieStateAsync(row.MovieId, token)).NfoMissing)
                            throw new InvalidDataException("NFO 写入后未通过实体校验。");
                        importedFields.Add("NFO");
                    } catch (Exception error) when (error is not OperationCanceledException) {
                        nfoFailure = $"NFO 未生成：{error.GetType().Name}。";
                    }
                }
                string status = nfoFailure is null ? "Imported" : importedFields.Count > 0 ? "Partial" : "Failed";
                await FinishManualImportTaskAsync(importTaskId.Value,
                    status == "Imported" ? "Completed" : status == "Partial" ? "CompletedWithErrors" : "Failed",
                    nfoFailure ?? applied, token);
                results.Add(new(row.MovieId, row.Number, status, importedFields,
                    nfoFailure ?? "空字段已补录，已有资料保留。", importTaskId));
            } catch (Exception error) when (error is not OperationCanceledException) {
                if (importTaskId.HasValue) {
                    try { await FinishManualImportTaskAsync(importTaskId.Value, "Failed", error.GetType().Name, token); }
                    catch (Exception completionError) when (completionError is not OperationCanceledException) { }
                }
                results.Add(new(row.MovieId, row.Number, "Failed", [], $"补录失败：{error.GetType().Name}。", importTaskId));
            }
        }
        if (results.Any(item => item.Status is "Imported" or "Partial")) health.Invalidate();
        return new(string.Empty, results.Count(item => item.Status is "Imported" or "Partial"),
            results.Count(item => item.Status == "Skipped"),
            results.Count(item => item.Status == "Conflict"), results) {
                Failed = results.Count(item => item.Status == "Failed"),
                Partial = results.Count(item => item.Status == "Partial"),
            };
    }

    private static string[] ManualWritableFields(ManualRow row, CompletionMovieState current)
    {
        var fields = new List<string>();
        if (!current.HasNumber && !string.IsNullOrWhiteSpace(row.Number)) fields.Add("Code");
        if (Provided(row.Title, 300) && (string.IsNullOrWhiteSpace(current.Title) || current.Title == current.Code)) fields.Add("Title");
        if (Provided(row.Description, 10000) && string.IsNullOrWhiteSpace(current.Description)) fields.Add("Description");
        if (Provided(row.ReleaseDate, 10) && string.IsNullOrWhiteSpace(current.ReleaseDate)) {
            if (!DateOnly.TryParseExact(row.ReleaseDate!.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out _)) throw new InvalidDataException("发行日期必须为 YYYY-MM-DD。");
            fields.Add("ReleaseDate");
        }
        if (Provided(row.Studio, 200) && !current.Studio) fields.Add("Studio");
        if (Provided(row.Director, 200) && !current.Director) fields.Add("Director");
        if (Provided(row.Series, 200) && !current.Series) fields.Add("Series");
        if (ManualNames(row.Actors, 30).Length > 0 && !current.Actors) fields.Add("Actors");
        if (ManualNames(row.Genres, 60).Length > 0 && !current.Genres) fields.Add("Genres");
        if (!string.IsNullOrWhiteSpace(row.NfoAction)) {
            if (!string.Equals(row.NfoAction.Trim(), "Generate", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("NfoAction 只能留空或填写 Generate。");
            if (current.NfoMissing && !current.NfoProtected) {
                if (string.IsNullOrWhiteSpace(row.Number)
                    || (string.IsNullOrWhiteSpace(current.Title) && string.IsNullOrWhiteSpace(row.Title)))
                    throw new InvalidDataException("生成 NFO 前须确认番号和标题。");
                fields.Add("NFO");
            }
        }
        return fields.ToArray();
    }

    private async Task<string?> ManualNumberRiskAsync(ManualRow row, CompletionMovieState current, CancellationToken token)
    {
        if (!string.Equals(row.Result, ManualNumberVerified, StringComparison.Ordinal))
            return $"番号尚未人工核对；确认正确后将 Result 改为「{ManualNumberVerified}」。";
        MovieNumberExtractionResult extracted = movieNumberExtractor.Extract(row.Number);
        if (string.IsNullOrWhiteSpace(extracted.NormalizedNumber)
            || !string.Equals(extracted.NormalizedNumber, row.Number.Trim(), StringComparison.OrdinalIgnoreCase)
            || extracted.Warnings.Any(value => value.StartsWith("MultipleCandidates", StringComparison.OrdinalIgnoreCase)))
            return "填写的番号不能唯一规范化，请在影片详情人工核对。";
        MovieNumberExtractionResult file = movieNumberExtractor.Extract(current.FileName);
        bool fileMatches = string.Equals(file.NormalizedNumber, row.Number, StringComparison.OrdinalIgnoreCase)
            && !file.Warnings.Any(value => value.StartsWith("MultipleCandidates", StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrWhiteSpace(current.Code) && !fileMatches
            && !(row.Notes?.Contains("https://", StringComparison.OrdinalIgnoreCase) ?? false))
            return "文件名不能证实该番号；请在 Notes 填写核查来源 HTTPS 链接。";
        await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadOnly, token);
        await using SqliteCommand query = connection.CreateCommand();
        query.CommandText = "SELECT COUNT(*) FROM Movies WHERE Id<>$id AND upper(trim(COALESCE(Code,'')))=upper($code)";
        query.Parameters.AddWithValue("$id", current.MovieId);
        query.Parameters.AddWithValue("$code", row.Number.Trim());
        if (Convert.ToInt64(await query.ExecuteScalarAsync(token), CultureInfo.InvariantCulture) > 0)
            return "同一番号已有其他影片，需先核对重复影片或聚合关系。";
        return null;
    }

    private static bool ManualKnownValueChanged(ManualRow row, CompletionMovieState movie, string[]? relations)
    {
        static bool Different(string? submitted, string? known) => !string.IsNullOrWhiteSpace(submitted)
            && !string.IsNullOrWhiteSpace(known)
            && !string.Equals(submitted.Trim(), known.Trim(), StringComparison.OrdinalIgnoreCase);
        static bool DifferentNames(string? submitted, string? known) => !string.IsNullOrWhiteSpace(submitted)
            && !string.IsNullOrWhiteSpace(known)
            && !submitted.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(
                    known.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        return Different(row.Title, ManualKnownTitle(movie)) || Different(row.ReleaseDate, movie.ReleaseDate)
            || Different(row.Description, movie.Description)
            || Different(row.Studio, relations?[0]) || DifferentNames(row.Actors, relations?[1])
            || DifferentNames(row.Genres, relations?[2]) || Different(row.Director, relations?[3])
            || Different(row.Series, relations?[4]);
    }

    private string ManualCatalogStatus(CompletionMovieState movie)
    {
        if (!movie.HasNumber) return "番号待核对";
        MovieNumberExtractionResult extraction = movieNumberExtractor.Extract(movie.FileName);
        if (extraction.Warnings.Any(value => value.StartsWith("MultipleCandidates", StringComparison.OrdinalIgnoreCase)))
            return "多番号待核对";
        if (string.IsNullOrWhiteSpace(extraction.NormalizedNumber)
            || extraction.Confidence < movieNumberExtractor.MinimumAutoSyncConfidence)
            return "文件名番号待核对";
        return extraction.NormalizedNumber.Equals(movie.Code, StringComparison.OrdinalIgnoreCase)
            ? "待来源补全" : "番号冲突待核对";
    }

    private static ProviderMetadata ManualProviderMetadata(ManualRow row, CompletionMovieState movie, IReadOnlyList<string> fields)
    {
        bool Has(string field) => fields.Contains(field, StringComparer.Ordinal);
        return new("ManualImport", row.Number.Trim().ToUpperInvariant(), row.Number.Trim().ToUpperInvariant(), Has("Title") ? row.Title?.Trim() : null,
            Has("Description") ? row.Description?.Trim() : null,
            Has("Director") ? row.Director?.Trim() : null, Has("Studio") ? row.Studio?.Trim() : null,
            null, Has("Series") ? row.Series?.Trim() : null, null,
            Has("ReleaseDate") ? row.ReleaseDate?.Trim() : null, null,
            Has("Genres") ? ManualNames(row.Genres, 60) : [],
            Has("Actors") ? ManualNames(row.Actors, 30) : [], []);
    }

    private static IReadOnlyDictionary<string, string> ManualValues(ManualRow row, IReadOnlyList<string> fields)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string field in fields) {
            string? value = field switch {
                "Code" => row.Number, "NFO" => "从已确认资料生成", "Title" => row.Title, "Description" => row.Description, "ReleaseDate" => row.ReleaseDate,
                "Studio" => row.Studio, "Actors" => row.Actors, "Genres" => row.Genres,
                "Director" => row.Director, "Series" => row.Series, _ => null,
            };
            if (!string.IsNullOrWhiteSpace(value)) values[field] = value.Trim();
        }
        return values;
    }

    private async Task<long> CreateManualImportTaskAsync(long movieId, CancellationToken token)
    {
        await using var db = await OpenAsync(Microsoft.Data.Sqlite.SqliteOpenMode.ReadWrite, token);
        string at = Now();
        return await InsertIdAsync(db, null, """
            INSERT INTO Tasks(TaskType,Status,Stage,Provider,Progress,TotalItems,CompletedItems,PayloadJson,CreatedAt,UpdatedAt,CurrentMovieId)
            VALUES('Sync','WritingMetadata','WritingMetadata','ManualImport',82,1,0,$payload,$at,$at,$movie);
            SELECT last_insert_rowid();
            """, token, ("$payload", JsonSerializer.Serialize(new { MovieId = movieId, Trigger = "ManualMetadataImport", Overwrite = false })),
            ("$at", at), ("$movie", movieId));
    }

    private async Task FinishManualImportTaskAsync(long taskId, string status, string result, CancellationToken token)
    {
        await using var db = await OpenAsync(Microsoft.Data.Sqlite.SqliteOpenMode.ReadWrite, token);
        await ExecuteSqlAsync(db, null, """
            UPDATE Tasks SET Status=$status,Stage=$status,Progress=100,CompletedItems=1,
              ResultJson=$result,ResultSummary=$summary,ErrorMessage=$error,CompletedAt=$at,UpdatedAt=$at WHERE Id=$id
            """, token, ("$status", status), ("$result", status == "Completed" ? result : null),
            ("$summary", status == "Completed" ? "人工资料补录完成" : status == "CompletedWithErrors" ? "人工资料部分补录" : "人工资料补录失败"),
            ("$error", status == "Completed" ? null : result), ("$at", Now()), ("$id", taskId));
    }

    private static bool Provided(string? value, int maximum)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (value.Length > maximum || value.Any(ch => char.IsControl(ch) && ch is not ('\r' or '\n' or '\t')))
            throw new InvalidDataException("补录文本过长或含不可写入字符。");
        return true;
    }

    private static string[] ManualNames(string? value, int maximum)
    {
        if (!Provided(value, maximum * 120)) return [];
        string[] names = value!.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (names.Length > maximum || names.Any(name => name.Length > 120))
            throw new InvalidDataException("演员或标签数量、名称长度超限。");
        return names;
    }

    private static string ManualToken(long taskId, string csv)
    {
        byte[] input = Encoding.UTF8.GetBytes(taskId.ToString(CultureInfo.InvariantCulture) + "\n" + csv);
        return Convert.ToHexString(HMACSHA256.HashData(ManualImportKey, input));
    }

    private static IReadOnlyList<ManualRow> ParseManualCsv(string csv)
    {
        if (string.IsNullOrWhiteSpace(csv) || Encoding.UTF8.GetByteCount(csv) > MaximumManualCsvBytes)
            throw new InvalidDataException("补录 CSV 为空或超过 16 MB。");
        List<string[]> records = ReadCsvRecords(csv.TrimStart('\uFEFF'));
        bool legacy = records.Count > 0 && records[0].SequenceEqual(LegacyManualColumns, StringComparer.Ordinal);
        bool version2 = records.Count > 0 && records[0].SequenceEqual(ManualColumnsV2, StringComparer.Ordinal);
        if (records.Count is < 2 or > 5001 || (!legacy && !version2 && !records[0].SequenceEqual(ManualColumns, StringComparer.Ordinal)))
            throw new InvalidDataException("补录 CSV 表头不匹配，或超过单次 5000 行限制。");
        var rows = new List<ManualRow>();
        int expectedColumns = legacy ? LegacyManualColumns.Length : version2 ? ManualColumnsV2.Length : ManualColumns.Length;
        for (int rowIndex = 1; rowIndex < records.Count; rowIndex++) {
            string[] record = records[rowIndex];
            long movieId = 0;
            bool validMovieId = record.Length > 0 && long.TryParse(record[0], NumberStyles.None,
                CultureInfo.InvariantCulture, out movieId) && movieId > 0;
            if (record.Length != expectedColumns || !validMovieId) {
                rows.Add(new(validMovieId ? movieId : 0, record.Length > 1 ? record[1].Trim() : string.Empty,
                    string.Empty, string.Empty, null, null, null, null, null, null, null, null,
                    null, null, null, null,
                    $"CSV 第 {rowIndex + 1} 行的 MovieId 或列数无效；该行已跳过。"));
                continue;
            }
            int shift = legacy ? 0 : 1;
            rows.Add(new(movieId, record[1].Trim(), record[2].Trim(), record[3], record[4 + shift], record[5 + shift],
                record[6 + shift], record[7 + shift], record[8 + shift], record[9 + shift], record[10 + shift],
                record[11 + shift], record[12 + shift], record[13 + shift],
                legacy || version2 ? null : record[14 + shift], record[legacy ? 14 : version2 ? 15 : 16]));
        }
        return rows;
    }

    private static List<string[]> ReadCsvRecords(string csv)
    {
        var records = new List<string[]>();
        var fields = new List<string>();
        var value = new StringBuilder();
        bool quoted = false;
        for (int index = 0; index < csv.Length; index++) {
            char current = csv[index];
            if (current == '"') {
                if (quoted && index + 1 < csv.Length && csv[index + 1] == '"') { value.Append('"'); index++; }
                else quoted = !quoted;
            } else if (current == ',' && !quoted) { fields.Add(value.ToString()); value.Clear(); }
            else if (current is '\r' or '\n' && !quoted) {
                if (current == '\r' && index + 1 < csv.Length && csv[index + 1] == '\n') index++;
                fields.Add(value.ToString()); value.Clear();
                if (fields.Any(field => field.Length > 0)) records.Add(fields.ToArray());
                fields.Clear();
            } else value.Append(current);
        }
        if (quoted) throw new InvalidDataException("补录 CSV 存在未闭合的引号。");
        fields.Add(value.ToString());
        if (fields.Any(field => field.Length > 0)) records.Add(fields.ToArray());
        return records;
    }

    private sealed record ManualRow(long MovieId, string Number, string Result, string StillMissing, string? Title, string? ReleaseDate,
        string? Studio, string? Actors, string? Genres, string? Director, string? Series,
        string? Description, string? PosterUrl, string? FanartUrl, string? NfoAction, string? Notes,
        string? ParseError = null);
}
