using System.Text.Json;
using System.Text.Json.Serialization;

namespace FPlayer.Core.Config;

/// <summary>
/// Portable JSON settings store: prefers FPlayer.json next to executable,
/// falling back to %AppData%\FPlayer\FPlayer.json when exe directory is read-only.
/// </summary>
public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string ResolveSettingsPath(string? baseDirOverride = null)
    {
        var baseDir = baseDirOverride ?? ResolveExecutableDirectory();
        var portablePath = Path.Combine(baseDir, "FPlayer.json");

        if (File.Exists(portablePath) && CanWriteDirectory(baseDir))
            return portablePath;

        if (CanWriteDirectory(baseDir))
            return portablePath;

        var appDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "FPlayer");
        Directory.CreateDirectory(appDataDir);
        return Path.Combine(appDataDir, "FPlayer.json");
    }

    public static string ResolveSiblingPath(string fileName, string? baseDirOverride = null)
    {
        var settingsPath = ResolveSettingsPath(baseDirOverride);
        var dir = Path.GetDirectoryName(settingsPath) ?? AppContext.BaseDirectory;
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, fileName);
    }

    public static AppSettings Load(string? pathOverride = null)
    {
        var path = pathOverride ?? ResolveSettingsPath();
        try
        {
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded != null)
                {
                    loaded.KeyBindings ??= new(StringComparer.OrdinalIgnoreCase);
                    return loaded;
                }
            }
        }
        catch { /* Corrupted JSON -> fall back to clean defaults */ }

        return new AppSettings();
    }

    public static void Save(AppSettings settings, string? pathOverride = null)
    {
        var path = pathOverride ?? ResolveSettingsPath();
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tempPath = path + ".tmp";
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, path, overwrite: true);
    }

    private static string ResolveExecutableDirectory()
    {
        var exePath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(exePath))
        {
            var fileName = Path.GetFileName(exePath);
            if (!fileName.Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase) &&
                !fileName.StartsWith("testhost", StringComparison.OrdinalIgnoreCase))
            {
                var dir = Path.GetDirectoryName(exePath);
                if (!string.IsNullOrEmpty(dir))
                    return dir;
            }
        }
        return AppContext.BaseDirectory;
    }

    private static bool CanWriteDirectory(string dir)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return false;
            var probe = Path.Combine(dir, $".fplayer_probe_{Guid.NewGuid():N}.tmp");
            using (File.Create(probe)) { }
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
