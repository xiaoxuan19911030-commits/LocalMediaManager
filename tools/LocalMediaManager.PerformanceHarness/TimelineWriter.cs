using System.Text.Json;

namespace LocalMediaManager.PerformanceHarness;

public sealed class TimelineWriter : IDisposable
{
    private readonly StreamWriter writer;
    private readonly object gate = new();
    private readonly JsonSerializerOptions jsonOptions = new(JsonSerializerDefaults.Web);

    public TimelineWriter(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        writer = new StreamWriter(path, append: false, new System.Text.UTF8Encoding(false)) { AutoFlush = true };
    }

    public void Write(TimelineEvent value)
    {
        TimelineEvent safe = value with
        {
            Category = Sanitize(value.Category),
            Stage = Sanitize(value.Stage),
            Event = Sanitize(value.Event),
            ErrorType = string.IsNullOrWhiteSpace(value.ErrorType) ? null : Sanitize(value.ErrorType)
        };
        lock (gate) writer.WriteLine(JsonSerializer.Serialize(safe, jsonOptions));
    }

    public void Dispose() => writer.Dispose();

    private static string Sanitize(string value) => value.Replace("\\", "/", StringComparison.Ordinal).Contains(":/", StringComparison.Ordinal)
        ? "REDACTED"
        : value.Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", string.Empty, StringComparison.Ordinal);
}
