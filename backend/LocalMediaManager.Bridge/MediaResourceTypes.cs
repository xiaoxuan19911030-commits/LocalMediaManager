namespace LocalMediaManager.Bridge;

/// <summary>
/// Single classification for media resources stored under MediaStorage.
/// Health analysis and repair must not maintain separate filename rules.
/// </summary>
internal static class MediaResourceTypes
{
    public static readonly string[] Repair = ["Poster", "Fanart", "Preview", "Screenshot", "NFO"];

    public static readonly string[] Health = ["Poster", "Fanart", "Thumbnail", "GeneratedCard", "Preview", "Screenshot", "GIF", "NFO"];

    public static string? ClassifyFile(string file)
    {
        string name = Path.GetFileNameWithoutExtension(file);
        if (name.EndsWith("-poster", StringComparison.OrdinalIgnoreCase)) return "Poster";
        if (name.EndsWith("-thumb", StringComparison.OrdinalIgnoreCase)) return "Thumbnail";
        if (name.EndsWith("-fanart", StringComparison.OrdinalIgnoreCase)) return "Fanart";
        if (name.EndsWith("-wallcrop", StringComparison.OrdinalIgnoreCase)) return "GeneratedCard";
        if (name.Contains("-preview-", StringComparison.OrdinalIgnoreCase)) return "Preview";
        if (name.Contains("-screenshot-", StringComparison.OrdinalIgnoreCase)) return "Screenshot";
        if (Path.GetExtension(file).Equals(".nfo", StringComparison.OrdinalIgnoreCase)) return "NFO";
        if (Path.GetExtension(file).Equals(".gif", StringComparison.OrdinalIgnoreCase)) return "GIF";
        return null;
    }
}
