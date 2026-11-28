using System.Text.Json.Serialization;

namespace FPlayer.Core.Config;

public enum ThemePreference
{
    Dark,
    Light,
    System
}

public sealed class AppSettings
{
    public ThemePreference Theme { get; set; } = ThemePreference.Dark;
    public string Language { get; set; } = "ko";

    // Playback
    public double Volume { get; set; } = 80;
    public bool IsMuted { get; set; } = false;
    public bool HardwareAcceleration { get; set; } = true;
    public bool ResumePlayback { get; set; } = true;
    public bool AutoLoadFolderPlaylist { get; set; } = true;
    public bool AudioPitchCorrection { get; set; } = true;
    public bool RememberWindowBounds { get; set; } = true;
    public bool AlwaysOnTop { get; set; } = false;
    public bool EnableHoverThumbnail { get; set; } = true;

    // Subtitle
    public string SubtitleFont { get; set; } = "Malgun Gothic";
    public double SubtitleFontSize { get; set; } = 46;
    public int SubtitlePosition { get; set; } = 95; // 0..100 (mpv sub-pos)
    public string SubtitleEncoding { get; set; } = "auto"; // auto, utf-8, cp949, shift_jis

    // Screenshots
    public string ScreenshotDirectory { get; set; } = ""; // empty -> Pictures\FPlayer

    // Window bounds & state
    public double WindowWidth { get; set; } = 1360;
    public double WindowHeight { get; set; } = 900;
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public bool WindowMaximized { get; set; } = false;

    // Custom LGPL libmpv-2.dll path override (empty -> managed %LocalAppData%\FPlayer\engine\libmpv-2.dll)
    public string CustomEnginePath { get; set; } = "";

    // Custom keybindings: ActionName -> KeyGesture string (e.g. "Ctrl+Shift+Right", "Space")
    public Dictionary<string, string> KeyBindings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonIgnore]
    public string ResolvedScreenshotDirectory =>
        string.IsNullOrWhiteSpace(ScreenshotDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "FPlayer")
            : ScreenshotDirectory;
}
