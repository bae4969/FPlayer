using FPlayer.Core.Config;
using Xunit;

namespace FPlayer.Tests;

public class KeyBindingServiceTests
{
    [Fact]
    public void ResolvesPotPlayerDefaultsAndHandlesCustomConflict()
    {
        var svc = new KeyBindingService();

        Assert.True(svc.TryResolveAction("Space", out var act));
        Assert.Equal(PlayerAction.PlayPause, act);

        Assert.True(svc.TryResolveAction("Return", out var fs));
        Assert.Equal(PlayerAction.ToggleFullscreen, fs);

        Assert.True(svc.TryResolveAction("Shift+Right", out var seek30));
        Assert.Equal(PlayerAction.SeekForward30, seek30);

        // Rebind PlayPause to "K" (no conflict)
        var displaced = svc.SetBinding(PlayerAction.PlayPause, "K");
        Assert.Null(displaced);
        Assert.True(svc.TryResolveAction("K", out var kAct));
        Assert.Equal(PlayerAction.PlayPause, kAct);

        // Rebind Mute to "K" (conflicts with PlayPause -> displaces PlayPause)
        var displaced2 = svc.SetBinding(PlayerAction.Mute, "K");
        Assert.Equal(PlayerAction.PlayPause, displaced2);
        Assert.Equal(string.Empty, svc.GetGesture(PlayerAction.PlayPause));

        var exported = svc.ExportOverrides();
        Assert.Equal("K", exported[nameof(PlayerAction.Mute)]);
        Assert.Equal(string.Empty, exported[nameof(PlayerAction.PlayPause)]);

        svc.ResetToDefaults();
        Assert.Equal("Space", svc.GetGesture(PlayerAction.PlayPause));
        Assert.Empty(svc.ExportOverrides());
    }

    [Fact]
    public void FormatsGesturesForUiDisplay()
    {
        Assert.Equal("Enter", KeyBindingService.FormatForDisplay("Return"));
        Assert.Equal("Shift + →", KeyBindingService.FormatForDisplay("Shift+Right"));
        Assert.Equal("[", KeyBindingService.FormatForDisplay("OemOpenBrackets"));
        Assert.Equal("Ctrl + 1", KeyBindingService.FormatForDisplay("Ctrl+D1"));
    }
}
