using System.Diagnostics;
using System.Numerics;
namespace Tributary.Dsp;

/// <summary>Lock-free stereo ring for exactly one writer thread and one reader thread.</summary>
public sealed class StereoFifo(int capacityPow2 = 32768)
{
    readonly float[] _l = new float[capacityPow2], _r = new float[capacityPow2]; readonly int _mask = capacityPow2 - 1; long _w, _rd;
    public int Count => (int)(Volatile.Read(ref _w) - Volatile.Read(ref _rd));
    public int Free => _mask + 1 - Count;
    /// <summary>When the last packet came in, in stopwatch ticks, and how long it was. Writes right after each other are one packet.</summary>
    public long LastWrite; public int Packet;
    /// <param name="now">Only tests pass a time.</param>
    public bool Write(ReadOnlySpan<float> l, ReadOnlySpan<float> r, long now = 0)
    {
        if (Free < l.Length) return false; long w = _w;
        for (int i = 0; i < l.Length; i++) { int k = (int)(w + i) & _mask; _l[k] = l[i]; _r[k] = r[i]; }
        if (now == 0) now = Stopwatch.GetTimestamp(); Packet = now - LastWrite < Stopwatch.Frequency / 500 ? Math.Min(Packet + l.Length, 4800) : l.Length; Volatile.Write(ref LastWrite, now); Volatile.Write(ref _w, w + l.Length); return true;
    }
    public void Pop(out float l, out float r) { int k = (int)_rd & _mask; l = _l[k]; r = _r[k]; Volatile.Write(ref _rd, _rd + 1); }
    public void Skip(int n) => Volatile.Write(ref _rd, _rd + Math.Min(n, Count));
}

/// <summary>
/// Reads a FIFO that is filled by a different hardware clock. The buffer level steers a windowed-sinc resampler by
/// fractions of a percent, so two devices never drift apart into clicks.
/// <para>
/// An adaptive reader also finds the shortest delay that holds. Sound arrives in packets and is read in bursts. What is left
/// after a burst is the reserve, and it can be small as long as packets land well clear of the bursts. When the two clocks
/// drift so close that a packet could come just before or just after a burst, a whole packet more is kept until they part.
/// </para>
/// </summary>
public sealed class DriftReader
{
    /// <summary>What the filter itself holds back, in samples.</summary>
    public const int Lag = Taps / 2;
    // Flat to 21 kHz, and whatever doesn't belong stays 98 dB down, up there as well. Half as long, highs came out 25 dB dirtier.
    const int Taps = 64, Phases = 256; static readonly float[] Table = Build();
    readonly StereoFifo _f; readonly float[] _hl = new float[Taps * 2], _hr = new float[Taps * 2]; int _h; double _pos, _avg; bool _primed; float _gain, _ll, _lr; readonly bool _gappy, _adaptive;
    const int Small = 96, Window = 24000; int _low = int.MaxValue, _seen, _idle, _packet, _reserve = Small; long _young = long.MaxValue, _calm; bool _near = true, _ran;
    public int Target; public long Underruns; public double Ratio = 1; public bool Primed => _primed;
    public DriftReader(StereoFifo f, int target, bool gappy, bool adaptive = false) { _f = f; Target = target; _gappy = gappy; _adaptive = adaptive; }
    static float[] Build()
    {
        var t = new float[(Phases + 1) * Taps];
        for (int p = 0; p <= Phases; p++)
        {
            double sum = 0, fr = (double)p / Phases;
            for (int i = 0; i < Taps; i++)
            {
                double x = i - (Taps / 2 - 1) - fr, w = Kaiser(x / (Taps / 2), 9);
                double c = .98, v = (Math.Abs(x) < 1e-9 ? c : Math.Sin(Math.PI * x * c) / (Math.PI * x)) * w; t[p * Taps + i] = (float)v; sum += v;
            }
            for (int i = 0; i < Taps; i++) t[p * Taps + i] /= (float)sum;
        }
        return t;
    }
    /// <summary>The Kaiser window: u runs from -1 to 1, and a larger b trades a wider slope for less leakage.</summary>
    public static double Kaiser(double u, double b) => Math.Abs(u) >= 1 ? 0 : Bessel(b * Math.Sqrt(1 - u * u)) / Bessel(b);
    static double Bessel(double x) { double s = 1, t = 1; for (int k = 1; k < 40; k++) { t *= x / 2 / k * (x / 2 / k); s += t; } return s; }
    /// <param name="now">Only tests pass a time.</param>
    public void Read(Span<float> l, Span<float> r, long now = 0)
    {
        int n = l.Length, have = _f.Count; if (_adaptive) _packet = Math.Max(_packet, _f.Packet); if (_adaptive) _young = Math.Min(_young, (now != 0 ? now : Stopwatch.GetTimestamp()) - Volatile.Read(ref _f.LastWrite));
        if (!_primed)
        {
            if (have < (_adaptive ? Math.Max(Target, _packet + _reserve) + n : Target)) { _idle = Math.Min(_idle + n, 1 << 20); Decay(l, r); return; }
            // An app that stops playing also stops sending. Only a gap this short means the reserve was too small.
            if (_adaptive && _gappy && _ran && _idle < 4800) { Underruns++; More(); }
            _primed = _ran = true; _avg = have; _gain = 0; _pos = 0; _idle = 0; Watch();
        }
        if (have > Target + 4800) { _f.Skip(have - Target); have = _f.Count; _avg = have; _gain = 0; }
        if (have < n * 1.01 + 2)
        {
            _primed = false;
            if (!_gappy) { Underruns++; if (_adaptive) More(); else Target = Math.Min(Target + 120, 4800); }
            Decay(l, r); return;
        }
        _avg += (have - _avg) * (n / 24000.0); // Less delay can wait: at .001 even held notes don't audibly bend. More of it can't, or the sound breaks up.
        Ratio = 1 + (_adaptive ? Math.Clamp((_avg - Target) * 1e-5, -.004, .001) : Math.Clamp((_avg - Target) * 5e-6, -.004, .004));
        float gs = 1f / n;
        for (int i = 0; i < n; i++)
        {
            _pos += Ratio;
            while (_pos >= 1) { _pos--; _f.Pop(out float a, out float b); _hl[_h] = _hl[_h + Taps] = a; _hr[_h] = _hr[_h + Taps] = b; _h = (_h + 1) % Taps; }
            double ph = _pos * Phases; int p = (int)ph; float fr = (float)(ph - p); int o = p * Taps;
            Vector<float> vl = default, vr = default, vf = new(fr); int vc = Vector<float>.Count;
            for (int k = 0; k < Taps; k += vc)
            {
                var c0 = new Vector<float>(Table, o + k); var c = c0 + (new Vector<float>(Table, o + Taps + k) - c0) * vf;
                vl += c * new Vector<float>(_hl, _h + k); vr += c * new Vector<float>(_hr, _h + k);
            }
            if (_gain < 1) _gain = MathF.Min(1, _gain + gs);
            l[i] = Vector.Sum(vl) * _gain; r[i] = Vector.Sum(vr) * _gain;
        }
        _ll = l[n - 1]; _lr = r[n - 1]; if (_adaptive) Tune(n);
    }
    void Watch() { _low = int.MaxValue; _young = long.MaxValue; _seen = _packet = 0; }
    /// <summary>It ran dry: keep more from now on, and give it back slowly.</summary>
    void More() { _reserve = Math.Min(_reserve + 96, 2400); _calm = 0; Target = Math.Min(Target + 240, 4800); }
    /// <summary>Twice a second, moves the level to where the smallest reserve seen is the one wanted.</summary>
    void Tune(int n)
    {
        _low = Math.Min(_low, _f.Count); if ((_seen += n) < Window) return;
        double age = _young * 1000.0 / Stopwatch.Frequency; _near = age < (_near ? 1.8 : 1.2); if ((_calm += _seen) > Engine.Rate * 60L && _reserve > Small) { _reserve -= 24; _calm = 0; }
        double want = _avg - _low + _reserve + (_near ? _packet : 0); Target = (int)Math.Clamp(want > Target ? want : Target + (want - Target) * .5, Small, 4800); Watch();
    }
    void Decay(Span<float> l, Span<float> r)
    {
        for (int i = 0; i < l.Length; i++) { _ll *= .95f; _lr *= .95f; l[i] = _ll; r[i] = _lr; }
        if (MathF.Abs(_ll) < 1e-9f) _ll = 0; if (MathF.Abs(_lr) < 1e-9f) _lr = 0;
    }
}
