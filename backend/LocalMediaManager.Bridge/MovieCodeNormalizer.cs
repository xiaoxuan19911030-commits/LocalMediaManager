using System.Text.RegularExpressions;

namespace LocalMediaManager.Bridge;

public static partial class MovieCodeNormalizer
{
    private static readonly HashSet<string> BlockedPrefixes = new(StringComparer.OrdinalIgnoreCase) {
        "COM", "NET", "ORG", "XYZ", "VIP", "TOP", "CC", "ME", "TV", "CN", "JP", "TW", "HK",
        "IO", "CO", "LA", "PW", "GG", "TO", "SX", "INFO", "SITE", "APP", "CLUB", "PRO", "ONE",
        "WWW", "HTTP", "HTTPS", "MP4", "MKV", "AVI", "WMV", "MOV",
    };

    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string cleaned = DomainNoisePattern().Replace(value, " ");
        cleaned = GluedFpsPattern().Replace(cleaned, " ");
        string upper = cleaned.ToUpperInvariant().Replace('_', '-');

        Match fc2 = Fc2PpvPattern().Match(upper);
        if (fc2.Success)
            return $"FC2-PPV-{fc2.Groups["number"].Value}";

        Match numericStudio = NumericStudioPattern().Match(upper);
        if (numericStudio.Success && !BlockedPrefixes.Contains(numericStudio.Groups["prefix"].Value)) {
            string number = numericStudio.Groups["number"].Value;
            bool compact = !numericStudio.Groups["sep"].Success;
            if (compact) number = NormalizeCompactDmmDigits(number);
            else if (number.Length == 5 && number.StartsWith("00", StringComparison.Ordinal)) number = number[2..];
            return $"{numericStudio.Groups["studio"].Value}{numericStudio.Groups["prefix"].Value}-{number}";
        }

        Match subSeries = SubSeriesPattern().Match(upper);
        if (subSeries.Success && !BlockedPrefixes.Contains(subSeries.Groups["prefix"].Value))
            return $"{subSeries.Groups["prefix"].Value}-{subSeries.Groups["series"].Value}{subSeries.Groups["number"].Value}";

        foreach (Match match in CodePattern().Matches(upper)) {
            string prefix = match.Groups["prefix"].Value;
            if (BlockedPrefixes.Contains(prefix)) continue;
            string number = match.Groups["number"].Value;
            bool compact = !match.Groups["sep"].Success;
            if (compact) number = NormalizeCompactDmmDigits(number);
            else if (number.Length == 5 && number.StartsWith("00", StringComparison.Ordinal)) number = number[2..];
            return $"{prefix}-{number}";
        }
        return null;
    }

    internal static string NormalizeCompactDmmDigits(string digits)
    {
        if (digits.Length == 5) {
            if (digits.StartsWith("00", StringComparison.Ordinal)) return digits[2..];
            if (digits[0] == '0' && digits[1] != '0') return digits[1..];
        }
        return digits;
    }

    [GeneratedRegex(@"(?i)(?:https?://)?(?:www\.)?[a-z0-9-]+(?:\.[a-z0-9-]+)*\.(?:com|net|org|xyz|vip|top|cc|me|tv|cn|jp|tw|hk|io|co|la|pw|gg|to|sx|info|site|app|club|pro|one)(?:[/@_\-\s]+|(?=$))", RegexOptions.CultureInvariant)]
    private static partial Regex DomainNoisePattern();

    [GeneratedRegex(@"(?i)(?<=\d{3})(?:4K)?(?:60|120)FPS(?=$|[^A-Z0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex GluedFpsPattern();

    [GeneratedRegex(@"(?<![A-Z0-9])FC2[-\s]*(?:PPV[-\s]*)?(?<number>\d{5,9})(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex Fc2PpvPattern();

    [GeneratedRegex(@"(?<![A-Z0-9])(?<studio>\d{2,4})(?<prefix>[A-Z]{2,10})(?<sep>[-\s]+)?(?<number>\d{2,6})(?:[-\s]*(?:C|CH|UC|U|UN|4K|HD|FHD|UHD|SD|HHB|HH|J|S|H|F))?(?![A-Z0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex NumericStudioPattern();

    [GeneratedRegex(@"(?<![A-Z0-9])(?<prefix>[A-Z]{2,8})[-\s]+(?<series>[A-Z])(?<number>\d{2,4})(?![A-Z0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex SubSeriesPattern();

    [GeneratedRegex(@"(?<![A-Z0-9])(?<prefix>[A-Z]{2,10})(?<sep>[-\s]+)?(?<number>\d{2,6})(?:[-\s]*(?:C|CH|UC|U|UN|4K|HD|FHD|UHD|SD|HHB|HH|J|S|H|F))?(?![A-Z0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();
}
