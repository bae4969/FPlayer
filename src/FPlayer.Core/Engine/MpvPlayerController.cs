using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using FPlayer.Core.Config;
using FPlayer.Core.Playback;
using FPlayer.Core.Subtitles;

namespace FPlayer.Core.Engine;

public sealed record MediaTrackInfo(
    long Id,
    string Type, // "video", "audio", "sub"
    string Title,
    string Language,
    string Codec,
    bool IsSelected,
    bool IsExternal,
    bool IsAlbumArt)
{
    public string DisplayLabel
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Title)) parts.Add(Title);
            if (!string.IsNullOrWhiteSpace(Language)) parts.Add(Language.ToUpperInvariant());
            if (!string.IsNullOrWhiteSpace(Codec)) parts.Add(Codec.ToUpperInvariant());
            if (IsExternal) parts.Add("EXT");
            return parts.Count > 0 ? $"#{Id} · {string.Join(" · ", parts)}" : $"Track #{Id}";
        }
    }
}

public sealed record MediaMetadataInfo(
    string Title,
    string Artist,
    string Album,
    string Year);

public sealed record RawFrameData(int Width, int Height, int Stride, byte[] BgraPixels);

/// <summary>
/// High-level controller wrapping a libmpv handle bound to a Win32 HWND.
/// Runs a dedicated mpv event loop thread and surfaces clean C# events &amp; commands.
/// </summary>
public sealed unsafe class MpvPlayerController : IDisposable
{
    private readonly MpvNative _mpv;
    private readonly SubtitleLoader _subtitleLoader = new();
    private IntPtr _ctx;
    private Thread? _eventThread;
    private volatile bool _disposed;

    private string? _currentFilePath;
    private string _subtitleEncodingPref = "auto";
    private bool _isHorizontalFlipped;

    public string LoadedEnginePath => _mpv.LoadedDllPath;
    public string? CurrentFilePath => _currentFilePath;
    public double CurrentPosition { get; private set; }
    public double Duration { get; private set; }
    public bool IsPaused { get; private set; } = true;
    public bool IsMuted { get; private set; }
    public double Volume { get; private set; } = 80;
    public double Speed { get; private set; } = 1.0;
    public double SubtitleDelay { get; private set; }
    public bool SubtitlesVisible { get; private set; } = true;
    public int VideoWidth { get; private set; }
    public int VideoHeight { get; private set; }
    public bool IsAudioOnly { get; private set; }
    public double? AbLoopA { get; private set; }
    public double? AbLoopB { get; private set; }
    public int VideoRotate { get; private set; }
    public bool IsHorizontalFlipped => _isHorizontalFlipped;
    public int Brightness { get; private set; }
    public int Contrast { get; private set; }
    public string AspectRatioOverride { get; private set; } = "-1"; // -1 = auto

    public IReadOnlyList<MediaTrackInfo> Tracks { get; private set; } = [];
    public MediaMetadataInfo Metadata { get; private set; } = new("", "", "", "");

    public event Action<double>? PositionChanged;
    public event Action<double>? DurationChanged;
    public event Action<bool>? PauseChanged;
    public event Action<double>? VolumeChanged;
    public event Action<bool>? MuteChanged;
    public event Action<double>? SpeedChanged;
    public event Action? FileLoaded;
    public event Action<MpvEndFileReason>? FileEnded;
    public event Action<IReadOnlyList<MediaTrackInfo>>? TracksChanged;
    public event Action<MediaMetadataInfo>? MetadataChanged;
    public event Action<int, int, bool>? VideoParamsChanged; // width, height, isAudioOnly

    public MpvPlayerController(IntPtr hostHwnd, AppSettings settings)
    {
        _mpv = MpvNative.Load(settings.CustomEnginePath);
        _ctx = _mpv.Create();
        if (_ctx == IntPtr.Zero)
            throw new InvalidOperationException("mpv_create() returned null.");

        _subtitleEncodingPref = settings.SubtitleEncoding;

        // Core video & audio options
        _mpv.SetOptionInt64(_ctx, "wid", hostHwnd.ToInt64());
        _mpv.SetOptionStr(_ctx, "vo", "gpu");
        _mpv.SetOptionStr(_ctx, "gpu-api", "auto");
        _mpv.SetOptionStr(_ctx, "hwdec", settings.HardwareAcceleration ? "auto-safe" : "no");
        _mpv.SetOptionStr(_ctx, "keep-open", "yes");
        _mpv.SetOptionStr(_ctx, "osc", "no");
        _mpv.SetOptionStr(_ctx, "osd-level", "0");
        _mpv.SetOptionStr(_ctx, "input-default-bindings", "no");
        _mpv.SetOptionStr(_ctx, "input-vo-keyboard", "no");
        _mpv.SetOptionStr(_ctx, "audio-pitch-correction", settings.AudioPitchCorrection ? "yes" : "no");
        _mpv.SetOptionStr(_ctx, "audio-display", "no"); // We render album art cleanly in our WPF Audio Mode UI
        _mpv.SetOptionStr(_ctx, "sub-auto", "fuzzy");
        _mpv.SetOptionStr(_ctx, "sub-codepage", MapSubCodepage(settings.SubtitleEncoding));
        _mpv.SetOptionStr(_ctx, "sub-font", settings.SubtitleFont);
        _mpv.SetOptionStr(_ctx, "sub-font-size", settings.SubtitleFontSize.ToString(CultureInfo.InvariantCulture));
        _mpv.SetOptionStr(_ctx, "sub-pos", Math.Clamp(settings.SubtitlePosition, 0, 100).ToString(CultureInfo.InvariantCulture));
        _mpv.SetOptionStr(_ctx, "sub-border-size", "2.5");
        _mpv.SetOptionStr(_ctx, "sub-shadow-offset", "1.2");
        _mpv.SetOptionStr(_ctx, "volume-max", "150");
        _mpv.SetOptionStr(_ctx, "volume", Math.Clamp(settings.Volume, 0, 150).ToString(CultureInfo.InvariantCulture));
        _mpv.SetOptionStr(_ctx, "mute", settings.IsMuted ? "yes" : "no");
        _mpv.SetOptionStr(_ctx, "screenshot-format", "png");
        _mpv.SetOptionStr(_ctx, "screenshot-high-bit-depth", "no");

        int initErr = _mpv.Initialize(_ctx);
        if (initErr < 0)
            throw new InvalidOperationException($"mpv_initialize failed: {_mpv.GetErrorText(initErr)}");

        Volume = settings.Volume;
        IsMuted = settings.IsMuted;

        // Observe key runtime properties
        _mpv.Observe(_ctx, 1, "time-pos", MpvFormat.Double);
        _mpv.Observe(_ctx, 2, "duration", MpvFormat.Double);
        _mpv.Observe(_ctx, 3, "pause", MpvFormat.Flag);
        _mpv.Observe(_ctx, 4, "volume", MpvFormat.Double);
        _mpv.Observe(_ctx, 5, "mute", MpvFormat.Flag);
        _mpv.Observe(_ctx, 6, "speed", MpvFormat.Double);
        _mpv.Observe(_ctx, 7, "track-list/count", MpvFormat.Int64);
        _mpv.Observe(_ctx, 8, "video-params/w", MpvFormat.Int64);
        _mpv.Observe(_ctx, 9, "video-params/h", MpvFormat.Int64);

        _eventThread = new Thread(EventLoop)
        {
            IsBackground = true,
            Name = "FPlayer-MpvEvents"
        };
        _eventThread.Start();
    }

    public void LoadFile(string filePath, double? startPositionSeconds = null)
    {
        if (_disposed || string.IsNullOrWhiteSpace(filePath)) return;
        _currentFilePath = Path.GetFullPath(filePath);
        AbLoopA = null;
        AbLoopB = null;
        _mpv.SetPropertyStr(_ctx, "ab-loop-a", "no");
        _mpv.SetPropertyStr(_ctx, "ab-loop-b", "no");

        if (startPositionSeconds is > 2.0)
            _mpv.SetPropertyStr(_ctx, "start", startPositionSeconds.Value.ToString("F2", CultureInfo.InvariantCulture));
        else
            _mpv.SetPropertyStr(_ctx, "start", "none");

        _mpv.SetPropertyFlag(_ctx, "pause", false);
        _mpv.RunCommand(_ctx, "loadfile", _currentFilePath, "replace");
    }

    public void Stop()
    {
        if (_disposed) return;
        _currentFilePath = null;
        CurrentPosition = 0;
        Duration = 0;
        AbLoopA = null;
        AbLoopB = null;
        _mpv.RunCommand(_ctx, "stop");
    }

    public void TogglePause()
    {
        if (_disposed) return;
        // If at EOF (keep-open paused at end), restart from 0
        if (_mpv.TryGetPropertyFlag(_ctx, "eof-reached", out var eof) && eof)
        {
            SeekAbsolute(0);
            SetPaused(false);
            return;
        }
        SetPaused(!IsPaused);
    }

    public void SetPaused(bool paused)
    {
        if (_disposed) return;
        _mpv.SetPropertyFlag(_ctx, "pause", paused);
    }

    public void SeekRelative(double seconds)
    {
        if (_disposed) return;
        _mpv.RunCommand(_ctx, "seek", seconds.ToString("F3", CultureInfo.InvariantCulture), "relative");
    }

    public void SeekAbsolute(double seconds)
    {
        if (_disposed) return;
        var clamped = Math.Max(0, Duration > 0 ? Math.Min(seconds, Duration) : seconds);
        _mpv.RunCommand(_ctx, "seek", clamped.ToString("F3", CultureInfo.InvariantCulture), "absolute");
    }

    public void FrameStep()
    {
        if (_disposed) return;
        _mpv.RunCommand(_ctx, "frame-step");
    }

    public void FrameBackStep()
    {
        if (_disposed) return;
        _mpv.RunCommand(_ctx, "frame-back-step");
    }

    public void SetVolume(double volume)
    {
        if (_disposed) return;
        var clamped = Math.Clamp(Math.Round(volume), 0, 150);
        _mpv.SetPropertyDouble(_ctx, "volume", clamped);
        if (clamped > 0 && IsMuted)
            _mpv.SetPropertyFlag(_ctx, "mute", false);
    }

    public void AdjustVolume(double delta) => SetVolume(Volume + delta);

    public void ToggleMute()
    {
        if (_disposed) return;
        _mpv.SetPropertyFlag(_ctx, "mute", !IsMuted);
    }

    public void SetSpeed(double speed)
    {
        if (_disposed) return;
        var clamped = Math.Clamp(Math.Round(speed, 2), 0.2, 4.0);
        _mpv.SetPropertyDouble(_ctx, "speed", clamped);
    }

    public void AdjustSpeed(double delta) => SetSpeed(Speed + delta);

    public void SetAbLoopA()
    {
        if (_disposed) return;
        AbLoopA = CurrentPosition;
        _mpv.SetPropertyDouble(_ctx, "ab-loop-a", CurrentPosition);
    }

    public void SetAbLoopB()
    {
        if (_disposed) return;
        AbLoopB = CurrentPosition;
        _mpv.SetPropertyDouble(_ctx, "ab-loop-b", CurrentPosition);
    }

    public void ClearAbLoop()
    {
        if (_disposed) return;
        AbLoopA = null;
        AbLoopB = null;
        _mpv.SetPropertyStr(_ctx, "ab-loop-a", "no");
        _mpv.SetPropertyStr(_ctx, "ab-loop-b", "no");
    }

    // ── Subtitles & Audio Tracks ────────────────────────────────────────────

    public int LoadExternalSubtitle(string subtitlePath)
    {
        if (_disposed || !File.Exists(subtitlePath)) return 0;
        var prepared = _subtitleLoader.PrepareForMpv(subtitlePath, _subtitleEncodingPref);
        for (int i = 0; i < prepared.Count; i++)
        {
            var flag = i == 0 ? "select" : "auto";
            _mpv.RunCommand(_ctx, "sub-add", prepared[i].FilePath, flag, prepared[i].Title);
        }
        if (prepared.Count > 0)
        {
            SubtitlesVisible = true;
            _mpv.SetPropertyFlag(_ctx, "sub-visibility", true);
            RefreshTracks();
        }
        return prepared.Count;
    }

    public void ToggleSubtitleVisibility()
    {
        if (_disposed) return;
        SubtitlesVisible = !SubtitlesVisible;
        _mpv.SetPropertyFlag(_ctx, "sub-visibility", SubtitlesVisible);
    }

    public void SetSubtitleTrack(long? trackId)
    {
        if (_disposed) return;
        if (trackId == null)
            _mpv.SetPropertyStr(_ctx, "sid", "no");
        else
        {
            _mpv.SetPropertyInt64(_ctx, "sid", trackId.Value);
            SubtitlesVisible = true;
            _mpv.SetPropertyFlag(_ctx, "sub-visibility", true);
        }
        RefreshTracks();
    }

    public string CycleSubtitleTrack()
    {
        if (_disposed) return string.Empty;
        _mpv.RunCommand(_ctx, "cycle", "sub");
        RefreshTracks();
        var selected = Tracks.FirstOrDefault(t => t.Type == "sub" && t.IsSelected);
        return selected?.DisplayLabel ?? "Off";
    }

    public void SetAudioTrack(long trackId)
    {
        if (_disposed) return;
        _mpv.SetPropertyInt64(_ctx, "aid", trackId);
        RefreshTracks();
    }

    public string CycleAudioTrack()
    {
        if (_disposed) return string.Empty;
        _mpv.RunCommand(_ctx, "cycle", "audio");
        RefreshTracks();
        var selected = Tracks.FirstOrDefault(t => t.Type == "audio" && t.IsSelected);
        return selected?.DisplayLabel ?? "Default";
    }

    public double AdjustSubtitleDelay(double deltaSeconds)
    {
        if (_disposed) return 0;
        SubtitleDelay = Math.Round(SubtitleDelay + deltaSeconds, 2);
        _mpv.SetPropertyDouble(_ctx, "sub-delay", SubtitleDelay);
        return SubtitleDelay;
    }

    public void ResetSubtitleDelay()
    {
        if (_disposed) return;
        SubtitleDelay = 0;
        _mpv.SetPropertyDouble(_ctx, "sub-delay", 0);
    }

    public void ApplySettings(AppSettings settings)
    {
        if (_disposed) return;
        _subtitleEncodingPref = settings.SubtitleEncoding;
        _mpv.SetPropertyStr(_ctx, "hwdec", settings.HardwareAcceleration ? "auto-safe" : "no");
        _mpv.SetPropertyStr(_ctx, "audio-pitch-correction", settings.AudioPitchCorrection ? "yes" : "no");
        _mpv.SetPropertyStr(_ctx, "sub-codepage", MapSubCodepage(settings.SubtitleEncoding));
        _mpv.SetPropertyStr(_ctx, "sub-font", settings.SubtitleFont);
        _mpv.SetPropertyDouble(_ctx, "sub-font-size", Math.Clamp(settings.SubtitleFontSize, 16, 120));
        _mpv.SetPropertyInt64(_ctx, "sub-pos", Math.Clamp(settings.SubtitlePosition, 0, 100));
    }

    // ── Video Adjustments ───────────────────────────────────────────────────

    public void SetAspectRatio(string ratio)
    {
        if (_disposed) return;
        AspectRatioOverride = ratio;
        _mpv.SetPropertyStr(_ctx, "video-aspect-override", ratio);
    }

    public string CycleAspectRatio()
    {
        var order = new[] { "-1", "16:9", "4:3", "21:9", "1:1" };
        int idx = Array.IndexOf(order, AspectRatioOverride);
        var next = order[(idx + 1) % order.Length];
        SetAspectRatio(next);
        return next == "-1" ? "Auto" : next;
    }

    public int Rotate90()
    {
        if (_disposed) return 0;
        VideoRotate = (VideoRotate + 90) % 360;
        _mpv.SetPropertyInt64(_ctx, "video-rotate", VideoRotate);
        return VideoRotate;
    }

    public bool ToggleHorizontalFlip()
    {
        if (_disposed) return false;
        _isHorizontalFlipped = !_isHorizontalFlipped;
        _mpv.SetPropertyStr(_ctx, "vf", _isHorizontalFlipped ? "hflip" : "");
        return _isHorizontalFlipped;
    }

    public void SetBrightness(int value)
    {
        if (_disposed) return;
        Brightness = Math.Clamp(value, -100, 100);
        _mpv.SetPropertyInt64(_ctx, "brightness", Brightness);
    }

    public void SetContrast(int value)
    {
        if (_disposed) return;
        Contrast = Math.Clamp(value, -100, 100);
        _mpv.SetPropertyInt64(_ctx, "contrast", Contrast);
    }

    public void ResetVideoAdjustments()
    {
        if (_disposed) return;
        AspectRatioOverride = "-1";
        VideoRotate = 0;
        _isHorizontalFlipped = false;
        Brightness = 0;
        Contrast = 0;
        _mpv.SetPropertyStr(_ctx, "video-aspect-override", "-1");
        _mpv.SetPropertyInt64(_ctx, "video-rotate", 0);
        _mpv.SetPropertyStr(_ctx, "vf", "");
        _mpv.SetPropertyInt64(_ctx, "brightness", 0);
        _mpv.SetPropertyInt64(_ctx, "contrast", 0);
    }

    // ── Screenshots ─────────────────────────────────────────────────────────

    public string CaptureScreenshotToFile(string directory, bool includeSubtitles)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(MpvPlayerController));
        Directory.CreateDirectory(directory);
        var stem = string.IsNullOrEmpty(_currentFilePath)
            ? "FPlayer"
            : Path.GetFileNameWithoutExtension(_currentFilePath);
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
        var outPath = Path.Combine(directory, $"{stem}_{stamp}.png");
        var mode = includeSubtitles ? "subtitles" : "video";

        int err = _mpv.RunCommand(_ctx, "screenshot-to-file", outPath, mode);
        if (err < 0)
            throw new InvalidOperationException($"Screenshot failed: {_mpv.GetErrorText(err)}");

        return outPath;
    }

    public RawFrameData? CaptureRawFrame(bool includeSubtitles)
    {
        if (_disposed) return null;
        var mode = includeSubtitles ? "subtitles" : "video";
        int err = _mpv.RunCommandRet(_ctx, out var node, "screenshot-raw", mode);
        if (err < 0) return null;

        try
        {
            return ExtractRawFrameFromNode(node);
        }
        finally
        {
            _mpv.FreeNodeContents(&node);
        }
    }

    internal static RawFrameData? ExtractRawFrameFromNode(MpvNode root)
    {
        if (root.Format != MpvFormat.NodeMap || root.ListPtr == IntPtr.Zero)
            return null;

        var list = Marshal.PtrToStructure<MpvNodeList>(root.ListPtr);
        int w = 0, h = 0, stride = 0;
        byte[]? pixels = null;

        for (int i = 0; i < list.Num; i++)
        {
            var keyPtr = Marshal.ReadIntPtr(list.Keys, i * IntPtr.Size);
            var key = Marshal.PtrToStringUTF8(keyPtr);
            var val = Marshal.PtrToStructure<MpvNode>(list.Values + i * Marshal.SizeOf<MpvNode>());

            switch (key)
            {
                case "w" when val.Format == MpvFormat.Int64:
                    w = (int)val.Int64;
                    break;
                case "h" when val.Format == MpvFormat.Int64:
                    h = (int)val.Int64;
                    break;
                case "stride" when val.Format == MpvFormat.Int64:
                    stride = (int)val.Int64;
                    break;
                case "data" when val.Format == MpvFormat.ByteArray && val.ByteArrayPtr != IntPtr.Zero:
                    var ba = Marshal.PtrToStructure<MpvByteArray>(val.ByteArrayPtr);
                    if (ba.Data != IntPtr.Zero && ba.Size > 0)
                    {
                        pixels = new byte[(int)ba.Size];
                        Marshal.Copy(ba.Data, pixels, 0, pixels.Length);
                    }
                    break;
            }
        }

        if (w <= 0 || h <= 0 || stride <= 0 || pixels == null)
            return null;

        return new RawFrameData(w, h, stride, pixels);
    }

    /// <summary>
    /// Searches for folder artwork (cover/folder/front.jpg|png) next to an audio file.
    /// </summary>
    public static string? FindFolderArtwork(string? audioFilePath)
    {
        if (string.IsNullOrWhiteSpace(audioFilePath)) return null;
        var dir = Path.GetDirectoryName(audioFilePath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;

        string[] candidates =
        [
            "cover.jpg", "cover.png", "folder.jpg", "folder.png",
            "front.jpg", "front.png", "album.jpg", "album.png"
        ];

        foreach (var name in candidates)
        {
            var path = Path.Combine(dir, name);
            if (File.Exists(path)) return path;
        }

        var stem = Path.GetFileNameWithoutExtension(audioFilePath);
        foreach (var ext in new[] { ".jpg", ".jpeg", ".png", ".webp" })
        {
            var path = Path.Combine(dir, stem + ext);
            if (File.Exists(path)) return path;
        }

        return null;
    }

    // ── Event Loop & Metadata Parsing ───────────────────────────────────────

    private void EventLoop()
    {
        while (!_disposed && _ctx != IntPtr.Zero)
        {
            var evPtr = _mpv.WaitEvent(_ctx, 0.25);
            if (evPtr == null) continue;
            var ev = *evPtr;

            switch (ev.EventId)
            {
                case MpvEventId.Shutdown:
                    return;

                case MpvEventId.FileLoaded:
                    HandleFileLoaded();
                    break;

                case MpvEventId.EndFile:
                    if (ev.Data != IntPtr.Zero)
                    {
                        var ef = Marshal.PtrToStructure<MpvEventEndFile>(ev.Data);
                        FileEnded?.Invoke(ef.Reason);
                    }
                    break;

                case MpvEventId.VideoReconfig:
                    UpdateVideoParams();
                    break;

                case MpvEventId.PropertyChange:
                    if (ev.Data != IntPtr.Zero)
                        HandlePropertyChange(Marshal.PtrToStructure<MpvEventProperty>(ev.Data));
                    break;
            }
        }
    }

    private void HandleFileLoaded()
    {
        SubtitleDelay = 0;
        RefreshTracks();
        RefreshMetadata();
        UpdateVideoParams();

        // Auto-load Korean .smi subtitles matching the video filename using our dedicated SMI->ASS converter
        if (!string.IsNullOrEmpty(_currentFilePath) && !IsAudioOnly)
        {
            foreach (var smi in SubtitleLoader.FindMatchingSmiFiles(_currentFilePath))
            {
                try { LoadExternalSubtitle(smi); } catch { }
            }
        }

        FileLoaded?.Invoke();
    }

    private void HandlePropertyChange(MpvEventProperty prop)
    {
        var name = Marshal.PtrToStringUTF8(prop.Name);
        if (string.IsNullOrEmpty(name) || prop.Data == IntPtr.Zero) return;

        switch (name)
        {
            case "time-pos" when prop.Format == MpvFormat.Double:
                CurrentPosition = *(double*)prop.Data;
                PositionChanged?.Invoke(CurrentPosition);
                break;

            case "duration" when prop.Format == MpvFormat.Double:
                Duration = *(double*)prop.Data;
                DurationChanged?.Invoke(Duration);
                break;

            case "pause" when prop.Format == MpvFormat.Flag:
                IsPaused = *(int*)prop.Data != 0;
                PauseChanged?.Invoke(IsPaused);
                break;

            case "volume" when prop.Format == MpvFormat.Double:
                Volume = *(double*)prop.Data;
                VolumeChanged?.Invoke(Volume);
                break;

            case "mute" when prop.Format == MpvFormat.Flag:
                IsMuted = *(int*)prop.Data != 0;
                MuteChanged?.Invoke(IsMuted);
                break;

            case "speed" when prop.Format == MpvFormat.Double:
                Speed = *(double*)prop.Data;
                SpeedChanged?.Invoke(Speed);
                break;

            case "track-list/count":
                RefreshTracks();
                break;

            case "video-params/w" or "video-params/h":
                UpdateVideoParams();
                break;
        }
    }

    private void UpdateVideoParams()
    {
        if (_disposed || _ctx == IntPtr.Zero) return;
        _mpv.TryGetPropertyInt64(_ctx, "video-params/w", out var w);
        _mpv.TryGetPropertyInt64(_ctx, "video-params/h", out var h);
        VideoWidth = (int)w;
        VideoHeight = (int)h;

        bool hasNonArtVideo = Tracks.Any(t => t.Type == "video" && !t.IsAlbumArt);
        IsAudioOnly = !hasNonArtVideo && (MediaFormats.IsAudio(_currentFilePath) || (w == 0 && h == 0 && Tracks.Any(t => t.Type == "audio")));
        VideoParamsChanged?.Invoke(VideoWidth, VideoHeight, IsAudioOnly);
    }

    public void RefreshTracks()
    {
        if (_disposed || _ctx == IntPtr.Zero) return;
        var json = _mpv.GetPropertyStr(_ctx, "track-list");
        if (string.IsNullOrWhiteSpace(json)) return;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var list = new List<MediaTrackInfo>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                long id = item.TryGetProperty("id", out var pId) ? pId.GetInt64() : 0;
                string type = item.TryGetProperty("type", out var pType) ? pType.GetString() ?? "" : "";
                string title = item.TryGetProperty("title", out var pTitle) ? pTitle.GetString() ?? "" : "";
                string lang = item.TryGetProperty("lang", out var pLang) ? pLang.GetString() ?? "" : "";
                string codec = item.TryGetProperty("codec", out var pCodec) ? pCodec.GetString() ?? "" : "";
                bool selected = item.TryGetProperty("selected", out var pSel) && pSel.GetBoolean();
                bool external = item.TryGetProperty("external", out var pExt) && pExt.GetBoolean();
                bool albumart = item.TryGetProperty("albumart", out var pArt) && pArt.GetBoolean();

                list.Add(new MediaTrackInfo(id, type, title, lang, codec, selected, external, albumart));
            }
            Tracks = list;
            TracksChanged?.Invoke(list);
        }
        catch { }
    }

    private void RefreshMetadata()
    {
        if (_disposed || _ctx == IntPtr.Zero) return;
        string fallbackTitle = string.IsNullOrEmpty(_currentFilePath)
            ? ""
            : Path.GetFileNameWithoutExtension(_currentFilePath);

        string title = _mpv.GetPropertyStr(_ctx, "media-title") ?? fallbackTitle;
        string artist = "", album = "", year = "";

        var metaJson = _mpv.GetPropertyStr(_ctx, "metadata");
        if (!string.IsNullOrWhiteSpace(metaJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(metaJson);
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    var key = prop.Name.ToLowerInvariant();
                    var val = prop.Value.GetString() ?? "";
                    if (key == "title" && !string.IsNullOrWhiteSpace(val)) title = val;
                    else if (key is "artist" or "album_artist" && string.IsNullOrWhiteSpace(artist)) artist = val;
                    else if (key == "album") album = val;
                    else if (key is "date" or "year") year = val;
                }
            }
            catch { }
        }

        Metadata = new MediaMetadataInfo(title, artist, album, year);
        MetadataChanged?.Invoke(Metadata);
    }

    private static string MapSubCodepage(string pref) => pref.ToLowerInvariant() switch
    {
        "utf-8" or "utf8" => "utf8",
        "cp949" or "euc-kr" or "949" => "cp949",
        "shift_jis" or "cp932" or "932" => "cp932",
        _ => "utf8:cp949"
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        var ctx = _ctx;
        _ctx = IntPtr.Zero;
        if (ctx != IntPtr.Zero)
        {
            try { _mpv.RunCommand(ctx, "quit"); } catch { }
            try { _mpv.Wakeup(ctx); } catch { }
            _eventThread?.Join(1200);
            try { _mpv.TerminateDestroy(ctx); } catch { }
        }

        _subtitleLoader.Dispose();
    }
}
