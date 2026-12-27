namespace Tributary.Dsp;

/// <summary>
/// What a sound engineer does to a voice: brings its tone close to a good microphone's, keeps it equally loud, and softens sharp S sounds.
/// It works on the spectrum that <see cref="VoiceNetwork"/> leaves, 100 times a second and on that network's thread, so it adds no delay.
/// It only learns while somebody speaks, and what voices differ in by nature stays theirs.
/// </summary>
public sealed class Studio
{
    const int Bins = VoiceNetwork.Bins, Bands = 12, From = 2, To = 360; const float Goal = -18, Faintest = -55;
    static readonly float[] Centre = [100, 160, 250, 400, 630, 1000, 1600, 2500, 4000, 6300, 10000, 15000],
        // A good voice at each of them, in dB for equal widths: halfway between published averages (Byrne and others, 1994) and studio recordings, and 1 dB more from 2.5 kHz up.
        Good = [8.1f, 10.4f, 10.2f, 9.6f, 6.9f, 1.3f, -3.1f, -8.6f, -14.4f, -18.6f, -22.1f, -28.5f],
        // How far voices stray from that by nature, how much each band says about the whole, and the most it is raised.
        Own = [5.6f, 4.2f, 3.2f, 1.8f, 1.4f, 1.4f, 1.4f, 1.4f, 1.8f, 2.1f, 2.8f, 3.5f], Weight = [0, .3f, 1, 1, 1, 1, 1, 1, .7f, .4f, .2f, 0], Most = [3, 6, 9, 12, 12, 12, 12, 12, 12, 15, 15, 12];
    static readonly int[] Band = new int[Bins]; static readonly float[] Part = new float[Bins], Share = new float[Bands], Ear = new float[Bins], Rumble = new float[Bins], Edge = new float[Bins];
    static Studio()
    {
        // How the ear weighs a frequency, by ITU-R BS.1770: the same two filters as in Loudness.
        static double Filter(double w, double b0, double b1, double b2, double a1, double a2) { var z = System.Numerics.Complex.FromPolarCoordinates(1, -w); var h = (b0 + z * (b1 + z * b2)) / (1 + z * (a1 + z * a2)); return h.Real * h.Real + h.Imaginary * h.Imaginary; }
        for (int k = 0; k < Bins; k++)
        {
            float f = k * 50; int j = 0; while (j < Bands - 2 && Centre[j + 1] <= f) j++; Band[k] = j; Part[k] = f <= Centre[0] ? 0 : MathF.Min(1, MathF.Log(f / Centre[j]) / MathF.Log(Centre[j + 1] / Centre[j]));
            double w = Math.PI * k / (Bins - 1); Ear[k] = (float)(Filter(w, 1.53512485958697, -2.69169618940638, 1.19839281085285, -1.69065929318241, .73248077421585) * Filter(w, 1, -2, 1, -1.99004745483398, .99007225036621));
            Rumble[k] = f < 40 ? -24 + f * .3f : f < 80 ? (f - 80) * .3f : 0; Edge[k] = Math.Clamp((f - 4000) / 1500, 0, 1); if (k is >= From and <= To) { Share[j] += 1 - Part[k]; Share[j + 1] += Part[k]; }
        }
    }
    /// <summary>What to multiply each frequency with, after <see cref="Next"/>.</summary>
    public readonly float[] Gain = new float[Bins];
    readonly float[] _power = new float[Bins], _now = new float[Bands], _mean = new float[Bands], _off = new float[Bands], _tone = new float[Bands]; float _mix, _top, _rise, _voice, _gain, _press, _soft; int _heard;
    /// <summary>Loudness of the power in one frame, for a voice that both ears hear alike.</summary>
    static float Lufs(float power) => -.691f + 10 * MathF.Log10(power * (4f / 960 / 480) + 1e-12f);

    /// <summary>Takes the next 10 ms. False when there is nothing to do, because it is off and has faded out.</summary>
    public bool Next(float[] re, float[] im, float amount)
    {
        _mix += (amount - _mix) * .1f; if (amount == 0 && _mix < .01f) { if (_mix > 0) Forget(); return false; }
        float loud = 0, sharp = 0; Array.Clear(_now);
        for (int k = 0; k < Bins; k++) { float p = _power[k] = re[k] * re[k] + im[k] * im[k]; loud += p * Ear[k]; if (k is >= From and <= To) { int j = Band[k]; _now[j] += p * (1 - Part[k]); _now[j + 1] += p * Part[k]; } }
        // Somebody speaks when it isn't much quieter than lately. The mark for that rises too slowly for a bump on the desk, falls with whoever speaks, and hardly while nobody does.
        // Once it has risen by a lot, somebody is back: what was learned meanwhile, from typing for example, counts little.
        float level = Lufs(loud); if (_heard == 0) _top = level; bool back = false;
        if (level > _top) { float up = MathF.Min(level - _top, 2); _top += up; back = _rise < 15 && _rise + up >= 15; _rise += up; } else { _rise = 0; _top -= level > _top - 25 ? .03f : .0001f; }
        // And one moment never counts more than 16 others.
        if (back) _heard = Math.Min(_heard, 30); float fair = back || _heard < 30 ? 1 : MathF.Min(1, 16 * _voice / (loud + 1e-9f)); bool voice = level > MathF.Max(_top - 18, Faintest); if (voice) { _heard++; Learn(fair); }
        loud = 0; for (int k = 0; k < Bins; k++) { int j = Band[k]; float g = Gain[k] = Db.Raw((_tone[j] + (_tone[j + 1] - _tone[j]) * Part[k] + Rumble[k]) * _mix), p = _power[k] * g * g * Ear[k]; loud += p; if (k is >= 90 and < 240) sharp += p; }
        // One gain for the whole voice moves slowly, and counts what the lighter hand below takes off where the voice sticks out.
        if (voice) { float now = loud * fair * Db.Raw(2 * _press); _voice += (now - _voice) * (back && now > _voice ? 1 : MathF.Max(1f / _heard, .006f)); float to = Math.Clamp(Goal - Lufs(_voice), -15, 20) * MathF.Min(1, _heard / 40f); _gain += (to - _gain) * (to < _gain ? back ? 1 : .1f : .03f); }
        float over = Lufs(loud) + _gain - Goal - 2, press = over > 0 ? over * -.5f : 0; _press += (press - _press) * (press < _press ? .6f : .08f);
        float soft = _heard > 0 ? -Math.Clamp((Lufs(sharp) - Lufs(_voice) + 3) * .7f, 0, 10) : 0; _soft += (soft - _soft) * (soft < _soft ? .7f : .25f);
        float all = Db.Raw((_gain + _press) * _mix), top = Db.Raw(_soft * _mix) - 1; for (int k = 0; k < Bins; k++) Gain[k] *= all * (1 + top * Edge[k]); return true;
    }
    /// <summary>Starts over, for another voice or microphone.</summary>
    public void Forget() { _mix = _rise = _voice = _gain = _press = _soft = _heard = 0; Array.Clear(_mean); Array.Clear(_tone); }
    /// <summary>Compares the voice so far with a good one. The first second counts less, and the longer it speaks, the steadier this gets.</summary>
    void Learn(float fair)
    {
        float part = MathF.Max(1f / _heard, 1 / (250 * MathF.Min(4, 1 + _heard * .001f))), mid = 0, sum = 0, sure = MathF.Min(1, _heard * .01f);
        for (int b = 0; b < Bands; b++) { _mean[b] += (_now[b] * fair / Share[b] - _mean[b]) * part; _off[b] = Good[b] - 10 * MathF.Log10(_mean[b] + 1e-12f); mid += _off[b] * Weight[b]; sum += Weight[b]; }
        for (int b = 0; b < Bands; b++) { float d = _off[b] - mid / sum, own = Math.Clamp(d, -Own[b], Own[b]); _off[b] = Math.Clamp(d - own * .7f, -12, Most[b]); }
        for (int b = 0; b < Bands; b++) { float even = .2f * _off[Math.Max(0, b - 1)] + .6f * _off[b] + .2f * _off[Math.Min(Bands - 1, b + 1)]; _tone[b] += (even * sure - _tone[b]) * .02f; }
    }
}
