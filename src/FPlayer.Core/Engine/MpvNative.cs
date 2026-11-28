using System.Runtime.InteropServices;
using System.Text;

namespace FPlayer.Core.Engine;

public enum MpvFormat
{
    None = 0,
    String = 1,
    OsdString = 2,
    Flag = 3,
    Int64 = 4,
    Double = 5,
    Node = 6,
    NodeArray = 7,
    NodeMap = 8,
    ByteArray = 9
}

public enum MpvEventId
{
    None = 0,
    Shutdown = 1,
    LogMessage = 2,
    GetPropertyReply = 3,
    SetPropertyReply = 4,
    CommandReply = 5,
    StartFile = 6,
    EndFile = 7,
    FileLoaded = 8,
    Idle = 11,
    Tick = 14,
    ClientMessage = 16,
    VideoReconfig = 17,
    AudioReconfig = 18,
    Seek = 20,
    PlaybackRestart = 21,
    PropertyChange = 22,
    QueueOverflow = 24,
    Hook = 25
}

public enum MpvEndFileReason
{
    Eof = 0,
    Stop = 2,
    Quit = 3,
    Error = 4,
    Redirect = 5
}

[StructLayout(LayoutKind.Sequential)]
public struct MpvEvent
{
    public MpvEventId EventId;
    public int Error;
    public ulong ReplyUserdata;
    public IntPtr Data;
}

[StructLayout(LayoutKind.Sequential)]
public struct MpvEventProperty
{
    public IntPtr Name;
    public MpvFormat Format;
    public IntPtr Data;
}

[StructLayout(LayoutKind.Sequential)]
public struct MpvEventEndFile
{
    public MpvEndFileReason Reason;
    public int Error;
    public long PlaylistEntryId;
    public long PlaylistInsertId;
    public int PlaylistInsertNumEntries;
}

[StructLayout(LayoutKind.Explicit, Size = 16)]
public struct MpvNode
{
    [FieldOffset(0)] public IntPtr StringPtr;
    [FieldOffset(0)] public int Flag;
    [FieldOffset(0)] public long Int64;
    [FieldOffset(0)] public double Double;
    [FieldOffset(0)] public IntPtr ListPtr;
    [FieldOffset(0)] public IntPtr ByteArrayPtr;
    [FieldOffset(8)] public MpvFormat Format;
}

[StructLayout(LayoutKind.Sequential)]
public struct MpvNodeList
{
    public int Num;
    public IntPtr Values; // MpvNode*
    public IntPtr Keys;   // char**
}

[StructLayout(LayoutKind.Sequential)]
public struct MpvByteArray
{
    public IntPtr Data;
    public nuint Size;
}

/// <summary>
/// Dynamic loader and ABI v2 bindings for LGPL libmpv-2.dll via NativeLibrary.Load.
/// </summary>
public sealed unsafe class MpvNative
{
    private static readonly object LoadLock = new();
    private static MpvNative? _instance;

    public string LoadedDllPath { get; }
    private readonly IntPtr _libHandle;

    public readonly delegate* unmanaged[Cdecl]<ulong> ClientApiVersion;
    public readonly delegate* unmanaged[Cdecl]<IntPtr> Create;
    public readonly delegate* unmanaged[Cdecl]<IntPtr, int> Initialize;
    public readonly delegate* unmanaged[Cdecl]<IntPtr, void> TerminateDestroy;
    public readonly delegate* unmanaged[Cdecl]<IntPtr, byte*, byte*, int> SetOptionString;
    public readonly delegate* unmanaged[Cdecl]<IntPtr, byte*, MpvFormat, void*, int> SetOption;
    public readonly delegate* unmanaged[Cdecl]<IntPtr, byte*, byte*, int> SetPropertyString;
    public readonly delegate* unmanaged[Cdecl]<IntPtr, byte*, byte*> GetPropertyString;
    public readonly delegate* unmanaged[Cdecl]<IntPtr, byte*, MpvFormat, void*, int> GetProperty;
    public readonly delegate* unmanaged[Cdecl]<IntPtr, byte*, MpvFormat, void*, int> SetProperty;
    public readonly delegate* unmanaged[Cdecl]<IntPtr, ulong, byte*, MpvFormat, int> ObserveProperty;
    public readonly delegate* unmanaged[Cdecl]<IntPtr, byte**, int> Command;
    public readonly delegate* unmanaged[Cdecl]<IntPtr, byte**, MpvNode*, int> CommandRet;
    public readonly delegate* unmanaged[Cdecl]<IntPtr, double, MpvEvent*> WaitEvent;
    public readonly delegate* unmanaged[Cdecl]<IntPtr, void> Wakeup;
    public readonly delegate* unmanaged[Cdecl]<void*, void> Free;
    public readonly delegate* unmanaged[Cdecl]<MpvNode*, void> FreeNodeContents;
    public readonly delegate* unmanaged[Cdecl]<int, byte*> ErrorString;

    private MpvNative(string dllPath)
    {
        LoadedDllPath = dllPath;
        _libHandle = NativeLibrary.Load(dllPath);

        ClientApiVersion = (delegate* unmanaged[Cdecl]<ulong>)GetExport("mpv_client_api_version");
        Create = (delegate* unmanaged[Cdecl]<IntPtr>)GetExport("mpv_create");
        Initialize = (delegate* unmanaged[Cdecl]<IntPtr, int>)GetExport("mpv_initialize");
        TerminateDestroy = (delegate* unmanaged[Cdecl]<IntPtr, void>)GetExport("mpv_terminate_destroy");
        SetOptionString = (delegate* unmanaged[Cdecl]<IntPtr, byte*, byte*, int>)GetExport("mpv_set_option_string");
        SetOption = (delegate* unmanaged[Cdecl]<IntPtr, byte*, MpvFormat, void*, int>)GetExport("mpv_set_option");
        SetPropertyString = (delegate* unmanaged[Cdecl]<IntPtr, byte*, byte*, int>)GetExport("mpv_set_property_string");
        GetPropertyString = (delegate* unmanaged[Cdecl]<IntPtr, byte*, byte*>)GetExport("mpv_get_property_string");
        GetProperty = (delegate* unmanaged[Cdecl]<IntPtr, byte*, MpvFormat, void*, int>)GetExport("mpv_get_property");
        SetProperty = (delegate* unmanaged[Cdecl]<IntPtr, byte*, MpvFormat, void*, int>)GetExport("mpv_set_property");
        ObserveProperty = (delegate* unmanaged[Cdecl]<IntPtr, ulong, byte*, MpvFormat, int>)GetExport("mpv_observe_property");
        Command = (delegate* unmanaged[Cdecl]<IntPtr, byte**, int>)GetExport("mpv_command");
        CommandRet = (delegate* unmanaged[Cdecl]<IntPtr, byte**, MpvNode*, int>)GetExport("mpv_command_ret");
        WaitEvent = (delegate* unmanaged[Cdecl]<IntPtr, double, MpvEvent*>)GetExport("mpv_wait_event");
        Wakeup = (delegate* unmanaged[Cdecl]<IntPtr, void>)GetExport("mpv_wakeup");
        Free = (delegate* unmanaged[Cdecl]<void*, void>)GetExport("mpv_free");
        FreeNodeContents = (delegate* unmanaged[Cdecl]<MpvNode*, void>)GetExport("mpv_free_node_contents");
        ErrorString = (delegate* unmanaged[Cdecl]<int, byte*>)GetExport("mpv_error_string");
    }

    private IntPtr GetExport(string name) => NativeLibrary.GetExport(_libHandle, name);

    public static MpvNative Load(string? customEnginePath = null)
    {
        lock (LoadLock)
        {
            if (_instance != null) return _instance;
            var dllPath = MpvEngineExtractor.EnsureEngineAvailable(customEnginePath);
            _instance = new MpvNative(dllPath);
            return _instance;
        }
    }

    public int SetOptionStr(IntPtr ctx, string name, string value)
    {
        var nBytes = ToUtf8(name);
        var vBytes = ToUtf8(value);
        fixed (byte* np = nBytes)
        fixed (byte* vp = vBytes)
            return SetOptionString(ctx, np, vp);
    }

    public int SetOptionInt64(IntPtr ctx, string name, long value)
    {
        var nBytes = ToUtf8(name);
        fixed (byte* np = nBytes)
            return SetOption(ctx, np, MpvFormat.Int64, &value);
    }

    public int SetPropertyStr(IntPtr ctx, string name, string value)
    {
        var nBytes = ToUtf8(name);
        var vBytes = ToUtf8(value);
        fixed (byte* np = nBytes)
        fixed (byte* vp = vBytes)
            return SetPropertyString(ctx, np, vp);
    }

    public int SetPropertyDouble(IntPtr ctx, string name, double value)
    {
        var nBytes = ToUtf8(name);
        fixed (byte* np = nBytes)
            return SetProperty(ctx, np, MpvFormat.Double, &value);
    }

    public int SetPropertyInt64(IntPtr ctx, string name, long value)
    {
        var nBytes = ToUtf8(name);
        fixed (byte* np = nBytes)
            return SetProperty(ctx, np, MpvFormat.Int64, &value);
    }

    public int SetPropertyFlag(IntPtr ctx, string name, bool value)
    {
        int flag = value ? 1 : 0;
        var nBytes = ToUtf8(name);
        fixed (byte* np = nBytes)
            return SetProperty(ctx, np, MpvFormat.Flag, &flag);
    }

    public string? GetPropertyStr(IntPtr ctx, string name)
    {
        var nBytes = ToUtf8(name);
        fixed (byte* np = nBytes)
        {
            var ptr = GetPropertyString(ctx, np);
            if (ptr == null) return null;
            try
            {
                return Marshal.PtrToStringUTF8((IntPtr)ptr);
            }
            finally
            {
                Free(ptr);
            }
        }
    }

    public bool TryGetPropertyDouble(IntPtr ctx, string name, out double value)
    {
        double tmp = 0;
        var nBytes = ToUtf8(name);
        fixed (byte* np = nBytes)
        {
            if (GetProperty(ctx, np, MpvFormat.Double, &tmp) == 0)
            {
                value = tmp;
                return true;
            }
        }
        value = 0;
        return false;
    }

    public bool TryGetPropertyInt64(IntPtr ctx, string name, out long value)
    {
        long tmp = 0;
        var nBytes = ToUtf8(name);
        fixed (byte* np = nBytes)
        {
            if (GetProperty(ctx, np, MpvFormat.Int64, &tmp) == 0)
            {
                value = tmp;
                return true;
            }
        }
        value = 0;
        return false;
    }

    public bool TryGetPropertyFlag(IntPtr ctx, string name, out bool value)
    {
        int tmp = 0;
        var nBytes = ToUtf8(name);
        fixed (byte* np = nBytes)
        {
            if (GetProperty(ctx, np, MpvFormat.Flag, &tmp) == 0)
            {
                value = tmp != 0;
                return true;
            }
        }
        value = false;
        return false;
    }

    public int Observe(IntPtr ctx, ulong replyUserdata, string name, MpvFormat format)
    {
        var nBytes = ToUtf8(name);
        fixed (byte* np = nBytes)
            return ObserveProperty(ctx, replyUserdata, np, format);
    }

    public int RunCommand(IntPtr ctx, params string[] args)
    {
        var ptrs = new IntPtr[args.Length + 1];
        try
        {
            for (int i = 0; i < args.Length; i++)
                ptrs[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
            ptrs[args.Length] = IntPtr.Zero;

            fixed (IntPtr* pp = ptrs)
                return Command(ctx, (byte**)pp);
        }
        finally
        {
            for (int i = 0; i < args.Length; i++)
                if (ptrs[i] != IntPtr.Zero) Marshal.FreeCoTaskMem(ptrs[i]);
        }
    }

    public int RunCommandRet(IntPtr ctx, out MpvNode result, params string[] args)
    {
        var ptrs = new IntPtr[args.Length + 1];
        MpvNode node = default;
        try
        {
            for (int i = 0; i < args.Length; i++)
                ptrs[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
            ptrs[args.Length] = IntPtr.Zero;

            fixed (IntPtr* pp = ptrs)
            {
                int err = CommandRet(ctx, (byte**)pp, &node);
                result = node;
                return err;
            }
        }
        finally
        {
            for (int i = 0; i < args.Length; i++)
                if (ptrs[i] != IntPtr.Zero) Marshal.FreeCoTaskMem(ptrs[i]);
        }
    }

    public string GetErrorText(int errorCode)
    {
        var ptr = ErrorString(errorCode);
        return ptr != null ? (Marshal.PtrToStringUTF8((IntPtr)ptr) ?? $"mpv error {errorCode}") : $"mpv error {errorCode}";
    }

    private static byte[] ToUtf8(string s)
    {
        var len = Encoding.UTF8.GetByteCount(s);
        var buf = new byte[len + 1];
        Encoding.UTF8.GetBytes(s, 0, s.Length, buf, 0);
        buf[len] = 0;
        return buf;
    }
}
