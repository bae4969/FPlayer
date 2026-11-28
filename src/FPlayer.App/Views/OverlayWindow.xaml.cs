using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FPlayer.Core.Engine;
using FPlayer.Core.Playback;
using FPlayer.Core.Subtitles;

namespace FPlayer.App.Views;

public partial class OverlayWindow : Window
{
    private readonly MainWindow _host;
    private readonly DispatcherTimer _hideTimer;
    private readonly DispatcherTimer _osdTimer;
    private readonly DispatcherTimer _thumbDebounceTimer;

    private bool _isMouseOverControls;
    private bool _isDraggingSeek;
    private bool _isUpdatingVolume;
    private bool _hasMedia;
    private bool _isAudioOnly;
    private bool _isAudioMini;
    private bool _isPaused = true;
    private double _duration;
    private double _position;
    private double _pendingHoverTime = -1;
    private double _pendingHoverX;

    private IReadOnlyList<LyricLine> _lyrics = [];
    private int _lastLyricIdx = -2;
    private bool _forceClosing;

    public bool IsPlaylistOpen => PlaylistDrawer.Visibility == Visibility.Visible;

    public void ForceClose()
    {
        _forceClosing = true;
        Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_forceClosing)
        {
            e.Cancel = true;
            _host.Close();
            return;
        }
        base.OnClosing(e);
    }

    public OverlayWindow(MainWindow host)
    {
        _host = host;
        _isUpdatingVolume = true;
        InitializeComponent();
        _isUpdatingVolume = false;

        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            if (_hasMedia && !_isAudioOnly && !_isPaused && !_isMouseOverControls && !_isDraggingSeek && !IsPlaylistOpen)
            {
                TopBar.Visibility = Visibility.Collapsed;
                BottomBar.Visibility = Visibility.Collapsed;
                ThumbPreviewCard.Visibility = Visibility.Collapsed;
                Cursor = Cursors.None;
            }
        };

        _osdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _osdTimer.Tick += (_, _) =>
        {
            _osdTimer.Stop();
            OsdToast.Visibility = Visibility.Collapsed;
        };

        _thumbDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(85) };
        _thumbDebounceTimer.Tick += async (_, _) =>
        {
            _thumbDebounceTimer.Stop();
            if (_pendingHoverTime < 0 || !_hasMedia || _isAudioOnly || !App.Settings.EnableHoverThumbnail) return;
            var targetTime = _pendingHoverTime;
            var frame = await _host.RequestThumbnailAsync(targetTime);
            if (frame != null && ThumbPreviewCard.Visibility == Visibility.Visible)
            {
                ThumbPreviewImage.Source = CreateBitmapFromRawFrame(frame);
                ThumbImageFrame.Visibility = Visibility.Visible;
                PositionThumbCard(_pendingHoverX);
            }
        };
    }

    public void ShowOsd(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        OsdToastText.Text = message;
        OsdToast.Visibility = Visibility.Visible;
        _osdTimer.Stop();
        _osdTimer.Start();
    }

    public void SetMediaState(bool hasMedia, string title, bool isAudioOnly)
    {
        _hasMedia = hasMedia;
        _isAudioOnly = isAudioOnly;

        EmptyStateOverlay.Visibility = hasMedia ? Visibility.Collapsed : Visibility.Visible;
        AudioModeOverlay.Visibility = (hasMedia && isAudioOnly) ? Visibility.Visible : Visibility.Collapsed;
        TopTitleText.Text = title;

        if (!hasMedia)
        {
            TopBar.Visibility = Visibility.Collapsed;
            BottomBar.Visibility = Visibility.Collapsed;
            ThumbPreviewCard.Visibility = Visibility.Collapsed;
            Cursor = Cursors.Arrow;
            return;
        }

        ShowControlsTemporarily();
    }

    public void SetFramelessUiState(bool isFrameless, bool isFullscreen)
    {
        BtnTopClose.Visibility = (isFrameless || isFullscreen) ? Visibility.Visible : Visibility.Collapsed;
        FullscreenIcon.Text = isFullscreen ? "🗗" : "⛶";
    }

    public void SetAlwaysOnTopIndicator(bool isTopmost)
    {
        BtnTopPin.Foreground = isTopmost
            ? (Brush)FindResource("BaeAccentFg")
            : new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF7));
    }

    public void SetAudioMetadata(MediaMetadataInfo meta, string? coverImagePath, string formatLabel, IReadOnlyList<LyricLine> lyrics)
    {
        AudioTitleText.Text = string.IsNullOrWhiteSpace(meta.Title) ? TopTitleText.Text : meta.Title;
        MiniTitleText.Text = AudioTitleText.Text;

        var sub = string.Join(" · ", new[] { meta.Artist, meta.Album, meta.Year }.Where(s => !string.IsNullOrWhiteSpace(s)));
        AudioArtistAlbumText.Text = sub;
        MiniSubText.Text = string.IsNullOrWhiteSpace(sub) ? formatLabel : sub;
        AudioFormatBadge.Text = formatLabel;

        if (!string.IsNullOrWhiteSpace(coverImagePath) && File.Exists(coverImagePath))
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(coverImagePath, UriKind.Absolute);
                bmp.DecodePixelWidth = 360;
                bmp.EndInit();
                bmp.Freeze();

                AudioCoverImage.Source = bmp;
                AudioCoverImage.Visibility = Visibility.Visible;
                AudioArtPlaceholder.Visibility = Visibility.Collapsed;

                MiniCoverImage.Source = bmp;
                MiniCoverImage.Visibility = Visibility.Visible;
                MiniArtPlaceholder.Visibility = Visibility.Collapsed;
            }
            catch
            {
                ClearCoverImage();
            }
        }
        else
        {
            ClearCoverImage();
        }

        _lyrics = lyrics;
        _lastLyricIdx = -2;
        UpdateLyricsForPosition(_position);
    }

    public void SetAudioMiniMode(bool mini)
    {
        _isAudioMini = mini;
        AudioFullPanel.Visibility = mini ? Visibility.Collapsed : Visibility.Visible;
        AudioMiniPanel.Visibility = mini ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ClearCoverImage()
    {
        AudioCoverImage.Source = null;
        AudioCoverImage.Visibility = Visibility.Collapsed;
        AudioArtPlaceholder.Visibility = Visibility.Visible;
        MiniCoverImage.Source = null;
        MiniCoverImage.Visibility = Visibility.Collapsed;
        MiniArtPlaceholder.Visibility = Visibility.Visible;
    }

    public void UpdatePlaybackProgress(double pos, double dur, double? loopA, double? loopB)
    {
        _position = Math.Max(0, pos);
        _duration = Math.Max(0, dur);

        if (!_isDraggingSeek)
            UpdateSeekBarVisual(_position, _duration, loopA, loopB);

        TimeText.Text = $"{FormatTime(_position)} / {FormatTime(_duration)}";

        if (loopA.HasValue || loopB.HasValue)
        {
            StatusChipAb.Visibility = Visibility.Visible;
            StatusChipAbText.Text = loopA.HasValue && loopB.HasValue
                ? $"A-B {FormatTime(loopA.Value)}~{FormatTime(loopB.Value)}"
                : loopA.HasValue ? $"A {FormatTime(loopA.Value)}~" : "A-B";
        }
        else
        {
            StatusChipAb.Visibility = Visibility.Collapsed;
        }

        if (_isAudioOnly && _lyrics.Count > 0)
            UpdateLyricsForPosition(_position);
    }

    private void UpdateLyricsForPosition(double pos)
    {
        if (_lyrics.Count == 0)
        {
            LyricPrevText.Text = "";
            LyricCurrentText.Text = (string)FindResource("AudioNoLyrics");
            LyricNextText.Text = "";
            return;
        }

        int idx = LrcParser.FindActiveLineIndex(_lyrics, pos);
        if (idx == _lastLyricIdx) return;
        _lastLyricIdx = idx;

        LyricPrevText.Text = idx > 0 ? _lyrics[idx - 1].Text : "";
        LyricCurrentText.Text = idx >= 0 ? _lyrics[idx].Text : "♪";
        LyricNextText.Text = (idx + 1 < _lyrics.Count) ? _lyrics[idx + 1].Text : "";

        if (_isAudioMini && idx >= 0 && !string.IsNullOrWhiteSpace(_lyrics[idx].Text))
            MiniSubText.Text = _lyrics[idx].Text;
    }

    private void UpdateSeekBarVisual(double pos, double dur, double? loopA, double? loopB)
    {
        double w = SeekBarHost.ActualWidth;
        if (w <= 0) return;

        double ratio = dur > 0 ? Math.Clamp(pos / dur, 0, 1) : 0;
        double fillW = w * ratio;
        SeekProgressFill.Width = fillW;
        SeekThumbDot.Margin = new Thickness(Math.Clamp(fillW - 6, 0, Math.Max(0, w - 12)), 0, 0, 0);

        if (dur > 0 && loopA.HasValue && loopB.HasValue && loopB.Value > loopA.Value)
        {
            double x1 = Math.Clamp(loopA.Value / dur, 0, 1) * w;
            double x2 = Math.Clamp(loopB.Value / dur, 0, 1) * w;
            SeekAbHighlight.Margin = new Thickness(x1, 0, 0, 0);
            SeekAbHighlight.Width = Math.Max(2, x2 - x1);
            SeekAbHighlight.Visibility = Visibility.Visible;
        }
        else
        {
            SeekAbHighlight.Visibility = Visibility.Collapsed;
        }
    }

    public void UpdatePauseState(bool isPaused)
    {
        _isPaused = isPaused;
        PlayPauseIcon.Text = isPaused ? "▶" : "⏸";
        if (isPaused && _hasMedia)
            ShowControlsTemporarily();
    }

    public void UpdateVolumeState(double volume, bool isMuted)
    {
        _isUpdatingVolume = true;
        VolumeSlider.Value = Math.Clamp(volume, 0, 150);
        MuteIcon.Text = (isMuted || volume <= 0) ? "🔇" : (volume < 50 ? "🔉" : "🔊");
        _isUpdatingVolume = false;
    }

    public void UpdateSpeedState(double speed)
    {
        BtnSpeedChip.Content = $"{speed:0.0#}x";
    }

    public void UpdatePlaylist(IReadOnlyList<PlaylistItem> items, int currentIndex)
    {
        PlaylistHeaderText.Text = $"재생목록 ({items.Count})";
        PlaylistListBox.Items.Clear();
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var icon = item.Kind == MediaKind.Audio ? "♫" : "▶";
            PlaylistListBox.Items.Add(new TextBlock
            {
                Text = $"{(i == currentIndex ? icon : "  ")} {item.FileName}",
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = i == currentIndex
                    ? (Brush)FindResource("BaeAccentFg")
                    : new SolidColorBrush(Color.FromRgb(0xE2, 0xE2, 0xEC)),
                FontWeight = i == currentIndex ? FontWeights.SemiBold : FontWeights.Normal,
                FontSize = 12.5
            });
        }
        if (currentIndex >= 0 && currentIndex < PlaylistListBox.Items.Count)
            PlaylistListBox.SelectedIndex = currentIndex;
    }

    public void TogglePlaylistDrawer()
    {
        PlaylistDrawer.Visibility = IsPlaylistOpen ? Visibility.Collapsed : Visibility.Visible;
        if (IsPlaylistOpen) ShowControlsTemporarily();
    }

    public void ShowControlsTemporarily()
    {
        if (!_hasMedia) return;
        Cursor = Cursors.Arrow;
        TopBar.Visibility = Visibility.Visible;
        BottomBar.Visibility = Visibility.Visible;
        _hideTimer.Stop();
        if (!_isAudioOnly && !_isPaused)
            _hideTimer.Start();
    }

    // ── Seek Bar Mouse Handling + Hover Thumbnail Preview ───────────────────

    private void OnSeekBarMouseMove(object sender, MouseEventArgs e)
    {
        if (_duration <= 0) return;
        var pos = e.GetPosition(SeekBarHost);
        double w = SeekBarHost.ActualWidth;
        if (w <= 0) return;

        double ratio = Math.Clamp(pos.X / w, 0, 1);
        double hoverSec = ratio * _duration;

        if (_isDraggingSeek)
        {
            UpdateSeekBarVisual(hoverSec, _duration, null, null);
            _host.SeekAbsolute(hoverSec);
        }

        ThumbPreviewTimeText.Text = FormatTime(hoverSec);
        ThumbPreviewCard.Visibility = Visibility.Visible;
        _pendingHoverX = e.GetPosition(RootGrid).X;
        PositionThumbCard(_pendingHoverX);

        if (!_isAudioOnly && App.Settings.EnableHoverThumbnail)
        {
            _pendingHoverTime = hoverSec;
            _thumbDebounceTimer.Stop();
            _thumbDebounceTimer.Start();
        }
        else
        {
            ThumbImageFrame.Visibility = Visibility.Collapsed;
        }
    }

    private void PositionThumbCard(double mouseXInRoot)
    {
        ThumbPreviewCard.UpdateLayout();
        double cardW = ThumbPreviewCard.ActualWidth > 0 ? ThumbPreviewCard.ActualWidth : 210;
        double cardH = ThumbPreviewCard.ActualHeight > 0 ? ThumbPreviewCard.ActualHeight : 140;
        double left = Math.Clamp(mouseXInRoot - cardW / 2, 12, Math.Max(12, RootGrid.ActualWidth - cardW - 12));
        double top = Math.Max(52, RootGrid.ActualHeight - BottomBar.ActualHeight - cardH - 18);
        Canvas.SetLeft(ThumbPreviewCard, left);
        Canvas.SetTop(ThumbPreviewCard, top);
    }

    private void OnSeekBarMouseLeave(object sender, MouseEventArgs e)
    {
        if (!_isDraggingSeek)
        {
            _thumbDebounceTimer.Stop();
            ThumbPreviewCard.Visibility = Visibility.Collapsed;
        }
    }

    private void OnSeekBarMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_duration <= 0) return;
        _isDraggingSeek = true;
        SeekBarHost.CaptureMouse();
        double ratio = Math.Clamp(e.GetPosition(SeekBarHost).X / Math.Max(1, SeekBarHost.ActualWidth), 0, 1);
        double sec = ratio * _duration;
        UpdateSeekBarVisual(sec, _duration, null, null);
        _host.SeekAbsolute(sec);
        e.Handled = true;
    }

    private void OnSeekBarMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDraggingSeek)
        {
            _isDraggingSeek = false;
            SeekBarHost.ReleaseMouseCapture();
            ThumbPreviewCard.Visibility = Visibility.Collapsed;
            e.Handled = true;
        }
    }

    // ── Surface & Input Events ──────────────────────────────────────────────

    private void OnOverlayMouseMove(object sender, MouseEventArgs e) => ShowControlsTemporarily();

    private void OnOverlayMouseLeave(object sender, MouseEventArgs e)
    {
        if (_hasMedia && !_isAudioOnly && !_isPaused && !_isDraggingSeek && !IsPlaylistOpen)
        {
            _hideTimer.Stop();
            _hideTimer.Start();
        }
    }

    private void OnOverlayMouseWheel(object sender, MouseWheelEventArgs e)
    {
        _host.AdjustVolume(e.Delta > 0 ? 5 : -5);
        e.Handled = true;
    }

    private void OnSurfaceMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            if (_hasMedia)
                _host.ToggleFullscreen();
            e.Handled = true;
            return;
        }

        if (_host.IsFramelessMode && e.ButtonState == MouseButtonState.Pressed)
        {
            try { _host.DragMove(); } catch { }
            return;
        }

        if (_hasMedia && !_isAudioOnly)
            _host.TogglePause();
    }

    private void OnTopBarDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            _host.ToggleFullscreen();
            return;
        }
        if (e.LeftButton == MouseButtonState.Pressed && !_host.IsFullscreen)
        {
            try { _host.DragMove(); } catch { }
        }
    }

    private void OnSurfaceMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        var menu = _host.BuildContextMenu();
        menu.PlacementTarget = this;
        menu.IsOpen = true;
        e.Handled = true;
    }

    private void OnOverlayPreviewKeyDown(object sender, KeyEventArgs e) => _host.HandleKeyDown(e);

    private void OnOverlayDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnOverlayDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            _host.HandleDroppedFiles(files);
        e.Handled = true;
    }

    private void OnControlsMouseEnter(object sender, MouseEventArgs e) => _isMouseOverControls = true;
    private void OnControlsMouseLeave(object sender, MouseEventArgs e) => _isMouseOverControls = false;

    // ── Button Click Handlers ───────────────────────────────────────────────

    private void OnOpenFileClick(object sender, RoutedEventArgs e) => _host.OpenFileDialog();
    private void OnSettingsClick(object sender, RoutedEventArgs e) => _host.OpenSettingsDialog();
    private void OnPlayPauseClick(object sender, RoutedEventArgs e) => _host.TogglePause();
    private void OnPrevFileClick(object sender, RoutedEventArgs e) => _host.PlayPreviousFile();
    private void OnNextFileClick(object sender, RoutedEventArgs e) => _host.PlayNextFile();
    private void OnMuteClick(object sender, RoutedEventArgs e) => _host.ToggleMute();
    private void OnSpeedChipClick(object sender, RoutedEventArgs e) => _host.CycleQuickSpeed();
    private void OnSubChipClick(object sender, RoutedEventArgs e) => _host.ShowSubtitlePopupMenu(BtnSubChip);
    private void OnVideoAdjustClick(object sender, RoutedEventArgs e) => _host.OpenVideoAdjustDialog();
    private void OnScreenshotClick(object sender, RoutedEventArgs e) => _host.CaptureScreenshot(includeSubtitles: false);
    private void OnTogglePlaylistClick(object sender, RoutedEventArgs e) => TogglePlaylistDrawer();
    private void OnFullscreenClick(object sender, RoutedEventArgs e) => _host.ToggleFullscreen();
    private void OnPinClick(object sender, RoutedEventArgs e) => _host.ToggleAlwaysOnTop();
    private void OnFramelessClick(object sender, RoutedEventArgs e) => _host.ToggleFramelessMode();
    private void OnToggleAudioMiniClick(object sender, RoutedEventArgs e) => _host.ToggleAudioMiniMode();
    private void OnCloseAppClick(object sender, RoutedEventArgs e) => _host.Close();

    private void OnVolumeSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingVolume || !IsLoaded) return;
        _host.SetVolume(e.NewValue);
    }

    private void OnPlaylistItemDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PlaylistListBox.SelectedIndex >= 0)
            _host.PlayPlaylistIndex(PlaylistListBox.SelectedIndex);
    }

    public static BitmapSource CreateBitmapFromRawFrame(RawFrameData frame)
    {
        var bmp = BitmapSource.Create(
            frame.Width,
            frame.Height,
            96, 96,
            PixelFormats.Bgra32,
            null,
            frame.BgraPixels,
            frame.Stride);
        bmp.Freeze();
        return bmp;
    }

    public static string FormatTime(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0)
            return "00:00";
        var ts = TimeSpan.FromSeconds(seconds);
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}"
            : $"{ts.Minutes:D2}:{ts.Seconds:D2}";
    }
}
