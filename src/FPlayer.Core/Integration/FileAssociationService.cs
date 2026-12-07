using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using FPlayer.Core.Playback;
using Microsoft.Win32;

namespace FPlayer.Core.Integration;

public sealed record ExtensionAssociationStatus(
    string Extension,
    bool IsRegisteredByFPlayer,
    bool IsEffectiveDefaultFPlayer,
    bool IsLockedByOtherApp,
    string? EffectiveProgId);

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

    public static string NormalizeExtension(string ext)
    {
        var trimmed = ext.Trim().ToLowerInvariant();
        return trimmed.StartsWith('.') ? trimmed : "." + trimmed;
    }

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

    private static bool IsFPlayerProgId(string progId) =>
        progId.StartsWith(ProgIdPrefix, StringComparison.OrdinalIgnoreCase) ||
        progId.Equals(@"Applications\FPlayer.exe", StringComparison.OrdinalIgnoreCase);

    public static ExtensionAssociationStatus EvaluateExtensionStatus(
        string ext,
        bool isRegisteredByFPlayer,
        string? userChoiceLatestProgId,
        string? userChoiceProgId,
        string? hkcuClassDefaultProgId)
    {
        var normalized = NormalizeExtension(ext);
        var userChoice = !string.IsNullOrWhiteSpace(userChoiceLatestProgId)
            ? userChoiceLatestProgId.Trim()
            : (!string.IsNullOrWhiteSpace(userChoiceProgId) ? userChoiceProgId.Trim() : null);

        if (userChoice != null)
        {
            bool isFPlayer = IsFPlayerProgId(userChoice);
            return new ExtensionAssociationStatus(
                normalized,
                isRegisteredByFPlayer,
                IsEffectiveDefaultFPlayer: isFPlayer,
                IsLockedByOtherApp: !isFPlayer,
                EffectiveProgId: userChoice);
        }

        var hkcuProgId = string.IsNullOrWhiteSpace(hkcuClassDefaultProgId) ? null : hkcuClassDefaultProgId.Trim();
        bool isHkcuFPlayer = hkcuProgId != null && IsFPlayerProgId(hkcuProgId);
        return new ExtensionAssociationStatus(
            normalized,
            isRegisteredByFPlayer,
            IsEffectiveDefaultFPlayer: isHkcuFPlayer,
            IsLockedByOtherApp: false,
            EffectiveProgId: hkcuProgId);
    }

    public static string FormatProgIdDisplayName(string? progId, bool korean)
    {
        if (string.IsNullOrWhiteSpace(progId))
            return korean ? "미연결" : "Unassigned";

        var p = progId.Trim();
        if (IsFPlayerProgId(p))
            return "FPlayer";
        if (p.StartsWith("WMP11", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("WindowsMediaPlayer", StringComparison.OrdinalIgnoreCase))
            return korean ? "Windows 미디어 플레이어" : "Windows Media Player";
        if (p.StartsWith("AppX", StringComparison.OrdinalIgnoreCase))
            return korean ? "Windows 기본 앱" : "Windows App";
        if (p.StartsWith("PotPlayer", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("DaumPotPlayer", StringComparison.OrdinalIgnoreCase))
            return korean ? "팟플레이어" : "PotPlayer";
        if (p.StartsWith("VLC", StringComparison.OrdinalIgnoreCase))
            return "VLC";
        if (p.StartsWith("MPC-BE", StringComparison.OrdinalIgnoreCase))
            return "MPC-BE";
        if (p.StartsWith("MPC-HC", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("mplayerc", StringComparison.OrdinalIgnoreCase))
            return "MPC-HC";
        if (p.StartsWith("KMPlayer", StringComparison.OrdinalIgnoreCase))
            return "KMPlayer";
        if (p.StartsWith("GOMPlayer", StringComparison.OrdinalIgnoreCase))
            return "GOM Player";
        if (p.StartsWith("mpv", StringComparison.OrdinalIgnoreCase))
            return "mpv";
        if (p.StartsWith("foobar2000", StringComparison.OrdinalIgnoreCase))
            return "foobar2000";
        if (p.StartsWith("AIMP", StringComparison.OrdinalIgnoreCase))
            return "AIMP";

        var dot = p.IndexOf('.');
        return dot > 0 ? p[..dot] : p;
    }

    public static IReadOnlyList<ExtensionAssociationStatus> GetExtensionStatuses(IEnumerable<string>? extensions = null)
    {
        var registeredSet = GetRegisteredExtensions();
        var list = new List<ExtensionAssociationStatus>();

        foreach (var rawExt in extensions ?? DefaultExtensions)
        {
            var ext = NormalizeExtension(rawExt);
            var progId = GetProgIdForExtension(ext);
            bool isReg = registeredSet.Contains(ext);
            if (!isReg)
            {
                using var progKey = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{progId}");
                isReg = progKey != null;
            }

            string? ucl = ReadUserChoiceLatestProgId(ext);
            string? uc = ReadUserChoiceProgId(ext);
            string? hkcuCls = ReadHkcuClassDefaultProgId(ext);

            list.Add(EvaluateExtensionStatus(ext, isReg, ucl, uc, hkcuCls));
        }

        return list;
    }

    public static HashSet<string> GetRegisteredExtensions()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var assocKey = Registry.CurrentUser.OpenSubKey(@"Software\FPlayer\Capabilities\FileAssociations");
            if (assocKey != null)
            {
                foreach (var name in assocKey.GetValueNames())
                {
                    if (!string.IsNullOrWhiteSpace(name))
                        result.Add(NormalizeExtension(name));
                }
            }
        }
        catch { }

        if (result.Count == 0)
        {
            foreach (var ext in DefaultExtensions)
            {
                using var progKey = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{GetProgIdForExtension(ext)}");
                if (progKey != null)
                    result.Add(ext);
            }
        }

        return result;
    }

    public static void RegisterAll(string exePath) => Register(exePath, DefaultExtensions);

    public static void ApplySelection(string exePath, IEnumerable<string> selectedExtensions)
    {
        var selected = selectedExtensions
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Select(NormalizeExtension)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (selected.Count == 0)
        {
            Unregister();
            return;
        }

        var selectedSet = new HashSet<string>(selected, StringComparer.OrdinalIgnoreCase);
        foreach (var ext in DefaultExtensions)
        {
            if (!selectedSet.Contains(ext))
                UnregisterSingleExtension(ext);
        }

        Register(exePath, selected);
    }

    public static void Register(string exePath, IEnumerable<string>? extensions = null)
    {
        var exts = (extensions ?? DefaultExtensions)
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Select(NormalizeExtension)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (exts.Count == 0)
        {
            Unregister();
            return;
        }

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

        var extSet = new HashSet<string>(exts, StringComparer.OrdinalIgnoreCase);
        foreach (var existingName in assocKey.GetValueNames())
        {
            if (!extSet.Contains(NormalizeExtension(existingName)))
                assocKey.DeleteValue(existingName, throwOnMissingValue: false);
        }

        TryDeleteSubKeyTree($@"Software\Classes\{ProgIdPrefix}");

        foreach (var ext in exts)
        {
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
            openWith.DeleteValue(ProgIdPrefix, throwOnMissingValue: false);
            openWith.SetValue(progId, string.Empty, RegistryValueKind.String);
        }

        NotifyShellAssocChanged();
    }

    public static void Unregister()
    {
        foreach (var ext in DefaultExtensions)
            UnregisterSingleExtension(ext);

        TryDeleteSubKeyTree($@"Software\Classes\{ProgIdPrefix}");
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

    private static void UnregisterSingleExtension(string ext)
    {
        var normalized = NormalizeExtension(ext);
        var progId = GetProgIdForExtension(normalized);
        try
        {
            using var extKey = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{normalized}", writable: true);
            if (extKey != null)
            {
                var current = extKey.GetValue(null) as string;
                if (!string.IsNullOrEmpty(current) &&
                    current.StartsWith(ProgIdPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    extKey.DeleteValue(string.Empty, throwOnMissingValue: false);
                }

                using var ow = extKey.OpenSubKey("OpenWithProgids", writable: true);
                ow?.DeleteValue(ProgIdPrefix, throwOnMissingValue: false);
                ow?.DeleteValue(progId, throwOnMissingValue: false);
            }
        }
        catch { }

        try
        {
            using var assocKey = Registry.CurrentUser.OpenSubKey(@"Software\FPlayer\Capabilities\FileAssociations", writable: true);
            assocKey?.DeleteValue(normalized, throwOnMissingValue: false);
        }
        catch { }

        TryDeleteSubKeyTree($@"Software\Classes\{progId}");
    }

    public static bool IsRegistered()
    {
        if (GetRegisteredExtensions().Count > 0) return true;
        using var legacy = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ProgIdPrefix}");
        return legacy != null;
    }

    public static void SyncIfRegistered(string exePath)
    {
        try
        {
            if (!IsRegistered()) return;
            var registered = GetRegisteredExtensions();
            Register(exePath, registered.Count > 0 ? registered : DefaultExtensions);
        }
        catch { }
    }

    private static string? ReadUserChoiceLatestProgId(string ext)
    {
        try
        {
            using var subKey = Registry.CurrentUser.OpenSubKey(
                $@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\{ext}\UserChoiceLatest\ProgId");
            if (subKey?.GetValue("ProgId") is string s && !string.IsNullOrWhiteSpace(s))
                return s;

            using var parentKey = Registry.CurrentUser.OpenSubKey(
                $@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\{ext}\UserChoiceLatest");
            if (parentKey?.GetValue("ProgId") is string ps && !string.IsNullOrWhiteSpace(ps))
                return ps;
        }
        catch { }
        return null;
    }

    private static string? ReadUserChoiceProgId(string ext)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                $@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\{ext}\UserChoice");
            if (key?.GetValue("ProgId") is string s && !string.IsNullOrWhiteSpace(s))
                return s;
        }
        catch { }
        return null;
    }

    private static string? ReadHkcuClassDefaultProgId(string ext)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ext}");
            if (key?.GetValue(null) is string s && !string.IsNullOrWhiteSpace(s))
                return s;
        }
        catch { }
        return null;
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
