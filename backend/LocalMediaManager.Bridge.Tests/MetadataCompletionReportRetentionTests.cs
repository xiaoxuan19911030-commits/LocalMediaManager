using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class MetadataCompletionReportRetentionTests
{
    [Fact]
    public void OnlyExpiredGeneratedReportsAreRemoved()
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-report-retention-test", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            DateTime now = new(2026, 10, 26, 12, 0, 0, DateTimeKind.Utc);
            string oldCsv = Create("metadata-completion-101-20260101-120000.csv", now.AddDays(-91));
            string oldMarkdown = Create("metadata-completion-101-20260101-120000.md", now.AddDays(-91));
            string recentReport = Create("metadata-completion-102-20261026-120000.csv", now.AddDays(-2));
            string userCsv = Create("metadata-manual-catalog.csv", now.AddDays(-200));
            string similarName = Create("metadata-completion-103-20260101-120000.csv.backup", now.AddDays(-200));

            MetadataCompletionReportCleanup result = MetadataCompletionReportRetention.CleanupExpired(root, now);

            Assert.Equal(2, result.DeletedFiles);
            Assert.Equal(0, result.FailedFiles);
            Assert.False(File.Exists(oldCsv)); Assert.False(File.Exists(oldMarkdown));
            Assert.True(File.Exists(recentReport)); Assert.True(File.Exists(userCsv));
            Assert.True(File.Exists(similarName));

            string Create(string name, DateTime writtenAt)
            {
                string path = Path.Combine(root, name);
                File.WriteAllText(path, "test report");
                File.SetLastWriteTimeUtc(path, writtenAt);
                return path;
            }
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
