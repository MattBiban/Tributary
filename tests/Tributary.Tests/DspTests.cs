using Tributary.Audio;
using Tributary.Dsp;
using Xunit;
namespace Tributary.Tests;

public class DspTests
{
    const int B = Engine.Block;
    static (float[] l, float[] r) Run(int blocks, Func<int, float> gen, Action<float[], float[]> fx)
    {
        var L = new float[blocks * B]; var R = new float[blocks * B]; var l = new float[B]; var r = new float[B];
        for (int k = 0; k < blocks; k++) { for (int i = 0; i < B; i++) l[i] = r[i] = gen(k * B + i); fx(l, r); l.CopyTo(L, k * B); r.CopyTo(R, k * B); }
        return (L, R);
    }
    static Func<int, float> Sine(double f, double db) { var a = Math.Pow(10, db / 20); return i => (float)(a * Math.Sin(2 * Math.PI * f * i / Engine.Rate)); }
    static double RmsDb(float[] x, int from) { double s = 0; for (int i = from; i < x.Length; i++) s += x[i] * (double)x[i]; return 10 * Math.Log10(s / (x.Length - from) * 2 + 1e-20); }

    [Theory, InlineData(44100), InlineData(88200), InlineData(96000), InlineData(176400), InlineData(192000)]
    public void AnotherRateKeepsTheSoundTheSame(int rate)
    {
        // Pieces of any length have to join up, and Need has to be exact, as it is on a device.
        (float[] l, int used) Play(double f)
        {
            var c = new RateConverter(rate); var g = Sine(f, -6); var all = new List<float>(); var rnd = new Random(3); int at = 0;
            while (all.Count < rate) { int n = rnd.Next(1, 1200), m = c.Need(n); var a = new float[m]; var b = new float[m]; for (int i = 0; i < m; i++) { a[i] = g(at + i); b[i] = -a[i]; } var l = new float[n]; var r = new float[n]; c.Run(a, b, l, r); at += m; for (int i = 0; i < n; i++) Assert.Equal(l[i], -r[i]); all.AddRange(l); }
            return ([.. all], at);
        }
        foreach (double f in new[] { 50.0, 1000, 10000, 19000 })
        {
            var (x, used) = Play(f); Assert.InRange(used - (double)x.Length * Engine.Rate / rate, -1.01, 1.01);
            // The best sine of this pitch, and what is left without it: mirror images, clicks and wrong pitch all end up there.
            double s = 0, k = 0, rest = 0; int from = rate / 50, n = rate / 2; for (int i = 0; i < n; i++) { double w = 2 * Math.PI * f * i / rate; s += x[from + i] * Math.Sin(w); k += x[from + i] * Math.Cos(w); } s *= 2.0 / n; k *= 2.0 / n;
            for (int i = 0; i < n; i++) { double w = 2 * Math.PI * f * i / rate, e = x[from + i] - s * Math.Sin(w) - k * Math.Cos(w); rest += e * e; }
            Assert.InRange(20 * Math.Log10(Math.Sqrt(s * s + k * k)) + 6, -.05, .05); Assert.InRange(10 * Math.Log10(rest / n * 2) + 6, -200, -70);
        }
    }
    [Fact]
    public void ChangingTheRateAllocatesNothing()
    {
        var c = new RateConverter(44100); float[] a = new float[600], b = new float[600], l = new float[220], r = new float[220]; void Go(int n) { for (int i = 0; i < n; i++) { int m = c.Need(220); c.Run(a.AsSpan(0, m), b.AsSpan(0, m), l, r); } }
        Go(100); long was = GC.GetAllocatedBytesForCurrentThread(); Go(2000); Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - was);
    }
    [Theory, InlineData(40, 12, 0, 0, 12), InlineData(40, -12, 0, 0, -12), InlineData(1200, 0, 6, 0, 6), InlineData(15000, 0, 0, -9, -9), InlineData(1200, 12, 0, 12, 0)]
    public void ToneKnobsHitTheirGain(double f, float bass, float mid, float treble, double gain)
    {
        var s = new ToneState { Bass = bass, Mid = mid, Treble = treble }; var t = new Tone();
        Assert.InRange(RmsDb(Run(400, Sine(f, -20), (l, r) => t.Process(s, l, r, B)).l, 24000) - (-20 + gain), -1.5, 1.5);
    }
    [Fact]
    public void ShapingIsBitExactAtRestAndNeverClicks()
    {
        var s = new ToneState(); var t = new Tone(); var p = new Position(); var c = new NoCentre(); var g = Sine(500, -6); int k = 0;
        var still = Run(20, g, (l, r) => { t.Process(s, l, r, B); p.Process(0, l, r, B); c.Process(false, l, r, B); }).l; for (int i = 0; i < still.Length; i++) Assert.Equal(g(i), still[i]);
        // Every setting jumps from end to end and back while a tone plays. A click would be a step no 500 Hz tone makes.
        var x = Run(1200, g, (l, r) => { bool on = k++ / 200 % 2 == 1; s.Bass = s.Mid = s.Treble = on ? -12 : 0; t.Process(s, l, r, B); p.Process(on ? 1 : k / 400 % 2 == 1 ? -1 : 0, l, r, B); c.Process(on, l, r, B); }).l; float step = 0;
        for (int i = 1; i < x.Length; i++) step = MathF.Max(step, MathF.Abs(x[i] - x[i - 1])); Assert.InRange(step, 0, .06f);
        var end = Run(400, g, (l, r) => { s.Bass = s.Mid = s.Treble = 0; t.Process(s, l, r, B); p.Process(0, l, r, B); c.Process(false, l, r, B); }).l; Assert.Equal(g(end.Length - 1), end[^1]);
    }
    [Fact]
    public void MuteCentreRemovesVoicesAndKeepsBassAndSides()
    {
        double Left(double f, float right) { var c = new NoCentre(); return RmsDb(Run(400, Sine(f, -20), (l, r) => { for (int i = 0; i < B; i++) r[i] *= right; c.Process(true, l, r, B); }).l, 24000) + 20; }
        Assert.InRange(Left(1000, 1), -200, -30); Assert.InRange(Left(300, 1), -200, -14); Assert.InRange(Left(45, 1), -1.5, .5); Assert.InRange(Left(1000, -1), -.1, .1);
    }
    [Fact]
    public void RearIsDarkerSofterAndWiderThanFront()
    {
        (double dark, double low, double side) At(float d) { double Go(double f, float right) { var p = new Position(); return RmsDb(Run(400, Sine(f, -20), (l, r) => { for (int i = 0; i < B; i++) r[i] *= right; p.Process(d, l, r, B); }).l, 24000) + 20; } return (Go(9000, 1), Go(200, 1), Go(200, -1)); }
        var rear = At(1); var front = At(-1); Assert.True(rear.dark < rear.low - 6, $"{rear}"); Assert.InRange(rear.low, -6, -2); Assert.True(rear.side > rear.low + 2); Assert.True(front.dark > 2 && front.side < front.low - 2, $"{front}");
    }
    [Theory, InlineData(1000, 6), InlineData(1000, -12), InlineData(4000, 9)]
    public void BellBandHitsItsGain(double f, float gain)
    {
        var s = new EqState { On = true }; s.Bands[2] = new() { Freq = (float)f, Gain = gain, Q = 1 }; var eq = new Equalizer();
        Assert.Equal(-20 + gain, RmsDb(Run(400, Sine(f, -20), (l, r) => eq.Process(s, l, r, B)).l, 24000), 1.0 / 10);
    }
    [Fact] public void FlatEqIsBitExact() { var eq = new Equalizer(); var s = new EqState { On = true }; var g = Sine(500, -6); var o = Run(20, g, (l, r) => eq.Process(s, l, r, B)).l; for (int i = 0; i < o.Length; i++) Assert.Equal(g(i), o[i]); }
    [Fact] public void CompressorCurve() { Assert.Equal(-15, Compressor.Curve(0, -20, 4, 0), 3); Assert.Equal(0, Compressor.Curve(-30, -20, 4, 6)); }
    [Fact]
    public void GateClosesAndOpens()
    {
        var g = new Gate(); var s = new GateState { On = true, Threshold = -40, Range = -60, Hold = 0, Release = 20 };
        Assert.True(RmsDb(Run(400, Sine(300, -55), (l, r) => g.Process(s, l, r, B)).l, 24000) < -100); Assert.Equal(-20, RmsDb(Run(400, Sine(300, -20), (l, r) => g.Process(s, l, r, B)).l, 24000), .2);
    }
    [Fact]
    public void LimiterNeverOvershootsAndLeavesQuietSignalAlone()
    {
        var lim = new Limiter(); var rnd = new Random(1); float c = Db.Raw(-1);
        var o = Run(2000, i => (float)(rnd.NextDouble() * 2 - 1) * (rnd.Next(50) == 0 ? 8 : .5f), (l, r) => { lim.Process(true, -1, l, r, B); Assert.True(lim.Reduction <= 0.001f); }).l;
        Assert.All(o, v => Assert.True(MathF.Abs(v) <= c + 1e-6f));
        var q = new Limiter(); var g = Sine(200, -10); var o2 = Run(50, g, (l, r) => q.Process(true, -1, l, r, B)).l; for (int i = Limiter.Look; i < o2.Length; i++) Assert.Equal(g(i - Limiter.Look), o2[i], 4);
    }
    /// <summary>The highest point of the wave, looked up at eight places between any two samples.</summary>
    static double TruePeak(float[] x, int from)
    {
        double top = 0; for (int i = from + 32; i < x.Length - 32; i++) for (int p = 0; p < 8; p++) { double y = 0; for (int k = -31; k <= 32; k++) { double d = k - p / 8.0; y += x[i + k] * (d == 0 ? 1 : Math.Sin(Math.PI * d) / (Math.PI * d) * (.5 + .5 * Math.Cos(Math.PI * d / 33))); } top = Math.Max(top, Math.Abs(y)); }
        return top;
    }
    [Theory, InlineData(12000, .785), InlineData(16000, .52), InlineData(997, 0)]
    public void LimiterHoldsTheWaveAndNotOnlyTheSamples(double hz, double phase)
    {
        // At 12 kHz the samples can all miss the peaks by 3 dB. A converter still plays them.
        var lim = new Limiter(); var x = Run(60, i => (float)(Math.Sin(2 * Math.PI * hz * i / 48000 + phase) * 1.2), (l, r) => lim.Process(true, -1, l, r, B)).l; Assert.InRange(TruePeak(x, 2400), Db.Raw(-1.3f), Db.Raw(-.9f));
        // Loud noise with everything up to 20 kHz.
        var q = new Limiter(); var rnd = new Random(3); var f = new Biquad(); f.Set(BandType.LowPass, 16000, 0, .7f); var y = Run(60, _ => (float)(rnd.NextDouble() * 2 - 1) * 2, (l, r) => { for (int i = 0; i < B; i++) l[i] = r[i] = f.Left(l[i]); q.Process(true, -1, l, r, B); }).l; Assert.True(TruePeak(y, 2400) < Db.Raw(-.5f));
    }
    [Theory, InlineData(1000), InlineData(15000), InlineData(20000)]
    public void DriftReaderKeepsHighsClean(double hz)
    {
        // Always the same amount waiting, so the speed stays put. Then all that isn't the tone is dirt.
        var f = new StereoFifo(); var rd = new DriftReader(f, 780, false); float[] l = new float[B], r = new float[B], c = new float[1]; long w = 0; var o = new List<float>();
        for (int k = 0; k < 220; k++) { while (f.Count < 840) { c[0] = (float)Math.Sin(2 * Math.PI * hz * w++ / 48000) * .5f; f.Write(c, c); } rd.Read(l, r); if (k >= 20) o.AddRange(l); }
        double z = 2 * Math.PI * hz * rd.Ratio / 48000, ss = 0, cc = 0, sc = 0, sy = 0, cy = 0; Assert.Equal(1.0003, rd.Ratio, 1e-9); for (int i = 0; i < o.Count; i++) { double s = Math.Sin(z * i), q = Math.Cos(z * i); ss += s * s; cc += q * q; sc += s * q; sy += s * o[i]; cy += q * o[i]; }
        double det = ss * cc - sc * sc, a = (sy * cc - cy * sc) / det, b = (cy * ss - sy * sc) / det, e = 0; for (int i = 0; i < o.Count; i++) e += Math.Pow(o[i] - a * Math.Sin(z * i) - b * Math.Cos(z * i), 2);
        Assert.Equal(-6.02, 20 * Math.Log10(Math.Sqrt(a * a + b * b)), .02); Assert.InRange(10 * Math.Log10(e / o.Count / .125), -200, -92);
    }
    [Fact]
    public void LoudnessMatchesReference()
    {
        // EBU Tech 3341: a stereo 1 kHz sine at -23 dBFS reads -23 LUFS.
        var m = new Loudness(); Run(4000, Sine(1000, -23), (l, r) => m.Process(l, r, B)); Assert.Equal(-23, m.Momentary, .15); Assert.Equal(-23, m.ShortTerm, .15); Assert.Equal(-23, m.Integrated, .15);
    }
    [Fact]
    public void DenoiserCutsNoiseAndKeepsVoiceLevel()
    {
        var rnd = new Random(2); var a = new Denoiser(); Func<int, float> noise = _ => (float)(rnd.NextDouble() * 2 - 1) * .01f;
        double before = RmsDb(Run(1600, noise, (_, _) => { }).l, 96000), after = RmsDb(Run(1600, noise, (l, r) => a.Process(true, .8f, l, r, B)).l, 96000); Assert.True(before - after > 12, $"only {before - after:F1} dB");
        // Speech-like bursts: 250 ms on, 250 ms off, over the same noise.
        var b = new Denoiser(); var tone = Sine(440, -12); var o = Run(1600, i => noise(i) + (i / 12000 % 2 == 0 ? tone(i) : 0), (l, r) => b.Process(true, .8f, l, r, B)).l;
        Assert.Equal(-12, RmsDb(o[(12000 * 14 + 3000)..(12000 * 15)], 0), 1.5);
    }
    [Fact]
    public void TheVoiceNetworkAnswersLikeTheOriginal()
    {
        // The answers come from the original model, run by ONNX Runtime with the same made-up sound.
        var net = new VoiceNetwork(); float[] re = new float[481], im = new float[481]; float[] mask = [.05843f, .07066f, .04191f, .02661f, .08169f, .10378f, .07068f, .15828f, .03641f, .10835f, .02108f, .0181f, .00025f], filter = [.00084f, -.00468f, .00569f, -.00223f, .00422f, .00204f, -.00104f, .00019f, .15778f, -.00066f, .00033f, .00747f];
        for (int again = 0; again < 2; again++)
        {
            net.Reset(); for (int t = 0; t < 12; t++) { for (int k = 0; k < 481; k++) { float a = 300f / (k + 20); re[k] = a * MathF.Cos(k * k * .01f + t); im[k] = a * MathF.Sin(k * .3f + t * t); } net.Run(re, im, true); }
            for (int i = 0; i < mask.Length; i++) Assert.Equal(mask[i], net.Mask[i * 40], .004f); for (int i = 0; i < filter.Length; i++) Assert.Equal(filter[i], net.Filter[i * 83], .004f);
        }
        long was = GC.GetAllocatedBytesForCurrentThread(); for (int i = 0; i < 20; i++) net.Run(re, im, true); Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - was);
    }
    [Theory, InlineData(true, 65), InlineData(false, 25)]
    public void VoiceCleanerHoldsBackAsLongAsItSays(bool best, double ms)
    {
        // Noise is no voice, so with the strength at 0 half of it comes through, just late. That shows the exact delay, and that left and right stay apart.
        using var v = new VoiceCleaner(); while (!v.Idle) Thread.Sleep(1); var rnd = new Random(4); float[] a = new float[48000], b = new float[48000], x = new float[48000], y = new float[48000]; for (int i = 0; i < 48000; i++) { a[i] = (float)(rnd.NextDouble() - .5) * .2f; b[i] = (float)(rnd.NextDouble() - .5) * .1f; }
        float[] l = new float[B], r = new float[B]; void Go(bool on, int from, int to) { for (int i = from; i < to; i += B) { Array.Copy(a, i, l, 0, B); Array.Copy(b, i, r, 0, B); v.Process(on, best, 0, l, r, B); l.CopyTo(x, i); r.CopyTo(y, i); while (!v.Idle) Thread.SpinWait(50); } }
        Go(true, 0, 36000); Assert.Equal(ms, v.DelayMs, .01); Assert.Equal(0, v.Late); int d = (int)(ms * 48); double Same(float[] p, float[] q, int by) { double pq = 0, pp = 0, qq = 0; for (int i = 20000; i < 36000; i++) { pq += p[i] * q[i - by]; pp += p[i] * p[i]; qq += q[i - by] * q[i - by]; } return pq / Math.Sqrt(pp * qq); }
        Assert.InRange(Same(x, a, d), .9, 1); Assert.InRange(Same(y, b, d), .8, 1); Assert.InRange(Same(x, a, d + 1), -.2, .5); Assert.InRange(Same(x, b, d), -.3, .3); for (int i = 0; i < 1200; i++) Assert.Equal(a[i], x[i]);
        // Off again: after one block everything passes untouched.
        Go(false, 36000, 48000); for (int i = 36000 + B; i < 48000; i++) { Assert.Equal(a[i], x[i]); Assert.Equal(b[i], y[i]); } Assert.Equal(0, v.DelayMs);
    }
    [Fact]
    public void VoiceCleanerNeverMakesTheMixerWait()
    {
        // Sound comes 100 times faster than it can be cleaned. The mixer goes on, the light filter takes over, and Quick may still try.
        using var v = new VoiceCleaner(); while (!v.Idle) Thread.Sleep(1); float[] l = new float[B], r = new float[B]; void Go(int n, bool on, bool best) { for (int i = 0; i < n; i++) { for (int k = 0; k < B; k++) l[k] = r[k] = MathF.Sin(k * .1f) * .1f; v.Process(on, best, .7f, l, r, B); } }
        Go(100, true, true); long was = GC.GetAllocatedBytesForCurrentThread(), at = System.Diagnostics.Stopwatch.GetTimestamp(); Go(4000, true, true); Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - was); Assert.InRange(System.Diagnostics.Stopwatch.GetElapsedTime(at).TotalMilliseconds, 0, 500);
        Assert.True(v.TooSlow(true)); Assert.False(v.TooSlow(false)); Assert.True(v.Late > 10); Go(1, false, true); Assert.False(v.TooSlow(true));
    }
    /// <summary>A voice as the studio stage gets it: a spectrum 100 times a second, with words, pauses and an S now and then. Its colour is the average of many voices (Byrne and others, 1994).</summary>
    sealed class Speaker(double lufs, Func<double, double>? mic = null)
    {
        static readonly double[] F = [80, 100, 125, 160, 200, 250, 315, 400, 500, 630, 800, 1000, 1250, 1600, 2000, 2500, 3150, 4000, 5000, 6300, 8000, 10000, 12500, 16000], Db = [43.5, 54.4, 57.7, 56.8, 60.2, 60.3, 59, 62.1, 62.1, 60.5, 56.8, 53.7, 53, 52, 48.7, 48.1, 46.8, 45.6, 44.5, 44.3, 43.7, 43.4, 41.3, 40.7];
        readonly Random _r = new(3); int _t; public readonly float[] Re = new float[481], Im = new float[481]; public readonly Studio Desk = new(); double _sum; int _n;
        static double Colour(double f) { f = Math.Clamp(f, 80, 16000); int i = 0; while (i < 22 && F[i + 1] < f) i++; double t = Math.Log(f / F[i]) / Math.Log(F[i + 1] / F[i]); return Db[i] + (Db[i + 1] - Db[i]) * t - 10 * Math.Log10(f); }
        /// <summary>Loudness of one frame that both ears hear, by ITU-R BS.1770, before or after the desk.</summary>
        double Lufs(bool after) { double s = 0; for (int k = 1; k < 480; k++) { double f = k * 50, w = 1 / (1 + Math.Pow(50 / f, 4)) * (1 + 1.5 / (1 + Math.Pow(1700 / f, 4))), g = after ? Desk.Gain[k] : 1; s += (Re[k] * Re[k] + Im[k] * Im[k]) * g * g * w; } return -.691 + 10 * Math.Log10(4 * s / 960 / 480 + 1e-20); }
        double _scale = double.NaN;
        void Frame(double db, double hiss)
        {
            for (int k = 0; k < 481; k++) { double f = k * 50, a = k is 0 or 480 ? 0 : Math.Pow(10, (Colour(f) + (mic?.Invoke(f) ?? 0) + (f is > 5000 and < 9000 ? hiss : 0) + db) / 20), p = _r.NextDouble() * 2 * Math.PI, q = Math.Sqrt(-Math.Log(1 - _r.NextDouble())); Re[k] = (float)(a * q * Math.Cos(p)); Im[k] = (float)(a * q * Math.Sin(p)); }
        }
        public void Say(double seconds, float amount = 1, bool measure = false)
        {
            if (double.IsNaN(_scale)) { double s = 0; for (int i = 0; i < 50; i++) { Frame(0, 0); s += Math.Pow(10, Lufs(false) / 10); } _scale = lufs - 10 * Math.Log10(s / 50); }
            for (int i = 0; i < seconds * 100; i++, _t++) { bool pause = _t % 250 > 200; Frame(_scale + (pause ? -45 : 5 * Math.Sin(_t * .09)), 0); Desk.Next(Re, Im, amount); if (measure && !pause) { _sum += Math.Pow(10, Lufs(true) / 10); _n++; } }
        }
        public void Hiss(int frames) { for (int i = 0; i < frames; i++) { Frame(_scale, 25); Desk.Next(Re, Im, 1); } }
        public void Silence(double seconds, double below = 45) { for (int i = 0; i < seconds * 100; i++) { Frame(_scale - below, 0); Desk.Next(Re, Im, 1); } }
        public double Loudness => 10 * Math.Log10(_sum / _n);
        /// <summary>What the desk does at a frequency, against what it does at 1 kHz.</summary>
        public double At(double f) => Of(f) - Of(1000); public double Of(double f) => 20 * Math.Log10(Desk.Gain[(int)(f / 50)]);
    }
    [Fact]
    public void AGoodVoiceStaysItself() { var v = new Speaker(-18); v.Say(20); foreach (var f in new[] { 150, 250, 400, 600, 1600, 2500, 4000, 6000, 10000 }) Assert.InRange(v.At(f), -3, 3); Assert.True(v.At(50) < -6); }
    [Fact]
    public void AMuffledMicrophoneOpensUp() { var v = new Speaker(-18, f => f > 3000 ? -14 : f < 300 ? 9 : 0); v.Say(20); Assert.InRange(v.At(8000), 7, 16); Assert.InRange(v.At(5000), 6, 16); Assert.InRange(v.At(200), -10, -3); }
    [Fact]
    public void EveryVoiceEndsUpEquallyLoud() { foreach (var level in new[] { -34, -18, -8 }) { var v = new Speaker(level); v.Say(15); v.Say(10, 1, true); Assert.InRange(v.Loudness, -19.5, -16.5); } }
    [Fact]
    public void APauseChangesNothing() { var v = new Speaker(-30); v.Say(15); v.Say(1); double a = v.Of(1000), b = v.Of(8000); v.Silence(60); Assert.InRange(v.Of(1000) - a, -4, 4); Assert.InRange(v.Of(8000) - b, -4, 4); }
    [Theory, InlineData(5), InlineData(30)]
    public void TheFirstWordAfterALongPauseIsNotLoud(int minutes)
    {
        // Somebody is away while the keyboard still comes through a little. That is no voice to learn from, and no reason to turn everything up.
        var v = new Speaker(-20); v.Say(20); v.Silence(minutes * 60, 33); double a = v.Of(1000); v.Say(.3, 1, true); Assert.InRange(v.Loudness, -30, -13); v.Say(3); if (minutes == 5) Assert.InRange(v.Of(1000) - a, -3, 3); foreach (var f in new[] { 250, 2500, 6000 }) Assert.InRange(v.At(f), -4, 4);
    }
    [Fact]
    public void ABumpDoesNotTurnTheVoiceDown() { var v = new Speaker(-38); v.Say(15); v.Say(1); double a = v.Of(1000); v.Silence(.03, -38); v.Say(.3); v.Say(5, 1, true); Assert.InRange(v.Of(1000) - a, -4, 4); Assert.InRange(v.Loudness, -21, -15); }
    [Fact]
    public void SwitchingOffForgetsTheVoice() { var v = new Speaker(-34); v.Say(10); Assert.True(v.Of(1000) > 10); v.Say(1, 0); v.Silence(.5); Assert.InRange(v.Of(1000), -1, 1); }
    [Fact]
    public void ASharpSIsSoftened() { var v = new Speaker(-18); v.Say(20); double was = v.At(7000); v.Hiss(4); Assert.InRange(v.At(7000) - was, -11, -4); Assert.InRange(v.At(3000), -3, 3); }
    [Fact]
    public void WithoutTheStudioNothingIsTouched()
    {
        var v = new Speaker(-30, f => f > 3000 ? -14 : 0); v.Say(1, 0); Assert.False(v.Desk.Next(v.Re, v.Im, 0)); Assert.True(v.Desk.Next(v.Re, v.Im, 1)); v.Say(5); Assert.True(v.Of(1000) > 3);
        // Switching off fades out and then leaves the sound alone.
        v.Say(1, 0); Assert.False(v.Desk.Next(v.Re, v.Im, 0)); long was = GC.GetAllocatedBytesForCurrentThread(); for (int i = 0; i < 100; i++) v.Desk.Next(v.Re, v.Im, 1); Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - was);
    }
    [Theory, InlineData(true), InlineData(false)]
    public void EnhancingMakesAQuietVoiceLouderInItsPlace(bool best)
    {
        // Noise is no voice to the network, so the strength at 0 lets half of it through. That is enough for the studio to work on.
        using var v = new VoiceCleaner(); while (!v.Idle) Thread.Sleep(1); var rnd = new Random(6); float[] l = new float[B], r = new float[B]; float low = 0; double a = 0, b = 0;
        for (int i = 0; i < 4000; i++)
        {
            for (int k = 0; k < B; k++) { low += ((float)rnd.NextDouble() - .5f - low) * .1f; l[k] = low * .06f; r[k] = low * .03f; }
            v.Process(true, best, 0, l, r, B, i < 2000 ? 0 : 1); while (!v.Idle) Thread.SpinWait(50); double p = 0; foreach (var x in l) p += x * x; if (i is > 1000 and < 2000) a += p; if (i > 3000) { b += p; for (int k = 0; k < B; k++) Assert.Equal(l[k] * .5f, r[k], .02f + MathF.Abs(l[k]) * .1f); }
        }
        Assert.InRange(10 * Math.Log10(b / a), 10, 30); Assert.Equal(0, v.Late);
    }
    [Theory, InlineData(7), InlineData(-5)]
    public void PitchShiftMovesTheFrequency(float semis)
    {
        var p = new PitchShifter(); var o = Run(800, Sine(300, -12), (l, r) => p.Process(semis, l, r, B)).l; int x = 0; for (int i = 48001; i < 96000; i++) if (o[i - 1] < 0 && o[i] >= 0) x++;
        Assert.InRange(x / (300 * Math.Pow(2, semis / 12)), .95, 1.05);
    }
    [Fact] public void ReverbAndEchoDieAway()
    {
        var v = new Reverb(); var e = new Echo(); var rs = new ReverbState { Size = 1, Level = 0 }; var ds = new DelayState { Feedback = .92f, Time = 100, Level = 0 };
        var a = Run(8000, i => i < 100 ? 1 : 0, (l, r) => v.Process(rs, l, r, B)).l; Assert.True(RmsDb(a[..48000], 0) > -60); Assert.True(RmsDb(a, a.Length - 9600) < -80);
        var b = Run(16000, i => i < 100 ? 1 : 0, (l, r) => e.Process(ds, l, r, B)).l; Assert.True(RmsDb(b, b.Length - 9600) < -80);
    }
    [Theory, InlineData(300e-6), InlineData(-300e-6)]
    public void DriftReaderFollowsAnotherClockWithoutGlitches(double ppm)
    {
        var f = new StereoFifo(); var rd = new DriftReader(f, 780, false); var l = new float[B]; var r = new float[B]; double due = 0; long w = 0; var c = new float[480]; var o = new List<float>(); double sum = 0; int cnt = 0;
        for (int k = 0; k < 400 * 120; k++) // two minutes
        {
            due += B * (1 + ppm); while (due >= 480) { due -= 480; for (int i = 0; i < 480; i++) c[i] = (float)Math.Sin(2 * Math.PI * 1000 * w++ / 48000) * .5f; f.Write(c, c); }
            rd.Read(l, r); if (k > 400 * 100) { o.AddRange(l); sum += rd.Ratio; cnt++; }
        }
        Assert.Equal(0, rd.Underruns); Assert.Equal(1 + ppm, sum / cnt, 4e-5);
        // A click would show up as a sample-to-sample step larger than the sine can make.
        for (int i = 1; i < o.Count; i++) Assert.True(Math.Abs(o[i] - o[i - 1]) < .5 * 2 * Math.PI * 1000 / 48000 * 1.05); Assert.Equal(-6, RmsDb([.. o], 0), .1);
    }

    /// <summary>Packets of 10 ms, read in bursts of 10 ms, on two clocks that slide past each other, with packets up to 1 ms late.</summary>
    [Theory, InlineData(80, false), InlineData(-80, false), InlineData(300, true), InlineData(-300, true), InlineData(0, true), InlineData(20, false)]
    public void AdaptiveReaderKeepsTheDelayShortWithoutGaps(double ppm, bool gappy)
    {
        var f = new StereoFifo(); var rd = new DriftReader(f, gappy ? 1080 : 780, gappy, true); var l = new float[B]; var r = new float[B]; var c = new float[480]; long w = 0; var rnd = new Random(5);
        double tick = System.Diagnostics.Stopwatch.Frequency, arrive = .0031, pack = .01 * (1 - ppm * 1e-6), late = 0; var delay = new List<float>(); float last = 0, step = 0;
        for (int burst = 0; burst < 100 * 600; burst++) // ten minutes
        {
            double t = 1 + burst * .01;
            while (1 + arrive + late <= t) { for (int i = 0; i < 480; i++) c[i] = (float)Math.Sin(2 * Math.PI * 500 * w++ / 48000) * .5f; f.Write(c, c, (long)((1 + arrive + late) * tick)); arrive += pack; late = rnd.NextDouble() * .001; }
            for (int b = 0; b < 4; b++) { rd.Read(l, r, (long)((t + b * 2e-5) * tick)); if (burst > 500) { foreach (var x in l) { step = Math.Max(step, Math.Abs(x - last)); last = x; } } else last = l[^1]; }
            if (burst > 3000) delay.Add(f.Count);
        }
        delay.Sort(); Assert.Equal(0, rd.Underruns); Assert.True(step < .5 * 2 * Math.PI * 500 / 48000 * 1.05, $"click: {step}"); float mean = delay.Average(), top = delay[^1];
        Assert.True(mean < 420, $"left after a burst: mean {mean}, most {top}");
    }
    [Theory, InlineData(16), InlineData(24), InlineData(32)]
    public void SamplesReachADirectDeviceUnchanged(int bits)
    {
        var b = new byte[4]; double step = bits == 16 ? 1 / 32767.0 : 1 / 8388607.0; float[] all = [0, .5f, -.5f, 1, -1, .001f, -.001f, 1e-5f, 7, -7];
        foreach (var v in all)
        {
            Pcm.Put(b, v, bits); double back = bits == 16 ? BitConverter.ToInt16(b, 0) * step : bits == 32 ? (BitConverter.ToInt32(b, 0) >> 8) * step : ((b[0] << 8 | b[1] << 16 | b[2] << 24) >> 8) * step;
            Assert.Equal(Math.Clamp(v, -1, 1), back, step * .51);
        }
    }
    /// <summary>Finding the shortest delay speeds the sound up a little. That must never be enough to hear as a bend in pitch.</summary>
    [Fact]
    public void AdaptiveReaderShortensTheDelayWithoutBendingThePitch()
    {
        var f = new StereoFifo(); var rd = new DriftReader(f, 1080, true, true); var l = new float[B]; var c = new float[480]; double tick = System.Diagnostics.Stopwatch.Frequency, top = 0;
        for (int burst = 0; burst < 100 * 60; burst++) { double t = 1 + burst * .01; f.Write(c, c, (long)((t - .005) * tick)); for (int b = 0; b < 4; b++) { rd.Read(l, l, (long)(t * tick)); top = Math.Max(top, rd.Ratio); } }
        Assert.InRange(top, 1.0001, 1.0011); Assert.True(rd.Target < 700, $"target {rd.Target}"); Assert.Equal(0, rd.Underruns);
    }
    [Fact]
    public void AdaptiveReaderBacksOffWhenPacketsComeLate()
    {
        var f = new StereoFifo(); var rd = new DriftReader(f, 780, false, true); var l = new float[B]; var c = new float[480]; double tick = System.Diagnostics.Stopwatch.Frequency; var rnd = new Random(9); double arrive = .004; long early = 0;
        for (int burst = 0; burst < 100 * 600; burst++)
        {
            double t = 1 + burst * .01, late = rnd.Next(400) == 0 ? .012 : 0; // now and then a packet is 12 ms late
            while (1 + arrive + late <= t) { f.Write(c, c, (long)((1 + arrive) * tick)); arrive += .01; }
            for (int b = 0; b < 4; b++) rd.Read(l, l, (long)(t * tick)); if (burst == 6000) early = rd.Underruns;
        }
        Assert.True(rd.Underruns < 30, $"{rd.Underruns} gaps, {early} in the first minute"); Assert.True(rd.Target < 2400);
    }
}
