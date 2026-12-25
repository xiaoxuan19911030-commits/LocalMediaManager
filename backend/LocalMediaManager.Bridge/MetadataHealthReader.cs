using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record MetadataHealthField(string Key, long Missing, bool Required);
public sealed record MetadataHealthScope(long AllMovies, long StandardMovies, long LocalMovies, long UnassignedMovies);
public sealed record MetadataResourceCoverage(long DatabaseMovies, long PhysicalMovies, long MissingFileRecords, long UnregisteredFiles);
public sealed record MetadataNfoCoverage(long DatabaseMovies, long ValidPathMovies, long PhysicalMovies, long MissingFileRecords, long UnregisteredFiles);
public sealed record MetadataHealthCoverage(
    long StandardNumberMovies,
    long TitleMovies,
    long ReleaseDateMovies,
    long StudioMovies,
    long ActorMovies,
    long ProviderTagMovies,
    long UserTagMovies,
    MetadataResourceCoverage Poster,
    MetadataResourceCoverage Fanart,
    MetadataResourceCoverage Preview,
    MetadataResourceCoverage Screenshot,
    MetadataNfoCoverage Nfo,
    long MissingCoreImageMovies,
    long InvalidResourceRecords,
    long UnregisteredResources,
    bool ResourceInventoryComplete);
public sealed record MetadataHealthSummary(
    long TotalMovies,
    long CompleteMovies,
    long IncompleteMovies,
    double CompleteRate,
    IReadOnlyList<MetadataHealthField> Fields,
    long AnalysisDurationMs,
    string AnalyzedAt,
    MetadataHealthScope Scope,
    MetadataHealthCoverage Coverage,
    IReadOnlyList<string> CompleteRule,
    IReadOnlyList<string>? EnabledFields = null,
    bool HideRepeatedNoResult = false,
    long AutoSuppressedCount = 0);

public static class MetadataHealthDefinition
{
    private static readonly ConcurrentDictionary<string, bool> NetworkRoots = new(StringComparer.OrdinalIgnoreCase);

    public static readonly IReadOnlyList<string> CompleteRule = MetadataHealthRules.DefaultLabels;

    public static string ActiveMovie(string movieAlias) => ActiveMovie(movieAlias, false);
    public static string ActiveMovie(string movieAlias, bool excludeFolderLibraries) =>
        $"EXISTS(SELECT 1 FROM MediaFiles hf {(excludeFolderLibraries ? "LEFT JOIN Libraries hfl ON hfl.Id=hf.LibraryId" : "")} WHERE hf.MovieId={movieAlias}.Id AND hf.IsPrimary=1 AND hf.MediaType='Video' AND COALESCE(hf.ExistsState,'')<>'Missing'{(excludeFolderLibraries ? " AND (hf.LibraryId IS NULL OR COALESCE(hfl.IsFolder,0)=0)" : "")})";

    public static string LegacyPathFilterSql(string columnSql) =>
        $"NOT (COALESCE({columnSql},'') LIKE '%JVDIO%' OR COALESCE({columnSql},'') LIKE '%Jvedio%' OR COALESCE({columnSql},'') LIKE '%BigPic%' OR COALESCE({columnSql},'') LIKE '%SmallPic%' OR COALESCE({columnSql},'') LIKE '%ExtraPic%')";

    public static string ActiveImageSql(string alias = "")
    {
        string prefix = string.IsNullOrWhiteSpace(alias) ? "" : alias + ".";
        return $"COALESCE({prefix}SourceProvider,'')<>'LegacyFile' AND {LegacyPathFilterSql(prefix + "FilePath")}";
    }

    // Folder libraries are stored as LibraryType='Local' with IsFolder=1 on
    // current databases. Legacy rows may still use LibraryType='Folder'.
    // Keep the predicate in one place so counts and cleanup cannot diverge.
    public static string NonFolderLibrary(string libraryAlias, bool hasFolderColumn = true) =>
        hasFolderColumn
            ? $"COALESCE({libraryAlias}.IsFolder,0)=0 AND COALESCE({libraryAlias}.LibraryType,'Standard')<>'Folder'"
            : $"COALESCE({libraryAlias}.LibraryType,'Standard')<>'Folder'";

    public static string StandardMovie(string movieAlias) => StandardMovie(movieAlias, false);
    public static string StandardMovie(string movieAlias, bool excludeFolderLibraries) =>
        $"EXISTS(SELECT 1 FROM MediaFiles hf JOIN Libraries hl ON hl.Id=hf.LibraryId AND hl.IsEnabled=1 AND hl.LibraryType='Standard'{(excludeFolderLibraries ? " AND COALESCE(hl.IsFolder,0)=0" : "")} WHERE hf.MovieId={movieAlias}.Id AND hf.IsPrimary=1 AND hf.MediaType='Video' AND COALESCE(hf.ExistsState,'')<>'Missing')";

    public static string LocalMovie(string movieAlias) => LocalMovie(movieAlias, false, false);
    public static string LocalMovie(string movieAlias, bool excludeFolderLibraries) => LocalMovie(movieAlias, excludeFolderLibraries, false);
    public static string LocalMovie(string movieAlias, bool excludeFolderLibraries, bool excludeReadOnlySidecar) =>
        $"EXISTS(SELECT 1 FROM MediaFiles hf JOIN Libraries hl ON hl.Id=hf.LibraryId AND hl.IsEnabled=1 AND hl.LibraryType='Local'{(excludeFolderLibraries ? " AND COALESCE(hl.IsFolder,0)=0" : "")}{(excludeReadOnlySidecar ? " AND COALESCE(hl.IsReadOnlySidecar,0)=0" : "")} WHERE hf.MovieId={movieAlias}.Id AND hf.IsPrimary=1 AND hf.MediaType='Video' AND COALESCE(hf.ExistsState,'')<>'Missing')";

    public static string LocalOrFolderOnlyMovie(string movieAlias, bool hasFolderColumn = true)
    {
        string localOrFolderLib = hasFolderColumn
            ? "(hl.LibraryType IN ('Local','Folder') OR COALESCE(hl.IsFolder,0)=1)"
            : "hl.LibraryType IN ('Local','Folder')";
        return $"(EXISTS(SELECT 1 FROM MediaFiles hf JOIN Libraries hl ON hl.Id=hf.LibraryId WHERE hf.MovieId={movieAlias}.Id AND hf.IsPrimary=1 AND hf.MediaType='Video' AND COALESCE(hf.ExistsState,'')<>'Missing' AND {localOrFolderLib}) AND NOT ({StandardMovie(movieAlias, hasFolderColumn)}))";
    }

    public static string LocalVisualPhysical(string movieAlias, bool allowNetworkAccess = true) =>
        $"EXISTS(SELECT 1 FROM Images hi WHERE hi.MovieId={movieAlias}.Id AND hi.ImageType IN ('Screenshot','GeneratedCard','Poster','Fanart','BigPic','Thumbnail') AND {(allowNetworkAccess ? "lmm_file_exists" : "lmm_file_exists_local")}(hi.FilePath)=1)";

    public static string UnassignedMovie(string movieAlias) =>
        $"EXISTS(SELECT 1 FROM MediaFiles hf WHERE hf.MovieId={movieAlias}.Id AND hf.LibraryId IS NULL AND hf.IsPrimary=1 AND hf.MediaType='Video' AND COALESCE(hf.ExistsState,'')<>'Missing')";

    public static string Number(string movieAlias) =>
        $"trim(COALESCE({movieAlias}.Code,''))<>'' AND trim(COALESCE({movieAlias}.Code,''))=upper(trim(COALESCE({movieAlias}.Code,'')))";

    public static string Title(string movieAlias) => $"trim(COALESCE({movieAlias}.Title,''))<>''";
    public static string ReleaseDate(string movieAlias) => $"trim(COALESCE({movieAlias}.ReleaseDate,''))<>''";
    public static string Description(string movieAlias) => $"trim(COALESCE({movieAlias}.Description,''))<>''";
    public static string Duration(string movieAlias) =>
        $"(COALESCE({movieAlias}.DurationSeconds,0)>0 OR EXISTS(SELECT 1 FROM MediaFiles hmf WHERE hmf.MovieId={movieAlias}.Id AND hmf.MediaType='Video' AND COALESCE(hmf.ExistsState,'')<>'Missing' AND COALESCE(hmf.DurationSeconds,0)>0))";
    public static string NfoDatabase(string movieAlias, bool hasNfoDocuments = false) => NfoPredicate(
        movieAlias, hasNfoDocuments, path => $"trim(COALESCE({path},''))<>''");

    public static string NfoValidPath(string movieAlias, bool hasNfoDocuments = false) => NfoPredicate(
        movieAlias, hasNfoDocuments, path => $"lmm_nfo_path_valid({path})=1");

    public static string NfoPhysical(string movieAlias, bool hasNfoDocuments = false, bool allowNetworkAccess = true) => NfoPredicate(
        movieAlias, hasNfoDocuments, path => $"{(allowNetworkAccess ? "lmm_nfo_exists" : "lmm_nfo_exists_local")}({path})=1");

    public static string Actors(string movieAlias) =>
        $"EXISTS(SELECT 1 FROM MovieActors hma JOIN Actors ha ON ha.Id=hma.ActorId AND trim(COALESCE(ha.Name,''))<>'' WHERE hma.MovieId={movieAlias}.Id)";

    public static string Studios(string movieAlias) =>
        $"EXISTS(SELECT 1 FROM MovieStudios hms JOIN Studios hs ON hs.Id=hms.StudioId AND trim(COALESCE(hs.Name,''))<>'' WHERE hms.MovieId={movieAlias}.Id)";

    public static string ProviderTags(string movieAlias) =>
        $"EXISTS(SELECT 1 FROM MovieGenres hmg JOIN Genres hg ON hg.Id=hmg.GenreId AND trim(COALESCE(hg.Name,''))<>'' WHERE hmg.MovieId={movieAlias}.Id)";

    public static string UserTags(string movieAlias) =>
        $"EXISTS(SELECT 1 FROM MovieTags hmt JOIN Tags ht ON ht.Id=hmt.TagId AND trim(COALESCE(ht.Name,''))<>'' WHERE hmt.MovieId={movieAlias}.Id)";

    public static string Directors(string movieAlias, bool hasDirectors) => hasDirectors
        ? $"EXISTS(SELECT 1 FROM MovieDirectors hmd JOIN Directors hd ON hd.Id=hmd.DirectorId AND trim(COALESCE(hd.Name,''))<>'' WHERE hmd.MovieId={movieAlias}.Id)"
        : "0=1";

    public static string Series(string movieAlias) =>
        $"EXISTS(SELECT 1 FROM MovieSeries hmsr JOIN Series hsr ON hsr.Id=hmsr.SeriesId AND trim(COALESCE(hsr.Name,''))<>'' WHERE hmsr.MovieId={movieAlias}.Id)";

    public static string ImageDatabase(string movieAlias, string type) =>
        $"EXISTS(SELECT 1 FROM Images hi WHERE hi.MovieId={movieAlias}.Id AND {ImageTypePredicate("hi", type)})";

    public static string ImagePhysical(string movieAlias, string type, bool allowNetworkAccess = true) =>
        $"EXISTS(SELECT 1 FROM Images hi WHERE hi.MovieId={movieAlias}.Id AND {ImageTypePredicate("hi", type)} AND {(allowNetworkAccess ? "lmm_file_exists" : "lmm_file_exists_local")}(hi.FilePath)=1)";

    public static string CoverBackgroundPhysical(string movieAlias, bool allowNetworkAccess = true) =>
        $"({ImagePhysical(movieAlias, "Fanart", allowNetworkAccess)} OR {ImagePhysical(movieAlias, "Thumbnail", allowNetworkAccess)})";

    public static string Complete(string movieAlias, bool hasNfoDocuments = false, bool allowNetworkAccess = true) =>
        Complete(movieAlias, MetadataHealthRules.DefaultEnabledFields, hasNfoDocuments, true, allowNetworkAccess);

    public static string Complete(
        string movieAlias,
        IReadOnlyCollection<string>? enabledFields,
        bool hasNfoDocuments = false,
        bool hasDirectors = true,
        bool allowNetworkAccess = true)
    {
        IReadOnlyList<string> normalized = MetadataHealthRules.NormalizeEnabledFields(enabledFields);
        if (normalized.Count == 0) return "1=1";
        return string.Join(" AND ", normalized.Select(key =>
            $"({MetadataHealthRules.SqlConditionForField(movieAlias, key, hasDirectors, hasNfoDocuments, allowNetworkAccess)})"));
    }

    public static void RegisterFileFunctions(SqliteConnection connection)
    {
        connection.CreateFunction("lmm_file_exists", (string? path) => FileExists(path) ? 1L : 0L);
        connection.CreateFunction("lmm_file_exists_local", (string? path) => FileExistsWithoutNetworkAccess(path) ? 1L : 0L);
        connection.CreateFunction("lmm_nfo_path_valid", (string? path) => ValidNfoPath(path) ? 1L : 0L);
        connection.CreateFunction("lmm_nfo_exists", (string? path) => ValidNfoPath(path) && FileExists(path) ? 1L : 0L);
        connection.CreateFunction("lmm_nfo_exists_local", (string? path) => ValidNfoPath(path) && FileExistsWithoutNetworkAccess(path) ? 1L : 0L);
    }

    public static void RegisterMemoizedFileFunctions(SqliteConnection connection, bool enableDirectorySnapshot = true)
    {
        var fileExistsMemo = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var localFileExistsMemo = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var nfoExistsMemo = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var localNfoExistsMemo = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        // Adaptive per-connection directory entry index: on the 2nd lookup in the same
        // directory, snapshot its file names with one readdir so scanning thousands of
        // flat NAS image/NFO paths becomes O(1) in memory with zero cross-request staleness.
        // Disabled on interactive page reads so a single page turn never scans huge flat NAS directories.
        var dirHits = enableDirectorySnapshot ? new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase) : null;
        var dirEntries = enableDirectorySnapshot ? new ConcurrentDictionary<string, HashSet<string>?>(StringComparer.OrdinalIgnoreCase) : null;
        var perMovieDirFiles = new ConcurrentDictionary<string, IReadOnlyList<string>?>(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        IReadOnlyList<string>? GetPerMovieDirFiles(string dir) => perMovieDirFiles.GetOrAdd(dir, static d => {
            try {
                if (!Directory.Exists(d)) return null;
                return Directory.EnumerateFiles(d, "*", SearchOption.TopDirectoryOnly).ToArray();
            } catch { return null; }
        });
        bool CheckWithDirectoryCache(string path, bool localOnly)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            if (localOnly && RequiresNetworkAccess(path)) return false;
            if (enableDirectorySnapshot && dirHits is not null && dirEntries is not null) {
                string? dir = null;
                string? fileName = null;
                try {
                    dir = Path.GetDirectoryName(path);
                    fileName = Path.GetFileName(path);
                } catch { /* fall through */ }
                if (!string.IsNullOrEmpty(dir) && !string.IsNullOrEmpty(fileName) && (!localOnly || !RequiresNetworkAccess(dir))) {
                    if (dirEntries.TryGetValue(dir, out HashSet<string>? cached)) {
                        if (cached is not null && cached.Contains(fileName)) return true;
                        // Missing from snapshot: still check compatibility fallback (e.g. legacy /MediaStorage/ remap)
                        return localOnly
                            ? MediaStoragePathCompatibility.ExistsWithoutNetworkAccess(path, perMovieDirectoryFiles: GetPerMovieDirFiles)
                            : MediaStoragePathCompatibility.Exists(path, perMovieDirectoryFiles: GetPerMovieDirFiles);
                    }
                    if (dirHits.AddOrUpdate(dir, 1, static (_, c) => c + 1) >= 2) {
                        HashSet<string>? listing = dirEntries.GetOrAdd(dir, static d => {
                            try {
                                if (!Directory.Exists(d)) return null;
                                var set = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
                                foreach (string entry in Directory.EnumerateFiles(d)) set.Add(Path.GetFileName(entry));
                                return set;
                            } catch { return null; }
                        });
                        if (listing is not null && listing.Contains(fileName)) return true;
                    }
                }
            }
            return localOnly
                ? MediaStoragePathCompatibility.ExistsWithoutNetworkAccess(path, perMovieDirectoryFiles: GetPerMovieDirFiles)
                : MediaStoragePathCompatibility.Exists(path, perMovieDirectoryFiles: GetPerMovieDirFiles);
        }
        connection.CreateFunction("lmm_nfo_path_valid", (string? path) => ValidNfoPath(path) ? 1L : 0L);
        connection.CreateFunction("lmm_file_exists", (string? value) =>
            fileExistsMemo.GetOrAdd(value ?? string.Empty, path => CheckWithDirectoryCache(path, localOnly: false)) ? 1L : 0L);
        connection.CreateFunction("lmm_file_exists_local", (string? value) =>
            localFileExistsMemo.GetOrAdd(value ?? string.Empty, path => CheckWithDirectoryCache(path, localOnly: true)) ? 1L : 0L);
        connection.CreateFunction("lmm_nfo_exists", (string? value) =>
            nfoExistsMemo.GetOrAdd(value ?? string.Empty, path => ValidNfoPath(path) && CheckWithDirectoryCache(path, localOnly: false)) ? 1L : 0L);
        connection.CreateFunction("lmm_nfo_exists_local", (string? value) =>
            localNfoExistsMemo.GetOrAdd(value ?? string.Empty, path => ValidNfoPath(path) && CheckWithDirectoryCache(path, localOnly: true)) ? 1L : 0L);
    }

    public static bool FileExists(string? path)
    {
        return MediaStoragePathCompatibility.Exists(path);
    }

    public static bool FileExistsWithoutNetworkAccess(string? path) =>
        MediaStoragePathCompatibility.ExistsWithoutNetworkAccess(path);

    public static bool RequiresNetworkAccess(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try {
            string fullPath = Path.GetFullPath(path);
            if (fullPath.StartsWith("\\\\", StringComparison.Ordinal)) return true;
            string? root = Path.GetPathRoot(fullPath);
            return !string.IsNullOrWhiteSpace(root) && NetworkRoots.GetOrAdd(root, static value => {
                try { return new DriveInfo(value).DriveType == DriveType.Network; }
                catch (Exception) { return false; }
            });
        } catch (Exception) { return false; }
    }

    public static bool ValidNfoPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try { return Path.IsPathFullyQualified(path) && Path.GetExtension(path).Equals(".nfo", StringComparison.OrdinalIgnoreCase); }
        catch (Exception) { return false; }
    }

    private static string ImageTypePredicate(string alias, string type) => type switch
    {
        "Fanart" => $"{alias}.ImageType IN ('Fanart','BigPic','Thumbnail')",
        "Preview" => $"{alias}.ImageType IN ('Preview','ExtraPic')",
        "Screenshot" => $"{alias}.ImageType='Screenshot'",
        _ => $"({alias}.ImageType='Poster' OR ({alias}.ImageType='GeneratedCard' AND COALESCE({alias}.SourceProvider,'') IN ('ManualDisplay','ManualCrop','LocalReplace')))",
    };

    private static string NfoPredicate(string movieAlias, bool hasNfoDocuments, Func<string, string> predicate)
    {
        string moviePath = predicate($"{movieAlias}.NfoPath");
        return hasNfoDocuments
            ? $"({moviePath} OR EXISTS(SELECT 1 FROM NfoDocuments hnd WHERE hnd.MovieId={movieAlias}.Id AND {predicate("hnd.FilePath")}))"
            : moviePath;
    }
}

public static class MetadataHealthReader
{
    private const int AnalysisSteps = 7;

    public static Task<MetadataHealthSummary> ReadAsync(
        string databasePath,
        MediaStorageSettingsDto storage,
        IProgress<(string Stage, int Completed, int Total)>? progress = null,
        CancellationToken cancellationToken = default,
        bool includeStorageInventory = true) =>
        ReadWithInventoryAsync(databasePath, storage, progress, cancellationToken, includeStorageInventory, null);

    internal static async Task<MetadataHealthSummary> ReadWithInventoryAsync(
        string databasePath,
        MediaStorageSettingsDto storage,
        IProgress<(string Stage, int Completed, int Total)>? progress,
        CancellationToken cancellationToken,
        bool includeStorageInventory,
        MetadataStorageInventory? storageInventory)
    {
        Stopwatch timer = Stopwatch.StartNew();
        int completedSteps = 0;
        void Report(string stage) => progress?.Report((stage, ++completedSteps, AnalysisSteps));

        long all, standard, local, unassigned;
        List<MovieHealthState> states;
        List<NfoRecord> nfoRecords;
        List<ImageRecord> imageRecords;
        Dictionary<string, HashSet<string>> registered;
        IReadOnlyList<string> enabledFields;
        HashSet<long> ignoredMovieIds;
        bool hideRepeatedNoResult;
        long autoSuppressedCount;
        await using (var db = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            DefaultTimeout = 1,
        }.ToString())) {
            MetadataHealthDefinition.RegisterFileFunctions(db);
            await db.OpenAsync(cancellationToken);
            await SqlitePriority.ConfigureConnectionAsync(db, SqliteOpenMode.ReadOnly, cancellationToken);
            bool hasFolderColumn = await ColumnExistsAsync(db, "Libraries", "IsFolder", cancellationToken);
            enabledFields = await MetadataHealthRules.ReadEnabledFieldsAsync(db, cancellationToken);
            hideRepeatedNoResult = await MetadataHealthRules.ReadHideRepeatedNoResultAsync(db, cancellationToken);
            HashSet<long> manualIgnored = await MetadataHealthRules.ReadManualIgnoredMovieIdsAsync(db, cancellationToken);
            HashSet<long> autoSuppressed = await MetadataHealthRules.ReadAutoSuppressedMovieIdsAsync(db, cancellationToken);
            autoSuppressedCount = autoSuppressed.Count;
            ignoredMovieIds = new HashSet<long>(manualIgnored);
            if (hideRepeatedNoResult) ignoredMovieIds.UnionWith(autoSuppressed);

            all = await ScalarAsync(db, $"SELECT COUNT(*) FROM Movies m WHERE {MetadataHealthDefinition.ActiveMovie("m", hasFolderColumn)}", cancellationToken);
            standard = await ScalarAsync(db, $"SELECT COUNT(*) FROM Movies m WHERE {MetadataHealthDefinition.StandardMovie("m", hasFolderColumn)}", cancellationToken);
            local = await ScalarAsync(db, $"SELECT COUNT(*) FROM Movies m WHERE {MetadataHealthDefinition.LocalMovie("m", hasFolderColumn)}", cancellationToken);
            unassigned = await ScalarAsync(db, $"SELECT COUNT(*) FROM Movies m WHERE {MetadataHealthDefinition.UnassignedMovie("m")}", cancellationToken);
            Report("读取统计范围");

            bool hasDirectors = await TableExistsAsync(db, "Directors", cancellationToken)
                && await TableExistsAsync(db, "MovieDirectors", cancellationToken);
            bool hasNfoDocuments = await TableExistsAsync(db, "NfoDocuments", cancellationToken);
            states = await ReadMovieStatesAsync(db, hasDirectors, hasNfoDocuments, hasFolderColumn, cancellationToken);
            nfoRecords = await ReadNfoPathsAsync(db, hasNfoDocuments, hasFolderColumn, cancellationToken);
            Report("分析字段覆盖");

            imageRecords = await ReadImageRecordsAsync(db, hasFolderColumn, cancellationToken);
            Report("读取图片记录");

            registered = includeStorageInventory
                ? await ReadRegisteredPathsAsync(db, cancellationToken)
                : ResourceDictionary();
            Report("读取资源登记");
        }

        Dictionary<long, MovieHealthState> statesById = states.ToDictionary(state => state.Id);
        var missingImageRecords = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, long> unregistered;
        bool storageInventoryUnavailable = false;
        if (includeStorageInventory) {
            MetadataStorageInventory storageFiles = storageInventory ?? await Task.Run(
                () => EnumerateStorageFiles(storage, cancellationToken), cancellationToken);
            storageInventoryUnavailable = storageFiles.Unavailable;
            Report("扫描媒体存储");
            if (storageFiles.Unavailable) {
                foreach (ImageRecord image in imageRecords)
                    if (statesById.TryGetValue(image.MovieId, out MovieHealthState? state)) {
                        if (image.IsManualWallDisplay) state.MarkManualWallPosterPhysical();
                        else state.AddImage(image.Type, true);
                    }
                foreach (NfoRecord nfoItem in nfoRecords)
                    if (MetadataHealthDefinition.ValidNfoPath(nfoItem.Path) && statesById.TryGetValue(nfoItem.MovieId, out MovieHealthState? state))
                        state.MarkNfoPhysical();
                unregistered = ResourceDictionary().ToDictionary(item => item.Key, _ => 0L, StringComparer.OrdinalIgnoreCase);
            } else {
                Dictionary<string, bool> existsMap = await Task.Run(
                    () => ResolvePathsBatch(storageFiles, storage.RootPath, imageRecords, nfoRecords, cancellationToken),
                    cancellationToken);
                foreach (ImageRecord image in imageRecords) {
                    bool exists = !string.IsNullOrWhiteSpace(image.Path) && existsMap.GetValueOrDefault(image.Path);
                    if (image.IsManualWallDisplay) {
                        if (exists && statesById.TryGetValue(image.MovieId, out MovieHealthState? wallState))
                            wallState.MarkManualWallPosterPhysical();
                        continue;
                    }
                    if (statesById.TryGetValue(image.MovieId, out MovieHealthState? state))
                        state.AddImage(image.Type, exists);
                    if (!exists)
                        missingImageRecords[image.Type] = missingImageRecords.GetValueOrDefault(image.Type) + 1;
                }
                foreach (NfoRecord nfoItem in nfoRecords) {
                    if (MetadataHealthDefinition.ValidNfoPath(nfoItem.Path)
                        && existsMap.GetValueOrDefault(nfoItem.Path)
                        && statesById.TryGetValue(nfoItem.MovieId, out MovieHealthState? state))
                        state.MarkNfoPhysical();
                }
                unregistered = storageFiles.Files.ToDictionary(
                    item => item.Key,
                    item => item.Value.LongCount(path => !registered.TryGetValue(item.Key, out HashSet<string>? paths) || !paths.Contains(path)),
                    StringComparer.OrdinalIgnoreCase);
            }
        } else {
            Report("跳过网络盘完整盘点");
            var uniquePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ImageRecord image in imageRecords)
                if (!string.IsNullOrWhiteSpace(image.Path)) uniquePaths.Add(image.Path);
            foreach (NfoRecord nfoItem in nfoRecords)
                if (MetadataHealthDefinition.ValidNfoPath(nfoItem.Path)) uniquePaths.Add(nfoItem.Path);
            var localExists = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            Parallel.ForEach(uniquePaths, new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = 8 }, path => {
                localExists[path] = MetadataHealthDefinition.FileExistsWithoutNetworkAccess(path);
            });
            foreach (ImageRecord image in imageRecords) {
                bool exists = !string.IsNullOrWhiteSpace(image.Path) && localExists.GetValueOrDefault(image.Path);
                if (image.IsManualWallDisplay) {
                    if (exists && statesById.TryGetValue(image.MovieId, out MovieHealthState? wallState))
                        wallState.MarkManualWallPosterPhysical();
                    continue;
                }
                if (statesById.TryGetValue(image.MovieId, out MovieHealthState? state))
                    state.AddImage(image.Type, exists);
            }
            foreach (NfoRecord nfoItem in nfoRecords) {
                if (MetadataHealthDefinition.ValidNfoPath(nfoItem.Path)
                    && localExists.GetValueOrDefault(nfoItem.Path)
                    && statesById.TryGetValue(nfoItem.MovieId, out MovieHealthState? state))
                    state.MarkNfoPhysical();
            }
            unregistered = ResourceDictionary().ToDictionary(item => item.Key, _ => 0L, StringComparer.OrdinalIgnoreCase);
        }
        Report("验证资源实体");

        long Count(Func<MovieHealthState, bool> predicate) => states.LongCount(predicate);
        MetadataResourceCoverage Resource(string type, Func<MovieHealthState, bool> database, Func<MovieHealthState, bool> physical) => new(
            Count(database), Count(physical), missingImageRecords.GetValueOrDefault(type), unregistered.GetValueOrDefault(type));

        MetadataResourceCoverage poster = Resource("Poster", state => state.PosterDatabase, state => state.PosterPhysical);
        MetadataResourceCoverage fanart = Resource("Fanart", state => state.FanartDatabase, state => state.FanartPhysical);
        MetadataResourceCoverage preview = Resource("Preview", state => state.PreviewDatabase, state => state.PreviewPhysical);
        MetadataResourceCoverage screenshot = Resource("Screenshot", state => state.ScreenshotDatabase, state => state.ScreenshotPhysical);
        long missingNfoRecords = Count(state => state.NfoDatabase && !state.NfoPhysical);
        var nfo = new MetadataNfoCoverage(Count(state => state.NfoDatabase), Count(state => state.NfoValidPath),
            Count(state => state.NfoPhysical), missingNfoRecords, unregistered.GetValueOrDefault("NFO"));

        var enabledSet = new HashSet<string>(enabledFields, StringComparer.OrdinalIgnoreCase);
        long complete = Count(state => ignoredMovieIds.Contains(state.Id) || state.IsComplete(enabledSet));
        long actorMovies = Count(state => state.Actors);
        long providerTagMovies = Count(state => state.ProviderTags);
        long userTagMovies = Count(state => state.UserTags);
            var coverage = new MetadataHealthCoverage(
            Count(state => state.Number), Count(state => state.Title), Count(state => state.ReleaseDate), Count(state => state.Studios),
            actorMovies, providerTagMovies, userTagMovies, poster, fanart, preview, screenshot, nfo,
            Count(state => !state.PosterPhysical || !state.FanartPhysical),
            missingImageRecords.Values.Sum() + missingNfoRecords,
            unregistered.Values.Sum(),
            includeStorageInventory && !storageInventoryUnavailable);
        var fields = new List<MetadataHealthField> {
            new("code", standard - coverage.StandardNumberMovies, enabledSet.Contains("code")),
            new("title", standard - coverage.TitleMovies, enabledSet.Contains("title")),
            new("releaseDate", standard - coverage.ReleaseDateMovies, enabledSet.Contains("releaseDate")),
            new("studio", standard - coverage.StudioMovies, enabledSet.Contains("studio")),
            new("actors", standard - coverage.ActorMovies, enabledSet.Contains("actors")),
            new("officialTags", standard - coverage.ProviderTagMovies, enabledSet.Contains("officialTags")),
            new("poster", standard - coverage.Poster.PhysicalMovies, enabledSet.Contains("poster")),
            new("fanart", standard - coverage.Fanart.PhysicalMovies, enabledSet.Contains("fanart")),
            new("nfo", standard - coverage.Nfo.PhysicalMovies, enabledSet.Contains("nfo")),
            new("userTags", standard - coverage.UserTagMovies, enabledSet.Contains("userTags")),
            new("description", standard - Count(state => state.Description), enabledSet.Contains("description")),
            new("duration", standard - Count(state => state.Duration), enabledSet.Contains("duration")),
            new("director", standard - Count(state => state.Directors), enabledSet.Contains("director")),
            new("series", standard - Count(state => state.Series), enabledSet.Contains("series")),
            new("preview", standard - coverage.Preview.PhysicalMovies, enabledSet.Contains("preview")),
            new("screenshot", standard - coverage.Screenshot.PhysicalMovies, enabledSet.Contains("screenshot")),
        };
        Report("完成统计");
        timer.Stop();
        return new(standard, complete, Math.Max(0, standard - complete), standard == 0 ? 100 : complete * 100d / standard,
            fields, timer.ElapsedMilliseconds, DateTimeOffset.UtcNow.ToString("O"), new(all, standard, local, unassigned), coverage,
            MetadataHealthRules.LabelsFor(enabledFields), enabledFields, hideRepeatedNoResult, autoSuppressedCount);
    }

    private static async Task<List<MovieHealthState>> ReadMovieStatesAsync(
        SqliteConnection db,
        bool hasDirectors,
        bool hasNfoDocuments,
        bool hasFolderColumn,
        CancellationToken token)
    {
        await using SqliteCommand command = db.CreateCommand();
        command.CommandText = $"""
            SELECT m.Id,
                CASE WHEN {MetadataHealthDefinition.Number("m")} THEN 1 ELSE 0 END,
                CASE WHEN {MetadataHealthDefinition.Title("m")} THEN 1 ELSE 0 END,
                CASE WHEN {MetadataHealthDefinition.ReleaseDate("m")} THEN 1 ELSE 0 END,
                CASE WHEN {MetadataHealthDefinition.Studios("m")} THEN 1 ELSE 0 END,
                CASE WHEN {MetadataHealthDefinition.Actors("m")} THEN 1 ELSE 0 END,
                CASE WHEN {MetadataHealthDefinition.ProviderTags("m")} THEN 1 ELSE 0 END,
                CASE WHEN {MetadataHealthDefinition.UserTags("m")} THEN 1 ELSE 0 END,
                CASE WHEN {MetadataHealthDefinition.NfoDatabase("m", hasNfoDocuments)} THEN 1 ELSE 0 END,
                CASE WHEN {MetadataHealthDefinition.NfoValidPath("m", hasNfoDocuments)} THEN 1 ELSE 0 END,
                CASE WHEN {MetadataHealthDefinition.Description("m")} THEN 1 ELSE 0 END,
                CASE WHEN {MetadataHealthDefinition.Duration("m")} THEN 1 ELSE 0 END,
                CASE WHEN {MetadataHealthDefinition.Directors("m", hasDirectors)} THEN 1 ELSE 0 END,
                CASE WHEN {MetadataHealthDefinition.Series("m")} THEN 1 ELSE 0 END
              FROM Movies m
             WHERE {MetadataHealthDefinition.StandardMovie("m", hasFolderColumn)}
            """;
        var result = new List<MovieHealthState>();
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) {
            token.ThrowIfCancellationRequested();
            bool B(int index) => reader.GetInt64(index) == 1;
            result.Add(new(reader.GetInt64(0), B(1), B(2), B(3), B(4), B(5), B(6), B(7),
                B(8), B(9), false, B(10), B(11), B(12), B(13)));
        }
        return result;
    }

    private static async Task<List<NfoRecord>> ReadNfoPathsAsync(
        SqliteConnection db,
        bool hasNfoDocuments,
        bool hasFolderColumn,
        CancellationToken token)
    {
        var result = new List<NfoRecord>();
        await using (SqliteCommand command = db.CreateCommand()) {
            command.CommandText = $"""
                SELECT m.Id, m.NfoPath
                  FROM Movies m
                 WHERE {MetadataHealthDefinition.StandardMovie("m", hasFolderColumn)}
                   AND trim(COALESCE(m.NfoPath,''))<>''
                """;
            await using SqliteDataReader reader = await command.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token)) result.Add(new(reader.GetInt64(0), reader.GetString(1)));
        }
        if (hasNfoDocuments) {
            await using SqliteCommand command = db.CreateCommand();
            command.CommandText = $"""
                SELECT d.MovieId, d.FilePath
                  FROM NfoDocuments d JOIN Movies m ON m.Id=d.MovieId
                 WHERE {MetadataHealthDefinition.StandardMovie("m", hasFolderColumn)}
                   AND trim(COALESCE(d.FilePath,''))<>''
                """;
            await using SqliteDataReader reader = await command.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token)) result.Add(new(reader.GetInt64(0), reader.GetString(1)));
        }
        return result;
    }

    private static async Task<List<ImageRecord>> ReadImageRecordsAsync(SqliteConnection db, bool hasFolderColumn, CancellationToken token)
    {
        await using SqliteCommand command = db.CreateCommand();
        command.CommandText = $"""
            SELECT i.MovieId,i.ImageType,i.FilePath,COALESCE(i.SourceProvider,'')
              FROM Images i JOIN Movies m ON m.Id=i.MovieId
             WHERE {MetadataHealthDefinition.StandardMovie("m", hasFolderColumn)}
               AND i.ImageType IN ('Poster','Fanart','BigPic','Thumbnail','Preview','ExtraPic','Screenshot','GeneratedCard')
            """;
        var result = new List<ImageRecord>();
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) {
            string rawType = reader.GetString(1);
            string sourceProvider = reader.GetString(3);
            if (string.Equals(rawType, "GeneratedCard", StringComparison.OrdinalIgnoreCase)) {
                if (!string.Equals(sourceProvider, "ManualDisplay", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(sourceProvider, "ManualCrop", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(sourceProvider, "LocalReplace", StringComparison.OrdinalIgnoreCase))
                    continue;
                result.Add(new(reader.GetInt64(0), "Poster", reader.IsDBNull(2) ? null : reader.GetString(2), true));
                continue;
            }
            string type = MediaStoragePathResolver.NormalizeResourceType(rawType);
            result.Add(new(reader.GetInt64(0), type, reader.IsDBNull(2) ? null : reader.GetString(2), false));
        }
        return result;
    }

    private static async Task<Dictionary<string, HashSet<string>>> ReadRegisteredPathsAsync(SqliteConnection db, CancellationToken token)
    {
        var result = ResourceDictionary();
        await using (SqliteCommand images = db.CreateCommand()) {
            images.CommandText = "SELECT ImageType,FilePath FROM Images WHERE FilePath IS NOT NULL AND ImageType IN ('Poster','Fanart','BigPic','Thumbnail','Preview','ExtraPic','Screenshot')";
            await using SqliteDataReader reader = await images.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token)) {
                string type = MediaStoragePathResolver.NormalizeResourceType(reader.GetString(0));
                if (TryNormalizePath(reader.GetString(1), out string? path)) result[type].Add(path);
            }
        }
        await using (SqliteCommand nfo = db.CreateCommand()) {
            nfo.CommandText = "SELECT NfoPath FROM Movies WHERE trim(COALESCE(NfoPath,''))<>''";
            await using SqliteDataReader reader = await nfo.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token)) if (TryNormalizePath(reader.GetString(0), out string? path)) result["NFO"].Add(path);
        }
        if (await TableExistsAsync(db, "NfoDocuments", token)) await using (SqliteCommand documents = db.CreateCommand()) {
            documents.CommandText = "SELECT FilePath FROM NfoDocuments WHERE trim(COALESCE(FilePath,''))<>''";
            await using SqliteDataReader reader = await documents.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token)) if (TryNormalizePath(reader.GetString(0), out string? path)) result["NFO"].Add(path);
        }
        return result;
    }

    private static Dictionary<string, bool> ResolvePathsBatch(
        MetadataStorageInventory storageFiles,
        string storageRoot,
        IReadOnlyList<ImageRecord> imageRecords,
        IReadOnlyList<NfoRecord> nfoRecords,
        CancellationToken token)
    {
        var resolved = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var externalPaths = new List<string>();
        void Consider(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || resolved.ContainsKey(path)) return;
            (bool found, bool needsExternal) = storageFiles.ResolveFast(path);
            if (found || !needsExternal) resolved[path] = found;
            else {
                resolved[path] = false;
                externalPaths.Add(path);
            }
        }
        foreach (ImageRecord image in imageRecords) Consider(image.Path);
        foreach (NfoRecord nfoItem in nfoRecords)
            if (MetadataHealthDefinition.ValidNfoPath(nfoItem.Path)) Consider(nfoItem.Path);
        if (externalPaths.Count == 0) return resolved;

        // Group external paths by parent directory so each unique external directory
        // is read at most once with bounded parallelism instead of sequential stat().
        var byDir = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var directFallback = new List<string>();
        foreach (string path in externalPaths) {
            try {
                string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
                if (!string.IsNullOrWhiteSpace(dir)) {
                    if (!byDir.TryGetValue(dir, out List<string>? list)) byDir[dir] = list = [];
                    list.Add(path);
                } else directFallback.Add(path);
            } catch { directFallback.Add(path); }
        }
        var externalResults = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        Parallel.ForEach(byDir, new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = 4 }, pair => {
            HashSet<string>? dirEntries = null;
            try {
                if (Directory.Exists(pair.Key))
                    dirEntries = Directory.EnumerateFiles(pair.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            } catch { dirEntries = null; }
            foreach (string rawPath in pair.Value) {
                bool exists = false;
                if (dirEntries is not null) {
                    try { exists = dirEntries.Contains(Path.GetFullPath(rawPath)); }
                    catch { exists = false; }
                }
                if (!exists && rawPath.Replace('\\', '/').Contains("/MediaStorage/", StringComparison.OrdinalIgnoreCase))
                    exists = MediaStoragePathCompatibility.Exists(rawPath, storageRoot);
                externalResults[rawPath] = exists;
            }
        });
        foreach (string rawPath in directFallback)
            externalResults[rawPath] = MediaStoragePathCompatibility.Exists(rawPath, storageRoot);
        foreach (var pair in externalResults) resolved[pair.Key] = pair.Value;
        return resolved;
    }

    private static readonly HashSet<string> SkippedDirectoryNames = new(StringComparer.OrdinalIgnoreCase) {
        ".lmm-cache", ".lmm-temp", "Actresses", "@eaDir", "#recycle", ".Trash", ".Trash-1000", "System Volume Information", "$RECYCLE.BIN",
    };

    private static bool ShouldSkipDirectoryName(string name) =>
        SkippedDirectoryNames.Contains(name)
        || name.StartsWith(".lmm-delete", StringComparison.OrdinalIgnoreCase);

    private static MetadataStorageInventory EnumerateStorageFiles(MediaStorageSettingsDto storage, CancellationToken token)
    {
        Dictionary<string, HashSet<string>> result = ResourceDictionary();
        string storageRoot;
        try { storageRoot = Path.GetFullPath(storage.RootPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
        catch (Exception) { storageRoot = string.Empty; }
        var resources = new[] {
            ("Poster", storage.PostersDirectory), ("Fanart", storage.FanartDirectory), ("Preview", storage.PreviewsDirectory),
            ("Screenshot", storage.ScreenshotsDirectory), ("NFO", storage.NfoDirectory),
        };
        int unavailableFlag = MetadataHealthDefinition.RequiresNetworkAccess(storageRoot) && !CanReadDirectory(storageRoot) ? 1 : 0;

        var configuredRoots = new List<(string Type, string FullPath, bool UnderStorageRoot)>();
        foreach ((string type, string directory) in resources) {
            if (string.IsNullOrWhiteSpace(directory)) continue;
            try {
                string full = Path.GetFullPath(Path.Combine(storage.RootPath, directory))
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                bool underRoot = !string.IsNullOrWhiteSpace(storageRoot)
                    && (full.Equals(storageRoot, StringComparison.OrdinalIgnoreCase)
                        || full.StartsWith(storageRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
                if (!underRoot && MetadataHealthDefinition.RequiresNetworkAccess(full) && !CanReadDirectory(full))
                    Interlocked.Exchange(ref unavailableFlag, 1);
                configuredRoots.Add((type, full, underRoot));
            } catch (Exception) { }
        }

        // Single-pass enumeration of storageRoot (skipping cache/temp/Actresses) plus any
        // external configured subdirectory outside storageRoot.
        var walkRoots = new List<string>();
        if (!string.IsNullOrWhiteSpace(storageRoot) && Directory.Exists(storageRoot))
            walkRoots.Add(storageRoot);
        foreach (var configured in configuredRoots)
            if (!configured.UnderStorageRoot && Directory.Exists(configured.FullPath)
                && !walkRoots.Contains(configured.FullPath, StringComparer.OrdinalIgnoreCase))
                walkRoots.Add(configured.FullPath);

        var allDiscovered = new ConcurrentBag<string>();
        foreach (string walkRoot in walkRoots) {
            string[] topFiles;
            string[] topDirs;
            try {
                topFiles = Directory.GetFiles(walkRoot);
                topDirs = Directory.GetDirectories(walkRoot);
            } catch (Exception) { continue; }
            foreach (string file in topFiles) allDiscovered.Add(file);
            var filteredDirs = topDirs.Where(dir => !ShouldSkipDirectoryName(Path.GetFileName(dir))).ToArray();
            Parallel.ForEach(filteredDirs, new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = 4 }, dir => {
                foreach (string file in EnumerateFilesSafe(dir, token)) allDiscovered.Add(file);
            });
        }

        var allNormalized = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in allDiscovered) {
            if (!TryNormalizePath(file, out string path)) continue;
            allNormalized.Add(path);
            foreach (var configured in configuredRoots) {
                if (path.StartsWith(configured.FullPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) {
                    result[configured.Type].Add(path);
                }
            }
            string? classified = MediaResourceTypes.ClassifyFile(path);
            if (classified is not null) result[classified].Add(path);
        }
        return new(storageRoot, result, allNormalized) { Unavailable = unavailableFlag != 0 };
    }

    private static bool CanReadDirectory(string path)
    {
        try {
            if (!Directory.Exists(path)) return false;
            _ = Directory.EnumerateFileSystemEntries(path).Take(1).ToArray();
            return true;
        } catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static IEnumerable<string> EnumerateFilesSafe(string root, CancellationToken token)
    {
        if (!Directory.Exists(root)) yield break;
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0) {
            token.ThrowIfCancellationRequested();
            string current = pending.Pop();
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(current); }
            catch (Exception) { continue; }
            foreach (string file in files) yield return file;
            IEnumerable<string> directories;
            try { directories = Directory.EnumerateDirectories(current); }
            catch (Exception) { continue; }
            foreach (string directory in directories) {
                string name = Path.GetFileName(directory);
                if (!ShouldSkipDirectoryName(name)) pending.Push(directory);
            }
        }
    }

    private static Dictionary<string, HashSet<string>> ResourceDictionary() =>
        MediaResourceTypes.Health.ToDictionary(type => type, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);

    private static bool TryNormalizePath(string? value, out string path)
    {
        try { path = string.IsNullOrWhiteSpace(value) ? string.Empty : Path.GetFullPath(value); return path.Length > 0; }
        catch (Exception) { path = string.Empty; return false; }
    }

    private static async Task<long> ScalarAsync(SqliteConnection db, string sql, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        await using SqliteCommand command = db.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync(token) ?? 0L);
    }

    private static Task<bool> ColumnExistsAsync(SqliteConnection db, string table, string column, CancellationToken token) =>
        SqlitePriority.ColumnExistsAsync(db, table, column, token);

    private static Task<bool> TableExistsAsync(SqliteConnection db, string table, CancellationToken token) =>
        SqlitePriority.TableExistsAsync(db, table, token);

    private sealed record ImageRecord(long MovieId, string Type, string? Path, bool IsManualWallDisplay = false);
    private sealed record NfoRecord(long MovieId, string Path);

    private sealed class MovieHealthState(long id, bool number, bool title, bool releaseDate, bool studios, bool actors,
        bool providerTags, bool userTags, bool nfoDatabase, bool nfoValidPath, bool nfoPhysical,
        bool description, bool duration, bool directors, bool series)
    {
        public long Id { get; } = id;
        public bool Number { get; } = number;
        public bool Title { get; } = title;
        public bool ReleaseDate { get; } = releaseDate;
        public bool Studios { get; } = studios;
        public bool Actors { get; } = actors;
        public bool ProviderTags { get; } = providerTags;
        public bool UserTags { get; } = userTags;
        public bool Description { get; } = description;
        public bool Duration { get; } = duration;
        public bool Directors { get; } = directors;
        public bool Series { get; } = series;
        public bool PosterDatabase { get; private set; }
        public bool PosterPhysical { get; private set; }
        public bool FanartDatabase { get; private set; }
        public bool FanartPhysical { get; private set; }
        public bool PreviewDatabase { get; private set; }
        public bool PreviewPhysical { get; private set; }
        public bool ScreenshotDatabase { get; private set; }
        public bool ScreenshotPhysical { get; private set; }
        public bool NfoDatabase { get; } = nfoDatabase;
        public bool NfoValidPath { get; } = nfoValidPath;
        public bool NfoPhysical { get; private set; } = nfoPhysical;
        public bool Complete => Number && Title && ReleaseDate && Studios && Actors && ProviderTags && PosterPhysical && FanartPhysical && NfoPhysical;

        public bool IsComplete(IReadOnlyCollection<string> enabledSet)
        {
            foreach (string key in enabledSet) {
                bool ok = key switch {
                    "code" => Number,
                    "title" => Title,
                    "releaseDate" => ReleaseDate,
                    "studio" => Studios,
                    "actors" => Actors,
                    "officialTags" => ProviderTags,
                    "poster" => PosterPhysical,
                    "fanart" => FanartPhysical,
                    "nfo" => NfoPhysical,
                    "director" => Directors,
                    "series" => Series,
                    "description" => Description,
                    "duration" => Duration,
                    "userTags" => UserTags,
                    "preview" => PreviewPhysical,
                    "screenshot" => ScreenshotPhysical,
                    _ => true,
                };
                if (!ok) return false;
            }
            return true;
        }

        public void MarkNfoPhysical() => NfoPhysical = true;
        public void MarkManualWallPosterPhysical() => PosterPhysical = true;

        public void AddImage(string type, bool physical)
        {
            switch (type) {
                case "Poster": PosterDatabase = true; PosterPhysical |= physical; break;
                case "Fanart": FanartDatabase = true; FanartPhysical |= physical; break;
                case "Thumbnail": FanartDatabase = true; FanartPhysical |= physical; break;
                case "Preview": PreviewDatabase = true; PreviewPhysical |= physical; break;
                case "Screenshot": ScreenshotDatabase = true; ScreenshotPhysical |= physical; break;
            }
        }

    }

}

internal sealed record MetadataStorageInventory(string RootPath, IReadOnlyDictionary<string, HashSet<string>> Files, HashSet<string>? DiscoveredFiles = null)
{
    public bool Unavailable { get; init; }
    private HashSet<string> AllFiles { get; } = DiscoveredFiles is { Count: > 0 }
        ? DiscoveredFiles
        : Files.Values.SelectMany(paths => paths).ToHashSet(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, List<string>> FilesByDirectory { get; } = BuildDirectoryIndex(
        DiscoveredFiles is { Count: > 0 } ? [DiscoveredFiles] : Files.Values);
    private readonly ConcurrentDictionary<string, bool> externalExistsMemo = new(StringComparer.OrdinalIgnoreCase);

    internal (bool Found, bool NeedsExternalCheck) ResolveFast(string? value) =>
        MediaStoragePathCompatibility.ResolveInInventory(value, RootPath, AllFiles, FilesByDirectory);

    public bool Exists(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        (bool found, bool needsExternal) = ResolveFast(value);
        if (found || !needsExternal) return found;
        return externalExistsMemo.GetOrAdd(value, path => MediaStoragePathCompatibility.Exists(path, RootPath));
    }

    private static Dictionary<string, List<string>> BuildDirectoryIndex(IEnumerable<HashSet<string>> buckets)
    {
        var index = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (HashSet<string> bucket in buckets) {
            foreach (string file in bucket) {
                if (!seen.Add(file)) continue;
                string? dir = Path.GetDirectoryName(file);
                if (string.IsNullOrWhiteSpace(dir)) continue;
                if (!index.TryGetValue(dir, out List<string>? list)) index[dir] = list = [];
                list.Add(file);
            }
        }
        return index;
    }
}

public sealed record MetadataHealthAnalysisState(
    bool Running, bool Invalidated, string Stage, int CompletedSteps, int TotalSteps,
    double Percent, long ElapsedMilliseconds, MetadataHealthSummary? Result, string? Error);

public sealed class MetadataHealthAnalysisService : IAsyncDisposable
{
    private static readonly TimeSpan MaxCacheAge = TimeSpan.FromMinutes(15);
    private const int AnalysisSteps = 7;
    private readonly object gate = new();
    private readonly SemaphoreSlim analysisLock = new(1, 1);
    private readonly SemaphoreSlim snapshotSaveLock = new(1, 1);
    private CancellationTokenSource? cancellation;
    private MetadataHealthSummary? result;
    private bool invalidated = true;
    private string stage = "尚未分析";
    private int completedSteps;
    private int totalSteps = AnalysisSteps;
    private Stopwatch? timer;
    private string? error;
    private long analyzedDatabaseStamp;
    private long analyzedMetadataVersion;
    private long snapshotGeneration;
    private readonly object snapshotTaskGate = new();
    private readonly List<Task> snapshotTasks = [];
    private Task? analysisTask;
    private bool persistedSnapshotPendingRefresh;
    private readonly string databasePath;
    private readonly MediaStoragePathResolver pathResolver;
    private const int SnapshotSchemaVersion = 1;
    private readonly string snapshotPath;

    public MetadataHealthAnalysisService(string databasePath, MediaStoragePathResolver pathResolver, string? dataRoot = null)
    {
        this.databasePath = databasePath;
        this.pathResolver = pathResolver;
        snapshotPath = Path.Combine(dataRoot ?? Path.GetDirectoryName(databasePath) ?? ".", "cache", "dashboard-snapshot.json");
        LoadSnapshot();
    }

    public async Task<MetadataHealthSummary> GetAsync(CancellationToken token = default)
    {
        MetadataHealthSummary? current;
        lock (gate) {
            RefreshInvalidationLocked();
            current = result;
        }
        if (current is not null && (!invalidated || cancellation is not null)) return current;
        await analysisLock.WaitAsync(token);
        try {
            lock (gate) {
                RefreshInvalidationLocked();
                if (result is not null && !invalidated) return result;
            }
            bool deferredInventory = await RequiresDeferredInventoryAsync(token);
            MetadataHealthSummary next = await AnalyzeAsync(null, token, !deferredInventory);
            lock (gate) {
                StoreResultLocked(next);
                if (deferredInventory) invalidated = true;
            }
            if (deferredInventory) Start();
            return next;
        } finally { analysisLock.Release(); }
    }

    public MetadataHealthAnalysisState Start()
    {
        CancellationTokenSource source;
        lock (gate) {
            if (cancellation is not null) {
                PerformanceDiagnosticsRuntime.Service?.Record("Database", "MetadataHealth", "METADATA_HEALTH_REFRESH_SKIPPED", 0,
                    "AlreadyRunning", null, new Dictionary<string, object?> { ["reason"] = "single-flight" });
                return StateLocked();
            }
            cancellation = source = new CancellationTokenSource();
            invalidated = true;
            timer = Stopwatch.StartNew();
            error = null;
            stage = "准备";
            completedSteps = 0;
            totalSteps = AnalysisSteps;
            analysisTask = Task.Run(() => RunAsync(source));
        }
        PerformanceDiagnosticsRuntime.Service?.Record("Database", "MetadataHealth", "METADATA_HEALTH_REFRESH_START", 0,
            "Started", null, new Dictionary<string, object?> { ["singleFlight"] = true });

        return GetState();
    }

    public MetadataHealthAnalysisState Cancel()
    {
        lock (gate) cancellation?.Cancel();
        return GetState();
    }

    public void Invalidate()
    {
        lock (gate) invalidated = true;
    }

    // Dashboard callers must be able to use the last completed snapshot while
    // a refresh is running. A missing first snapshot is reported by the API as
    // pending instead of making every request queue behind analysisLock.
    public MetadataHealthSummary? TryGetSnapshot()
    {
        MetadataHealthSummary? snapshot;
        bool refreshRunning;
        bool shouldRefresh;
        lock (gate) {
            RefreshInvalidationLocked();
            snapshot = result;
            refreshRunning = cancellation is not null;
            shouldRefresh = (persistedSnapshotPendingRefresh || invalidated) && !refreshRunning;
            if (persistedSnapshotPendingRefresh && !refreshRunning) persistedSnapshotPendingRefresh = false;
        }
        if (snapshot is not null) {
            PerformanceDiagnosticsRuntime.Service?.Record("Database", "MetadataHealth", "METADATA_HEALTH_CACHE_HIT", 0,
                "Success", null, new Dictionary<string, object?> { ["refreshRunning"] = refreshRunning });
            if (refreshRunning)
                PerformanceDiagnosticsRuntime.Service?.Record("Database", "MetadataHealth", "METADATA_HEALTH_REFRESH_SKIPPED", 0,
                    "StaleSnapshot", null, new Dictionary<string, object?> { ["reason"] = "stale-while-revalidate" });
            if (shouldRefresh) Start();
        } else if (refreshRunning) {
            PerformanceDiagnosticsRuntime.Service?.Record("Database", "MetadataHealth", "METADATA_HEALTH_REFRESH_WAIT", 0,
                "Pending", null, new Dictionary<string, object?> { ["reason"] = "initial-snapshot" });
        }
        return snapshot;
    }

    public MetadataHealthAnalysisState GetState()
    {
        lock (gate) {
            RefreshInvalidationLocked();
            return StateLocked();
        }
    }

    private async Task RunAsync(CancellationTokenSource source)
    {
        try {
            await analysisLock.WaitAsync(source.Token);
            try {
                var progress = new Progress<(string Stage, int Completed, int Total)>(value => {
                    lock (gate) { stage = value.Stage; completedSteps = value.Completed; totalSteps = value.Total; }
                });
                MetadataHealthSummary next = await AnalyzeAsync(progress, source.Token, true);
                if (!next.Coverage.ResourceInventoryComplete) {
                    lock (gate) {
                        stage = "存储不可访问，保留上次结果";
                        error = null;
                    }
                    return;
                }
                lock (gate) StoreResultLocked(next);
            } finally { analysisLock.Release(); }
        } catch (OperationCanceledException) {
            lock (gate) stage = "已取消，保留上次结果";
        } catch (Exception exception) {
            lock (gate) { stage = "分析失败"; error = exception.Message; }
        } finally {
            lock (gate) {
                timer?.Stop();
                cancellation?.Dispose();
                cancellation = null;
            }
        }
    }

    private async Task<MetadataHealthSummary> AnalyzeAsync(IProgress<(string Stage, int Completed, int Total)>? progress, CancellationToken token, bool includeStorageInventory)
    {
        MediaStorageSettingsDto storage = await pathResolver.GetSettingsAsync(token);
        return await MetadataHealthReader.ReadAsync(databasePath, storage, progress, token, includeStorageInventory);
    }

    private async Task<bool> RequiresDeferredInventoryAsync(CancellationToken token)
    {
        MediaStorageSettingsDto storage = await pathResolver.GetSettingsAsync(token);
        if (MetadataHealthDefinition.RequiresNetworkAccess(storage.RootPath)) return true;

        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
        }.ToString());
        await db.OpenAsync(token);
        await using SqliteCommand table = db.CreateCommand();
        table.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='NfoDocuments'";
        bool hasNfoDocuments = Convert.ToInt64(await table.ExecuteScalarAsync(token) ?? 0L) > 0;
        await using SqliteCommand command = db.CreateCommand();
        command.CommandText = hasNfoDocuments
            ? "SELECT FilePath FROM Images WHERE trim(COALESCE(FilePath,''))<>'' UNION ALL SELECT NfoPath FROM Movies WHERE trim(COALESCE(NfoPath,''))<>'' UNION ALL SELECT FilePath FROM NfoDocuments WHERE trim(COALESCE(FilePath,''))<>''"
            : "SELECT FilePath FROM Images WHERE trim(COALESCE(FilePath,''))<>'' UNION ALL SELECT NfoPath FROM Movies WHERE trim(COALESCE(NfoPath,''))<>''";
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) {
            token.ThrowIfCancellationRequested();
            if (MetadataHealthDefinition.RequiresNetworkAccess(reader.GetString(0))) return true;
        }
        return false;
    }

    private void StoreResultLocked(MetadataHealthSummary next)
    {
        result = next;
        invalidated = false;
        analyzedDatabaseStamp = DatabaseStamp();
        analyzedMetadataVersion = LibraryCacheVersion.MetadataVersion;
        stage = "已完成";
        completedSteps = totalSteps;
        error = null;
        persistedSnapshotPendingRefresh = false;
        long generation = Interlocked.Increment(ref snapshotGeneration);
        Task task = Task.Run(() => PersistSnapshotAsync(next, analyzedDatabaseStamp, generation));
        lock (snapshotTaskGate) snapshotTasks.Add(task);
        _ = task.ContinueWith(completed => { lock (snapshotTaskGate) snapshotTasks.Remove(completed); },
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    internal async Task DrainSnapshotWritesAsync()
    {
        Task[] tasks;
        lock (snapshotTaskGate) tasks = snapshotTasks.ToArray();
        if (tasks.Length > 0) await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        Task? running;
        lock (gate) {
            cancellation?.Cancel();
            running = analysisTask;
        }
        if (running is not null) {
            try { await running.ConfigureAwait(false); } catch (OperationCanceledException) { }
        }
        await DrainSnapshotWritesAsync().ConfigureAwait(false);
        analysisLock.Dispose();
        snapshotSaveLock.Dispose();
    }

    private void LoadSnapshot()
    {
        Stopwatch timer = Stopwatch.StartNew();
        try {
            if (!File.Exists(snapshotPath)) {
                PerformanceDiagnosticsRuntime.Service?.Record("Dashboard", "Snapshot", "DASHBOARD_SNAPSHOT_DISK_LOAD", timer.Elapsed.TotalMilliseconds, "Missing");
                return;
            }
            PersistedSnapshot? snapshot = JsonSerializer.Deserialize<PersistedSnapshot>(File.ReadAllText(snapshotPath));
            if (snapshot is null || snapshot.SchemaVersion != SnapshotSchemaVersion ||
                !IsAppVersionCompatible(snapshot.AppVersion, AppVersion()) ||
                !string.Equals(snapshot.DatabasePathHash, DatabasePathHash(), StringComparison.OrdinalIgnoreCase) ||
                snapshot.DatabaseStamp != DatabaseStamp() || snapshot.Result is null) {
                PerformanceDiagnosticsRuntime.Service?.Record("Dashboard", "Snapshot", "DASHBOARD_SNAPSHOT_DISK_LOAD", timer.Elapsed.TotalMilliseconds, "Rejected");
                return;
            }
            result = snapshot.Result;
            analyzedDatabaseStamp = snapshot.DatabaseStamp;
            invalidated = true;
            persistedSnapshotPendingRefresh = true;
            stage = "已加载持久快照";
            completedSteps = totalSteps;
            PerformanceDiagnosticsRuntime.Service?.Record("Dashboard", "Snapshot", "DASHBOARD_SNAPSHOT_DISK_LOAD", timer.Elapsed.TotalMilliseconds, "Loaded");
        } catch {
            result = null;
            invalidated = true;
            PerformanceDiagnosticsRuntime.Service?.Record("Dashboard", "Snapshot", "DASHBOARD_SNAPSHOT_DISK_LOAD", timer.Elapsed.TotalMilliseconds, "Corrupt");
        }
    }

    private async Task PersistSnapshotAsync(MetadataHealthSummary value, long databaseStamp, long generation)
    {
        Stopwatch timer = Stopwatch.StartNew();
        await snapshotSaveLock.WaitAsync();
        try {
            if (generation != Volatile.Read(ref snapshotGeneration)) return;
            string directory = Path.GetDirectoryName(snapshotPath)!;
            Directory.CreateDirectory(directory);
            string temporary = snapshotPath + $".{Guid.NewGuid():N}.tmp";
            PersistedSnapshot snapshot = new(SnapshotSchemaVersion, AppVersion(),
                DatabasePathHash(), databaseStamp, DateTimeOffset.UtcNow.ToString("O"), value);
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(snapshot));
            File.Move(temporary, snapshotPath, true);
            PerformanceDiagnosticsRuntime.Service?.Record("Dashboard", "Snapshot", "DASHBOARD_SNAPSHOT_DISK_SAVE", timer.Elapsed.TotalMilliseconds, "Success");
        } catch {
            PerformanceDiagnosticsRuntime.Service?.Record("Dashboard", "Snapshot", "DASHBOARD_SNAPSHOT_DISK_SAVE", timer.Elapsed.TotalMilliseconds, "Failed");
        }
        finally { snapshotSaveLock.Release(); }
    }

    private string DatabasePathHash() => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(databasePath)))).ToLowerInvariant();

    private static string AppVersion() => Environment.GetEnvironmentVariable("LMM_APP_VERSION") ??
        typeof(MetadataHealthAnalysisService).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    private static bool IsAppVersionCompatible(string stored, string current) =>
        Version.TryParse(stored, out Version? storedVersion) && Version.TryParse(current, out Version? currentVersion) &&
        storedVersion.Major == currentVersion.Major && storedVersion.Minor == currentVersion.Minor;

    private sealed record PersistedSnapshot(int SchemaVersion, string AppVersion, string DatabasePathHash,
        long DatabaseStamp, string GeneratedAt, MetadataHealthSummary Result);

    private void RefreshInvalidationLocked()
    {
        if (result is null) return;
        long stamp = DatabaseStamp();
        bool metadataChanged = LibraryCacheVersion.MetadataVersion != analyzedMetadataVersion;
        bool stampChanged = stamp != analyzedDatabaseStamp && (metadataChanged || !LibraryCacheVersion.IsUserStateOnlyHealthStamp(databasePath, stamp));
        if (metadataChanged || stampChanged || DateTimeOffset.UtcNow - DateTimeOffset.Parse(result.AnalyzedAt) >= MaxCacheAge)
            invalidated = true;
    }

    private MetadataHealthAnalysisState StateLocked()
    {
        bool running = cancellation is not null;
        long elapsed = timer?.ElapsedMilliseconds ?? result?.AnalysisDurationMs ?? 0;
        return new(running, invalidated, stage, completedSteps, totalSteps,
            totalSteps == 0 ? 0 : completedSteps * 100d / totalSteps, elapsed, result, error);
    }

    private long DatabaseStamp() => SqlitePriority.ComputeDatabaseTicksStamp(databasePath);
}
