using System.Numerics;
namespace Tributary.Dsp;

public sealed class Gate
{
    float _env, _gain = 1; int _hold; bool _open = true; public float Reduction;
    /// <summary>Highest input level since it was last read, for the live graph.</summary>
    public float In;
    public void Process(GateState s, float[] l, float[] r, int n)
    {
        if (!s.On) { _gain = 1; _open = true; Reduction = 0; return; }
        // Closing 4 dB below the opening point stops chatter around the threshold.
        float open = Db.Raw(s.Threshold), close = open * .63f, floor = Db.Raw(s.Range), a = Db.Coef(s.Attack), rel = Db.Coef(s.Release), d = Db.Coef(15);
        int hold = (int)(s.Hold * .001f * Engine.Rate);
        for (int i = 0; i < n; i++)
        {
            float x = MathF.Max(MathF.Abs(l[i]), MathF.Abs(r[i]));
            if (x > In) In = x;
            _env = x > _env ? x : _env + (x - _env) * d;
            if (_env > open) { _open = true; _hold = hold; } else if (_env < close && --_hold <= 0) _open = false;
            float t = _open ? 1 : floor; _gain += (t - _gain) * (t > _gain ? a : rel);
            l[i] *= _gain; r[i] *= _gain;
        }
        Reduction = Db.FromLin(_gain);
    }
}

public sealed class Compressor
{
    float _gr; public float Reduction, In;
    public static float Curve(float db, float thr, float ratio, float knee)
    {
        float o = db - thr, k = 1 / ratio - 1;
        if (knee > 0 && MathF.Abs(o) * 2 <= knee) { float z = o + knee / 2; return k * z * z / (2 * knee); }
        return o > 0 ? k * o : 0;
    }
    public void Process(CompState s, float[] l, float[] r, int n)
    {
        if (!s.On) { _gr = 0; Reduction = 0; return; }
        float a = Db.Coef(s.Attack), rel = Db.Coef(s.Release), mk = Db.Raw(s.Makeup), low = 0;
        for (int i = 0; i < n; i++)
        {
            float x = MathF.Max(MathF.Abs(l[i]), MathF.Abs(r[i])); if (x > In) In = x;
            float t = Curve(Db.FromLin(x), s.Threshold, s.Ratio, s.Knee);
            _gr += (t - _gr) * (t < _gr ? a : rel); if (_gr < low) low = _gr;
            float g = Db.Raw(_gr) * mk * s.Mix + 1 - s.Mix; l[i] *= g; r[i] *= g;
        }
        Reduction = low;
    }
}

/// <summary>Turns down only the band above the split frequency when it gets harsh.</summary>
public sealed class DeEsser
{
    readonly Biquad _hp = new(); float _f, _gr; public float Reduction;
    public void Process(DeessState s, float[] l, float[] r, int n)
    {
        if (!s.On) { Reduction = _gr = 0; return; }
        if (_f != s.Freq) { _f = s.Freq; _hp.Set(BandType.HighPass, _f, 0, .707); }
        float a = Db.Coef(1), rel = Db.Coef(60);
        for (int i = 0; i < n; i++)
        {
            float hl = _hp.Left(l[i]), hr = _hp.Right(r[i]);
            float over = Db.FromLin(MathF.Max(MathF.Abs(hl), MathF.Abs(hr))) - s.Threshold, t = over > 0 ? -MathF.Min(over, s.Amount) : 0;
            _gr += (t - _gr) * (t < _gr ? a : rel);
            float g = Db.Raw(_gr) - 1; l[i] += hl * g; r[i] += hr * g;
        }
        Reduction = _gr;
    }
}

/// <summary>
/// Lookahead brick-wall limiter for the true peak. A sliding minimum followed by a box average of the same length cannot overshoot.
/// </summary>
public sealed class Limiter
{
    public const int Look = 96; const int Taps = 16, Win = Look - Taps / 2; static readonly float[] Between = Build();
    readonly float[] _dl = new float[Look], _dr = new float[Look], _box = new float[Win], _qv = new float[Win + 2], _hl = new float[Taps - 1 + Engine.Block], _hr = new float[Taps - 1 + Engine.Block], _pk = new float[Engine.Block]; readonly long[] _qt = new long[Win + 2];
    int _head, _count, _p, _b; long _t; double _sum = Win; float _rel = 1; public float Reduction;
    public Limiter() => Array.Fill(_box, 1);
    bool _in;
    /// <summary>For optional use on an input: adds no delay at all while it is off.</summary>
    public void Insert(bool on, float ceilingDb, float[] l, float[] r, int n)
    {
        if (!on) { _in = false; Reduction = 0; return; }
        if (!_in) { _in = true; Array.Clear(_dl); Array.Clear(_dr); Array.Clear(_hl); Array.Clear(_hr); Array.Fill(_box, 1); _sum = Win; _rel = 1; _head = _count = _p = _b = 0; }
        Process(true, ceilingDb, l, r, n);
    }
    /// <summary>The weights that give the wave a quarter, half and three quarters of the way between two samples.</summary>
    static float[] Build()
    {
        var t = new float[3 * Taps];
        for (int p = 0; p < 3; p++)
        {
            double sum = 0; for (int k = 0; k < Taps; k++) { double x = k - (Taps / 2 - 1) - (p + 1) / 4.0, v = Math.Sin(Math.PI * x) / (Math.PI * x) * DriftReader.Kaiser(x / (Taps / 2), 5); t[p * Taps + k] = (float)v; sum += v; }
            for (int k = 0; k < Taps; k++) t[p * Taps + k] /= (float)sum;
        }
        return t;
    }
    /// <summary>The highest point of the wave around each sample, between the samples too. That is what a converter plays, and it can be 3 dB above them.</summary>
    void Peaks(float[] h, float[] x, int n)
    {
        Array.Copy(x, 0, h, Taps - 1, n); int i = 0, vc = Vector<float>.Count;
        for (; i < n; i += vc)
        {
            if (i + vc > n) { if (n < vc) { for (; i < n; i++) { float m = MathF.Abs(h[i + Taps / 2 - 1]); for (int p = 0; p < 3; p++) { float y = 0; for (int k = 0; k < Taps; k++) y += Between[p * Taps + k] * h[i + k]; m = MathF.Max(m, MathF.Abs(y)); } _pk[i] = MathF.Max(_pk[i], m); } break; } i = n - vc; }
            var top = Vector.Max(new Vector<float>(_pk, i), Vector.Abs(new Vector<float>(h, i + Taps / 2 - 1)));
            for (int p = 0; p < 3; p++) { Vector<float> y = default; for (int k = 0; k < Taps; k++) y += new Vector<float>(h, i + k) * Between[p * Taps + k]; top = Vector.Max(top, Vector.Abs(y)); }
            top.CopyTo(_pk, i);
        }
        Array.Copy(h, n, h, 0, Taps - 1);
    }
    public void Process(bool on, float ceilingDb, float[] l, float[] r, int n)
    {
        float c = Db.Raw(ceilingDb), rc = Db.Coef(80), low = 1; Array.Clear(_pk, 0, n); Peaks(_hl, l, n); Peaks(_hr, r, n);
        for (int i = 0; i < n; i++, _t++)
        {
            // The peaks come in half a filter late, so the window over them is that much shorter than the delay.
            float pk = _pk[i], want = on && pk > c ? c / pk : 1;
            while (_count > 0 && _qv[(_head + _count - 1) % (Win + 2)] >= want) _count--;
            int tail = (_head + _count++) % (Win + 2); _qv[tail] = want; _qt[tail] = _t;
            while (_qt[_head] < _t - Win) { _head = (_head + 1) % (Win + 2); _count--; }
            float min = _qv[_head]; _rel = min < _rel ? min : _rel + (min - _rel) * rc;
            _sum += _rel - _box[_b]; _box[_b] = _rel; if (++_b == Win) { _b = 0; double z = 0; foreach (var v in _box) z += v; _sum = z; }
            float g = (float)(_sum / Win), ol = _dl[_p], or = _dr[_p]; _dl[_p] = l[i]; _dr[_p] = r[i]; if (++_p == Look) _p = 0;
            if (g < low) low = g;
            l[i] = ol * g; r[i] = or * g;
            if (on) { l[i] = Math.Clamp(l[i], -c, c); r[i] = Math.Clamp(r[i], -c, c); }
        }
        Reduction = Db.FromLin(low);
    }
}

public sealed class Ducker
{
    float _g; public float Reduction => _g;
    public float Next(DuckState s, float keyDb, int n)
    {
        float t = s.On && keyDb > s.Threshold ? -s.Depth : 0, ms = t < _g ? s.Attack : s.Release;
        _g += (t - _g) * (1 - MathF.Exp(-n / (ms * .001f * Engine.Rate))); if (t == 0 && _g > -.01f) _g = 0;
        return Db.Raw(_g);
    }
}

/// <summary>ITU-R BS.1770 loudness: momentary, short-term and gated integrated.</summary>
public sealed class Loudness
{
    readonly Biquad _a = new(), _b = new(); readonly float[] _l = new float[Engine.Block], _r = new float[Engine.Block];
    readonly double[] _ring = new double[30]; readonly long[] _hist = new long[800]; readonly double[] _pow = new double[800];
    double _acc; int _n, _i, _filled; volatile bool _reset;
    public float Momentary = -120, ShortTerm = -120, Integrated = -120;
    public Loudness()
    {
        _a.SetRaw(1.53512485958697, -2.69169618940638, 1.19839281085285, -1.69065929318241, .73248077421585);
        _b.SetRaw(1, -2, 1, -1.99004745483398, .99007225036621);
        for (int i = 0; i < 800; i++) _pow[i] = Math.Pow(10, (-70 + i * .1 + .05 + .691) / 10);
    }
    public void Reset() => _reset = true;
    static float Lufs(double p) => p < 1e-12 ? -120 : (float)(-.691 + 10 * Math.Log10(p));
    public void Process(float[] l, float[] r, int n)
    {
        if (_reset) { _reset = false; Array.Clear(_hist); Integrated = -120; }
        Array.Copy(l, _l, n); Array.Copy(r, _r, n); _a.Process(_l, _r, n); _b.Process(_l, _r, n);
        for (int i = 0; i < n; i++) _acc += (double)_l[i] * _l[i] + (double)_r[i] * _r[i];
        if ((_n += n) < Engine.Rate / 10) return;
        _ring[_i] = _acc / _n; _i = (_i + 1) % 30; if (_filled < 30) _filled++; _acc = 0; _n = 0;
        double m = 0, s = 0; for (int k = 1; k <= 30; k++) { double v = _ring[(_i - k + 30) % 30]; s += v; if (k <= 4) m += v; }
        Momentary = Lufs(m / 4); ShortTerm = Lufs(s / 30);
        if (_filled < 4 || Momentary < -70) return;
        _hist[Math.Clamp((int)((Momentary + 70) * 10), 0, 799)]++;
        double p = 0; long c = 0; for (int k = 0; k < 800; k++) { p += _hist[k] * _pow[k]; c += _hist[k]; }
        int g = Math.Clamp((int)((Lufs(p / c) - 10 + 70) * 10), 0, 799); p = 0; c = 0;
        for (int k = g; k < 800; k++) { p += _hist[k] * _pow[k]; c += _hist[k]; }
        if (c > 0) Integrated = Lufs(p / c);
    }
}
