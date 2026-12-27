using System.Numerics;
namespace Tributary.Dsp;

public static class Db
{
    public static float ToLin(float db) => db <= -60 ? 0 : MathF.Pow(10, db / 20);
    public static float Raw(float db) => MathF.Pow(10, db / 20);
    public static float FromLin(float v) => v < 1e-6f ? -120 : 20 * MathF.Log10(v);
    public static float Coef(float ms) => 1 - MathF.Exp(-1f / (MathF.Max(ms, .01f) * .001f * Engine.Rate));
}

/// <summary>Writes a sample as the whole number a device takes: 16 bits, 24 bits, or 24 bits at the top of 32.</summary>
public static class Pcm
{
    public static void Put(Span<byte> to, float v, int bits, float noise = 0)
    {
        double top = bits == 16 ? 32767 : 8388607; int x = (int)Math.Clamp(Math.Round(v * top + noise), -top, top), at = 0;
        if (bits == 32) to[at++] = 0; to[at++] = (byte)x; to[at++] = (byte)(x >> 8); if (bits != 16) to[at] = (byte)(x >> 16);
    }
}

/// <summary>Gain that moves in a straight line across each block, so faders and mutes never click.</summary>
public struct Ramp
{
    float _cur;
    public void Apply(float target, float[] l, float[] r, int n)
    {
        // Limits a full-scale change to roughly 10 ms.
        float next = _cur + Math.Clamp(target - _cur, -.25f, .25f), step = (next - _cur) / n, g = _cur;
        for (int i = 0; i < n; i++) { g += step; l[i] *= g; r[i] *= g; }
        _cur = next;
    }
    public void Mix(float target, float[] l, float[] r, float[] dl, float[] dr, int n)
    {
        float next = _cur + Math.Clamp(target - _cur, -.25f, .25f);
        if (next == 0 && _cur == 0) return;
        float step = (next - _cur) / n, g = _cur;
        for (int i = 0; i < n; i++) { g += step; dl[i] += l[i] * g; dr[i] += r[i] * g; }
        _cur = next;
    }
}

public sealed class Biquad
{
    double b0 = 1, b1, b2, a1, a2, l1, l2, r1, r2;
    public void Set(BandType t, double f, double gainDb, double q)
    {
        f = Math.Clamp(f, 10, Engine.Rate * .49);
        double A = Math.Pow(10, gainDb / 40), w = 2 * Math.PI * f / Engine.Rate, c = Math.Cos(w), al = Math.Sin(w) / (2 * q), a0, s = 2 * Math.Sqrt(A) * al;
        switch (t)
        {
            case BandType.LowShelf:
                b0 = A * (A + 1 - (A - 1) * c + s); b1 = 2 * A * (A - 1 - (A + 1) * c); b2 = A * (A + 1 - (A - 1) * c - s);
                a0 = A + 1 + (A - 1) * c + s; a1 = -2 * (A - 1 + (A + 1) * c); a2 = A + 1 + (A - 1) * c - s; break;
            case BandType.HighShelf:
                b0 = A * (A + 1 + (A - 1) * c + s); b1 = -2 * A * (A - 1 + (A + 1) * c); b2 = A * (A + 1 + (A - 1) * c - s);
                a0 = A + 1 - (A - 1) * c + s; a1 = 2 * (A - 1 - (A + 1) * c); a2 = A + 1 - (A - 1) * c - s; break;
            case BandType.LowPass: b1 = 1 - c; b0 = b2 = b1 / 2; a0 = 1 + al; a1 = -2 * c; a2 = 1 - al; break;
            case BandType.HighPass: b1 = -(1 + c); b0 = b2 = (1 + c) / 2; a0 = 1 + al; a1 = -2 * c; a2 = 1 - al; break;
            case BandType.Notch: b0 = b2 = 1; b1 = -2 * c; a0 = 1 + al; a1 = -2 * c; a2 = 1 - al; break;
            default: b0 = 1 + al * A; b1 = -2 * c; b2 = 1 - al * A; a0 = 1 + al / A; a1 = -2 * c; a2 = 1 - al / A; break;
        }
        b0 /= a0; b1 /= a0; b2 /= a0; a1 /= a0; a2 /= a0;
    }
    public void SetRaw(double B0, double B1, double B2, double A1, double A2) { b0 = B0; b1 = B1; b2 = B2; a1 = A1; a2 = A2; }
    public void Reset() => l1 = l2 = r1 = r2 = 0;
    public void Process(float[] l, float[] r, int n)
    {
        for (int i = 0; i < n; i++) { l[i] = Left(l[i]); r[i] = Right(r[i]); }
        if (Math.Abs(l1) < 1e-20) l1 = l2 = 0; if (Math.Abs(r1) < 1e-20) r1 = r2 = 0;
    }
    public float Left(double x) { double y = b0 * x + l1; l1 = b1 * x - a1 * y + l2; l2 = b2 * x - a2 * y; return (float)y; }
    public float Right(double x) { double y = b0 * x + r1; r1 = b1 * x - a1 * y + r2; r2 = b2 * x - a2 * y; return (float)y; }
}

public sealed class Equalizer
{
    readonly Biquad[] _f = [new(), new(), new(), new(), new(), new()];
    readonly (BandType, float, float, float)[] _last = new (BandType, float, float, float)[6];
    readonly bool[] _was = new bool[6];
    public void Process(EqState s, float[] l, float[] r, int n)
    {
        for (int i = 0; i < 6; i++)
        {
            var b = s.Bands[i]; bool gainType = b.Type is BandType.Bell or BandType.LowShelf or BandType.HighShelf;
            bool on = s.On && b.On && (!gainType || b.Gain != 0);
            if (!on) { _was[i] = false; continue; }
            var k = (b.Type, b.Freq, b.Gain, b.Q);
            if (k != _last[i]) { _f[i].Set(b.Type, b.Freq, b.Gain, b.Q); _last[i] = k; }
            if (!_was[i]) { _f[i].Reset(); _was[i] = true; }
            _f[i].Process(l, r, n);
        }
    }
}

/// <summary>In-place radix-2 complex FFT with precomputed twiddles.</summary>
public sealed class Fft
{
    readonly int _n; readonly float[] _c, _s; readonly int[] _rev;
    public Fft(int n)
    {
        _n = n; _c = new float[n / 2]; _s = new float[n / 2]; _rev = new int[n]; int bits = BitOperations.Log2((uint)n);
        for (int i = 0; i < n / 2; i++) { _c[i] = MathF.Cos(2 * MathF.PI * i / n); _s[i] = -MathF.Sin(2 * MathF.PI * i / n); }
        for (int i = 0; i < n; i++) { int r = 0; for (int b = 0; b < bits; b++) if ((i >> b & 1) != 0) r |= 1 << (bits - 1 - b); _rev[i] = r; }
    }
    public void Run(float[] re, float[] im, bool inverse = false)
    {
        for (int i = 0; i < _n; i++) { int j = _rev[i]; if (j > i) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); } }
        for (int size = 2; size <= _n; size *= 2)
        {
            int h = size / 2, st = _n / size;
            for (int i = 0; i < _n; i += size)
                for (int j = 0, k = 0; j < h; j++, k += st)
                {
                    float c = _c[k], s = inverse ? -_s[k] : _s[k]; int a = i + j, b = a + h;
                    float tr = re[b] * c - im[b] * s, ti = re[b] * s + im[b] * c;
                    re[b] = re[a] - tr; im[b] = im[a] - ti; re[a] += tr; im[a] += ti;
                }
        }
        if (inverse) for (int i = 0; i < _n; i++) { re[i] /= _n; im[i] /= _n; }
    }
}
