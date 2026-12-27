using System.Numerics;
namespace Tributary.Dsp;

/// <summary>
/// Turns the mixer's 48 kHz into the rate a device runs at, by an exact fraction, so nothing drifts. A windowed-sinc filter
/// keeps everything up to 20 kHz as it is and removes the mirror images above that. It delays the sound by 0.7 ms.
/// </summary>
public sealed class RateConverter
{
    const int Taps = 64; readonly int _up, _down; readonly float[] _table, _hl = new float[Taps * 2], _hr = new float[Taps * 2]; int _h, _pos;
    public const float DelayMs = Taps / 2 * 1000f / Engine.Rate;
    public RateConverter(int rate)
    {
        int a = rate, b = Engine.Rate; while (b != 0) (a, b) = (b, a % b); _up = rate / a; _down = Engine.Rate / a; _table = new float[_up * Taps];
        for (int p = 0; p < _up; p++)
        {
            double sum = 0, fr = (double)p / _up; const double cut = 22000.0 / (Engine.Rate / 2);
            for (int i = 0; i < Taps; i++)
            {
                double x = i - (Taps / 2 - 1) - fr, u = x / (Taps / 2), w = Math.Abs(u) >= 1 ? 0 : .42 + .5 * Math.Cos(Math.PI * u) + .08 * Math.Cos(2 * Math.PI * u);
                double v = (Math.Abs(x) < 1e-9 ? cut : Math.Sin(Math.PI * x * cut) / (Math.PI * x)) * w; _table[p * Taps + i] = (float)v; sum += v;
            }
            for (int i = 0; i < Taps; i++) _table[p * Taps + i] /= (float)sum;
        }
    }
    /// <summary>How many samples of the mixer the next n samples for the device take.</summary>
    public int Need(int n) => (int)((_pos + (long)n * _down) / _up);
    /// <summary>Reads exactly Need(n) samples and writes n, the length of the output.</summary>
    public void Run(ReadOnlySpan<float> l, ReadOnlySpan<float> r, Span<float> ol, Span<float> or)
    {
        int at = 0, vc = Vector<float>.Count;
        for (int i = 0; i < ol.Length; i++)
        {
            for (_pos += _down; _pos >= _up; _pos -= _up, at++) { _hl[_h] = _hl[_h + Taps] = l[at]; _hr[_h] = _hr[_h + Taps] = r[at]; _h = (_h + 1) % Taps; }
            Vector<float> vl = default, vr = default; int o = _pos * Taps;
            for (int k = 0; k < Taps; k += vc) { var c = new Vector<float>(_table, o + k); vl += c * new Vector<float>(_hl, _h + k); vr += c * new Vector<float>(_hr, _h + k); }
            ol[i] = Vector.Sum(vl); or[i] = Vector.Sum(vr);
        }
    }
}
