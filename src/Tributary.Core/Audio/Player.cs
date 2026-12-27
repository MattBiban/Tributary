using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Tributary.Dsp;
namespace Tributary.Audio;

/// <summary>Plays audio files from disk into a mixer input. A worker thread decodes ahead; the audio thread only reads a ring.</summary>
public sealed class Player : IAudioSource
{
    readonly StereoFifo _fifo = new(1 << 16); readonly Thread _t; readonly AutoResetEvent _wake = new(false); volatile bool _stop, _flush, _playing; volatile string _file = ""; volatile int _open; long _seekMs = -1; float _gain; double _pos, _len;
    /// <summary>Called on the worker thread when a file ends. Returns the next file, or null to stop.</summary>
    public Func<string?>? Next; public Action<string>? Failed;
    public Player() { _t = new Thread(Work) { IsBackground = true, Name = "Player" }; _t.Start(); }
    public bool Playing => _playing; public double Length => Volatile.Read(ref _len); public double Position => Math.Max(0, Volatile.Read(ref _pos) - _fifo.Count / (double)Engine.Rate);
    public bool Faulted => false; public string Error => ""; public long Underruns => 0; public float LatencyMs => 0;
    public void Open(string file, bool play = true) { _file = file; _playing = play; Interlocked.Increment(ref _open); _wake.Set(); }
    public void Toggle() { _playing = !_playing && _file != ""; _wake.Set(); }
    public void Pause() => _playing = false;
    public void Seek(double seconds) { Interlocked.Exchange(ref _seekMs, (long)(Math.Max(0, seconds) * 1000)); _wake.Set(); }

    public void Read(Span<float> l, Span<float> r)
    {
        if (_flush) { _fifo.Skip(_fifo.Count); _flush = false; _gain = 0; }
        bool on = _playing && _fifo.Count >= l.Length; if (!on && _gain <= 0 || _fifo.Count < l.Length) { l.Clear(); r.Clear(); _gain = 0; return; }
        float step = (on ? 1f : -1f) / 480;
        for (int i = 0; i < l.Length; i++) { _fifo.Pop(out float a, out float b); _gain = Math.Clamp(_gain + step, 0, 1); l[i] = a * _gain; r[i] = b * _gain; }
    }
    void Flush() { _flush = true; for (int i = 0; i < 20 && _flush && !_stop; i++) Thread.Sleep(5); }
    void Work()
    {
        MediaFoundationReader? rd = null; ISampleProvider? src = null; int seen = 0, ch = 2; float[] buf = [], l = new float[4800], r = new float[4800];
        while (!_stop)
        {
            try
            {
                if (_open != seen)
                {
                    seen = _open; rd?.Dispose(); rd = null; src = null; Volatile.Write(ref _len, 0); Volatile.Write(ref _pos, 0); Flush(); if (_file == "") continue;
                    rd = new MediaFoundationReader(_file); src = rd.ToSampleProvider(); ch = src.WaveFormat.Channels; if (src.WaveFormat.SampleRate != Engine.Rate) src = new WdlResamplingSampleProvider(src, Engine.Rate); buf = new float[4800 * ch]; Volatile.Write(ref _len, rd.TotalTime.TotalSeconds);
                }
                long seek = Interlocked.Exchange(ref _seekMs, -1);
                if (seek >= 0 && rd != null) { rd.CurrentTime = TimeSpan.FromMilliseconds(Math.Min(seek, Math.Max(0, rd.TotalTime.TotalMilliseconds - 200))); src = rd.ToSampleProvider(); if (src.WaveFormat.SampleRate != Engine.Rate) src = new WdlResamplingSampleProvider(src, Engine.Rate); Flush(); Volatile.Write(ref _pos, rd.CurrentTime.TotalSeconds); }
                if (src == null || !_playing || _fifo.Free < 40000) { _wake.WaitOne(20); continue; }
                int n = src.Read(buf, 0, buf.Length) / ch;
                if (n == 0) { if (_fifo.Count > 480) { _wake.WaitOne(10); continue; } if (Next?.Invoke() is { } next) Open(next); else { _playing = false; Seek(0); } continue; }
                for (int i = 0; i < n; i++) { l[i] = buf[i * ch]; r[i] = ch > 1 ? buf[i * ch + 1] : l[i]; }
                _fifo.Write(l.AsSpan(0, n), r.AsSpan(0, n)); Volatile.Write(ref _pos, _pos + n / (double)Engine.Rate);
            }
            catch (Exception e) { rd?.Dispose(); rd = null; src = null; _playing = false; Failed?.Invoke(e is System.Runtime.InteropServices.COMException ? "Windows can't play that file." : e.Message); }
        }
        rd?.Dispose();
    }
    /// <summary>The mixer drops its source when an input changes; the player itself lives as long as the engine.</summary>
    void IDisposable.Dispose() { }
    public void Shutdown() { _stop = true; _wake.Set(); _t.Join(1000); }
}
