using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;

namespace FPlayer.Core.Engine;

/// <summary>
/// Extracts the LGPL libmpv-2.dll to %LocalAppData%\FPlayer\engine\libmpv-2.dll
/// so it is dynamically loaded as an external, user-replaceable shared library (LGPL compliance).
/// If a user replaces libmpv-2.dll with their own build, FPlayer detects the hash mismatch
/// against .managed-sha256 and never overwrites the user's DLL.
/// </summary>
public static class MpvEngineExtractor
{
    public const string DllFileName = "libmpv-2.dll";
    public const string EmbeddedResourceName = "FPlayer.Resources.libmpv-2.dll.gz";

    public static string DefaultEngineDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FPlayer", "engine");

    public static string DefaultDllPath => Path.Combine(DefaultEngineDirectory, DllFileName);

    public static string EnsureEngineAvailable(string? customEnginePath = null, string? targetDirOverride = null)
    {
        // 1. User-specified custom LGPL DLL path
        if (!string.IsNullOrWhiteSpace(customEnginePath) && File.Exists(customEnginePath))
            return Path.GetFullPath(customEnginePath);

        var targetDir = targetDirOverride ?? DefaultEngineDirectory;
        Directory.CreateDirectory(targetDir);
        var targetDll = Path.Combine(targetDir, DllFileName);
        var markerPath = Path.Combine(targetDir, DllFileName + ".managed-sha256");

        // 2. Check if user manually replaced the DLL (never overwrite user-supplied LGPL DLL)
        if (File.Exists(targetDll))
        {
            if (!File.Exists(markerPath))
                return targetDll; // User-placed DLL without managed marker -> keep as-is

            var recordedHash = File.ReadAllText(markerPath).Trim();
            var currentHash = ComputeFileSha256(targetDll);
            if (!currentHash.Equals(recordedHash, StringComparison.OrdinalIgnoreCase))
                return targetDll; // User replaced the DLL -> honor LGPL relinking freedom
        }

        // 3. Extract from embedded gzip resource (SingleFile release)
        var asm = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        using var gzStream = asm.GetManifestResourceStream(EmbeddedResourceName);
        if (gzStream != null)
        {
            // Compare embedded version tag? Extract to temp and compare hash so updates refresh managed DLL cleanly
            var tempPath = Path.Combine(targetDir, $".{DllFileName}.{Guid.NewGuid():N}.tmp");
            try
            {
                using (var gzip = new GZipStream(gzStream, CompressionMode.Decompress))
                using (var dst = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    gzip.CopyTo(dst);
                }

                var newHash = ComputeFileSha256(tempPath);
                if (File.Exists(targetDll) &&
                    File.Exists(markerPath) &&
                    File.ReadAllText(markerPath).Trim().Equals(newHash, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(tempPath);
                    return targetDll;
                }

                try
                {
                    File.Move(tempPath, targetDll, overwrite: true);
                    File.WriteAllText(markerPath, newHash);
                }
                catch (IOException) when (File.Exists(targetDll))
                {
                    // Another FPlayer instance holds the DLL lock; existing managed DLL is usable
                    TryDelete(tempPath);
                }
                return targetDll;
            }
            catch
            {
                TryDelete(tempPath);
                throw;
            }
        }

        // 4. Development workspace fallback: assets/mpv/libmpv-2.dll
        var devDll = FindDevEngineDll();
        if (devDll != null)
        {
            var devHash = ComputeFileSha256(devDll);
            if (!File.Exists(targetDll) ||
                !File.Exists(markerPath) ||
                !File.ReadAllText(markerPath).Trim().Equals(devHash, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    File.Copy(devDll, targetDll, overwrite: true);
                    File.WriteAllText(markerPath, devHash);
                }
                catch (IOException) when (File.Exists(targetDll)) { }
            }
            return targetDll;
        }

        if (File.Exists(targetDll))
            return targetDll;

        throw new FileNotFoundException(
            $"LGPL {DllFileName} not found. Run scripts/fetch_libmpv.ps1 or place {DllFileName} in {targetDir}.",
            targetDll);
    }

    public static string? FindDevEngineDll()
    {
        var probe = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && !string.IsNullOrEmpty(probe); i++)
        {
            var candidate = Path.Combine(probe, "assets", "mpv", DllFileName);
            if (File.Exists(candidate))
                return candidate;
            probe = Path.GetDirectoryName(probe);
        }
        return null;
    }

    public static string ComputeFileSha256(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var hash = SHA256.HashData(fs);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
