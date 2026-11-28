using FPlayer.Core.Config;
using FPlayer.Core.Engine;
using FPlayer.Core.Update;
using Xunit;

namespace FPlayer.Tests;

public class SettingsAndUpdateTests
{
    [Fact]
    public void SettingsStoreRoundTripsPortableJson()
    {
        var tmpPath = Path.Combine(Path.GetTempPath(), $"fplayer_cfg_{Guid.NewGuid():N}.json");
        try
        {
            var settings = new AppSettings
            {
                Theme = ThemePreference.Light,
                Language = "en",
                Volume = 65,
                SubtitleFontSize = 52,
                WindowMaximized = true
            };
            settings.KeyBindings["PlayPause"] = "K";

            SettingsStore.Save(settings, tmpPath);
            var loaded = SettingsStore.Load(tmpPath);

            Assert.Equal(ThemePreference.Light, loaded.Theme);
            Assert.Equal("en", loaded.Language);
            Assert.Equal(65, loaded.Volume);
            Assert.Equal(52, loaded.SubtitleFontSize);
            Assert.True(loaded.WindowMaximized);
            Assert.Equal("K", loaded.KeyBindings["PlayPause"]);
        }
        finally
        {
            if (File.Exists(tmpPath)) File.Delete(tmpPath);
        }
    }

    [Fact]
    public void EngineExtractorPreservesUserReplacedDllForLgplCompliance()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), "fplayer_eng_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmpDir);
        try
        {
            var dllPath = Path.Combine(tmpDir, MpvEngineExtractor.DllFileName);
            var markerPath = Path.Combine(tmpDir, MpvEngineExtractor.DllFileName + ".managed-sha256");

            // Simulate user replacing libmpv-2.dll with custom build
            File.WriteAllText(dllPath, "USER-CUSTOM-LGPL-BUILD");
            File.WriteAllText(markerPath, "0000000000000000000000000000000000000000000000000000000000000000");

            var resolved = MpvEngineExtractor.EnsureEngineAvailable(targetDirOverride: tmpDir);
            Assert.Equal(dllPath, resolved);
            Assert.Equal("USER-CUSTOM-LGPL-BUILD", File.ReadAllText(dllPath));
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Fact]
    public void UpdateServiceParsesDateTagsAndComparesSha256()
    {
        var v = UpdateService.ParseSemVer("v2026.11.29-a1b2c3d");
        Assert.Equal(new Version(2026, 11, 29), v);

        var hash = new string('a', 64);
        var otherHash = new string('b', 64);

        Assert.False(UpdateService.EvaluateUpdateAvailable(v, v, hash, hash));
        Assert.True(UpdateService.EvaluateUpdateAvailable(v, v, hash, otherHash));
        Assert.True(UpdateService.EvaluateUpdateAvailable(new Version(1, 0, 0), v, null, null));

        var parsed = UpdateService.ParseSha256ForFile($"{hash}  FPlayer.exe\n", "FPlayer.exe");
        Assert.Equal(hash, parsed);
    }
}
