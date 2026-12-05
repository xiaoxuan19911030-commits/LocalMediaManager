namespace LocalMediaManager.Bridge;

public enum LibraryType
{
    Standard,
    Local,
    /// <summary>Folder hierarchy browsing; persisted separately for old schema compatibility.</summary>
    Folder,
    /// <summary>Read-only pre-organized library (Emby / MDCX / Kodi); persisted as Local + IsReadOnlySidecar=1.</summary>
    Imported,
}

public enum LibrarySourceType
{
    LocalStorage,
    RemoteMount,
}

public enum LibraryAvailabilityStatus
{
    Online,
    Offline,
}

public enum ScreenshotStatus
{
    None,
    Pending,
    Processing,
    Completed,
    Failed,
}

public enum CoverSource
{
    None,
    Uploaded,
    Screenshot,
    Scraped,
}

public interface IVideoScreenshotService
{
    Task QueueAsync(long movieId, CancellationToken cancellationToken = default);
}

public static class MediaLibraryType
{
    public static LibraryType Parse(string? value) =>
        Enum.TryParse(value?.Trim(), ignoreCase: true, out LibraryType result)
            ? result
            : throw new ArgumentException("媒体库类型只支持 Standard、Local、Folder 或 Imported。");

    // Migrations 0031 (IsFolder) and 0044 (IsReadOnlySidecar) extend library modes
    // without breaking the historical Libraries.LibraryType CHECK constraint.
    public static string StorageValue(LibraryType value) =>
        value is LibraryType.Folder or LibraryType.Imported ? nameof(LibraryType.Local) : value.ToString();

    public static LibraryType ResolveEffectiveType(string? storedType, bool isFolder, bool isReadOnlySidecar)
    {
        if (isReadOnlySidecar || string.Equals(storedType, nameof(LibraryType.Imported), StringComparison.OrdinalIgnoreCase))
            return LibraryType.Imported;
        if (isFolder || string.Equals(storedType, nameof(LibraryType.Folder), StringComparison.OrdinalIgnoreCase))
            return LibraryType.Folder;
        if (Enum.TryParse(storedType?.Trim(), ignoreCase: true, out LibraryType parsed))
            return parsed;
        return LibraryType.Standard;
    }

    public static string ResolveEffectiveTypeName(string? storedType, bool isFolder, bool isReadOnlySidecar) =>
        ResolveEffectiveType(storedType, isFolder, isReadOnlySidecar).ToString();

    public static string SqlEffectiveTypeExpression(string alias, bool hasLibraryType, bool hasIsFolder, bool hasIsReadOnlySidecar)
    {
        string baseExpr = hasLibraryType ? $"COALESCE({alias}.LibraryType,'Standard')" : "'Standard'";
        if (hasIsReadOnlySidecar && hasIsFolder)
            return $"CASE WHEN COALESCE({alias}.IsReadOnlySidecar,0)=1 THEN 'Imported' WHEN COALESCE({alias}.IsFolder,0)=1 THEN 'Folder' ELSE {baseExpr} END";
        if (hasIsReadOnlySidecar)
            return $"CASE WHEN COALESCE({alias}.IsReadOnlySidecar,0)=1 THEN 'Imported' ELSE {baseExpr} END";
        if (hasIsFolder)
            return $"CASE WHEN COALESCE({alias}.IsFolder,0)=1 THEN 'Folder' ELSE {baseExpr} END";
        return baseExpr;
    }
}

public static class MediaLibrarySourceType
{
    public static LibrarySourceType Parse(string? value) =>
        Enum.TryParse(value?.Trim(), ignoreCase: true, out LibrarySourceType result)
            ? result
            : throw new ArgumentException("媒体库来源类型只支持 LocalStorage 或 RemoteMount。");
}
