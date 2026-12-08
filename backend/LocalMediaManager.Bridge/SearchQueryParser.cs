using System.Globalization;
using System.Text.RegularExpressions;

namespace LocalMediaManager.Bridge;

public enum SearchComparison
{
    Equal,
    GreaterThan,
    GreaterThanOrEqual,
    LessThan,
    LessThanOrEqual,
}

public sealed record NumericSearchCondition(SearchComparison Comparison, double Value);
public sealed record YearSearchCondition(SearchComparison Comparison, int Value);
public sealed record TextSearchCondition(IReadOnlyList<string> Alternatives);

public sealed record SearchCriteria(
    IReadOnlyList<string> Keywords,
    bool? Favorite,
    bool? Watched,
    bool Unrated,
    NumericSearchCondition? Rating,
    IReadOnlyList<TextSearchCondition> Codes,
    IReadOnlyList<TextSearchCondition> Titles,
    IReadOnlyList<TextSearchCondition> Intros,
    IReadOnlyList<TextSearchCondition> Actors,
    IReadOnlyList<TextSearchCondition> Directors,
    IReadOnlyList<TextSearchCondition> Tags,
    IReadOnlyList<TextSearchCondition> CustomTags,
    IReadOnlyList<TextSearchCondition> Series,
    IReadOnlyList<TextSearchCondition> Studios,
    IReadOnlyList<TextSearchCondition> Libraries,
    YearSearchCondition? Year,
    YearSearchCondition? YearMax = null,
    NumericSearchCondition? DurationMinutes = null,
    string? MetadataStatusHint = null,
    string? ImageStatusHint = null,
    bool MissingActors = false);

public static partial class SearchQueryParser
{
    public static SearchCriteria Parse(string query)
    {
        bool? favorite = null;
        bool? watched = null;
        bool unrated = false;
        NumericSearchCondition? rating = null;
        YearSearchCondition? year = null;
        YearSearchCondition? yearMax = null;
        NumericSearchCondition? durationMinutes = null;
        string? metadataStatusHint = null;
        string? imageStatusHint = null;
        bool missingActors = false;
        var keywords = new List<string>();
        var codes = new List<TextSearchCondition>();
        var titles = new List<TextSearchCondition>();
        var intros = new List<TextSearchCondition>();
        var actors = new List<TextSearchCondition>();
        var directors = new List<TextSearchCondition>();
        var tags = new List<TextSearchCondition>();
        var customTags = new List<TextSearchCondition>();
        var series = new List<TextSearchCondition>();
        var studios = new List<TextSearchCondition>();
        var libraries = new List<TextSearchCondition>();

        foreach (string token in Tokenize(query)) {
            string normalized = token.Trim();
            string lower = normalized.ToLowerInvariant();

            if (TryParseBoolean(normalized, lower, "收藏", "favorite", out bool favoriteValue)) {
                favorite = favoriteValue;
                continue;
            }
            if (TryParseBoolean(normalized, lower, "已观看", "watched", out bool watchedValue)
                || TryParseBoolean(normalized, lower, "观看", "played", out watchedValue)) {
                watched = watchedValue;
                continue;
            }
            if (normalized is "已观看" or "看过" or "已播放" || lower is "watched" or "played") {
                watched = true;
                continue;
            }
            if (normalized is "未观看" or "没看过" or "未播放" || lower is "unwatched" or "unplayed") {
                watched = false;
                continue;
            }
            if (normalized is "未评分" || lower is "unrated") {
                unrated = true;
                continue;
            }
            if (normalized is "收藏" or "已收藏" || lower is "favorite" or "fav") {
                favorite = true;
                continue;
            }
            if (normalized is "未收藏" || lower is "unfavorite" or "notfavorite") {
                favorite = false;
                continue;
            }
            if (normalized is "未同步") {
                metadataStatusHint = "missing";
                continue;
            }
            if (normalized is "已同步") {
                metadataStatusHint = "complete";
                continue;
            }
            if (normalized is "缺封面") {
                imageStatusHint = "missing-cover";
                continue;
            }
            if (normalized is "缺背景" or "缺背景图") {
                imageStatusHint = "missing-fanart";
                continue;
            }
            if (normalized is "缺截图") {
                imageStatusHint = "missing-screenshot";
                continue;
            }
            if (normalized is "缺图片" or "缺图") {
                imageStatusHint = "missing";
                continue;
            }
            if (normalized is "缺演员" or "无演员") {
                missingActors = true;
                continue;
            }
            if (TryParseRating(normalized, out NumericSearchCondition? parsedRating)) {
                rating = parsedRating;
                continue;
            }
            if (TryParseYearRange(normalized, out YearSearchCondition? rangeMin, out YearSearchCondition? rangeMax)) {
                year = rangeMin;
                yearMax = rangeMax;
                continue;
            }
            if (TryParseYear(normalized, out YearSearchCondition? parsedYear)) {
                year = parsedYear;
                continue;
            }
            if (TryParseDuration(normalized, out NumericSearchCondition? parsedDuration)) {
                durationMinutes = parsedDuration;
                continue;
            }
            if (TryParseField(normalized, out string field, out string value)) {
                TextSearchCondition? condition = ParseAlternatives(value);
                switch (NormalizeField(field)) {
                    case "code": Add(codes, condition); continue;
                    case "title": Add(titles, condition); continue;
                    case "intro": Add(intros, condition); continue;
                    case "actor": Add(actors, condition); continue;
                    case "director": Add(directors, condition); continue;
                    case "tag": Add(tags, condition); continue;
                    case "customtag": Add(customTags, condition); continue;
                    case "series": Add(series, condition); continue;
                    case "studio": Add(studios, condition); continue;
                    case "library": Add(libraries, condition); continue;
                }
            }

            keywords.Add(normalized);
        }

        return new(SearchTerms(keywords), favorite, watched, unrated, rating, codes, titles, intros, actors, directors, tags, customTags, series, studios, libraries, year, yearMax, durationMinutes, metadataStatusHint, imageStatusHint, missingActors);
    }

    public static IReadOnlyList<AiNaturalSearchChipDto> DescribeParsedChips(SearchCriteria criteria)
    {
        var chips = new List<AiNaturalSearchChipDto>();
        if (criteria.Favorite == true) chips.Add(new("已收藏", "已收藏"));
        else if (criteria.Favorite == false) chips.Add(new("未收藏", "未收藏"));
        if (criteria.Watched == true) chips.Add(new("已观看", "已观看"));
        else if (criteria.Watched == false) chips.Add(new("未观看", "未观看"));
        if (criteria.Unrated) chips.Add(new("未评分", "未评分"));
        if (criteria.Rating is { } r)
        {
            string op = ComparisonSymbol(r.Comparison);
            string num = r.Value % 1 == 0 ? ((int)r.Value).ToString(CultureInfo.InvariantCulture) : r.Value.ToString("0.#", CultureInfo.InvariantCulture);
            chips.Add(new($"评分 {op} {num} 星", $"评分{op}{num}"));
        }
        if (criteria.Year is { } yMin)
        {
            string op = ComparisonSymbol(yMin.Comparison);
            chips.Add(new($"年份 {op} {yMin.Value}", $"年份{op}{yMin.Value}"));
        }
        if (criteria.YearMax is { } yMax)
        {
            string op = ComparisonSymbol(yMax.Comparison);
            chips.Add(new($"年份 {op} {yMax.Value}", $"年份{op}{yMax.Value}"));
        }
        if (criteria.DurationMinutes is { } dur)
        {
            string op = ComparisonSymbol(dur.Comparison);
            string num = dur.Value % 1 == 0 ? ((int)dur.Value).ToString(CultureInfo.InvariantCulture) : dur.Value.ToString("0.#", CultureInfo.InvariantCulture);
            chips.Add(new($"时长 {op} {num} 分钟", $"超过{num}分钟"));
        }
        if (criteria.MetadataStatusHint == "missing") chips.Add(new("未同步", "未同步"));
        else if (criteria.MetadataStatusHint == "complete") chips.Add(new("已同步", "已同步"));
        if (criteria.ImageStatusHint == "missing-cover") chips.Add(new("缺封面", "缺封面"));
        else if (criteria.ImageStatusHint == "missing-fanart") chips.Add(new("缺背景图", "缺背景图"));
        else if (criteria.ImageStatusHint == "missing-screenshot") chips.Add(new("缺截图", "缺截图"));
        else if (criteria.ImageStatusHint == "missing") chips.Add(new("缺图片", "缺图片"));
        if (criteria.MissingActors) chips.Add(new("缺演员", "缺演员"));

        void AddField(IReadOnlyList<TextSearchCondition> items, string label, string prefix)
        {
            foreach (TextSearchCondition group in items)
            {
                string val = string.Join("|", group.Alternatives);
                chips.Add(new($"{label}: {val}", $"{prefix}:{val}"));
            }
        }
        AddField(criteria.Codes, "番号", "番号");
        AddField(criteria.Actors, "演员", "演员");
        AddField(criteria.Directors, "导演", "导演");
        AddField(criteria.Tags, "标签", "标签");
        AddField(criteria.CustomTags, "标签", "自定义标签");
        AddField(criteria.Studios, "厂商", "厂商");
        AddField(criteria.Series, "系列", "系列");
        AddField(criteria.Libraries, "媒体库", "媒体库");
        return chips;
    }

    private static string ComparisonSymbol(SearchComparison c) => c switch
    {
        SearchComparison.GreaterThan => ">",
        SearchComparison.GreaterThanOrEqual => ">=",
        SearchComparison.LessThan => "<",
        SearchComparison.LessThanOrEqual => "<=",
        _ => "=",
    };

    private static void Add(List<TextSearchCondition> target, TextSearchCondition? condition)
    {
        if (condition is not null) target.Add(condition);
    }

    private static TextSearchCondition? ParseAlternatives(string value)
    {
        string[] alternatives = value.Split('|', StringSplitOptions.TrimEntries)
            .Select(NormalizeText)
            .Where(item => item.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return alternatives.Length == 0 ? null : new(alternatives);
    }

    private static IReadOnlyList<string> SearchTerms(IReadOnlyList<string> values) =>
        values.Select(NormalizeText).Where(value => value.Length > 0).ToList();

    private static IEnumerable<string> Tokenize(string query)
    {
        string normalized = query.Replace('\u3000', ' ');
        var token = new System.Text.StringBuilder();
        bool quoted = false;
        foreach (char value in normalized) {
            if (value == '"') {
                quoted = !quoted;
                continue;
            }
            if (char.IsWhiteSpace(value) && !quoted) {
                if (token.Length > 0) {
                    yield return token.ToString();
                    token.Clear();
                }
                continue;
            }
            token.Append(value);
        }
        if (token.Length > 0) yield return token.ToString();
    }

    private static string NormalizeText(string value) => WhitespaceRegex().Replace(value.Replace('\u3000', ' '), " ").Trim();

    private static bool TryParseField(string token, out string field, out string value)
    {
        field = "";
        value = "";
        int index = token.IndexOfAny([':', '：']);
        if (index <= 0 || index == token.Length - 1) return false;
        field = token[..index].Trim();
        value = token[(index + 1)..].Trim();
        return field.Length > 0 && value.Length > 0;
    }

    private static string NormalizeField(string field) => field.Trim().ToLowerInvariant() switch
    {
        "番号" or "code" or "number" => "code",
        "标题" or "片名" or "title" => "title",
        "简介" or "intro" or "description" or "plot" => "intro",
        "演员" or "actor" or "actress" => "actor",
        "导演" or "director" => "director",
        "标签" or "tag" => "tag",
        "自定义标签" or "customtag" or "custom-tag" or "custom_tag" => "customtag",
        "系列" or "series" => "series",
        "厂商" or "制作方" or "studio" or "maker" => "studio",
        "媒体库" or "library" => "library",
        _ => "",
    };

    private static bool TryParseBoolean(string token, string lower, string chineseField, string englishField, out bool value)
    {
        value = false;
        foreach (string separator in new[] { ":", "：" }) {
            if (token.StartsWith(chineseField + separator, StringComparison.Ordinal)) {
                return bool.TryParse(token[(chineseField.Length + separator.Length)..], out value);
            }
            if (lower.StartsWith(englishField + separator, StringComparison.Ordinal)) {
                return bool.TryParse(lower[(englishField.Length + separator.Length)..], out value);
            }
        }
        return false;
    }

    private static bool TryParseRating(string token, out NumericSearchCondition? condition)
    {
        condition = null;
        string normalized = token.Trim()
            .Replace("＞", ">")
            .Replace("＜", "<")
            .Replace("＝", "=");

        Match starPrefix = NaturalStarPrefixRegex().Match(normalized);
        if (starPrefix.Success && TryParseStarNumber(starPrefix.Groups["value"].Value, out double prefixStars)) {
            SearchComparison cmp = starPrefix.Groups["prefix"].Value switch {
                "低于" or "小于" or "不足" => SearchComparison.LessThan,
                "不低于" or "满" => SearchComparison.GreaterThanOrEqual,
                "不超过" => SearchComparison.LessThanOrEqual,
                _ => SearchComparison.GreaterThan,
            };
            condition = new(cmp, Math.Clamp(prefixStars, 0, 5));
            return true;
        }

        Match starSuffix = NaturalStarSuffixRegex().Match(normalized);
        if (starSuffix.Success && TryParseStarNumber(starSuffix.Groups["value"].Value, out double suffixStars)) {
            string opText = starSuffix.Groups["suffix"].Value;
            SearchComparison cmp = opText.Length == 0
                ? SearchComparison.Equal
                : opText.Contains('下')
                    ? SearchComparison.LessThanOrEqual
                    : SearchComparison.GreaterThanOrEqual;
            condition = new(cmp, Math.Clamp(suffixStars, 0, 5));
            return true;
        }

        Match match = RatingRegex().Match(normalized);
        if (!match.Success) return false;
        if (!double.TryParse(match.Groups["value"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)) return false;
        condition = new(ParseComparison(match.Groups["op"].Value), value);
        return true;
    }

    private static bool TryParseStarNumber(string raw, out double value)
    {
        value = 0;
        string trimmed = raw.Trim();
        switch (trimmed) {
            case "零": value = 0; return true;
            case "一": value = 1; return true;
            case "二" or "两": value = 2; return true;
            case "三": value = 3; return true;
            case "四": value = 4; return true;
            case "五": value = 5; return true;
        }
        return double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryParseYearRange(string token, out YearSearchCondition? minCond, out YearSearchCondition? maxCond)
    {
        minCond = null;
        maxCond = null;
        Match rangeMatch = NaturalYearRangeRegex().Match(token.Trim());
        if (!rangeMatch.Success) return false;
        if (!int.TryParse(rangeMatch.Groups["from"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int fromYear)) return false;
        if (!int.TryParse(rangeMatch.Groups["to"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int toYear)) return false;
        if (fromYear > toYear) (fromYear, toYear) = (toYear, fromYear);
        minCond = new(SearchComparison.GreaterThanOrEqual, fromYear);
        maxCond = new(SearchComparison.LessThanOrEqual, toYear);
        return true;
    }

    private static bool TryParseYear(string token, out YearSearchCondition? condition)
    {
        condition = null;
        string normalized = token.Trim()
            .Replace("＞", ">")
            .Replace("＜", "<")
            .Replace("＝", "=");
        Match match = YearRegex().Match(normalized);
        if (match.Success) {
            if (!int.TryParse(match.Groups["value"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)) return false;
            condition = new(ParseComparison(match.Groups["op"].Value), value);
            return true;
        }

        Match naturalMatch = NaturalYearRegex().Match(normalized);
        if (naturalMatch.Success && int.TryParse(naturalMatch.Groups["value"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int natYear)) {
            string suffix = naturalMatch.Groups["suffix"].Value;
            SearchComparison cmp = string.IsNullOrEmpty(suffix)
                ? SearchComparison.Equal
                : suffix.Contains('前')
                    ? SearchComparison.LessThanOrEqual
                    : SearchComparison.GreaterThanOrEqual;
            condition = new(cmp, natYear);
            return true;
        }
        return false;
    }

    private static bool TryParseDuration(string token, out NumericSearchCondition? condition)
    {
        condition = null;
        string normalized = token.Trim()
            .Replace("＞", ">")
            .Replace("＜", "<")
            .Replace("＝", "=");
        Match opMatch = DurationOpRegex().Match(normalized);
        if (opMatch.Success && double.TryParse(opMatch.Groups["value"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double opMinutes)) {
            condition = new(ParseComparison(opMatch.Groups["op"].Value), Math.Max(0, opMinutes));
            return true;
        }
        Match preMatch = NaturalDurationPrefixRegex().Match(normalized);
        if (preMatch.Success && double.TryParse(preMatch.Groups["value"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double preMinutes)) {
            SearchComparison cmp = preMatch.Groups["prefix"].Value switch {
                "不少于" => SearchComparison.GreaterThanOrEqual,
                "不超过" or "至多" => SearchComparison.LessThanOrEqual,
                "少于" or "低于" or "短于" => SearchComparison.LessThan,
                _ => SearchComparison.GreaterThan,
            };
            condition = new(cmp, Math.Max(0, preMinutes));
            return true;
        }
        Match sufMatch = NaturalDurationSuffixRegex().Match(normalized);
        if (sufMatch.Success && double.TryParse(sufMatch.Groups["value"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double sufMinutes)) {
            SearchComparison cmp = sufMatch.Groups["suffix"].Value.Contains('以') && !sufMatch.Groups["suffix"].Value.Contains('上')
                ? SearchComparison.LessThanOrEqual
                : SearchComparison.GreaterThanOrEqual;
            condition = new(cmp, Math.Max(0, sufMinutes));
            return true;
        }
        return false;
    }

    private static SearchComparison ParseComparison(string value) => value switch
    {
        ">" => SearchComparison.GreaterThan,
        ">=" => SearchComparison.GreaterThanOrEqual,
        "<" => SearchComparison.LessThan,
        "<=" => SearchComparison.LessThanOrEqual,
        _ => SearchComparison.Equal,
    };

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"^(?:评分|rating)\s*(?<op>>=|<=|>|<|=|:)?\s*(?<value>\d+(?:\.\d+)?)$", RegexOptions.IgnoreCase)]
    private static partial Regex RatingRegex();

    [GeneratedRegex(@"^(?<prefix>高于|大于|超过|不低于|低于|小于|不足|不超过|满)\s*(?<value>[零一二两三四五]|\d+(?:\.\d+)?)\s*星$")]
    private static partial Regex NaturalStarPrefixRegex();

    [GeneratedRegex(@"^(?<value>[零一二两三四五]|\d+(?:\.\d+)?)\s*星(?<suffix>及以上|以上|及以下|以下)?$")]
    private static partial Regex NaturalStarSuffixRegex();

    [GeneratedRegex(@"^(?:年份|year)\s*(?<op>>=|<=|>|<|=|:)?\s*(?<value>\d{4})$", RegexOptions.IgnoreCase)]
    private static partial Regex YearRegex();

    [GeneratedRegex(@"^(?<from>(?:19|20)\d{2})\s*(?:-|—|～|~|到|至)\s*(?<to>(?:19|20)\d{2})\s*年?$")]
    private static partial Regex NaturalYearRangeRegex();

    [GeneratedRegex(@"^(?<value>(?:19|20)\d{2})\s*年(?<suffix>以后|之后|以来|后|以前|之前|前)?$")]
    private static partial Regex NaturalYearRegex();

    [GeneratedRegex(@"^(?:时长|duration)\s*(?<op>>=|<=|>|<|=|:)?\s*(?<value>\d+(?:\.\d+)?)\s*(?:分钟|分|m|min)?$", RegexOptions.IgnoreCase)]
    private static partial Regex DurationOpRegex();

    [GeneratedRegex(@"^(?:时长\s*)?(?<prefix>超过|大于|长于|不少于|少于|低于|短于|不超过|至多)\s*(?<value>\d+(?:\.\d+)?)\s*(?:分钟|分)$")]
    private static partial Regex NaturalDurationPrefixRegex();

    [GeneratedRegex(@"^(?<value>\d+(?:\.\d+)?)\s*(?:分钟|分)(?<suffix>以上|以内|以下)$")]
    private static partial Regex NaturalDurationSuffixRegex();
}
