using System.Numerics;
using Tributary.Audio;
namespace Tributary.Dsp;

/// <summary>
/// Keeps the voice and takes out everything else, typing, fans and other people included. <see cref="VoiceNetwork"/> decides what
/// is voice, 100 times a second, on a thread of its own: the mixer hands over sound and picks up what is ready, and never waits.
/// <para>Best lets the network look 40 ms ahead and repairs the voice as well; Quick uses what it knows at once. On top come 20 ms
/// for the spectrum and a few for the thread. If that thread ever comes late, it gets a little more time from then on.</para>
/// </summary>
public sealed class VoiceCleaner : IDisposable
{
    const int Hop = 480, Size = 2 * Hop, Bins = VoiceNetwork.Bins, Low = VoiceNetwork.Low, Order = VoiceNetwork.Order, Ring = 8192, Ahead = 4;
    static readonly float[] Window = MakeWindow();
    static float[] MakeWindow() { var w = new float[Size]; for (int i = 0; i < Size; i++) { double s = Math.Sin(.5 * Math.PI * (i + .5) / Hop); w[i] = (float)Math.Sin(.5 * Math.PI * s * s); } return w; }

    // ---- Shared by both threads. Positions count samples since the start and only grow; each has one writer.
    readonly float[] _mid = new float[Ring], _side = new float[Ring], _outL = new float[Ring], _outR = new float[Ring]; readonly AutoResetEvent _go = new(false); readonly Thread _thread; volatile bool _stop, _warm;
    long _written, _done, _start; int _epoch; volatile bool _best; volatile float _amount, _studio;
    // ---- The mixer's side.
    long _at; int _margin; bool _live, _slow, _slowBest; float _wet, _ll, _lr, _score;
    /// <summary>How long the voice is held back.</summary>
    public float DelayMs => _live ? (Size + (_best ? Ahead * Hop : 0) + _margin) / 48f : 0;
    /// <summary>How often the network wasn't done in time.</summary>
    public long Late { get; private set; }
    /// <summary>This PC can't keep up. The light filter does the work then, until noise removal is switched on again.</summary>
    public bool TooSlow(bool best) => _slow && (best || !_slowBest);
    /// <summary>Everything handed over so far is done. For tests, which run faster than sound.</summary>
    public bool Idle => _warm && (!_live || Volatile.Read(ref _done) + Hop > _at);

    public VoiceCleaner() { _thread = new Thread(Work) { IsBackground = true, Name = "Noise removal" }; _thread.Start(); }

    /// <param name="on">Whether this cleaner is wanted at all. Switching takes one block, so it doesn't click.</param>
    /// <param name="studio">How much <see cref="Studio"/> works on the voice that is left.</param>
    public void Process(bool on, bool best, float amount, float[] l, float[] r, int n, float studio = 0)
    {
        if (!on) { _slow = false; if (!_live) return; } else if (!_warm) return; else if (!_live || best != _best) Begin(best);
        _amount = amount; _studio = studio; int m = Ring - 1; for (int i = 0; i < n; i++) { int k = (int)(_at + i) & m; _mid[k] = (l[i] + r[i]) * .5f; _side[k] = (l[i] - r[i]) * .5f; }
        long from = _at - Hop - _margin; bool full = _at / Hop != (_at + n) / Hop; _at += n; Volatile.Write(ref _written, _at); if (full) _go.Set();
        // Until the first cleaned sound is there, the sound passes as it is.
        if (from < _start + Hop * (_best ? Ahead + 1 : 1)) { if (!on) _live = false; return; }
        _score *= .9998f;
        if (Volatile.Read(ref _done) < from + n)
        {
            for (int i = 0; i < n; i++) { _ll *= .95f; _lr *= .95f; l[i] = _ll; r[i] = _lr; }
            // Half a hop is enough where sound comes in short pieces. Finding out that it isn't doesn't count.
            if (_margin >= Hop) Late++; _wet = 0; _score++; if (_margin < 3 * Hop) _margin += Hop / 2; else if (_score > 12) { _slow = true; _slowBest = best; _live = false; } if (!on) _live = false; return;
        }
        // It fades in from the plain sound the first time, and from nothing after coming late.
        float to = on ? 1 : 0, step = (to - _wet) / n, plain = _wet == 0 && _ll == 0 && _lr == 0 || !on ? 1 : 0;
        for (int i = 0; i < n; i++) { int k = (int)(from + i) & m; _wet += step; float d = (1 - _wet) * plain; l[i] = l[i] * d + _outL[k] * _wet; r[i] = r[i] * d + _outR[k] * _wet; }
        _wet = to; _ll = l[n - 1]; _lr = r[n - 1]; if (!on) _live = false;
    }
    void Begin(bool best) { _best = best; _live = true; _wet = _ll = _lr = _score = 0; _margin = Hop / 2; Volatile.Write(ref _start, (_at + Hop - 1) / Hop * Hop); Volatile.Write(ref _epoch, _epoch + 1); }

    // ---- The network's side.
    VoiceNetwork _net = null!; Studio _desk = null!; readonly Spectrum _dft = new(); readonly float[] _re = new float[Size], _im = new float[Size], _olaM = new float[Size], _olaS = new float[Size], _lastM = new float[Hop], _lastS = new float[Hop], _newM = new float[Hop], _newS = new float[Hop], _sumR = new float[Bins], _sumI = new float[Bins];
    readonly float[][] _mr = Five(Bins), _mi = Five(Bins), _sr = Five(Bins), _si = Five(Bins), _pr = Five(Bins), _pi = Five(Bins), _co = Five(Low * Order * 2); int _t, _quiet;
    static float[][] Five(int n) => [new float[n], new float[n], new float[n], new float[n], new float[n]];
    void Work()
    {
        _net = new(); _desk = new(); int mine = 0; long pos = 0;
        // The first runs also compile the code, which takes far longer than a frame may.
        for (int i = 0; i < 4; i++) { _newM[i] = .01f; Frame(true, .5f, .5f); } Clear(); _desk.Forget(); _warm = true; var mm = Native.ProAudio();
        while (true)
        {
            _go.WaitOne(); if (_stop) break;
            while (!_stop)
            {
                int epoch = Volatile.Read(ref _epoch); if (epoch != mine) { mine = epoch; pos = Volatile.Read(ref _start); Clear(); _desk.Forget(); }
                long have = Volatile.Read(ref _written) - pos; if (have < Hop) break;
                if (have > Ring - 2 * Size) { pos += have / Hop * Hop - Hop; Clear(); Array.Clear(_outL); Array.Clear(_outR); }
                float peak = 0; for (int i = 0; i < Hop; i++) { int k = (int)(pos + i) & (Ring - 1); _newM[i] = _mid[k]; _newS[i] = _side[k]; peak = MathF.Max(peak, MathF.Abs(_newM[i]) + MathF.Abs(_newS[i])); }
                // Nothing at all for half a second: nothing to do either, until there is.
                _quiet = peak < 1e-7f ? _quiet + 1 : 0; int at = (int)pos & (Ring - 1);
                if (_quiet > 50) for (int i = 0; i < Hop; i++) _outL[at + i & (Ring - 1)] = _outR[at + i & (Ring - 1)] = 0;
                else { Frame(_best, _amount, _studio); for (int i = 0; i < Hop; i++) { int k = at + i & (Ring - 1); _outL[k] = _olaM[i] + _olaS[i]; _outR[k] = _olaM[i] - _olaS[i]; } Shift(_olaM); Shift(_olaS); }
                pos += Hop; Volatile.Write(ref _done, pos);
            }
        }
        Native.Revert(mm);
    }
    static void Shift(float[] x) { Array.Copy(x, Hop, x, 0, Hop); Array.Clear(x, Hop, Hop); }
    void Clear() { _net.Reset(); _t = _quiet = 0; foreach (var a in new[] { _olaM, _olaS, _lastM, _lastS }) Array.Clear(a); foreach (var h in new[] { _mr, _mi, _sr, _si, _pr, _pi, _co }) foreach (var a in h) Array.Clear(a); }

    /// <summary>Takes the next 10 ms from _newM and _newS and adds the result to _olaM and _olaS, whose first half is then finished.</summary>
    void Frame(bool best, float amount, float studio)
    {
        for (int i = 0; i < Hop; i++) { _re[i] = _lastM[i] * Window[i]; _im[i] = _lastS[i] * Window[i]; _re[Hop + i] = _newM[i] * Window[Hop + i]; _im[Hop + i] = _newS[i] * Window[Hop + i]; _lastM[i] = _newM[i]; _lastS[i] = _newS[i]; }
        // One complex transform carries both: what is the same left and right in the real part, the difference in the imaginary part.
        _dft.Run(_re, _im); _t = (_t + 1) % 5; int now = _t, two = (now + 3) % 5, four = (now + 1) % 5; float[] mr = _mr[now], mi = _mi[now], sr = _sr[now], si = _si[now]; float wide = 0;
        for (int k = 0; k < Bins; k++) { int q = k == 0 ? 0 : Size - k; mr[k] = (_re[k] + _re[q]) * .5f; mi[k] = (_im[k] - _im[q]) * .5f; sr[k] = (_im[k] + _im[q]) * .5f; si[k] = (_re[q] - _re[k]) * .5f; }
        _net.Run(mr, mi, best); var mask = _net.Mask; float[] xr = mr, xi = mi;
        if (!best) for (int k = 0; k < Bins; k++) { _sumR[k] = mr[k] * mask[k]; _sumI[k] = mi[k] * mask[k]; }
        else
        {
            float[] fr = _mr[two], fi = _mi[two], pr = _pr[now], pi = _pi[now]; for (int k = 0; k < Bins; k++) { pr[k] = fr[k] * mask[k]; pi[k] = fi[k] * mask[k]; }
            _net.Filter.CopyTo(_co[now]); var co = _co[two]; xr = _mr[four]; xi = _mi[four]; sr = _sr[four]; si = _si[four]; Array.Copy(_pr[two], _sumR, Bins); Array.Copy(_pi[two], _sumI, Bins); Array.Clear(_sumR, 0, Low); Array.Clear(_sumI, 0, Low);
            for (int j = 0; j < Order; j++) { float[] a = _pr[(four + j) % 5], b = _pi[(four + j) % 5]; for (int k = 0; k < Low; k++) { float c = co[k * 10 + j * 2], s = co[k * 10 + j * 2 + 1]; _sumR[k] += a[k] * c - b[k] * s; _sumI[k] += a[k] * s + b[k] * c; } }
        }
        float keep = amount >= 1 ? 0 : Db.Raw(-6 - 34 * amount); for (int k = 0; k < Bins; k++) { wide += sr[k] * sr[k] + si[k] * si[k]; _sumR[k] += (xr[k] - _sumR[k]) * keep; _sumI[k] += (xi[k] - _sumI[k]) * keep; }
        bool shape = _desk.Next(_sumR, _sumI, studio);
        for (int k = 0; k < Bins; k++)
        {
            float a = _sumR[k], b = _sumI[k], c = 0, d = 0;
            // The network hears one channel. What differs between left and right goes down as much as what they share.
            if (wide > 1e-9f) { float g = MathF.Min(1, MathF.Sqrt((a * a + b * b) / (xr[k] * xr[k] + xi[k] * xi[k] + 1e-12f))); c = sr[k] * g; d = si[k] * g; }
            if (shape) { float g = _desk.Gain[k]; a *= g; b *= g; c *= g; d *= g; }
            // Swapped real and imaginary parts turn the transform around.
            int q = k == 0 ? 0 : Size - k; _im[k] = a - d; _re[k] = b + c; if (q == k || k == Hop) { _im[k] = a; _re[k] = c; } else { _im[q] = a + d; _re[q] = c - b; }
        }
        _dft.Run(_re, _im); for (int i = 0; i < Size; i++) { float w = Window[i] / Size; _olaM[i] += _im[i] * w; _olaS[i] += _re[i] * w; }
    }
    public void Dispose() { _stop = true; _go.Set(); }

    /// <summary>The Fourier transform of 960 complex samples: 15 of 64, put together with 15 x 15 turns.</summary>
    sealed class Spectrum
    {
        static readonly Fft F = new(64); static readonly float[] Cos = Table(Math.Cos), Sin = Table(x => -Math.Sin(x)); static float[] Table(Func<double, double> f) { var t = new float[15 * Size]; for (int b = 0; b < 15; b++) for (int k = 0; k < Size; k++) t[b * Size + k] = (float)f(2 * Math.PI * (b * k % Size) / Size); return t; }
        readonly float[][] _r = new float[15][], _i = new float[15][]; public Spectrum() { for (int b = 0; b < 15; b++) { _r[b] = new float[64]; _i[b] = new float[64]; } }
        public void Run(float[] re, float[] im)
        {
            for (int b = 0; b < 15; b++) { float[] x = _r[b], y = _i[b]; for (int a = 0; a < 64; a++) { x[a] = re[15 * a + b]; y[a] = im[15 * a + b]; } F.Run(x, y); }
            Array.Clear(re); Array.Clear(im); int v = Vector<float>.Count;
            for (int q = 0; q < Size; q += 64)
                for (int b = 0; b < 15; b++)
                {
                    float[] x = _r[b], y = _i[b]; int t = b * Size + q;
                    for (int k = 0; k < 64; k += v) { Vector<float> c = new(Cos, t + k), s = new(Sin, t + k), xr = new(x, k), xi = new(y, k); (new Vector<float>(re, q + k) + xr * c - xi * s).CopyTo(re, q + k); (new Vector<float>(im, q + k) + xr * s + xi * c).CopyTo(im, q + k); }
                }
        }
    }
}
