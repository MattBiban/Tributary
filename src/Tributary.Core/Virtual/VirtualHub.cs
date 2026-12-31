using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Tributary.Audio;
using Tributary.Dsp;
namespace Tributary.Virtual;

/// <summary>One virtual device, whatever it is, and whether it is plugged in.</summary>
public abstract class UsbPort(UsbDevice device) { public readonly UsbDevice Device = device; public volatile bool Connected; /* Whether it should be plugged in at all. */ public volatile bool Wanted; /* It was plugged in at least once. */ public volatile bool Known; }

/// <summary>The virtual controller. Wanted from the moment a real one is there.</summary>
public sealed class PadPort(UsbPad usb) : UsbPort(usb) { public readonly UsbPad Usb = usb; }

/// <summary>
/// Audio side of one virtual device. Only its microphone carries sound from here: what apps play to the speakers is captured
/// per app instead, so it can be split, and the copy that arrives over USB is dropped. The FIFO has exactly one writer thread and one reader thread.
/// </summary>
public sealed class VirtualPort : UsbPort
{
    public readonly UsbSound Usb; readonly StereoFifo _mix = new(); readonly DriftReader _reader; volatile bool _fed;
    public VirtualPort(UsbSound usb) : base(usb) { Usb = usb; Wanted = usb.Speakers; _reader = new DriftReader(_mix, 1200, false); }
    /// <summary>Audio for whoever records from this microphone. Runs on the USB timing thread.</summary>
    internal void ToPc(Span<float> l, Span<float> r) { if (_fed) _reader.Read(l, r); else { l.Clear(); r.Clear(); } }
    public IBusSink OpenSink() { _fed = true; return new Feed(this); }

    sealed class Feed(VirtualPort p) : IBusSink
    {
        public void Push(ReadOnlySpan<float> l, ReadOnlySpan<float> r) => p._mix.Write(l, r);
        public bool Faulted => false; public string Error => ""; public long Underruns => p._reader.Underruns; public float LatencyMs => p._reader.Target / 48f; public bool CanClock => false;
        public void Dispose() => p._fed = false;
    }
}

/// <summary>
/// USB/IP server for the virtual devices, on localhost only. Windows' virtual USB port connects here, and this class plays
/// the part of the hardware: it answers control requests and paces the audio transfers in real time.
/// </summary>
public sealed class VirtualHub : IDisposable
{
    /// <summary>"Speakers (Tributary)" and "Microphone (Tributary)", which carries B1, in one device. The other two are optional microphones. Apps remember a device by its number, so these never change.</summary>
    public readonly VirtualPort[] Ports = [new(new("B1", "Tributary", 8, true)), new(new("B2", "Tributary Mic B2", 6, false)), new(new("B3", "Tributary Mic B3", 7, false))];
    public readonly PadPort Pad = new(new(9)); /// <summary>The sound devices and the controller.</summary>
    public readonly UsbPort[] All; public VirtualHub() => All = [.. Ports, Pad];
    /// <summary>A device was switched on that has never been plugged in, which is something else than one that got lost.</summary>
    public bool Waiting => All.Any(p => p.Wanted && !p.Connected && !p.Known);
    public bool Up => All.All(p => p.Connected || !p.Wanted); public bool AnyUp => All.Any(p => p.Connected);
    public VirtualPort? this[string key] => Ports.FirstOrDefault(p => p.Usb.Key == key);
    public int TcpPort { get; private set; }
    public bool Running => _listener != null;
    /// <summary>Holds all audio transfers back while still answering everything else. Used just before unplugging.</summary>
    public volatile bool Quiet; long _lastControl;
    /// <summary>No device is being set up, and none was asked anything for a moment.</summary>
    public bool Settled { get { long now = Environment.TickCount64; return now - Volatile.Read(ref _lastControl) > 200 && All.All(p => !p.Connected || now - p.Device.ConfiguredAt > 2000); } }
    TcpListener? _listener; Thread? _clock; volatile bool _stop; volatile Link[] _links = []; readonly object _gate = new(); readonly AutoResetEvent _work = new(false);

    [DllImport("api-ms-win-core-realtime-l1-1-1.dll")] static extern void QueryInterruptTimePrecise(out ulong t);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWaitableTimerExW(IntPtr sec, string? name, uint flags, uint access);
    [DllImport("kernel32.dll")] static extern bool SetWaitableTimer(IntPtr h, in long due, int period, IntPtr fn, IntPtr arg, bool resume);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    /// <summary>Milliseconds on the clock the driver compares start frames with (KeQueryInterruptTime).</summary>
    static double Now() { QueryInterruptTimePrecise(out ulong t); return t / 10000.0; }

    public void Start(int port = 47990)
    {
        if (Running) return; _stop = false; Quiet = false;
        for (int i = 0; ; i++) try { var l = new TcpListener(IPAddress.Loopback, port == 0 ? 0 : port + i) { ExclusiveAddressUse = true }; l.Start(); _listener = l; TcpPort = ((IPEndPoint)l.LocalEndpoint).Port; break; } catch (SocketException) when (i < 20 && port != 0) { }
        var li = _listener; // The driver waits without a limit for an answer, so this loop only ends together with the listener.
        new Thread(() => { while (!_stop) { try { var s = li.AcceptSocket(); new Thread(() => Serve(s)) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Device link" }.Start(); } catch { if (_stop || !li.Server.IsBound) return; Thread.Sleep(50); } } }) { IsBackground = true, Name = "Device server" }.Start();
        _clock = new Thread(Clock) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Device clock" }; _clock.Start();
    }
    public void Stop()
    {
        if (!Running) return; _stop = true; _listener!.Stop(); _listener = null; foreach (var l in _links) l.Close(); _work.Set(); _clock?.Join(1000); _clock = null;
    }
    public void Dispose() => Stop();

    void Clock()
    {
        var mm = Native.ProAudio(); var timer = CreateWaitableTimerExW(0, null, 2, 0x1F0003);
        try
        {
            while (!_stop)
            {
                double now = Now(), next = double.MaxValue; if (!Quiet) foreach (var l in _links) next = Math.Min(next, l.Pump(now));
                if (next == double.MaxValue) { _work.WaitOne(200); continue; }
                double wait = Math.Clamp(next - Now(), .2, 2); if (timer != 0) { SetWaitableTimer(timer, -(long)(wait * 10000), 0, 0, 0, false); WaitForSingleObject(timer, 20); } else Thread.Sleep(1);
            }
        }
        finally { if (timer != 0) CloseHandle(timer); Native.Revert(mm); }
    }

    static bool Fill(Socket s, Span<byte> b) { while (b.Length > 0) { int n = s.Receive(b); if (n <= 0) return false; b = b[n..]; } return true; }
    void Serve(Socket s)
    {
        s.NoDelay = true; s.SendTimeout = 500; var mm = IntPtr.Zero;
        try
        {
            using (s)
            {
                var h = new byte[8]; if (!Fill(s, h)) return; int code = BinaryPrimitives.ReadUInt16BigEndian(h.AsSpan(2));
                if (code == 0x8005) { using var m = new MemoryStream(); m.Write([1, 0x11, 0, 5, 0, 0, 0, 0, 0, 0, 0, (byte)All.Length]); foreach (var p in All) { m.Write(Describe(p.Device)); for (int i = 0; i < p.Device.Interfaces; i++) m.Write(p is PadPort ? [3, 0, 0, 0] : [1, (byte)(i == 0 ? 1 : 2), 0, 0]); } s.Send(m.ToArray()); return; }
                if (code != 0x8003) return;
                var id = new byte[32]; if (!Fill(s, id)) return; var port = All.FirstOrDefault(p => p.Device.BusId == Encoding.ASCII.GetString(id).TrimEnd('\0'));
                Link link; lock (_gate)
                {
                    if (port == null || port.Connected || _stop) { s.Send([1, 0x11, 0, 3, 0, 0, 0, (byte)(port == null ? 4 : 2)]); return; }
                    port.Connected = port.Known = true; link = new Link(this, port, s); _links = [.. _links, link];
                }
                try { s.Send([1, 0x11, 0, 3, 0, 0, 0, 0, .. Describe(port.Device)]); mm = Native.ProAudio(); link.Run(); }
                finally { lock (_gate) { _links = [.. _links.Where(x => x != link)]; port.Device.Unplugged(); port.Connected = false; } }
            }
        }
        // One faulty connection may never take the process down: that would cut off the other devices too.
        catch { }
        finally { Native.Revert(mm); }
    }
    static byte[] Describe(UsbDevice d)
    {
        var b = new byte[312]; Encoding.ASCII.GetBytes($"/tributary/{d.BusId}", b); Encoding.ASCII.GetBytes(d.BusId, b.AsSpan(256));
        void U32(int o, uint v) => BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(o), v); void U16(int o, ushort v) => BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(o), v);
        U32(288, 1); U32(292, (uint)d.Number); U32(296, d.HighSpeed ? 3u : 2u); U16(300, d.Vendor); U16(302, d.Product); U16(304, 0x0100); b[309] = 0; b[310] = 1; b[311] = (byte)d.Interfaces; return b;
    }

    /// <summary>One plugged-in device: reads transfer requests and completes the timed ones when they fall due.</summary>
    sealed class Link(VirtualHub hub, UsbPort port, Socket s)
    {
        sealed class Transfer { public uint Seq; public bool In; public int Packets, Start; public double Due; public byte[] Iso = []; }
        const int MaxPackets = 1024, MaxBuffer = 1 << 20;
        readonly LinkedList<Transfer> _due = []; readonly Stack<Transfer> _pool = []; readonly double[] _next = new double[2]; bool _dead; byte[] _out = new byte[1 << 16]; readonly float[] _l = new float[480], _r = new float[480];
        public void Close() { try { s.Close(); } catch { } }
        void Put(int o, int v) => BinaryPrimitives.WriteInt32BigEndian(_out.AsSpan(o), v);
        void Head(uint cmd, uint seq, int status, int actual, int start, int packets, int errors) { _out.AsSpan(0, 48).Clear(); Put(0, (int)cmd); Put(4, (int)seq); Put(20, status); Put(24, actual); Put(28, start); Put(32, packets); Put(36, errors); }

        public void Run() { var pad = (port as PadPort)?.Usb; if (pad != null) pad.News += Tell; try { Serve(pad); } finally { if (pad != null) pad.News -= Tell; } }
        void Serve(UsbPad? pad)
        {
            var h = new byte[48]; var data = new byte[1 << 16]; int I(int o) => BinaryPrimitives.ReadInt32BigEndian(h.AsSpan(o));
            while (Fill(s, h))
            {
                uint cmd = (uint)I(0), seq = (uint)I(4); bool isIn = I(12) == 1; int ep = I(16);
                if (cmd == 2) { Unlink(seq, (uint)I(20)); continue; }
                int len = I(24), packets = I(32); if (cmd != 1 || len is < 0 or > MaxBuffer || packets > MaxPackets) return;
                bool iso = packets > 0; int extra = iso ? packets * 16 : 0, body = isIn ? 0 : len; if (data.Length < body + extra) data = new byte[body + extra];
                if (!Fill(s, data.AsSpan(0, body + extra))) return;
                if (iso)
                {
                    if (port is not VirtualPort || ep != (isIn ? UsbSound.InEndpoint : UsbSound.OutEndpoint) || !Queue(seq, isIn, packets, len, data.AsSpan(body, extra))) { if (!Refuse(seq, packets, data.AsSpan(body, extra))) return; continue; }
                    hub._work.Set(); continue;
                }
                if (pad != null && ep == (isIn ? UsbPad.InEndpoint : UsbPad.OutEndpoint))
                {
                    if (isIn ? Ask(seq, len) : Take(pad, seq, data.AsSpan(0, body))) continue; return;
                }
                Volatile.Write(ref hub._lastControl, Environment.TickCount64); var reply = ep == 0 ? port.Device.Control(h.AsSpan(40, 8), data.AsSpan(0, body)) : null; int n = isIn ? Math.Min(reply?.Length ?? 0, len) : 0;
                lock (_due) { Head(3, seq, reply == null ? -32 : 0, isIn ? n : reply == null ? 0 : len, 0, 0, 0); if (n > 0) reply.AsSpan(0, n).CopyTo(_out.AsSpan(48)); s.Send(_out, 48 + n, SocketFlags.None); }
            }
        }
        /* Reads of the controller that wait for news, oldest first, and the state that was handed out last. */ readonly List<(uint Seq, int Bytes)> _asked = []; long _told = -1;
        bool Ask(uint seq, int bytes) { lock (_due) { if (_dead || _asked.Count >= 64) return false; _asked.Add((seq, bytes)); Answer(); return true; } }
        /// <summary>A newer state goes out at once, from whichever thread brings it. The driver may be gone by then.</summary>
        void Tell() { lock (_due) try { if (!_dead) Answer(); } catch (Exception e) when (e is SocketException or ObjectDisposedException) { _dead = true; Close(); } }
        void Answer()
        {
            var pad = ((PadPort)port).Usb; if (hub.Quiet || _asked.Count == 0 || pad.Version == _told) return; var (seq, bytes) = _asked[0]; _asked.RemoveAt(0);
            _told = pad.Now(_out.AsSpan(48)); int n = Math.Min(bytes, UsbPad.ReportBytes); Head(3, seq, 0, n, 0, 0, 0); s.Send(_out, 48 + n, SocketFlags.None);
        }
        bool Take(UsbPad pad, uint seq, ReadOnlySpan<byte> report) { pad.Write(report); lock (_due) { if (_dead) return false; Head(3, seq, 0, report.Length, 0, 0, 0); s.Send(_out, 48, SocketFlags.None); return true; } }
        /// <summary>Answers a request we can't carry out with an error. Closing the connection instead would make Windows lose the device.</summary>
        bool Refuse(uint seq, int packets, ReadOnlySpan<byte> iso)
        {
            lock (_due) { if (_dead) return false; if (_out.Length < 48 + iso.Length) _out = new byte[48 + iso.Length]; Head(3, seq, -22, 0, 0, packets, packets); iso.CopyTo(_out.AsSpan(48)); for (int i = 0; i < packets; i++) { Put(48 + i * 16 + 8, 0); Put(48 + i * 16 + 12, -22); } s.Send(_out, 48 + iso.Length, SocketFlags.None); return true; }
        }
        bool Queue(uint seq, bool isIn, int packets, int len, ReadOnlySpan<byte> iso)
        {
            if (isIn && len < packets * UsbSound.PacketBytes) return false; double now = Now(); int d = isIn ? 1 : 0;
            lock (_due)
            {
                if (_dead) return false;
                // A stream that ran dry starts again from now; otherwise transfers follow each other without a gap.
                if (_next[d] < now - 1) _next[d] = now; var t = _pool.Count > 0 ? _pool.Pop() : new Transfer(); if (t.Iso.Length < iso.Length) t.Iso = new byte[iso.Length]; iso.CopyTo(t.Iso);
                t.Seq = seq; t.In = isIn; t.Packets = packets; t.Start = unchecked((int)(uint)(ulong)_next[d]); t.Due = _next[d] += packets; _due.AddLast(t);
            }
            return true;
        }
        void Unlink(uint seq, uint victim)
        {
            lock (_due)
            {
                bool found = false; for (var n = _due.First; n != null; n = n.Next) if (n.Value.Seq == victim) { _next[n.Value.In ? 1 : 0] = 0; _pool.Push(n.Value); _due.Remove(n); found = true; break; }
                found |= _asked.RemoveAll(a => a.Seq == victim) > 0;
                Head(4, seq, found ? -104 : 0, 0, 0, 0, 0); s.Send(_out, 48, SocketFlags.None);
            }
        }
        /// <summary>Completes what is due and returns when the next transfer is, or MaxValue when idle.</summary>
        public double Pump(double now)
        {
            double next = double.MaxValue;
            lock (_due)
            {
                try { for (var n = _due.First; n != null;) { var t = n.Value; var after = n.Next; if (t.Due <= now + .1) { Complete(t); _due.Remove(n); _pool.Push(t); } else next = Math.Min(next, t.Due); n = after; } }
                catch { _dead = true; _due.Clear(); Close(); return double.MaxValue; }
            }
            return next;
        }
        void Complete(Transfer t)
        {
            int iso = t.Packets * 16, sum = 0, room = 48 + (t.In ? t.Packets * UsbSound.PacketBytes : 0) + iso; if (_out.Length < room) _out = new byte[room];
            if (t.In)
                for (int done = 0, all = t.Packets * UsbSound.SamplesPerMs; done < all;)
                {
                    int n = Math.Min(all - done, _l.Length); ((VirtualPort)port).ToPc(_l.AsSpan(0, n), _r.AsSpan(0, n));
                    UsbSound.Encode(_l.AsSpan(0, n), _r.AsSpan(0, n), _out.AsSpan(48 + done * UsbSound.FrameBytes)); done += n;
                }
            // Never more per packet than was asked for. Packets follow each other without gaps, so shorter ones move up.
            for (int i = 0; i < t.Packets; i++)
            {
                int size = Math.Max(0, BinaryPrimitives.ReadInt32BigEndian(t.Iso.AsSpan(i * 16 + 4)));
                if (t.In) { size = Math.Min(size, UsbSound.PacketBytes); if (sum != i * UsbSound.PacketBytes) _out.AsSpan(48 + i * UsbSound.PacketBytes, size).CopyTo(_out.AsSpan(48 + sum)); }
                BinaryPrimitives.WriteInt32BigEndian(t.Iso.AsSpan(i * 16 + 8), size); BinaryPrimitives.WriteInt32BigEndian(t.Iso.AsSpan(i * 16 + 12), 0); sum += size;
            }
            t.Iso.AsSpan(0, iso).CopyTo(_out.AsSpan(48 + (t.In ? sum : 0))); int total = 48 + (t.In ? sum : 0) + iso;
            Head(3, t.Seq, 0, sum, t.Start, t.Packets, 0); s.Send(_out, total, SocketFlags.None);
        }
    }
}
