using System.Collections.Concurrent;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Tributary.Dsp;
namespace Tributary.Audio;

public sealed class Soundboard : IAudioSource
{
    sealed class Voice { public float[]? Data; public int Pos; public bool Loop, Stop; public float Gain, Fade = 1; }
    public readonly float[]?[] Clips = new float[MixerState.PadCount][]; readonly Voice[] _v = [.. Enumerable.Range(0, MixerState.PadCount).Select(_ => new Voice())];
    public bool Faulted => false; public string Error => ""; public long Underruns => 0; public float LatencyMs => 0;
    public bool Playing(int i) => Volatile.Read(ref _v[i].Data) != null;
    public void Play(int i, PadState p) { var c = Clips[i]; if (c == null) return; var v = _v[i]; v.Data = null; v.Pos = 0; v.Loop = p.Loop; v.Gain = Db.ToLin(p.Gain); v.Stop = false; v.Fade = 1; Volatile.Write(ref v.Data, c); }
    public void Stop(int i) => _v[i].Stop = true;
    public void StopAll() { foreach (var v in _v) v.Stop = true; }
    public void Read(Span<float> l, Span<float> r)
    {
        l.Clear(); r.Clear();
        foreach (var v in _v)
        {
            var d = Volatile.Read(ref v.Data); if (d == null) continue; bool end = false; int pos = v.Pos;
            for (int i = 0; i < l.Length; i++)
            {
                if (pos + 1 >= d.Length) { if (v.Loop && d.Length > 1) pos = 0; else { end = true; break; } }
                if (v.Stop && (v.Fade -= .002f) <= 0) { end = true; break; }
                float g = v.Gain * v.Fade; l[i] += d[pos] * g; r[i] += d[pos + 1] * g; pos += 2;
            }
            v.Pos = pos; if (end) Interlocked.CompareExchange(ref v.Data, null, d);
        }
    }
    /// <summary>Decodes wav, mp3, m4a, wma or flac to 48 kHz stereo. Long files are cut at 10 minutes to bound memory.</summary>
    public static float[] Decode(string file)
    {
        using var rd = new MediaFoundationReader(file); ISampleProvider s = rd.ToSampleProvider(); int ch = s.WaveFormat.Channels;
        if (s.WaveFormat.SampleRate != Engine.Rate) s = new WdlResamplingSampleProvider(s, Engine.Rate);
        var o = new List<float>(); var b = new float[Engine.Rate * ch]; int n, max = Engine.Rate * 600 * 2;
        while ((n = s.Read(b, 0, b.Length)) > 0 && o.Count < max) for (int i = 0; i + ch <= n; i += ch) { o.Add(b[i]); o.Add(ch > 1 ? b[i + 1] : b[i]); }
        return [.. o];
    }
    public void Dispose() { }
}

/// <summary>Multitrack 24-bit WAV recorder plus an always-on replay buffer. Audio threads only touch lock-free rings.</summary>
public sealed class Recorder : IDisposable
{
    sealed class Track(string name) { public readonly string Name = name; public readonly StereoFifo Fifo = new(1 << 17); public Stream? File; public long Bytes; public int Part = 1; public byte[] Buf = new byte[Engine.Rate * 6]; }
    /// <summary>Called from the recorder thread when a file can't be written any more.</summary>
    public Action<string>? Failed;
    public const int ReplaySeconds = 60; const int RN = Engine.Rate * ReplaySeconds;
    volatile Track?[]? _strips, _buses; Thread? _t; volatile bool _stop; string _dir = ""; long _start; public long Dropped;
    float[]? _rl, _rr; int _rp, _rfill; volatile int _rbus = -1; readonly object _rgate = new();
    public bool Active => _t != null; public double Seconds => Active ? (Environment.TickCount64 - _start) / 1000.0 : 0; public string LastPath { get; private set; } = "";

    public void Start(string folder, IEnumerable<(int bus, string name)> buses, IEnumerable<(int strip, string name)> strips)
    {
        if (Active) return; _dir = Path.Combine(folder, DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss")); Directory.CreateDirectory(_dir);
        var b = new Track?[MixerState.BusCount]; var s = new Track?[MixerState.MaxStrips];
        foreach (var (i, n) in buses) b[i] = new($"Bus {MixerState.BusTags[i]} {Safe(n)}"); foreach (var (i, n) in strips) s[i] = new($"Input {i + 1} {Safe(n)}");
        var all = b.Concat(s).OfType<Track>().ToArray(); if (all.Length == 0) throw new InvalidOperationException("Choose at least one bus or the inputs to record.");
        try { foreach (var t in all) Open(t); } catch { foreach (var t in all) t.File?.Dispose(); throw; }
        _stop = false; Dropped = 0; _start = Environment.TickCount64; LastPath = _dir; _strips = s; _buses = b;
        _t = new Thread(() =>
        {
            for (int n = 1; !_stop; n++) { Thread.Sleep(50); foreach (var t in all) Try(t, () => { Drain(t); if (n % 60 == 0) Stamp(t); }); if (all.All(t => t.File == null)) { /* Nothing is being written any more, so it isn't a recording either. */ _strips = _buses = null; _t = null; return; } }
            foreach (var t in all) Try(t, () => { Drain(t); Close(t); });
        }) { IsBackground = true, Name = "Recorder" }; _t.Start();
    }
    public void Stop() { _strips = _buses = null; _stop = true; _t?.Join(5000); _t = null; }
    public void PushStrip(int i, float[] l, float[] r) { var t = i < 0 ? null : _strips?[i]; if (t != null && !t.Fifo.Write(l, r)) Dropped++; }
    public void PushBus(int i, float[] l, float[] r)
    {
        var t = _buses?[i]; if (t != null && !t.Fifo.Write(l, r)) Dropped++;
        if (i != _rbus) return; var a = _rl; var b = _rr; if (a == null || b == null) return;
        for (int k = 0; k < l.Length; k++) { a[_rp] = l[k]; b[_rp] = r[k]; if (++_rp == RN) _rp = 0; } if (_rfill < RN) _rfill += l.Length;
    }
    public void SetReplay(bool on, int bus)
    {
        lock (_rgate) { if (!on) { _rbus = -1; _rl = _rr = null; _rfill = 0; } else if (_rbus != bus) { _rfill = 0; _rl ??= new float[RN]; _rr ??= new float[RN]; _rbus = bus; } }
    }
    public string SaveReplay(string folder)
    {
        lock (_rgate)
        {
            if (_rl == null || _rr == null || _rfill == 0) throw new InvalidOperationException("The replay buffer is off or empty."); Directory.CreateDirectory(folder);
            // The mixer goes on writing over the oldest sound. So this works on a copy, and leaves out what may be replaced while copying.
            int p = Volatile.Read(ref _rp), n = Math.Min(_rfill, RN - Engine.Rate / 5); var (l, r) = ((float[])_rl.Clone(), (float[])_rr.Clone()); var path = Path.Combine(folder, $"Replay {DateTime.Now:yyyy-MM-dd HH-mm-ss}.wav"); using var f = File.Create(path); Header(f, n * 6L); var b = new byte[6];
            using var o = new BufferedStream(f, 1 << 16); for (int i = 0; i < n; i++) { int k = (p - n + i + RN) % RN; Put(b, 0, l[k]); Put(b, 3, r[k]); o.Write(b); }
            o.Flush(); return LastPath = path;
        }
    }
    static string Safe(string n) { foreach (var c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_'); n = n.Trim(); return (n.Length > 80 ? n[..80] : n).TrimEnd('.', ' '); }
    void Open(Track t) { t.File = new FileStream(Path.Combine(_dir, t.Name + (t.Part > 1 ? $" part {t.Part}" : "") + ".wav"), FileMode.Create, FileAccess.Write, FileShare.Read); t.Bytes = 0; Header(t.File, 0); }
    static void Close(Track t) { Stamp(t); t.File!.Dispose(); t.File = null; }
    /// <summary>Writes the length into the file, every few seconds too. A recording that is cut short by a crash or a power cut still plays.</summary>
    static void Stamp(Track t) { var f = t.File!; f.Position = 0; Header(f, t.Bytes); f.Position = 44 + t.Bytes; f.Flush(); }
    void Try(Track t, Action a)
    {
        if (t.File == null) return;
        try { a(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ObjectDisposedException) { var f = t.File; t.File = null; try { f?.Dispose(); } catch (IOException) { } Failed?.Invoke($"Recording of {t.Name} stopped. {e.Message}"); }
    }
    void Drain(Track t)
    {
        while (t.Fifo.Count > 0)
        {
            int n = Math.Min(t.Fifo.Count, t.Buf.Length / 6); for (int i = 0; i < n; i++) { t.Fifo.Pop(out float l, out float r); Put(t.Buf, i * 6, l); Put(t.Buf, i * 6 + 3, r); }
            t.File!.Write(t.Buf, 0, n * 6); t.Bytes += n * 6; if (t.Bytes > 3_900_000_000) { Close(t); t.Part++; Open(t); }
        }
    }
    static void Put(byte[] b, int o, float v) { int x = (int)(Math.Clamp(v, -1f, 1f) * 8388607); b[o] = (byte)x; b[o + 1] = (byte)(x >> 8); b[o + 2] = (byte)(x >> 16); }
    static void Header(Stream f, long data)
    {
        using var w = new BinaryWriter(f, System.Text.Encoding.ASCII, true); w.Write("RIFF"u8); w.Write((uint)(36 + data)); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2);
        w.Write(Engine.Rate); w.Write(Engine.Rate * 6); w.Write((short)6); w.Write((short)24); w.Write("data"u8); w.Write((uint)data);
    }
    public void Dispose() { Stop(); SetReplay(false, 0); }
}
