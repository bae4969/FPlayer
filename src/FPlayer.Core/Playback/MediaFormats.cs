namespace FPlayer.Core.Playback;

public enum MediaKind
{
    Unknown,
    Video,
    Audio,
    Subtitle
}

public static class MediaFormats
{
    public static readonly string[] VideoExtensions =
    [
        ".mp4", ".mkv", ".avi", ".mov", ".webm", ".wmv", ".ts", ".m2ts",
        ".m4v", ".flv", ".mpg", ".mpeg", ".vob", ".3gp", ".ogv", ".rmvb", ".asf"
    ];

    public static readonly string[] AudioExtensions =
    [
        ".mp3", ".flac", ".wav", ".aac", ".ogg", ".m4a", ".opus", ".wma", ".alac", ".ape", ".aiff"
    ];

    public static readonly string[] SubtitleExtensions =
    [
        ".srt", ".ass", ".ssa", ".smi", ".sami", ".vtt", ".sub", ".idx", ".sup", ".lrc"
    ];

    public static readonly string[] AssociationExtensions =
    [
        ".mp4", ".mkv", ".avi", ".mov", ".webm", ".wmv", ".ts", ".m4v", ".flv", ".mpg",
        ".mp3", ".flac", ".wav", ".aac", ".ogg", ".m4a", ".opus", ".wma"
    ];

    private static readonly HashSet<string> VideoSet = new(VideoExtensions, StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> AudioSet = new(AudioExtensions, StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> SubtitleSet = new(SubtitleExtensions, StringComparer.OrdinalIgnoreCase);

    public static MediaKind Classify(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return MediaKind.Unknown;
        var ext = Path.GetExtension(path);
        if (string.IsNullOrEmpty(ext)) return MediaKind.Unknown;
        if (VideoSet.Contains(ext)) return MediaKind.Video;
        if (AudioSet.Contains(ext)) return MediaKind.Audio;
        if (SubtitleSet.Contains(ext)) return MediaKind.Subtitle;
        return MediaKind.Unknown;
    }

    public static bool IsPlayable(string? path)
    {
        var kind = Classify(path);
        return kind is MediaKind.Video or MediaKind.Audio;
    }

    public static bool IsVideo(string? path) => Classify(path) == MediaKind.Video;
    public static bool IsAudio(string? path) => Classify(path) == MediaKind.Audio;
    public static bool IsSubtitle(string? path) => Classify(path) == MediaKind.Subtitle;

    public static bool IsSmiSubtitle(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var ext = Path.GetExtension(path);
        return ext.Equals(".smi", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".sami", StringComparison.OrdinalIgnoreCase);
    }
}
