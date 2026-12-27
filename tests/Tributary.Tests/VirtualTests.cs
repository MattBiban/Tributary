using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Tributary.Audio;
using Tributary.Virtual;
using Xunit;
namespace Tributary.Tests;

public class VirtualTests
{
    /// <summary>Speaks the client side of USB/IP, the way the Windows driver does.</summary>
    sealed class Pc : IDisposable
    {
        readonly TcpClient _c = new(); readonly NetworkStream _s; uint _seq; public readonly int Status;
        public Pc(VirtualHub hub, string bus)
        {
            _c.Connect("127.0.0.1", hub.TcpPort); _c.NoDelay = true; _s = _c.GetStream(); _s.ReadTimeout = 5000; var q = new byte[40]; q[0] = 1; q[1] = 0x11; q[2] = 0x80; q[3] = 3; Encoding.ASCII.GetBytes(bus, q.AsSpan(8)); _s.Write(q);
            var h = new byte[8]; _s.ReadExactly(h); Status = h[7]; if (Status == 0) _s.ReadExactly(new byte[312]);
        }
        static void Put(byte[] b, int o, int v) => BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(o), v); static int Get(byte[] b, int o) => BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(o));
        public uint Submit(bool isIn, int ep, int len, int packets, byte[]? body = null, byte[]? setup = null, int each = 288)
        {
            var b = new byte[48 + (body?.Length ?? 0) + Math.Max(0, packets) * 16]; Put(b, 0, 1); Put(b, 4, (int)++_seq); Put(b, 12, isIn ? 1 : 0); Put(b, 16, ep); Put(b, 24, len); Put(b, 32, packets); setup?.CopyTo(b, 40); body?.CopyTo(b, 48);
            for (int i = 0; i < packets; i++) { int o = 48 + (body?.Length ?? 0) + i * 16; Put(b, o, i * each); Put(b, o + 4, each); } _s.Write(b); return _seq;
        }
        public void Unlink(uint victim) { var b = new byte[48]; Put(b, 0, 2); Put(b, 4, (int)++_seq); Put(b, 20, (int)victim); _s.Write(b); }
        public (int cmd, uint seq, int status, byte[] data) Reply(Func<uint, bool> isIn)
        {
            var h = new byte[48]; _s.ReadExactly(h); int cmd = Get(h, 0), n = Get(h, 24), p = Get(h, 32); uint seq = (uint)Get(h, 4); if (cmd != 3) return (cmd, seq, Get(h, 20), []);
            var d = new byte[isIn(seq) ? n : 0]; _s.ReadExactly(d); if (p > 0) _s.ReadExactly(new byte[p * 16]); return (cmd, seq, Get(h, 20), d);
        }
        public (int status, byte[] data) Control(byte type, byte req, int value, int index, int len) { bool isIn = (type & 128) != 0; Submit(isIn, 0, len, -1, null, [type, req, (byte)value, (byte)(value >> 8), (byte)index, (byte)(index >> 8), (byte)len, (byte)(len >> 8)]); var r = Reply(_ => isIn); return (r.status, r.data); }
        public void Dispose() => _c.Dispose();
    }
    static VirtualHub Hub() { var h = new VirtualHub(); h.Start(0); return h; }
    static float Peak(byte[] d) { float p = 0; for (int o = 0; o + 2 < d.Length; o += 6) p = MathF.Max(p, MathF.Abs((d[o] << 8 | d[o + 1] << 16 | d[o + 2] << 24) / 2147483648f)); return p; }

    [Fact]
    public void AnExplorerWindowIsNotAFreshStartOfWindows()
    {
        Assert.Equal(5000, VirtualDriver.SinceStart(9000, [5000, 0.5])); // A folder window that opened just now.
        Assert.Equal(12, VirtualDriver.SinceStart(9000, [12])); // Signed in just now, after Fast Startup.
        Assert.Equal(20, VirtualDriver.SinceStart(20, [])); // No desktop yet.
    }

    [Fact]
    public void DescriptorsAreWellFormed()
    {
        using var hub = Hub();
        foreach (var p in hub.Ports)
        {
            using var pc = new Pc(hub, p.Usb.BusId); Assert.Equal(0, pc.Status); Assert.Equal(18, pc.Control(0x80, 6, 0x100, 0, 64).data.Length); var c = pc.Control(0x80, 6, 0x200, 0, 9).data; int total = c[2] | c[3] << 8; c = pc.Control(0x80, 6, 0x200, 0, total).data; Assert.Equal(total, c.Length);
            int o = 0, faces = 0, ends = 0, acTotal = 0, acSeen = 0; bool inAc = false;
            while (o < c.Length) { int n = c[o]; Assert.InRange(n, 2, c.Length - o); if (c[o + 1] == 4) { if (c[o + 3] == 0) faces++; inAc = c[o + 6] == 1; } if (c[o + 1] == 5) ends++; if (inAc && c[o + 1] == 0x24) { if (c[o + 2] == 1) acTotal = c[o + 5] | c[o + 6] << 8; acSeen += n; } o += n; }
            Assert.Equal(c[4], faces); Assert.Equal(p.Usb.Speakers ? 2 : 1, ends); Assert.Equal(acTotal, acSeen);
            var name = pc.Control(0x80, 6, 0x302, 0x409, 255).data; Assert.Equal(p.Usb.Name, Encoding.Unicode.GetString(name, 2, name.Length - 2)); Assert.Equal(p.Usb.Key, WindowsAudio.OwnKey($"Microphone ({p.Usb.Name})", true)); Assert.Equal(p.Usb.Key, WindowsAudio.OwnKey($"Microphone (2- {p.Usb.Name})", true));
            Assert.Equal(-32, pc.Control(0x80, 6, 0x600, 0, 10).status); Assert.Equal(-32, pc.Control(0x81, 0xFE, 0, 9, 1).status);
        }
        Assert.Equal("in", WindowsAudio.OwnKey("Speakers (Tributary)", false)); foreach (var other in new[] { "Speakers (Realtek(R) Audio)", "Tributary", "Speakers (My Tributary)", "Speakers (Tributary Cable A)" }) Assert.Equal("", WindowsAudio.OwnKey(other, false)); Assert.True(hub.Ports[0].Wanted); Assert.False(hub["B2"]!.Wanted);
    }

    [Fact]
    public void SpeakersAndMicKeepRealTimeSideBySide()
    {
        using var hub = Hub(); using var pc = new Pc(hub, "1-8"); pc.Control(0, 9, 1, 0, 0); pc.Control(1, 11, 1, 1, 0); pc.Control(1, 11, 1, 2, 0); Assert.True(hub["B1"]!.Usb.Playing); Assert.True(hub["B1"]!.Usb.Recording);
        var ins = new HashSet<uint>(); for (int i = 0; i < 2; i++) { pc.Submit(false, 1, 2880, 10, new byte[2880]); ins.Add(pc.Submit(true, 2, 2880, 10)); }
        var w = Stopwatch.StartNew(); int got = 0, sent = 0; while (got < 100) { var r = pc.Reply(ins.Contains); Assert.Equal(0, r.status); if (ins.Contains(r.seq)) { got++; Assert.Equal(2880, r.data.Length); ins.Add(pc.Submit(true, 2, 2880, 10)); } else { sent++; pc.Submit(false, 1, 2880, 10, new byte[2880]); } }
        Assert.InRange(w.ElapsedMilliseconds, 940, 1100); Assert.InRange(sent, 98, 102);
    }

    [Fact]
    public void MicCarriesAMix()
    {
        using var hub = Hub(); using var sink = hub["B1"]!.OpenSink(); Assert.False(sink.CanClock); using var pc = new Pc(hub, "1-8"); pc.Control(0, 9, 1, 0, 0); pc.Control(1, 11, 1, 2, 0); bool stop = false; var tone = new ToneSource(false);
        var feed = new Thread(() => { float[] l = new float[120], r = new float[120]; var w = Stopwatch.StartNew(); long n = 0; while (!Volatile.Read(ref stop)) { while (n * 120 < w.Elapsed.TotalSeconds * 48000) { tone.Read(l, r); sink.Push(l, r); n++; } Thread.Sleep(2); } }); feed.Start();
        pc.Submit(true, 2, 2880, 10); pc.Submit(true, 2, 2880, 10); float peak = 0; for (int i = 0; i < 60; i++) { var r = pc.Reply(_ => true); if (i > 40) peak = Math.Max(peak, Peak(r.data)); pc.Submit(true, 2, 2880, 10); } Volatile.Write(ref stop, true); feed.Join(); Assert.InRange(peak, .09f, .11f);
    }

    [Fact]
    public void SecondPlugIsRefusedAndUnlinkWorks()
    {
        using var hub = Hub(); using (var pc = new Pc(hub, "1-6"))
        {
            using var two = new Pc(hub, "1-6"); Assert.NotEqual(0, two.Status); using var none = new Pc(hub, "9-9"); Assert.NotEqual(0, none.Status);
            var s = pc.Submit(true, 2, 288 * 500, 500); pc.Unlink(s); var r = pc.Reply(_ => true); Assert.Equal(4, r.cmd); Assert.Equal(-104, r.status); Assert.True(hub["B2"]!.Connected);
        }
        for (int i = 0; i < 50 && hub["B2"]!.Connected; i++) Thread.Sleep(20); Assert.False(hub["B2"]!.Connected); using var again = new Pc(hub, "1-6"); Assert.Equal(0, again.Status);
    }

    [Fact]
    public void QuietHoldsAudioButStillAnswers()
    {
        using var hub = Hub(); using var pc = new Pc(hub, "1-8"); Assert.Equal(0, pc.Status); pc.Control(0, 9, 1, 0, 0); pc.Control(1, 11, 1, 2, 0); Assert.True(hub["B1"]!.Usb.Configured); Assert.False(hub.Settled);
        hub.Quiet = true; Thread.Sleep(30); var held = pc.Submit(true, 2, 2880, 10); Thread.Sleep(80); Assert.Equal(18, pc.Control(0x80, 6, 0x100, 0, 64).data.Length); pc.Unlink(held); var r = pc.Reply(_ => true); Assert.Equal((4, -104), (r.cmd, r.status));
        hub.Quiet = false; pc.Submit(true, 2, 2880, 10); r = pc.Reply(_ => true); Assert.Equal((3, 0, 2880), (r.cmd, r.status, r.data.Length));
    }
    [Fact]
    public void OddRequestsGetAnErrorAndTheDeviceStaysIn()
    {
        using var hub = Hub(); using var pc = new Pc(hub, "1-7"); pc.Control(0, 9, 1, 0, 0);
        pc.Submit(true, 5, 2880, 10); var r = pc.Reply(_ => true); Assert.Equal((3, -22, 0), (r.cmd, r.status, r.data.Length)); pc.Submit(true, 2, 100, 10); Assert.Equal(-22, pc.Reply(_ => true).status);
        // Packets shorter than usual: never more data than was asked for.
        pc.Submit(true, 2, 2880, 10, null, null, 144); r = pc.Reply(_ => true); Assert.Equal((0, 1440), (r.status, r.data.Length)); Assert.Equal(18, pc.Control(0x80, 6, 0x100, 0, 64).data.Length); Assert.True(hub["B3"]!.Connected);
    }
    [Fact]
    public void DriverListIsReadCorrectly()
    {
        var b = new byte[4 + 1132 * 2]; foreach (var (i, port, bus) in new[] { (0, 1, "1-1"), (1, 7, "1-7") }) { int o = 4 + i * 1132; b[o] = (byte)port; Encoding.ASCII.GetBytes(bus, b.AsSpan(o + 8)); Encoding.ASCII.GetBytes("47990", b.AsSpan(o + 40)); }
        Assert.Equal([(1, "1-1", "47990"), (7, "1-7", "47990")], Vhci.Parse(b)); Assert.Empty(Vhci.Parse(b.AsSpan(0, 4))); Assert.False(Vhci.Detach(0)); Assert.False(Vhci.Detach(-1));
        // Asks the real driver when it is installed. Reading changes nothing.
        if (Vhci.Plugged() is { } real) Assert.All(real, x => { Assert.InRange(x.Port, 1, 255); Assert.NotEqual("", x.BusId); });
    }

    [Fact]
    public void LoopsThroughOurOwnDevicesAreBlocked()
    {
        var s = MixerState.CreateDefault(); foreach (var x in s.Strips) x.Sends = new bool[8]; var e = new Engine(s); var d = new DeviceManager(e) { Devices = [new("own", "Speakers (Tributary)", false, true, "in"), new("mic-1", "Microphone (Tributary)", true, true, "B1"), new("spk", "Speakers", false, false), new("headset", "Headset", true, false)] };
        // Windows is set to Tributary, so "default" has to mean the real devices from before.
        s.Settings.LastOutput = "spk"; Assert.Equal("spk", d.Resolve("default", false)); Assert.Equal("headset", d.Resolve("default", true)); Assert.Equal("own", d.Resolve("own", false));
        s.Buses[0].Device = "own"; s.Buses[5].Device = "mic:B1"; foreach (var x in s.Strips) x.Sends[0] = x.Sends[5] = true; s.Strips[2].Source = new() { Kind = SourceKind.Loopback, Id = "default" }; s.Strips[3].Source = new() { Kind = SourceKind.Device, Id = "mic-1" }; s.Strips[4].Source = new() { Kind = SourceKind.Device, Id = "default" };
        d.GuardFeedback(); Assert.Equal(SourceKind.Rest, s.Strips[1].Source.Kind); Assert.Equal([0, 1, 1, 33, 0, 0], e.Strips.Select(x => x.BlockedSends)); // Input 3 loops directly on B1, and through input 1 on A1.
        // Once an app has its own input, everything else is captured app by app, and Tributary's own sound is never in it.
        s.Strips[4].Source = new() { Kind = SourceKind.App, Id = "game" }; d.GuardFeedback(); Assert.Equal(0, e.Strips[1].BlockedSends); e.Dispose();
    }

    static Dictionary<int, (string, int)> Processes(params (int id, string name, int parent)[] l) => l.ToDictionary(p => p.id, p => (p.name, p.parent));
    [Fact]
    public void EverythingElseIsEveryAppOnceAndNeverTributary()
    {
        var all = Processes((1, "explorer", 0), (10, "Tributary", 1), (11, "msedgewebview2", 10), (20, "Discord", 1), (21, "Discord", 20), (30, "steam", 1), (31, "game", 30), (40, "brave", 1), (41, "brave", 40), (50, "player", 1), (51, "helper", 50), (60, "player", 1));
        Assert.Equal(20, AppTree.Root(all, "discord")); Assert.Equal(0, AppTree.Root(all, "nothing"));
        // Explorer started everything and Steam started the game, so capturing those would bring the rest along.
        Assert.Equal([41, 50, 60], AppTree.Rest(all, [1, 10, 11, 21, 30, 31, 41, 50, 51, 60, 999], [20, 31, 0], 10).Order());
        Assert.Equal([30, 41], AppTree.Rest(all, [21, 30, 31, 41], [20], 10).Order()); Assert.Empty(AppTree.Rest(all, [], [], 10)); Assert.True(AppTree.Any(all, [21], 20)); Assert.True(AppTree.Any(all, [20], 20)); Assert.False(AppTree.Any(all, [20, 31], 40));
        // Two processes can name each other as parent after Windows reuses a number.
        Assert.Equal([2, 3], AppTree.Rest(Processes((1, "Tributary", 0), (2, "a", 9), (3, "b", 9)), [2, 3], [], 1).Order()); Assert.True(AppTree.Rest(Processes((1, "Tributary", 0), (2, "a", 3), (3, "b", 2)), [2, 3], [], 1).Count < 2);
    }
    [Fact]
    public void RealProcessesAndDevicesCanBeListed()
    {
        var all = WindowsAudio.Processes(); Assert.True(all.ContainsKey(Environment.ProcessId)); Assert.All(all.Values, p => Assert.False(p.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)));
        var ours = Native.Endpoints(); using var en = new NAudio.CoreAudioApi.MMDeviceEnumerator(); var theirs = en.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.All, NAudio.CoreAudioApi.DeviceState.Active).Select(d => (d.ID, d.FriendlyName)).Order(); Assert.Equal(theirs, ours.Select(d => (d.Id, d.Name)).Order());
    }
    [Fact]
    public void AnAppHeardDirectlyIsLeftOutOfMixesOnTheSameDevice()
    {
        string[] to = ["speakers", "headset", "", "speakers", "", "speakers", "mic:B1", ""];
        Assert.Equal(0b01001, DeviceManager.DirectMask("speakers", to)); /* Never the B mixes, even on the same device. */ Assert.Equal(0, DeviceManager.DirectMask("", to)); Assert.Equal(0, DeviceManager.DirectMask("tv", to));
    }

    [Fact]
    public void SettingsFromTheCableVersionMoveOver()
    {
        var s = JsonSerializer.Deserialize<MixerState>("""{"strips":[{"id":"a","source":{"kind":"cable","id":"B"}},{"id":"b","source":{"kind":"cable","id":"A"}},{"id":"b","source":{"kind":"fromTheFuture"}},{"source":{"kind":"app","id":"game"}}],"buses":[{},{},{},{},{},{"device":"cable:B1"},{"device":"cable:B2"},{"device":"spk"}],"settings":{"cables":true}}""", StatePath.Lenient)!; s.Normalize();
        Assert.Equal([SourceKind.None, SourceKind.Rest, SourceKind.None, SourceKind.App], s.Strips.Select(x => x.Source.Kind)); Assert.Equal(["mic:B1", "", "spk"], s.Buses[5..].Select(b => b.Device)); Assert.True(s.Settings.Virtual); Assert.False(s.Settings.MoreMics);
        Assert.Equal(4, s.Strips.Select(x => x.Id).Distinct().Count()); Assert.DoesNotContain("cable", JsonSerializer.Serialize(s, StatePath.Json));
    }
}
