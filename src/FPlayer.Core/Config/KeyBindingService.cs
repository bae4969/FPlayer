namespace FPlayer.Core.Config;

public enum PlayerAction
{
    PlayPause,
    Stop,
    SeekBack5,
    SeekForward5,
    SeekBack30,
    SeekForward30,
    VolumeUp,
    VolumeDown,
    Mute,
    SpeedUp,
    SpeedDown,
    SpeedReset,
    FrameNext,
    FramePrev,
    ToggleFullscreen,
    ExitFullscreen,
    ToggleAlwaysOnTop,
    ToggleFrameless,
    WindowSizeHalf,
    WindowSizeOriginal,
    WindowSizeDouble,
    AbLoopSetA,
    AbLoopSetB,
    AbLoopClear,
    SubtitleSyncMinus,
    SubtitleSyncPlus,
    SubtitleSyncReset,
    ToggleSubtitle,
    CycleSubtitleTrack,
    CycleAudioTrack,
    PrevFile,
    NextFile,
    ScreenshotOriginal,
    ScreenshotWithSub,
    ScreenshotClipboard,
    Rotate90,
    FlipHorizontal,
    CycleAspectRatio,
    TogglePlaylist,
    OpenFile,
    OpenSettings,
    ToggleAudioMini
}

public sealed record KeyBindingDefinition(
    PlayerAction Action,
    string DefaultGesture,
    string CategoryKey,
    string LabelKey);

/// <summary>
/// Manages PotPlayer-compatible default shortcuts and user-customized key bindings.
/// Pure string-normalized gesture representation ("Ctrl+Shift+Right", "Space", "OemOpenBrackets", etc.).
/// </summary>
public sealed class KeyBindingService
{
    public static readonly IReadOnlyList<KeyBindingDefinition> AllDefinitions =
    [
        // Playback & Seek
        new(PlayerAction.PlayPause,          "Space",            "KbCatPlayback", "KbActPlayPause"),
        new(PlayerAction.Stop,               "Ctrl+Space",       "KbCatPlayback", "KbActStop"),
        new(PlayerAction.SeekBack5,          "Left",             "KbCatPlayback", "KbActSeekBack5"),
        new(PlayerAction.SeekForward5,       "Right",            "KbCatPlayback", "KbActSeekForward5"),
        new(PlayerAction.SeekBack30,         "Shift+Left",       "KbCatPlayback", "KbActSeekBack30"),
        new(PlayerAction.SeekForward30,      "Shift+Right",      "KbCatPlayback", "KbActSeekForward30"),
        new(PlayerAction.FramePrev,          "D",                "KbCatPlayback", "KbActFramePrev"),
        new(PlayerAction.FrameNext,          "F",                "KbCatPlayback", "KbActFrameNext"),
        new(PlayerAction.SpeedDown,          "X",                "KbCatPlayback", "KbActSpeedDown"),
        new(PlayerAction.SpeedUp,            "C",                "KbCatPlayback", "KbActSpeedUp"),
        new(PlayerAction.SpeedReset,         "Z",                "KbCatPlayback", "KbActSpeedReset"),
        new(PlayerAction.AbLoopSetA,         "OemOpenBrackets",  "KbCatPlayback", "KbActAbLoopA"),
        new(PlayerAction.AbLoopSetB,         "OemCloseBrackets", "KbCatPlayback", "KbActAbLoopB"),
        new(PlayerAction.AbLoopClear,        "OemPipe",          "KbCatPlayback", "KbActAbLoopClear"),
        new(PlayerAction.PrevFile,           "PageUp",           "KbCatPlayback", "KbActPrevFile"),
        new(PlayerAction.NextFile,           "PageDown",         "KbCatPlayback", "KbActNextFile"),

        // Audio & Subtitle
        new(PlayerAction.VolumeUp,           "Up",               "KbCatAudioSub", "KbActVolumeUp"),
        new(PlayerAction.VolumeDown,         "Down",             "KbCatAudioSub", "KbActVolumeDown"),
        new(PlayerAction.Mute,               "M",                "KbCatAudioSub", "KbActMute"),
        new(PlayerAction.CycleAudioTrack,    "Alt+A",            "KbCatAudioSub", "KbActCycleAudio"),
        new(PlayerAction.ToggleSubtitle,     "Alt+H",            "KbCatAudioSub", "KbActToggleSub"),
        new(PlayerAction.CycleSubtitleTrack, "Alt+L",            "KbCatAudioSub", "KbActCycleSub"),
        new(PlayerAction.SubtitleSyncMinus,  "OemComma",         "KbCatAudioSub", "KbActSubSyncMinus"),
        new(PlayerAction.SubtitleSyncPlus,   "OemPeriod",        "KbCatAudioSub", "KbActSubSyncPlus"),
        new(PlayerAction.SubtitleSyncReset,  "OemQuestion",      "KbCatAudioSub", "KbActSubSyncReset"),

        // Video & Window
        new(PlayerAction.ToggleFullscreen,   "Return",           "KbCatVideoWin", "KbActFullscreen"),
        new(PlayerAction.ExitFullscreen,     "Escape",           "KbCatVideoWin", "KbActExitFullscreen"),
        new(PlayerAction.ToggleAlwaysOnTop,  "Ctrl+T",           "KbCatVideoWin", "KbActAlwaysOnTop"),
        new(PlayerAction.ToggleFrameless,    "Ctrl+B",           "KbCatVideoWin", "KbActFrameless"),
        new(PlayerAction.WindowSizeHalf,     "D1",               "KbCatVideoWin", "KbActSizeHalf"),
        new(PlayerAction.WindowSizeOriginal, "D2",               "KbCatVideoWin", "KbActSizeOriginal"),
        new(PlayerAction.WindowSizeDouble,   "D3",               "KbCatVideoWin", "KbActSizeDouble"),
        new(PlayerAction.CycleAspectRatio,   "F5",               "KbCatVideoWin", "KbActAspectRatio"),
        new(PlayerAction.Rotate90,           "Alt+K",            "KbCatVideoWin", "KbActRotate90"),
        new(PlayerAction.FlipHorizontal,     "Ctrl+V",           "KbCatVideoWin", "KbActFlipH"),
        new(PlayerAction.ToggleAudioMini,    "Ctrl+M",           "KbCatVideoWin", "KbActAudioMini"),

        // Capture & UI
        new(PlayerAction.ScreenshotOriginal,  "Ctrl+E",          "KbCatTools",    "KbActShotOrig"),
        new(PlayerAction.ScreenshotWithSub,   "Ctrl+Alt+E",      "KbCatTools",    "KbActShotSub"),
        new(PlayerAction.ScreenshotClipboard, "Ctrl+C",          "KbCatTools",    "KbActShotClip"),
        new(PlayerAction.TogglePlaylist,      "F6",              "KbCatTools",    "KbActPlaylist"),
        new(PlayerAction.OpenFile,            "Ctrl+O",          "KbCatTools",    "KbActOpenFile"),
        new(PlayerAction.OpenSettings,        "F2",              "KbCatTools",    "KbActSettings"),
    ];

    private readonly Dictionary<PlayerAction, string> _actionToGesture = new();
    private readonly Dictionary<string, PlayerAction> _gestureToAction = new(StringComparer.OrdinalIgnoreCase);

    public KeyBindingService(IDictionary<string, string>? overrides = null)
    {
        Load(overrides);
    }

    public void Load(IDictionary<string, string>? overrides)
    {
        _actionToGesture.Clear();
        _gestureToAction.Clear();

        foreach (var def in AllDefinitions)
        {
            var gesture = def.DefaultGesture;
            if (overrides != null && overrides.TryGetValue(def.Action.ToString(), out var custom))
                gesture = NormalizeGesture(custom);

            _actionToGesture[def.Action] = gesture;
            if (!string.IsNullOrEmpty(gesture))
                _gestureToAction[gesture] = def.Action;
        }
    }

    public string GetGesture(PlayerAction action) =>
        _actionToGesture.TryGetValue(action, out var g) ? g : string.Empty;

    public bool TryResolveAction(string gesture, out PlayerAction action)
    {
        var norm = NormalizeGesture(gesture);
        return _gestureToAction.TryGetValue(norm, out action);
    }

    /// <summary>
    /// Assigns a new gesture to an action. Returns the conflicting action if another action already used it (and clears that conflict).
    /// </summary>
    public PlayerAction? SetBinding(PlayerAction action, string rawGesture)
    {
        var norm = NormalizeGesture(rawGesture);
        PlayerAction? displaced = null;

        if (_actionToGesture.TryGetValue(action, out var oldGesture) && !string.IsNullOrEmpty(oldGesture))
            _gestureToAction.Remove(oldGesture);

        if (!string.IsNullOrEmpty(norm) && _gestureToAction.TryGetValue(norm, out var existing) && existing != action)
        {
            displaced = existing;
            _actionToGesture[existing] = string.Empty;
            _gestureToAction.Remove(norm);
        }

        _actionToGesture[action] = norm;
        if (!string.IsNullOrEmpty(norm))
            _gestureToAction[norm] = action;

        return displaced;
    }

    public void ResetToDefaults()
    {
        Load(null);
    }

    public Dictionary<string, string> ExportOverrides()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var def in AllDefinitions)
        {
            var current = GetGesture(def.Action);
            if (!current.Equals(def.DefaultGesture, StringComparison.OrdinalIgnoreCase))
                result[def.Action.ToString()] = current;
        }
        return result;
    }

    public static string NormalizeGesture(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var parts = raw.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool ctrl = false, alt = false, shift = false;
        string? mainKey = null;

        foreach (var p in parts)
        {
            if (p.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || p.Equals("Control", StringComparison.OrdinalIgnoreCase))
                ctrl = true;
            else if (p.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                alt = true;
            else if (p.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                shift = true;
            else
                mainKey = CanonicalKeyName(p);
        }

        if (string.IsNullOrEmpty(mainKey)) return string.Empty;

        var list = new List<string>(4);
        if (ctrl) list.Add("Ctrl");
        if (alt) list.Add("Alt");
        if (shift) list.Add("Shift");
        list.Add(mainKey);
        return string.Join("+", list);
    }

    public static string FormatForDisplay(string gesture)
    {
        if (string.IsNullOrWhiteSpace(gesture)) return "—";
        var parts = gesture.Split('+');
        for (int i = 0; i < parts.Length; i++)
        {
            parts[i] = parts[i] switch
            {
                "Return" => "Enter",
                "Escape" => "Esc",
                "PageUp" => "PgUp",
                "PageDown" => "PgDn",
                "Left" => "←",
                "Right" => "→",
                "Up" => "↑",
                "Down" => "↓",
                "OemOpenBrackets" => "[",
                "OemCloseBrackets" => "]",
                "OemPipe" or "Oem5" => "\\",
                "OemComma" => ",",
                "OemPeriod" => ".",
                "OemQuestion" => "/",
                "D1" => "1",
                "D2" => "2",
                "D3" => "3",
                "D4" => "4",
                "D5" => "5",
                "D6" => "6",
                "D7" => "7",
                "D8" => "8",
                "D9" => "9",
                "D0" => "0",
                var other => other
            };
        }
        return string.Join(" + ", parts);
    }

    private static string CanonicalKeyName(string key) => key switch
    {
        "Enter" => "Return",
        "Esc" => "Escape",
        "PgUp" => "PageUp",
        "PgDn" => "PageDown",
        "Oem5" => "OemPipe",
        "[" => "OemOpenBrackets",
        "]" => "OemCloseBrackets",
        "\\" => "OemPipe",
        "," or "<" => "OemComma",
        "." or ">" => "OemPeriod",
        "/" or "?" => "OemQuestion",
        "1" => "D1",
        "2" => "D2",
        "3" => "D3",
        _ => key
    };
}
