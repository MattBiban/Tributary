using System.Diagnostics;
using Tributary.Audio;
using Tributary.Dsp;
namespace Tributary;

public interface IAudioSource : IDisposable { void Read(Span<float> l, Span<float> r); bool Faulted { get; } string Error { get; } long Underruns { get; } float LatencyMs { get; } }
/// <summary>CanClock is false for sinks that only receive, such as a virtual mic: they never ask the engine for a block.</summary>
public interface IBusSink : IDisposable { void Push(ReadOnlySpan<float> l, ReadOnlySpan<float> r); bool Faulted { get; } string Error { get; } long Underruns { get; } float LatencyMs { get; } bool CanClock => true; }

public sealed class StripRt(StripState state)
{
    public volatile StripState State = state; public volatile IAudioSource? Source; public string SourceError = "", SourceHint = "";
    public readonly float[] L = new float[Engine.Block], R = new float[Engine.Block];
    public readonly Denoiser Denoise = new(); /* Made by Engine.Prepare the first time it is needed. */ public volatile VoiceCleaner? Voice; public readonly Biquad Hpf = new(); public float HpfFreq; public readonly Gate Gate = new(); public readonly Compressor Comp = new();
    public readonly DeEsser Deess = new(); public readonly Equalizer Eq = new(); public readonly PitchShifter Pitch = new(); public readonly Limiter Limit = new(); public readonly Ducker Duck = new(); public readonly Tone Tone = new(); public readonly Position Position = new(); public readonly NoCentre NoCentre = new();
    public Ramp Windows, Trim, Fader; public readonly Ramp[] Sends = new Ramp[MixerState.BusCount]; public Ramp Rev, Dly, RevPre, DlyPre;
    public float PeakL, PeakR, KeyDb = -120; public volatile int BlockedSends; /* The part of it that is held back because the app is already heard there. */ public int Direct; /* Which recording track this input writes to, wherever it moves meanwhile. */ public volatile int Track = -1;
    /// <summary>How long noise removal holds this input back, and whether this PC is too slow for the one that was chosen.</summary>
    public float CleanMs => !State.Denoise.On ? 0 : Voice is { DelayMs: > 0 } v ? v.DelayMs : State.Denoise.Kind == DenoiseKind.Light || Slow ? 512 / 48f : 0; public bool Slow => State.Denoise is { On: true, Kind: not DenoiseKind.Light } d && Voice?.TooSlow(d.Kind == DenoiseKind.Best) == true;
    /* The place the open stream records from, for the feedback guard. */ public volatile string Open = ""; /* Captured per app, so before Windows' own volume. */ public volatile bool FromApps;
}

public sealed class BusRt(BusState state)
{
    public volatile BusState State = state; public volatile IBusSink? Sink; public string SinkError = ""; /* Where the open stream plays to. */ public volatile string Open = "";
    public readonly float[] L = new float[Engine.Block], R = new float[Engine.Block];
    public readonly Equalizer Eq = new(); public readonly Compressor Comp = new(); public readonly Limiter Limiter = new(); public readonly SyncDelay Delay = new(); public readonly Loudness Loudness = new();
    public Ramp Fader, RevRet, DlyRet; public float PeakL, PeakR;
}

/// <summary>
/// The mixer graph. It has no thread of its own: whichever output is the clock master calls <see cref="ProcessBlock"/>
/// when it needs samples. Nothing in ProcessBlock may allocate, lock on control-side state, or call into the OS.
/// </summary>
public sealed class Engine : IDisposable
{
    public const int Rate = 48000, Block = 120;
    public volatile StripRt[] Strips = []; public readonly BusRt[] Buses; public volatile MixerState State;
    public readonly Soundboard Soundboard = new(); public readonly Player Player = new(); public readonly Recorder Recorder = new();
    public volatile IBusSink? Master; /* The volume Windows shows for Tributary's speakers. */ public volatile float WindowsGain = 1; /* Listening in would close a feedback loop. */ public volatile bool ListenBlocked; public float CpuLoad; public long Blocks;
    readonly object _gate = new(); readonly Reverb _rev = new(); readonly Echo _echo = new();
    readonly float[] _rl = new float[Block], _rr = new float[Block], _dl = new float[Block], _dr = new float[Block], _hl = new float[Block], _hr = new float[Block];
    Ramp _own, _heard;
    readonly float[] _tapRing = new float[4096]; int _tapPos; volatile int _tap = -1; long _lastPull; volatile bool _stop; Thread? _watch;

    public Engine(MixerState s) { State = s; Buses = [.. s.Buses.Select(b => new BusRt(b))]; Apply(s); }

    /// <summary>Points the graph at a state object. Strips that still exist keep their DSP history and audio source.</summary>
    public void Apply(MixerState s)
    {
        var old = Strips; var next = s.Strips.Select(x => old.FirstOrDefault(o => o.State.Id == x.Id) is { } o ? Swap(o, x) : new StripRt(x)).ToArray();
        for (int i = 0; i < Buses.Length; i++) Buses[i].State = s.Buses[i];
        lock (_gate) { State = s; Strips = next; }
        foreach (var o in old) if (!next.Contains(o)) { var src = o.Source; o.Source = null; src?.Dispose(); o.Voice?.Dispose(); }
        static StripRt Swap(StripRt o, StripState x) { o.State = x; return o; }
    }

    /// <summary>Gets everything ready that ProcessBlock may not make itself. Control thread only.</summary>
    public void Prepare() { foreach (var s in Strips) if (s.Voice == null && s.State.Denoise is { On: true, Kind: not DenoiseKind.Light }) { s.Voice = new(); if (!Strips.Contains(s)) s.Voice.Dispose(); } }

    /// <summary>Gives an input its audio. Returns false when that input was deleted in the meantime, so its stream never stays open unseen.</summary>
    public bool Attach(StripRt s, IAudioSource source) { lock (_gate) { if (!Strips.Contains(s)) return false; s.Source = source; return true; } }

    /// <summary>Starts a recording. Each input keeps its track while it lives, wherever it moves on the desk.</summary>
    public void Record(string folder, IEnumerable<(int, string)> buses, IEnumerable<(int, string)> strips) { var s = Strips; for (int i = 0; i < s.Length; i++) s[i].Track = i; Recorder.Start(folder, buses, strips); }

    public void StartWatchdog()
    {
        // Keeps meters, recording and capture buffers alive when no output device is running.
        _watch = new Thread(() =>
        {
            Native.timeBeginPeriod(1); long next = 0; double perBlock = (double)Stopwatch.Frequency * Block / Rate, due = 0;
            while (!_stop)
            {
                Thread.Sleep(3); long now = Stopwatch.GetTimestamp();
                if (now - Volatile.Read(ref _lastPull) < Stopwatch.Frequency / 8) { next = 0; continue; }
                if (next == 0 || now - due > Stopwatch.Frequency / 4) { next = 1; due = now; }
                while (due <= now) { ProcessBlock(); due += perBlock; }
            }
            Native.timeEndPeriod(1);
        }) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Tributary clock fallback" };
        _watch.Start();
    }
    public void MasterPull() { Volatile.Write(ref _lastPull, Stopwatch.GetTimestamp()); ProcessBlock(); }

    /// <summary>Spectrum tap: 0..15 strips, 100..107 buses, -1 off.</summary>
    public int SpectrumTap { get => _tap; set => _tap = value; }
    public void CopyTap(float[] dst) { int p = _tapPos; for (int i = 0; i < dst.Length; i++) dst[i] = _tapRing[(p - dst.Length + i) & 4095]; }
    void Tap(float[] l, float[] r) { for (int i = 0; i < Block; i++) { _tapRing[_tapPos] = (l[i] + r[i]) * .5f; _tapPos = (_tapPos + 1) & 4095; } }

    public void ProcessBlock()
    {
        lock (_gate)
        {
            long t0 = Stopwatch.GetTimestamp(); var strips = Strips; var st = State; bool solo = false;
            foreach (var b in Buses) { Array.Clear(b.L); Array.Clear(b.R); }
            Array.Clear(_rl); Array.Clear(_rr); Array.Clear(_dl); Array.Clear(_dr);
            for (int i = 0; i < strips.Length; i++) { PreFader(strips[i]); solo |= strips[i].State.Solo; if (_tap == i) Tap(strips[i].L, strips[i].R); }
            for (int i = 0; i < strips.Length; i++)
            {
                var s = strips[i]; var p = s.State; float key = -120; bool wet = (s.BlockedSends & DeviceManager.EffectsBit) == 0; float rev = wet ? p.Reverb : 0, dly = wet ? p.Delay : 0;
                if (p.Duck.On) for (int k = 0; k < strips.Length; k++) if (k != i && strips[k].State.Id == p.Duck.Key && !strips[k].State.Mute) key = strips[k].KeyDb;
                float duck = s.Duck.Next(p.Duck, key, Block);
                Recorder.PushStrip(s.Track, s.L, s.R);
                s.RevPre.Mix(p.ReverbPost || p.Mute ? 0 : rev, s.L, s.R, _rl, _rr, Block); s.DlyPre.Mix(p.DelayPost || p.Mute ? 0 : dly, s.L, s.R, _dl, _dr, Block);
                s.Fader.Apply(p.Mute ? 0 : Db.ToLin(p.Gain) * duck, s.L, s.R, Block);
                s.PeakL = Peak(s.L, s.PeakL); s.PeakR = Peak(s.R, s.PeakR);
                int blocked = s.BlockedSends;
                for (int b = 0; b < Buses.Length; b++)
                {
                    // Solo only affects monitor buses (A). What a stream or call hears (B) never changes by accident.
                    bool on = p.Sends[b] && (blocked >> b & 1) == 0 && !(solo && !p.Solo && b < 5);
                    s.Sends[b].Mix(on ? Db.ToLin(p.SendGain[b]) : 0, s.L, s.R, Buses[b].L, Buses[b].R, Block);
                }
                s.Rev.Mix(p.ReverbPost ? rev : 0, s.L, s.R, _rl, _rr, Block); s.Dly.Mix(p.DelayPost ? dly : 0, s.L, s.R, _dl, _dr, Block);
            }
            _rev.Process(st.Fx.Reverb, _rl, _rr, Block); _echo.Process(st.Fx.Delay, _dl, _dr, Block);
            // A1 goes last, so it can carry another finished mix when the user listens in on one.
            int listen = st.Settings.Listen; if (listen <= 0 || listen >= Buses.Length || ListenBlocked) listen = 0; Array.Clear(_hl); Array.Clear(_hr);
            for (int n = 1; n <= Buses.Length; n++)
            {
                int i = n % Buses.Length; var b = Buses[i]; var p = b.State; float ret = st.Fx.Sends[i] ? 1 : 0;
                b.RevRet.Mix(ret, _rl, _rr, b.L, b.R, Block); b.DlyRet.Mix(ret, _dl, _dr, b.L, b.R, Block);
                if (i == 0) { _own.Apply(listen == 0 ? 1 : 0, b.L, b.R, Block); _heard.Mix(listen == 0 ? 0 : 1, _hl, _hr, b.L, b.R, Block); }
                if (p.Mono) for (int k = 0; k < Block; k++) b.L[k] = b.R[k] = (b.L[k] + b.R[k]) * .5f;
                b.Eq.Process(p.Eq, b.L, b.R, Block); b.Comp.Process(p.Comp, b.L, b.R, Block);
                b.Fader.Apply(p.Mute ? 0 : Db.ToLin(p.Gain), b.L, b.R, Block);
                Clean(b.L); Clean(b.R);
                b.Limiter.Process(p.Limiter, p.Ceiling, b.L, b.R, Block); b.Loudness.Process(b.L, b.R, Block);
                b.PeakL = Peak(b.L, b.PeakL); b.PeakR = Peak(b.R, b.PeakR);
                if (_tap == 100 + i) Tap(b.L, b.R);
                Recorder.PushBus(i, b.L, b.R);
                if (i == listen && i != 0) { Array.Copy(b.L, _hl, Block); Array.Copy(b.R, _hr, Block); }
                b.Delay.Process(p.DelayMs, b.L, b.R, Block); b.Sink?.Push(b.L, b.R);
            }
            Blocks++; float load = (float)((Stopwatch.GetTimestamp() - t0) / (double)Stopwatch.Frequency * Rate / Block); CpuLoad += (load - CpuLoad) * .01f;
        }
    }

    void PreFader(StripRt s)
    {
        var p = s.State; float[] l = s.L, r = s.R; var src = s.Source;
        if (src == null) { Array.Clear(l); Array.Clear(r); } else src.Read(l, r);
        Clean(l); Clean(r); s.Windows.Apply(s.FromApps ? WindowsGain : 1, l, r, Block);
        s.Trim.Apply(Db.Raw(p.Trim), l, r, Block);
        if (p.Mono) for (int i = 0; i < Block; i++) l[i] = r[i] = (l[i] + r[i]) * .5f;
        s.NoCentre.Process(p.NoCentre, l, r, Block); Denoise(s, p.Denoise, l, r);
        if (p.Hpf.On) { if (s.HpfFreq != p.Hpf.Freq) { s.HpfFreq = p.Hpf.Freq; s.Hpf.Set(BandType.HighPass, p.Hpf.Freq, 0, .707); } s.Hpf.Process(l, r, Block); }
        s.Gate.Process(p.Gate, l, r, Block); s.Pitch.Process(p.Pitch, l, r, Block); s.Tone.Process(p.Tone, l, r, Block); s.Eq.Process(p.Eq, l, r, Block);
        s.Deess.Process(p.Deess, l, r, Block); s.Comp.Process(p.Comp, l, r, Block); Saturator.Process(p.Drive, l, r, Block);
        s.Limit.Insert(p.Limit.On, p.Limit.Ceiling, l, r, Block);
        s.Position.Process(p.Depth, l, r, Block);
        float w = p.Width, gl = p.Pan > 0 ? 1 - p.Pan : 1, gr = p.Pan < 0 ? 1 + p.Pan : 1;
        if (w != 1 || p.Pan != 0) for (int i = 0; i < Block; i++) { float m = (l[i] + r[i]) * .5f, d = (l[i] - r[i]) * .5f * w; l[i] = (m + d) * gl; r[i] = (m - d) * gr; }
        s.KeyDb = Db.FromLin(MathF.Max(Peak(l, 0), Peak(r, 0)));
    }
    static void Denoise(StripRt s, DenoiseState d, float[] l, float[] r)
    {
        bool smart = d.On && d.Kind != DenoiseKind.Light, slow = s.Slow;
        if (!slow) s.Voice?.Process(smart, d.Kind == DenoiseKind.Best, d.Amount, l, r, Block); s.Denoise.Process(d.On && (!smart || slow), d.Amount, l, r, Block);
    }
    static float Peak(float[] x, float start) { float m = start; for (int i = 0; i < x.Length; i++) { float a = MathF.Abs(x[i]); if (a > m) m = a; } return m; }
    static void Clean(float[] x) { for (int i = 0; i < x.Length; i++) if (!(MathF.Abs(x[i]) < 64)) x[i] = 0; }
    public static float TakePeak(ref float f) => Interlocked.Exchange(ref f, 0);

    public void Dispose()
    {
        _stop = true; _watch?.Join(500); Master = null; Recorder.Dispose(); Player.Shutdown();
        foreach (var b in Buses) { var k = b.Sink; b.Sink = null; k?.Dispose(); }
        foreach (var s in Strips) { var k = s.Source; s.Source = null; k?.Dispose(); s.Voice?.Dispose(); }
    }
}
