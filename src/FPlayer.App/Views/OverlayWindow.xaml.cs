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
    public const double SidebarWidth = 300;
    private const double VolumeMax = 150.0;
    private const double VolumeNormalMax = 100.0;

    private static readonly Geometry ChevronLeftGeom = Geometry.Parse("M 9,3 L 4,8 L 9,13");
    private static readonly Geometry ChevronRightGeom = Geometry.Parse("M 5,3 L 10,8 L 5,13");
    private static readonly Geometry FullscreenEnterGeom = Geometry.Parse("M 2.5,6.5 L 2.5,2.5 L 6.5,2.5 M 11.5,2.5 L 15.5,2.5 L 15.5,6.5 M 15.5,11.5 L 15.5,15.5 L 11.5,15.5 M 6.5,15.5 L 2.5,15.5 L 2.5,11.5");
    private static readonly Geometry FullscreenExitGeom = Geometry.Parse("M 6.5,2.5 L 6.5,6.5 L 2.5,6.5 M 11.5,2.5 L 11.5,6.5 L 15.5,6.5 M 15.5,11.5 L 11.5,11.5 L 11.5,15.5 M 2.5,11.5 L 6.5,11.5 L 6.5,15.5");
    private static readonly SolidColorBrush OverRedBrush = new(Color.FromRgb(0xFF, 0x6B, 0x7A));
    private static readonly SolidColorBrush NormalVolTextBrush = new(Color.FromRgb(0xC8, 0xC8, 0xD6));

    private readonly MainWindow _host;
    private readonly DispatcherTimer _hideTimer;
    private readonly DispatcherTimer _osdTimer;
    private readonly DispatcherTimer _thumbDebounceTimer;

    private bool _isMouseOverControls;
    private bool _isDraggingSeek;
    private bool _isDraggingVolume;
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
        InitializeComponent();

        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            if (_hasMedia && !_isAudioOnly && !_isPaused && !_isMouseOverControls && !_isDraggingSeek && !_isDraggingVolume && !IsPlaylistOpen)
            {
                TopBar.Visibility = Visibility.Collapsed;
                BottomBar.Visibility = Visibility.Collapsed;
                SidebarToggleHandle.Visibility = Visibility.Collapsed;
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

        ApplyTopBarAppearance(isVideoActive: false);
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

        bool isVideoActive = hasMedia && !isAudioOnly;
        ApplyTopBarAppearance(isVideoActive);

        if (!hasMedia)
        {
            _hideTimer.Stop();
            TopBar.Visibility = Visibility.Visible;
            BottomBar.Visibility = Visibility.Visible;
            SidebarToggleHandle.Visibility = Visibility.Visible;
            ThumbPreviewCard.Visibility = Visibility.Collapsed;
            UpdatePlaybackProgress(0, 0, null, null);
            IconPlay.Visibility = Visibility.Visible;
            IconPause.Visibility = Visibility.Collapsed;
            Cursor = Cursors.Arrow;
            return;
        }

        ShowControlsTemporarily();
    }

    private void ApplyTopBarAppearance(bool isVideoActive)
    {
        if (isVideoActive)
        {
            TopBar.Background = new LinearGradientBrush(
                Color.FromArgb(0xD4, 0x10, 0x10, 0x14),
                Color.FromArgb(0x00, 0x10, 0x10, 0x14),
                new Point(0, 0), new Point(0, 1));
            TopBar.BorderThickness = new Thickness(0);
        }
        else
        {
            TopBar.Background = new SolidColorBrush(Color.FromArgb(0xE8, 0x18, 0x18, 0x1D));
            TopBar.BorderBrush = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
            TopBar.BorderThickness = new Thickness(0, 0, 0, 1);
        }
    }

    public void SetFramelessUiState(bool isFrameless, bool isFullscreen)
    {
        BtnTopClose.Visibility = (isFrameless || isFullscreen) ? Visibility.Visible : Visibility.Collapsed;
        IconFullscreen.Data = isFullscreen ? FullscreenExitGeom : FullscreenEnterGeom;
        ApplySidebarLayout(isFullscreen);
    }

    public void ApplySidebarLayout(bool isFullscreen)
    {
        if (isFullscreen)
        {
            Grid.SetColumn(PlaylistDrawer, 0);
            PlaylistDrawer.HorizontalAlignment = HorizontalAlignment.Right;
            PlaylistDrawer.Margin = new Thickness(0, 50, 0, 88);
            PlaylistDrawer.CornerRadius = new CornerRadius(12, 0, 0, 12);
            PlaylistDrawer.BorderThickness = new Thickness(1, 1, 0, 1);
            PlaylistDrawer.Background = new SolidColorBrush(Color.FromArgb(0xEE, 0x1A, 0x1A, 0x20));
            SidebarToggleHandle.Margin = IsPlaylistOpen ? new Thickness(0, 0, SidebarWidth, 0) : new Thickness(0);
            _host.SetVideoRightDockMargin(0);
        }
        else
        {
            Grid.SetColumn(PlaylistDrawer, 1);
            PlaylistDrawer.HorizontalAlignment = HorizontalAlignment.Stretch;
            PlaylistDrawer.Margin = new Thickness(0);
            PlaylistDrawer.CornerRadius = new CornerRadius(0);
            PlaylistDrawer.BorderThickness = new Thickness(1, 0, 0, 0);
            PlaylistDrawer.SetResourceReference(BackgroundProperty, "BaeBgAlt");
            PlaylistDrawer.SetResourceReference(BorderBrushProperty, "BaeDivider");
            SidebarToggleHandle.Margin = new Thickness(0);
            _host.SetVideoRightDockMargin(IsPlaylistOpen ? SidebarWidth : 0);
        }

        SidebarHandleChevron.Data = IsPlaylistOpen ? ChevronRightGeom : ChevronLeftGeom;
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
        IconPlay.Visibility = isPaused ? Visibility.Visible : Visibility.Collapsed;
        IconPause.Visibility = isPaused ? Visibility.Collapsed : Visibility.Visible;
        if (isPaused && _hasMedia)
            ShowControlsTemporarily();
    }

    public void UpdateVolumeState(double volume, bool isMuted)
    {
        double clamped = Math.Clamp(volume, 0, VolumeMax);
        double effective = isMuted ? 0 : clamped;
        bool isOver = !isMuted && clamped > VolumeNormalMax;

        // Speaker wave / mute icon
        if (isMuted || clamped <= 0)
        {
            IconVolWave1.Visibility = Visibility.Collapsed;
            IconVolWave2.Visibility = Visibility.Collapsed;
            IconVolMuteX.Visibility = Visibility.Visible;
        }
        else
        {
            IconVolMuteX.Visibility = Visibility.Collapsed;
            IconVolWave1.Visibility = Visibility.Visible;
            IconVolWave2.Visibility = clamped >= 50 ? Visibility.Visible : Visibility.Collapsed;
            var waveBrush = isOver ? OverRedBrush : new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF8));
            IconVolWave1.Stroke = waveBrush;
            IconVolWave2.Stroke = waveBrush;
        }

        // 2-Zone Volume Track: 0..100% = 0..64px (violet), 100..150% = 64..96px (red over zone)
        double totalW = VolumeBarHost.Width; // 96
        double normalZoneW = totalW * (VolumeNormalMax / VolumeMax); // 64
        double normalFillW = Math.Min(effective, VolumeNormalMax) / VolumeNormalMax * normalZoneW;
        double overFillW = Math.Max(0, effective - VolumeNormalMax) / (VolumeMax - VolumeNormalMax) * (totalW - normalZoneW);
        double thumbX = (effective / VolumeMax) * totalW;

        VolumeNormalFill.Width = normalFillW;
        VolumeOverFill.Width = overFillW;
        VolumeThumbDot.Margin = new Thickness(Math.Clamp(thumbX - 6, 0, totalW - 12), 0, 0, 0);

        if (isOver)
        {
            VolumeThumbDot.Fill = OverRedBrush;
            VolumePercentText.Foreground = OverRedBrush;
            VolumePercentText.FontWeight = FontWeights.Bold;
        }
        else
        {
            VolumeThumbDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "BaeAccent");
            VolumePercentText.Foreground = NormalVolTextBrush;
            VolumePercentText.FontWeight = FontWeights.Normal;
        }

        VolumePercentText.Text = isMuted ? "0%" : $"{(int)Math.Round(clamped)}%";
    }

    public void UpdateSpeedState(double speed)
    {
        BtnSpeedChip.Content = $"{speed:0.0#}x";
    }

    public void UpdatePlaylist(IReadOnlyList<PlaylistItem> items, int currentIndex, RepeatMode repeatMode, bool isShuffle)
    {
        PlaylistHeaderText.Text = $"재생목록 ({items.Count})";
        PlaylistEmptyHint.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        PlaylistListBox.Items.Clear();

        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            int idx = i;
            bool isCurrent = i == currentIndex;

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = item.Kind == MediaKind.Audio ? "♫" : "▶";
            var label = new TextBlock
            {
                Text = $"{(isCurrent ? icon : $"{i + 1}.")}  {item.FileName}",
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = isCurrent ? FontWeights.SemiBold : FontWeights.Normal,
                FontSize = 12.2,
                ToolTip = item.FilePath
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, isCurrent ? "BaeAccentFg" : "BaeTextPrimary");
            Grid.SetColumn(label, 0);

            var delBtn = new Button
            {
                Style = (Style)FindResource("GhostButton"),
                Content = "✕",
                Width = 22,
                Height = 22,
                MinHeight = 22,
                Padding = new Thickness(0),
                FontSize = 10,
                Margin = new Thickness(4, 0, 0, 0),
                ToolTip = "목록에서 제거"
            };
            delBtn.Click += (s, args) =>
            {
                args.Handled = true;
                _host.RemovePlaylistItem(idx);
            };
            Grid.SetColumn(delBtn, 1);

            row.Children.Add(label);
            row.Children.Add(delBtn);
            PlaylistListBox.Items.Add(row);
        }

        if (currentIndex >= 0 && currentIndex < PlaylistListBox.Items.Count)
            PlaylistListBox.SelectedIndex = currentIndex;

        RepeatModeText.Text = repeatMode switch
        {
            RepeatMode.All => "반복: 전체",
            RepeatMode.One => "반복: 한곡",
            _ => "반복: 끔"
        };
        BtnRepeatMode.SetResourceReference(ForegroundProperty, repeatMode == RepeatMode.Off ? "BaeTextMuted" : "BaeAccentFg");

        ShuffleModeText.Text = isShuffle ? "셔플: 켬" : "셔플: 끔";
        BtnShuffleMode.SetResourceReference(ForegroundProperty, isShuffle ? "BaeAccentFg" : "BaeTextMuted");
    }

    public void TogglePlaylistDrawer()
    {
        PlaylistDrawer.Visibility = IsPlaylistOpen ? Visibility.Collapsed : Visibility.Visible;
        ApplySidebarLayout(_host.IsFullscreen);
        if (IsPlaylistOpen)
            ShowControlsTemporarily();
    }

    public void ShowControlsTemporarily()
    {
        Cursor = Cursors.Arrow;
        TopBar.Visibility = Visibility.Visible;
        BottomBar.Visibility = Visibility.Visible;
        SidebarToggleHandle.Visibility = Visibility.Visible;
        _hideTimer.Stop();
        if (_hasMedia && !_isAudioOnly && !_isPaused)
            _hideTimer.Start();
    }

    // ── Custom 2-Zone Volume Bar Mouse Handling (with gentle snap at 100%) ──

    private void ApplyVolumeFromMouseX(double x)
    {
        double w = VolumeBarHost.Width;
        double raw = Math.Clamp(x / w, 0, 1) * VolumeMax;
        // Gentle magnetic snap to 100% boundary for effortless normal-max selection
        double snapped = Math.Abs(raw - 100.0) <= 3.0 ? 100.0 : Math.Round(raw);
        UpdateVolumeState(snapped, isMuted: false);
        _host.SetVolume(snapped);
    }

    private void OnVolumeBarMouseDown(object sender, MouseButtonEventArgs e)
    {
        _isDraggingVolume = true;
        VolumeBarHost.CaptureMouse();
        ApplyVolumeFromMouseX(e.GetPosition(VolumeBarHost).X);
        e.Handled = true;
    }

    private void OnVolumeBarMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDraggingVolume) return;
        ApplyVolumeFromMouseX(e.GetPosition(VolumeBarHost).X);
    }

    private void OnVolumeBarMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDraggingVolume)
        {
            _isDraggingVolume = false;
            VolumeBarHost.ReleaseMouseCapture();
            e.Handled = true;
        }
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
        _pendingHoverX = e.GetPosition(MainStageGrid).X;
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

    private void PositionThumbCard(double mouseXInStage)
    {
        ThumbPreviewCard.UpdateLayout();
        double cardW = ThumbPreviewCard.ActualWidth > 0 ? ThumbPreviewCard.ActualWidth : 210;
        double cardH = ThumbPreviewCard.ActualHeight > 0 ? ThumbPreviewCard.ActualHeight : 140;
        double left = Math.Clamp(mouseXInStage - cardW / 2, 12, Math.Max(12, MainStageGrid.ActualWidth - cardW - 12));
        double top = Math.Max(52, MainStageGrid.ActualHeight - BottomBar.ActualHeight - cardH - 18);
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
        if (_hasMedia && !_isAudioOnly && !_isPaused && !_isDraggingSeek && !_isDraggingVolume && !IsPlaylistOpen)
        {
            _hideTimer.Stop();
            _hideTimer.Start();
        }
    }

    private void OnOverlayMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (IsPlaylistOpen && PlaylistDrawer.IsMouseOver)
            return;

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

    private void OnPlaylistDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            _host.AddFilesToPlaylist(files);
        e.Handled = true;
    }

    private void OnControlsMouseEnter(object sender, MouseEventArgs e) => _isMouseOverControls = true;
    private void OnControlsMouseLeave(object sender, MouseEventArgs e) => _isMouseOverControls = false;

    // ── Button Click Handlers ───────────────────────────────────────────────

    private void OnOpenFileClick(object sender, RoutedEventArgs e) => _host.OpenFileDialog();
    private void OnOpenFolderClick(object sender, RoutedEventArgs e) => _host.OpenFolderDialog();
    private void OnOpenSubtitleClick(object sender, RoutedEventArgs e) => _host.OpenSubtitleDialog();
    private void OnSettingsClick(object sender, RoutedEventArgs e) => _host.OpenSettingsDialog();
    private void OnPlayPauseClick(object sender, RoutedEventArgs e)
    {
        if (!_hasMedia)
            _host.OpenFileDialog();
        else
            _host.TogglePause();
    }
    private void OnPrevFileClick(object sender, RoutedEventArgs e) => _host.PlayPreviousFile();
    private void OnNextFileClick(object sender, RoutedEventArgs e) => _host.PlayNextFile();
    private void OnMuteClick(object sender, RoutedEventArgs e) => _host.ToggleMute();
    private void OnSpeedChipClick(object sender, RoutedEventArgs e) => _host.CycleQuickSpeed();
    private void OnSubChipClick(object sender, RoutedEventArgs e) => _host.ShowSubtitlePopupMenu(BtnSubChip);
    private void OnVideoAdjustClick(object sender, RoutedEventArgs e) => _host.OpenVideoAdjustDialog();
    private void OnScreenshotClick(object sender, RoutedEventArgs e) => _host.CaptureScreenshot(includeSubtitles: false);
    private void OnTogglePlaylistClick(object sender, RoutedEventArgs e) => TogglePlaylistDrawer();
    private void OnAddFilesToPlaylistClick(object sender, RoutedEventArgs e) => _host.AddFilesDialog();
    private void OnClearPlaylistClick(object sender, RoutedEventArgs e) => _host.ClearPlaylist();
    private void OnRepeatModeClick(object sender, RoutedEventArgs e) => _host.CycleRepeatMode();
    private void OnShuffleModeClick(object sender, RoutedEventArgs e) => _host.ToggleShuffleMode();
    private void OnFullscreenClick(object sender, RoutedEventArgs e) => _host.ToggleFullscreen();
    private void OnPinClick(object sender, RoutedEventArgs e) => _host.ToggleAlwaysOnTop();
    private void OnFramelessClick(object sender, RoutedEventArgs e) => _host.ToggleFramelessMode();
    private void OnToggleAudioMiniClick(object sender, RoutedEventArgs e) => _host.ToggleAudioMiniMode();
    private void OnCloseAppClick(object sender, RoutedEventArgs e) => _host.Close();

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
