using FPlayer.Core.Playback;
using Xunit;

namespace FPlayer.Tests;

public class PlaylistAndResumeTests
{
    [Fact]
    public void NaturalSortOrdersEpisodesCorrectly()
    {
        var names = new[] { "ep10.mkv", "ep2.mkv", "ep1.mkv", "ep20.mkv" };
        Array.Sort(names, NaturalStringComparer.Instance);
        Assert.Equal(["ep1.mkv", "ep2.mkv", "ep10.mkv", "ep20.mkv"], names);
    }

    [Fact]
    public void AutoLoadsFolderAndNavigates()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), "fplayer_pl_test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmpDir);
        try
        {
            var f1 = Path.Combine(tmpDir, "ep1.mp4");
            var f2 = Path.Combine(tmpDir, "ep2.mp4");
            var f10 = Path.Combine(tmpDir, "ep10.mp4");
            File.WriteAllBytes(f1, []);
            File.WriteAllBytes(f2, []);
            File.WriteAllBytes(f10, []);
            File.WriteAllText(Path.Combine(tmpDir, "notes.txt"), "ignore");

            var pl = new PlaylistService();
            pl.LoadFromFile(f2, autoLoadFolder: true);

            Assert.Equal(3, pl.Items.Count);
            Assert.Equal(1, pl.CurrentIndex);
            Assert.Equal("ep2.mp4", pl.CurrentItem!.FileName);
            Assert.Equal("ep10.mp4", pl.MoveNext()!.FileName);
            Assert.Null(pl.MoveNext());
            Assert.Equal("ep2.mp4", pl.MovePrevious()!.FileName);
            Assert.Equal("ep1.mp4", pl.MovePrevious()!.FileName);

            // Repeat All wraps around
            pl.RepeatMode = RepeatMode.All;
            Assert.Equal("ep10.mp4", pl.MovePrevious()!.FileName);
            Assert.Equal("ep1.mp4", pl.MoveNext()!.FileName);

            // Repeat One stays on current during auto-advance
            pl.RepeatMode = RepeatMode.One;
            Assert.Equal("ep1.mp4", pl.MoveNext(isAutoAdvance: true)!.FileName);

            // Remove item keeps index valid
            Assert.True(pl.RemoveAt(0));
            Assert.Equal(2, pl.Items.Count);
            Assert.Equal(0, pl.CurrentIndex);
            Assert.Equal("ep2.mp4", pl.CurrentItem!.FileName);
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Fact]
    public void LoadFromFolderLoadsPlayableFilesSortedNaturally()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), "fplayer_folder_test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmpDir);
        try
        {
            File.WriteAllBytes(Path.Combine(tmpDir, "track10.mp3"), []);
            File.WriteAllBytes(Path.Combine(tmpDir, "track2.mp3"), []);
            File.WriteAllText(Path.Combine(tmpDir, "readme.txt"), "skip");

            var pl = new PlaylistService();
            var first = pl.LoadFromFolder(tmpDir);

            Assert.NotNull(first);
            Assert.Equal("track2.mp3", first!.FileName);
            Assert.Equal(2, pl.Items.Count);
            Assert.Equal("track10.mp3", pl.MoveNext()!.FileName);
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Fact]
    public void ResumeStoreSavesAndClearsNearCompletion()
    {
        var tmpFile = Path.Combine(Path.GetTempPath(), $"fplayer_resume_{Guid.NewGuid():N}.json");
        try
        {
            var store = new ResumeStore(tmpFile);
            var media = @"C:\Videos\movie.mkv";

            store.SavePosition(media, 125.5, 600.0);
            Assert.Equal(125.5, store.GetResumePosition(media));

            // Reload from disk
            var reloaded = new ResumeStore(tmpFile);
            Assert.Equal(125.5, reloaded.GetResumePosition(media));

            // >= 95% clears resume position
            reloaded.SavePosition(media, 580.0, 600.0);
            Assert.Null(reloaded.GetResumePosition(media));
        }
        finally
        {
            if (File.Exists(tmpFile)) File.Delete(tmpFile);
        }
    }
}
