using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LocalMediaManager.Bridge;

public sealed record CustomActorMatchInfo(long Id, string Name, IReadOnlyList<string> Aliases, bool IsUserSource);

public sealed record UncodedCleanResult(
    string CleanStem,
    string CleanTitleForDb,
    string Reason,
    bool IsGibberish,
    bool NeedsManualAttention,
    long? DetectedActorId,
    string? DetectedActorName,
    string? NumberingPrefix,
    string? FolderCreator);

public sealed class UncodedCleanContext
{
    public RenameSettingsDto Settings { get; init; } = RenameSettingsDto.Default;
    public IReadOnlyList<CustomActorMatchInfo> CustomActors { get; init; } = [];
    public IReadOnlyList<CustomActorMatchInfo> LinkedActors { get; init; } = [];
    public string? LibraryType { get; init; }
    public string? LibraryRoot { get; init; }
    public string? SourcePath { get; init; }
    public IReadOnlyCollection<string>? ExistingStemsInTargetDir { get; init; }
    public Dictionary<string, int> BatchNumberCounters { get; } = new(StringComparer.OrdinalIgnoreCase);
}

public static partial class UncodedTitleCleaner
{
    private static readonly HashSet<string> GenericFolders = new([
        "v", "p", "sp", "screen", "idm", "图片", "视频", "合集", "合集2", "合集3",
        "文件夹类型", "国产及短片", "短视频", "非常规影片", "source", "downloads",
        "download", "temp", "tmp", "misc", "other", "其他", "未分类", "成人",
        "av", "movie", "movies", "video", "videos", "1080p", "4k", "fhd"
    ], StringComparer.OrdinalIgnoreCase);

    private static readonly string[] NonCreatorHints = [
        "内射", "4P", "3P", "2P", "潮吹", "口交", "中出", "爆操", "人妻", "妻子",
        "粉丝", "福利", "最新", "事件", "门事件", "原创", "求档", "大神", "国产",
        "颜射", "无码", "合集", "调教", "偷拍", "自拍", "换脸", "高颜值", "黑丝",
        "白虎", "无毛", "完整", "高清", "首发", "献祭", "重磅", "肉丝", "蜜穴"
    ];

    private static readonly HashSet<string> TrailingEnglishStopWords = new([
        "in", "on", "of", "to", "at", "with", "for", "and", "or", "the", "a", "an",
        "has", "have", "had", "is", "are", "was", "were", "be", "from", "by", "as",
        "his", "her", "my", "your", "our", "their", "until", "till", "after", "before",
        "while", "when", "into", "get", "gets"
    ], StringComparer.OrdinalIgnoreCase);

    private static readonly (char Open, char Close)[] BracketPairs = [
        ('【', '】'), ('「', '」'), ('『', '』'), ('〖', '〗'), ('《', '》'), ('(', ')'), ('[', ']')
    ];

    public static string? ExtractFolderCreator(string? filePath, string? libraryRoot, string? libraryType = null)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;
        string? directory = Path.GetDirectoryName(filePath);
        if (string.IsNullOrWhiteSpace(directory)) return null;

        List<string> candidates = [];
        if (!string.IsNullOrWhiteSpace(libraryRoot)) {
            string normRoot = Path.GetFullPath(libraryRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string normDir = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (normDir.Equals(normRoot, StringComparison.OrdinalIgnoreCase))
                return null;
            if (normDir.StartsWith(normRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || normDir.StartsWith(normRoot + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) {
                string relative = normDir[(normRoot.Length + 1)..];
                candidates.AddRange(relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries));
            }
        }

        if (candidates.Count == 0) {
            string immediate = Path.GetFileName(directory);
            string? parentDir = Path.GetDirectoryName(directory);
            string? grand = string.IsNullOrWhiteSpace(parentDir) ? null : Path.GetFileName(parentDir);
            if (!string.IsNullOrWhiteSpace(immediate) && GenericFolders.Contains(immediate) && !string.IsNullOrWhiteSpace(grand))
                candidates.Add(grand);
            else if (!string.IsNullOrWhiteSpace(immediate))
                candidates.Add(immediate);
        }

        foreach (string rawPart in candidates) {
            string trimmed = rawPart.Trim();
            if (trimmed.Length == 0 || GenericFolders.Contains(trimmed)) continue;
            string cleaned = CleanFolderCreatorName(trimmed);
            if (cleaned.Length >= 2 && !GenericFolders.Contains(cleaned) && DisplayWidth(cleaned) <= 28)
                return cleaned;
        }
        return null;
    }

    internal static string CleanFolderCreatorName(string rawFolder)
    {
        string name = rawFolder.Trim();
        name = FolderPornhubSuffixRegex().Replace(name, string.Empty);
        name = FolderQualitySuffixRegex().Replace(name, string.Empty);
        name = FolderBracketPrefixRegex().Replace(name, string.Empty);
        name = FolderPornhubPrefixRegex().Replace(name, string.Empty);
        name = DomainPrefixRegex().Replace(name, string.Empty);
        name = FolderTrailingCollectionRegex().Replace(name, string.Empty);
        name = TrailingDuplicateNumberRegex().Replace(name, string.Empty);
        return name.Trim(' ', '-', '_');
    }

    public static bool TryDetectGibberish(string stem, out string reason)
    {
        string s = stem.Trim();
        if (s.Length == 0) {
            reason = "空名";
            return true;
        }
        if (UuidRegex().IsMatch(s)) {
            reason = "UUID乱码";
            return true;
        }
        if (HexHashRegex().IsMatch(s)) {
            reason = "哈希串乱码";
            return true;
        }
        if (ExportTimestampRegex().IsMatch(s)) {
            reason = "导出时间戳";
            return true;
        }
        if (PlaceholderNameRegex().IsMatch(s)) {
            reason = "无意义占位名";
            return true;
        }
        if (ShortCounterRegex().IsMatch(s)) {
            reason = "纯短数字序号";
            return true;
        }
        if (EpochTimestampRegex().IsMatch(s)) {
            reason = "纯时间戳数字";
            return true;
        }
        Match tokenMatch = RandomTokenRegex().Match(s);
        if (tokenMatch.Success) {
            string core = tokenMatch.Groups[1].Value;
            int digits = core.Count(char.IsAsciiDigit);
            bool hasLower = core.Any(char.IsAsciiLetterLower);
            bool hasUpper = core.Any(char.IsAsciiLetterUpper);
            if (digits > 0 && ((hasLower && hasUpper && core.Length >= 12) || (core.Length >= 16 && digits >= 4))) {
                reason = "随机字符串乱码";
                return true;
            }
        }
        reason = string.Empty;
        return false;
    }

    public static (string Candidate, string RemainingBody)? ExtractBracketedProtagonistCandidate(string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText)) return null;
        foreach (Match m in BracketCandidateRegex().Matches(rawText)) {
            char open = m.Groups[1].Value[0];
            string cand = m.Groups[2].Value.Trim();
            if (cand.Length < 2) continue;
            if (NonCreatorHints.Any(hint => cand.Contains(hint, StringComparison.OrdinalIgnoreCase))) continue;
            if (DateOrCountBracketRegex().IsMatch(cand)) continue;
            bool isStrong = open is '『' or '「' or '〖';
            if (!isStrong && (cand.Length > 5 || cand.Any(char.IsAsciiDigit))) continue;

            string before = rawText[..m.Index].Trim();
            string after = rawText[(m.Index + m.Length)..].Trim();
            string afterClean = LeadingTrackNumberRegex().Replace(after, string.Empty).Trim();
            string body;
            if (DisplayWidth(afterClean) >= 8 && !afterClean.StartsWith("色情又高级", StringComparison.Ordinal))
                body = afterClean;
            else if (DisplayWidth(before) >= 6)
                body = before;
            else
                body = $"{before} {afterClean}".Trim();
            return (cand, body);
        }
        return null;
    }

    public static string? ExtractWesternActorCandidate(string rawStem)
    {
        if (string.IsNullOrWhiteSpace(rawStem)) return null;
        string cleaned = CleanNoisePass(rawStem, null, null, out _);
        Match m = WesternStudioActorTitleRegex().Match(cleaned);
        if (!m.Success) return null;
        string actorSegment = m.Groups[1].Value.Trim();
        // Exclude phrases containing common non-name words or excessive commas
        if (actorSegment.Contains(',') || actorSegment.Length is < 5 or > 28) return null;
        if (NonCreatorHints.Any(h => actorSegment.Contains(h, StringComparison.OrdinalIgnoreCase))) return null;
        string[] words = actorSegment.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length is < 2 or > 3) return null;
        if (words.All(w => char.IsAsciiLetterUpper(w[0]) && w.All(ch => char.IsAsciiLetter(ch))))
            return actorSegment;
        return null;
    }

    public static UncodedCleanResult Clean(string rawTitleOrStem, string? extension, UncodedCleanContext context)
    {
        RenameSettingsDto settings = RenameSettingsService.Normalize(context.Settings);
        List<string> rules = [];
        string stem = (settings.TrimTitle ? rawTitleOrStem.Trim() : rawTitleOrStem);
        if (string.IsNullOrWhiteSpace(stem) && !string.IsNullOrWhiteSpace(context.SourcePath))
            stem = Path.GetFileNameWithoutExtension(context.SourcePath);

        string normalizedExt = string.IsNullOrWhiteSpace(extension)
            ? string.Empty
            : (extension.StartsWith('.') ? extension : "." + extension);

        // 0. Strip accidental double extension (e.g. name.mp4.mp4 -> stem ends with .mp4)
        if (!string.IsNullOrEmpty(normalizedExt) && stem.EndsWith(normalizedExt, StringComparison.OrdinalIgnoreCase)) {
            stem = stem[..^normalizedExt.Length];
            rules.Add("修复双重后缀");
        }

        // 1. Protect historical broken tag-only names (e.g. +不露脸+制服+...+四星, -三星+口交)
        if (BrokenLegacyTagNameRegex().IsMatch(stem)) {
            string preserved = SanitizeFileNameChars(stem.Trim('+', '-', ' '));
            if (string.IsNullOrWhiteSpace(preserved)) preserved = "未命名";
            return new(preserved, preserved, "历史残缺名（已无原始主体，建议在输入框手改）", false, true, null, null, null, null);
        }

        bool isFolderLibrary = string.Equals(context.LibraryType, "Folder", StringComparison.OrdinalIgnoreCase);
        string? folderCreator = ExtractFolderCreator(context.SourcePath, context.LibraryRoot, context.LibraryType);

        // 2. Gibberish / short numeric sequence -> 4-digit auto-incrementing numbering
        if (settings.EnableGibberishNumbering && TryDetectGibberish(stem, out string gibReason)) {
            CustomActorMatchInfo? primaryLinked = context.LinkedActors
                .OrderByDescending(a => a.IsUserSource)
                .FirstOrDefault();
            CustomActorMatchInfo? matchedFolderActor = null;
            if (primaryLinked is null && !string.IsNullOrWhiteSpace(folderCreator))
                matchedFolderActor = FindBestActorMatch(folderCreator, context.CustomActors);

            string prefix = primaryLinked?.Name
                ?? matchedFolderActor?.Name
                ?? (settings.PrependFolderForFolderLibrary && isFolderLibrary && !string.IsNullOrWhiteSpace(folderCreator) ? folderCreator : null)
                ?? settings.GibberishPrefix;
            prefix = SanitizeFileNameChars(prefix);
            if (string.IsNullOrWhiteSpace(prefix)) prefix = "短视频";

            int nextNum = AllocateNextNumber(prefix, context.ExistingStemsInTargetDir, context.BatchNumberCounters);
            string code = prefix + nextNum.ToString($"D{settings.GibberishDigits}", CultureInfo.InvariantCulture);
            rules.Add($"识别为{gibReason} → {settings.GibberishDigits}位自动编号({code})");
            return new(
                code,
                code,
                string.Join("；", rules),
                IsGibberish: true,
                NeedsManualAttention: false,
                DetectedActorId: matchedFolderActor?.Id,
                DetectedActorName: matchedFolderActor?.Name,
                NumberingPrefix: prefix,
                FolderCreator: folderCreator);
        }

        // Keep 5-9 digit standalone IDs intact unless user edits manually
        if (MediumNumericIdRegex().IsMatch(stem.Trim())) {
            string idStem = stem.Trim();
            return new(idStem, idStem, "纯数字ID保留原编号", false, false, null, null, null, folderCreator);
        }

        // 3. Extract & protect episode/part suffix before punctuation truncation
        string episodeSuffix = string.Empty;
        Match epMatch = TrailingEpisodeRegex().Match(stem);
        if (epMatch.Success && stem.Length - epMatch.Length >= 8) {
            string cand = epMatch.Value.Trim();
            bool had2V = cand.StartsWith("(2V)", StringComparison.OrdinalIgnoreCase);
            if (had2V) cand = cand[4..];
            if (!ExcludedTrailingNumberRegex().IsMatch(cand)) {
                bool circleNum = cand.Length == 1 && "①②③④⑤⑥⑦⑧⑨⑩".Contains(cand[0]);
                episodeSuffix = (circleNum || (!had2V && cand.Length <= 2 && char.IsDigit(cand[0])))
                    ? cand
                    : " " + cand;
                stem = stem[..epMatch.Index].TrimEnd(' ', '-', '_', '，', ',', '。', '！', '!', '~', '～');
                if (had2V) episodeSuffix = " " + cand;
            }
        }

        string s = stem;
        if (settings.CleanNoiseWords) {
            s = CleanNoisePass(s, settings.CustomNoiseWords, settings.CustomAliasRules, out List<string> noiseReasons);
            rules.AddRange(noiseReasons);
        } else {
            s = ApplyAliasRulesOnly(s, settings.CustomAliasRules, out bool aliasApplied);
            if (aliasApplied) rules.Add("应用简称替换");
        }

        // Remove duplicate trailing creator name matching folder (e.g. - MilaGrace_MilaGrace)
        if (!string.IsNullOrWhiteSpace(folderCreator)) {
            string strippedDup = Regex.Replace(s, $@"(?:[-_\s]+{Regex.Escape(folderCreator)})+$", string.Empty, RegexOptions.IgnoreCase).Trim(' ', '-', '_');
            if (!string.Equals(strippedDup, s, StringComparison.Ordinal)) {
                s = strippedDup;
                rules.Add("去末尾重复作者名");
            }
        }

        // 4. Protagonist resolution (Linked -> Unlinked CustomActors -> Folder -> Bracket Heuristic)
        string? protagonist = null;
        long? detectedActorId = null;
        string? detectedActorName = null;

        CustomActorMatchInfo? linkedPrimary = context.LinkedActors.OrderByDescending(a => a.IsUserSource).FirstOrDefault();
        if (linkedPrimary is not null) {
            protagonist = linkedPrimary.Name;
            s = RemoveActorMentions(s, linkedPrimary);
            rules.Add($"已关联演员前置({protagonist})");
        } else {
            CustomActorMatchInfo? customMatch = FindBestActorMatch(s, context.CustomActors);
            if (customMatch is null && !string.IsNullOrWhiteSpace(folderCreator))
                customMatch = FindBestActorMatch(folderCreator, context.CustomActors);
            if (customMatch is not null) {
                protagonist = customMatch.Name;
                detectedActorId = customMatch.Id;
                detectedActorName = customMatch.Name;
                s = RemoveActorMentions(s, customMatch);
                rules.Add($"匹配自定义演员({protagonist})前置");
            } else if (settings.PrependFolderForFolderLibrary && isFolderLibrary && !string.IsNullOrWhiteSpace(folderCreator)) {
                if (!s.Contains(folderCreator, StringComparison.OrdinalIgnoreCase)) {
                    protagonist = folderCreator;
                    rules.Add($"前置文件夹名({folderCreator})");
                } else {
                    rules.Add($"已含作者名({folderCreator})免重复");
                }
            } else {
                var bracketMatch = ExtractBracketedProtagonistCandidate(s);
                if (bracketMatch is not null) {
                    protagonist = bracketMatch.Value.Candidate;
                    s = bracketMatch.Value.RemainingBody;
                    rules.Add($"提取主角({protagonist})前置");
                }
            }
        }

        // Re-apply alias rules if protagonist extracted a known alias
        if (!string.IsNullOrEmpty(protagonist) && settings.CustomAliasRules is { Count: > 0 }) {
            foreach (RenameAliasRuleDto rule in settings.CustomAliasRules) {
                if (string.Equals(protagonist, rule.From, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(rule.To)) {
                    protagonist = rule.To;
                    break;
                }
            }
        }

        // 5. Strip meaningless symbols & normalize whitespace
        if (settings.StripMeaninglessSymbols) {
            string stripped = StripMeaninglessSymbols(s);
            if (!string.Equals(stripped, s, StringComparison.Ordinal)) {
                s = stripped;
                rules.Add("去除无用符号");
            }
        } else {
            s = MultiSpaceRegex().Replace(s, " ").Trim(' ', '-', '_');
        }

        // Convert Beeg-style " _ " or 3+ English underscores to cleaner separators
        if (s.Contains(" _ ", StringComparison.Ordinal)) {
            s = s.Replace(" _ ", " - ", StringComparison.Ordinal);
        }
        if (s.Contains('_') && !CjkCharRegex().IsMatch(s) && s.Count(c => c == '_') >= 3) {
            s = s.Replace('_', ' ');
            s = MultiSpaceRegex().Replace(s, " ").Trim();
            rules.Add("英文下划线转空格");
        }

        // 6. Soft truncation preserving word boundaries, stop-words, and episode suffix
        if (settings.MaxTitleWidth > 0) {
            int bodyMaxWidth = string.IsNullOrEmpty(protagonist)
                ? settings.MaxTitleWidth
                : Math.Max(16, settings.MaxTitleWidth - DisplayWidth(protagonist) - 1);
            int availForBody = Math.Max(10, bodyMaxWidth - DisplayWidth(episodeSuffix));
            if (DisplayWidth(s) > availForBody) {
                s = SoftTruncateBody(s, availForBody);
                rules.Add($"柔和截断(≤{Math.Max(1, settings.MaxTitleWidth / 2)}字)");
            }
        }

        string combined;
        if (!string.IsNullOrEmpty(protagonist) && !string.IsNullOrEmpty(s))
            combined = $"{protagonist}-{s}{episodeSuffix}";
        else if (!string.IsNullOrEmpty(protagonist))
            combined = $"{protagonist}{episodeSuffix}";
        else
            combined = $"{s}{episodeSuffix}";

        combined = MultiSpaceRegex().Replace(combined, " ").Trim(' ', '-', '_');
        combined = SanitizeFileNameChars(combined).Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(combined))
            combined = "未命名影片";

        bool needsManual = combined.Contains("我无法协助", StringComparison.Ordinal);
        if (needsManual)
            rules.Add("⚠️ 原下载源AI翻译出错，建议手改");

        string reason = rules.Count > 0 ? string.Join("；", rules.Distinct()) : "保留简洁原标题";
        return new(combined, combined, reason, false, needsManual, detectedActorId, detectedActorName, null, folderCreator);
    }

    public static string ClampUtf8Bytes(string stem, string suffixAndExtension, int maxTotalBytes = 240)
    {
        string suffix = suffixAndExtension ?? string.Empty;
        string cleanStem = SanitizeFileNameChars(stem).Trim().TrimEnd('.');
        int suffixBytes = Encoding.UTF8.GetByteCount(suffix);
        int maxStemBytes = Math.Max(16, maxTotalBytes - suffixBytes);
        if (Encoding.UTF8.GetByteCount(cleanStem) <= maxStemBytes)
            return cleanStem + suffix;

        var builder = new StringBuilder(cleanStem.Length);
        int currentBytes = 0;
        var enumerator = StringInfo.GetTextElementEnumerator(cleanStem);
        while (enumerator.MoveNext()) {
            string element = enumerator.GetTextElement();
            int bytes = Encoding.UTF8.GetByteCount(element);
            if (currentBytes + bytes > maxStemBytes)
                break;
            builder.Append(element);
            currentBytes += bytes;
        }
        string clamped = builder.ToString().TrimEnd(' ', '-', '_', '+', '.');
        if (clamped.Length == 0)
            clamped = "file";
        return clamped + suffix;
    }

    public static string SanitizeFileNameChars(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        char[] invalid = Path.GetInvalidFileNameChars();
        string s = value;
        foreach (char c in invalid)
            s = s.Replace(c, '_');
        // Also replace Windows reserved filename chars on Linux containers so NAS -> Windows Samba never breaks
        s = s.Replace('<', '_').Replace('>', '_').Replace(':', '_').Replace('"', '_')
             .Replace('/', '_').Replace('\\', '_').Replace('|', '_').Replace('?', '_').Replace('*', '_');
        return MultiSpaceRegex().Replace(s, " ").Trim();
    }

    internal static int DisplayWidth(string text)
    {
        int width = 0;
        foreach (char ch in text)
            width += ch > 127 ? 2 : 1;
        return width;
    }

    private static string CleanNoisePass(string raw, IReadOnlyList<string>? customNoiseWords, IReadOnlyList<RenameAliasRuleDto>? aliasRules, out List<string> reasons)
    {
        reasons = [];
        string s = raw;

        string afterDomain = DomainPrefixRegex().Replace(s, string.Empty);
        if (!string.Equals(afterDomain, s, StringComparison.Ordinal)) {
            s = afterDomain;
            reasons.Add("去站点域名前缀");
        }
        string afterWww = BareWwwPrefixRegex().Replace(s, string.Empty);
        if (!string.Equals(afterWww, s, StringComparison.Ordinal)) {
            s = afterWww;
            reasons.Add("去www前缀");
        }
        string afterAt = KnownSiteAtPrefixRegex().Replace(s, string.Empty);
        if (!string.Equals(afterAt, s, StringComparison.Ordinal)) {
            s = afterAt;
            reasons.Add("去站点水印");
        }
        string afterXv = XvideosPrefixRegex().Replace(s, string.Empty);
        if (!string.Equals(afterXv, s, StringComparison.Ordinal)) {
            s = afterXv;
            reasons.Add("去Xvideos前缀");
        }

        bool removedSite = false;
        while (true) {
            string next = TrailingSiteRegex().Replace(s, string.Empty);
            if (string.Equals(next, s, StringComparison.Ordinal)) break;
            s = next;
            removedSite = true;
        }
        string afterChv = ChineseHomemadeSuffixRegex().Replace(s, string.Empty);
        if (!string.Equals(afterChv, s, StringComparison.Ordinal)) {
            s = afterChv;
            removedSite = true;
        }
        if (removedSite) reasons.Add("去下载站尾巴");

        string afterQuality = TrailingQualityRegex().Replace(s, string.Empty);
        afterQuality = InlineResTagRegex().Replace(afterQuality, string.Empty);
        afterQuality = TrailingHexTagRegex().Replace(afterQuality, string.Empty);
        if (!string.Equals(afterQuality, s, StringComparison.Ordinal)) {
            s = afterQuality;
            reasons.Add("去画质编码尾巴");
        }

        string afterEmoji = EmojiDecorRegex().Replace(s, " ").TrimStart();
        if (!string.Equals(afterEmoji, s, StringComparison.Ordinal)) {
            s = afterEmoji;
            reasons.Add("清装饰符号");
        }

        string afterBuiltInAd = BuiltInAdRegex().Replace(s, string.Empty).TrimStart();
        if (!string.Equals(afterBuiltInAd, s, StringComparison.Ordinal)) {
            s = afterBuiltInAd;
            reasons.Add("去广告套话");
        }

        if (customNoiseWords is { Count: > 0 }) {
            bool hitCustomNoise = false;
            foreach (string word in customNoiseWords.OrderByDescending(w => w.Length)) {
                string next = s.Replace(word, " ", StringComparison.OrdinalIgnoreCase);
                if (!string.Equals(next, s, StringComparison.Ordinal)) {
                    s = next;
                    hitCustomNoise = true;
                }
            }
            if (hitCustomNoise) reasons.Add("应用自定义清理词");
        }

        s = ApplyAliasRulesOnly(s, aliasRules, out bool hitAlias);
        if (hitAlias) reasons.Add("应用简称替换");

        return s.Trim(' ', '+', '-', '_', '~', '～');
    }

    private static string ApplyAliasRulesOnly(string text, IReadOnlyList<RenameAliasRuleDto>? aliasRules, out bool applied)
    {
        applied = false;
        if (aliasRules is null || aliasRules.Count == 0) return text;
        string s = text;
        foreach (RenameAliasRuleDto rule in aliasRules.OrderByDescending(r => r.From.Length)) {
            if (string.IsNullOrWhiteSpace(rule.From)) continue;
            string replacement = rule.To ?? string.Empty;
            string next = s.Replace(rule.From, string.IsNullOrEmpty(replacement) ? " " : replacement, StringComparison.OrdinalIgnoreCase);
            if (!string.Equals(next, s, StringComparison.Ordinal)) {
                s = next;
                applied = true;
            }
        }
        return s;
    }

    internal static CustomActorMatchInfo? FindBestActorMatch(string text, IReadOnlyList<CustomActorMatchInfo> candidates)
    {
        if (string.IsNullOrWhiteSpace(text) || candidates.Count == 0) return null;
        CustomActorMatchInfo? bestActor = null;
        int bestLength = 0;

        foreach (CustomActorMatchInfo actor in candidates) {
            IEnumerable<string> tokens = new[] { actor.Name }.Concat(actor.Aliases);
            foreach (string rawToken in tokens) {
                string token = rawToken.Trim();
                if (token.Length < 2) continue;
                bool matched;
                if (token.All(ch => ch < 128) && token.Length <= 5) {
                    matched = Regex.IsMatch(text, $@"(?<![A-Za-z0-9]){Regex.Escape(token)}(?![A-Za-z0-9])", RegexOptions.IgnoreCase);
                } else {
                    matched = text.Contains(token, StringComparison.OrdinalIgnoreCase);
                }
                if (matched && token.Length > bestLength) {
                    bestLength = token.Length;
                    bestActor = actor;
                }
            }
        }
        return bestActor;
    }

    private static string RemoveActorMentions(string text, CustomActorMatchInfo actor)
    {
        string result = text;
        foreach (string token in new[] { actor.Name }.Concat(actor.Aliases)
                     .Select(t => t.Trim())
                     .Where(t => t.Length >= 2)
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderByDescending(t => t.Length)) {
            // Remove bracketed actor mention like 『热带鱼』 or 【是小桃呢】 first
            result = Regex.Replace(result, $@"[【「『〖\(]\s*{Regex.Escape(token)}\s*(?:系列)?[】」』〗\)]", " ", RegexOptions.IgnoreCase);
            if (token.All(ch => ch < 128) && token.Length <= 5) {
                result = Regex.Replace(result, $@"(?<![A-Za-z0-9]){Regex.Escape(token)}(?![A-Za-z0-9])", " ", RegexOptions.IgnoreCase);
            } else {
                result = Regex.Replace(result, $@"{Regex.Escape(token)}(?:\s*系列)?", " ", RegexOptions.IgnoreCase);
            }
        }
        return LeadingTrackNumberRegex().Replace(result.Trim(' ', '-', '_'), string.Empty).Trim(' ', '-', '_');
    }

    private static string StripMeaninglessSymbols(string s)
    {
        string cleaned = EmojiDecorRegex().Replace(s, " ");
        cleaned = WrapperBracketsRegex().Replace(cleaned, string.Empty);
        cleaned = NoisyPunctuationRegex().Replace(cleaned, " ");
        // Also collapse duplicated consecutive spaces and trim edge separators
        return MultiSpaceRegex().Replace(cleaned, " ").Trim(' ', '-', '_', '·');
    }

    private static string SoftTruncateBody(string body, int maxWidth)
    {
        if (DisplayWidth(body) <= maxWidth) return body;
        var sb = new StringBuilder(body.Length);
        int width = 0;
        var enumerator = StringInfo.GetTextElementEnumerator(body);
        while (enumerator.MoveNext()) {
            string element = enumerator.GetTextElement();
            int ew = element.Length == 1 && element[0] <= 127 ? 1 : 2;
            if (width + ew > maxWidth) break;
            sb.Append(element);
            width += ew;
        }
        string cut = sb.ToString();

        // Try pulling back to a space or dot separator if past 52% of maxWidth
        int bestBreak = -1;
        for (int i = 0; i < cut.Length; i++) {
            char ch = cut[i];
            bool isDotBreak = ch == '.' && i > 0 && i + 1 < cut.Length && !(char.IsAsciiDigit(cut[i - 1]) && char.IsAsciiDigit(cut[i + 1]));
            if ((ch == ' ' || ch == '_' || ch == '-' || isDotBreak) && DisplayWidth(cut[..i]) >= maxWidth * 0.52)
                bestBreak = i;
        }
        if (bestBreak > 0)
            cut = cut[..bestBreak];

        // Avoid breaking mid-ASCII-word when ending in ASCII letters and remaining text continues word
        if (cut.Length < body.Length && cut.Length > 0 && char.IsAsciiLetter(cut[^1]) && char.IsAsciiLetter(body[cut.Length])) {
            int lastSpace = cut.LastIndexOf(' ');
            if (lastSpace >= 4 && DisplayWidth(cut[..lastSpace]) >= maxWidth * 0.40)
                cut = cut[..lastSpace];
        }

        // Balance brackets if any remain (when StripMeaninglessSymbols=false)
        foreach ((char op, char cl) in BracketPairs) {
            int opens = cut.Count(c => c == op);
            int closes = cut.Count(c => c == cl);
            if (opens > closes) {
                int closeIdx = body.IndexOf(cl, cut.Length);
                if (closeIdx >= 0 && DisplayWidth(body[cut.Length..(closeIdx + 1)]) <= 8)
                    cut = body[..(closeIdx + 1)];
                else {
                    int openIdx = cut.LastIndexOf(op);
                    if (openIdx >= 4) cut = cut[..openIdx];
                }
            }
        }

        // Trim dangling English stop words (e.g. "... with" or "... has")
        cut = cut.Trim(' ', '-', '_', '.', '·');
        if (!CjkCharRegex().IsMatch(cut)) {
            string[] words = cut.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            while (words.Length >= 3 && TrailingEnglishStopWords.Contains(words[^1]))
                words = words[..^1];
            cut = string.Join(' ', words);
        }

        return cut.Trim(' ', '-', '_', '.', '·');
    }

    private static int AllocateNextNumber(string prefix, IReadOnlyCollection<string>? existingStems, Dictionary<string, int> batchCounters)
    {
        int maxUsed = batchCounters.GetValueOrDefault(prefix, 0);
        if (existingStems is not null && existingStems.Count > 0) {
            Regex pattern = new($@"^{Regex.Escape(prefix)}(\d+)(?:\D|$)", RegexOptions.IgnoreCase);
            foreach (string existing in existingStems) {
                Match m = pattern.Match(existing);
                if (m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int found) && found > maxUsed)
                    maxUsed = found;
            }
        }
        int next = maxUsed + 1;
        batchCounters[prefix] = next;
        return next;
    }

    [GeneratedRegex(@"\s*[-–—]\s*pornhub\.com$", RegexOptions.IgnoreCase)]
    private static partial Regex FolderPornhubSuffixRegex();

    [GeneratedRegex(@"[-_\s]*(?:FHD|4K|1080p|2160p)$", RegexOptions.IgnoreCase)]
    private static partial Regex FolderQualitySuffixRegex();

    [GeneratedRegex(@"^\[(?:Fanly|Fansly|Pornhub)\]\s*", RegexOptions.IgnoreCase)]
    private static partial Regex FolderBracketPrefixRegex();

    [GeneratedRegex(@"^Pornhub_+", RegexOptions.IgnoreCase)]
    private static partial Regex FolderPornhubPrefixRegex();

    [GeneratedRegex(@"合集\d*$")]
    private static partial Regex FolderTrailingCollectionRegex();

    [GeneratedRegex(@"\s*\(\d+\)$")]
    private static partial Regex TrailingDuplicateNumberRegex();

    [GeneratedRegex(@"^(?:\[?(?:www\.)?[a-zA-Z0-9-]+\.(?:com|cc|vip|la|net|tv|xyz|top|me|bi|org|cn|info|club|live)\]?\s*[-_@\s]+)+", RegexOptions.IgnoreCase)]
    private static partial Regex DomainPrefixRegex();

    [GeneratedRegex(@"^www\.(?=[\u4e00-\u9fa5【\[])", RegexOptions.IgnoreCase)]
    private static partial Regex BareWwwPrefixRegex();

    [GeneratedRegex(@"^(?:调侃网|出品|hgshequ\.cc|CCAV原创UP主)@", RegexOptions.IgnoreCase)]
    private static partial Regex KnownSiteAtPrefixRegex();

    [GeneratedRegex(@"^Xvideos_", RegexOptions.IgnoreCase)]
    private static partial Regex XvideosPrefixRegex();

    [GeneratedRegex(@"(?:\s*[-–—_]+\s*(?:好色™?\s*Tv|XVIDEOS\.COM|Pornhub\.com|XNXX\.COM|Beeg|91视频-91自拍-国产自拍|黑料不打烊|PH|肉視頻\s*您的私人AV影院))(?:\s*_\d+)?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex TrailingSiteRegex();

    [GeneratedRegex(@"\s+Chinese homemade video\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex ChineseHomemadeSuffixRegex();

    [GeneratedRegex(@"[-_\s\.]*(?:\(?(?:2160p|1080p\d*|1080pNone|720p\d*|480p|4K|FHD|7680x4320)\)?|高清\d+P?原版|高清原版|\.XXX(?:\.\.MP4-KTR|-KTR)?|\bSD\b)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex TrailingQualityRegex();

    [GeneratedRegex(@"-\(1080p(?:30|25|60|None)?\)", RegexOptions.IgnoreCase)]
    private static partial Regex InlineResTagRegex();

    [GeneratedRegex(@"\s*\[[0-9a-fA-F]{10,16}\]\s*$")]
    private static partial Regex TrailingHexTagRegex();

    [GeneratedRegex(@"[✨❤️❤🔥🔴⚫️⚫🍑💦♡♥▌™♈✅]+|\(｡♥‿♥｡\)")]
    private static partial Regex EmojiDecorRegex();

    [GeneratedRegex(@"\[原创\]|【万人求档】|【最新门事件\s*重磅核弹】|【超顶[^】]{0,12}大神】|【精品推荐】|【高清首发】|【国产】|【\d+月最新】|「YU原创」|万人求资源[_\s\-，,]*|^(?:20\d{2}年)?\d{1,2}月最新[，,\s]*|推特猎艳大神\s*|CCAV原创UP主\s*")]
    private static partial Regex BuiltInAdRegex();

    [GeneratedRegex(@"[【】「」『』〖〗《》\[\]“”""'’]")]
    private static partial Regex WrapperBracketsRegex();

    [GeneratedRegex(@"[！!？?，,。、；;：:·…~～]+")]
    private static partial Regex NoisyPunctuationRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiSpaceRegex();

    [GeneratedRegex(@"[\u4e00-\u9fa5]")]
    private static partial Regex CjkCharRegex();

    [GeneratedRegex(@"^[+\-](?:五星|四星|三星|二星|一星|不露脸)")]
    private static partial Regex BrokenLegacyTagNameRegex();

    [GeneratedRegex(@"^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}(?:\s*\(\d+\))?$", RegexOptions.IgnoreCase)]
    private static partial Regex UuidRegex();

    [GeneratedRegex(@"^(?:tangxin_)?[0-9a-f]{16,64}(?:\s*\(\d+\))?$", RegexOptions.IgnoreCase)]
    private static partial Regex HexHashRegex();

    [GeneratedRegex(@"^video_\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}(?:\s*\(\d+\))?$", RegexOptions.IgnoreCase)]
    private static partial Regex ExportTimestampRegex();

    [GeneratedRegex(@"^(?:no-title|v|vid\d*)(?:\s*\(\d+\))?$", RegexOptions.IgnoreCase)]
    private static partial Regex PlaceholderNameRegex();

    [GeneratedRegex(@"^\d{1,3}(?:\s*\(\d+\)|_\d+)?$")]
    private static partial Regex ShortCounterRegex();

    [GeneratedRegex(@"^\d{10,16}(?:\s*\(\d+\))?$")]
    private static partial Regex EpochTimestampRegex();

    [GeneratedRegex(@"^\d{5,9}$")]
    private static partial Regex MediumNumericIdRegex();

    [GeneratedRegex(@"^([A-Za-z0-9_-]{12,36})(?:_source)?(?:\s*\(\d+\))?$")]
    private static partial Regex RandomTokenRegex();

    [GeneratedRegex(@"([『「〖【])([^』」〗】]{2,7})[』」〗】]")]
    private static partial Regex BracketCandidateRegex();

    [GeneratedRegex(@"^\d+[月日年PpVv]*$")]
    private static partial Regex DateOrCountBracketRegex();

    [GeneratedRegex(@"^\d{2}(?=[\u4e00-\u9fa5])")]
    private static partial Regex LeadingTrackNumberRegex();

    [GeneratedRegex(@"^[A-Za-z0-9.\s]+?\s-\s([A-Za-z][A-Za-z\s]{4,27})\s-\s.+")]
    private static partial Regex WesternStudioActorTitleRegex();

    [GeneratedRegex(@"(\s*(?:Pt\.?\s*\d+|Part\s*\d+|Vol\.?\s*\d+|第?\d+[话集部]|[①②③④⑤⑥⑦⑧⑨⑩])|\(2V\)\d+|(?<=[\u4e00-\u9fa5])([1-9]|1[0-9]))$", RegexOptions.IgnoreCase)]
    private static partial Regex TrailingEpisodeRegex();

    [GeneratedRegex(@"^(?:18|19|20|30|40|50|60|70|80|90|300)$")]
    private static partial Regex ExcludedTrailingNumberRegex();
}
