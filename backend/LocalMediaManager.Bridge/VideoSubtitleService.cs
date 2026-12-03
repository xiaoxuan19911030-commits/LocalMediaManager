using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record VideoSubtitleTrackDto(
    int Index,
    string Label,
    string Language,
    string Format,
    string FileName,
    string Url,
    string Source = "sidecar",
    bool Deletable = false);

public sealed record VideoSubtitleListDto(
    IReadOnlyList<VideoSubtitleTrackDto> Items);

public sealed record DiscoveredSubtitleFile(
    string FilePath,
    string FileName,
    string Extension,
    string Label,
    string Language,
    int LanguagePriority,
    string Source = "sidecar",
    long LastWriteTicks = 0);

public sealed class VideoSubtitleService(
    string databasePath,
    FfmpegLocator ffmpegLocator,
    FfmpegPluginSettingsService ffmpegSettings,
    ResourceAccessTicketService tickets,
    MediaStoragePathResolver? mediaStorage = null)
{
    private const long MaxSubtitleFileBytes = 10L * 1024 * 1024;

    private static readonly HashSet<string> SupportedSubtitleExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".vtt", ".srt", ".ass", ".ssa"
    };

    private static readonly Regex SrtTimeRangeRegex = new(
        @"^(?<start>(?:\d{1,3}:)?\d{1,2}:\d{2}[,.]\d{1,3})\s*-->\s*(?<end>(?:\d{1,3}:)?\d{1,2}:\d{2}[,.]\d{1,3})(?<rest>.*)$",
        RegexOptions.CultureInvariant);

    private static readonly Regex AssOverrideTagRegex = new(@"\{[^}]*\}", RegexOptions.CultureInvariant);

    public async Task<VideoSubtitleListDto> ListAsync(long movieId, long? mediaFileId, CancellationToken token)
    {
        MovieVideoContext? context = await ResolveMovieVideoContextAsync(movieId, mediaFileId, token);
        if (context is null)
            return new([]);

        IReadOnlyList<DiscoveredSubtitleFile> discovered = await DiscoverAllSubtitlesAsync(movieId, context, token);
        if (discovered.Count == 0)
            return new([]);

        var ticket = tickets.Issue(movieId, "subtitle", ResourceAccessTicketService.DefaultImageLifetime, "subtitle");
        string fileQuery = context.MediaFileId > 0 ? $"mediaFileId={context.MediaFileId}&" : "";
        var items = new List<VideoSubtitleTrackDto>(discovered.Count);
        for (int i = 0; i < discovered.Count; i++)
        {
            DiscoveredSubtitleFile sub = discovered[i];
            string url = $"/api/videos/{movieId}/subtitles/{i}/content?{fileQuery}v={sub.LastWriteTicks}&ticket={Uri.EscapeDataString(ticket.Token)}";
            bool deletable = string.Equals(sub.Source, "managed", StringComparison.OrdinalIgnoreCase);
            items.Add(new(i, sub.Label, sub.Language, sub.Extension.TrimStart('.').ToUpperInvariant(), sub.FileName, url, sub.Source, deletable));
        }
        return new(items);
    }

    public async Task<string?> ReadWebVttContentAsync(
        long movieId,
        long? mediaFileId,
        int index,
        double offsetSeconds,
        CancellationToken token)
    {
        if (index < 0) return null;
        MovieVideoContext? context = await ResolveMovieVideoContextAsync(movieId, mediaFileId, token);
        if (context is null) return null;

        IReadOnlyList<DiscoveredSubtitleFile> discovered = await DiscoverAllSubtitlesAsync(movieId, context, token);
        if (index >= discovered.Count) return null;

        DiscoveredSubtitleFile track = discovered[index];
        if (!File.Exists(track.FilePath)) return null;

        double safeOffset = double.IsFinite(offsetSeconds) && offsetSeconds > 0 ? offsetSeconds : 0d;
        string? ffmpegPath = await ResolveFfmpegPathAsync(token);
        return await ReadAndConvertFileToWebVttAsync(track.FilePath, track.Extension, safeOffset, ffmpegPath, token);
    }

    public async Task<VideoSubtitleListDto> UploadManagedSubtitleAsync(
        long movieId,
        long? mediaFileId,
        string originalFileName,
        Stream content,
        long contentLength,
        CancellationToken token)
    {
        if (mediaStorage is null)
            throw new PlatformNotSupportedException("当前环境未配置媒体资源存储服务。");
        if (contentLength <= 0)
            throw new ArgumentException("字幕文件不能为空。");
        if (contentLength > MaxSubtitleFileBytes)
            throw new ArgumentException("字幕文件不能超过 10 MB。");

        string rawName = Path.GetFileName((originalFileName ?? string.Empty).Trim());
        string ext = Path.GetExtension(rawName).ToLowerInvariant();
        if (!SupportedSubtitleExtensions.Contains(ext))
            throw new ArgumentException("仅支持 .srt、.ass、.ssa、.vtt 格式的字幕文件。");

        MovieVideoContext? context = await ResolveMovieVideoContextAsync(movieId, mediaFileId, token);
        if (context is null)
            throw new KeyNotFoundException("影片不存在。");

        string stem = SanitizeSubtitleStem(Path.GetFileNameWithoutExtension(rawName));
        string targetDir = await mediaStorage.ResolveMovieSubtitleDirectoryAsync(movieId, token);
        Directory.CreateDirectory(targetDir);

        string targetPath = ResolveUniqueSubtitlePath(targetDir, stem, ext);
        string tempPath = Path.Combine(targetDir, $".{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
            {
                await content.CopyToAsync(fs, token);
            }
            if (new FileInfo(tempPath).Length == 0)
                throw new ArgumentException("字幕文件不能为空。");
            File.Move(tempPath, targetPath);
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            throw;
        }

        return await ListAsync(movieId, mediaFileId, token);
    }

    public async Task<VideoSubtitleListDto> DeleteManagedSubtitleAsync(
        long movieId,
        long? mediaFileId,
        string fileName,
        CancellationToken token)
    {
        if (mediaStorage is null)
            throw new PlatformNotSupportedException("当前环境未配置媒体资源存储服务。");

        string trimmed = (fileName ?? string.Empty).Trim();
        if (trimmed.Length == 0
            || trimmed.Contains('/')
            || trimmed.Contains('\\')
            || trimmed.Contains("..", StringComparison.Ordinal)
            || !string.Equals(trimmed, Path.GetFileName(trimmed), StringComparison.Ordinal)
            || !SupportedSubtitleExtensions.Contains(Path.GetExtension(trimmed)))
        {
            throw new ArgumentException("字幕文件名无效。");
        }

        IReadOnlyList<string> dirs = await mediaStorage.ResolveMovieSubtitleDirectoriesAsync(movieId, token);
        string? deletedPath = null;
        foreach (string dir in dirs)
        {
            if (!Directory.Exists(dir)) continue;
            string candidate = Path.Combine(dir, trimmed);
            string fullDir = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string fullCandidate = Path.GetFullPath(candidate);
            if (!fullCandidate.StartsWith(fullDir, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                continue;
            if (!File.Exists(fullCandidate)) continue;
            var info = new FileInfo(fullCandidate);
            if (info.LinkTarget is not null) continue;
            info.Delete();
            deletedPath = fullCandidate;
            break;
        }

        if (deletedPath is null)
            throw new KeyNotFoundException("未找到对应的托管字幕文件。");

        return await ListAsync(movieId, mediaFileId, token);
    }

    private async Task<IReadOnlyList<DiscoveredSubtitleFile>> DiscoverAllSubtitlesAsync(
        long movieId,
        MovieVideoContext context,
        CancellationToken token)
    {
        string videoStem = !string.IsNullOrWhiteSpace(context.FilePath)
            ? Path.GetFileNameWithoutExtension(context.FilePath)
            : MetadataNamingPolicy.NormalizeMovieNumber(context.MovieCode, movieId);

        IReadOnlyList<DiscoveredSubtitleFile> managed = await DiscoverManagedSubtitlesAsync(movieId, videoStem, token);
        IReadOnlyList<DiscoveredSubtitleFile> sidecar = !string.IsNullOrWhiteSpace(context.FilePath) && File.Exists(context.FilePath)
            ? DiscoverSidecarSubtitles(context.FilePath, context.MovieCode)
            : [];

        if (managed.Count == 0) return sidecar;
        if (sidecar.Count == 0) return managed;

        var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var merged = new List<DiscoveredSubtitleFile>(managed.Count + sidecar.Count);
        foreach (DiscoveredSubtitleFile item in managed.Concat(sidecar))
        {
            if (seen.Add(Path.GetFullPath(item.FilePath)))
                merged.Add(item);
        }

        return merged
            .OrderBy(item => item.LanguagePriority)
            .ThenBy(item => string.Equals(item.Source, "managed", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(item => item.FileName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private async Task<IReadOnlyList<DiscoveredSubtitleFile>> DiscoverManagedSubtitlesAsync(
        long movieId,
        string videoStem,
        CancellationToken token)
    {
        if (mediaStorage is null) return [];
        IReadOnlyList<string> dirs;
        try
        {
            dirs = await mediaStorage.ResolveMovieSubtitleDirectoriesAsync(movieId, token);
        }
        catch (OperationCanceledException) { throw; }
        catch { return []; }

        var result = new List<DiscoveredSubtitleFile>();
        var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (string dir in dirs)
        {
            if (!Directory.Exists(dir)) continue;
            IEnumerable<FileInfo> files;
            try
            {
                files = new DirectoryInfo(dir).EnumerateFiles();
            }
            catch
            {
                continue;
            }
            foreach (FileInfo file in files)
            {
                token.ThrowIfCancellationRequested();
                if (file.LinkTarget is not null) continue;
                if (!SupportedSubtitleExtensions.Contains(file.Extension)) continue;
                string full = Path.GetFullPath(file.FullName);
                if (!seen.Add(full)) continue;
                (string label, string lang, int priority) = DetectLanguageAndLabel(file.Name, videoStem, file.Extension, source: "managed");
                result.Add(new DiscoveredSubtitleFile(full, file.Name, file.Extension, label, lang, priority, "managed", file.LastWriteTimeUtc.Ticks));
            }
        }
        return result
            .OrderBy(item => item.LanguagePriority)
            .ThenBy(item => item.FileName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    internal static IReadOnlyList<DiscoveredSubtitleFile> DiscoverSidecarSubtitles(string videoPath, string? movieCode = null)
    {
        if (string.IsNullOrWhiteSpace(videoPath)) return [];
        string? directory = Path.GetDirectoryName(videoPath);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return [];

        string videoStem = Path.GetFileNameWithoutExtension(videoPath);
        string[] allFiles;
        try
        {
            allFiles = Directory.GetFiles(directory);
        }
        catch
        {
            return [];
        }

        var subtitleCandidates = new List<string>();
        int siblingVideoCount = 0;
        foreach (string candidate in allFiles)
        {
            string ext = Path.GetExtension(candidate);
            if (SupportedSubtitleExtensions.Contains(ext))
                subtitleCandidates.Add(candidate);
            else if (MediaFileExtensions.IsPlayableVideoFile(candidate))
                siblingVideoCount++;
        }

        if (subtitleCandidates.Count == 0) return [];

        List<string> matched = subtitleCandidates
            .Where(sub =>
            {
                string subStem = Path.GetFileNameWithoutExtension(sub);
                return MatchesVideoStem(subStem, videoStem) || MatchesMovieCode(subStem, movieCode);
            })
            .ToList();

        if (matched.Count == 0 && siblingVideoCount <= 1)
            matched = subtitleCandidates;

        return matched
            .Select(path =>
            {
                string fileName = Path.GetFileName(path);
                string ext = Path.GetExtension(path);
                long ticks = 0;
                try { ticks = File.GetLastWriteTimeUtc(path).Ticks; } catch { }
                (string label, string lang, int priority) = DetectLanguageAndLabel(fileName, videoStem, ext);
                return new DiscoveredSubtitleFile(path, fileName, ext, label, lang, priority, "sidecar", ticks);
            })
            .OrderBy(item => item.LanguagePriority)
            .ThenBy(item => item.FileName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool MatchesVideoStem(string subStem, string videoStem)
    {
        if (string.IsNullOrEmpty(videoStem)) return false;
        if (subStem.Equals(videoStem, StringComparison.OrdinalIgnoreCase)) return true;
        if (!subStem.StartsWith(videoStem, StringComparison.OrdinalIgnoreCase)) return false;
        if (subStem.Length == videoStem.Length) return true;
        char next = subStem[videoStem.Length];
        return next is '.' or '_' or '-' or ' ';
    }

    internal static bool MatchesMovieCode(string subStem, string? movieCode)
    {
        if (string.IsNullOrWhiteSpace(subStem) || string.IsNullOrWhiteSpace(movieCode)) return false;
        string normalized = MetadataNamingPolicy.NormalizeMovieNumberOrEmpty(movieCode);
        if (normalized.Length == 0) return false;
        string[] tokens = Regex.Matches(normalized, @"[A-Za-z0-9]+", RegexOptions.CultureInvariant)
            .Select(m => m.Value)
            .ToArray();
        if (tokens.Length == 0 || tokens.Sum(t => t.Length) < 3) return false;

        string inner = tokens.Length == 1
            ? Regex.Escape(tokens[0])
            : string.Join(@"[-_\s]?", tokens.Select(Regex.Escape));
        string pattern = $"(?<![A-Za-z0-9]){inner}(?![A-Za-z0-9])";
        return Regex.IsMatch(subStem, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    internal static (string Label, string Language, int Priority) DetectLanguageAndLabel(
        string fileName,
        string videoStem,
        string extension,
        string source = "sidecar")
    {
        string stem = Path.GetFileNameWithoutExtension(fileName);
        string suffix = stem.StartsWith(videoStem, StringComparison.OrdinalIgnoreCase)
            ? stem[videoStem.Length..].TrimStart('.', '_', '-', ' ')
            : stem;
        string tokenLower = suffix.ToLowerInvariant();
        string fullLower = fileName.ToLowerInvariant();
        string extUpper = extension.TrimStart('.').ToUpperInvariant();

        if (ContainsAny(fullLower, ".chs", "_chs", "-chs", ".sc", "_sc", "简体", "简中"))
            return ($"简体中文 ({extUpper})", "zh", 0);
        if (ContainsAny(fullLower, ".cht", "_cht", "-cht", ".tc", "_tc", "繁体", "繁中"))
            return ($"繁体中文 ({extUpper})", "zh", 1);
        if (ContainsAny(tokenLower, "zh", "cn", "chi", "zho", "中文", "中字")
            || ContainsAny(fullLower, ".zh.", ".cn.", ".chi.", ".zh-", "中文", "中字"))
            return ($"中文字幕 ({extUpper})", "zh", 2);
        if (ContainsAny(tokenLower, "ja", "jp", "jpn", "日文", "日字")
            || ContainsAny(fullLower, ".ja.", ".jp.", ".jpn.", "日文"))
            return ($"日文字幕 ({extUpper})", "ja", 3);
        if (ContainsAny(tokenLower, "en", "eng", "英文")
            || ContainsAny(fullLower, ".en.", ".eng."))
            return ($"英文字幕 ({extUpper})", "en", 4);

        string friendly = string.IsNullOrWhiteSpace(suffix)
            ? (string.Equals(source, "managed", StringComparison.OrdinalIgnoreCase) ? $"托管字幕 ({extUpper})" : $"外挂字幕 ({extUpper})")
            : $"{suffix} ({extUpper})";
        return (friendly, "und", 5);
    }

    private static string SanitizeSubtitleStem(string? stem)
    {
        string clean = string.Concat((stem ?? string.Empty).Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).Trim();
        while (clean.EndsWith('.') || clean.EndsWith(' ')) clean = clean[..^1];
        if (string.IsNullOrWhiteSpace(clean) || clean is "." or "..") return "subtitle";
        return clean.Length > 120 ? clean[..120].TrimEnd('.', ' ') : clean;
    }

    private static string ResolveUniqueSubtitlePath(string directory, string stem, string extension)
    {
        string candidate = Path.Combine(directory, stem + extension);
        if (!File.Exists(candidate)) return candidate;
        for (int index = 2; index < 10_000; index++)
        {
            string numbered = Path.Combine(directory, $"{stem}-{index}{extension}");
            if (!File.Exists(numbered)) return numbered;
        }
        return Path.Combine(directory, $"{stem}-{Guid.NewGuid():N}{extension}");
    }

    private static bool ContainsAny(string text, params string[] needles) =>
        needles.Any(needle => text.Contains(needle, StringComparison.OrdinalIgnoreCase));

    internal static string ConvertToWebVtt(string rawText, string extension, double offsetSeconds = 0)
    {
        string ext = (extension ?? ".srt").Trim().ToLowerInvariant();
        double safeOffset = double.IsFinite(offsetSeconds) && offsetSeconds > 0 ? offsetSeconds : 0d;

        return ext switch
        {
            ".ass" or ".ssa" => ConvertAssToWebVtt(rawText, safeOffset),
            ".vtt" => ShiftWebVtt(rawText, safeOffset),
            _ => ConvertSrtToWebVtt(rawText, safeOffset),
        };
    }

    private static string ConvertSrtToWebVtt(string rawText, double offsetSeconds)
    {
        string normalized = NormalizeLineEndings(StripBom(rawText));
        string[] blocks = Regex.Split(normalized.Trim(), @"\n\s*\n");
        var cues = new List<SubtitleCue>(blocks.Length);

        foreach (string block in blocks)
        {
            string[] lines = block.Split('\n');
            int timeLineIndex = -1;
            Match? match = null;
            for (int i = 0; i < Math.Min(lines.Length, 3); i++)
            {
                Match candidate = SrtTimeRangeRegex.Match(lines[i].Trim());
                if (candidate.Success)
                {
                    timeLineIndex = i;
                    match = candidate;
                    break;
                }
            }
            if (match is null || timeLineIndex < 0) continue;

            if (!TryParseTimestamp(match.Groups["start"].Value, out double start)
                || !TryParseTimestamp(match.Groups["end"].Value, out double end))
                continue;

            string text = string.Join("\n", lines.Skip(timeLineIndex + 1)).TrimEnd();
            if (string.IsNullOrWhiteSpace(text)) continue;

            double shiftedEnd = end - offsetSeconds;
            if (shiftedEnd <= 0.01d) continue;
            double shiftedStart = Math.Max(0d, start - offsetSeconds);
            if (shiftedEnd <= shiftedStart) continue;

            cues.Add(new(shiftedStart, shiftedEnd, text));
        }

        return FormatWebVtt(cues);
    }

    private static string ShiftWebVtt(string rawText, double offsetSeconds)
    {
        string normalized = NormalizeLineEndings(StripBom(rawText));
        if (offsetSeconds <= 0.001d)
            return normalized.StartsWith("WEBVTT", StringComparison.OrdinalIgnoreCase)
                ? normalized
                : "WEBVTT\n\n" + normalized.TrimStart();

        var output = new StringBuilder();
        output.AppendLine("WEBVTT");
        output.AppendLine();

        string[] blocks = Regex.Split(normalized.Trim(), @"\n\s*\n");
        foreach (string block in blocks)
        {
            string trimmed = block.Trim();
            if (trimmed.StartsWith("WEBVTT", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("NOTE", StringComparison.OrdinalIgnoreCase))
                continue;

            string[] lines = block.Split('\n');
            int timeIdx = -1;
            Match? match = null;
            for (int i = 0; i < Math.Min(lines.Length, 2); i++)
            {
                Match candidate = SrtTimeRangeRegex.Match(lines[i].Trim());
                if (candidate.Success)
                {
                    timeIdx = i;
                    match = candidate;
                    break;
                }
            }
            if (match is null || timeIdx < 0) continue;
            if (!TryParseTimestamp(match.Groups["start"].Value, out double start)
                || !TryParseTimestamp(match.Groups["end"].Value, out double end))
                continue;

            double shiftedEnd = end - offsetSeconds;
            if (shiftedEnd <= 0.01d) continue;
            double shiftedStart = Math.Max(0d, start - offsetSeconds);
            if (shiftedEnd <= shiftedStart) continue;

            string settings = match.Groups["rest"].Value;
            output.Append(FormatVttTimestamp(shiftedStart))
                  .Append(" --> ")
                  .Append(FormatVttTimestamp(shiftedEnd))
                  .AppendLine(settings);
            for (int i = timeIdx + 1; i < lines.Length; i++)
                output.AppendLine(lines[i]);
            output.AppendLine();
        }
        return output.ToString();
    }

    private static string ConvertAssToWebVtt(string rawText, double offsetSeconds)
    {
        string normalized = NormalizeLineEndings(StripBom(rawText));
        string[] lines = normalized.Split('\n');
        bool inEvents = false;
        string[]? formatColumns = null;
        int startIdx = -1;
        int endIdx = -1;
        int textIdx = -1;
        var cues = new List<SubtitleCue>();

        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                inEvents = line.Equals("[Events]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inEvents) continue;

            if (line.StartsWith("Format:", StringComparison.OrdinalIgnoreCase))
            {
                formatColumns = line["Format:".Length..]
                    .Split(',')
                    .Select(col => col.Trim())
                    .ToArray();
                startIdx = Array.FindIndex(formatColumns, c => c.Equals("Start", StringComparison.OrdinalIgnoreCase));
                endIdx = Array.FindIndex(formatColumns, c => c.Equals("End", StringComparison.OrdinalIgnoreCase));
                textIdx = Array.FindIndex(formatColumns, c => c.Equals("Text", StringComparison.OrdinalIgnoreCase));
                continue;
            }

            if (!line.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase))
                continue;

            if (formatColumns is null || startIdx < 0 || endIdx < 0 || textIdx < 0)
            {
                // Standard ASS/SSA dialogue column defaults
                startIdx = 1;
                endIdx = 2;
                textIdx = 9;
                formatColumns = new string[10];
            }

            int fieldCount = Math.Max(formatColumns.Length, textIdx + 1);
            string body = line["Dialogue:".Length..].TrimStart();
            string[] parts = body.Split(',', fieldCount);
            if (parts.Length <= textIdx) continue;

            if (!TryParseTimestamp(parts[startIdx].Trim(), out double start)
                || !TryParseTimestamp(parts[endIdx].Trim(), out double end))
                continue;

            string cleanedText = AssOverrideTagRegex.Replace(parts[textIdx], "")
                .Replace(@"\N", "\n", StringComparison.OrdinalIgnoreCase)
                .Replace(@"\h", " ", StringComparison.OrdinalIgnoreCase)
                .Trim();
            if (string.IsNullOrWhiteSpace(cleanedText)) continue;

            double shiftedEnd = end - offsetSeconds;
            if (shiftedEnd <= 0.01d) continue;
            double shiftedStart = Math.Max(0d, start - offsetSeconds);
            if (shiftedEnd <= shiftedStart) continue;

            cues.Add(new(shiftedStart, shiftedEnd, cleanedText));
        }

        cues.Sort((a, b) => a.Start.CompareTo(b.Start));
        return FormatWebVtt(cues);
    }

    private static string FormatWebVtt(IReadOnlyList<SubtitleCue> cues)
    {
        var sb = new StringBuilder();
        sb.AppendLine("WEBVTT");
        sb.AppendLine();
        foreach (SubtitleCue cue in cues)
        {
            sb.Append(FormatVttTimestamp(cue.Start))
              .Append(" --> ")
              .AppendLine(FormatVttTimestamp(cue.End));
            sb.AppendLine(cue.Text);
            sb.AppendLine();
        }
        return sb.ToString();
    }

    internal static bool TryParseTimestamp(string raw, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string normalized = raw.Trim().Replace(',', '.');
        string[] segments = normalized.Split(':');
        if (segments.Length is < 2 or > 3) return false;

        int offset = segments.Length == 3 ? 0 : -1;
        int hours = 0;
        if (segments.Length == 3 && !int.TryParse(segments[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out hours))
            return false;
        if (!int.TryParse(segments[1 + offset], NumberStyles.Integer, CultureInfo.InvariantCulture, out int minutes))
            return false;

        string secPart = segments[2 + offset];
        string[] secPieces = secPart.Split('.', 2);
        if (!int.TryParse(secPieces[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int wholeSec))
            return false;

        int ms = 0;
        if (secPieces.Length == 2 && secPieces[1].Length > 0)
        {
            string frac = secPieces[1];
            if (frac.Length == 1) frac += "00";
            else if (frac.Length == 2) frac += "0";
            else if (frac.Length > 3) frac = frac[..3];
            if (!int.TryParse(frac, NumberStyles.Integer, CultureInfo.InvariantCulture, out ms))
                return false;
        }

        seconds = (hours * 3600d) + (minutes * 60d) + wholeSec + (ms / 1000d);
        return double.IsFinite(seconds) && seconds >= 0d;
    }

    internal static string FormatVttTimestamp(double seconds)
    {
        long totalMs = Math.Max(0L, (long)Math.Round(seconds * 1000d, MidpointRounding.AwayFromZero));
        long hrs = totalMs / 3_600_000L;
        long mins = (totalMs % 3_600_000L) / 60_000L;
        long secs = (totalMs % 60_000L) / 1000L;
        long ms = totalMs % 1000L;
        return $"{hrs:00}:{mins:00}:{secs:00}.{ms:000}";
    }

    private static string StripBom(string value) =>
        value.Length > 0 && value[0] == '\uFEFF' ? value[1..] : value;

    private static string NormalizeLineEndings(string value) =>
        value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private async Task<string> ReadAndConvertFileToWebVttAsync(
        string filePath,
        string extension,
        double offsetSeconds,
        string? ffmpegPath,
        CancellationToken token)
    {
        byte[] bytes = await File.ReadAllBytesAsync(filePath, token);
        string? decoded = TryDecodeUnicodeBytes(bytes);
        if (decoded is not null)
            return ConvertToWebVtt(decoded, extension, offsetSeconds);

        if (!string.IsNullOrWhiteSpace(ffmpegPath))
        {
            foreach (string charset in new[] { "GB18030", "SHIFT_JIS" })
            {
                string? vtt = await TryConvertWithFfmpegAsync(ffmpegPath!, filePath, charset, token);
                if (!string.IsNullOrWhiteSpace(vtt))
                    return offsetSeconds > 0.001d ? ShiftWebVtt(vtt, offsetSeconds) : vtt;
            }
        }

        return ConvertToWebVtt(Encoding.Latin1.GetString(bytes), extension, offsetSeconds);
    }

    private static string? TryDecodeUnicodeBytes(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static async Task<string?> TryConvertWithFfmpegAsync(
        string ffmpegPath,
        string subtitlePath,
        string charset,
        CancellationToken token)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        var startInfo = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (string arg in new[] { "-hide_banner", "-loglevel", "error", "-sub_charenc", charset, "-i", subtitlePath, "-f", "webvtt", "pipe:1" })
            startInfo.ArgumentList.Add(arg);

        using Process? process = Process.Start(startInfo);
        if (process is null) return null;
        try { process.StandardInput.Close(); } catch { }
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(cts.Token);
        Task<string> stderrTask = process.StandardError.ReadToEndAsync(cts.Token);
        try
        {
            await process.WaitForExitAsync(cts.Token);
            string output = await stdoutTask;
            _ = await stderrTask;
            return process.ExitCode == 0 && output.Contains("WEBVTT", StringComparison.OrdinalIgnoreCase) ? output : null;
        }
        catch
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            return null;
        }
    }

    private async Task<string?> ResolveFfmpegPathAsync(CancellationToken token)
    {
        string? configured = null;
        try
        {
            FfmpegPluginSettingsDto dto = await ffmpegSettings.ReadAsync(token);
            configured = dto.ExecutablePath;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Ignore settings errors and probe default locations.
        }
        FfmpegLookupResult lookup = ffmpegLocator.Locate(configured);
        return lookup.Found && !string.IsNullOrWhiteSpace(lookup.Path) ? lookup.Path : null;
    }

    private async Task<MovieVideoContext?> ResolveMovieVideoContextAsync(long movieId, long? mediaFileId, CancellationToken token)
    {
        if (!File.Exists(databasePath)) return null;
        using (SqlitePriority.EnterForeground())
        {
            await using SqliteConnection connection = await SqlitePriority.OpenAsync(databasePath, SqliteOpenMode.ReadOnly, token);
            string? movieCode = null;
            await using (SqliteCommand movieCmd = connection.CreateCommand())
            {
                movieCmd.CommandText = "SELECT COALESCE(Code,'') FROM Movies WHERE Id=$movieId LIMIT 1";
                movieCmd.Parameters.AddWithValue("$movieId", movieId);
                object? rawCode = await movieCmd.ExecuteScalarAsync(token);
                if (rawCode is null) return null;
                movieCode = rawCode.ToString();
            }

            await using SqliteCommand command = connection.CreateCommand();
            if (mediaFileId is > 0)
            {
                command.CommandText = """
                    SELECT Id, COALESCE(FilePath,'')
                      FROM MediaFiles
                     WHERE Id=$fileId AND MovieId=$movieId AND MediaType='Video' AND COALESCE(ExistsState,'')<>'Missing'
                     LIMIT 1
                    """;
                command.Parameters.AddWithValue("$fileId", mediaFileId.Value);
                command.Parameters.AddWithValue("$movieId", movieId);
            }
            else
            {
                command.CommandText = """
                    SELECT Id, COALESCE(FilePath,'')
                      FROM MediaFiles
                     WHERE MovieId=$movieId AND MediaType='Video' AND COALESCE(ExistsState,'')<>'Missing'
                     ORDER BY IsPrimary DESC, Id
                     LIMIT 1
                    """;
                command.Parameters.AddWithValue("$movieId", movieId);
            }
            await using SqliteDataReader reader = await command.ExecuteReaderAsync(token);
            if (!await reader.ReadAsync(token))
                return new(mediaFileId ?? 0, string.Empty, movieCode);
            string path = reader.GetString(1);
            return new(reader.GetInt64(0), path, movieCode);
        }
    }

    private sealed record MovieVideoContext(long MediaFileId, string FilePath, string? MovieCode);
    private sealed record SubtitleCue(double Start, double End, string Text);
}
