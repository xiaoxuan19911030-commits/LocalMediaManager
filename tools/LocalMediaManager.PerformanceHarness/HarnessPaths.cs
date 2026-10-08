using System.Text.RegularExpressions;

namespace LocalMediaManager.PerformanceHarness;

public sealed record HarnessPaths(string TestRoot, string TempRoot)
{
    public string ResultsRoot => Path.Combine(TestRoot, "Results");

    public string WorkRoot => Path.Combine(TestRoot, "Work");

    public static HarnessPaths CreateDefault() => new(
        @"D:\自用软件\测试目录\本地媒体管理器\PerformanceHarness",
        @"D:\自用软件\临时目录\本地媒体管理器\PerformanceHarness");

    public HarnessPaths Normalize()
    {
        return this with
        {
            TestRoot = NormalizeRoot(TestRoot),
            TempRoot = NormalizeRoot(TempRoot)
        };
    }

    public void ValidateOrThrow()
    {
        HarnessSafety.ValidateRoot(TestRoot, "testRoot");
        HarnessSafety.ValidateRoot(TempRoot, "tempRoot");
        if (string.Equals(TestRoot, TempRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("testRoot and tempRoot must be separate roots.");

        HarnessSafety.EnsureWithin(TestRoot, ResultsRoot, "resultsRoot");
        HarnessSafety.EnsureWithin(TestRoot, WorkRoot, "workRoot");
    }

    private static string NormalizeRoot(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Isolation root cannot be empty.");
        return Path.GetFullPath(value.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
    }
}

public static class HarnessSafety
{
    private static readonly string[] ForbiddenRoots =
    [
        @"D:\自用软件\部署安装目录\本地媒体管理器",
        @"D:\自用软件\源代码目录\本地媒体管理器",
        @"D:\Local Media Manager Next",
        @"D:\Local Media Manager Next Data",
        @"/data",
        @"/media",
        @"/vol"
    ];

    public static void ValidateRoot(string path, string label)
    {
        RejectSpecialPrefix(path, label);
        string full = Path.GetFullPath(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (Path.IsPathRooted(full) is false) throw new InvalidOperationException($"{label} must be rooted.");
        if (full.StartsWith(@"\\", StringComparison.Ordinal))
            throw new InvalidOperationException($"{label} cannot be a UNC/NAS path.");
        foreach (string forbidden in ForbiddenRoots)
        {
            string normalized = Path.GetFullPath(forbidden.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (IsSameOrDescendant(full, normalized))
                throw new InvalidOperationException($"{label} points to a forbidden production/NAS root.");
        }
    }

    public static string EnsureWithin(string root, string candidate, string label)
    {
        RejectSpecialPrefix(candidate, label);
        string normalizedRoot = Path.GetFullPath(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        string normalizedCandidate = Path.GetFullPath(candidate);
        if (!IsSameOrDescendant(normalizedCandidate, normalizedRoot))
            throw new InvalidOperationException($"{label} is outside the isolated root.");
        foreach (string forbidden in ForbiddenRoots)
        {
            string normalizedForbidden = Path.GetFullPath(forbidden.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (IsSameOrDescendant(normalizedCandidate, normalizedForbidden))
                throw new InvalidOperationException($"{label} points to a forbidden production/NAS path.");
        }
        return normalizedCandidate;
    }

    public static void ValidateFixturePaths(HarnessPaths roots, string databasePath, string mediaPath, string imagePath, string cachePath)
    {
        roots.ValidateOrThrow();
        EnsureWithin(roots.TestRoot, databasePath, "databasePath");
        EnsureWithin(roots.TestRoot, mediaPath, "mediaPath");
        EnsureWithin(roots.TestRoot, imagePath, "imagePath");
        EnsureWithin(roots.TestRoot, cachePath, "cachePath");
    }

    private static bool IsSameOrDescendant(string candidate, string root)
    {
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return string.Equals(candidate, root, comparison) || candidate.StartsWith(root + Path.DirectorySeparatorChar, comparison);
    }

    private static void RejectSpecialPrefix(string path, string label)
    {
        string trimmed = path.Trim();
        if (trimmed.StartsWith("/data", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("/media", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("/vol", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"{label} points to a forbidden NAS container path.");
        if (trimmed.StartsWith("\\\\", StringComparison.Ordinal))
            throw new InvalidOperationException($"{label} cannot be a UNC/NAS path.");
    }
}
