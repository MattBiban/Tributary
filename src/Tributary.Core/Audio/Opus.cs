using System.Runtime.InteropServices;
namespace Tributary.Audio;

/// <summary>
/// Windows' own Opus decoder, for 48 kHz. It comes with Windows, so nothing has to be shipped, except on editions without media features.
/// Belongs to the thread that made it.
/// </summary>
public sealed unsafe partial class OpusDecoder : IDisposable
{
    static readonly Guid Decoder = new("63E17C10-2D43-4C42-8FE3-8D8B63E46A6A"), Transform = new("BF94C121-5B05-4E6F-8000-BA598961414D"), Audio = new("73647561-0000-0010-8000-00AA00389B71"), Opus = new("0000704F-0000-0010-8000-00AA00389B71"), Float = new("00000003-0000-0010-8000-00AA00389B71"),
        Major = new("48EBA18E-F8C9-4687-BF11-0A74C9F96A8F"), Sub = new("F7E34C9A-42E8-4714-B74B-CB29D72C35E5"), Channels = new("37E48BF5-645E-4C5B-89DE-ADA9E29B696A"), Rate = new("5FAEEAE7-0290-4C31-9E8A-C534F68D9DBA");
    const int MoreInput = unchecked((int)0xC00D6D72); void* _t, _out, _outBuffer; bool _started; int _channels = 2; long _time;
    struct Output { public uint Stream; public void* Sample; public uint Status; public void* Events; }

    /* A method of a COM object, by its place in the table. */ static void* At(void* o, int slot) => (*(void***)o)[slot];
    static void Drop(ref void* o) { if (o != null) ((delegate* unmanaged<void*, uint>)At(o, 2))(o); o = null; }
    static void Check(int hr) => Native.Check(hr, "Can't start Windows' Opus decoder");

    public OpusDecoder()
    {
        void* type = null; try
        {
            Check(CoCreateInstance(Decoder, 0, 1, Transform, out _t)); Check(MFStartup(0x20070, 0)); _started = true;
            Check(MFCreateMediaType(out type)); Id(type, Major, Audio); Id(type, Sub, Opus); Number(type, Channels, 2); Number(type, Rate, Engine.Rate); Check(((delegate* unmanaged<void*, uint, void*, uint, int>)At(_t, 15))(_t, 0, type, 0)); Drop(ref type);
            for (uint i = 0; ; i++)
            {
                Check(((delegate* unmanaged<void*, uint, uint, void**, int>)At(_t, 14))(_t, 0, i, &type)); Guid kind; uint ch; fixed (Guid* s = &Sub, c = &Channels) { Check(((delegate* unmanaged<void*, Guid*, Guid*, int>)At(type, 10))(type, s, &kind)); Check(((delegate* unmanaged<void*, Guid*, uint*, int>)At(type, 7))(type, c, &ch)); }
                if (kind == Float && ch is 1 or 2) { _channels = (int)ch; Check(((delegate* unmanaged<void*, uint, void*, uint, int>)At(_t, 16))(_t, 0, type, 0)); break; } Drop(ref type);
            }
            var need = stackalloc uint[3]; Check(((delegate* unmanaged<void*, uint, uint*, int>)At(_t, 7))(_t, 0, need)); _out = Sample(need[1], out _outBuffer); /* Half a megabyte, and with less it refuses to decode. */
        }
        catch { Dispose(); throw; }
        finally { Drop(ref type); }
        static void Id(void* t, in Guid key, in Guid value) { fixed (Guid* k = &key, v = &value) Check(((delegate* unmanaged<void*, Guid*, Guid*, int>)At(t, 24))(t, k, v)); }
        static void Number(void* t, in Guid key, uint value) { fixed (Guid* k = &key) Check(((delegate* unmanaged<void*, Guid*, uint, int>)At(t, 21))(t, k, value)); }
    }
    static void* Sample(uint bytes, out void* b)
    {
        Check(MFCreateMemoryBuffer(bytes, out b)); if (MFCreateSample(out var s) is var hr and < 0) { Drop(ref b); Check(hr); }
        ((delegate* unmanaged<void*, void*, int>)At(s, 42))(s, b); return s;
    }
    static float* Lock(void* buffer, out uint bytes) { byte* p; uint n; Check(((delegate* unmanaged<void*, byte**, uint*, uint*, int>)At(buffer, 3))(buffer, &p, null, &n)); bytes = n; return (float*)p; }
    static void Unlock(void* buffer) => ((delegate* unmanaged<void*, int>)At(buffer, 4))(buffer);
    static void Length(void* buffer, uint bytes) => ((delegate* unmanaged<void*, uint, int>)At(buffer, 6))(buffer, bytes);

    /// <summary>Decodes one frame and returns how many samples it had. A broken frame gives none.</summary>
    public int Decode(ReadOnlySpan<byte> frame, Span<float> l, Span<float> r)
    {
        // The decoder may keep what goes in, so that is new every time. What comes out goes into the same place.
        void* s = Sample((uint)frame.Length, out var b); int n = 0;
        try
        {
            frame.CopyTo(new(Lock(b, out _), frame.Length)); Unlock(b); Length(b, (uint)frame.Length); ((delegate* unmanaged<void*, long, int>)At(s, 36))(s, _time); ((delegate* unmanaged<void*, long, int>)At(s, 38))(s, 100000); _time += 100000;
            if (((delegate* unmanaged<void*, uint, void*, uint, int>)At(_t, 24))(_t, 0, s, 0) < 0) return 0;
        }
        finally { Drop(ref s); Drop(ref b); }
        while (true)
        {
            Length(_outBuffer, 0); var o = new Output { Sample = _out }; uint status; int hr = ((delegate* unmanaged<void*, uint, uint, Output*, uint*, int>)At(_t, 25))(_t, 0, 1, &o, &status); Drop(ref o.Events); if (hr < 0) return hr == MoreInput ? n : 0;
            float* p = Lock(_outBuffer, out uint bytes); int got = Math.Min((int)bytes / 4 / _channels, l.Length - n); for (int i = 0; i < got; i++, p += _channels) { l[n + i] = p[0]; r[n + i] = p[_channels - 1]; } n += got; Unlock(_outBuffer);
        }
    }
    public void Dispose() { Drop(ref _outBuffer); Drop(ref _out); Drop(ref _t); if (_started) MFShutdown(); _started = false; }

    [LibraryImport("ole32.dll")] private static partial int CoCreateInstance(in Guid cls, IntPtr outer, int context, in Guid iid, out void* o);
    [LibraryImport("mfplat.dll")] private static partial int MFStartup(uint version, uint flags);
    [LibraryImport("mfplat.dll")] private static partial int MFShutdown();
    [LibraryImport("mfplat.dll")] private static partial int MFCreateMediaType(out void* o);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateSample(out void* o);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateMemoryBuffer(uint bytes, out void* o);
}
