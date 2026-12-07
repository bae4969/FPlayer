using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FPlayer.App.Services;
using FPlayer.Core.Config;
using FPlayer.Core.Engine;
using FPlayer.Core.Integration;
using FPlayer.Core.Update;

namespace FPlayer.App.Views;

public partial class SettingsDialog : Window
{
    private readonly KeyBindingService _keyBindings;
    private readonly string? _loadedEnginePath;
    private readonly Dictionary<PlayerAction, Button> _shortcutButtons = new();

    private bool _initializing = true;
    private string _activeTab = "General";
    private PlayerAction? _capturingAction;
    private UpdateCheckResult? _latestRelease;

    public event Action? SettingsApplied;

    public SettingsDialog(KeyBindingService keyBindings, string? loadedEnginePath)
    {
        InitializeComponent();
        ThemeManager.ApplyWindowTitleBar(this);
        _keyBindings = keyBindings;
        _loadedEnginePath = loadedEnginePath;

        var verStr = UpdateService.GetCurrentVersionString();
        HeaderVersionText.Text = verStr;
        CurrentVersionText.Text = $"FPlayer {verStr}";
        ConfigPathInfoMark.ToolTip = SettingsStore.ResolveSettingsPath();
        EnginePathText.Text = _loadedEnginePath ?? MpvEngineExtractor.DefaultDllPath;

        LoadControlsFromSettings();
        BuildShortcutList();
        RefreshIntegrationBadges();
        LoadLicenseText();
        SelectTab("General");

        Activated += (_, _) =>
        {
            if (IsLoaded && _activeTab == "Integration")
                RefreshAssociationStatusUi();
        };

        _initializing = false;
    }

    private void LoadControlsFromSettings()
    {
        var s = App.Settings;
        SelectComboByTag(ThemeCombo, s.Theme.ToString());
        SelectComboByTag(LangCombo, s.Language);
        SelectComboByTag(SubFontCombo, s.SubtitleFont);
        SelectComboByTag(SubEncCombo, s.SubtitleEncoding);

        HwDecCheck.IsChecked = s.HardwareAcceleration;
        ResumeCheck.IsChecked = s.ResumePlayback;
        AutoPlaylistCheck.IsChecked = s.AutoLoadFolderPlaylist;
        PitchCheck.IsChecked = s.AudioPitchCorrection;
        HoverThumbCheck.IsChecked = s.EnableHoverThumbnail;
    }

    private void SaveGeneralSettings()
    {
        if (_initializing) return;
        var s = App.Settings;
        s.HardwareAcceleration = HwDecCheck.IsChecked == true;
        s.ResumePlayback = ResumeCheck.IsChecked == true;
        s.AutoLoadFolderPlaylist = AutoPlaylistCheck.IsChecked == true;
        s.AudioPitchCorrection = PitchCheck.IsChecked == true;
        s.EnableHoverThumbnail = HoverThumbCheck.IsChecked == true;

        if (SubFontCombo.SelectedItem is ComboBoxItem { Tag: string font })
            s.SubtitleFont = font;
        if (SubEncCombo.SelectedItem is ComboBoxItem { Tag: string enc })
            s.SubtitleEncoding = enc;

        s.KeyBindings = _keyBindings.ExportOverrides();
        SettingsStore.Save(s);
        SettingsApplied?.Invoke();
    }

    // ── Segmented Tabs ──────────────────────────────────────────────────────

    private void OnSelectTab(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tab })
            SelectTab(tab);
    }

    private void SelectTab(string tab)
    {
        CancelShortcutCapture();
        _activeTab = tab;
        PanelGeneral.Visibility = tab == "General" ? Visibility.Visible : Visibility.Collapsed;
        PanelShortcuts.Visibility = tab == "Shortcuts" ? Visibility.Visible : Visibility.Collapsed;
        PanelIntegration.Visibility = tab == "Integration" ? Visibility.Visible : Visibility.Collapsed;
        PanelAbout.Visibility = tab == "About" ? Visibility.Visible : Visibility.Collapsed;

        ApplyTabStyle(TabBtnGeneral, tab == "General");
        ApplyTabStyle(TabBtnShortcuts, tab == "Shortcuts");
        ApplyTabStyle(TabBtnIntegration, tab == "Integration");
        ApplyTabStyle(TabBtnAbout, tab == "About");

        if (tab == "Integration" && IsLoaded)
            RefreshAssociationStatusUi();
    }

    private void ApplyTabStyle(Button btn, bool active)
    {
        btn.Style = (Style)FindResource(active ? "PrimaryButton" : "GhostButton");
        btn.Padding = new Thickness(13, 5, 13, 5);
        btn.MinHeight = 30;
    }

    // ── Theme & Language Instant Switch ─────────────────────────────────────

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        if (ThemeCombo.SelectedItem is ComboBoxItem { Tag: string tag } &&
            Enum.TryParse<ThemePreference>(tag, out var pref))
        {
            App.Settings.Theme = pref;
            ThemeManager.ApplyTheme(pref);
            SettingsStore.Save(App.Settings);
            RefreshIntegrationBadges();
        }
    }

    private void OnLangChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        if (LangCombo.SelectedItem is ComboBoxItem { Tag: string lang })
        {
            App.Settings.Language = lang;
            LocalizationManager.ApplyLanguage(lang);
            SettingsStore.Save(App.Settings);
            BuildShortcutList();
            RefreshIntegrationBadges();
        }
    }

    // ── Customizable Shortcuts Tab ──────────────────────────────────────────

    private void BuildShortcutList()
    {
        ShortcutListPanel.Children.Clear();
        _shortcutButtons.Clear();

        foreach (var group in KeyBindingService.AllDefinitions.GroupBy(d => d.CategoryKey))
        {
            ShortcutListPanel.Children.Add(new TextBlock
            {
                Text = LocalizationManager.Get(group.Key, group.Key),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("BaeAccentFg"),
                Margin = new Thickness(8, 10, 8, 4)
            });

            foreach (var def in group)
            {
                var row = new Grid { Margin = new Thickness(6, 2, 6, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var label = new TextBlock
                {
                    Text = LocalizationManager.Get(def.LabelKey, def.Action.ToString()),
                    VerticalAlignment = VerticalAlignment.Center,
                    FontSize = 12.5,
                    Foreground = (Brush)FindResource("BaeTextPrimary")
                };
                Grid.SetColumn(label, 0);

                var btn = new Button
                {
                    Style = (Style)FindResource("SecondaryButton"),
                    Content = KeyBindingService.FormatForDisplay(_keyBindings.GetGesture(def.Action)),
                    MinWidth = 116,
                    MinHeight = 28,
                    Padding = new Thickness(10, 3, 10, 3),
                    FontSize = 11.5,
                    FontFamily = new FontFamily("Consolas, Segoe UI"),
                    Tag = def.Action
                };
                btn.Click += OnShortcutButtonClick;
                Grid.SetColumn(btn, 1);

                row.Children.Add(label);
                row.Children.Add(btn);
                ShortcutListPanel.Children.Add(row);
                _shortcutButtons[def.Action] = btn;
            }
        }
    }

    private void OnShortcutButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: PlayerAction action } btn) return;
        CancelShortcutCapture();
        _capturingAction = action;
        btn.Style = (Style)FindResource("PrimaryButton");
        btn.Content = LocalizationManager.Get("ShortcutPressKey", "Press key...");
        ShortcutFeedbackText.Visibility = Visibility.Collapsed;
    }

    private void OnDialogPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_capturingAction == null) return;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift)
            return;

        e.Handled = true;
        var target = _capturingAction.Value;

        if (key == Key.Escape)
        {
            CancelShortcutCapture();
            return;
        }

        string newGesture = key == Key.Back
            ? string.Empty
            : MainWindow.BuildGestureString(key, Keyboard.Modifiers);

        var displaced = _keyBindings.SetBinding(target, newGesture);
        _capturingAction = null;

        RefreshAllShortcutButtons();
        SaveGeneralSettings();

        if (displaced.HasValue)
        {
            var displacedDef = KeyBindingService.AllDefinitions.FirstOrDefault(d => d.Action == displaced.Value);
            var displacedLabel = displacedDef != null
                ? LocalizationManager.Get(displacedDef.LabelKey, displaced.Value.ToString())
                : displaced.Value.ToString();
            ShortcutFeedbackText.Text = $"충돌된 기존 단축키 '{displacedLabel}' 할당이 해제되었습니다.";
            ShortcutFeedbackText.Visibility = Visibility.Visible;
        }
        else
        {
            ShortcutFeedbackText.Visibility = Visibility.Collapsed;
        }
    }

    private void CancelShortcutCapture()
    {
        if (_capturingAction == null) return;
        _capturingAction = null;
        RefreshAllShortcutButtons();
    }

    private void RefreshAllShortcutButtons()
    {
        var secondary = (Style)FindResource("SecondaryButton");
        foreach (var (action, btn) in _shortcutButtons)
        {
            btn.Style = secondary;
            btn.Content = KeyBindingService.FormatForDisplay(_keyBindings.GetGesture(action));
        }
    }

    private void OnResetShortcutsClick(object sender, RoutedEventArgs e)
    {
        CancelShortcutCapture();
        _keyBindings.ResetToDefaults();
        RefreshAllShortcutButtons();
        SaveGeneralSettings();
        ShortcutFeedbackText.Text = "팟플레이어 기본 단축키로 복원되었습니다.";
        ShortcutFeedbackText.Visibility = Visibility.Visible;
    }

    // ── Windows Integration Tab ─────────────────────────────────────────────

    private void RefreshIntegrationBadges() => RefreshAssociationStatusUi();

    private IReadOnlyList<ExtensionAssociationStatus> RefreshAssociationStatusUi()
    {
        var statuses = FileAssociationService.GetExtensionStatuses();
        bool ko = LocalizationManager.CurrentLanguage == "ko";
        int total = statuses.Count;
        int effectiveCount = statuses.Count(s => s.IsEffectiveDefaultFPlayer);
        int registeredCount = statuses.Count(s => s.IsRegisteredByFPlayer);

        if (effectiveCount == total && total > 0)
        {
            var successColor = (Color)FindResource("BaeSuccessColor");
            BadgeAssoc.Background = new SolidColorBrush(Color.FromArgb(38, successColor.R, successColor.G, successColor.B));
            BadgeAssocText.Foreground = (Brush)FindResource("BaeSuccess");
            BadgeAssocText.Text = ko ? $"● {effectiveCount}/{total} 연결됨" : $"● {effectiveCount}/{total} linked";
        }
        else if (registeredCount > 0 || effectiveCount > 0)
        {
            var warnColor = (Color)FindResource("BaeWarnColor");
            BadgeAssoc.Background = new SolidColorBrush(Color.FromArgb(32, warnColor.R, warnColor.G, warnColor.B));
            BadgeAssocText.Foreground = (Brush)FindResource("BaeWarn");
            BadgeAssocText.Text = ko ? $"● {effectiveCount}/{total} 연결됨" : $"● {effectiveCount}/{total} linked";
        }
        else
        {
            BadgeAssoc.Background = (Brush)FindResource("BaeSurfaceAlt");
            BadgeAssocText.Foreground = (Brush)FindResource("BaeTextDim");
            BadgeAssocText.Text = LocalizationManager.Get("StatusUnregistered");
        }

        BadgeAssoc.ToolTip = BuildAssociationSummaryTooltip(statuses, ko);
        return statuses;
    }

    private static string BuildAssociationSummaryTooltip(IReadOnlyList<ExtensionAssociationStatus> statuses, bool ko)
    {
        var lines = new List<string>();
        var linked = statuses.Where(s => s.IsEffectiveDefaultFPlayer).Select(s => s.Extension).ToList();
        var locked = statuses.Where(s => s.IsLockedByOtherApp)
            .Select(s => $"{s.Extension} ({FileAssociationService.FormatProgIdDisplayName(s.EffectiveProgId, ko)})")
            .ToList();
        var unassigned = statuses.Where(s => !s.IsEffectiveDefaultFPlayer && !s.IsLockedByOtherApp)
            .Select(s => s.Extension)
            .ToList();

        if (linked.Count > 0)
            lines.Add(ko ? $"FPlayer 연결 ({linked.Count}): {string.Join(", ", linked)}"
                         : $"Linked to FPlayer ({linked.Count}): {string.Join(", ", linked)}");
        if (locked.Count > 0)
            lines.Add(ko ? $"다른 앱 고정 ({locked.Count}): {string.Join(", ", locked)}"
                         : $"Locked to other app ({locked.Count}): {string.Join(", ", locked)}");
        if (unassigned.Count > 0)
            lines.Add(ko ? $"미연결 ({unassigned.Count}): {string.Join(", ", unassigned)}"
                         : $"Unassigned ({unassigned.Count}): {string.Join(", ", unassigned)}");

        return string.Join("\n", lines);
    }

    private void OnConnectAllAssoc(object sender, RoutedEventArgs e)
    {
        try
        {
            var exe = Environment.ProcessPath ?? string.Empty;
            if (string.IsNullOrWhiteSpace(exe)) return;
            FileAssociationService.RegisterAll(exe);
            var statuses = RefreshAssociationStatusUi();
            int total = statuses.Count;
            int linked = statuses.Count(s => s.IsEffectiveDefaultFPlayer);
            int locked = statuses.Count(s => s.IsLockedByOtherApp);
            bool ko = LocalizationManager.CurrentLanguage == "ko";

            if (locked == 0)
            {
                ShowIntegrationFeedback(ko
                    ? $"모든 확장자({total}개)가 FPlayer로 연결되었습니다."
                    : $"All {total} extensions are now linked to FPlayer.");
            }
            else
            {
                FileAssociationService.OpenWindowsDefaultAppsSettings();
                ShowIntegrationFeedback(ko
                    ? $"{total}개 확장자를 등록했습니다(즉시 연결 {linked}개). 다른 앱에 고정된 {locked}개 확장자는 열린 Windows 기본 앱 창에서 FPlayer로 지정해 주세요."
                    : $"Registered all {total} extensions ({linked} linked immediately). Assign the remaining {locked} app-locked extension(s) to FPlayer in Windows Default Apps.");
            }
        }
        catch (Exception ex)
        {
            bool ko = LocalizationManager.CurrentLanguage == "ko";
            ShowIntegrationFeedback(ko ? $"등록 실패: {ex.Message}" : $"Registration failed: {ex.Message}");
        }
    }

    private void OnUnregisterAssoc(object sender, RoutedEventArgs e)
    {
        try
        {
            FileAssociationService.Unregister();
            RefreshAssociationStatusUi();
            bool ko = LocalizationManager.CurrentLanguage == "ko";
            ShowIntegrationFeedback(ko
                ? "FPlayer 확장자 연결이 해제되었습니다."
                : "FPlayer file associations removed.");
        }
        catch (Exception ex)
        {
            bool ko = LocalizationManager.CurrentLanguage == "ko";
            ShowIntegrationFeedback(ko ? $"해제 실패: {ex.Message}" : $"Removal failed: {ex.Message}");
        }
    }

    private void OnOpenDefaultApps(object sender, RoutedEventArgs e) =>
        FileAssociationService.OpenWindowsDefaultAppsSettings();

    private void OnOpenEngineFolder(object sender, RoutedEventArgs e)
    {
        var dir = Path.GetDirectoryName(_loadedEnginePath ?? MpvEngineExtractor.DefaultDllPath)
                  ?? MpvEngineExtractor.DefaultEngineDirectory;
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
    }

    private void ShowIntegrationFeedback(string msg)
    {
        IntegrationFeedbackText.Text = msg;
        IntegrationFeedbackText.Visibility = Visibility.Visible;
    }

    // ── Manual Update & Licenses Tab ────────────────────────────────────────

    private async void OnCheckUpdate(object sender, RoutedEventArgs e)
    {
        BtnCheckUpdate.IsEnabled = false;
        BtnInstallUpdate.Visibility = Visibility.Collapsed;
        UpdateStatusText.Text = "GitHub Releases에서 최신 버전을 확인하는 중...";
        UpdateStatusText.Visibility = Visibility.Visible;

        try
        {
            _latestRelease = await UpdateService.CheckForUpdateAsync();
            if (_latestRelease.IsUpdateAvailable)
            {
                UpdateStatusText.Text = $"새 버전 발견: {_latestRelease.LatestTag} (현재: {UpdateService.GetCurrentVersionString()})";
                if (!string.IsNullOrEmpty(_latestRelease.ExeDownloadUrl))
                    BtnInstallUpdate.Visibility = Visibility.Visible;
            }
            else
            {
                UpdateStatusText.Text = $"현재 최신 버전입니다 ({_latestRelease.LatestTag}).";
            }
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = $"업데이트 확인 실패: {ex.Message}";
        }
        finally
        {
            BtnCheckUpdate.IsEnabled = true;
        }
    }

    private async void OnInstallUpdate(object sender, RoutedEventArgs e)
    {
        if (_latestRelease == null) return;
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || !UpdateService.CanWriteBesideExecutable(exePath))
        {
            UpdateStatusText.Text = "실행 파일 폴더에 쓰기 권한이 없습니다. Releases 페이지에서 직접 받아주세요.";
            return;
        }

        BtnInstallUpdate.IsEnabled = false;
        BtnCheckUpdate.IsEnabled = false;
        UpdateProgressBar.Visibility = Visibility.Visible;
        UpdateProgressBar.Value = 0;
        UpdateStatusText.Text = "다운로드 및 SHA-256 무결성 검증 중...";

        try
        {
            var progress = new Progress<double>(p => UpdateProgressBar.Value = p);
            var staged = await UpdateService.DownloadAndVerifyUpdateAsync(_latestRelease, exePath, progress);
            UpdateStatusText.Text = "검증 완료! 재시작하며 교체합니다...";
            UpdateService.LaunchSelfReplaceScript(exePath, staged);
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = $"업데이트 적용 실패: {ex.Message}";
            BtnInstallUpdate.IsEnabled = true;
            BtnCheckUpdate.IsEnabled = true;
        }
    }

    private void OnOpenReleases(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo(UpdateService.ReleasesWebUrl) { UseShellExecute = true });
    }

    private void LoadLicenseText()
    {
        try
        {
            var asm = Assembly.GetEntryAssembly();
            using var stream = asm?.GetManifestResourceStream("FPlayer.Resources.THIRD-PARTY-LICENSES.md");
            if (stream != null)
            {
                using var sr = new StreamReader(stream);
                LicenseBox.Text = sr.ReadToEnd();
                return;
            }

            var probe = AppContext.BaseDirectory;
            for (int i = 0; i < 6 && !string.IsNullOrEmpty(probe); i++)
            {
                var p = Path.Combine(probe, "THIRD-PARTY-LICENSES.md");
                if (File.Exists(p))
                {
                    LicenseBox.Text = File.ReadAllText(p);
                    return;
                }
                probe = Path.GetDirectoryName(probe);
            }
        }
        catch { }

        LicenseBox.Text = "FPlayer — MIT License\nlibmpv-2.dll — GNU LGPL v2.1+ / v3.0 (dynamically loaded, user-replaceable)";
    }

    private void OnClose(object sender, RoutedEventArgs e)
    {
        SaveGeneralSettings();
        Close();
    }

    private static void SelectComboByTag(ComboBox combo, string tag)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }
}
