using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record DataSafetyOverviewDto(string DatabasePath, long DatabaseBytes, string ConfigDatabasePath,
    string BackupDirectory, string CacheDirectory, string LogDirectory, string? LastBackupAt, int BackupCount);
public sealed record BackupCreateCommand(bool IncludeConfig = true, bool IncludeGeneratedCache = false, string Kind = "manual");
public sealed record BackupResultDto(string BackupPath, long Bytes, string CreatedAt, IReadOnlyList<string> Included, IReadOnlyList<string> Warnings);
public sealed record BackupValidationDto(bool Valid, string BackupPath, long Bytes, string CreatedAt, bool HasDatabase,
    bool HasConfig, IReadOnlyList<string> Entries, IReadOnlyList<string> Errors);
public sealed record BackupUploadResultDto(string BackupPath, long Bytes, string CreatedAt, bool HasDatabase,
    bool HasConfig, IReadOnlyList<string> Entries, IReadOnlyList<string> Errors, bool Valid);
public sealed record RestorePlanCommand(string BackupPath, string Mode);
public sealed record RestorePlanDto(string PlanPath, string BackupPath, string Mode, string CreatedAt, IReadOnlyList<string> Steps, IReadOnlyList<string> Warnings);
public sealed record SettingsExportDto(string ExportedAt, string Product, string Version, JsonElement Settings);
public sealed record SettingsImportPreviewDto(bool Valid, string Version, IReadOnlyList<string> Categories, IReadOnlyList<string> Changes, IReadOnlyList<string> Warnings);
public sealed record SystemDiagnosticDto(string CheckedAt, IReadOnlyList<DiagnosticCheckDto> Checks, IReadOnlyList<string> RecentLogs);
public sealed record DiagnosticCheckDto(string Key, string Label, string Status, string Detail);

public sealed class DataSafetyService(string databasePath, string configDatabasePath, string imageRoot)
{
    public const long MaximumUploadedBackupBytes = 2L * 1024 * 1024 * 1024;
    private string DataRoot => Path.GetDirectoryName(databasePath) ?? AppContext.BaseDirectory;
    private string CacheRoot => Path.Combine(imageRoot, ".lmm-cache");
    private string LogRoot => Path.Combine(Path.GetDirectoryName(DataRoot) ?? DataRoot, "logs");

    /// <summary>
    /// Apply one pending restore plan before the Bridge opens the live database.
    /// Restore plans are created by the UI and deliberately applied only on a
    /// clean process start, after preserving the current files for rollback.
    /// </summary>
    public static async Task ApplyPendingRestorePlansAsync(string databasePath, string configDatabasePath,
        CancellationToken token = default)
    {
        string backupRoot = await ResolveBackupRootAsync(databasePath, token);
        if (!Directory.Exists(backupRoot)) return;
        string? planPath = new DirectoryInfo(backupRoot).EnumerateFiles("restore-plan-*.json", SearchOption.TopDirectoryOnly)
            .Where(file => !file.Name.EndsWith(".applied.json", StringComparison.OrdinalIgnoreCase)
                && !file.Name.EndsWith(".failed.json", StringComparison.OrdinalIgnoreCase))
            .OrderBy(file => file.LastWriteTimeUtc).FirstOrDefault()?.FullName;
        if (planPath is null) return;

        using JsonDocument plan = JsonDocument.Parse(await File.ReadAllTextAsync(planPath, token));
        JsonElement command = plan.RootElement.TryGetProperty("command", out JsonElement lowerCommand)
            ? lowerCommand
            : plan.RootElement.TryGetProperty("Command", out JsonElement upperCommand)
                ? upperCommand
                : plan.RootElement;
        string backupPath = ReadString(command, "BackupPath", "backupPath");
        backupPath = ValidateBackupPath(backupPath, backupRoot);
        string mode = ReadString(command, "Mode", "mode");
        mode = mode.Trim().ToLowerInvariant() switch { "all" => "all", "settings" or "config" => "settings", _ => "database" };
        if (!File.Exists(backupPath)) throw new InvalidDataException($"恢复备份不存在：{backupPath}");

        string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
        string safetyRoot = Path.Combine(backupRoot, "pre-restore", stamp);
        Directory.CreateDirectory(safetyRoot);
        if (File.Exists(databasePath)) File.Copy(databasePath, Path.Combine(safetyRoot, "LocalMediaManager.db"), true);
        if (File.Exists(databasePath + "-wal")) File.Copy(databasePath + "-wal", Path.Combine(safetyRoot, "LocalMediaManager.db-wal"), true);
        if (File.Exists(databasePath + "-shm")) File.Copy(databasePath + "-shm", Path.Combine(safetyRoot, "LocalMediaManager.db-shm"), true);
        if (mode is "all" or "settings")
            if (File.Exists(configDatabasePath)) File.Copy(configDatabasePath, Path.Combine(safetyRoot, "app_configs.sqlite"), true);

        string? databaseTemp = null;
        string? configTemp = null;
        try {
            using ZipArchive archive = ZipFile.OpenRead(backupPath);
            if (mode is "all" or "database") databaseTemp = await ExtractVerifiedEntryAsync(archive, "database/LocalMediaManager.db", token);
            if (mode is "all" or "settings") configTemp = await ExtractEntryAsync(archive, "config/app_configs.sqlite", token);
            if (databaseTemp is not null) ReplaceDatabase(databaseTemp, databasePath);
            if (configTemp is not null) ReplaceDatabase(configTemp, configDatabasePath);
            string applied = planPath[..^5] + ".applied.json";
            File.Move(planPath, applied, true);
        }
        catch {
            if (databaseTemp is not null && File.Exists(databaseTemp)) File.Delete(databaseTemp);
            if (configTemp is not null && File.Exists(configTemp)) File.Delete(configTemp);
            throw;
        }
    }

    private static string ReadString(JsonElement element, params string[] names)
    {
        foreach (string name in names)
            if (element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String)
                return value.GetString() ?? string.Empty;
        return string.Empty;
    }

    private static async Task<string> ExtractVerifiedEntryAsync(ZipArchive archive, string name, CancellationToken token)
    {
        string temp = Path.Combine(Path.GetTempPath(), $"lmm-restore-{Guid.NewGuid():N}.db");
        ZipArchiveEntry? entry = archive.GetEntry(name);
        if (entry is null) throw new InvalidDataException($"备份中缺少 {name}。");
        await using (Stream source = entry.Open())
        await using (FileStream target = File.Create(temp))
            await source.CopyToAsync(target, token);
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temp, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        await connection.OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check";
        if (!string.Equals(Convert.ToString(await command.ExecuteScalarAsync(token)), "ok", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("备份数据库完整性检查失败。");
        return temp;
    }

    private static async Task<string?> ExtractEntryAsync(ZipArchive archive, string name, CancellationToken token)
    {
        ZipArchiveEntry? entry = archive.GetEntry(name);
        if (entry is null || entry.Length == 0) return null;
        string temp = Path.Combine(Path.GetTempPath(), $"lmm-restore-{Guid.NewGuid():N}.sqlite");
        await using Stream source = entry.Open();
        await using FileStream target = File.Create(temp);
        await source.CopyToAsync(target, token);
        return temp;
    }

    private static void ReplaceDatabase(string source, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target) ?? AppContext.BaseDirectory);
        string old = target + ".before-restore";
        if (File.Exists(old)) File.Delete(old);
        if (File.Exists(target)) File.Move(target, old);
        File.Move(source, target);
        foreach (string suffix in new[] { "-wal", "-shm" })
            if (File.Exists(target + suffix)) File.Delete(target + suffix);
    }

    public async Task<DataSafetyOverviewDto> OverviewAsync(CancellationToken token = default)
    {
        string backupRoot = await ResolveBackupRootAsync(token);
        Directory.CreateDirectory(backupRoot);
        FileInfo[] backups = new DirectoryInfo(backupRoot).EnumerateFiles("*.zip", SearchOption.TopDirectoryOnly).ToArray();
        string? last = backups.Length == 0 ? null : backups.MaxBy(file => file.LastWriteTimeUtc)!.LastWriteTimeUtc.ToString("O");
        return new DataSafetyOverviewDto(databasePath, Size(databasePath), configDatabasePath, backupRoot, CacheRoot, LogRoot, last, backups.Length);
    }

    public async Task<BackupResultDto> CreateBackupAsync(BackupCreateCommand command, CancellationToken token = default)
    {
        string backupRoot = await ResolveBackupRootAsync(token);
        Directory.CreateDirectory(backupRoot);
        string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
        string temp = Path.Combine(backupRoot, $".lmm-backup-{stamp}.tmp");
        string databaseSnapshot = Path.Combine(backupRoot, $".lmm-database-{stamp}.sqlite");
        string final = Path.Combine(backupRoot, $"lmm-backup-{stamp}.zip");
        var included = new List<string>();
        var warnings = new List<string>();
        if (File.Exists(temp)) File.Delete(temp);
        if (File.Exists(databaseSnapshot)) File.Delete(databaseSnapshot);
        try {
            using (var archive = ZipFile.Open(temp, ZipArchiveMode.Create)) {
                if (File.Exists(databasePath)) {
                    await CreateConsistentDatabaseSnapshotAsync(databasePath, databaseSnapshot, token);
                    await AddFileAsync(archive, databaseSnapshot, "database/LocalMediaManager.db", token);
                    included.Add("database");
                }
                else warnings.Add("数据库文件不存在，未包含数据库。");
                if (command.IncludeConfig && File.Exists(configDatabasePath) && new FileInfo(configDatabasePath).Length > 0) {
                    await AddFileAsync(archive, configDatabasePath, "config/app_configs.sqlite", token);
                    included.Add("config");
                } else if (command.IncludeConfig) warnings.Add("配置库不存在或为空，未包含配置库；应用设置仍保存在主数据库中。");
                if (command.IncludeGeneratedCache && Directory.Exists(CacheRoot)) {
                    foreach (string file in Directory.EnumerateFiles(CacheRoot, "*", SearchOption.AllDirectories).Take(5000)) {
                        string rel = Path.GetRelativePath(CacheRoot, file).Replace('\\', '/');
                        await AddFileAsync(archive, file, $"cache/{rel}", token);
                    }
                    included.Add("generated-cache");
                }
                string kind = string.Equals(command.Kind, "automatic", StringComparison.OrdinalIgnoreCase) ? "automatic" : "manual";
                var manifest = new {
                    product = "Local Media Manager",
                    version = ProductVersion.Current,
                    createdAt = DateTime.UtcNow,
                    kind,
                    includes = included,
                    databaseContents = new[] {
                        "media libraries and authorized folder settings",
                        "movies and media-file associations",
                        "actors, directors, studios, series and tags",
                        "user ratings, favorites and rating-based collection state (legacy IsFavorite is preserved for compatibility)",
                        "image and NFO entity associations"
                    },
                    excludes = new[] { "original media files", "original images", "cookies", "tokens" },
                };
                await AddTextAsync(archive, "manifest.json", JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }), token);
            }
            File.Move(temp, final, true);
            // The retention setting is a total cap, not a manual-only cap. The
            // old automatic branch hardcoded 14 and ignored the UI value, so a
            // 10-backup setting could leave 17 files on disk.
            await PruneBackupsAsync(backupRoot, await ReadRetentionCountAsync(token), token);
            return new(final, Size(final), DateTime.UtcNow.ToString("O"), included, warnings);
        } catch {
            if (File.Exists(temp)) File.Delete(temp);
            throw;
        }
        finally {
            if (File.Exists(databaseSnapshot)) File.Delete(databaseSnapshot);
        }
    }

    private static async Task CreateConsistentDatabaseSnapshotAsync(string sourcePath, string targetPath,
        CancellationToken token)
    {
        await using var source = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = sourcePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        await using var target = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = targetPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString());
        await source.OpenAsync(token);
        await target.OpenAsync(token);
        token.ThrowIfCancellationRequested();
        source.BackupDatabase(target);
        await using SqliteCommand integrity = target.CreateCommand();
        integrity.CommandText = "PRAGMA integrity_check";
        string result = Convert.ToString(await integrity.ExecuteScalarAsync(token)) ?? string.Empty;
        if (!result.Equals("ok", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"SQLite 备份完整性检查失败：{result}");
    }

    public async Task<BackupValidationDto> ValidateBackupAsync(string backupPath, CancellationToken token = default)
    {
        var entries = new List<string>();
        var errors = new List<string>();
        string backupRoot;
        try
        {
            backupRoot = await ResolveBackupRootAsync(token);
            backupPath = ValidateBackupPath(backupPath, backupRoot);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or NotSupportedException)
        {
            return new(false, backupPath, 0, "", false, false, [], [ex.Message]);
        }
        if (!File.Exists(backupPath))
            return new(false, backupPath, 0, "", false, false, [], ["备份文件不存在。"]);
        bool hasDatabase = false, hasConfig = false;
        try {
            using var archive = ZipFile.OpenRead(backupPath);
            foreach (var entry in archive.Entries) {
                token.ThrowIfCancellationRequested();
                entries.Add(entry.FullName);
                hasDatabase |= entry.FullName.Equals("database/LocalMediaManager.db", StringComparison.OrdinalIgnoreCase);
                hasConfig |= entry.FullName.Equals("config/app_configs.sqlite", StringComparison.OrdinalIgnoreCase) && entry.Length > 0;
            }
            if (!hasDatabase) errors.Add("备份中缺少数据库。");
            if (hasDatabase) await ValidateDatabaseEntryAsync(archive, errors, token);
        } catch (Exception ex) {
            errors.Add(ex.Message);
        }
        return new(errors.Count == 0, backupPath, Size(backupPath), File.GetCreationTimeUtc(backupPath).ToString("O"), hasDatabase, hasConfig, entries, errors);
    }

    public async Task<BackupUploadResultDto> StoreUploadedBackupAsync(Stream content, string originalFileName,
        long length, CancellationToken token = default)
    {
        if (length <= 0) throw new InvalidDataException("备份文件为空。");
        if (length > MaximumUploadedBackupBytes) throw new InvalidDataException("备份文件超过 2 GB 上限。");
        if (!Path.GetExtension(originalFileName).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("只允许上传 Local Media Manager 的 ZIP 备份文件。");

        string uploadRoot = Path.Combine(await ResolveBackupRootAsync(token), "uploads");
        Directory.CreateDirectory(uploadRoot);
        string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
        string target = Path.Combine(uploadRoot, $"uploaded-backup-{stamp}-{Guid.NewGuid():N}.zip");
        try {
            await using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan)) {
                await content.CopyToAsync(output, token);
            }
            if (Size(target) != length) throw new InvalidDataException("上传的备份文件长度不一致。");
            BackupValidationDto validation = await ValidateBackupAsync(target, token);
            if (!validation.Valid) {
                try { File.Delete(target); } catch { }
            }
            return new(validation.BackupPath, validation.Bytes, validation.CreatedAt, validation.HasDatabase,
                validation.HasConfig, validation.Entries, validation.Errors, validation.Valid);
        }
        catch {
            try { File.Delete(target); } catch { }
            throw;
        }
    }

    public async Task<RestorePlanDto> CreateRestorePlanAsync(RestorePlanCommand command, CancellationToken token = default)
    {
        string backupRoot = await ResolveBackupRootAsync(token);
        string canonicalBackupPath = ValidateBackupPath(command.BackupPath, backupRoot);
        var validation = await ValidateBackupAsync(canonicalBackupPath, token);
        if (!validation.Valid) throw new InvalidOperationException("备份校验未通过，不能创建恢复计划。");
        string mode = NormalizeRestoreMode(command.Mode);
        string planPath = Path.Combine(backupRoot, $"restore-plan-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json");
        Directory.CreateDirectory(backupRoot);
        var steps = new[] { "重启应用", "启动时创建当前状态安全备份", "校验备份包", $"按 {mode} 模式替换目标文件", "执行 SQLite 完整性检查" };
        var warnings = new[] { "数据库会被替换。", "当前未保存操作可能丢失。", "应用可能需要重启后完成恢复。" };
        await File.WriteAllTextAsync(planPath, JsonSerializer.Serialize(new { BackupPath = canonicalBackupPath, mode, createdAt = DateTime.UtcNow, steps, warnings }, new JsonSerializerOptions { WriteIndented = true }), token);
        return new(planPath, canonicalBackupPath, mode, DateTime.UtcNow.ToString("O"), steps, warnings);
    }

    private static string ValidateBackupPath(string requestedPath, string backupRoot)
    {
        if (string.IsNullOrWhiteSpace(requestedPath)) throw new InvalidDataException("备份路径不能为空。");
        string root = Path.GetFullPath(backupRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string candidate = Path.GetFullPath(requestedPath.Trim());
        string relative = Path.GetRelativePath(root, candidate);
        if (relative == "." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || Path.IsPathRooted(relative))
            throw new InvalidDataException("备份路径必须位于受控备份目录内。");
        if (Directory.Exists(candidate)) throw new InvalidDataException("备份路径必须是文件。");
        // Reject reparse points so a symlink/junction cannot escape the controlled root.
        string current = root;
        foreach (string part in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if (Directory.Exists(current) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("备份路径不能经过符号链接或联接点。");
        }
        if (File.Exists(candidate) && (File.GetAttributes(candidate) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("备份文件不能是符号链接或联接点。");
        return candidate;
    }

    private static string NormalizeRestoreMode(string? mode)
    {
        return (mode ?? "").Trim().ToLowerInvariant() switch {
            "all" => "all",
            "database" or "database-only" => "database",
            "settings" or "settings-only" or "config" or "config-only" => "settings",
            _ => throw new ArgumentException("恢复模式无效。"),
        };
    }

    public async Task<SettingsExportDto> ExportSettingsAsync(MetaTubeSettingsDto metaTube)
    {
        var snapshot = await SettingsReader.ReadAsync(configDatabasePath, metaTube);
        var safe = new {
            fields = snapshot.Fields.Where(field => !field.Sensitive).Select(field => new { field.Key, field.Category, field.ValueType, field.Value, field.DefaultValue, field.Mapped }),
            metaTube = metaTube with { BaseUrl = metaTube.BaseUrl },
        };
        return new(DateTime.UtcNow.ToString("O"), "Local Media Manager", ProductVersion.Current, JsonSerializer.SerializeToElement(safe));
    }

    public Task<SettingsImportPreviewDto> PreviewSettingsImportAsync(JsonElement payload)
    {
        var warnings = new List<string>();
        var changes = new List<string>();
        var categories = new HashSet<string>();
        if (!payload.TryGetProperty("settings", out JsonElement settings) && payload.TryGetProperty("Settings", out JsonElement upper)) settings = upper;
        if (settings.ValueKind == JsonValueKind.Undefined) settings = payload;
        if (settings.TryGetProperty("fields", out JsonElement fields) && fields.ValueKind == JsonValueKind.Array) {
            foreach (JsonElement field in fields.EnumerateArray()) {
                string key = field.TryGetProperty("key", out JsonElement keyEl) ? keyEl.GetString() ?? "" : "";
                string category = field.TryGetProperty("category", out JsonElement catEl) ? catEl.GetString() ?? "unknown" : "unknown";
                if (!string.IsNullOrWhiteSpace(key)) changes.Add(key);
                categories.Add(category);
            }
        } else {
            warnings.Add("未发现可识别的 fields 数组。");
        }
        if (JsonSerializer.Serialize(payload).Contains("token", StringComparison.OrdinalIgnoreCase))
            warnings.Add("导入内容疑似包含敏感字段，预览不会应用这些内容。");
        return Task.FromResult(new SettingsImportPreviewDto(changes.Count > 0, ProductVersion.Current, categories.Order().ToList(), changes.Take(100).ToList(), warnings));
    }

    public async Task<SystemDiagnosticDto> DiagnosticsAsync(CancellationToken token = default)
    {
        var checks = new List<DiagnosticCheckDto> {
            Check("database", "数据库可访问", File.Exists(databasePath), databasePath),
            Check("config", "配置可读取", File.Exists(configDatabasePath), configDatabasePath),
            Check("cache", "缓存目录可写", CanWriteDirectory(CacheRoot), CacheRoot),
            Check("logs", "日志目录可写", CanWriteDirectory(LogRoot), LogRoot),
        };
        try {
            await using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly }.ToString());
            await c.OpenAsync(token);
            await using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA integrity_check";
            string result = Convert.ToString(await cmd.ExecuteScalarAsync(token)) ?? "unknown";
            checks.Add(Check("integrity", "SQLite 完整性", result.Equals("ok", StringComparison.OrdinalIgnoreCase), result));
        } catch (Exception ex) {
            checks.Add(new("integrity", "SQLite 完整性", "error", ex.Message));
        }
        return new(DateTime.UtcNow.ToString("O"), checks, ReadRecentLogs());
    }

    private static async Task AddFileAsync(ZipArchive archive, string path, string entryName, CancellationToken token)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.Fastest);
        await using var input = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        await using var output = entry.Open();
        await input.CopyToAsync(output, token);
    }

    private static async Task AddTextAsync(ZipArchive archive, string entryName, string text, CancellationToken token)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.Fastest);
        await using var output = entry.Open();
        await using var writer = new StreamWriter(output);
        await writer.WriteAsync(text.AsMemory(), token);
    }

    private static async Task ValidateDatabaseEntryAsync(ZipArchive archive, List<string> errors, CancellationToken token)
    {
        var entry = archive.GetEntry("database/LocalMediaManager.db");
        if (entry is null) return;
        string temp = Path.Combine(Path.GetTempPath(), $"lmm-validate-{Guid.NewGuid():N}.db");
        try {
            await using (var source = entry.Open())
            await using (var target = File.Create(temp))
                await source.CopyToAsync(target, token);
            await using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temp, Mode = SqliteOpenMode.ReadOnly }.ToString());
            await c.OpenAsync(token);
            await using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA integrity_check";
            string result = Convert.ToString(await cmd.ExecuteScalarAsync(token)) ?? "unknown";
            if (!result.Equals("ok", StringComparison.OrdinalIgnoreCase)) errors.Add($"数据库完整性检查失败：{result}");
        } finally {
            try { File.Delete(temp); } catch { }
        }
    }

    private static long Size(string path) => File.Exists(path) ? new FileInfo(path).Length : 0;
    private async Task<int> ReadRetentionCountAsync(CancellationToken token)
    {
        if (!File.Exists(databasePath)) return 10;
        try {
            await using var connection = new SqliteConnection($"Data Source={databasePath}");
            await connection.OpenAsync(token);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT ValueJson FROM AppSettings WHERE Key='dataBackup.retentionCount'";
            string? raw = Convert.ToString(await command.ExecuteScalarAsync(token));
            int count = JsonSerializer.Deserialize<int?>(raw ?? "10") ?? 10;
            return count is 5 or 10 or 20 ? count : 10;
        } catch {
            return 10;
        }
    }
    private Task PruneBackupsAsync(string backupRoot, int retentionCount, CancellationToken token, bool automaticOnly = false)
    {
        Directory.CreateDirectory(backupRoot);
        IEnumerable<FileInfo> candidates = new DirectoryInfo(backupRoot)
            .EnumerateFiles("lmm-backup-*.zip", SearchOption.TopDirectoryOnly)
            .Where(file => !automaticOnly || IsAutomaticBackup(file.FullName))
            .OrderByDescending(file => file.LastWriteTimeUtc);
        foreach (FileInfo backup in candidates.Skip(Math.Max(1, retentionCount))) {
            token.ThrowIfCancellationRequested();
            try { backup.Delete(); } catch { }
        }
        return Task.CompletedTask;
    }
    private static bool IsAutomaticBackup(string path)
    {
        try {
            using var archive = ZipFile.OpenRead(path);
            var entry = archive.GetEntry("manifest.json");
            if (entry is null) return false;
            using var reader = new StreamReader(entry.Open());
            using var json = JsonDocument.Parse(reader.ReadToEnd());
            return json.RootElement.TryGetProperty("kind", out var kind) && kind.GetString()?.Equals("automatic", StringComparison.OrdinalIgnoreCase) == true;
        } catch { return false; }
    }

    private Task<string> ResolveBackupRootAsync(CancellationToken token) => ResolveBackupRootAsync(databasePath, token);

    private static async Task<string> ResolveBackupRootAsync(string databasePath, CancellationToken token)
    {
        string defaultRoot = Path.Combine(Path.GetDirectoryName(databasePath) ?? AppContext.BaseDirectory, "backups");
        string? runtimeRoot = Environment.GetEnvironmentVariable("LMM_BACKUP_ROOT");
        if (!string.IsNullOrWhiteSpace(runtimeRoot))
            return Path.GetFullPath(runtimeRoot.Trim());
        if (!File.Exists(databasePath)) return defaultRoot;
        try
        {
            await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false,
            }.ToString());
            await connection.OpenAsync(token);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT ValueJson FROM AppSettings WHERE Key='dataBackup.backupDirectory'";
            string? raw = Convert.ToString(await command.ExecuteScalarAsync(token));
            string configured = JsonSerializer.Deserialize<string>(raw ?? "\"\"") ?? "";
            if (string.IsNullOrWhiteSpace(configured)) return defaultRoot;
            string path = Path.GetFullPath(configured.Trim());
            if (File.Exists(path)) throw new InvalidDataException("已保存的备份目录指向文件，请先修正设置。");
            return path;
        }
        catch (InvalidDataException) { throw; }
        catch (Exception error) when (error is JsonException or SqliteException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return defaultRoot;
        }
    }

    private static DiagnosticCheckDto Check(string key, string label, bool ok, string detail) => new(key, label, ok ? "success" : "error", detail);
    private static bool CanWriteDirectory(string path)
    {
        try {
            Directory.CreateDirectory(path);
            string test = Path.Combine(path, $".write-{Guid.NewGuid():N}");
            File.WriteAllText(test, "ok");
            File.Delete(test);
            return true;
        } catch { return false; }
    }
    private List<string> ReadRecentLogs()
    {
        if (!Directory.Exists(LogRoot)) return [];
        return Directory.EnumerateFiles(LogRoot, "*.log").OrderByDescending(File.GetLastWriteTimeUtc).Take(3)
            .SelectMany(path => File.ReadLines(path).TakeLast(20).Select(line => $"{Path.GetFileName(path)}: {Redact(line)}")).Take(60).ToList();
    }
    private static string Redact(string value) => value
        .Replace("token", "t***n", StringComparison.OrdinalIgnoreCase)
        .Replace("password", "p***d", StringComparison.OrdinalIgnoreCase)
        .Replace("cookie", "c***e", StringComparison.OrdinalIgnoreCase);
}
