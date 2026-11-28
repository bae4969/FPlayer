using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;

namespace FPlayer.Core.Engine;

/// <summary>
/// Generates seek-bar hover preview thumbnails using an isolated lightweight libmpv instance
/// attached to a hidden offscreen Win32 window so main playback is never interrupted.
/// Uses keyframe-fast seeking and a bounded LRU cache.
/// </summary>
public sealed unsafe class ThumbnailGenerator : IDisposable
{
    private const int ThumbWidth = 224;
    private const int ThumbHeight = 126;
    private const int MaxCacheEntries = 64;

    private readonly MpvNative _mpv;
    private readonly BlockingCollection<(string FilePath, int BucketSecond, TaskCompletionSource<RawFrameData?> Tcs)> _queue = new();
    private readonly Dictionary<string, RawFrameData> _cache = new();
    private readonly LinkedList<string> _lruOrder = new();
    private readonly Thread _worker;

    private IntPtr _ctx;
    private IntPtr _hiddenHwnd;
    private string? _loadedFile;
    private volatile bool _disposed;

    public ThumbnailGenerator(string? customEnginePath = null)
    {
        _mpv = MpvNative.Load(customEnginePath);
        _worker = new Thread(WorkerLoop)
        {
            IsBackground = true,
            Name = "FPlayer-ThumbWorker"
        };
        _worker.Start();
    }

    public Task<RawFrameData?> RequestThumbnailAsync(string filePath, double timeSeconds)
    {
        if (_disposed || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return Task.FromResult<RawFrameData?>(null);

        int bucket = Math.Max(0, (int)Math.Round(timeSeconds));
        var cacheKey = $"{filePath}|{bucket}";
        lock (_cache)
        {
            if (_cache.TryGetValue(cacheKey, out var cached))
                return Task.FromResult<RawFrameData?>(cached);
        }

        // Drop stale pending requests so rapid hover scrubbing stays snappy
        while (_queue.TryTake(out var stale))
            stale.Tcs.TrySetResult(null);

        var tcs = new TaskCompletionSource<RawFrameData?>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _queue.Add((filePath, bucket, tcs));
        }
        catch
        {
            tcs.TrySetResult(null);
        }
        return tcs.Task;
    }

    public void ClearCache()
    {
        lock (_cache)
        {
            _cache.Clear();
            _lruOrder.Clear();
        }
    }

    private void WorkerLoop()
    {
        try
        {
            EnsureInitialized();
            foreach (var (filePath, bucketSec, tcs) in _queue.GetConsumingEnumerable())
            {
                if (_disposed)
                {
                    tcs.TrySetResult(null);
                    break;
                }

                try
                {
                    var frame = CaptureAt(filePath, bucketSec);
                    if (frame != null)
                        PutCache($"{filePath}|{bucketSec}", frame);
                    tcs.TrySetResult(frame);
                }
                catch
                {
                    tcs.TrySetResult(null);
                }
            }
        }
        catch { }
        finally
        {
            if (_ctx != IntPtr.Zero)
            {
                try { _mpv.TerminateDestroy(_ctx); } catch { }
                _ctx = IntPtr.Zero;
            }
            if (_hiddenHwnd != IntPtr.Zero)
            {
                DestroyWindow(_hiddenHwnd);
                _hiddenHwnd = IntPtr.Zero;
            }
        }
    }

    private void EnsureInitialized()
    {
        if (_ctx != IntPtr.Zero) return;

        // Hidden tiny Win32 window for offscreen GPU/sw rendering without stealing focus or taskbar
        const uint WS_POPUP = 0x80000000;
        const uint WS_EX_TOOLWINDOW = 0x00000080;
        const uint WS_EX_NOACTIVATE = 0x08000000;
        _hiddenHwnd = CreateWindowExW(
            WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
            "Static",
            "FPlayerThumbHost",
            WS_POPUP,
            -32000, -32000, ThumbWidth, ThumbHeight,
            IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

        _ctx = _mpv.Create();
        if (_ctx == IntPtr.Zero) return;

        if (_hiddenHwnd != IntPtr.Zero)
            _mpv.SetOptionInt64(_ctx, "wid", _hiddenHwnd.ToInt64());

        _mpv.SetOptionStr(_ctx, "vo", "gpu");
        _mpv.SetOptionStr(_ctx, "hwdec", "no");
        _mpv.SetOptionStr(_ctx, "aid", "no");
        _mpv.SetOptionStr(_ctx, "sid", "no");
        _mpv.SetOptionStr(_ctx, "pause", "yes");
        _mpv.SetOptionStr(_ctx, "keep-open", "yes");
        _mpv.SetOptionStr(_ctx, "hr-seek", "no");
        _mpv.SetOptionStr(_ctx, "osc", "no");
        _mpv.SetOptionStr(_ctx, "osd-level", "0");
        _mpv.SetOptionStr(_ctx, "vf", $"scale={ThumbWidth}:-2");
        _mpv.SetOptionStr(_ctx, "screenshot-high-bit-depth", "no");
        _mpv.SetOptionStr(_ctx, "cache", "no");

        if (_mpv.Initialize(_ctx) < 0)
        {
            _mpv.TerminateDestroy(_ctx);
            _ctx = IntPtr.Zero;
        }
    }

    private RawFrameData? CaptureAt(string filePath, int targetSeconds)
    {
        if (_ctx == IntPtr.Zero) return null;

        if (!string.Equals(_loadedFile, filePath, StringComparison.OrdinalIgnoreCase))
        {
            _mpv.SetPropertyStr(_ctx, "start", targetSeconds.ToString(CultureInfo.InvariantCulture));
            _mpv.RunCommand(_ctx, "loadfile", filePath, "replace");
            if (!WaitForEvent(MpvEventId.PlaybackRestart, 2500))
                return null;
            _loadedFile = filePath;
        }
        else
        {
            _mpv.RunCommand(_ctx, "seek", targetSeconds.ToString(CultureInfo.InvariantCulture), "absolute+keyframes");
            WaitForEvent(MpvEventId.PlaybackRestart, 1200);
        }

        int err = _mpv.RunCommandRet(_ctx, out var node, "screenshot-raw", "video");
        if (err < 0) return null;
        try
        {
            return MpvPlayerController.ExtractRawFrameFromNode(node);
        }
        finally
        {
            _mpv.FreeNodeContents(&node);
        }
    }

    private bool WaitForEvent(MpvEventId target, int timeoutMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline && !_disposed)
        {
            var ev = _mpv.WaitEvent(_ctx, 0.05);
            if (ev == null) continue;
            if (ev->EventId == target) return true;
            if (ev->EventId == MpvEventId.EndFile || ev->EventId == MpvEventId.Shutdown) return false;
        }
        return false;
    }

    private void PutCache(string key, RawFrameData frame)
    {
        lock (_cache)
        {
            if (_cache.ContainsKey(key)) return;
            _cache[key] = frame;
            _lruOrder.AddLast(key);
            while (_lruOrder.Count > MaxCacheEntries && _lruOrder.First != null)
            {
                var oldest = _lruOrder.First.Value;
                _lruOrder.RemoveFirst();
                _cache.Remove(oldest);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _queue.CompleteAdding();
        if (_ctx != IntPtr.Zero)
        {
            try { _mpv.Wakeup(_ctx); } catch { }
        }
        _worker.Join(1000);
        _queue.Dispose();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);
}
