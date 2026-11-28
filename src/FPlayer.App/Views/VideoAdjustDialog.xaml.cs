using System.Windows;
using System.Windows.Controls;
using FPlayer.App.Services;
using FPlayer.Core.Config;
using FPlayer.Core.Engine;

namespace FPlayer.App.Views;

public partial class VideoAdjustDialog : Window
{
    private readonly MpvPlayerController _player;
    private readonly Action<string> _osdCallback;
    private bool _initializing = true;

    public VideoAdjustDialog(MpvPlayerController player, Action<string> osdCallback)
    {
        InitializeComponent();
        ThemeManager.ApplyWindowTitleBar(this);
        _player = player;
        _osdCallback = osdCallback;

        SyncFromState();
        _initializing = false;
    }

    private void SyncFromState()
    {
        BrightnessSlider.Value = _player.Brightness;
        BrightnessValText.Text = _player.Brightness.ToString();
        ContrastSlider.Value = _player.Contrast;
        ContrastValText.Text = _player.Contrast.ToString();
        SubSizeSlider.Value = App.Settings.SubtitleFontSize;
        SubSizeValText.Text = ((int)App.Settings.SubtitleFontSize).ToString();
        SubPosSlider.Value = App.Settings.SubtitlePosition;
        SubPosValText.Text = $"{App.Settings.SubtitlePosition}%";
        BtnRotate.Content = $"⟳ 90° 회전 ({_player.VideoRotate}°)";
        BtnFlip.Content = _player.IsHorizontalFlipped ? "⇄ 좌우 반전: 켬" : "⇄ 좌우 반전: 끔";
    }

    private void OnAspectClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string ratio })
        {
            _player.SetAspectRatio(ratio);
            _osdCallback(ratio == "-1" ? "화면 비율: 원본" : $"화면 비율: {ratio}");
        }
    }

    private void OnRotateClick(object sender, RoutedEventArgs e)
    {
        int deg = _player.Rotate90();
        BtnRotate.Content = $"⟳ 90° 회전 ({deg}°)";
        _osdCallback($"화면 회전: {deg}°");
    }

    private void OnFlipClick(object sender, RoutedEventArgs e)
    {
        bool on = _player.ToggleHorizontalFlip();
        BtnFlip.Content = on ? "⇄ 좌우 반전: 켬" : "⇄ 좌우 반전: 끔";
        _osdCallback(on ? "좌우 반전: 켜짐" : "좌우 반전: 꺼짐");
    }

    private void OnBrightnessChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        int val = (int)Math.Round(e.NewValue);
        BrightnessValText.Text = val.ToString();
        _player.SetBrightness(val);
    }

    private void OnContrastChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        int val = (int)Math.Round(e.NewValue);
        ContrastValText.Text = val.ToString();
        _player.SetContrast(val);
    }

    private void OnSubSizeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        int val = (int)Math.Round(e.NewValue);
        SubSizeValText.Text = val.ToString();
        App.Settings.SubtitleFontSize = val;
        _player.ApplySettings(App.Settings);
        SettingsStore.Save(App.Settings);
    }

    private void OnSubPosChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        int val = (int)Math.Round(e.NewValue);
        SubPosValText.Text = $"{val}%";
        App.Settings.SubtitlePosition = val;
        _player.ApplySettings(App.Settings);
        SettingsStore.Save(App.Settings);
    }

    private void OnResetClick(object sender, RoutedEventArgs e)
    {
        _initializing = true;
        _player.ResetVideoAdjustments();
        App.Settings.SubtitleFontSize = 46;
        App.Settings.SubtitlePosition = 95;
        _player.ApplySettings(App.Settings);
        SettingsStore.Save(App.Settings);
        SyncFromState();
        _initializing = false;
        _osdCallback("화면 및 자막 설정 초기화");
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
