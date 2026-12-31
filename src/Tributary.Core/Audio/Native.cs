using System.Runtime.InteropServices;
namespace Tributary.Audio;

public static class Native
{
    [DllImport("winmm.dll")] public static extern uint timeBeginPeriod(uint ms);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWaitableTimerExW(IntPtr sec, string? name, uint flags, uint access);
    [DllImport("kernel32.dll")] static extern bool SetWaitableTimer(IntPtr h, in long due, int period, IntPtr fn, IntPtr arg, [MarshalAs(UnmanagedType.Bool)] bool resume);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms); [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    /// <summary>A timer that stays accurate to half a millisecond, also while the window is hidden, when ordinary sleeps get coarse.</summary>
    public sealed class FineTimer : IDisposable
    {
        readonly IntPtr _h = CreateWaitableTimerExW(0, null, 2, 0x1F0003); public bool Works => _h != 0;
        public void Wait(double ms) { if (SetWaitableTimer(_h, -(long)(ms * 10000), 0, 0, 0, false)) WaitForSingleObject(_h, 20); }
        public void Dispose() { if (_h != 0) CloseHandle(_h); }
    }
    [DllImport("winmm.dll")] public static extern uint timeEndPeriod(uint ms);
    [DllImport("avrt.dll", CharSet = CharSet.Unicode)] static extern IntPtr AvSetMmThreadCharacteristicsW(string task, ref uint index);
    [DllImport("avrt.dll")] static extern bool AvRevertMmThreadCharacteristics(IntPtr h);
    [DllImport("ole32.dll")] internal static extern void CoTaskMemFree(IntPtr p);
    [DllImport("mmdevapi.dll", CharSet = CharSet.Unicode)] internal static extern int ActivateAudioInterfaceAsync(string path, in Guid iid, IntPtr prm, IActivateHandler handler, out IActivateOperation op);
    [DllImport("ole32.dll")] static extern int CoCreateInstance(in Guid cls, IntPtr outer, int context, in Guid iid, out IntPtr o);
    /// <summary>
    /// Windows hands out one shared device enumerator per process, and .NET ties it to whichever class wrapped it first.
    /// A private wrapper keeps ours and NAudio's apart; sharing one makes casts fail at random.
    /// </summary>
    public static object NewEnumerator()
    {
        Check(CoCreateInstance(new("BCDE0395-E52F-467C-8E3D-C4579291692E"), 0, 1, typeof(IMMDeviceEnumerator).GUID, out var p), "Can't list devices");
        try { return Marshal.GetUniqueObjectForIUnknown(p); } finally { Marshal.Release(p); }
    }
    [DllImport("ole32.dll")] static extern unsafe int PropVariantClear(void* v);
    /// <summary>
    /// Every active device: its id, its name and whether it records. NAudio's FriendlyName reads all of a device's 70 or so
    /// properties twice and leaks the text, which at one scan every second and a half cost a quarter of a processor core.
    /// </summary>
    public static unsafe List<(string Id, string Name, bool IsInput, bool Pad)> Endpoints()
    {
        var list = new List<(string, string, bool, bool)>(); var en = (IMMDeviceEnumerator)NewEnumerator(); long* v = stackalloc long[3];
        for (int flow = 0; flow < 2; flow++)
        {
            Check(en.EnumAudioEndpoints(flow, 1, out var all), "Can't list devices"); all.GetCount(out uint n);
            for (uint i = 0; i < n; i++)
            {
                if (all.Item(i, out var d) < 0) continue; string id = "", name = "", path = ""; IPropertyStore? p = null;
                if (d.GetId(out id) >= 0 && d.OpenPropertyStore(0, out p) >= 0) { name = Text(p, "a45c254e-df1c-4efd-8020-67d146a850e0", 14); if (flow == 1) path = Text(p, "b3f8fa53-0004-438e-9003-51a46e139bfc", 2); }
                if (p != null) Marshal.ReleaseComObject(p); Marshal.ReleaseComObject(d); if (name != "") list.Add((id, name, flow == 1, IsPad(path)));
            }
            Marshal.ReleaseComObject(all);
        }
        Marshal.ReleaseComObject(en); return list;
        string Text(IPropertyStore p, string set, int id) { v[0] = v[1] = v[2] = 0; if (p.GetValue(new PropKey { Set = new(set), Id = id }, v) < 0) return ""; var s = *(ushort*)v == 31 ? new string(*(char**)(v + 1)) : ""; PropVariantClear(v); return s; }
    }
    /// <summary>Whether an audio device belongs to a DualSense on a cable, by the path of the hardware behind it. Its name can be changed.</summary>
    public static bool IsPad(string path) => path.Contains("VID_054C&PID_0CE6", StringComparison.OrdinalIgnoreCase);
    public static IntPtr ProAudio() { uint i = 0; return AvSetMmThreadCharacteristicsW("Pro Audio", ref i); }
    public static void Revert(IntPtr h) { if (h != 0) AvRevertMmThreadCharacteristics(h); }
    internal static void Check(int hr, string what)
    {
        if (hr >= 0) return;
        string why = (uint)hr switch
        {
            0x88890004 => "the device was unplugged or disabled", 0x8889000A => "another app is using it exclusively", 0x88890008 => "it does not accept this format",
            0x80070005 => "Windows denied access (check microphone privacy settings)", 0x80070490 => "the device is not available", 0x88890010 => "Windows Audio is not running", _ => $"error 0x{hr:X8}"
        };
        throw new AudioException($"{what}: {why}");
    }
}
public sealed class AudioException(string m) : Exception(m);

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IMMDeviceCollection coll);
    [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice dev);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice dev);
}
[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDevice
{
    [PreserveSig] int Activate(in Guid iid, int ctx, IntPtr prm, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
}
[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceCollection { [PreserveSig] int GetCount(out uint n); [PreserveSig] int Item(uint i, out IMMDevice dev); }
[ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
unsafe interface IPropertyStore { void S0(); void S1(); [PreserveSig] int GetValue(in PropKey key, void* value); }
[StructLayout(LayoutKind.Sequential)] struct PropKey { public Guid Set; public int Id; }

[ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioClient
{
    [PreserveSig] int Initialize(int mode, uint flags, long duration, long period, IntPtr fmt, IntPtr session);
    [PreserveSig] int GetBufferSize(out uint frames);
    [PreserveSig] int GetStreamLatency(out long latency);
    [PreserveSig] int GetCurrentPadding(out uint frames);
    [PreserveSig] int IsFormatSupported(int mode, IntPtr fmt, out IntPtr closest);
    [PreserveSig] int GetMixFormat(out IntPtr fmt);
    [PreserveSig] int GetDevicePeriod(out long def, out long min);
    [PreserveSig] int Start();
    [PreserveSig] int Stop();
    [PreserveSig] int Reset();
    [PreserveSig] int SetEventHandle(IntPtr h);
    [PreserveSig] int GetService(in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
}
[ComImport, Guid("7ED4EE07-8E67-4CD4-8C1A-2B7A5987AD42"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioClient3
{
    // The IAudioClient and IAudioClient2 slots come first; they are called through IAudioClient instead.
    void S0(); void S1(); void S2(); void S3(); void S4(); void S5(); void S6(); void S7(); void S8(); void S9(); void S10(); void S11(); void S12(); [PreserveSig] int SetClientProperties(IntPtr p); void S14();
    [PreserveSig] int GetSharedModeEnginePeriod(IntPtr fmt, out uint def, out uint fundamental, out uint min, out uint max);
    [PreserveSig] int GetCurrentSharedModeEnginePeriod(out IntPtr fmt, out uint cur);
    [PreserveSig] int InitializeSharedAudioStream(uint flags, uint period, IntPtr fmt, IntPtr session);
}
[ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioRenderClient { [PreserveSig] int GetBuffer(uint frames, out IntPtr data); [PreserveSig] int ReleaseBuffer(uint frames, uint flags); }
[ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioCaptureClient
{
    [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong pos, out ulong qpc);
    [PreserveSig] int ReleaseBuffer(uint frames);
    [PreserveSig] int GetNextPacketSize(out uint frames);
}
[ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IActivateHandler { void ActivateCompleted(IActivateOperation op); }
[ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IActivateOperation { [PreserveSig] int GetActivateResult(out int hr, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
[ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAgileObject { }

[ComImport, Guid("4460B3AE-4B44-4527-8676-7548A8ACD260"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioEffectsManager { void S0(); void S1(); [PreserveSig] int GetAudioEffects(out IntPtr list, out uint n); }

/// <summary>Opens clients. Everything runs at 48 kHz stereo float; Windows converts whatever the device uses.</summary>
static class Client
{
    static readonly Guid IidClient = typeof(IAudioClient).GUID;
    public const uint Loopback = 0x00020000, Event = 0x00040000, Convert = 0x80000000 | 0x08000000;
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct WaveFormat { public ushort Tag, Channels; public uint Rate, Bytes; public ushort Align, Bits, Extra; }
    static IntPtr Format() { var p = Marshal.AllocCoTaskMem(18); Marshal.StructureToPtr(new WaveFormat { Tag = 3, Channels = 2, Rate = 48000, Bytes = 384000, Align = 8, Bits = 32 }, p, false); return p; }

    public static IAudioClient ForDevice(string id)
    {
        var en = (IMMDeviceEnumerator)Native.NewEnumerator(); IMMDevice? dev = null;
        try { Native.Check(en.GetDevice(id, out dev), "Can't open device"); Native.Check(dev.Activate(IidClient, 23, 0, out var o), "Can't open device"); return (IAudioClient)o; }
        finally { if (dev != null) Marshal.ReleaseComObject(dev); Marshal.ReleaseComObject(en); }
    }
    /// <summary>Asks for the sound as it comes, without the noise removal and other effects of Windows and the driver. Before the stream starts.</summary>
    public static unsafe bool Raw(IAudioClient c) { int* p = stackalloc int[4]; p[0] = 16; p[1] = p[2] = 0; p[3] = 1; return c is IAudioClient3 c3 && c3.SetClientProperties((IntPtr)p) >= 0; }
    /// <summary>Captures one process and its children (Windows 10 2004 or later).</summary>
    public static unsafe IAudioClient ForProcess(int pid)
    {
        int* act = stackalloc int[3]; act[0] = 1; act[1] = pid; act[2] = 0;
        byte* pv = stackalloc byte[24]; new Span<byte>(pv, 24).Clear(); *(ushort*)pv = 65; *(uint*)(pv + 8) = 12; *(void**)(pv + 16) = act;
        using var h = new Handler(); Native.Check(Native.ActivateAudioInterfaceAsync("VAD\\Process_Loopback", IidClient, (IntPtr)pv, h, out var op), "Can't capture app");
        if (!h.Done.Wait(3000)) throw new AudioException("Can't capture app: Windows did not respond");
        Native.Check(op.GetActivateResult(out int hr, out var o), "Can't capture app"); Native.Check(hr, "Can't capture app"); return (IAudioClient)o;
    }
    [ComVisible(true)] sealed class Handler : IActivateHandler, IAgileObject, IDisposable { public readonly ManualResetEventSlim Done = new(); public void ActivateCompleted(IActivateOperation op) => Done.Set(); public void Dispose() { } }

    /// <summary>
    /// Opens a playback device for this app alone. The sound then skips Windows' mixer and whatever the driver adds there, such as
    /// DTS, which some drivers keep running even with "audio enhancements" switched off.
    /// </summary>
    /// <returns>Null when Windows refuses. The reason is then in why.</returns>
    public static unsafe IAudioClient? Direct(string id, int rate, uint frames, AutoResetEvent ev, out int bits, out int why)
    {
        byte* f = stackalloc byte[40]; bits = why = 0;
        foreach (var (size, valid) in Whole)
        {
            Describe(f, rate, size, valid); uint n = frames; int hr = 0;
            for (int turn = 0; turn < 2; turn++)
            {
                var c = ForDevice(id); long time = (long)(1e7 * n / rate + .5); hr = c.Initialize(1, Event, time, time, (IntPtr)f, 0);
                if (hr >= 0) { Native.Check(c.SetEventHandle(ev.SafeWaitHandle.DangerousGetHandle()), "Can't start device"); bits = size; why = 0; return c; }
                // The driver wants its buffer in whole steps, and says how long it has to be.
                bool again = (uint)hr == 0x88890019 && c.GetBufferSize(out n) >= 0; Marshal.ReleaseComObject(c); if (!again) break;
            }
            why = hr; if ((uint)hr != 0x88890008) return null;
        }
        return null;
    }
    static readonly (int size, int valid)[] Whole = [(32, 24), (32, 32), (24, 24), (16, 16)];
    /// <summary>Describes stereo in whole numbers, at least 16 bits each.</summary>
    static unsafe void Describe(byte* f, int rate, int size, int valid)
    {
        var u = (ushort*)f; new Span<byte>(f, 40).Clear(); u[0] = 0xFFFE; u[1] = 2; *(uint*)(f + 4) = (uint)rate; *(uint*)(f + 8) = (uint)(rate / 4 * size); u[6] = (ushort)(size / 4); u[7] = (ushort)size; u[8] = 22; u[9] = (ushort)valid; *(uint*)(f + 20) = 3; *(Guid*)(f + 24) = new("00000001-0000-0010-8000-00aa00389b71");
    }
    /// <summary>The rates a device takes when it is played directly. Asking doesn't open it, so it works while the device is in use.</summary>
    public static unsafe int[] Rates(string id)
    {
        byte* f = stackalloc byte[40]; var list = new List<int>(); var c = ForDevice(id);
        try { foreach (int rate in MixerState.Rates) foreach (var (size, valid) in Whole) { Describe(f, rate, size, valid); if (c.IsFormatSupported(1, (IntPtr)f, out _) == 0) { list.Add(rate); break; } } } finally { Marshal.ReleaseComObject(c); }
        return [.. list];
    }
    /// <summary>What Windows runs this device at for everyone, or 0.</summary>
    public static int WindowsRate(IAudioClient c) { if (c.GetMixFormat(out var f) < 0) return 0; int rate = (int)Marshal.PtrToStructure<WaveFormat>(f).Rate; Native.CoTaskMemFree(f); return rate; }
    /// <summary>Whether the driver says it changes the sound of this stream.</summary>
    public static unsafe bool Effects(IAudioClient c)
    {
        if (c.GetService(typeof(IAudioEffectsManager).GUID, out var o) < 0) return false; bool on = false;
        if (((IAudioEffectsManager)o).GetAudioEffects(out var list, out uint n) >= 0) { for (int i = 0; i < n; i++) on |= *(int*)((byte*)list + i * 24 + 20) != 0; Native.CoTaskMemFree(list); }
        Marshal.ReleaseComObject(o); return on;
    }

    /// <param name="period">Samples between two wake-ups. Most drivers only offer 10 ms; where a shorter step is offered, about 5 ms is used.</param>
    /// <returns>Channel count of the stream that was opened.</returns>
    public static int Init(IAudioClient c, uint flags, bool quick, AutoResetEvent ev, out uint period, long duration = 0)
    {
        int ch = 2; bool done = false; period = 480;
        if (quick && flags == 0 && c is IAudioClient3 c3 && c.GetMixFormat(out var mix) >= 0)
        {
            var w = Marshal.PtrToStructure<WaveFormat>(mix);
            if (w.Rate == 48000 && w.Bits == 32 && c3.GetSharedModeEnginePeriod(mix, out uint def, out uint unit, out uint min, out _) >= 0 && min < def)
            {
                uint step = min; while (step < 240 && step + unit < def && unit > 0) step += unit;
                if (c3.InitializeSharedAudioStream(Event, step, mix, 0) >= 0) { done = true; ch = w.Channels; period = step; }
            }
            Native.CoTaskMemFree(mix);
        }
        if (!done)
        {
            var f = Format(); try { Native.Check(c.Initialize(0, Event | Convert | flags, duration, 0, f, 0), "Can't start device"); } finally { Marshal.FreeCoTaskMem(f); }
        }
        Native.Check(c.SetEventHandle(ev.SafeWaitHandle.DangerousGetHandle()), "Can't start device"); return ch;
    }
}
