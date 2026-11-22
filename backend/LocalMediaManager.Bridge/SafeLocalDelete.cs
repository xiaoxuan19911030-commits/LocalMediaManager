using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace LocalMediaManager.Bridge;

// Linux descriptor-relative operations pin every directory. Quarantine is a
// single-file rename in the same directory, never a recursive directory delete.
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
        public string Core => Identity[..Identity.LastIndexOf(':', Identity.LastIndexOf(':') - 1)];
    }
    [DllImport("libc", SetLastError = true)] private static extern int openat(int fd, string path, int flags);
    [DllImport("libc", SetLastError = true)] private static extern int close(int fd);
    [DllImport("libc", SetLastError = true)] private static extern int statx(int fd, string path, int flags, uint mask, out Stat value);
    [DllImport("libc", SetLastError = true)] private static extern int renameat2(int oldFd, string oldName, int newFd, string newName, uint flags);
    [DllImport("libc", SetLastError = true)] private static extern int unlinkat(int fd, string name, int flags);
    [DllImport("libc", SetLastError = true)] private static extern int faccessat(int fd, string path, int mode, int flags);
    [DllImport("libc", SetLastError = true)] private static extern int mkdirat(int fd, string path, uint mode);
    [DllImport("libc")] private static extern uint geteuid();

    private static int Parent(string root, string path)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("永久删除执行器当前仅支持已验证的 Linux 环境。");
        if (string.IsNullOrEmpty(Path.GetFileName(path)) || Path.GetFullPath(path) != path || !path.StartsWith(root.TrimEnd('/') + "/", StringComparison.Ordinal)
            || path.Split('/').Any(part => part.StartsWith(".lmm-delete", StringComparison.Ordinal)))
            throw new UnauthorizedAccessException("文件路径超出安全范围。");
        int fd = openat(-100, "/", 0x10000 | 0x20000);
        if (fd < 0) Fail("open-root");
        try {
            string traversed = "";
            ulong? rootMount = null;
            foreach (string part in Path.GetDirectoryName(path)!.Split('/', StringSplitOptions.RemoveEmptyEntries)) {
                int next = openat(fd, part, 0x10000 | 0x20000);
                if (next < 0) Fail("open-parent");
                close(fd); fd = next;
                traversed += "/" + part;
                if (statx(fd, "", 0x1000, 0x17ff, out Stat directory) != 0) Fail("stat-parent");
                if (traversed == root) rootMount = directory.MountId;
                if (rootMount is not null && directory.MountId != rootMount.Value)
                    throw new IOException("拒绝访问授权目录中的额外挂载。");
            }
            return fd;
        } catch { close(fd); throw; }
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
        int fd = Parent(root, path);
        try {
            // Effective directory permissions, including read-only mounts;
            // never change ACL/ownership to make an operation succeed.
            if (faccessat(fd, ".", 3, 0x200) != 0) Fail("access-parent");
            Stat? value = Read(fd, Path.GetFileName(path));
            if (value is null && Directory.EnumerateFileSystemEntries($"/proc/self/fd/{fd}").Select(Path.GetFileName).Any(name => name!.StartsWith(".lmm-delete-", StringComparison.Ordinal) && name.Length == 76))
                throw new IOException("目录中存在未完成的隔离文件，请重试原删除任务，禁止重新预览绕过。");
            return new(value?.Identity ?? "missing", checked((long)(value?.Size ?? 0)));
        }
        finally { close(fd); }
    }

    internal static PermanentFileDeleteState InspectDeleteState(string root, string path, string identity, long taskId)
    {
        int fd = Parent(root, path);
        int staging = -1;
        try {
            string area = ".lmm-delete-task-" + taskId.ToString(CultureInfo.InvariantCulture);
            staging = openat(fd, area, 0x10000 | 0x20000);
            if (staging < 0) {
                if (Marshal.GetLastPInvokeError() == 2) return new(true, null, false);
                Fail("open-staging-receipt");
            }
            string operation = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{taskId}|{path}|{identity}"))).ToLowerInvariant();
            string hidden = ".lmm-delete-" + operation;
            bool staged = Read(staging, hidden) is not null;
            string stateName = hidden + ".state";
            int receiptFd = openat(staging, stateName, 0x20000);
            if (receiptFd < 0) {
                if (Marshal.GetLastPInvokeError() == 2) return new(!staged, null, staged);
                Fail("open-receipt");
            }
            string value;
            using (var handle = new SafeFileHandle((IntPtr)receiptFd, ownsHandle: true))
            using (var stream = new FileStream(handle, FileAccess.Read)) {
                if (Read(staging, stateName) is not { Size: <= 32 }) return new(false, null, staged);
                byte[] bytes = new byte[33]; int length = stream.Read(bytes);
                value = Encoding.UTF8.GetString(bytes, 0, length);
            }
            if (value is not ("done" or "prepared" or "staged")) return new(false, value, staged);
            return new(true, value, staged);
        } finally { if (staging >= 0) close(staging); close(fd); }
    }
    internal static void Delete(string root, string path, string identity, long taskId)
    {
        int fd = Parent(root, path);
        int staging = -1;
        string name = Path.GetFileName(path);
        string operation = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{taskId}|{path}|{identity}"))).ToLowerInvariant();
        string hidden = ".lmm-delete-" + operation;
        // State is alongside the target, behind the same pinned directory fd.
        string state = hidden + ".state";
        string statePath = "";
        try {
            // Keep the staging directory pinned and owned by the Server.
            // fnOS trimacl may report mode 000 despite effective ACL access;
            // neither 0700 equality nor chmod is a valid permission probe.
            string area = ".lmm-delete-task-" + taskId.ToString(CultureInfo.InvariantCulture);
            if (mkdirat(fd, area, 0x1c0) != 0 && Marshal.GetLastPInvokeError() != 17) Fail("create-staging");
            staging = openat(fd, area, 0x10000 | 0x20000);
            if (staging < 0) Fail("open-staging");
            if (statx(staging, "", 0x1000, 0x17ff, out Stat directory) != 0) Fail("stat-staging");
            if (directory.Owner != geteuid() || (directory.Mode & 0x12) != 0)
                throw new IOException($"隔离目录属主不匹配或允许组/其他用户写入，未执行删除。(uid={directory.Owner}, serverUid={geteuid()}, mode={Convert.ToString(directory.Mode & 0xfff, 8)})");
            // Check effective permissions, including ACL and read-only mounts.
            // Actual receipt creation, rename and unlink still must succeed;
            // a successful access probe never counts as successful deletion.
            if (faccessat(staging, ".", 3, 0x200) != 0) Fail("access-staging");
            if (statx(fd, "", 0x1000, 0x17ff, out Stat parent) != 0) Fail("stat-mount");
            if (directory.MountId != parent.MountId) throw new IOException("隔离目录不在同一文件系统。");
            statePath = $"/proc/self/fd/{staging}/{state}";
            string? previous = null;
            int journalFd = openat(staging, state, 0x20000);
            if (journalFd >= 0) {
                using var handle = new SafeFileHandle((IntPtr)journalFd, ownsHandle: true);
                using var stream = new FileStream(handle, FileAccess.Read);
                if (Read(staging, state) is not { Size: <= 32 }) throw new IOException("删除日志格式不安全。");
                byte[] bytes = new byte[33];
                int length = stream.Read(bytes);
                previous = Encoding.UTF8.GetString(bytes, 0, length);
                if (previous is not ("done" or "prepared" or "staged")) throw new IOException("删除日志状态无效。");
            } else if (Marshal.GetLastPInvokeError() != 2) Fail("open-receipt");
            Stat? current = Read(fd, name);
            if (previous == "done") {
                if (current is not null) throw new IOException("删除后原路径已出现新文件，禁止重试删除。");
                return;
            }
            if (previous == "staged" && current is null && Read(staging, hidden) is null) { Save("done"); return; }
            if (identity == "missing" && current is null) { Save("done"); return; }
            Stat? staged = Read(staging, hidden);
            if (staged is null) {
                if (current is null || current.Value.Identity != identity) throw new IOException("文件身份已改变或未经本任务删除，数据库记录已保留。");
                Save("prepared");
                if (renameat2(fd, name, staging, hidden, 1) != 0) Fail("rename-staging");
                // Receipts are recovery hints, not a prerequisite for making the
                // user-visible delete fast. Forcing fsync here serialized every
                // unlink behind NAS disk flushes (seconds per file).
                staged = Read(staging, hidden);
            }
            string expectedCore = identity[..identity.LastIndexOf(':', identity.LastIndexOf(':') - 1)];
            if (staged is null || staged.Value.Core != expectedCore) {
                renameat2(staging, hidden, fd, name, 1);
                throw new IOException("文件身份在隔离时发生变化；未删除隔离文件。");
            }
            Save("staged");
            if (unlinkat(staging, hidden, 0) != 0) Fail("unlink-staging");
            Save("done");
        } finally { if (staging >= 0) close(staging); close(fd); }

        void Save(string value)
        {
            string temporary = statePath + "." + Guid.NewGuid().ToString("N");
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                byte[] bytes = Encoding.UTF8.GetBytes(value);
                stream.Write(bytes);
                stream.Flush();
            }
            File.Move(temporary, statePath, true);
        }
    }

    internal static void CleanupCompletedReceipt(string root, string path, string identity, long taskId)
    {
        if (!OperatingSystem.IsLinux()) return;
        int fd = -1;
        int staging = -1;
        try {
            fd = Parent(root, path);
            string area = ".lmm-delete-task-" + taskId.ToString(CultureInfo.InvariantCulture);
            staging = openat(fd, area, 0x10000 | 0x20000);
            if (staging < 0) return;
            if (statx(staging, "", 0x1000, 0x17ff, out Stat directory) != 0) return;
            if (statx(fd, "", 0x1000, 0x17ff, out Stat parent) != 0) return;
            if (directory.Owner != geteuid() || directory.MountId != parent.MountId) return;
            string operation = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{taskId}|{path}|{identity}"))).ToLowerInvariant();
            string hidden = ".lmm-delete-" + operation;
            // Only remove the receipt when the staged file is already unlinked.
            if (Read(staging, hidden) is not null) return;
            _ = unlinkat(staging, hidden + ".state", 0);
            close(staging);
            staging = -1;
            // AT_REMOVEDIR (0x200) succeeds strictly when the directory is empty.
            _ = unlinkat(fd, area, 0x200);
        } catch { /* best-effort cleanup after DB commit */ }
        finally { if (staging >= 0) close(staging); if (fd >= 0) close(fd); }
    }
    private static void Fail(string operation)
    {
        var error = new Win32Exception(Marshal.GetLastPInvokeError());
        throw new IOException("受控文件操作失败（" + operation + "）：" + error.Message + $" (errno={error.NativeErrorCode})", error);
    }
}
