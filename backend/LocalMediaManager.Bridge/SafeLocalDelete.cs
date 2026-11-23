using System.ComponentModel;
using System.Runtime.InteropServices;

namespace LocalMediaManager.Bridge;

// Linux descriptor-relative operations pin every directory. Permanent deletion
// verifies file identity (statx without following symlinks) and unlinks directly
// without creating temporary staging directories or state files on disk.
internal static class SafeLocalDelete
{
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct Stat
    {
        [FieldOffset(16)] public uint Links;
        [FieldOffset(20)] public uint Owner;
        [FieldOffset(28)] public ushort Mode;
        [FieldOffset(32)] public ulong Inode;
        [FieldOffset(40)] public ulong Size;
        [FieldOffset(96)] public long ChangeSeconds;
        [FieldOffset(104)] public uint ChangeNanos;
        [FieldOffset(112)] public long ModifySeconds;
        [FieldOffset(120)] public uint ModifyNanos;
        [FieldOffset(136)] public uint DeviceMajor;
        [FieldOffset(140)] public uint DeviceMinor;
        [FieldOffset(144)] public ulong MountId;
        public string Identity => FormattableString.Invariant($"{DeviceMajor}:{DeviceMinor}:{Inode}:{Size}:{ModifySeconds}:{ModifyNanos}:{ChangeSeconds}:{ChangeNanos}");
    }

    [DllImport("libc", SetLastError = true)] private static extern int openat(int fd, string path, int flags);
    [DllImport("libc", SetLastError = true)] private static extern int close(int fd);
    [DllImport("libc", SetLastError = true)] private static extern int statx(int fd, string path, int flags, uint mask, out Stat value);
    [DllImport("libc", SetLastError = true)] private static extern int unlinkat(int fd, string name, int flags);
    [DllImport("libc", SetLastError = true)] private static extern int faccessat(int fd, string path, int mode, int flags);

    internal static bool TryOpenParent(string root, string path, out int parentFd)
    {
        parentFd = -1;
        ValidatePathInRoot(root, path);
        string dir = Path.GetDirectoryName(path)!;
        string cleanRoot = root.TrimEnd('/');
        if (!TryOpenRoot(cleanRoot, out int rootFd, out ulong rootMount))
            Fail("open-root");
        if (dir == cleanRoot) {
            parentFd = rootFd;
            return true;
        }
        try {
            return TryOpenRelativeDir(rootFd, rootMount, dir[(cleanRoot.Length + 1)..], out parentFd);
        }
        finally { close(rootFd); }
    }

    private static void ValidatePathInRoot(string root, string path)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("永久删除执行器当前仅支持已验证的 Linux 环境。");
        string cleanRoot = root.TrimEnd('/');
        if (string.IsNullOrEmpty(Path.GetFileName(path)) || Path.GetFullPath(path) != path || !path.StartsWith(cleanRoot + "/", StringComparison.Ordinal)
            || path.Split('/').Any(part => part.StartsWith(".lmm-delete", StringComparison.Ordinal)))
            throw new UnauthorizedAccessException("文件路径超出安全范围。");
    }

    private static bool TryOpenRoot(string cleanRoot, out int rootFd, out ulong rootMount)
    {
        rootFd = -1;
        rootMount = 0;
        int fd = openat(-100, "/", 0x10000 | 0x20000);
        if (fd < 0) Fail("open-root");
        try {
            string traversed = "";
            foreach (string part in cleanRoot.Split('/', StringSplitOptions.RemoveEmptyEntries)) {
                int next = openat(fd, part, 0x10000 | 0x20000);
                if (next < 0) Fail("open-parent");
                close(fd); fd = next;
                traversed += "/" + part;
            }
            if (statx(fd, "", 0x1000, 0x17ff, out Stat rootStat) != 0) Fail("stat-parent");
            rootMount = rootStat.MountId;
            rootFd = fd;
            return true;
        }
        catch { close(fd); throw; }
    }

    private static bool TryOpenRelativeDir(int rootFd, ulong rootMount, string relativeDir, out int parentFd)
    {
        parentFd = -1;
        int fd = openat(rootFd, ".", 0x10000 | 0x20000);
        if (fd < 0) Fail("open-parent");
        try {
            foreach (string part in relativeDir.Split('/', StringSplitOptions.RemoveEmptyEntries)) {
                int next = openat(fd, part, 0x10000 | 0x20000);
                if (next < 0) {
                    if (Marshal.GetLastPInvokeError() == 2) {
                        close(fd);
                        return false;
                    }
                    Fail("open-parent");
                }
                close(fd); fd = next;
                if (statx(fd, "", 0x1000, 0x17ff, out Stat directory) != 0) Fail("stat-parent");
                if (directory.MountId != rootMount)
                    throw new IOException("拒绝访问授权目录中的额外挂载。");
            }
            parentFd = fd;
            return true;
        }
        catch { close(fd); throw; }
    }

    private static Stat? Read(int fd, string name)
    {
        if (statx(fd, name, 0x100, 0x7ff, out Stat value) == 0) {
            if ((value.Mode & 0xf000) != 0x8000 || value.Links != 1) throw new IOException("拒绝删除符号链接、目录或多硬链接文件。");
            return value;
        }
        if (Marshal.GetLastPInvokeError() == 2) return null;
        Fail("stat-file"); return null;
    }

    internal static PermanentFileIdentity Inspect(string root, string path)
    {
        if (!TryOpenParent(root, path, out int fd)) return new("missing", 0);
        try {
            // Effective directory permissions, including read-only mounts;
            // never change ACL/ownership to make an operation succeed.
            if (faccessat(fd, ".", 3, 0x200) != 0) Fail("access-parent");
            Stat? value = Read(fd, Path.GetFileName(path));
            return new(value?.Identity ?? "missing", checked((long)(value?.Size ?? 0)));
        }
        finally { close(fd); }
    }

    internal static PermanentFileDeleteState InspectDeleteState(string root, string path, string identity, long taskId) =>
        new(true, null, false);

    internal static bool MatchesIdentity(string currentIdentity, string expectedIdentity)
    {
        if (string.Equals(currentIdentity, expectedIdentity, StringComparison.Ordinal)) return true;
        return TryCoreIdentity(currentIdentity, out string currentCore)
            && TryCoreIdentity(expectedIdentity, out string expectedCore)
            && string.Equals(currentCore, expectedCore, StringComparison.Ordinal);

        static bool TryCoreIdentity(string identity, out string core)
        {
            core = string.Empty;
            int lastColon = identity.LastIndexOf(':');
            if (lastColon <= 0) return false;
            int secondLastColon = identity.LastIndexOf(':', lastColon - 1);
            if (secondLastColon <= 0) return false;
            core = identity[..secondLastColon];
            return true;
        }
    }

    internal static Dictionary<string, (PermanentFileIdentity? Identity, Exception? Error)> InspectBatch(
        string root, IReadOnlyList<string> paths)
    {
        var results = new Dictionary<string, (PermanentFileIdentity? Identity, Exception? Error)>(paths.Count, StringComparer.Ordinal);
        if (paths.Count == 0) return results;
        string cleanRoot = root.TrimEnd('/');
        if (!TryOpenRoot(cleanRoot, out int rootFd, out ulong rootMount)) Fail("open-root");
        try {
            foreach (var dirGroup in paths.GroupBy(p => Path.GetDirectoryName(p) ?? "", StringComparer.Ordinal)) {
                string dir = dirGroup.Key;
                int fd = -1;
                try {
                    foreach (string path in dirGroup) ValidatePathInRoot(cleanRoot, path);
                    bool opened = dir == cleanRoot
                        ? (fd = openat(rootFd, ".", 0x10000 | 0x20000)) >= 0
                        : dir.StartsWith(cleanRoot + "/", StringComparison.Ordinal) && TryOpenRelativeDir(rootFd, rootMount, dir[(cleanRoot.Length + 1)..], out fd);
                    if (!opened) {
                        foreach (string path in dirGroup) results[path] = (new PermanentFileIdentity("missing", 0), null);
                        continue;
                    }
                    if (faccessat(fd, ".", 3, 0x200) != 0) Fail("access-parent");
                    foreach (string path in dirGroup) {
                        try {
                            Stat? value = Read(fd, Path.GetFileName(path));
                            results[path] = (new PermanentFileIdentity(value?.Identity ?? "missing", checked((long)(value?.Size ?? 0))), null);
                        }
                        catch (Exception ex) { results[path] = (null, ex); }
                    }
                }
                catch (Exception ex) {
                    foreach (string path in dirGroup) results[path] = (null, ex);
                }
                finally { if (fd >= 0) close(fd); }
            }
        }
        finally { close(rootFd); }
        return results;
    }

    internal static Dictionary<string, Exception?> DeleteBatch(
        string root, IReadOnlyList<(string Path, string Identity, long TaskId)> items)
    {
        var results = new Dictionary<string, Exception?>(items.Count, StringComparer.Ordinal);
        if (items.Count == 0) return results;
        string cleanRoot = root.TrimEnd('/');
        if (!TryOpenRoot(cleanRoot, out int rootFd, out ulong rootMount)) Fail("open-root");
        try {
            foreach (var dirGroup in items.GroupBy(i => Path.GetDirectoryName(i.Path) ?? "", StringComparer.Ordinal)) {
                string dir = dirGroup.Key;
                int fd = -1;
                try {
                    foreach (var item in dirGroup) ValidatePathInRoot(cleanRoot, item.Path);
                    bool opened = dir == cleanRoot
                        ? (fd = openat(rootFd, ".", 0x10000 | 0x20000)) >= 0
                        : dir.StartsWith(cleanRoot + "/", StringComparison.Ordinal) && TryOpenRelativeDir(rootFd, rootMount, dir[(cleanRoot.Length + 1)..], out fd);
                    if (!opened) {
                        foreach (var item in dirGroup) results[item.Path] = null;
                        continue;
                    }
                    foreach (var item in dirGroup) {
                        try {
                            string name = Path.GetFileName(item.Path);
                            Stat? current = Read(fd, name);
                            if (current is null) { results[item.Path] = null; continue; }
                            if (item.Identity == "missing" || !MatchesIdentity(current.Value.Identity, item.Identity))
                                throw new IOException("文件身份已改变或未经本任务删除，数据库记录已保留。");
                            if (unlinkat(fd, name, 0) != 0 && Marshal.GetLastPInvokeError() != 2)
                                Fail("unlink");
                            results[item.Path] = null;
                        }
                        catch (Exception ex) { results[item.Path] = ex; }
                    }
                }
                catch (Exception ex) {
                    foreach (var item in dirGroup) results[item.Path] = ex;
                }
                finally { if (fd >= 0) close(fd); }
            }
        }
        finally { close(rootFd); }
        return results;
    }

    internal static void Delete(string root, string path, string identity, long taskId)
    {
        _ = taskId;
        if (!TryOpenParent(root, path, out int fd)) return;
        try {
            string name = Path.GetFileName(path);
            Stat? current = Read(fd, name);
            if (current is null) return;
            if (identity == "missing" || !MatchesIdentity(current.Value.Identity, identity))
                throw new IOException("文件身份已改变或未经本任务删除，数据库记录已保留。");
            if (unlinkat(fd, name, 0) != 0 && Marshal.GetLastPInvokeError() != 2)
                Fail("unlink");
        }
        finally { close(fd); }
    }

    private static void Fail(string operation)
    {
        var error = new Win32Exception(Marshal.GetLastPInvokeError());
        throw new IOException("受控文件操作失败（" + operation + "）：" + error.Message + $" (errno={error.NativeErrorCode})", error);
    }
}
