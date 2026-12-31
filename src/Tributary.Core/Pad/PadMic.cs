using Tributary.Audio;
using Tributary.Dsp;
namespace Tributary.Pad;

/// <summary>
/// The microphone of the wireless controller. It sends while this exists. Frames arrive on the controller's thread and are decoded on
/// one of their own, so neither buttons nor the mixer ever wait for it.
/// </summary>
public sealed class PadMic : IAudioSource
{
    /// <summary>One frame, 10 ms. Up to this many lost ones are filled with silence.</summary>
    const int Samples = 480, Fill = 10, Slots = 64;
    // Measured over a minute: one frame in a hundred comes 29 ms late or more, the latest 49 ms. With less in reserve it would crackle now and then.
    const int Reserve = 2880;
    readonly PadLink _link; readonly DriftReader _reader; readonly Thread _t; readonly AutoResetEvent _work = new(false); readonly ManualResetEventSlim _ready = new(); volatile bool _stop;
    readonly object _lock = new(); readonly byte[] _frames = new byte[Slots * PadFormat.Frame], _numbers = new byte[Slots]; int _in, _out;
    internal readonly StereoFifo Fifo = new(); /* Frames dealt with, for tests. */ long _decoded; internal long Decoded => Volatile.Read(ref _decoded);
    public bool Faulted { get; private set; } public string Error { get; private set; } = ""; public long Underruns => _reader.Underruns; public float LatencyMs => (_reader.Target + DriftReader.Lag) / 48f;

    public PadMic(PadLink link, bool quick)
    {
        _link = link; _reader = new(Fifo, quick ? Reserve : Reserve * 3 / 2, false); _t = new Thread(Run) { IsBackground = true, Name = "Controller microphone" }; _t.Start(); _ready.Wait(4000); if (!Faulted) link.Listen(this);
    }
    /// <summary>A frame from the controller, with the number it counts them by. One too many is dropped and heard as a lost one.</summary>
    internal void Take(ReadOnlySpan<byte> frame, byte number) { lock (_lock) { if (_in - _out >= Slots) return; int k = _in % Slots; frame.CopyTo(_frames.AsSpan(k * PadFormat.Frame)); _numbers[k] = number; _in++; } _work.Set(); }

    void Run()
    {
        var mm = IntPtr.Zero;
        try
        {
            using var opus = new OpusDecoder(); mm = Native.ProAudio(); var frame = new byte[PadFormat.Frame]; float[] l = new float[Samples * 6], r = new float[Samples * 6]; int last = -1; _ready.Set();
            while (!_stop)
            {
                byte number; lock (_lock) { if (_in == _out) number = 0; else { int k = _out % Slots; _frames.AsSpan(k * PadFormat.Frame, PadFormat.Frame).CopyTo(frame); number = _numbers[k]; _out++; goto got; } }
                _work.WaitOne(200); continue;
                got: int step = last < 0 ? 1 : (byte)(number - last); if (step != 0) { bool gap = step is > 1 and <= Fill + 1; if (gap) for (int i = 1; i < step; i++) Silence(l, r); last = number; int n = opus.Decode(frame, l, r); if (n == 0) Silence(l, r); else Put(l, r, n); }
                Volatile.Write(ref _decoded, _decoded + 1);
            }
        }
        catch (Exception e) when (e is AudioException or DllNotFoundException) { Error = e is AudioException ? e.Message : "This edition of Windows can’t decode the controller’s microphone."; Faulted = true; }
        finally { Native.Revert(mm); _ready.Set(); }
    }
    /* The last sample written. Silence starts by fading it out, and sound after silence fades in, so neither clicks. */ float _ll, _lr; bool _quiet = true;
    void Silence(float[] l, float[] r) { for (int i = 0; i < Samples; i++) { l[i] = _ll *= .95f; r[i] = _lr *= .95f; } _quiet = true; Fifo.Write(l.AsSpan(0, Samples), r.AsSpan(0, Samples)); }
    /* Nothing louder than a microphone can be, whatever a frame decodes to. */
    void Put(float[] l, float[] r, int n) { for (int i = 0; i < n; i++) { l[i] = Math.Clamp(l[i], -1, 1); r[i] = Math.Clamp(r[i], -1, 1); } if (_quiet) { for (int i = 0; i < 48 && i < n; i++) { l[i] *= i / 48f; r[i] *= i / 48f; } _quiet = false; } (_ll, _lr) = (l[n - 1], r[n - 1]); Fifo.Write(l.AsSpan(0, n), r.AsSpan(0, n)); }

    public void Read(Span<float> l, Span<float> r) => _reader.Read(l, r);
    public void Dispose() { _link.Unlisten(this); _stop = true; _work.Set(); _t.Join(1500); }
}
