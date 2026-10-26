using System.Text.RegularExpressions;

namespace LocalMediaManager.Bridge;

public sealed record MetadataCompletionReportCleanup(
    int DeletedFiles, long FreedBytes, int FailedFiles, int CheckedFiles,
    IReadOnlyList<string> FailureReasons);

public static class MetadataCompletionReportRetention
{
    public const int RetentionDays = 90;
    private const int MaximumFilesPerPass = 250;
    private static readonly Regex GeneratedReportName = new(
        @"^metadata-completion-[1-9][0-9]*-[0-9]{8}-[0-9]{6}\.(csv|md)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static MetadataCompletionReportCleanup CleanupExpired(string reportRoot, DateTime? utcNow = null)
    {
        if (!Directory.Exists(reportRoot)
            || (File.GetAttributes(reportRoot) & FileAttributes.ReparsePoint) != 0)
            return new(0, 0, 0, 0, []);

        DateTime cutoff = (utcNow ?? DateTime.UtcNow).AddDays(-RetentionDays);
        int deleted = 0;
        int failed = 0;
        int checkedFiles = 0;
        long freed = 0;
        var failureReasons = new List<string>();
        foreach (string path in Directory.EnumerateFiles(reportRoot, "metadata-completion-*", SearchOption.TopDirectoryOnly))
        {
            if (deleted + failed >= MaximumFilesPerPass) break;
            if (!GeneratedReportName.IsMatch(Path.GetFileName(path))) continue;
            checkedFiles++;
            try
            {
                var file = new FileInfo(path);
                if ((file.Attributes & FileAttributes.ReparsePoint) != 0 || file.LastWriteTimeUtc >= cutoff)
                    continue;
                long bytes = file.Length;
                file.Delete();
                deleted++;
                freed += bytes;
            }
            catch (IOException error) { failed++; failureReasons.Add($"{Path.GetFileName(path)}: {error.GetType().Name}"); }
            catch (UnauthorizedAccessException error) { failed++; failureReasons.Add($"{Path.GetFileName(path)}: {error.GetType().Name}"); }
        }
        return new(deleted, freed, failed, checkedFiles, failureReasons);
    }
}
