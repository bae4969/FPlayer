using System.Globalization;
using System.Text.RegularExpressions;

namespace FPlayer.Core.Subtitles;

public sealed record LyricLine(double TimeSeconds, string Text);

/// <summary>
/// Parses standard .lrc synchronized lyric files (including multi-timestamp lines).
/// </summary>
public static partial class LrcParser
{
    public static IReadOnlyList<LyricLine> ParseFile(string lrcPath)
    {
        if (!File.Exists(lrcPath)) return [];
        var bytes = File.ReadAllBytes(lrcPath);
        var text = SmiToAssConverter.DecodeBytes(bytes, "auto");
        return ParseText(text);
    }

    public static IReadOnlyList<LyricLine> ParseText(string lrcText)
    {
        if (string.IsNullOrWhiteSpace(lrcText)) return [];

        var lines = new List<LyricLine>();
        foreach (var raw in lrcText.Replace("\r\n", "\n").Split('\n'))
        {
            var matches = TimestampRegex().Matches(raw);
            if (matches.Count == 0) continue;

            var last = matches[^1];
            var lyricText = raw[(last.Index + last.Length)..].Trim();

            foreach (Match m in matches)
            {
                int min = int.Parse(m.Groups["min"].Value, CultureInfo.InvariantCulture);
                double sec = double.Parse(m.Groups["sec"].Value, CultureInfo.InvariantCulture);
                lines.Add(new LyricLine(min * 60.0 + sec, lyricText));
            }
        }

        lines.Sort((a, b) => a.TimeSeconds.CompareTo(b.TimeSeconds));
        return lines;
    }

    public static int FindActiveLineIndex(IReadOnlyList<LyricLine> lyrics, double positionSeconds)
    {
        if (lyrics.Count == 0) return -1;
        int lo = 0, hi = lyrics.Count - 1, ans = -1;
        while (lo <= hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (lyrics[mid].TimeSeconds <= positionSeconds + 0.05)
            {
                ans = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }
        return ans;
    }

    public static string? FindMatchingLrcPath(string audioFilePath)
    {
        if (string.IsNullOrWhiteSpace(audioFilePath)) return null;
        var candidate = Path.ChangeExtension(audioFilePath, ".lrc");
        return File.Exists(candidate) ? candidate : null;
    }

    [GeneratedRegex(@"\[(?<min>\d{1,3}):(?<sec>\d{1,2}(?:\.\d{1,3})?)\]", RegexOptions.Compiled)]
    private static partial Regex TimestampRegex();
}
