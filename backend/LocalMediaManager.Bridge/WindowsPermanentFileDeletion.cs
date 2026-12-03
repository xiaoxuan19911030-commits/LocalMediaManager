using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;
using Microsoft.Win32.SafeHandles;

namespace LocalMediaManager.Bridge;

/// <summary>
/// Controlled local file inspection and permanent deletion for Windows Desktop.
/// Scopes all operations strictly to registered library folders and active
/// MediaStorage directories, rejects symlinks/junctions/multi-hardlinks, and
/// verifies Win32 file identity on an open handle before atomic deletion.
/// </summary>
public sealed class WindowsPermanentFileDeletion : IPermanentFileDeletion
{
    private readonly string? databasePath;
    private readonly string? defaultImageRoot;
    private readonly MediaStoragePathResolver? mediaStorageResolver;
    private readonly string[]? explicitRoots;

    public WindowsPermanentFileDeletion(
        string databasePath,
        string defaultImageRoot,
        MediaStoragePathResolver? mediaStorageResolver = null)
    {
        this.databasePath = databasePath;
        this.defaultImageRoot = defaultImageRoot;
        this.mediaStorageResolver = mediaStorageResolver;
    }

    internal WindowsPermanentFileDeletion(IEnumerable<string> explicitRoots)
    {
        this.explicitRoots = NormalizeRoots(explicitRoots);
    }

    public async Task<PermanentFileIdentity> InspectAsync(string path, long movieId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        EnsureWindows();
        if (movieId <= 0) throw new UnauthorizedAccessException("影片范围无效。");
        string[] roots = await ResolveAuthorizedRootsAsync(token);
        string fullPath = ValidateCanonicalFilePath(path);
        string root = MatchRoot(roots, fullPath);
        return SafeWindowsLocalDelete.Inspect(root, fullPath);
    }

    public async Task DeleteAsync(string path, string ticket, long taskId, long movieId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        EnsureWindows();
        if (taskId <= 0 || movieId <= 0) throw new UnauthorizedAccessException("删除任务范围无效。");
        string[] roots = await ResolveAuthorizedRootsAsync(token);
        string fullPath = ValidateCanonicalFilePath(path);
        string root = MatchRoot(roots, fullPath);
        SafeWindowsLocalDelete.Delete(root, fullPath, ticket);
    }

    public Task<PermanentFileDeleteState> InspectDeleteStateAsync(string path, string ticket, long taskId, CancellationToken token) =>
        Task.FromResult(new PermanentFileDeleteState(true, null, false));

    public async Task<IReadOnlyDictionary<string, (PermanentFileIdentity? Identity, Exception? Error)>> InspectBatchAsync(
        IReadOnlyList<(string Path, long MovieId)> items, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        EnsureWindows();
        string[] roots = await ResolveAuthorizedRootsAsync(token);
        var results = new ConcurrentDictionary<string, (PermanentFileIdentity? Identity, Exception? Error)>(StringComparer.Ordinal);
        if (items.Count == 0) return results;

        var prepared = new List<(string RawPath, string FullPath, string Root, string Directory)>(items.Count);
        foreach ((string rawPath, long movieId) in items)
        {
            try
            {
                if (movieId <= 0) throw new UnauthorizedAccessException("影片范围无效。");
                string fullPath = ValidateCanonicalFilePath(rawPath);
                string root = MatchRoot(roots, fullPath);
                string dir = Path.GetDirectoryName(fullPath) ?? "";
                prepared.Add((rawPath, fullPath, root, dir));
            }
            catch (Exception ex)
            {
                results[rawPath] = (null, ex);
            }
        }

        var dirGroups = prepared
            .GroupBy(item => (item.Root, item.Directory), new RootDirectoryComparer())
            .ToArray();
        using var gate = new SemaphoreSlim(6, 6);
        await Task.WhenAll(dirGroups.Select(async group =>
        {
            await gate.WaitAsync(token);
            try
            {
                token.ThrowIfCancellationRequested();
                var batch = await Task.Run(() => SafeWindowsLocalDelete.InspectBatch(group.Key.Root, group.Key.Directory, group.ToArray()), token);
                foreach (var entry in batch) results[entry.Key] = entry.Value;
            }
            finally
            {
                gate.Release();
            }
        }));
        return results;
    }

    public async Task<IReadOnlyDictionary<string, Exception?>> DeleteBatchAsync(
        IReadOnlyList<(string Path, string Ticket, long TaskId, long MovieId)> items, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        EnsureWindows();
        string[] roots = await ResolveAuthorizedRootsAsync(token);
        var results = new ConcurrentDictionary<string, Exception?>(StringComparer.Ordinal);
        if (items.Count == 0) return results;

        var prepared = new List<(string RawPath, string FullPath, string Root, string Directory, string Ticket)>(items.Count);
        foreach ((string rawPath, string ticket, long taskId, long movieId) in items)
        {
            try
            {
                if (taskId <= 0 || movieId <= 0) throw new UnauthorizedAccessException("删除任务范围无效。");
                string fullPath = ValidateCanonicalFilePath(rawPath);
                string root = MatchRoot(roots, fullPath);
                string dir = Path.GetDirectoryName(fullPath) ?? "";
                prepared.Add((rawPath, fullPath, root, dir, ticket));
            }
            catch (Exception ex)
            {
                results[rawPath] = ex;
            }
        }

        var dirGroups = prepared
            .GroupBy(item => (item.Root, item.Directory), new RootDirectoryComparer())
            .ToArray();
        using var gate = new SemaphoreSlim(6, 6);
        await Task.WhenAll(dirGroups.Select(async group =>
        {
            await gate.WaitAsync(token);
            try
            {
                token.ThrowIfCancellationRequested();
                var batch = await Task.Run(() => SafeWindowsLocalDelete.DeleteBatch(group.Key.Root, group.Key.Directory, group.ToArray()), token);
                foreach (var entry in batch) results[entry.Key] = entry.Value;
            }
            finally
            {
                gate.Release();
            }
        }));
        return results;
    }

    private async Task<string[]> ResolveAuthorizedRootsAsync(CancellationToken token)
    {
        if (explicitRoots is not null) return explicitRoots;
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(defaultImageRoot))
            candidates.Add(defaultImageRoot);

        if (mediaStorageResolver is not null)
        {
            try
            {
                MediaStorageSettingsDto settings = await mediaStorageResolver.GetSettingsAsync(token);
                if (!string.IsNullOrWhiteSpace(settings.RootPath))
                    candidates.Add(settings.RootPath);
            }
            catch (OperationCanceledException) { throw; }
            catch
            {
                // Settings table may not be initialized in lightweight databases.
            }
        }

        if (!string.IsNullOrWhiteSpace(databasePath) && File.Exists(databasePath))
        {
            try
            {
                await using SqliteConnection connection = await SqlitePriority.OpenAsync(databasePath, SqliteOpenMode.ReadOnly, token);
                if (await SqlitePriority.TableExistsAsync(connection, "LibraryFolders", token))
                {
                    await using SqliteCommand cmd = connection.CreateCommand();
                    cmd.CommandText = "SELECT FolderPath FROM LibraryFolders WHERE trim(COALESCE(FolderPath,''))<>''";
                    await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(token);
                    while (await reader.ReadAsync(token))
                    {
                        if (!reader.IsDBNull(0))
                            candidates.Add(reader.GetString(0));
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch
            {
                // Fall back to already resolved MediaStorage/default roots if LibraryFolders query cannot execute.
            }
        }

        return NormalizeRoots(candidates);
    }

    internal static bool TryNormalizeAuthorizedRoot(string? raw, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string trimmed = raw.Trim();
        if (trimmed.Any(char.IsControl)) return false;
        if (HasDotDotSegment(trimmed)) return false;
        if (!Path.IsPathFullyQualified(trimmed)) return false;

        string full;
        try
        {
            full = Path.GetFullPath(trimmed);
        }
        catch
        {
            return false;
        }

        string? driveRoot = Path.GetPathRoot(full);
        bool isDriveRoot = !string.IsNullOrEmpty(driveRoot)
            && string.Equals(
                full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                driveRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);

        normalized = isDriveRoot
            ? (driveRoot!.EndsWith('\\') ? driveRoot : driveRoot + "\\")
            : full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (IsUnsafeSystemRoot(normalized))
        {
            normalized = string.Empty;
            return false;
        }
        return true;
    }

    private static bool IsUnsafeSystemRoot(string normalizedRoot)
    {
        string cleanCandidate = normalizedRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string? systemDriveRoot = TryGetFullNormalized(Path.GetPathRoot(Environment.SystemDirectory));
        if (!string.IsNullOrEmpty(systemDriveRoot)
            && string.Equals(cleanCandidate, systemDriveRoot, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string?[] forbiddenDirectRoots = [
            TryGetFullNormalized(Environment.GetFolderPath(Environment.SpecialFolder.Windows)),
            TryGetFullNormalized(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)),
            TryGetFullNormalized(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)),
            TryGetFullNormalized(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)),
            string.IsNullOrEmpty(systemDriveRoot) ? null : TryGetFullNormalized(systemDriveRoot + "\\Users"),
        ];

        foreach (string? forbidden in forbiddenDirectRoots)
        {
            if (string.IsNullOrEmpty(forbidden)) continue;
            // Windows / ProgramFiles / ProgramData should never become media/storage roots
            // nor should any directory directly inside Windows or Program Files.
            if (string.Equals(forbidden, Path.Combine(systemDriveRoot ?? "C:", "Users"), StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(cleanCandidate, forbidden, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            else if (string.Equals(cleanCandidate, forbidden, StringComparison.OrdinalIgnoreCase)
                || cleanCandidate.StartsWith(forbidden + "\\", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;

        static string? TryGetFullNormalized(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            try
            {
                return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch
            {
                return null;
            }
        }
    }

    private static string[] NormalizeRoots(IEnumerable<string> candidates)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();
        foreach (string candidate in candidates)
        {
            if (TryNormalizeAuthorizedRoot(candidate, out string normalized) && seen.Add(normalized))
                list.Add(normalized);
        }
        return list.OrderByDescending(root => root.Length).ToArray();
    }

    private static string ValidateCanonicalFilePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Any(char.IsControl) || path.Trim() != path)
            throw new UnauthorizedAccessException("拒绝非规范文件路径。");
        if (HasDotDotSegment(path) || !Path.IsPathFullyQualified(path))
            throw new UnauthorizedAccessException("拒绝非规范文件路径。");

        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex)
        {
            throw new UnauthorizedAccessException("拒绝非规范文件路径。", ex);
        }

        if (!string.Equals(path.Replace('/', '\\'), full, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("拒绝非规范文件路径。");
        if (string.IsNullOrEmpty(Path.GetFileName(full)))
            throw new UnauthorizedAccessException("拒绝非规范文件路径。");
        if (full.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries)
            .Any(part => part.StartsWith(".lmm-delete", StringComparison.OrdinalIgnoreCase)))
        {
            throw new UnauthorizedAccessException("文件路径超出安全范围。");
        }
        return full;
    }

    private static string MatchRoot(string[] roots, string fullPath)
    {
        foreach (string root in roots)
        {
            string prefix = root.EndsWith('\\') ? root : root + "\\";
            if (fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && fullPath.Length > prefix.Length)
                return root;
        }
        throw new UnauthorizedAccessException("文件不在当前已登记的媒体库目录或媒体资源存储目录内，已拒绝操作以保护磁盘文件；若需删除，请先确认该目录仍在媒体库中，或仅从资料库移除记录。");
    }

    private static bool HasDotDotSegment(string path) =>
        path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries)
            .Any(segment => segment is "." or "..");

    private static void EnsureWindows()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Windows 受控文件执行器仅支持 Windows 平台。");
    }

    private sealed class RootDirectoryComparer : IEqualityComparer<(string Root, string Directory)>
    {
        public bool Equals((string Root, string Directory) x, (string Root, string Directory) y) =>
            StringComparer.OrdinalIgnoreCase.Equals(x.Root, y.Root)
            && StringComparer.OrdinalIgnoreCase.Equals(x.Directory, y.Directory);

        public int GetHashCode((string Root, string Directory) obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Root),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Directory));
    }
}

internal static class SafeWindowsLocalDelete
{
    private const uint FileReadAttributes = 0x0080;
    private const uint DeleteAccess = 0x00010000;
    private const uint FileShareAll = 0x01 | 0x02 | 0x04;
    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const uint FileAttributeReadOnly = 0x00000001;
    private const uint FileAttributeDirectory = 0x00000010;
    private const int FileDispositionInfoClass = 4;

    private const int ErrorInvalidFunction = 1;
    private const int ErrorFileNotFound = 2;
    private const int ErrorPathNotFound = 3;
    private const int ErrorAccessDenied = 5;
    private const int ErrorSharingViolation = 32;
    private const int ErrorLockViolation = 33;
    private const int ErrorNotSupported = 50;

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BY_HANDLE_FILE_INFORMATION
    {
        public uint FileAttributes;
        public FILETIME CreationTime;
        public FILETIME LastAccessTime;
        public FILETIME LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILE_DISPOSITION_INFO
    {
        public byte DeleteFile;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(
        SafeFileHandle hFile,
        out BY_HANDLE_FILE_INFORMATION lpFileInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(
        SafeFileHandle hFile,
        int FileInformationClass,
        ref FILE_DISPOSITION_INFO lpFileInformation,
        int dwBufferSize);

    internal static PermanentFileIdentity Inspect(string root, string fullPath)
    {
        string? parentDir = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(parentDir) || !VerifyDirectoriesInsideRoot(root, parentDir))
            return new PermanentFileIdentity("missing", 0);

        return InspectCore(fullPath);
    }

    internal static Dictionary<string, (PermanentFileIdentity? Identity, Exception? Error)> InspectBatch(
        string root,
        string parentDir,
        IReadOnlyList<(string RawPath, string FullPath, string Root, string Directory)> items)
    {
        var results = new Dictionary<string, (PermanentFileIdentity? Identity, Exception? Error)>(items.Count, StringComparer.Ordinal);
        if (items.Count == 0) return results;

        try
        {
            if (string.IsNullOrEmpty(parentDir) || !VerifyDirectoriesInsideRoot(root, parentDir))
            {
                foreach (var item in items) results[item.RawPath] = (new PermanentFileIdentity("missing", 0), null);
                return results;
            }
        }
        catch (Exception ex)
        {
            foreach (var item in items) results[item.RawPath] = (null, ex);
            return results;
        }

        foreach (var item in items)
        {
            try
            {
                results[item.RawPath] = (InspectCore(item.FullPath), null);
            }
            catch (Exception ex)
            {
                results[item.RawPath] = (null, ex);
            }
        }
        return results;
    }

    internal static void Delete(string root, string fullPath, string expectedIdentity)
    {
        string? parentDir = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(parentDir) || !VerifyDirectoriesInsideRoot(root, parentDir))
            return;

        DeleteCore(fullPath, expectedIdentity);
    }

    internal static Dictionary<string, Exception?> DeleteBatch(
        string root,
        string parentDir,
        IReadOnlyList<(string RawPath, string FullPath, string Root, string Directory, string Ticket)> items)
    {
        var results = new Dictionary<string, Exception?>(items.Count, StringComparer.Ordinal);
        if (items.Count == 0) return results;

        try
        {
            if (string.IsNullOrEmpty(parentDir) || !VerifyDirectoriesInsideRoot(root, parentDir))
            {
                foreach (var item in items) results[item.RawPath] = null;
                return results;
            }
        }
        catch (Exception ex)
        {
            foreach (var item in items) results[item.RawPath] = ex;
            return results;
        }

        foreach (var item in items)
        {
            try
            {
                DeleteCore(item.FullPath, item.Ticket);
                results[item.RawPath] = null;
            }
            catch (Exception ex)
            {
                results[item.RawPath] = ex;
            }
        }
        return results;
    }

    private static PermanentFileIdentity InspectCore(string fullPath)
    {
        if (new FileInfo(fullPath).LinkTarget is not null)
            throw new IOException("拒绝删除符号链接文件。");

        string win32Path = ToWin32DevicePath(fullPath);
        using SafeFileHandle handle = CreateFileW(
            win32Path,
            FileReadAttributes,
            FileShareAll,
            IntPtr.Zero,
            OpenExisting,
            FileFlagBackupSemantics | FileFlagOpenReparsePoint,
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            int err = Marshal.GetLastWin32Error();
            if (err is ErrorFileNotFound or ErrorPathNotFound)
                return new PermanentFileIdentity("missing", 0);
            throw TranslateWin32Failure("读取文件信息", err);
        }

        if (!GetFileInformationByHandle(handle, out BY_HANDLE_FILE_INFORMATION info))
            throw TranslateWin32Failure("读取文件信息", Marshal.GetLastWin32Error());

        if ((info.FileAttributes & FileAttributeDirectory) != 0)
            throw new IOException("目标路径是文件夹而非文件，禁止删除。");
        if (new FileInfo(fullPath).LinkTarget is not null)
            throw new IOException("拒绝删除符号链接文件。");
        if (info.NumberOfLinks > 1)
            throw new IOException("拒绝删除多硬链接文件，已保留以保护其他引用。");

        (string ticket, long size) = BuildIdentity(info);
        return new PermanentFileIdentity(ticket, size);
    }

    private static void DeleteCore(string fullPath, string expectedIdentity)
    {
        if (new FileInfo(fullPath).LinkTarget is not null)
            throw new IOException("拒绝删除符号链接文件。");

        string win32Path = ToWin32DevicePath(fullPath);
        using SafeFileHandle handle = CreateFileW(
            win32Path,
            DeleteAccess | FileReadAttributes,
            FileShareAll,
            IntPtr.Zero,
            OpenExisting,
            FileFlagOpenReparsePoint,
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            int err = Marshal.GetLastWin32Error();
            if (err is ErrorFileNotFound or ErrorPathNotFound)
                return;
            throw TranslateDeleteWin32Failure(err);
        }

        if (!GetFileInformationByHandle(handle, out BY_HANDLE_FILE_INFORMATION info))
            throw TranslateDeleteWin32Failure(Marshal.GetLastWin32Error());

        if ((info.FileAttributes & FileAttributeDirectory) != 0)
            throw new IOException("目标路径是文件夹而非文件，禁止删除。");
        if (new FileInfo(fullPath).LinkTarget is not null)
            throw new IOException("拒绝删除符号链接文件。");
        if (info.NumberOfLinks > 1)
            throw new IOException("拒绝删除多硬链接文件，已保留以保护其他引用。");

        (string currentTicket, _) = BuildIdentity(info);
        if (expectedIdentity == "missing" || !string.Equals(currentTicket, expectedIdentity, StringComparison.Ordinal))
            throw new IOException("文件身份已改变或未经本任务删除，数据库记录已保留。");

        if ((info.FileAttributes & FileAttributeReadOnly) != 0)
            throw new IOException("文件被设为只读属性，无法直接删除，请先取消只读属性后重试。");

        var disposition = new FILE_DISPOSITION_INFO { DeleteFile = 1 };
        if (SetFileInformationByHandle(handle, FileDispositionInfoClass, ref disposition, Marshal.SizeOf<FILE_DISPOSITION_INFO>()))
            return;

        int setErr = Marshal.GetLastWin32Error();
        if (setErr is ErrorFileNotFound or ErrorPathNotFound)
            return;
        if (setErr is not (ErrorInvalidFunction or ErrorNotSupported))
            throw TranslateDeleteWin32Failure(setErr);

        // Fallback only for rare legacy network shares that do not support FileDispositionInfo.
        handle.Dispose();
        try
        {
            File.Delete(fullPath);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new IOException("没有删除该文件的权限（文件可能为只读或目录无写入权限），请检查文件属性与权限后重试。", ex);
        }
        catch (IOException ex)
        {
            throw new IOException($"文件正被占用或无法删除：{ex.Message}", ex);
        }
    }

    private static bool VerifyDirectoriesInsideRoot(string root, string targetDir)
    {
        string cleanRoot = root.TrimEnd('\\');
        string cleanTarget = targetDir.TrimEnd('\\');

        if (!Directory.Exists(root))
            return false;

        if (string.Equals(cleanTarget, cleanRoot, StringComparison.OrdinalIgnoreCase))
            return true;

        string prefix = root.EndsWith('\\') ? root : root + "\\";
        if (!targetDir.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("文件路径超出安全范围。");

        string relative = cleanTarget[prefix.Length..];
        string current = cleanRoot;
        foreach (string segment in relative.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            current = current.Length == 2 && current[1] == ':'
                ? current + "\\" + segment
                : Path.Combine(current, segment);

            if (!Directory.Exists(current))
                return false;

            if (new DirectoryInfo(current).LinkTarget is not null)
                throw new IOException("拒绝操作包含符号链接或目录联接点的路径，已跳过以保护其他目录文件。");
        }
        return true;
    }

    private static (string Ticket, long Size) BuildIdentity(BY_HANDLE_FILE_INFORMATION info)
    {
        ulong sizeU = ((ulong)info.FileSizeHigh << 32) | info.FileSizeLow;
        ulong fileIndex = ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow;
        ulong writeTime = ((ulong)info.LastWriteTime.dwHighDateTime << 32) | info.LastWriteTime.dwLowDateTime;
        long size = checked((long)sizeU);
        string ticket = FormattableString.Invariant($"win:{info.VolumeSerialNumber:X8}:{fileIndex:X16}:{size}:{writeTime}");
        return (ticket, size);
    }

    internal static string ToWin32DevicePath(string fullPath)
    {
        if (fullPath.Length < 248) return fullPath;
        if (fullPath.StartsWith(@"\\?\", StringComparison.Ordinal)) return fullPath;
        if (fullPath.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\UNC\" + fullPath[2..];
        return @"\\?\" + fullPath;
    }

    private static IOException TranslateWin32Failure(string action, int win32Error)
    {
        var native = new Win32Exception(win32Error);
        return win32Error switch
        {
            ErrorAccessDenied => new IOException("没有访问该文件或目录的权限，请检查文件夹权限后重试。", native),
            ErrorSharingViolation or ErrorLockViolation => new IOException("文件正被其他程序占用（如播放器），请关闭后再试。", native),
            _ => new IOException($"{action}失败：{native.Message} (win32={win32Error})", native),
        };
    }

    private static IOException TranslateDeleteWin32Failure(int win32Error)
    {
        var native = new Win32Exception(win32Error);
        return win32Error switch
        {
            ErrorAccessDenied => new IOException("没有删除该文件的权限（文件可能为只读或目录无写入权限），请检查文件属性与权限后重试。", native),
            ErrorSharingViolation or ErrorLockViolation => new IOException("文件正被其他程序占用（如播放器），请关闭后再试。", native),
            _ => new IOException($"受控删除文件失败：{native.Message} (win32={win32Error})", native),
        };
    }
}
