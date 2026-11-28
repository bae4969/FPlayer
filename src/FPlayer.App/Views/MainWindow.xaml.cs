using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FPlayer.App.Services;
using FPlayer.Core.Config;
using FPlayer.Core.Engine;
using FPlayer.Core.Playback;
using FPlayer.Core.Subtitles;
using Microsoft.Win32;

namespace FPlayer.App.Views;

public partial class MainWindow : Window
{
    private readonly string? _initialFile;
    private readonly PlaylistService _playlist = new();
    private readonly ResumeStore _resumeStore = new();
    private readonly KeyBindingService _keyBindings;

    private MpvPlayerController? _player;
    private ThumbnailGenerator? _thumbGen;
    private OverlayWindow? _overlay;
    private VideoAdjustDialog? _adjustDialog;

    private bool _isFullscreen;
    private bool _isFrameless;
    private bool _isAudioMiniMode;
    private WindowStyle _savedStyle = WindowStyle.SingleBorderWindow;
    private ResizeMode _savedResizeMode = ResizeMode.CanResize;
    private WindowState _savedWindowState = WindowState.Normal;
    private Rect _savedNormalBounds;
    private Rect _savedPreAudioMiniBounds;

    public bool IsFullscreen => _isFullscreen;
    public bool IsFramelessMode => _isFrameless;

    public MainWindow(string? initialFile = null)
    {
        InitializeComponent();
        _initialFile = initialFile;
        _keyBindings = new KeyBindingService(App.Settings.KeyBindings);

        ThemeManager.ApplyWindowTitleBar(this);
        RestoreWindowBounds();

        Loaded += OnMainWindowLoaded;
        LocationChanged += (_, _) => SyncOverlayBounds();
        SizeChanged += (_, _) => SyncOverlayBounds();
        StateChanged += OnMainStateChanged;
        Closing += OnMainWindowClosing;
    }

    private void RestoreWindowBounds()
    {
        var s = App.Settings;
        var work = SystemParameters.WorkArea;
        if (s.RememberWindowBounds && s.WindowWidth >= 420 && s.WindowHeight >= 240)
        {
            Width = Math.Min(s.WindowWidth, work.Width * 0.96);
            Height = Math.Min(s.WindowHeight, work.Height * 0.96);
            if (s.WindowLeft.HasValue && s.WindowTop.HasValue &&
                s.WindowLeft.Value >= -200 && s.WindowTop.Value >= -100 &&
                s.WindowLeft.Value < SystemParameters.VirtualScreenWidth - 100 &&
                s.WindowTop.Value < SystemParameters.VirtualScreenHeight - 100)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = s.WindowLeft.Value;
                Top = s.WindowTop.Value;
            }
            if (s.WindowMaximized)
                WindowState = WindowState.Maximized;
        }
        else
        {
            Width = Math.Min(1360, work.Width * 0.9);
            Height = Math.Min(900, work.Height * 0.9);
        }
        Topmost = s.AlwaysOnTop;
    }

    private void OnMainWindowLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _player = new MpvPlayerController(VideoHost.VideoHandle, App.Settings);
            WirePlayerEvents(_player);
            _thumbGen = new ThumbnailGenerator(App.Settings.CustomEnginePath);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"미디어 엔진(libmpv-2.dll)을 초기화할 수 없습니다.\n\n{ex.Message}",
                "FPlayer",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }

        _overlay = new OverlayWindow(this) { Owner = this };
        _overlay.SetAlwaysOnTopIndicator(Topmost);
        _overlay.UpdateVolumeState(App.Settings.Volume, App.Settings.IsMuted);
        _overlay.Show();
        SyncOverlayBounds();

        if (!string.IsNullOrWhiteSpace(_initialFile) && File.Exists(_initialFile))
            OpenMediaFile(_initialFile);
    }

    private void WirePlayerEvents(MpvPlayerController p)
    {
        p.PositionChanged += pos => Dispatcher.BeginInvoke(() =>
            _overlay?.UpdatePlaybackProgress(pos, p.Duration, p.AbLoopA, p.AbLoopB));

        p.DurationChanged += dur => Dispatcher.BeginInvoke(() =>
            _overlay?.UpdatePlaybackProgress(p.CurrentPosition, dur, p.AbLoopA, p.AbLoopB));

        p.PauseChanged += paused => Dispatcher.BeginInvoke(() =>
            _overlay?.UpdatePauseState(paused));

        p.VolumeChanged += vol => Dispatcher.BeginInvoke(() =>
        {
            App.Settings.Volume = vol;
            _overlay?.UpdateVolumeState(vol, p.IsMuted);
        });

        p.MuteChanged += muted => Dispatcher.BeginInvoke(() =>
        {
            App.Settings.IsMuted = muted;
            _overlay?.UpdateVolumeState(p.Volume, muted);
        });

        p.SpeedChanged += speed => Dispatcher.BeginInvoke(() =>
            _overlay?.UpdateSpeedState(speed));

        p.FileLoaded += () => Dispatcher.BeginInvoke(OnMediaFileLoaded);

        p.VideoParamsChanged += (_, _, isAudioOnly) => Dispatcher.BeginInvoke(() =>
        {
            if (_player?.CurrentFilePath == null) return;
            var name = Path.GetFileName(_player.CurrentFilePath);
            _overlay?.SetMediaState(true, name, isAudioOnly);
        });

        p.MetadataChanged += meta => Dispatcher.BeginInvoke(() => UpdateAudioModeUi(meta));

        p.FileEnded += reason => Dispatcher.BeginInvoke(() =>
        {
            if (reason == MpvEndFileReason.Eof)
            {
                if (_player?.CurrentFilePath != null)
                    _resumeStore.SavePosition(_player.CurrentFilePath, _player.Duration, _player.Duration);
                var next = _playlist.MoveNext(isAutoAdvance: true);
                if (next != null)
                {
                    OpenMediaFile(next.FilePath, reloadFolderPlaylist: false);
                    _overlay?.ShowOsd($"재생: {next.FileName}");
                }
            }
        });
    }

    private void OnMediaFileLoaded()
    {
        if (_player?.CurrentFilePath == null) return;
        var file = _player.CurrentFilePath;
        var name = Path.GetFileName(file);
        Title = $"{name} — FPlayer";
        _overlay?.SetMediaState(true, name, _player.IsAudioOnly);
        RefreshPlaylistUi();
        UpdateAudioModeUi(_player.Metadata);

        if (!_player.IsAudioOnly && _isAudioMiniMode)
            ToggleAudioMiniMode();
    }

    public void SetVideoRightDockMargin(double rightWidth)
    {
        VideoHost.Margin = new Thickness(0, 0, Math.Max(0, rightWidth), 0);
    }

    private void RefreshPlaylistUi()
    {
        _overlay?.UpdatePlaylist(_playlist.Items, _playlist.CurrentIndex, _playlist.RepeatMode, _playlist.IsShuffle);
    }

    private void UpdateAudioModeUi(MediaMetadataInfo meta)
    {
        if (_player?.CurrentFilePath == null || !_player.IsAudioOnly) return;
        var cover = MpvPlayerController.FindFolderArtwork(_player.CurrentFilePath);
        var ext = Path.GetExtension(_player.CurrentFilePath).TrimStart('.').ToUpperInvariant();
        var lrcPath = LrcParser.FindMatchingLrcPath(_player.CurrentFilePath);
        var lyrics = lrcPath != null ? LrcParser.ParseFile(lrcPath) : [];
        _overlay?.SetAudioMetadata(meta, cover, string.IsNullOrEmpty(ext) ? "AUDIO" : ext, lyrics);
    }

    // ── Overlay Geometry Sync (DPI-aware Airspace Solution) ─────────────────

    private void SyncOverlayBounds()
    {
        if (_overlay == null || !IsLoaded) return;
        if (WindowState == WindowState.Minimized)
        {
            _overlay.Hide();
            return;
        }

        if (!_overlay.IsVisible)
            _overlay.Show();

        try
        {
            var topLeftPx = HostContainer.PointToScreen(new Point(0, 0));
            var source = PresentationSource.FromVisual(this);
            double scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
            double scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

            _overlay.Left = topLeftPx.X / scaleX;
            _overlay.Top = topLeftPx.Y / scaleY;
            _overlay.Width = Math.Max(1, HostContainer.ActualWidth);
            _overlay.Height = Math.Max(1, HostContainer.ActualHeight);
        }
        catch { }
    }

    private void OnMainStateChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(SyncOverlayBounds);
    }

    // ── Media Opening & Playlist ────────────────────────────────────────────

    public void OpenMediaFile(string filePath, bool reloadFolderPlaylist = true)
    {
        if (_player == null || !File.Exists(filePath)) return;

        SaveCurrentResumePosition();

        if (MediaFormats.IsSubtitle(filePath))
        {
            LoadExternalSubtitle(filePath);
            return;
        }

        if (reloadFolderPlaylist)
            _playlist.LoadFromFile(filePath, App.Settings.AutoLoadFolderPlaylist);

        double? resumePos = App.Settings.ResumePlayback ? _resumeStore.GetResumePosition(filePath) : null;
        _player.LoadFile(filePath, resumePos);
        RefreshPlaylistUi();
        if (resumePos is > 2.0)
            _overlay?.ShowOsd($"이어보기 {OverlayWindow.FormatTime(resumePos.Value)}");
    }

    public void HandleDroppedFiles(string[] files)
    {
        // If a folder is dropped, load all playable media inside it
        if (files.Length == 1 && Directory.Exists(files[0]))
        {
            var first = _playlist.LoadFromFolder(files[0]);
            if (first != null)
            {
                OpenMediaFile(first.FilePath, reloadFolderPlaylist: false);
                _overlay?.ShowOsd($"폴더 로드 ({_playlist.Items.Count}개)");
            }
            return;
        }

        var playable = files.Where(MediaFormats.IsPlayable).ToList();
        var subs = files.Where(MediaFormats.IsSubtitle).ToList();

        if (playable.Count > 0)
        {
            OpenMediaFile(playable[0], reloadFolderPlaylist: playable.Count == 1);
            if (playable.Count > 1)
            {
                _playlist.AddFiles(playable.Skip(1));
                RefreshPlaylistUi();
            }
        }

        foreach (var sub in subs)
            LoadExternalSubtitle(sub);
    }

    public void AddFilesToPlaylist(string[] files)
    {
        var expanded = new List<string>();
        foreach (var f in files)
        {
            if (Directory.Exists(f))
                expanded.AddRange(Directory.EnumerateFiles(f).Where(MediaFormats.IsPlayable).OrderBy(Path.GetFileName, NaturalStringComparer.Instance));
            else if (MediaFormats.IsPlayable(f))
                expanded.Add(f);
        }

        int added = _playlist.AddFiles(expanded);
        RefreshPlaylistUi();
        if (added > 0)
            _overlay?.ShowOsd($"재생목록에 {added}개 추가됨");
    }

    public void AddFilesDialog()
    {
        var dlg = new OpenFileDialog
        {
            Title = "재생목록에 파일 추가",
            Multiselect = true,
            Filter = "미디어 파일|*.mp4;*.mkv;*.avi;*.mov;*.webm;*.wmv;*.ts;*.m4v;*.flv;*.mpg;*.mp3;*.flac;*.wav;*.aac;*.ogg;*.m4a;*.opus;*.wma|모든 파일|*.*"
        };
        if (dlg.ShowDialog(this) == true && dlg.FileNames.Length > 0)
            AddFilesToPlaylist(dlg.FileNames);
    }

    public void OpenFolderDialog()
    {
        var dlg = new OpenFolderDialog { Title = "미디어 폴더 열기" };
        if (dlg.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
        {
            var first = _playlist.LoadFromFolder(dlg.FolderName);
            if (first != null)
            {
                OpenMediaFile(first.FilePath, reloadFolderPlaylist: false);
                _overlay?.ShowOsd($"폴더 로드 ({_playlist.Items.Count}개)");
            }
            else
            {
                _overlay?.ShowOsd("재생 가능한 미디어 파일이 없습니다");
            }
        }
    }

    public void RemovePlaylistItem(int index)
    {
        if (_playlist.RemoveAt(index))
            RefreshPlaylistUi();
    }

    public void ClearPlaylist()
    {
        _playlist.Clear();
        RefreshPlaylistUi();
        _overlay?.ShowOsd("재생목록 비움");
    }

    public void CycleRepeatMode()
    {
        var mode = _playlist.CycleRepeatMode();
        RefreshPlaylistUi();
        _overlay?.ShowOsd(mode switch
        {
            RepeatMode.All => "반복: 전체 반복",
            RepeatMode.One => "반복: 한 곡 반복",
            _ => "반복: 끔"
        });
    }

    public void ToggleShuffleMode()
    {
        _playlist.IsShuffle = !_playlist.IsShuffle;
        RefreshPlaylistUi();
        _overlay?.ShowOsd(_playlist.IsShuffle ? "셔플: 켜짐" : "셔플: 꺼짐");
    }

    public void LoadExternalSubtitle(string subPath)
    {
        if (_player == null) return;
        int added = _player.LoadExternalSubtitle(subPath);
        _overlay?.ShowOsd(added > 0
            ? $"자막 로드됨: {Path.GetFileName(subPath)}"
            : "자막을 불러올 수 없습니다");
    }

    public void OpenFileDialog()
    {
        var dlg = new OpenFileDialog
        {
            Title = "미디어 파일 열기",
            Filter = "미디어 파일|*.mp4;*.mkv;*.avi;*.mov;*.webm;*.wmv;*.ts;*.m4v;*.flv;*.mpg;*.mp3;*.flac;*.wav;*.aac;*.ogg;*.m4a;*.opus;*.wma|모든 파일|*.*"
        };
        if (dlg.ShowDialog(this) == true)
            OpenMediaFile(dlg.FileName);
    }

    public void OpenSubtitleDialog()
    {
        var dlg = new OpenFileDialog
        {
            Title = "외부 자막 열기",
            Filter = "자막 파일|*.smi;*.sami;*.srt;*.ass;*.ssa;*.vtt;*.sub|모든 파일|*.*"
        };
        if (dlg.ShowDialog(this) == true)
            LoadExternalSubtitle(dlg.FileName);
    }

    public void PlayNextFile()
    {
        var next = _playlist.MoveNext();
        if (next != null)
        {
            OpenMediaFile(next.FilePath, reloadFolderPlaylist: false);
            _overlay?.ShowOsd($"다음: {next.FileName}");
        }
    }

    public void PlayPreviousFile()
    {
        var prev = _playlist.MovePrevious();
        if (prev != null)
        {
            OpenMediaFile(prev.FilePath, reloadFolderPlaylist: false);
            _overlay?.ShowOsd($"이전: {prev.FileName}");
        }
    }

    public void PlayPlaylistIndex(int index)
    {
        var item = _playlist.MoveToIndex(index);
        if (item != null)
            OpenMediaFile(item.FilePath, reloadFolderPlaylist: false);
    }

    // ── Playback & Window Controls ──────────────────────────────────────────

    public void TogglePause()
    {
        if (_player == null) return;
        _player.TogglePause();
        _overlay?.ShowOsd(_player.IsPaused ? "재생" : "일시정지");
    }

    public void SeekAbsolute(double seconds) => _player?.SeekAbsolute(seconds);

    public void SetVolume(double vol)
    {
        if (_player == null) return;
        _player.SetVolume(vol);
        _overlay?.ShowOsd($"볼륨 {(int)Math.Clamp(Math.Round(vol), 0, 150)}%");
    }

    public void AdjustVolume(double delta)
    {
        if (_player == null) return;
        _player.AdjustVolume(delta);
        _overlay?.ShowOsd($"볼륨 {(int)Math.Clamp(Math.Round(_player.Volume + delta), 0, 150)}%");
    }

    public void ToggleMute()
    {
        if (_player == null) return;
        _player.ToggleMute();
        _overlay?.ShowOsd(_player.IsMuted ? "음소거 해제" : "음소거");
    }

    public void CycleQuickSpeed()
    {
        if (_player == null) return;
        double[] presets = [0.75, 1.0, 1.25, 1.5, 2.0];
        double next = presets.FirstOrDefault(p => p > _player.Speed + 0.05);
        if (next <= 0) next = presets[0];
        _player.SetSpeed(next);
        _overlay?.ShowOsd($"배속 {next:0.0#}x");
    }

    public void ToggleFullscreen()
    {
        if (_isFullscreen)
        {
            _isFullscreen = false;
            WindowStyle = _isFrameless ? WindowStyle.None : _savedStyle;
            ResizeMode = _savedResizeMode;
            WindowState = _savedWindowState;
            if (WindowState == WindowState.Normal && _savedNormalBounds.Width > 0)
            {
                Left = _savedNormalBounds.Left;
                Top = _savedNormalBounds.Top;
                Width = _savedNormalBounds.Width;
                Height = _savedNormalBounds.Height;
            }
        }
        else
        {
            _savedStyle = _isFrameless ? WindowStyle.SingleBorderWindow : WindowStyle;
            _savedResizeMode = ResizeMode;
            _savedWindowState = WindowState;
            if (WindowState == WindowState.Normal)
                _savedNormalBounds = new Rect(Left, Top, Width, Height);

            _isFullscreen = true;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Normal;
            WindowState = WindowState.Maximized;
        }

        _overlay?.SetFramelessUiState(_isFrameless, _isFullscreen);
        Dispatcher.BeginInvoke(SyncOverlayBounds);
    }

    public void ToggleAlwaysOnTop()
    {
        Topmost = !Topmost;
        App.Settings.AlwaysOnTop = Topmost;
        SettingsStore.Save(App.Settings);
        _overlay?.SetAlwaysOnTopIndicator(Topmost);
        _overlay?.ShowOsd(Topmost ? "항상 위: 켜짐" : "항상 위: 꺼짐");
    }

    public void ToggleFramelessMode()
    {
        if (_isFullscreen) ToggleFullscreen();
        _isFrameless = !_isFrameless;
        WindowStyle = _isFrameless ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        _overlay?.SetFramelessUiState(_isFrameless, _isFullscreen);
        _overlay?.ShowOsd(_isFrameless ? "프레임리스 모드: 켜짐" : "프레임리스 모드: 꺼짐");
        Dispatcher.BeginInvoke(SyncOverlayBounds);
    }

    public void ToggleAudioMiniMode()
    {
        if (_isFullscreen) ToggleFullscreen();
        _isAudioMiniMode = !_isAudioMiniMode;
        if (_isAudioMiniMode)
        {
            _savedPreAudioMiniBounds = new Rect(Left, Top, Width, Height);
            WindowState = WindowState.Normal;
            Width = 430;
            Height = 185;
            _overlay?.SetAudioMiniMode(true);
            _overlay?.ShowOsd("오디오 미니 모드");
        }
        else
        {
            if (_savedPreAudioMiniBounds.Width >= 420 && _savedPreAudioMiniBounds.Height >= 240)
            {
                Width = _savedPreAudioMiniBounds.Width;
                Height = _savedPreAudioMiniBounds.Height;
            }
            _overlay?.SetAudioMiniMode(false);
        }
        Dispatcher.BeginInvoke(SyncOverlayBounds);
    }

    public void ResizeToVideoScale(double scale)
    {
        if (_player == null || _player.VideoWidth <= 0 || _player.VideoHeight <= 0) return;
        if (_isFullscreen) ToggleFullscreen();

        WindowState = WindowState.Normal;
        double chromeW = ActualWidth - HostContainer.ActualWidth;
        double chromeH = ActualHeight - HostContainer.ActualHeight;
        double targetW = Math.Clamp(_player.VideoWidth * scale + chromeW, MinWidth, SystemParameters.WorkArea.Width);
        double targetH = Math.Clamp(_player.VideoHeight * scale + chromeH, MinHeight, SystemParameters.WorkArea.Height);
        Width = targetW;
        Height = targetH;
        _overlay?.ShowOsd($"창 크기 {scale:0.#}x ({(int)(_player.VideoWidth * scale)}×{(int)(_player.VideoHeight * scale)})");
    }

    // ── Screenshots & Thumbnails ────────────────────────────────────────────

    public void CaptureScreenshot(bool includeSubtitles)
    {
        if (_player == null || string.IsNullOrEmpty(_player.CurrentFilePath)) return;
        try
        {
            var path = _player.CaptureScreenshotToFile(App.Settings.ResolvedScreenshotDirectory, includeSubtitles);
            _overlay?.ShowOsd($"스크린샷 저장: {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            _overlay?.ShowOsd($"캡처 실패: {ex.Message}");
        }
    }

    public void CopyScreenshotToClipboard()
    {
        if (_player == null || string.IsNullOrEmpty(_player.CurrentFilePath)) return;
        try
        {
            var raw = _player.CaptureRawFrame(includeSubtitles: false);
            if (raw != null)
            {
                var bmp = OverlayWindow.CreateBitmapFromRawFrame(raw);
                Clipboard.SetImage(bmp);
                _overlay?.ShowOsd("스크린샷을 클립보드에 복사했습니다");
            }
        }
        catch (Exception ex)
        {
            _overlay?.ShowOsd($"복사 실패: {ex.Message}");
        }
    }

    public Task<RawFrameData?> RequestThumbnailAsync(double timeSeconds)
    {
        if (_thumbGen == null || _player == null || string.IsNullOrEmpty(_player.CurrentFilePath))
            return Task.FromResult<RawFrameData?>(null);
        return _thumbGen.RequestThumbnailAsync(_player.CurrentFilePath, timeSeconds);
    }

    // ── Dialogs & Dynamic Context Menus ─────────────────────────────────────

    public void OpenVideoAdjustDialog()
    {
        if (_player == null) return;
        if (_adjustDialog != null && _adjustDialog.IsVisible)
        {
            _adjustDialog.Activate();
            return;
        }
        _adjustDialog = new VideoAdjustDialog(_player, msg => _overlay?.ShowOsd(msg)) { Owner = this };
        _adjustDialog.Show();
    }

    public void OpenSettingsDialog()
    {
        var dlg = new SettingsDialog(_keyBindings, _player?.LoadedEnginePath) { Owner = this };
        dlg.SettingsApplied += () =>
        {
            _player?.ApplySettings(App.Settings);
            _keyBindings.Load(App.Settings.KeyBindings);
        };
        dlg.ShowDialog();
    }

    public void ShowSubtitlePopupMenu(UIElement target)
    {
        var menu = new ContextMenu();
        AddSubtitleItemsTo(menu.Items);
        menu.PlacementTarget = target;
        menu.IsOpen = true;
    }

    public ContextMenu BuildContextMenu()
    {
        var menu = new ContextMenu();

        menu.Items.Add(MakeMenuItem("파일 열기...", "Ctrl+O", OpenFileDialog));
        menu.Items.Add(MakeMenuItem("외부 자막 열기...", "", OpenSubtitleDialog));
        menu.Items.Add(new Separator());

        // Audio tracks submenu
        var audioSub = new MenuItem { Header = "오디오 트랙" };
        var audioTracks = _player?.Tracks.Where(t => t.Type == "audio").ToList() ?? [];
        if (audioTracks.Count == 0)
            audioSub.Items.Add(new MenuItem { Header = "(없음)", IsEnabled = false });
        else
        {
            foreach (var t in audioTracks)
            {
                var mi = new MenuItem { Header = t.DisplayLabel, IsCheckable = true, IsChecked = t.IsSelected };
                var id = t.Id;
                mi.Click += (_, _) => { _player?.SetAudioTrack(id); _overlay?.ShowOsd($"오디오: {t.DisplayLabel}"); };
                audioSub.Items.Add(mi);
            }
        }
        menu.Items.Add(audioSub);

        // Subtitle tracks submenu
        var subMenu = new MenuItem { Header = "자막 트랙" };
        AddSubtitleItemsTo(subMenu.Items);
        menu.Items.Add(subMenu);

        menu.Items.Add(new Separator());

        // Video adjustments & Screenshot
        menu.Items.Add(MakeMenuItem("화면 조절 (비율/회전/밝기)...", "", OpenVideoAdjustDialog));
        var shotMenu = new MenuItem { Header = "스크린샷" };
        shotMenu.Items.Add(MakeMenuItem("원본 저장", "Ctrl+E", () => CaptureScreenshot(false)));
        shotMenu.Items.Add(MakeMenuItem("자막 포함 저장", "Ctrl+Alt+E", () => CaptureScreenshot(true)));
        shotMenu.Items.Add(MakeMenuItem("클립보드에 복사", "Ctrl+C", CopyScreenshotToClipboard));
        menu.Items.Add(shotMenu);

        // Window presets
        var winMenu = new MenuItem { Header = "창 모드" };
        var pinItem = new MenuItem { Header = "항상 위 (Ctrl+T)", IsCheckable = true, IsChecked = Topmost };
        pinItem.Click += (_, _) => ToggleAlwaysOnTop();
        winMenu.Items.Add(pinItem);
        var flItem = new MenuItem { Header = "프레임리스 미니 모드 (Ctrl+B)", IsCheckable = true, IsChecked = _isFrameless };
        flItem.Click += (_, _) => ToggleFramelessMode();
        winMenu.Items.Add(flItem);
        winMenu.Items.Add(new Separator());
        winMenu.Items.Add(MakeMenuItem("창 크기 0.5x", "1", () => ResizeToVideoScale(0.5)));
        winMenu.Items.Add(MakeMenuItem("창 크기 원본 (1.0x)", "2", () => ResizeToVideoScale(1.0)));
        winMenu.Items.Add(MakeMenuItem("창 크기 2.0x", "3", () => ResizeToVideoScale(2.0)));
        winMenu.Items.Add(MakeMenuItem("전체화면", "Enter", ToggleFullscreen));
        menu.Items.Add(winMenu);

        menu.Items.Add(MakeMenuItem("재생목록 열기/닫기", "F6", () => _overlay?.TogglePlaylistDrawer()));
        menu.Items.Add(new Separator());
        menu.Items.Add(MakeMenuItem("설정...", "F2", OpenSettingsDialog));
        return menu;
    }

    private void AddSubtitleItemsTo(ItemCollection items)
    {
        items.Add(MakeMenuItem("외부 자막 열기...", "", OpenSubtitleDialog));
        var offItem = new MenuItem
        {
            Header = "자막 끄기",
            IsCheckable = true,
            IsChecked = _player != null && (!_player.SubtitlesVisible || !_player.Tracks.Any(t => t.Type == "sub" && t.IsSelected))
        };
        offItem.Click += (_, _) => { _player?.SetSubtitleTrack(null); _overlay?.ShowOsd("자막 꺼짐"); };
        items.Add(offItem);

        var subTracks = _player?.Tracks.Where(t => t.Type == "sub").ToList() ?? [];
        if (subTracks.Count > 0)
        {
            items.Add(new Separator());
            foreach (var t in subTracks)
            {
                var mi = new MenuItem { Header = t.DisplayLabel, IsCheckable = true, IsChecked = t.IsSelected && (_player?.SubtitlesVisible ?? true) };
                var id = t.Id;
                mi.Click += (_, _) => { _player?.SetSubtitleTrack(id); _overlay?.ShowOsd($"자막: {t.DisplayLabel}"); };
                items.Add(mi);
            }
        }

        items.Add(new Separator());
        items.Add(MakeMenuItem("자막 싱크 -0.5초", ",", () =>
        {
            if (_player == null) return;
            var d = _player.AdjustSubtitleDelay(-0.5);
            _overlay?.ShowOsd($"자막 싱크 {d:+0.0;-0.0;0.0}초");
        }));
        items.Add(MakeMenuItem("자막 싱크 +0.5초", ".", () =>
        {
            if (_player == null) return;
            var d = _player.AdjustSubtitleDelay(0.5);
            _overlay?.ShowOsd($"자막 싱크 {d:+0.0;-0.0;0.0}초");
        }));
        items.Add(MakeMenuItem("자막 싱크 초기화", "/", () =>
        {
            _player?.ResetSubtitleDelay();
            _overlay?.ShowOsd("자막 싱크 초기화");
        }));
    }

    private static MenuItem MakeMenuItem(string header, string gesture, Action action)
    {
        var mi = new MenuItem { Header = header, InputGestureText = gesture };
        mi.Click += (_, _) => action();
        return mi;
    }

    // ── Shortcut Dispatch ───────────────────────────────────────────────────

    private void OnMainPreviewKeyDown(object sender, KeyEventArgs e) => HandleKeyDown(e);

    public void HandleKeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift)
            return;

        var gesture = BuildGestureString(key, Keyboard.Modifiers);
        if (!_keyBindings.TryResolveAction(gesture, out var action))
            return;

        ExecuteAction(action);
        e.Handled = true;
    }

    public static string BuildGestureString(Key key, ModifierKeys mods)
    {
        var parts = new List<string>(4);
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        parts.Add(key.ToString());
        return KeyBindingService.NormalizeGesture(string.Join("+", parts));
    }

    private void ExecuteAction(PlayerAction action)
    {
        switch (action)
        {
            case PlayerAction.PlayPause: TogglePause(); break;
            case PlayerAction.Stop:
                SaveCurrentResumePosition();
                _player?.Stop();
                Title = "FPlayer";
                _overlay?.SetMediaState(false, "", false);
                break;
            case PlayerAction.SeekBack5: _player?.SeekRelative(-5); _overlay?.ShowOsd("⏪ -5초"); break;
            case PlayerAction.SeekForward5: _player?.SeekRelative(5); _overlay?.ShowOsd("⏩ +5초"); break;
            case PlayerAction.SeekBack30: _player?.SeekRelative(-30); _overlay?.ShowOsd("⏪ -30초"); break;
            case PlayerAction.SeekForward30: _player?.SeekRelative(30); _overlay?.ShowOsd("⏩ +30초"); break;
            case PlayerAction.FramePrev: _player?.FrameBackStep(); _overlay?.ShowOsd("◀ 이전 프레임"); break;
            case PlayerAction.FrameNext: _player?.FrameStep(); _overlay?.ShowOsd("다음 프레임 ▶"); break;
            case PlayerAction.VolumeUp: AdjustVolume(5); break;
            case PlayerAction.VolumeDown: AdjustVolume(-5); break;
            case PlayerAction.Mute: ToggleMute(); break;
            case PlayerAction.SpeedDown:
                _player?.AdjustSpeed(-0.1);
                _overlay?.ShowOsd($"배속 {_player?.Speed:0.0#}x");
                break;
            case PlayerAction.SpeedUp:
                _player?.AdjustSpeed(0.1);
                _overlay?.ShowOsd($"배속 {_player?.Speed:0.0#}x");
                break;
            case PlayerAction.SpeedReset:
                _player?.SetSpeed(1.0);
                _overlay?.ShowOsd("배속 1.0x");
                break;
            case PlayerAction.AbLoopSetA:
                _player?.SetAbLoopA();
                _overlay?.ShowOsd($"구간 반복 시작점 A: {OverlayWindow.FormatTime(_player?.CurrentPosition ?? 0)}");
                break;
            case PlayerAction.AbLoopSetB:
                _player?.SetAbLoopB();
                _overlay?.ShowOsd($"구간 반복 종료점 B: {OverlayWindow.FormatTime(_player?.CurrentPosition ?? 0)}");
                break;
            case PlayerAction.AbLoopClear:
                _player?.ClearAbLoop();
                _overlay?.ShowOsd("구간 반복 해제");
                break;
            case PlayerAction.SubtitleSyncMinus:
                if (_player != null) _overlay?.ShowOsd($"자막 싱크 {_player.AdjustSubtitleDelay(-0.5):+0.0;-0.0;0.0}초");
                break;
            case PlayerAction.SubtitleSyncPlus:
                if (_player != null) _overlay?.ShowOsd($"자막 싱크 {_player.AdjustSubtitleDelay(0.5):+0.0;-0.0;0.0}초");
                break;
            case PlayerAction.SubtitleSyncReset:
                _player?.ResetSubtitleDelay();
                _overlay?.ShowOsd("자막 싱크 초기화");
                break;
            case PlayerAction.ToggleSubtitle:
                _player?.ToggleSubtitleVisibility();
                _overlay?.ShowOsd((_player?.SubtitlesVisible ?? false) ? "자막 표시" : "자막 숨김");
                break;
            case PlayerAction.CycleSubtitleTrack:
                if (_player != null) _overlay?.ShowOsd($"자막: {_player.CycleSubtitleTrack()}");
                break;
            case PlayerAction.CycleAudioTrack:
                if (_player != null) _overlay?.ShowOsd($"오디오: {_player.CycleAudioTrack()}");
                break;
            case PlayerAction.PrevFile: PlayPreviousFile(); break;
            case PlayerAction.NextFile: PlayNextFile(); break;
            case PlayerAction.ToggleFullscreen: ToggleFullscreen(); break;
            case PlayerAction.ExitFullscreen:
                if (_isFullscreen) ToggleFullscreen();
                break;
            case PlayerAction.ToggleAlwaysOnTop: ToggleAlwaysOnTop(); break;
            case PlayerAction.ToggleFrameless: ToggleFramelessMode(); break;
            case PlayerAction.WindowSizeHalf: ResizeToVideoScale(0.5); break;
            case PlayerAction.WindowSizeOriginal: ResizeToVideoScale(1.0); break;
            case PlayerAction.WindowSizeDouble: ResizeToVideoScale(2.0); break;
            case PlayerAction.CycleAspectRatio:
                if (_player != null) _overlay?.ShowOsd($"화면 비율: {_player.CycleAspectRatio()}");
                break;
            case PlayerAction.Rotate90:
                if (_player != null) _overlay?.ShowOsd($"화면 회전: {_player.Rotate90()}°");
                break;
            case PlayerAction.FlipHorizontal:
                if (_player != null) _overlay?.ShowOsd(_player.ToggleHorizontalFlip() ? "좌우 반전: 켜짐" : "좌우 반전: 꺼짐");
                break;
            case PlayerAction.ToggleAudioMini:
                if (_player?.IsAudioOnly == true) ToggleAudioMiniMode();
                break;
            case PlayerAction.ScreenshotOriginal: CaptureScreenshot(false); break;
            case PlayerAction.ScreenshotWithSub: CaptureScreenshot(true); break;
            case PlayerAction.ScreenshotClipboard: CopyScreenshotToClipboard(); break;
            case PlayerAction.TogglePlaylist: _overlay?.TogglePlaylistDrawer(); break;
            case PlayerAction.OpenFile: OpenFileDialog(); break;
            case PlayerAction.OpenSettings: OpenSettingsDialog(); break;
        }
    }

    private void OnMainDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnMainDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            HandleDroppedFiles(files);
        e.Handled = true;
    }

    private void SaveCurrentResumePosition()
    {
        if (App.Settings.ResumePlayback &&
            _player != null &&
            !string.IsNullOrEmpty(_player.CurrentFilePath) &&
            _player.Duration > 10)
        {
            _resumeStore.SavePosition(_player.CurrentFilePath, _player.CurrentPosition, _player.Duration);
        }
    }

    private void OnMainWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        SaveCurrentResumePosition();

        if (!_isFullscreen && !_isAudioMiniMode)
        {
            App.Settings.WindowMaximized = WindowState == WindowState.Maximized;
            var bounds = WindowState == WindowState.Normal
                ? new Rect(Left, Top, Width, Height)
                : RestoreBounds;
            if (bounds.Width >= 420 && bounds.Height >= 240)
            {
                App.Settings.WindowWidth = bounds.Width;
                App.Settings.WindowHeight = bounds.Height;
                App.Settings.WindowLeft = bounds.Left;
                App.Settings.WindowTop = bounds.Top;
            }
        }
        SettingsStore.Save(App.Settings);

        _adjustDialog?.Close();
        _overlay?.ForceClose();
        _thumbGen?.Dispose();
        _player?.Dispose();
        Application.Current.Shutdown();
    }
}
