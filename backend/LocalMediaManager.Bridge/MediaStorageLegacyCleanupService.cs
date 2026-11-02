namespace LocalMediaManager.Bridge;

/// <summary>Removes only the former type-based resource folders after the single-movie-folder format is enabled.</summary>
internal static class MediaStorageLegacyCleanupService
{
    private static readonly string[] LegacyDirectories =
    ["WallCrops", "Posters", "Thumbnails", "Fanart", "Previews", "Screenshots", "GIF", "NFO"];

    public static void DeleteLegacyDirectories(string root)
    {
        if (string.IsNullOrWhiteSpace(root)) return;
        string fullRoot;
        try { fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
        catch { return; }
        if (!Directory.Exists(fullRoot)) return;
        foreach (string directory in LegacyDirectories)
        {
            string path = Path.Combine(fullRoot, directory);
            try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
