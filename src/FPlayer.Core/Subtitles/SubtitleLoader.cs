using System.Text;
using FPlayer.Core.Playback;

namespace FPlayer.Core.Subtitles;

public sealed record PreparedSubtitle(string FilePath, string Title, bool IsTemporary);

/// <summary>
/// Prepares external subtitle files for libmpv.
/// Korean SMI/SAMI files are converted to UTF-8 ASS files (one per language class) in a temp session cache.
/// </summary>
public sealed class SubtitleLoader : IDisposable
{
    private readonly string _cacheDir;

    public SubtitleLoader()
    {
        _cacheDir = Path.Combine(Path.GetTempPath(), "FPlayer_Subs", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_cacheDir);
    }

    public IReadOnlyList<PreparedSubtitle> PrepareForMpv(string subtitlePath, string encodingPreference = "auto")
    {
        if (string.IsNullOrWhiteSpace(subtitlePath) || !File.Exists(subtitlePath))
            return [];

        if (!MediaFormats.IsSmiSubtitle(subtitlePath))
            return [new PreparedSubtitle(Path.GetFullPath(subtitlePath), Path.GetFileName(subtitlePath), false)];

        var tracks = SmiToAssConverter.ConvertFile(subtitlePath, encodingPreference);
        if (tracks.Count == 0)
            return [];

        var baseName = Path.GetFileNameWithoutExtension(subtitlePath);
        var list = new List<PreparedSubtitle>(tracks.Count);

        for (int i = 0; i < tracks.Count; i++)
        {
            var t = tracks[i];
            var safeCls = SanitizeFileToken(t.LanguageClass);
            var outPath = Path.Combine(_cacheDir, $"{baseName}.{i}_{safeCls}.ass");
            File.WriteAllText(outPath, t.AssContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            list.Add(new PreparedSubtitle(outPath, t.DisplayName, IsTemporary: true));
        }

        return list;
    }

    /// <summary>
    /// Finds .smi / .sami files matching the video's base filename in the same directory.
    /// </summary>
    public static IReadOnlyList<string> FindMatchingSmiFiles(string videoPath)
    {
        if (string.IsNullOrWhiteSpace(videoPath) || !File.Exists(videoPath))
            return [];

        var dir = Path.GetDirectoryName(videoPath);
        var stem = Path.GetFileNameWithoutExtension(videoPath);
        if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(stem))
            return [];

        var matches = new List<string>();
        foreach (var file in Directory.EnumerateFiles(dir))
        {
            if (!MediaFormats.IsSmiSubtitle(file)) continue;
            var fStem = Path.GetFileNameWithoutExtension(file);
            if (fStem.Equals(stem, StringComparison.OrdinalIgnoreCase) ||
                fStem.StartsWith(stem + ".", StringComparison.OrdinalIgnoreCase))
            {
                matches.Add(file);
            }
        }
        return matches;
    }

    private static string SanitizeFileToken(string s)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
            sb.Append(Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);
        return sb.Length == 0 ? "sub" : sb.ToString();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_cacheDir))
                Directory.Delete(_cacheDir, recursive: true);
        }
        catch { }
    }
}
