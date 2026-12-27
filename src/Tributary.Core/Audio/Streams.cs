using System.Diagnostics;
using System.Runtime.InteropServices;
using Tributary.Dsp;
namespace Tributary.Audio;

/// <summary>Microphone, line-in, whole-device loopback or single-app capture.</summary>
public sealed unsafe class CaptureStream : IAudioSource
{
    readonly StereoFifo _fifo = new(); readonly DriftReader _reader; readonly Thread _t; readonly ManualResetEventSlim _ready = new(); volatile bool _stop; int _chunk = 480;
    public bool Faulted { get; private set; } public string Error { get; private set; } = ""; public long Underruns => _reader.Underruns; public float LatencyMs => (_reader.Target + DriftReader.Lag) / 48f;
    /// <param name="raw">Takes a microphone without the effects of Windows and its driver.</param>
    public CaptureStream(SourceKind kind, string deviceId, int pid, bool quick, bool raw = false)
    {
        bool gappy = kind != SourceKind.Device; _reader = new DriftReader(_fifo, gappy ? 1080 : 780, gappy, quick);
        _t = new Thread(() => Run(kind, deviceId, pid, quick, raw)) { IsBackground = true, Name = $"Capture {kind}" }; _t.Start(); _ready.Wait(4000);
    }
    void Run(SourceKind kind, string id, int pid, bool quick, bool raw)
    {
        IntPtr mm = 0; IAudioClient? c = null; object? service = null; using var ev = new AutoResetEvent(false);
        try
        {
            c = kind == SourceKind.App ? Client.ForProcess(pid) : Client.ForDevice(id); int ch; raw = raw && Client.Raw(c);
            try { ch = Client.Init(c, kind == SourceKind.Device ? 0 : Client.Loopback, quick, ev, out _, kind == SourceKind.App ? 200000 : 0); }
            catch (AudioException) when (raw) { Marshal.ReleaseComObject(c); c = null; c = Client.ForDevice(id); ch = Client.Init(c, 0, quick, ev, out _); }
            Native.Check(c.GetService(typeof(IAudioCaptureClient).GUID, out service), "Can't start device"); var cap = (IAudioCaptureClient)service;
            float[] l = new float[8192], r = new float[8192]; mm = Native.ProAudio(); Native.Check(c.Start(), "Can't start device"); _ready.Set();
            while (!_stop)
            {
                ev.WaitOne(100);
                while (true)
                {
                    Native.Check(cap.GetNextPacketSize(out uint next), "Capture stopped"); if (next == 0) break;
                    Native.Check(cap.GetBuffer(out var p, out uint n, out uint fl, out _, out _), "Capture stopped"); if (n == 0) break;
                    float* d = (float*)p; bool silent = (fl & 2) != 0;
                    for (int off = 0; off < n;)
                    {
                        int k = Math.Min((int)n - off, l.Length);
                        for (int i = 0; i < k; i++) { float* q = d + (off + i) * ch; l[i] = silent ? 0 : q[0]; r[i] = silent ? 0 : ch > 1 ? q[1] : q[0]; }
                        _fifo.Write(l.AsSpan(0, k), r.AsSpan(0, k)); off += k;
                    }
                    _chunk = (int)n; Native.Check(cap.ReleaseBuffer(n), "Capture stopped");
                }
            }
        }
        catch (Exception e) { Error = e.Message; Faulted = true; }
        finally { try { c?.Stop(); } catch { } if (service != null) Marshal.ReleaseComObject(service); if (c != null) Marshal.ReleaseComObject(c); Native.Revert(mm); _ready.Set(); }
    }
    public void Read(Span<float> l, Span<float> r) => _reader.Read(l, r);
    public void Dispose() { _stop = true; _t.Join(1500); }
}

/// <summary>Every app without an input of its own: one capture per app, added up. <see cref="AppTree.Rest"/> decides which.</summary>
public sealed class RestStream : IAudioSource
{
    readonly Dictionary<int, (CaptureStream? stream, long retry)> _all = []; volatile CaptureStream[] _live = []; bool _gone; readonly float[] _l = new float[Engine.Block], _r = new float[Engine.Block];
    public bool Faulted => false; public string Error => ""; public long Underruns { get { long n = 0; foreach (var s in _live) n += s.Underruns; return n; } } public float LatencyMs { get { float m = 0; foreach (var s in _live) m = MathF.Max(m, s.LatencyMs); return m; } }
    /// <summary>Starts and stops captures until exactly these processes are heard. Control thread only.</summary>
    public void Track(IReadOnlySet<int> pids, bool quick)
    {
        long now = Environment.TickCount64; var gone = new List<CaptureStream>(); bool changed = false;
        foreach (var (pid, (s, retry)) in _all.ToArray()) if (!pids.Contains(pid) || (s == null || s.Faulted) && now >= retry) { _all.Remove(pid); if (s != null) { gone.Add(s); changed = true; } }
        foreach (int pid in pids) if (!_all.ContainsKey(pid)) { var s = new CaptureStream(SourceKind.App, "", pid, quick); if (s.Faulted) { s.Dispose(); s = null; } _all[pid] = (s, now + 3000); changed |= s != null; }
        // The input can be deleted while an app is being opened. Then nobody would ever close that capture.
        CaptureStream[] open = [.. _all.Values.Select(x => x.stream).OfType<CaptureStream>()]; lock (_all) if (_gone) { gone.AddRange(open); _all.Clear(); } else if (changed) _live = open;
        foreach (var s in gone) s.Dispose();
    }
    public void Read(Span<float> l, Span<float> r)
    {
        l.Clear(); r.Clear(); var a = _l.AsSpan(0, l.Length); var b = _r.AsSpan(0, r.Length);
        foreach (var s in _live) { s.Read(a, b); for (int i = 0; i < a.Length; i++) { l[i] += a[i]; r[i] += b[i]; } }
    }
    public void Dispose() { CaptureStream[] l; lock (_all) { _gone = true; l = _live; _live = []; } foreach (var s in l) s.Dispose(); }
}

public sealed unsafe class RenderStream : IBusSink
{
    readonly Engine _e; readonly StereoFifo _fifo = new(); readonly DriftReader _reader; readonly Thread _t; readonly ManualResetEventSlim _ready = new(); volatile bool _stop; /* How much sound is queued for the device after each fill, and how much of that is reserve. */ volatile uint _goal; uint _reserve = 48; long _dry; bool _wasMaster;
    public bool Faulted { get; private set; } public string Error { get; private set; } = ""; public long Underruns => _reader.Underruns + Volatile.Read(ref _dry);
    public float LatencyMs => (Direct ? _goal * 2000f / Rate + (Rate == Engine.Rate ? 0 : RateConverter.DelayMs) : _goal / 48f) + (_e.Master == this ? 0 : _reader.Target / 48f);
    /* Windows hands over microphone packets at the very moment it asks for sound. Working a little later catches them, instead of having them wait for the next turn. */ const double Later = 3;
    /// <summary>Straight to the device, past Windows' effects.</summary>
    public bool Direct { get; private set; }
    /// <summary>Why Windows didn't allow that, or 0. The device may never allow it (no fitting format, or not permitted), or just not at this moment.</summary>
    public int Refused { get; private set; } public bool MayPass => Refused != 0 && (uint)Refused is not (0x88890008 or 0x8889000E);
    /// <summary>What the device runs at. Chosen by us for a direct stream, by Windows for any other.</summary>
    public int Rate { get; private set; } = Engine.Rate;
    /// <summary>What it could run at, for a direct stream.</summary>
    public int[] Rates { get; private set; } = [];
    /// <summary>The driver changes this sound on its way out.</summary>
    public bool Effects { get; private set; }
    /* Only for a direct stream to a device without a volume of its own: there Windows' volume would do nothing. */ readonly NAudio.CoreAudioApi.MMDevice? _dev; volatile float _level = 1; float _now;
    public RenderStream(Engine e, string deviceId, bool quick, int rate = 0, Action? woken = null)
    {
        _e = e; _reader = new DriftReader(_fifo, 960, false, quick);
        if (rate != 0)
        {
            try
            {
                using var en = new NAudio.CoreAudioApi.MMDeviceEnumerator(); var d = en.GetDevice(deviceId);
                if (d.AudioEndpointVolume.HardwareSupport.HasFlag(NAudio.CoreAudioApi.EEndpointHardwareSupport.Volume)) d.Dispose(); else { _dev = d; d.AudioEndpointVolume.OnVolumeNotification += _ => woken?.Invoke(); Follow(); }
            }
            catch (COMException) { /* It was unplugged a moment ago. Opening it, which comes next, says so. */ }
        }
        _t = new Thread(() => Run(deviceId, quick, rate)) { IsBackground = true, Name = "Render" }; _t.Start(); _ready.Wait(4000);
    }
    public void Push(ReadOnlySpan<float> l, ReadOnlySpan<float> r) => _fifo.Write(l, r);
    /// <summary>Takes over the volume Windows shows for the device. Control thread only.</summary>
    public void Follow() { if (_dev != null) try { var v = _dev.AudioEndpointVolume; _level = v.Mute ? 0 : Db.Raw(v.MasterVolumeLevel); } catch (COMException) { /* The device was unplugged a moment ago. */ } }
    void Run(string id, bool quick, int rate)
    {
        IntPtr mm = 0; IAudioClient? c = null; using var ev = new AutoResetEvent(false); using var timer = new Native.FineTimer(); int overslept = 0; long before = 0; object? service = null;
        try
        {
            int ch = 2, bits = 0; uint period = 0; if (rate != 0) c = Open(id, rate, quick, ev, out bits); Direct = c != null;
            if (c == null) { c = Client.ForDevice(id); ch = Client.Init(c, 0, quick, ev, out period); Effects = Client.Effects(c); if (Client.WindowsRate(c) is > 0 and var own) Rate = own; }
            Native.Check(c.GetBufferSize(out uint buffer), "Can't start device"); if (Direct) period = buffer; var turned = Direct && Rate != Engine.Rate ? new RateConverter(Rate) : null; _goal = quick ? Math.Min(period + _reserve, buffer) : buffer; int woken = 0;
            Native.Check(c.GetService(typeof(IAudioRenderClient).GUID, out service), "Can't start device"); var ren = (IAudioRenderClient)service;
            Native.Check(ren.GetBuffer(_goal, out _), "Can't start device"); ren.ReleaseBuffer(_goal, 2);
            float[] l = new float[buffer], r = new float[buffer], ml = turned == null ? l : new float[buffer * 2], mr = turned == null ? r : new float[buffer * 2]; /* As the mixer makes it, and as the device takes it. */ mm = Native.ProAudio(); Native.Check(c.Start(), "Can't start device"); _ready.Set();
            while (!_stop)
            {
                bool turn = ev.WaitOne(100); long t = Stopwatch.GetTimestamp(); Native.Check(c.GetCurrentPadding(out uint pad), "Playback stopped");
                // A direct stream swaps two whole buffers, so every turn fills one. Coming late means the device played the old one twice.
                if (Direct) { if (!turn) continue; if (woken > 10 && Stopwatch.GetElapsedTime(before, t).TotalMilliseconds > period * 1900.0 / Rate) Volatile.Write(ref _dry, _dry + 1); before = t; pad = 0; if (woken <= 10) woken++; }
                // The device takes one period at a time. Nothing left at all means the last one came up short, so queue more from now on.
                if (!Direct && pad == 0 && woken > 10) { Volatile.Write(ref _dry, _dry + 1); if (quick) { _reserve = Math.Min(_reserve + 96, buffer - Math.Min(period, buffer)); _goal = Math.Min(period + _reserve, buffer); } } if (!Direct && woken <= 10) woken++;
                int n = (int)_goal - (int)pad, m = turned?.Need(n) ?? n; if (n <= 0) continue;
                bool master = _e.Master == this;
                // There are 10 ms until the next turn. If the timer ever takes more than half of that, it isn't worth the risk.
                if (master && quick && !Direct && period >= 480 && pad < _goal / 2 && timer.Works && overslept < 3) { timer.Wait(Later); if (Stopwatch.GetElapsedTime(t).TotalMilliseconds > 5) overslept++; }
                if (master)
                {
                    // After a stall the fallback clock has filled the queue. Playing that out would leave this output late for good.
                    if (!_wasMaster || _fifo.Count > Engine.Block) _fifo.Skip(_fifo.Count);
                    // Bus.Sink may not point here yet while the device manager is still wiring things up, hence the bounded loop.
                    for (int guard = 0; _fifo.Count < m && guard < 100 && _e.Master == this; guard++) _e.MasterPull();
                    int have = Math.Min(m, _fifo.Count);
                    for (int i = 0; i < have; i++) _fifo.Pop(out ml[i], out mr[i]);
                    for (int i = have; i < m; i++) ml[i] = mr[i] = 0;
                }
                else _reader.Read(ml.AsSpan(0, m), mr.AsSpan(0, m));
                turned?.Run(ml.AsSpan(0, m), mr.AsSpan(0, m), l.AsSpan(0, n), r.AsSpan(0, n));
                _wasMaster = master;
                Native.Check(ren.GetBuffer((uint)n, out var p), "Playback stopped"); float* d = (float*)p;
                if (Direct) Write((byte*)p, bits, l, r, n);
                else if (ch == 1) for (int i = 0; i < n; i++) d[i] = (l[i] + r[i]) * .5f;
                else for (int i = 0; i < n; i++, d += ch) { d[0] = l[i]; d[1] = r[i]; for (int k = 2; k < ch; k++) d[k] = 0; }
                Native.Check(ren.ReleaseBuffer((uint)n, 0), "Playback stopped");
            }
        }
        catch (Exception e) { Error = e.Message; Faulted = true; }
        // Both parts have to go: a direct stream keeps everyone else off the device until the last one is released.
        finally { try { c?.Stop(); } catch { } if (service != null) Marshal.ReleaseComObject(service); if (c != null) Marshal.ReleaseComObject(c); Native.Revert(mm); _ready.Set(); }
    }
    /// <summary>Opens the device directly at the chosen rate. One that doesn't take it gets the next best, which still beats going back to Windows' effects.</summary>
    IAudioClient? Open(string id, int rate, bool quick, AutoResetEvent ev, out int bits)
    {
        Rates = Client.Rates(id); int to = new[] { rate, Engine.Rate, 96000, 44100, 192000, 88200, 176400 }.FirstOrDefault(Rates.Contains, rate);
        var c = Client.Direct(id, to, (uint)(to / (quick ? 200 : 50)), ev, out bits, out int why); Refused = why; if (c != null) Rate = to; else Rates = []; return c;
    }
    uint _seed = 2463534242; float Noise() { _seed ^= _seed << 13; _seed ^= _seed >> 17; _seed ^= _seed << 5; return _seed / 4294967296f - .5f; }
    /// <summary>Whole numbers, as the device takes them. The level moves slowly, so opening the device never starts with a bang.</summary>
    void Write(byte* p, int bits, float[] l, float[] r, int n)
    {
        int size = bits / 8; var to = new Span<byte>(p, n * 2 * size);
        for (int i = 0; i < n; i++)
        {
            _now += Math.Clamp(_level - _now, -.0005f, .0005f);
            // 16 bits are few enough to hear the rounding on quiet sounds; a little noise turns that into plain hiss.
            Pcm.Put(to[(i * 2 * size)..], l[i] * _now, bits, bits == 16 ? Noise() + Noise() : 0); Pcm.Put(to[((i * 2 + 1) * size)..], r[i] * _now, bits, bits == 16 ? Noise() + Noise() : 0);
        }
    }
    public void Dispose() { _stop = true; _t.Join(1500); _dev?.Dispose(); }
}

public sealed class ToneSource(bool noise) : IAudioSource
{
    double _p; uint _s = 2463534242; float _b0, _b1, _b2;
    public bool Faulted => false; public string Error => ""; public long Underruns => 0; public float LatencyMs => 0;
    public void Read(Span<float> l, Span<float> r)
    {
        for (int i = 0; i < l.Length; i++)
        {
            float v;
            if (noise) { _s ^= _s << 13; _s ^= _s >> 17; _s ^= _s << 5; float w = _s / 2147483648f - 1; _b0 = .99765f * _b0 + w * .099046f; _b1 = .963f * _b1 + w * .2965164f; _b2 = .57f * _b2 + w * 1.0526913f; v = (_b0 + _b1 + _b2 + w * .1848f) * .03f; }
            else { v = (float)Math.Sin(_p) * .1f; _p += 2 * Math.PI * 1000 / 48000; if (_p > 2 * Math.PI) _p -= 2 * Math.PI; }
            l[i] = r[i] = v;
        }
    }
    public void Dispose() { }
}
