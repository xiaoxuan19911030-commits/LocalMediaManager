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
    string Url);

public sealed record VideoSubtitleListDto(
    IReadOnlyList<VideoSubtitleTrackDto> Items);

public sealed record DiscoveredSubtitleFile(
    string FilePath,
    string FileName,
    string Extension,
    string Label,
    string Language,
    int LanguagePriority);

public sealed class VideoSubtitleService(
    string databasePath,
    FfmpegLocator ffmpegLocator,
    FfmpegPluginSettingsService ffmpegSettings,
    ResourceAccessTicketService tickets)
{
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
        VideoTarget? target = await ResolveVideoTargetAsync(movieId, mediaFileId, token);
        if (target is null || !File.Exists(target.FilePath))
            return new([]);

        IReadOnlyList<DiscoveredSubtitleFile> discovered = DiscoverSidecarSubtitles(target.FilePath);
        if (discovered.Count == 0)
            return new([]);

        var ticket = tickets.Issue(movieId, "subtitle", ResourceAccessTicketService.DefaultImageLifetime, "subtitle");
        string fileQuery = target.MediaFileId > 0 ? $"mediaFileId={target.MediaFileId}&" : "";
        var items = new List<VideoSubtitleTrackDto>(discovered.Count);
        for (int i = 0; i < discovered.Count; i++)
        {
            DiscoveredSubtitleFile sub = discovered[i];
            string url = $"/api/videos/{movieId}/subtitles/{i}/content?{fileQuery}ticket={Uri.EscapeDataString(ticket.Token)}";
            items.Add(new(i, sub.Label, sub.Language, sub.Extension.TrimStart('.').ToUpperInvariant(), sub.FileName, url));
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
        VideoTarget? target = await ResolveVideoTargetAsync(movieId, mediaFileId, token);
        if (target is null || !File.Exists(target.FilePath)) return null;

        IReadOnlyList<DiscoveredSubtitleFile> discovered = DiscoverSidecarSubtitles(target.FilePath);
        if (index >= discovered.Count) return null;

        DiscoveredSubtitleFile track = discovered[index];
        if (!File.Exists(track.FilePath)) return null;

        double safeOffset = double.IsFinite(offsetSeconds) && offsetSeconds > 0 ? offsetSeconds : 0d;
        string? ffmpegPath = await ResolveFfmpegPathAsync(token);
        return await ReadAndConvertFileToWebVttAsync(track.FilePath, track.Extension, safeOffset, ffmpegPath, token);
    }

    internal static IReadOnlyList<DiscoveredSubtitleFile> DiscoverSidecarSubtitles(string videoPath)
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
            .Where(sub => MatchesVideoStem(Path.GetFileNameWithoutExtension(sub), videoStem))
            .ToList();

        if (matched.Count == 0 && siblingVideoCount <= 1)
            matched = subtitleCandidates;

        return matched
            .Select(path =>
            {
                string fileName = Path.GetFileName(path);
                string ext = Path.GetExtension(path);
                (string label, string lang, int priority) = DetectLanguageAndLabel(fileName, videoStem, ext);
                return new DiscoveredSubtitleFile(path, fileName, ext, label, lang, priority);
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

    internal static (string Label, string Language, int Priority) DetectLanguageAndLabel(
        string fileName,
        string videoStem,
        string extension)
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
            ? $"外挂字幕 ({extUpper})"
            : $"{suffix} ({extUpper})";
        return (friendly, "und", 5);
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

    private async Task<VideoTarget?> ResolveVideoTargetAsync(long movieId, long? mediaFileId, CancellationToken token)
    {
        if (!File.Exists(databasePath)) return null;
        using (SqlitePriority.EnterForeground())
        {
            await using SqliteConnection connection = await SqlitePriority.OpenAsync(databasePath, SqliteOpenMode.ReadOnly, token);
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
            if (!await reader.ReadAsync(token)) return null;
            string path = reader.GetString(1);
            return string.IsNullOrWhiteSpace(path) ? null : new(reader.GetInt64(0), path);
        }
    }

    private sealed record VideoTarget(long MediaFileId, string FilePath);
    private sealed record SubtitleCue(double Start, double End, string Text);
}
