using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LocalMediaManager.Bridge;

public sealed record MetadataCompletionReportCleanup(
    int DeletedFiles, long FreedBytes, int FailedFiles, int CheckedFiles,
    IReadOnlyList<string> FailureReasons);

public static class MetadataCompletionReportRetention
{
    public const int RetentionDays = 90;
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

internal static class MetadataCompletionTaskStatus
{
    private static readonly Regex CompletedCount = new(
        @"(?:^|[：；，])\s*完成\s*(?<count>\d+)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string Normalize(string taskType, string status, string? resultJson)
    {
        if (!taskType.Equals("MetadataCompletion", StringComparison.OrdinalIgnoreCase)
            || !status.Equals("Completed", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(resultJson)) return status;
        try {
            using JsonDocument document = JsonDocument.Parse(resultJson);
            if (!document.RootElement.TryGetProperty("items", out JsonElement items)
                || items.ValueKind != JsonValueKind.Array) return status;
            foreach (JsonElement item in items.EnumerateArray()) {
                if (!item.TryGetProperty("status", out JsonElement itemStatus)
                    || !string.Equals(itemStatus.GetString(), "Completed", StringComparison.OrdinalIgnoreCase))
                    return "CompletedWithErrors";
            }
        }
        catch (JsonException) { }
        return status;
    }

    public static string NormalizeSummary(
        string taskType,
        string status,
        string? resultSummary,
        long totalItems)
    {
        if (!taskType.Equals("MetadataCompletion", StringComparison.OrdinalIgnoreCase)
            || !status.Equals("Completed", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(resultSummary)) return status;
        Match match = CompletedCount.Match(resultSummary);
        return match.Success
            && long.TryParse(match.Groups["count"].Value, CultureInfo.InvariantCulture, out long completed)
            && completed < totalItems
                ? "CompletedWithErrors"
                : status;
    }
}
