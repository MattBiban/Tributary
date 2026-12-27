namespace Tributary.Dsp;

/// <summary>Bass, mid and treble, 12 dB either way. Turning a knob glides, so it never clicks. Free while all three are at 0.</summary>
public sealed class Tone
{
    readonly Biquad _low = new(), _mid = new(), _high = new(); float _b, _m, _t; int _tail;
    public void Process(ToneState s, float[] l, float[] r, int n) => Process(s.Bass, s.Mid, s.Treble, l, r, n);
    public void Process(float bass, float mid, float treble, float[] l, float[] r, int n)
    {
        bool rest = bass == 0 && mid == 0 && treble == 0 && _b == 0 && _m == 0 && _t == 0;
        if (rest && _tail == 0) return;
        // At 0 dB the filters pass sound through untouched. They run on a little so what they still hold can fade out.
        _tail = rest ? _tail - 1 : 40;
        Glide(_low, BandType.LowShelf, 180, .7, bass, ref _b); Glide(_mid, BandType.Bell, 1200, .6, mid, ref _m); Glide(_high, BandType.HighShelf, 5000, .7, treble, ref _t);
        _low.Process(l, r, n); _mid.Process(l, r, n); _high.Process(l, r, n);
        if (_tail == 0) { _low.Reset(); _mid.Reset(); _high.Reset(); }
    }
    internal static bool Glide(Biquad f, BandType t, double freq, double q, float target, ref float now)
    {
        if (now == target) return false;
        now += Math.Clamp(target - now, -.4f, .4f); f.Set(t, freq, now, q); return true;
    }
}

/// <summary>
/// Front and rear on headphones or two speakers. Sound from behind reaches the ears darker, softer and less focused,
/// so rear does that and front does the opposite. -1 is right in front, 1 is behind, 0 leaves the sound alone.
/// </summary>
public sealed class Position
{
    readonly Biquad _air = new(); float _d, _db, _w = 1, _g = 1; int _tail;
    public void Process(float depth, float[] l, float[] r, int n)
    {
        bool rest = depth == 0 && _d == 0 && _db == 0; if (rest && _tail == 0) return; _tail = rest ? _tail - 1 : 40;
        _d += Math.Clamp(depth - _d, -.03f, .03f); Tone.Glide(_air, BandType.HighShelf, 3500, .6, _d > 0 ? -11 * _d : -4 * _d, ref _db);
        float w = _d > 0 ? 1 + .6f * _d : 1 + .4f * _d, g = _d > 0 ? 1 - .35f * _d : 1, dw = (w - _w) / n, dg = (g - _g) / n;
        for (int i = 0; i < n; i++) { _w += dw; _g += dg; float m = (l[i] + r[i]) * .5f * _g, s = (l[i] - r[i]) * .5f * _w * _g; l[i] = m + s; r[i] = m - s; }
        _w = w; _g = g; _air.Process(l, r, n);
        if (_tail == 0) _air.Reset();
    }
}

/// <summary>Takes out whatever is the same left and right, which is where voices sit in a finished song, and keeps the bass.</summary>
public sealed class NoCentre
{
    readonly Biquad _bass = new(); float _mix; readonly float[] _m = new float[Engine.Block], _x = new float[Engine.Block];
    public NoCentre() => _bass.Set(BandType.LowPass, 120, 0, .707);
    public void Process(bool on, float[] l, float[] r, int n)
    {
        if (!on && _mix == 0) return; if (_mix == 0) _bass.Reset();
        float next = Math.Clamp(_mix + (on ? .1f : -.1f), 0, 1), step = (next - _mix) / n;
        for (int i = 0; i < n; i++) _m[i] = _x[i] = (l[i] + r[i]) * .5f;
        _bass.Process(_x, _m, n);
        for (int i = 0; i < n; i++) { _mix += step; float cut = ((l[i] + r[i]) * .5f - _x[i]) * _mix; l[i] -= cut; r[i] -= cut; }
        _mix = next;
    }
}
