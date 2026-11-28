using FPlayer.Core.Engine;
using Xunit;

namespace FPlayer.Tests;

public class MpvEngineSmokeTests
{
    [Fact]
    public unsafe void LoadsLgplLibmpvAndInitializesHandle()
    {
        var devDll = MpvEngineExtractor.FindDevEngineDll();
        if (devDll == null)
            return; // CI unit-test-only environment without engine binary

        var mpv = MpvNative.Load(devDll);
        ulong apiVer = mpv.ClientApiVersion();
        uint major = (uint)(apiVer >> 16);
        Assert.True(major >= 2, $"Expected libmpv API major >= 2, got {major}");

        IntPtr ctx = mpv.Create();
        Assert.NotEqual(IntPtr.Zero, ctx);
        try
        {
            mpv.SetOptionStr(ctx, "vo", "null");
            mpv.SetOptionStr(ctx, "ao", "null");
            int err = mpv.Initialize(ctx);
            Assert.Equal(0, err);

            var mpvVersion = mpv.GetPropertyStr(ctx, "mpv-version");
            Assert.False(string.IsNullOrWhiteSpace(mpvVersion));
        }
        finally
        {
            mpv.TerminateDestroy(ctx);
        }
    }
}
