using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using FPlayer.Core.Playback;
using Microsoft.Win32;

namespace FPlayer.Core.Integration;

/// <summary>
/// Registers FPlayer media file associations under HKCU\Software\Classes (no UAC required),
/// with distinct ProgIDs and extension-specific colored .ico icons.
/// </summary>
public static class FileAssociationService
{
    public const string ProgIdPrefix = "FPlayer.Media";
    public static readonly string[] DefaultExtensions = MediaFormats.AssociationExtensions;

    public static string IconsDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FPlayer", "icons");

    public static string GetProgIdForExtension(string ext)
    {
        var clean = ext.Trim().TrimStart('.').ToLowerInvariant();
        return $"{ProgIdPrefix}.{clean}";
    }

    public static string GetFriendlyTypeName(string ext)
    {
        var upper = ext.Trim().TrimStart('.').ToUpperInvariant();
        var kind = MediaFormats.IsAudio(ext.StartsWith('.') ? ext : "." + ext) ? "Audio" : "Video";
        return $"FPlayer {upper} {kind}";
    }

    public static void Register(string exePath, IEnumerable<string>? extensions = null)
    {
        var exts = (extensions ?? DefaultExtensions).ToList();
        var fullExe = Path.GetFullPath(exePath);

        ExtractAllExtensionIcons();

        using (var appKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\FPlayer.exe\shell\open\command"))
            appKey.SetValue(null, $"\"{fullExe}\" \"%1\"");

        using var regApps = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications");
        regApps.SetValue("FPlayer", @"Software\FPlayer\Capabilities");

        using var capKey = Registry.CurrentUser.CreateSubKey(@"Software\FPlayer\Capabilities");
        capKey.SetValue("ApplicationName", "FPlayer");
        capKey.SetValue("ApplicationDescription", "Clean, ad-free portable media player");
        using var assocKey = capKey.CreateSubKey("FileAssociations");

        foreach (var rawExt in exts)
        {
            var ext = rawExt.StartsWith('.') ? rawExt.ToLowerInvariant() : "." + rawExt.ToLowerInvariant();
            var progId = GetProgIdForExtension(ext);
            var iconValue = ResolveIconValueForExtension(ext, fullExe);

            using (var progKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{progId}"))
            {
                progKey.SetValue(null, GetFriendlyTypeName(ext));
                using var iconKey = progKey.CreateSubKey("DefaultIcon");
                iconKey.SetValue(null, iconValue);
                using var cmdKey = progKey.CreateSubKey(@"shell\open\command");
                cmdKey.SetValue(null, $"\"{fullExe}\" \"%1\"");
            }

            assocKey.SetValue(ext, progId);

            using var extKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ext}");
            extKey.SetValue(null, progId);

            using var openWith = extKey.CreateSubKey("OpenWithProgids");
            openWith.SetValue(progId, string.Empty, RegistryValueKind.String);
        }

        NotifyShellAssocChanged();
    }

    public static void Unregister()
    {
        foreach (var ext in DefaultExtensions)
        {
            var progId = GetProgIdForExtension(ext);
            try
            {
                using var extKey = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ext}", writable: true);
                if (extKey != null)
                {
                    var current = extKey.GetValue(null) as string;
                    if (!string.IsNullOrEmpty(current) &&
                        current.StartsWith(ProgIdPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        extKey.DeleteValue(string.Empty, throwOnMissingValue: false);
                    }

                    using var ow = extKey.OpenSubKey("OpenWithProgids", writable: true);
                    ow?.DeleteValue(progId, throwOnMissingValue: false);
                }
            }
            catch { }

            TryDeleteSubKeyTree($@"Software\Classes\{progId}");
        }

        TryDeleteSubKeyTree(@"Software\Classes\Applications\FPlayer.exe");
        TryDeleteSubKeyTree(@"Software\FPlayer");

        try
        {
            using var regApps = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", writable: true);
            regApps?.DeleteValue("FPlayer", throwOnMissingValue: false);
        }
        catch { }

        try
        {
            if (Directory.Exists(IconsDirectory))
                Directory.Delete(IconsDirectory, recursive: true);
        }
        catch { }

        NotifyShellAssocChanged();
    }

    public static bool IsRegistered()
    {
        using var mp4 = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{GetProgIdForExtension(".mp4")}");
        return mp4 != null;
    }

    public static void SyncIfRegistered(string exePath)
    {
        try
        {
            if (IsRegistered())
                Register(exePath);
        }
        catch { }
    }

    public static void OpenWindowsDefaultAppsSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=FPlayer") { UseShellExecute = true });
        }
        catch
        {
            Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true });
        }
    }

    private static string ResolveIconValueForExtension(string ext, string fallbackExePath)
    {
        var clean = ext.TrimStart('.').ToLowerInvariant();
        var icoPath = Path.Combine(IconsDirectory, $"{clean}.ico");
        return File.Exists(icoPath) ? $"\"{icoPath}\",0" : $"\"{fallbackExePath}\",0";
    }

    private static void ExtractAllExtensionIcons()
    {
        var dir = IconsDirectory;
        Directory.CreateDirectory(dir);
        var asm = Assembly.GetEntryAssembly();

        foreach (var rawExt in DefaultExtensions)
        {
            var clean = rawExt.TrimStart('.').ToLowerInvariant();
            var fileName = $"{clean}.ico";
            var dest = Path.Combine(dir, fileName);

            using var stream = asm?.GetManifestResourceStream($"FPlayer.Resources.Icons.{fileName}");
            if (stream != null)
            {
                using var fs = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None);
                stream.CopyTo(fs);
                continue;
            }

            var devIco = FindDevExtensionIcon(fileName);
            if (devIco != null)
                File.Copy(devIco, dest, overwrite: true);
        }
    }

    private static string? FindDevExtensionIcon(string fileName)
    {
        var probe = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && !string.IsNullOrEmpty(probe); i++)
        {
            var candidate = Path.Combine(probe, "assets", "icons", "ext", fileName);
            if (File.Exists(candidate))
                return candidate;
            probe = Path.GetDirectoryName(probe);
        }
        return null;
    }

    private static void TryDeleteSubKeyTree(string subKey)
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false); } catch { }
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    public static void NotifyShellAssocChanged()
    {
        const uint SHCNE_ASSOCCHANGED = 0x08000000;
        const uint SHCNF_IDLIST = 0x0000;
        SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
    }
}
