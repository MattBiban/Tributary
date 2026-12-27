namespace Tributary.Dsp;

/// <summary>The light noise removal: tracks the noise floor per bin and applies a smoothed Wiener gain. Adds 512 samples (10.7 ms) while on.</summary>
public sealed class Denoiser
{
    const int N = 512, H = 256, B = N / 2 + 1; static readonly Fft F = new(N); static readonly float[] W = MakeWin();
    readonly float[][] _in = [new float[N], new float[N]], _ola = [new float[N], new float[N]], _out = [new float[H], new float[H]];
    readonly float[] _re = new float[N], _im = new float[N], _noise = new float[B], _min = new float[B], _ps = new float[B], _prev = new float[B], _g = new float[B], _gs = new float[B];
    int _p, _frames; bool _was;
    static float[] MakeWin() { var w = new float[N]; for (int i = 0; i < N; i++) w[i] = MathF.Sin(MathF.PI * (i + .5f) / N); return w; }
    void Reset()
    {
        for (int c = 0; c < 2; c++) { Array.Clear(_in[c]); Array.Clear(_ola[c]); Array.Clear(_out[c]); }
        Array.Clear(_prev); Array.Clear(_ps); Array.Fill(_min, float.MaxValue); Array.Fill(_noise, 1e-9f); _p = _frames = 0;
    }
    public void Process(bool on, float amount, float[] l, float[] r, int n)
    {
        if (!on) { _was = false; return; }
        if (!_was) { Reset(); _was = true; }
        for (int i = 0; i < n; i++)
        {
            _in[0][H + _p] = l[i]; _in[1][H + _p] = r[i]; l[i] = _out[0][_p]; r[i] = _out[1][_p];
            if (++_p == H) { _p = 0; Frame(amount); }
        }
    }
    void Frame(float amount)
    {
        // Both channels share one complex FFT: left in the real part, right in the imaginary part.
        for (int i = 0; i < N; i++) { _re[i] = _in[0][i] * W[i]; _im[i] = _in[1][i] * W[i]; }
        F.Run(_re, _im); float floor = Db.Raw(-6 - 34 * amount), over = 1 + 1.5f * amount; _frames++;
        for (int k = 0; k < B; k++)
        {
            int m = (N - k) & (N - 1); float p = (_re[k] * _re[k] + _im[k] * _im[k] + _re[m] * _re[m] + _im[m] * _im[m]) * .5f + 1e-12f;
            _ps[k] = _frames == 1 ? p : _ps[k] * .85f + p * .15f; _min[k] = MathF.Min(_min[k], _ps[k]);
            float est = _min[k] * 1.8f; _noise[k] = _frames < 20 ? est : _noise[k] + (est - _noise[k]) * .08f;
            float post = p / (_noise[k] * over + 1e-12f), prio = .96f * _prev[k] + .04f * MathF.Max(post - 1, 0), g = prio / (1 + prio);
            _prev[k] = g * g * post; _g[k] = MathF.Max(g, floor);
        }
        // The minimum may creep up again, so a fan that starts later is learned within a few seconds.
        for (int k = 0; k < B; k++) _min[k] *= 1.012f;
        for (int k = 0; k < B; k++) _gs[k] = (_g[Math.Max(k - 1, 0)] + 2 * _g[k] + _g[Math.Min(k + 1, B - 1)]) * .25f;
        for (int k = 0; k < N; k++) { float g = _gs[k < B ? k : N - k]; _re[k] *= g; _im[k] *= g; }
        F.Run(_re, _im, true);
        for (int c = 0; c < 2; c++)
        {
            var src = c == 0 ? _re : _im; var o = _ola[c];
            for (int i = 0; i < N; i++) o[i] += src[i] * W[i];
            Array.Copy(o, 0, _out[c], 0, H); Array.Copy(o, H, o, 0, H); Array.Clear(o, H, H); Array.Copy(_in[c], H, _in[c], 0, H);
        }
    }
}

/// <summary>Two crossfaded moving delay taps. Meant for voice.</summary>
public sealed class PitchShifter
{
    const int Size = 4096, Win = 1440; readonly float[] _l = new float[Size], _r = new float[Size]; int _w; float _ph;
    public void Process(float semis, float[] l, float[] r, int n)
    {
        if (MathF.Abs(semis) < .01f) { for (int i = 0; i < n; i++) { _l[_w] = l[i]; _r[_w] = r[i]; _w = (_w + 1) & (Size - 1); } return; }
        float step = (1 - MathF.Pow(2, semis / 12)) / Win;
        for (int i = 0; i < n; i++)
        {
            _l[_w] = l[i]; _r[_w] = r[i]; _ph += step; _ph -= MathF.Floor(_ph); float p2 = _ph + .5f; if (p2 >= 1) p2--;
            float g = MathF.Sin(MathF.PI * _ph); g *= g;
            l[i] = Tap(_l, _ph) * g + Tap(_l, p2) * (1 - g); r[i] = Tap(_r, _ph) * g + Tap(_r, p2) * (1 - g); _w = (_w + 1) & (Size - 1);
        }
    }
    float Tap(float[] b, float ph) { float d = ph * Win + 1; int i = (int)d; float f = d - i; return b[(_w - i) & (Size - 1)] * (1 - f) + b[(_w - i - 1) & (Size - 1)] * f; }
}

public static class Saturator
{
    public static void Process(float drive, float[] l, float[] r, int n)
    {
        if (drive <= 0) return; float k = 1 + drive * 6, m = 1 / MathF.Sqrt(k);
        for (int i = 0; i < n; i++) { l[i] = MathF.Tanh(l[i] * k) * m; r[i] = MathF.Tanh(r[i] * k) * m; }
    }
}

/// <summary>Eight-line feedback delay network with a Householder mix.</summary>
public sealed class Reverb
{
    static readonly int[] Len = [1433, 1601, 1867, 2053, 2251, 2399, 2617, 2797];
    readonly float[][] _d = Len.Select(x => new float[x]).ToArray(); readonly int[] _i = new int[8]; readonly float[] _lp = new float[8]; readonly float[] _pre = new float[8192]; int _pw;
    public void Process(ReverbState s, float[] l, float[] r, int n)
    {
        float t60 = .3f + s.Size * s.Size * 7, damp = .1f + s.Damp * .75f, lev = Db.ToLin(s.Level) * .5f; int pd = (int)(s.PreDelay * 48);
        Span<float> g = stackalloc float[8], y = stackalloc float[8]; for (int k = 0; k < 8; k++) g[k] = MathF.Pow(10, -3f * Len[k] / (t60 * Engine.Rate));
        for (int i = 0; i < n; i++)
        {
            _pre[_pw] = (l[i] + r[i]) * .5f + 1e-18f; float x = _pre[(_pw - pd) & 8191]; _pw = (_pw + 1) & 8191; float sum = 0;
            for (int k = 0; k < 8; k++) { _lp[k] += (_d[k][_i[k]] - _lp[k]) * (1 - damp); y[k] = _lp[k]; sum += y[k]; }
            sum *= .25f;
            for (int k = 0; k < 8; k++) { _d[k][_i[k]] = x * ((k & 1) == 0 ? 1 : -1) + (y[k] - sum) * g[k]; if (++_i[k] == Len[k]) _i[k] = 0; }
            l[i] = (y[0] + y[2] - y[4] + y[6]) * lev; r[i] = (y[1] - y[3] + y[5] + y[7]) * lev;
        }
    }
}

public sealed class Echo
{
    const int Size = 1 << 17; readonly float[] _l = new float[Size], _r = new float[Size]; int _w; float _t = 320, _a, _b;
    public void Process(DelayState s, float[] l, float[] r, int n)
    {
        float lev = Db.ToLin(s.Level), tone = .08f + s.Tone * .9f;
        for (int i = 0; i < n; i++)
        {
            _t += (s.Time - _t) * .0003f; float d = _t * 48; int k = (int)d; float f = d - k;
            float yl = _l[(_w - k) & (Size - 1)] * (1 - f) + _l[(_w - k - 1) & (Size - 1)] * f, yr = _r[(_w - k) & (Size - 1)] * (1 - f) + _r[(_w - k - 1) & (Size - 1)] * f;
            _a += (yl - _a) * tone; _b += (yr - _b) * tone; _a += 1e-18f; _b += 1e-18f;
            if (s.PingPong) { _l[_w] = (l[i] + r[i]) * .5f + _b * s.Feedback; _r[_w] = _a * s.Feedback; }
            else { _l[_w] = l[i] + _a * s.Feedback; _r[_w] = r[i] + _b * s.Feedback; }
            _w = (_w + 1) & (Size - 1); l[i] = yl * lev; r[i] = yr * lev;
        }
    }
}

public sealed class SyncDelay
{
    const int Size = 32768; readonly float[] _l = new float[Size], _r = new float[Size]; int _w;
    public void Process(float ms, float[] l, float[] r, int n)
    {
        int d = (int)(ms * 48);
        for (int i = 0; i < n; i++) { _l[_w] = l[i]; _r[_w] = r[i]; l[i] = _l[(_w - d) & (Size - 1)]; r[i] = _r[(_w - d) & (Size - 1)]; _w = (_w + 1) & (Size - 1); }
    }
}
