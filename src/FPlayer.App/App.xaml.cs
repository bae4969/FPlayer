using System.Windows;
using FPlayer.App.Services;
using FPlayer.App.Views;
using FPlayer.Core.Config;
using FPlayer.Core.Integration;

namespace FPlayer.App;

public partial class App : Application
{
    public static AppSettings Settings { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(
                $"예기치 않은 오류가 발생했습니다:\n{args.Exception.Message}",
                "FPlayer",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };

        Settings = SettingsStore.Load();
        ThemeManager.ApplyTheme(Settings.Theme);
        LocalizationManager.ApplyLanguage(Settings.Language);

        // Keep file-association paths synced if user moved the portable exe
        var exePath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(exePath) && exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            FileAssociationService.SyncIfRegistered(exePath);

        string? initialFile = e.Args.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a) && !a.StartsWith('-'));
        var mainWindow = new MainWindow(initialFile);
        MainWindow = mainWindow;
        mainWindow.Show();
    }
}
