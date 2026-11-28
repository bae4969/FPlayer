using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace FPlayer.Core.Subtitles;

public sealed record ConvertedSubtitleTrack(
    string LanguageClass,
    string DisplayName,
    string AssContent,
    int EventCount);

/// <summary>
/// Converts Korean-style SMI (SAMI) subtitle files into clean ASS format for libmpv/libass rendering.
/// Handles CP949/EUC-KR auto-detection, multi-language P classes (KRCC/ENCC/etc.),
/// &amp;nbsp; clear-sync timestamps, HTML formatting tags, and overlapping/missing end times.
/// </summary>
public static partial class SmiToAssConverter
{
    private const int DefaultMaxDurationMs = 5000;
    private const int MinDurationMs = 150;

    static SmiToAssConverter()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static IReadOnlyList<ConvertedSubtitleTrack> ConvertFile(string smiFilePath, string encodingPreference = "auto")
    {
        var bytes = File.ReadAllBytes(smiFilePath);
        var text = DecodeBytes(bytes, encodingPreference);
        return ConvertText(text);
    }

    public static string DecodeBytes(byte[] bytes, string encodingPreference = "auto")
    {
        if (bytes.Length == 0) return string.Empty;

        // Explicit encoding override
        if (!string.IsNullOrWhiteSpace(encodingPreference) &&
            !encodingPreference.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            var enc = encodingPreference.ToLowerInvariant() switch
            {
                "utf-8" or "utf8" => new UTF8Encoding(false),
                "cp949" or "euc-kr" or "949" => Encoding.GetEncoding(949),
                "shift_jis" or "cp932" or "932" => Encoding.GetEncoding(932),
                _ => new UTF8Encoding(false)
            };
            return enc.GetString(bytes);
        }

        // BOM checks
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

        // Strict UTF-8 check; if invalid byte sequences exist, fall back to Korean CP949
        try
        {
            var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            return strictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(949).GetString(bytes);
        }
    }

    public static IReadOnlyList<ConvertedSubtitleTrack> ConvertText(string smiText)
    {
        if (string.IsNullOrWhiteSpace(smiText))
            return [];

        // Extract friendly class names from <STYLE> block (e.g., .KRCC { Name: 한국어; lang: ko-KR; })
        var classDisplayNames = ParseStyleClassNames(smiText);

        // Strip HTML comments
        var cleaned = HtmlCommentRegex().Replace(smiText, string.Empty);

        // Locate <SYNC Start=...> markers
        var syncMatches = SyncTagRegex().Matches(cleaned);
        if (syncMatches.Count == 0)
            return [];

        // Track cues per language class
        var cuesByClass = new Dictionary<string, List<(int StartMs, string RawHtml)>>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < syncMatches.Count; i++)
        {
            var match = syncMatches[i];
            if (!int.TryParse(match.Groups["start"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var startMs))
                continue;
            if (startMs < 0) startMs = 0;

            int contentStart = match.Index + match.Length;
            int contentEnd = (i + 1 < syncMatches.Count) ? syncMatches[i + 1].Index : cleaned.Length;
            var block = cleaned[contentStart..contentEnd];

            // Trim trailing closing </BODY> or </SAMI>
            var bodyEndIdx = block.IndexOf("</body", StringComparison.OrdinalIgnoreCase);
            if (bodyEndIdx >= 0) block = block[..bodyEndIdx];

            var pMatches = PTagRegex().Matches(block);
            if (pMatches.Count == 0)
            {
                AddCue(cuesByClass, "DEFAULT", startMs, block);
            }
            else
            {
                for (int p = 0; p < pMatches.Count; p++)
                {
                    var pm = pMatches[p];
                    var cls = pm.Groups["cls"].Success && !string.IsNullOrWhiteSpace(pm.Groups["cls"].Value)
                        ? pm.Groups["cls"].Value.Trim().ToUpperInvariant()
                        : "DEFAULT";

                    int pStart = pm.Index + pm.Length;
                    int pEnd = (p + 1 < pMatches.Count) ? pMatches[p + 1].Index : block.Length;
                    var pHtml = block[pStart..pEnd];
                    AddCue(cuesByClass, cls, startMs, pHtml);
                }
            }
        }

        var results = new List<ConvertedSubtitleTrack>();
        foreach (var (cls, rawCues) in cuesByClass)
        {
            rawCues.Sort((a, b) => a.StartMs.CompareTo(b.StartMs));
            var dialogues = new List<(int StartMs, int EndMs, string AssText)>();

            for (int i = 0; i < rawCues.Count; i++)
            {
                var assText = ConvertHtmlFragmentToAss(rawCues[i].RawHtml);
                if (string.IsNullOrWhiteSpace(assText))
                    continue; // &nbsp; or empty clear-sync marker

                int startMs = rawCues[i].StartMs;
                int endMs = (i + 1 < rawCues.Count)
                    ? rawCues[i + 1].StartMs
                    : startMs + DefaultMaxDurationMs;

                if (endMs <= startMs)
                    endMs = startMs + MinDurationMs;
                else if (endMs - startMs > 30000)
                    endMs = startMs + DefaultMaxDurationMs;

                dialogues.Add((startMs, endMs, assText));
            }

            if (dialogues.Count == 0)
                continue;

            var displayName = ResolveDisplayName(cls, classDisplayNames);
            var ass = BuildAssDocument(displayName, dialogues);
            results.Add(new ConvertedSubtitleTrack(cls, displayName, ass, dialogues.Count));
        }

        // Prefer Korean track first if multiple language tracks exist
        results.Sort((a, b) =>
        {
            int Score(ConvertedSubtitleTrack t) =>
                t.LanguageClass.Contains("KR", StringComparison.OrdinalIgnoreCase) ||
                t.DisplayName.Contains("한국", StringComparison.OrdinalIgnoreCase) ||
                t.DisplayName.Contains("Korean", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
            return Score(a).CompareTo(Score(b));
        });

        return results;
    }

    private static void AddCue(Dictionary<string, List<(int, string)>> map, string cls, int startMs, string html)
    {
        if (!map.TryGetValue(cls, out var list))
        {
            list = [];
            map[cls] = list;
        }
        list.Add((startMs, html));
    }

    private static Dictionary<string, string> ParseStyleClassNames(string smiText)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in StyleClassRegex().Matches(smiText))
        {
            var cls = m.Groups["cls"].Value.Trim().ToUpperInvariant();
            var body = m.Groups["body"].Value;
            var nameMatch = StyleNamePropRegex().Match(body);
            if (nameMatch.Success)
            {
                var name = nameMatch.Groups["val"].Value.Trim().Trim('"', '\'');
                if (!string.IsNullOrWhiteSpace(name))
                    result[cls] = name;
            }
        }
        return result;
    }

    private static string ResolveDisplayName(string cls, Dictionary<string, string> styleNames)
    {
        if (styleNames.TryGetValue(cls, out var name))
            return name;
        return cls switch
        {
            "KRCC" or "KOCC" or "KOREAN" => "한국어 (SMI)",
            "ENCC" or "USCC" or "ENGLISH" => "English (SMI)",
            "JPCC" or "JACC" => "日本語 (SMI)",
            "DEFAULT" => "SMI 자막",
            _ => $"{cls} (SMI)"
        };
    }

    public static string ConvertHtmlFragmentToAss(string html)
    {
        if (string.IsNullOrWhiteSpace(html)) return string.Empty;

        // Normalize raw newlines inside HTML source to spaces (SMI uses <br> for line breaks)
        var s = html.Replace("\r\n", " ").Replace("\n", " ").Replace("\r", " ");

        // Remove closing </p>, </sync>
        s = ClosingBlockTagRegex().Replace(s, string.Empty);

        // Convert <br> / <br/> to ASS line break token
        s = BrTagRegex().Replace(s, "\n");

        // Convert inline formatting tags
        s = ItalicOpenRegex().Replace(s, "{\\i1}");
        s = ItalicCloseRegex().Replace(s, "{\\i0}");
        s = BoldOpenRegex().Replace(s, "{\\b1}");
        s = BoldCloseRegex().Replace(s, "{\\b0}");
        s = UnderlineOpenRegex().Replace(s, "{\\u1}");
        s = UnderlineCloseRegex().Replace(s, "{\\u0}");

        // Convert <font color=...> to ASS {\c&HBBGGRR&}
        s = FontOpenRegex().Replace(s, m =>
        {
            var colorMatch = ColorAttrRegex().Match(m.Value);
            if (colorMatch.Success && TryParseHtmlColorToAssBgr(colorMatch.Groups["col"].Value, out var bgr))
                return $"{{\\c&H{bgr}&}}";
            return string.Empty;
        });
        s = FontCloseRegex().Replace(s, "{\\c}");

        // Strip any remaining unknown HTML tags
        s = AnyHtmlTagRegex().Replace(s, string.Empty);

        // Decode HTML entities (&nbsp;, &amp;, &lt;, &#...;)
        s = WebUtility.HtmlDecode(s);
        // Replace non-breaking space U+00A0 with normal space for blank check
        s = s.Replace('\u00A0', ' ');

        // Clean each line and join with ASS \N
        var lines = s.Split('\n')
            .Select(l => CollapseSpacesRegex().Replace(l, " ").Trim())
            .Where(l => !string.IsNullOrEmpty(l))
            .ToList();

        if (lines.Count == 0) return string.Empty;

        // Check if text contains only ASS override tags without visible characters
        var combined = string.Join(@"\N", lines);
        var visible = AssOverrideTagRegex().Replace(combined, string.Empty).Replace(@"\N", string.Empty).Trim();
        return string.IsNullOrEmpty(visible) ? string.Empty : combined;
    }

    private static bool TryParseHtmlColorToAssBgr(string rawColor, out string bgrHex)
    {
        bgrHex = string.Empty;
        var c = rawColor.Trim().Trim('"', '\'').ToLowerInvariant();
        if (string.IsNullOrEmpty(c)) return false;

        c = c switch
        {
            "white" => "#ffffff",
            "black" => "#000000",
            "red" => "#ff0000",
            "green" => "#00ff00",
            "lime" => "#00ff00",
            "blue" => "#0000ff",
            "yellow" => "#ffff00",
            "cyan" or "aqua" => "#00ffff",
            "magenta" or "fuchsia" => "#ff00ff",
            "orange" => "#ffa500",
            "pink" => "#ffc0cb",
            "silver" => "#c0c0c0",
            "gray" or "grey" => "#808080",
            "skyblue" => "#87ceeb",
            "gold" => "#ffd700",
            _ => c
        };

        var hex = c.TrimStart('#');
        if (hex.Length == 3)
            hex = $"{hex[0]}{hex[0]}{hex[1]}{hex[1]}{hex[2]}{hex[2]}";

        if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
            return false;

        var r = hex[0..2];
        var g = hex[2..4];
        var b = hex[4..6];
        bgrHex = $"{b}{g}{r}".ToUpperInvariant();
        return true;
    }

    private static string BuildAssDocument(string title, List<(int StartMs, int EndMs, string AssText)> dialogues)
    {
        var sb = new StringBuilder(dialogues.Count * 64 + 512);
        sb.AppendLine("[Script Info]");
        sb.AppendLine($"Title: {title}");
        sb.AppendLine("ScriptType: v4.00+");
        sb.AppendLine("PlayResX: 1920");
        sb.AppendLine("PlayResY: 1080");
        sb.AppendLine("ScaledBorderAndShadow: yes");
        sb.AppendLine();
        sb.AppendLine("[V4+ Styles]");
        sb.AppendLine("Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding");
        sb.AppendLine("Style: Default,Malgun Gothic,58,&H00FFFFFF,&H000000FF,&H00121212,&H64000000,-1,0,0,0,100,100,0,0,1,2.6,1.2,2,40,40,42,1");
        sb.AppendLine();
        sb.AppendLine("[Events]");
        sb.AppendLine("Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text");

        foreach (var (startMs, endMs, text) in dialogues)
        {
            sb.Append("Dialogue: 0,");
            sb.Append(FormatAssTime(startMs));
            sb.Append(',');
            sb.Append(FormatAssTime(endMs));
            sb.Append(",Default,,0,0,0,,");
            sb.AppendLine(text);
        }

        return sb.ToString();
    }

    public static string FormatAssTime(int ms)
    {
        if (ms < 0) ms = 0;
        var ts = TimeSpan.FromMilliseconds(ms);
        int hours = (int)ts.TotalHours;
        int centis = ts.Milliseconds / 10;
        return $"{hours}:{ts.Minutes:D2}:{ts.Seconds:D2}.{centis:D2}";
    }

    [GeneratedRegex(@"<!--[\s\S]*?-->", RegexOptions.Compiled)]
    private static partial Regex HtmlCommentRegex();

    [GeneratedRegex(@"<sync\b[^>]*?\bstart\s*=\s*[""']?(?<start>-?\d+)[""']?[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex SyncTagRegex();

    [GeneratedRegex(@"<p\b(?:\s+[^>]*?\bclass\s*=\s*[""']?(?<cls>[^""'\s>]+)[""']?)?[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex PTagRegex();

    [GeneratedRegex(@"\.(?<cls>[A-Za-z0-9_-]+)\s*\{(?<body>[^}]*)\}", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex StyleClassRegex();

    [GeneratedRegex(@"\bname\s*:\s*(?<val>[^;}\r\n]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex StyleNamePropRegex();

    [GeneratedRegex(@"</(?:p|sync|body|sami)\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ClosingBlockTagRegex();

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex BrTagRegex();

    [GeneratedRegex(@"<i\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ItalicOpenRegex();

    [GeneratedRegex(@"</i\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ItalicCloseRegex();

    [GeneratedRegex(@"<b\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex BoldOpenRegex();

    [GeneratedRegex(@"</b\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex BoldCloseRegex();

    [GeneratedRegex(@"<u\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex UnderlineOpenRegex();

    [GeneratedRegex(@"</u\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex UnderlineCloseRegex();

    [GeneratedRegex(@"<font\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex FontOpenRegex();

    [GeneratedRegex(@"</font\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex FontCloseRegex();

    [GeneratedRegex(@"\bcolor\s*=\s*(?<col>[""']?[^""'\s>]+[""']?)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ColorAttrRegex();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.Compiled)]
    private static partial Regex AnyHtmlTagRegex();

    [GeneratedRegex(@"\s{2,}", RegexOptions.Compiled)]
    private static partial Regex CollapseSpacesRegex();

    [GeneratedRegex(@"\{[^}]*\}", RegexOptions.Compiled)]
    private static partial Regex AssOverrideTagRegex();
}
