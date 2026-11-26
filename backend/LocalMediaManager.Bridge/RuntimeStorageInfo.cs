using System.Text.RegularExpressions;

namespace LocalMediaManager.Bridge;

public sealed record RuntimeStorageInfoDto(
    bool FnosManaged,
    string DataContainerPath,
    string MediaStorageContainerPath,
    string? HostDataPath,
    string? StoragePool,
    string ChangeMethod);

public static partial class RuntimeStorageInfo
{
    public static RuntimeStorageInfoDto FromEnvironment(string dataRoot, string imageRoot, string? fnosHostDataPath, bool standardDockerMode = false)
    {
        string? hostPath = string.IsNullOrWhiteSpace(fnosHostDataPath) ? null : fnosHostDataPath.Trim();
        Match match = hostPath is null ? Match.Empty : FnosVolumePattern().Match(hostPath.Replace('\\', '/'));
        string? storagePool = match.Success ? $"存储空间 {match.Groups[1].Value}" : null;
        string changeMethod = hostPath is not null
            ? "FnosAppStorage"
            : standardDockerMode
                ? "DockerCompose"
                : "DesktopManaged";
        return new(
            hostPath is not null,
            dataRoot,
            imageRoot,
            hostPath,
            storagePool,
            changeMethod);
    }

    [GeneratedRegex("^/vol(\\d+)(?:/|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FnosVolumePattern();
}
