using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
namespace Tributary.Dsp;

/// <summary>
/// DPDFNet, the network that tells a voice from everything else (Ceva, Apache License 2.0, see THIRD-PARTY-NOTICES.md). It looks
/// at 10 ms of sound at a time, as a spectrum of 481 bins, and remembers what came before. Written out by hand instead of run by
/// a general library: that takes no 14 MB runtime, allocates nothing, and is faster. tools/voice-model/convert.py makes voice.bin.
/// <para>Everything with a frequency axis is stored bin by bin, 64 channels side by side, so eight of them fit one instruction.</para>
/// </summary>
public sealed unsafe class VoiceNetwork
{
    public const int Bins = 481, Low = 96, Order = 5;
    const MethodImplOptions Fast = MethodImplOptions.AggressiveOptimization;

    // ---- The numbers it learned, shared by every microphone.
    readonly struct Dense(int inputs, int outputs, float* w, float* b) { public readonly int In = inputs, Out = outputs; public readonly float* W = w, B = b; }
    readonly struct Grouped(int groups, int inputs, int outputs, float* w, float* b) { public readonly int Groups = groups, In = inputs, Out = outputs; public readonly float* W = w, B = b; }
    readonly struct Block(Dense[] intra, Dense join, float* norm1, Dense[] inter, Dense last, float* norm2) { public readonly Dense[] Intra = intra, Inter = inter; public readonly Dense Join = join, Last = last; public readonly float* Norm1 = norm1, Norm2 = norm2; }
    sealed class Weights
    {
        readonly float[] _all; readonly byte[] _file; float* _at; int _pos = 4;
        public readonly float* LoudInit, ToneInit, Spread; public readonly Dense First, ToneFirst; public readonly float*[] Down = new float*[4]; public readonly Dense[] DownMix = new Dense[4]; public readonly Block[] Loud, Tone; public readonly Dense ToneMix;
        public readonly Grouped ToneIn, LoudIn, EncIn, EncOut, MaskIn, MaskOut, MaskSpread, FilterIn, FilterSkip, FilterOut; public readonly Dense[] Enc, Mask1, Mask2, Filter1, Filter2;
        public readonly float*[] Side = new float*[4], SideBias = new float*[4]; public readonly float*[][] Up = new float*[3][]; public readonly Dense[] UpMix = new Dense[3]; public readonly float* Last, LastBias, PathA, PathB, Path, PathBias;
        public Weights()
        {
            using var s = typeof(VoiceNetwork).Assembly.GetManifestResourceStream("voice") ?? throw new InvalidOperationException("The voice model is missing."); _file = new byte[s.Length]; s.ReadExactly(_file);
            _all = GC.AllocateUninitializedArray<float>(_file.Length / 2 + 8, pinned: true); _at = (float*)Marshal.UnsafeAddrOfPinnedArrayElement(_all, 0); while (((long)_at & 31) != 0) _at++;
            LoudInit = Small(Bins); ToneInit = Small(Low); Spread = Small(Bins); First = D(9, 64); for (int i = 0; i < 3; i++) { Down[i] = Small(192); DownMix[i] = D(64, 64); } Loud = [Blk(), Blk()];
            ToneFirst = D(18, 64); ToneMix = D(64, 64); Down[3] = Small(192); DownMix[3] = D(64, 64); Tone = [Blk(), Blk()];
            ToneIn = G(32, 96, 16); LoudIn = G(32, 80, 16); EncIn = G(16, 64, 16); Enc = Cell(256); EncOut = G(16, 16, 32);
            MaskIn = G(16, 32, 16); Mask1 = Cell(256); Mask2 = Cell(256); MaskOut = G(16, 16, 32); MaskSpread = G(32, 16, 80);
            for (int i = 0; i < 3; i++) { Side[i] = Small(64); SideBias[i] = Small(64); Up[i] = new float*[i == 2 ? 3 : 2]; for (int k = 0; k < Up[i].Length; k++) Up[i][k] = Small(192); UpMix[i] = D(64, 64); }
            Side[3] = Small(64); SideBias[3] = Small(64); Last = Small(192); LastBias = Small(1);
            FilterIn = G(8, 64, 32); Filter1 = Cell(256); Filter2 = Cell(256); FilterSkip = G(16, 32, 16); PathA = Small(5 * 5 * 32); PathB = Small(5 * 5 * 32); Path = Small(100); PathBias = Small(10); FilterOut = G(16, 16, 60);
            if (_pos != _file.Length) throw new InvalidOperationException("The voice model doesn't fit this version."); _file = [];
        }
        float* Next(int n) { var p = _at; _at += n + 7 & ~7; return p; }
        float* Small(int n) { var p = Next(n); MemoryMarshal.Cast<byte, float>(_file.AsSpan(_pos, n * 4)).CopyTo(new Span<float>(p, n)); _pos += n * 4; return p; }
        float* Big(int n) { var p = Next(n); var h = MemoryMarshal.Cast<byte, Half>(_file.AsSpan(_pos, n * 2)); for (int i = 0; i < n; i++) p[i] = (float)h[i]; _pos += n * 2; return p; }
        Dense D(int i, int o) => new(i, o, Big(i * o), Small(o)); Grouped G(int g, int i, int o) => new(g, i, o, Big(g * i * o), Small(g * o)); Dense[] Cell(int h) => [D(h, 3 * h), D(h, 3 * h)];
        Block Blk() => new([D(64, 192), D(64, 192), D(64, 192), D(64, 192)], D(128, 64), Small(128), Cell(64), D(64, 64), Small(128));
    }
    static Weights? _shared; static readonly Lock Gate = new(); readonly Weights _w;

    // ---- What one microphone remembers, and room to work in.
    readonly float[] _memory; float* _free;
    readonly float* _loudAvg, _toneAvg, _loudPast, _tonePast, _pathPast, _hLoud, _hTone, _hEnc, _hMask1, _hMask2, _hFilter1, _hFilter2; readonly long _kept;
    readonly float* _in, _e0, _e1, _e2, _e3, _c0, _c1, _t1, _t2, _t3, _t4, _emb; readonly float[] _mask = new float[Bins], _coef = new float[Low * Order * 2]; int _turn;
    /// <summary>How much of each bin is voice, 0 to 1. It fits the frame of two frames ago best, and the newest well.</summary>
    public ReadOnlySpan<float> Mask => _mask;
    /// <summary>For each of the lowest 96 bins, five complex factors for five masked frames in a row. They fit the frames up to two later than this one.</summary>
    public ReadOnlySpan<float> Filter => _coef;

    public VoiceNetwork()
    {
        lock (Gate) _w = _shared ??= new(); _memory = GC.AllocateArray<float>(190000, pinned: true); _free = (float*)Marshal.UnsafeAddrOfPinnedArrayElement(_memory, 0); while (((long)_free & 31) != 0) _free++; var start = _free;
        _loudAvg = Room(Bins); _toneAvg = Room(Low); _loudPast = Room(3 * 488); _tonePast = Room(3 * 2 * Low); _pathPast = Room(5 * Low * 64); _hLoud = Room(2 * 40 * 64); _hTone = Room(2 * 48 * 64); _hEnc = Room(256); _hMask1 = Room(256); _hMask2 = Room(256); _hFilter1 = Room(256); _hFilter2 = Room(256); _kept = _free - start;
        _in = Room(480 * 9); _e0 = Room(480 * 64); _e1 = Room(160 * 64); _e2 = Room(80 * 64); _e3 = Room(40 * 64); _c0 = Room(Low * 64); _c1 = Room(48 * 64); _t1 = Room(480 * 64); _t2 = Room(160 * 64); _t3 = Room(48 * 192); _t4 = Room(48 * 192); _emb = Room(1024); Reset();
    }
    float* Room(int n) { var p = _free; _free += n + 7 & ~7; return p; }
    public void Reset() { new Span<float>(_loudAvg, (int)_kept).Clear(); Buffer.MemoryCopy(_w.LoudInit, _loudAvg, Bins * 4, Bins * 4); Buffer.MemoryCopy(_w.ToneInit, _toneAvg, Low * 4, Low * 4); _turn = 0; }

    /// <summary>Takes the spectrum of the next 10 ms and works out <see cref="Mask"/>, and <see cref="Filter"/> if that is wanted.</summary>
    [MethodImpl(Fast)]
    public void Run(ReadOnlySpan<float> re, ReadOnlySpan<float> im, bool filter)
    {
        var w = _w; int now = _turn; _turn = (_turn + 1) % 15; int now3 = now % 3, old3 = (now + 1) % 3, mid3 = (now + 2) % 3;
        // Loudness of every bin, against its own average of the last half second.
        float* loud = _loudPast + now3 * 488 + 1;
        for (int k = 0; k < Bins; k++) { float a = re[k] / 960, b = im[k] / 960, db = 10 * MathF.Log10(MathF.Sqrt(a * a + b * b) + 1e-10f); _loudAvg[k] = _loudAvg[k] * .98f + db * .02f; loud[k] = (db - _loudAvg[k]) / w.Spread[k]; }
        loud[-1] = loud[480] = 0; int* age = stackalloc int[3] { old3, mid3, now3 };
        for (int f = 0; f < 480; f++) for (int t = 0; t < 3; t++) { float* p = _loudPast + age[t] * 488 + f; _in[f * 9 + t * 3] = p[0]; _in[f * 9 + t * 3 + 1] = p[1]; _in[f * 9 + t * 3 + 2] = p[2]; }
        Apply(w.First, _in, 480, _e0); Relu(_e0, 480 * 64); Step(w.Down[0], _e0, 480, 3, _t1); Apply(w.DownMix[0], _t1, 160, _e1); Relu(_e1, 160 * 64);
        Step(w.Down[1], _e1, 160, 2, _t1); Apply(w.DownMix[1], _t1, 80, _e2); Relu(_e2, 80 * 64); Step(w.Down[2], _e2, 80, 2, _t1); Apply(w.DownMix[2], _t1, 40, _e3); Relu(_e3, 40 * 64);
        // The lowest 96 bins, up to 4.8 kHz, with their phase.
        float* tone = _tonePast + now3 * 2 * Low;
        for (int k = 0; k < Low; k++) { float a = re[k] / 960, b = im[k] / 960; _toneAvg[k] = _toneAvg[k] * .98f + MathF.Sqrt(a * a + b * b) * .02f; float g = 1 / MathF.Sqrt(_toneAvg[k] + 1e-12f); tone[k] = a * g; tone[Low + k] = b * g; }
        for (int f = 0; f < Low; f++) for (int t = 0; t < 3; t++) for (int k = -1; k < 2; k++) { float* p = _tonePast + age[t] * 2 * Low + f + k; bool inside = f + k is >= 0 and < Low; _in[f * 18 + t * 3 + k + 1] = inside ? p[0] : 0; _in[f * 18 + 9 + t * 3 + k + 1] = inside ? p[Low] : 0; }
        Apply(w.ToneFirst, _in, Low, _t1); Apply(w.ToneMix, _t1, Low, _c0); Relu(_c0, Low * 64); Step(w.Down[3], _c0, Low, 2, _t1); Apply(w.DownMix[3], _t1, 48, _c1); Relu(_c1, 48 * 64);
        // Both run over all bins, then over time.
        Buffer.MemoryCopy(_e3, _t2, 40 * 256, 40 * 256); for (int i = 0; i < 2; i++) Both(w.Loud[i], _t2, 40, _hLoud + i * 40 * 64);
        Apply(w.LoudIn, _t2, _emb); for (int i = 0; i < 2; i++) Both(w.Tone[i], _c1, 48, _hTone + i * 48 * 64); Apply(w.ToneIn, _c1, _emb + 512); Relu(_emb, 1024);
        Apply(w.EncIn, _emb, _t1); Relu(_t1, 256); Cell(w.Enc, _t1, 1, _hEnc); Apply(w.EncOut, _hEnc, _emb); Relu(_emb, 512);
        // The mask, from the summary back up to all bins, with the details of the way down.
        Apply(w.MaskIn, _emb, _t1); Relu(_t1, 256); Cell(w.Mask1, _t1, 1, _hMask1); Cell(w.Mask2, _hMask1, 1, _hMask2); Apply(w.MaskOut, _hMask2, _t1); Relu(_t1, 512); Apply(w.MaskSpread, _t1, _t2); Relu(_t2, 2560);
        AddSide(0, _e3, _t2, 40); Widen(w.Up[0], _t2, 40, _t1); Apply(w.UpMix[0], _t1, 80, _t2); Relu(_t2, 80 * 64);
        AddSide(1, _e2, _t2, 80); Widen(w.Up[1], _t2, 80, _t1); Apply(w.UpMix[1], _t1, 160, _t2); Relu(_t2, 160 * 64);
        AddSide(2, _e1, _t2, 160); Widen(w.Up[2], _t2, 160, _t1); Apply(w.UpMix[2], _t1, 480, _t1); Relu(_t1, 480 * 64); AddSide(3, _e0, _t1, 480);
        for (int f = 0; f < 480; f++)
        {
            float s = *w.LastBias; for (int k = 0; k < 3; k++) if (f + k is >= 1 and <= 480) s += Dot(w.Last + k * 64, _t1 + (f + k - 1) * 64, 64);
            _mask[f] = 1 / (1 + MathF.Exp(-s));
        }
        _mask[480] = _mask[478]; float* path = _pathPast + now % 5 * Low * 64; Buffer.MemoryCopy(_c0, path, Low * 256, Low * 256); if (!filter) return;
        Apply(w.FilterIn, _emb, _t1); Relu(_t1, 256); Cell(w.Filter1, _t1, 1, _hFilter1); Cell(w.Filter2, _hFilter1, 1, _hFilter2); Apply(w.FilterSkip, _emb, _t1); for (int i = 0; i < 256; i++) _t1[i] += _hFilter2[i];
        Apply(w.FilterOut, _t1, _t2); float* ten = stackalloc float[10];
        for (int f = 0; f < Low; f++)
        {
            for (int o = 0; o < 10; o++) { float s = 0; var g = (o < 5 ? w.PathA : w.PathB) + o % 5 * 160; for (int t = 0; t < 5; t++) s += Dot(g + t * 32, _pathPast + (now + 1 + t) % 5 * Low * 64 + f * 64 + (o < 5 ? 0 : 32), 32); ten[o] = s; }
            for (int o = 0; o < 10; o++) { float s = w.PathBias[o]; for (int i = 0; i < 10; i++) s += w.Path[i * 10 + o] * ten[i]; _coef[f * 10 + o] = MathF.Tanh(_t2[f * 10 + o]) + MathF.Max(s, 0); }
        }
    }

    /// <summary>One block: a memory that runs up and down the bins, then one per bin that runs through time. Both add to what is there.</summary>
    [MethodImpl(Fast)]
    void Both(in Block b, float* x, int n, float* h)
    {
        float* xo = _t3, wide = _t4, one = stackalloc float[64], ho = stackalloc float[192];
        for (int d = 0; d < 2; d++)
        {
            Apply(b.Intra[d * 2], x, n, xo); new Span<float>(one, 64).Clear();
            for (int i = 0; i < n; i++) { int f = d == 0 ? i : n - 1 - i; Apply(b.Intra[d * 2 + 1], one, 1, ho); Gates(xo + f * 192, ho, one, 64); Buffer.MemoryCopy(one, wide + f * 128 + d * 64, 256, 256); }
        }
        Apply(b.Join, wide, n, xo); Norm(b.Norm1, xo, n); Add(xo, x, n * 64); Cell(b.Inter, x, n, h); Apply(b.Last, h, n, xo); Norm(b.Norm2, xo, n); Add(xo, x, n * 64);
    }
    /// <summary>A gated memory of h.Length / n numbers for each of n rows that share their weights.</summary>
    [MethodImpl(Fast)]
    void Cell(Dense[] c, float* x, int n, float* h) { int size = c[1].In; float* xo = _t3, ho = _t4; Apply(c[0], x, n, xo); Apply(c[1], h, n, ho); for (int i = 0; i < n; i++) Gates(xo + i * 3 * size, ho + i * 3 * size, h + i * size, size); }
    [MethodImpl(Fast)]
    static void Gates(float* x, float* o, float* h, int size)
    {
        for (int i = 0; i < size; i += 8)
        {
            var reset = Sigmoid(L(x + i) + L(o + i)); var fresh = Sigmoid((L(x + 2 * size + i) + reset * L(o + 2 * size + i)) * 2) * 2 - Vector256<float>.One; var keep = Sigmoid(L(x + size + i) + L(o + size + i)); (fresh + keep * (L(h + i) - fresh)).Store(h + i);
        }
    }

    // ---- The few kinds of arithmetic it is made of.
    [MethodImpl(MethodImplOptions.AggressiveInlining)] static Vector256<float> L(float* p) => Vector256.Load(p);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector256<float> Sigmoid(Vector256<float> x)
    {
        // e^-x as 2^n times a short series, within a few millionths.
        x = Vector256.Min(Vector256.Max(-x, Vector256.Create(-80f)), Vector256.Create(80f)); var n = Vector256.Round(x * 1.44269504f); var r = x - n * .693359375f + n * 2.12194440e-4f;
        var p = Vector256.MultiplyAddEstimate(Vector256.Create(1.9875691500e-4f), r, Vector256.Create(1.3981999507e-3f)); p = Vector256.MultiplyAddEstimate(p, r, Vector256.Create(8.3334519073e-3f)); p = Vector256.MultiplyAddEstimate(p, r, Vector256.Create(4.1665795894e-2f));
        p = Vector256.MultiplyAddEstimate(p, r, Vector256.Create(1.6666665459e-1f)); p = Vector256.MultiplyAddEstimate(p, r, Vector256.Create(5.0000001201e-1f)); p = p * r * r + r + Vector256<float>.One;
        return Vector256<float>.One / (Vector256<float>.One + p * Vector256.ShiftLeft(Vector256.ConvertToInt32(n) + Vector256.Create(127), 23).AsSingle());
    }
    /// <summary>Multiplies n rows by a matrix. 64 outputs at a time stay in registers, which is what makes this fast.</summary>
    [MethodImpl(Fast)]
    static void Apply(in Dense d, float* x, int n, float* y)
    {
        int inputs = d.In, outputs = d.Out;
        for (int o = 0; o < outputs; o += 64)
        {
            float* w = d.W + o * inputs, b = d.B + o;
            for (int row = 0; row < n; row++)
            {
                Vector256<float> a0 = L(b), a1 = L(b + 8), a2 = L(b + 16), a3 = L(b + 24), a4 = L(b + 32), a5 = L(b + 40), a6 = L(b + 48), a7 = L(b + 56); float* p = w, from = x + row * inputs, to = y + row * outputs + o;
                for (int i = 0; i < inputs; i++, p += 64)
                {
                    var v = Vector256.Create(from[i]);
                    a0 = Vector256.MultiplyAddEstimate(v, L(p), a0); a1 = Vector256.MultiplyAddEstimate(v, L(p + 8), a1); a2 = Vector256.MultiplyAddEstimate(v, L(p + 16), a2); a3 = Vector256.MultiplyAddEstimate(v, L(p + 24), a3);
                    a4 = Vector256.MultiplyAddEstimate(v, L(p + 32), a4); a5 = Vector256.MultiplyAddEstimate(v, L(p + 40), a5); a6 = Vector256.MultiplyAddEstimate(v, L(p + 48), a6); a7 = Vector256.MultiplyAddEstimate(v, L(p + 56), a7);
                }
                a0.Store(to); a1.Store(to + 8); a2.Store(to + 16); a3.Store(to + 24); a4.Store(to + 32); a5.Store(to + 40); a6.Store(to + 48); a7.Store(to + 56);
            }
        }
    }
    /// <summary>A matrix for each group of inputs.</summary>
    [MethodImpl(Fast)]
    static void Apply(in Grouped d, float* x, float* y)
    {
        float* w = d.W; int m = d.Out; Buffer.MemoryCopy(d.B, y, d.Groups * m * 4, d.Groups * m * 4);
        for (int g = 0; g < d.Groups; g++, y += m)
            for (int i = 0; i < d.In; i++, x++, w += m) { var v = Vector256.Create(*x); int o = 0; for (; o + 8 <= m; o += 8) Vector256.MultiplyAddEstimate(v, L(w + o), L(y + o)).Store(y + o); for (; o < m; o++) y[o] += *x * w[o]; }
    }
    /// <summary>Weighs each bin with its two neighbours, channel by channel, and keeps every step-th.</summary>
    [MethodImpl(Fast)]
    static void Step(float* w, float* x, int n, int step, float* y, int every = 64)
    {
        for (int f = 0; f < n; f += step, y += every)
            for (int c = 0; c < 64; c += 8) { var s = L(w + 64 + c) * L(x + f * 64 + c); if (f > 0) s = Vector256.MultiplyAddEstimate(L(w + c), L(x + (f - 1) * 64 + c), s); if (f < n - 1) s = Vector256.MultiplyAddEstimate(L(w + 128 + c), L(x + (f + 1) * 64 + c), s); s.Store(y + c); }
    }
    /// <summary>Makes two or three bins of each.</summary>
    static void Widen(float*[] w, float* x, int n, float* y) { for (int k = 0; k < w.Length; k++) Step(w[k], x, n, 1, y + k * 64, w.Length * 64); }
    [MethodImpl(Fast)]
    void AddSide(int i, float* side, float* x, int n) { float* w = _w.Side[i], b = _w.SideBias[i]; for (int f = 0; f < n; f++, side += 64, x += 64) for (int c = 0; c < 64; c += 8) (L(x + c) + Vector256.Max(Vector256.MultiplyAddEstimate(L(w + c), L(side + c), L(b + c)), Vector256<float>.Zero)).Store(x + c); }
    [MethodImpl(Fast)] static void Relu(float* x, int n) { for (int i = 0; i < n; i += 8) Vector256.Max(L(x + i), Vector256<float>.Zero).Store(x + i); }
    [MethodImpl(Fast)] static void Add(float* a, float* to, int n) { for (int i = 0; i < n; i += 8) (L(to + i) + L(a + i)).Store(to + i); }
    [MethodImpl(Fast)] static float Dot(float* a, float* b, int n) { var s = Vector256<float>.Zero; for (int i = 0; i < n; i += 8) s = Vector256.MultiplyAddEstimate(L(a + i), L(b + i), s); return Vector256.Sum(s); }
    [MethodImpl(Fast)]
    static void Norm(float* w, float* x, int n)
    {
        for (int r = 0; r < n; r++, x += 64)
        {
            var s = Vector256<float>.Zero; for (int c = 0; c < 64; c += 8) s += L(x + c); var mean = Vector256.Create(Vector256.Sum(s) / 64); s = Vector256<float>.Zero; for (int c = 0; c < 64; c += 8) { var v = L(x + c) - mean; s += v * v; }
            var g = Vector256.Create(1 / MathF.Sqrt(Vector256.Sum(s) / 64 + 1e-5f)); for (int c = 0; c < 64; c += 8) Vector256.MultiplyAddEstimate((L(x + c) - mean) * g, L(w + c), L(w + 64 + c)).Store(x + c);
        }
    }
}
