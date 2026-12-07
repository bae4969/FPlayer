using FPlayer.Core.Integration;
using Xunit;

namespace FPlayer.Tests;

public sealed class FileAssociationTests
{
    [Theory]
    [InlineData(".mp4", "FPlayer.Media.mp4", "FPlayer MP4 Video")]
    [InlineData(".mkv", "FPlayer.Media.mkv", "FPlayer MKV Video")]
    [InlineData("mp3", "FPlayer.Media.mp3", "FPlayer MP3 Audio")]
    [InlineData(".flac", "FPlayer.Media.flac", "FPlayer FLAC Audio")]
    public void PerExtension_ProgId_And_FriendlyName_AreDistinct(string ext, string expectedProgId, string expectedName)
    {
        Assert.Equal(expectedProgId, FileAssociationService.GetProgIdForExtension(ext));
        Assert.Equal(expectedName, FileAssociationService.GetFriendlyTypeName(ext));
    }

    [Fact]
    public void EveryDefaultExtension_HasMatchingIcoAsset()
    {
        var probe = AppContext.BaseDirectory;
        string? repoRoot = null;
        for (int i = 0; i < 8 && !string.IsNullOrEmpty(probe); i++)
        {
            if (Directory.Exists(Path.Combine(probe, "assets", "icons", "ext")))
            {
                repoRoot = probe;
                break;
            }
            probe = Path.GetDirectoryName(probe);
        }

        Assert.NotNull(repoRoot);
        foreach (var ext in FileAssociationService.DefaultExtensions)
        {
            var ico = Path.Combine(repoRoot!, "assets", "icons", "ext", ext.TrimStart('.') + ".ico");
            Assert.True(File.Exists(ico), $"Missing icon file for {ext}: {ico}");
        }
    }

    [Fact]
    public void EvaluateExtensionStatus_DetectsUserChoiceLatestLockByOtherApp()
    {
        var status = FileAssociationService.EvaluateExtensionStatus(
            ".mp4",
            isRegisteredByFPlayer: true,
            userChoiceLatestProgId: "PotPlayerMini64.mp4",
            userChoiceProgId: "PotPlayerMini64.mp4",
            hkcuClassDefaultProgId: "FPlayer.Media.mp4");

        Assert.Equal(".mp4", status.Extension);
        Assert.True(status.IsRegisteredByFPlayer);
        Assert.False(status.IsEffectiveDefaultFPlayer);
        Assert.True(status.IsLockedByOtherApp);
        Assert.Equal("PotPlayerMini64.mp4", status.EffectiveProgId);
    }

    [Fact]
    public void EvaluateExtensionStatus_DetectsFPlayerDefaultViaUserChoiceLatest()
    {
        var status = FileAssociationService.EvaluateExtensionStatus(
            "MKV",
            isRegisteredByFPlayer: true,
            userChoiceLatestProgId: "FPlayer.Media.mkv",
            userChoiceProgId: null,
            hkcuClassDefaultProgId: "FPlayer.Media.mkv");

        Assert.Equal(".mkv", status.Extension);
        Assert.True(status.IsEffectiveDefaultFPlayer);
        Assert.False(status.IsLockedByOtherApp);
        Assert.Equal("FPlayer.Media.mkv", status.EffectiveProgId);
    }

    [Fact]
    public void EvaluateExtensionStatus_FallsBackToHkcuClassWhenNoUserChoice()
    {
        var status = FileAssociationService.EvaluateExtensionStatus(
            ".opus",
            isRegisteredByFPlayer: true,
            userChoiceLatestProgId: null,
            userChoiceProgId: null,
            hkcuClassDefaultProgId: "FPlayer.Media.opus");

        Assert.True(status.IsEffectiveDefaultFPlayer);
        Assert.False(status.IsLockedByOtherApp);
        Assert.Equal("FPlayer.Media.opus", status.EffectiveProgId);
    }

    [Fact]
    public void EvaluateExtensionStatus_UnassignedWhenAllNull()
    {
        var status = FileAssociationService.EvaluateExtensionStatus(
            ".flac",
            isRegisteredByFPlayer: false,
            userChoiceLatestProgId: null,
            userChoiceProgId: null,
            hkcuClassDefaultProgId: null);

        Assert.False(status.IsRegisteredByFPlayer);
        Assert.False(status.IsEffectiveDefaultFPlayer);
        Assert.False(status.IsLockedByOtherApp);
        Assert.Null(status.EffectiveProgId);
    }

    [Theory]
    [InlineData("FPlayer.Media.mp4", true, "FPlayer")]
    [InlineData(@"Applications\FPlayer.exe", false, "FPlayer")]
    [InlineData("PotPlayerMini64.mp4", true, "팟플레이어")]
    [InlineData("PotPlayerMini64.mp4", false, "PotPlayer")]
    [InlineData("WMP11.AssocFile.MP4", true, "Windows 미디어 플레이어")]
    [InlineData("WMP11.AssocFile.MP4", false, "Windows Media Player")]
    [InlineData("AppX6eg8h5sxqq90pv53845wmnbewywdqq5h", true, "Windows 기본 앱")]
    [InlineData("AppX6eg8h5sxqq90pv53845wmnbewywdqq5h", false, "Windows App")]
    [InlineData("VLC.mp4", true, "VLC")]
    [InlineData("mplayerc64.mkv", true, "MPC-HC")]
    [InlineData(null, true, "미연결")]
    [InlineData(null, false, "Unassigned")]
    public void FormatProgIdDisplayName_ReturnsFriendlyName(string? progId, bool ko, string expected)
    {
        Assert.Equal(expected, FileAssociationService.FormatProgIdDisplayName(progId, ko));
    }
}
