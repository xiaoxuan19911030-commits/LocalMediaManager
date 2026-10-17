using System.Globalization;

namespace LocalMediaManager.Bridge;

// List retention only. Recovery records and diagnostic logs remain intact.
public static class DeleteTaskHistory
{
    public static bool IsVisible(string type, string status, string? completedAt,
        string? error, long total, long completed, DateTimeOffset now)
    {
        if (type is not ("DeleteMedia" or "DeleteMetadata")) return true;
        int minutes = status switch {
            "Completed" when completed >= total && string.IsNullOrWhiteSpace(error) => 30,
            "Failed" or "CompletedWithErrors" => 120,
            _ => 0,
        };
        // CreatedAt/UpdatedAt do not prove when a task reached its final state.
        if (minutes == 0 || !DateTimeOffset.TryParse(completedAt, CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out var ended)) return true;
        return now - ended < TimeSpan.FromMinutes(minutes);
    }
}
