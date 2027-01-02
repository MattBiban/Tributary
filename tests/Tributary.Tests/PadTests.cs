using System.Diagnostics;
using Tributary.Audio;
using Tributary.Pad;
using Tributary.Virtual;
using Xunit;
namespace Tributary.Tests;

public class PadTests
{
    // Made with Python's zlib, so a mistake in our own checksum can't hide.
    const string FromPad = "31510102030405060708090A0B0C0D0E0F101112131415161718191A1B1C1D1E1F202122232425262728292A2B2C2D2E2F303132333435363738393A3B3C3D3E3F00000000000000000007FB2BB1",
        ToPad = "3130100F7C02030000000000000A0B0C0D0E0F101112131415161718191A1B1C1D1E1F202122232400262728292A2B2C2D2E000000000000000000000000000000000000000000000000248BE5F3";
    static uint Crc(byte first, ReadOnlySpan<byte> b) { uint c = ~0u; void Next(byte x) { c ^= x; for (int i = 0; i < 8; i++) c = (c >> 1) ^ (0xEDB88320 & (0 - (c & 1))); } Next(first); foreach (var x in b) Next(x); return ~c; }
    static byte[] Sign(byte[] r) { BitConverter.GetBytes(Crc(0xA1, r.AsSpan(0, 74))).CopyTo(r, 74); return r; }
    /// <summary>A report as the controller sends it: the given state, everything else at rest.</summary>
    static byte[] Buttons(params (int at, byte value)[] state) { var r = new byte[78]; r[0] = 0x31; r[1] = 1; PadFormat.Rest(r.AsSpan(2, 63)); foreach (var (at, value) in state) r[2 + at] = value; return Sign(r); }
    static byte[] Voice(Random rnd, int flags = 2, int number = -1) { var r = new byte[78]; rnd.NextBytes(r); r[0] = 0x31; r[1] = (byte)(rnd.Next(16) << 4 | flags); if (number >= 0) r[2] = (byte)number; r[3] = 0xD4; return Sign(r); }

    [Fact]
    public void AMicrophoneFrameIsNeverReadAsButtons()
    {
        var rnd = new Random(1);
        for (int i = 0; i < 5000; i++)
        {
            var r = Voice(rnd, rnd.Next(4) << 2 | 2 | rnd.Next(2)); Assert.Equal(PadFormat.Kind.Microphone, PadFormat.Look(r)); Assert.True(PadFormat.Buttons(r).IsEmpty); Assert.Equal(r[3..74], PadFormat.Microphone(r).ToArray());
        }
    }
    [Fact]
    public void ButtonsConvertByteForByte()
    {
        var r = Convert.FromHexString(FromPad); Assert.Equal(PadFormat.Kind.Buttons, PadFormat.Look(r)); Assert.Equal(Enumerable.Range(1, 63).Select(x => (byte)x), PadFormat.Buttons(r).ToArray()); Assert.True(PadFormat.Microphone(r).IsEmpty);
    }
    [Fact]
    public void BrokenShortAndForeignReportsAreDropped()
    {
        var good = Convert.FromHexString(FromPad); for (int i = 0; i < 78; i++) { var bad = (byte[])good.Clone(); bad[i] ^= 4; Assert.Equal(PadFormat.Kind.None, PadFormat.Look(bad)); }
        for (int n = 0; n < 78; n++) Assert.Equal(PadFormat.Kind.None, PadFormat.Look(good.AsSpan(0, n)));
        // The short report from before full reports are switched on, and one that says neither buttons nor microphone.
        var other = (byte[])good.Clone(); other[0] = 1; Assert.Equal(PadFormat.Kind.None, PadFormat.Look(Sign(other))); other[0] = 0x31; other[1] = 0x50; Assert.Equal(PadFormat.Kind.None, PadFormat.Look(Sign(other)));
        Assert.Equal(PadFormat.Kind.Buttons, PadFormat.Look([.. good, .. new byte[469]])); // Windows may hand over a longer buffer.
    }
    [Fact]
    public void AGamesReportLosesTheMicrophoneFieldsAndKeepsTheRest()
    {
        byte[] game = [2, 0xFF, 0xFF, .. Enumerable.Range(2, 45).Select(x => (byte)x)], state = new byte[47], bt = new byte[78]; Assert.True(PadFormat.State(game, state)); PadFormat.ToPad(state, 3, bt); Assert.Equal(ToPad, Convert.ToHexString(bt));
        PadFormat.ToPad(state, 19, bt); Assert.Equal(0x30, bt[1]); /* The number has four bits. */
        // A longer transfer is fine, a shorter one leaves the rest at zero, anything else isn't for the controller.
        Assert.True(PadFormat.State([.. game, .. new byte[16]], state)); Assert.True(PadFormat.State([2, 3, 0, 9, 8], state)); Assert.Equal([3, 0, 9, 8, 0], state[..5]); Assert.All(state[5..], x => Assert.Equal(0, x));
        Assert.False(PadFormat.State([], state)); Assert.False(PadFormat.State([2], state)); Assert.False(PadFormat.State([5, 1, 2, 3], state));
    }
    [Fact]
    public void WaitingReportsMergeWithoutLosingAChange()
    {
        byte[] State(params (int at, byte v)[] l) { var s = new byte[47]; foreach (var (at, v) in l) s[at] = v; return s; }
        // Right trigger and colour wait, then left trigger, player lights and another colour come in.
        var s = State((0, 4), (1, 4), (10, 0x26), (20, 7), (44, 1), (45, 2), (46, 3)); PadFormat.Merge(s, State((0, 8), (1, 0x14), (21, 0x21), (31, 5), (43, 0x1B), (44, 9)));
        Assert.Equal(State((0, 12), (1, 0x14), (10, 0x26), (20, 7), (21, 0x21), (31, 5), (43, 0x1B), (44, 9)), s);
        // Rumble goes by the newest report alone: leaving it out is how a game ends it.
        s = State((0, 3), (2, 200), (3, 100), (38, 4)); PadFormat.Merge(s, State((1, 4), (44, 9))); Assert.Equal(State((1, 4), (44, 9)), s);
        s = State((38, 3), (41, 2), (42, 1), (1, 0x68), (36, 0x22), (39, 1)); PadFormat.Merge(s, State((0, 3), (2, 50))); Assert.Equal(State((0, 3), (2, 50), (38, 3), (41, 2), (42, 1), (1, 0x68), (36, 0x22), (39, 1)), s);
    }
    [Fact]
    public void RestIsCentredSticksAndNothingPressed()
    {
        var s = Enumerable.Repeat((byte)0xFF, 63).ToArray(); PadFormat.Rest(s); Assert.Equal([128, 128, 128, 128, 0, 0], s[..6]); Assert.Equal([8, 0, 0], s[7..10]); Assert.Equal(new byte[6], s[15..21]); Assert.True((s[32] & s[36] & 128) != 0);
        Assert.Equal(0xFF, s[52]); /* Battery and clocks stay as they were. */ Assert.Equal(0xFF, s[27]);
    }

    static VirtualHub Hub() { var h = new VirtualHub(); h.Start(0); return h; }
    static UsbIpClient Plug(VirtualHub hub) { var pc = new UsbIpClient(hub, "1-9"); Assert.Equal(0, pc.Status); Assert.Equal(0, pc.Control(0, 9, 1, 0, 0).status); return pc; }
    static uint Ask(UsbIpClient pc) => pc.Submit(true, 4, 64, -1);
    static byte[] Answer(UsbIpClient pc, uint seq) { var r = pc.Reply(_ => true); Assert.Equal((3, seq, 0), (r.cmd, r.seq, r.status)); Assert.Equal(64, r.data.Length); Assert.Equal(1, r.data[0]); return r.data; }

    [Fact]
    public void MicrophoneFramesNeverReachTheVirtualController()
    {
        using var hub = Hub(); using var pc = Plug(hub); var link = new PadLink(hub.Pad.Usb); var rnd = new Random(2); Answer(pc, Ask(pc));
        // Cross held, left stick forward, right trigger half way.
        link.Handle(Buttons((1, 0), (5, 128), (7, 0x28)), 0); var held = Answer(pc, Ask(pc)); Assert.Equal((0, 128, 0x28), (held[2], held[6], held[8]));
        var next = Ask(pc); for (int i = 0; i < 3000; i++) link.Handle(Voice(rnd, 2 | rnd.Next(2)), i);
        Assert.True(pc.Silent(50)); Assert.Equal(held, pc.Control(0xA1, 1, 0x101, 0, 64).data);
        // Broken reports don't either, and the next real press still arrives, alone.
        var bad = Buttons((7, 0xF8)); bad[20] ^= 1; link.Handle(bad, 0); link.Handle(bad.AsSpan(0, 40), 0); link.Handle([], 0); Assert.True(pc.Silent(20));
        link.Handle(Buttons((8, 1)), 0); var last = Answer(pc, next); Assert.Equal((8, 1, 128, 0), (last[8], last[9], last[2], last[6]));
    }
    [Fact]
    public void ButtonsAndMicrophoneMixedGiveExactlyTheButtons()
    {
        using var hub = Hub(); using var pc = Plug(hub); var link = new PadLink(hub.Pad.Usb); var rnd = new Random(3); Answer(pc, Ask(pc)); byte count = hub.Pad.Usb.Now()[7];
        for (int i = 0; i < 500; i++)
        {
            var state = new byte[63]; rnd.NextBytes(state); var r = new byte[78]; r[0] = 0x31; r[1] = 1; state.CopyTo(r, 2); Sign(r); link.Handle(Voice(rnd), 0); link.Handle(r, 0); link.Handle(Voice(rnd), 0);
            state[6] = ++count; /* A cable counts reports, Bluetooth doesn't. */ Assert.Equal(state, Answer(pc, Ask(pc))[1..]);
        }
    }
    [Fact]
    public void TheVirtualControllerDescribesItself()
    {
        using var hub = Hub(); Assert.False(hub.Pad.Wanted); using var pc = new UsbIpClient(hub, "1-9"); Assert.Equal(0, pc.Status); Assert.Equal([0, 0, 0, 3, 0x05, 0x4C, 0x0C, 0xE6], pc.About[296..304]); Assert.Equal(1, pc.About[311]);
        var d = pc.Control(0x80, 6, 0x100, 0, 64).data; Assert.Equal(18, d.Length); Assert.Equal([0x4C, 0x05, 0xE6, 0x0C], d[8..12]);
        var c = pc.Control(0x80, 6, 0x200, 0, 255).data; Assert.Equal(c.Length, c[2] | c[3] << 8); Assert.Equal(1, c[4]); Assert.Equal(41, c.Length); Assert.Equal(3, c[14]); /* An interface for input devices. */ Assert.Equal((0x84, 3, 0x03, 3), (c[29], c[30], c[36], c[37]));
        var hid = pc.Control(0x81, 6, 0x2100, 0, 255).data; Assert.Equal(c[18..27], hid); var r = pc.Control(0x81, 6, 0x2200, 0, 1024).data; Assert.Equal(r.Length, hid[7] | hid[8] << 8);
        // Every report has the length that is sent for it.
        var bits = new Dictionary<(int kind, int id), int>(); int size = 0, many = 0, id = 0; for (int i = 0; i < r.Length;) { int n = new[] { 0, 1, 2, 4 }[r[i] & 3], v = 0, tag = r[i] & 0xFC; for (int k = 0; k < n; k++) v |= r[i + 1 + k] << 8 * k; i += 1 + n; if (tag == 0x74) size = v; if (tag == 0x94) many = v; if (tag == 0x84) id = v; if (tag is 0x80 or 0x90 or 0xB0) bits[(tag, id)] = bits.GetValueOrDefault((tag, id)) + size * many; }
        Assert.Equal(63 * 8, bits[(0x80, 1)]); Assert.Equal(47 * 8, bits[(0x90, 2)]); Assert.Equal(40 * 8, bits[(0xB0, 5)]); Assert.Equal(19 * 8, bits[(0xB0, 9)]); Assert.Equal(63 * 8, bits[(0xB0, 0x20)]);
        string Text(int i) { var t = pc.Control(0x80, 6, 0x300 | i, 0x409, 255).data; return System.Text.Encoding.Unicode.GetString(t, 2, t.Length - 2); } Assert.Equal("DualSense Wireless Controller", Text(d[15])); Assert.Equal(0, pc.Control(0x21, 10, 0, 0, 0).status); // Windows asks it to report only changes.
        pc.Control(0, 9, 1, 0, 0); Assert.True(hub.Pad.Usb.Configured); Assert.DoesNotContain(hub.Ports, p => p.Connected); Assert.Equal(["B1", "B2", "B3"], hub.Ports.Select(p => p.Usb.Key));
    }
    [Fact]
    public void AReadWaitsForNewsAndGetsTheNewest()
    {
        using var hub = Hub(); using var pc = Plug(hub); var pad = hub.Pad.Usb; var first = Answer(pc, Ask(pc)); Assert.Equal([128, 128, 128, 128, 0, 0], first[1..7]); Assert.Equal(8, first[8]);
        var wait = Ask(pc); Assert.True(pc.Silent(50)); var s = new byte[63]; s[0] = 7; pad.Feed(s); Assert.Equal(7, Answer(pc, wait)[1]);
        // Nobody asked for a while: only the newest is worth having, and it is handed out once.
        for (byte i = 10; i < 20; i++) { s[0] = i; pad.Feed(s); } Assert.Equal(19, Answer(pc, Ask(pc))[1]); wait = Ask(pc); Assert.True(pc.Silent(30));
        pc.Unlink(wait); var r = pc.Reply(_ => true); Assert.Equal((4, -104), (r.cmd, r.status)); s[0] = 30; pad.Feed(s); Assert.True(pc.Silent(20)); Assert.Equal(30, Answer(pc, Ask(pc))[1]);
        // The real controller is gone: everything is let go, battery and all else stays.
        s[7] = 0x28; s[52] = 9; pad.Feed(s); Answer(pc, Ask(pc)); pad.Release(); var rest = Answer(pc, Ask(pc)); Assert.Equal((128, 8, 9), (rest[1], rest[8], rest[53]));
    }
    [Fact]
    public void AGamesReportArrivesWholeAndFeaturesComeFromTheCopy()
    {
        using var hub = Hub(); using var pc = Plug(hub); var got = new List<byte[]>(); hub.Pad.Usb.Written += r => { lock (got) got.Add(r.ToArray()); };
        byte[] game = [2, .. Enumerable.Range(1, 47).Select(i => (byte)i)]; pc.Submit(false, 3, 48, -1, game); Assert.Equal(0, pc.Reply(_ => false).status); Assert.Equal(0, pc.Control(0x21, 9, 0x202, 0, 48, game).status); Assert.Equal(2, got.Count); Assert.All(got, x => Assert.Equal(game, x));
        Assert.Equal(-32, pc.Control(0xA1, 1, 0x305, 0, 41).status); hub.Pad.Usb.Features = new Dictionary<byte, byte[]> { [5] = [5, 1, 2, 3], [9] = [9, 4] }; Assert.Equal([5, 1, 2, 3], pc.Control(0xA1, 1, 0x305, 0, 41).data); Assert.Equal([9, 4], pc.Control(0xA1, 1, 0x309, 0, 20).data);
        // Tests and firmware updates go through feature reports. None of them may get past here.
        Assert.Equal(-32, pc.Control(0xA1, 1, 0x381, 0, 64).status); foreach (int id in new[] { 0x80, 0xA0, 0xF4, 5, 8 }) Assert.Equal(-32, pc.Control(0x21, 9, 0x300 | id, 0, 64, new byte[64]).status); Assert.Equal(2, got.Count); Assert.True(hub.Pad.Connected);
        pc.Submit(true, 4, 2880, 10); Assert.Equal(-22, pc.Reply(_ => true).status); // It has no sound.
    }
    [Fact]
    public void QuietHoldsTheControllerToo()
    {
        using var hub = Hub(); using var pc = Plug(hub); Answer(pc, Ask(pc)); var wait = Ask(pc); hub.Quiet = true; hub.Pad.Usb.Feed(new byte[63]); Assert.True(pc.Silent(50)); pc.Unlink(wait); var r = pc.Reply(_ => true); Assert.Equal((4, -104), (r.cmd, r.status));
    }
    [Fact]
    public void PluggedInAgainItStartsWithTheStateOfNow()
    {
        using var hub = Hub(); using (var pc = Plug(hub)) { using var two = new UsbIpClient(hub, "1-9"); Assert.NotEqual(0, two.Status); Answer(pc, Ask(pc)); } for (int i = 0; i < 100 && hub.Pad.Connected; i++) Thread.Sleep(10); Assert.False(hub.Pad.Connected);
        var s = new byte[63]; s[3] = 77; hub.Pad.Usb.Feed(s); using var again = Plug(hub); Assert.Equal(77, Answer(again, Ask(again))[4]);
    }
    [Fact]
    public void SoundKeepsRealTimeNextToTheController()
    {
        using var hub = Hub(); using var pc = new UsbIpClient(hub, "1-8"); pc.Control(0, 9, 1, 0, 0); pc.Control(1, 11, 1, 1, 0); pc.Control(1, 11, 1, 2, 0); using var pad = Plug(hub); bool stop = false; int fed = 0, read = 0; double worst = 0; Exception? trouble = null;
        // 700 reports a second, as measured, read back over the second device.
        var feed = new Thread(() => { using var tick = new Native.FineTimer(); var s = new byte[63]; while (!Volatile.Read(ref stop)) { BitConverter.GetBytes(Stopwatch.GetTimestamp()).CopyTo(s, 20); hub.Pad.Usb.Feed(s); fed++; tick.Wait(1.4); } });
        var game = new Thread(() => { try { while (!Volatile.Read(ref stop)) { var d = Answer(pad, Ask(pad)); if (read++ > 5 && !Volatile.Read(ref stop)) worst = Math.Max(worst, Stopwatch.GetElapsedTime(BitConverter.ToInt64(d, 21)).TotalMilliseconds); } } catch (Exception e) { trouble = e; } }); feed.Start(); game.Start();
        var ins = new HashSet<uint>(); for (int i = 0; i < 2; i++) { pc.Submit(false, 1, 2880, 10, new byte[2880]); ins.Add(pc.Submit(true, 2, 2880, 10)); } var w = Stopwatch.StartNew(); double last = 0, gap = 0; int got = 0, sent = 0;
        while (got < 100) { var r = pc.Reply(ins.Contains); Assert.Equal(0, r.status); if (ins.Contains(r.seq)) { double now = w.Elapsed.TotalMilliseconds; gap = Math.Max(gap, now - last); last = now; got++; ins.Add(pc.Submit(true, 2, 2880, 10)); } else { sent++; pc.Submit(false, 1, 2880, 10, new byte[2880]); } }
        Assert.InRange(w.ElapsedMilliseconds, 940, 1100); Assert.InRange(sent, 98, 102); Assert.InRange(gap, 0, 20); Volatile.Write(ref stop, true); feed.Join(); hub.Pad.Usb.Feed(new byte[63]); game.Join(); Assert.Null(trouble); Assert.InRange(read, fed * .9, fed + 2); Assert.InRange(worst, 0, 20);
    }

    [Fact]
    public void WhenTheControllerFallsSilentNothingStaysPressed()
    {
        using var hub = Hub(); using var pc = Plug(hub); var link = new PadLink(hub.Pad.Usb); var rnd = new Random(4); Answer(pc, Ask(pc)); link.Check(5000); var wait = Ask(pc); Assert.True(pc.Silent(20));
        link.Handle(Buttons((1, 0), (7, 0x28)), 10_000); Assert.Equal(0x28, Answer(pc, wait)[8]); wait = Ask(pc); link.Check(10_400); Assert.True(pc.Silent(20));
        // The microphone alone doesn't keep a button down.
        link.Handle(Voice(rnd), 10_450); link.Check(10_550); var rest = Answer(pc, wait); Assert.Equal((128, 8), (rest[2], rest[8])); wait = Ask(pc); link.Check(20_000); Assert.True(pc.Silent(20)); // Once is enough.
        link.Handle(Buttons((7, 0x28)), 20_001); Assert.Equal(0x28, Answer(pc, wait)[8]);
    }
    [Fact]
    public void OnlyABluetoothDualSenseCounts()
    {
        const string wireless = @"\\?\HID#{00001124-0000-1000-8000-00805f9b34fb}_VID&0002054c_PID&0ce6#9&dc1b069&2&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        Assert.True(PadLink.Ours(wireless)); Assert.Equal(@"HID\{00001124-0000-1000-8000-00805F9B34FB}_VID&0002054C_PID&0CE6\9&DC1B069&2&0000", PadLink.InstanceOf(wireless));
        // A cable, our own virtual one, a DualSense Edge and a DualShock 4.
        foreach (var other in new[] { @"\\?\hid#vid_054c&pid_0ce6&mi_03#8&1&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}", @"\\?\hid#vid_054c&pid_0ce6#8&1&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}", wireless.Replace("0ce6", "0df2"), wireless.Replace("0ce6", "09cc") }) Assert.False(PadLink.Ours(other));
    }

    /// <summary>The hiding driver, as far as a program can tell.</summary>
    sealed class Door : HidHide.IDoor
    {
        public string[] Hidden { get; set; } = []; public string[] Allowed { get; set; } = []; public bool Active { get; set; } public bool Inverted { get; set; } public void Dispose() { }
    }
    static string Folder() { var d = Path.Combine(Path.GetTempPath(), "tributary-pad-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); return d; }

    [Fact]
    public void HidingTouchesOnlyOurOwnEntries()
    {
        var dir = Folder(); var door = new Door { Hidden = ["HID\\WHEEL"], Allowed = ["\\Device\\Vol1\\ds4.exe"] };
        try
        {
            var h = new HidHide(dir, () => door); h.Hide("HID\\PAD\\1", "\\Device\\Vol1\\Tributary.exe"); Assert.Equal(["HID\\WHEEL", "HID\\PAD\\1"], door.Hidden); Assert.Equal(["\\Device\\Vol1\\ds4.exe", "\\Device\\Vol1\\Tributary.exe"], door.Allowed); Assert.True(door.Active);
            // Paired again and updated to another folder, after a crash: the old entries go, or the lists grow until HidHide breaks.
            h = new HidHide(dir, () => door); h.Hide("hid\\pad\\2", "\\Device\\Vol1\\New\\Tributary.exe"); h.Hide("HID\\PAD\\2", "\\Device\\Vol1\\New\\Tributary.exe"); Assert.Equal(["HID\\WHEEL", "hid\\pad\\2"], door.Hidden); Assert.Equal(2, door.Allowed.Length); Assert.Equal("\\Device\\Vol1\\New\\Tributary.exe", door.Allowed[1]);
            h = new HidHide(dir, () => door); h.Show(); Assert.Equal(["HID\\WHEEL"], door.Hidden); Assert.Equal(["\\Device\\Vol1\\ds4.exe"], door.Allowed); Assert.False(door.Active); h.Show(); Assert.Equal(["HID\\WHEEL"], door.Hidden);
            // What the user had entered already isn't ours to take out, and stays on.
            door.Hidden = []; h.Hide(["HID\\PAD\\1", "HID\\PAD\\2"], "\\Device\\Vol1\\Tributary.exe"); Assert.Equal(["HID\\PAD\\1", "HID\\PAD\\2"], door.Hidden); h.Hide(["HID\\PAD\\2", "HID\\PAD\\3"], "\\Device\\Vol1\\Tributary.exe"); Assert.Equal(["HID\\PAD\\2", "HID\\PAD\\3"], door.Hidden); h.Show(); Assert.Empty(door.Hidden);
            door.Hidden = ["HID\\PAD\\2"]; door.Active = true; h.Hide("HID\\PAD\\2", "\\Device\\Vol1\\Tributary.exe"); h.Show(); Assert.Equal(["HID\\PAD\\2"], door.Hidden); Assert.True(door.Active);
            // Turned around, the list says who may not see it.
            door = new Door { Inverted = true, Allowed = ["\\Device\\Vol1\\game.exe", "\\Device\\Vol1\\Tributary.exe"] }; h.Hide("HID\\PAD\\2", "\\Device\\Vol1\\Tributary.exe"); Assert.Equal(["\\Device\\Vol1\\game.exe"], door.Allowed); h.Show(); Assert.Equal(["\\Device\\Vol1\\game.exe"], door.Allowed);
        }
        finally { Directory.Delete(dir, true); }
    }
    /// <summary>After a crash the controller is still hidden. The next start has to show it, even when the feature is off by then and the link never runs.</summary>
    [Fact]
    public void WhatACrashLeftHiddenIsShownWithoutStartingTheLink()
    {
        var dir = Folder(); var door = new Door();
        try
        {
            Assert.True(new HidHide(dir, () => door).Hide(@"HID\OURS", @"\Device\App.exe")); Assert.NotEmpty(door.Hidden);
            using var link = new PadLink(new UsbPad(9), new HidHide(dir, () => door)); link.Stop(); Assert.Empty(door.Hidden); Assert.Empty(door.Allowed); Assert.False(door.Active);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void WithoutTheHidingDriverNothingHappens()
    {
        var dir = Folder(); try { var h = new HidHide(dir, () => null); Assert.False(h.Installed); Assert.False(h.Hide("HID\\PAD", "x")); h.Show(); Assert.Empty(Directory.GetFiles(dir)); } finally { Directory.Delete(dir, true); }
    }
    [Fact]
    public void HidHideListsConvertBothWays()
    {
        Assert.Equal([], HidHide.Pack([])); Assert.Equal("a\0bc\0\0", System.Text.Encoding.Unicode.GetString(HidHide.Pack(["a", "bc"]))); Assert.Equal(["a", "bc"], HidHide.Unpack(HidHide.Pack(["a", "bc"])));
        Assert.Equal(["a"], HidHide.Unpack([.. HidHide.Pack(["a"]), 1, 2, 3, 4])); /* The driver asks for twice the room it needs. */ Assert.Empty(HidHide.Unpack([])); Assert.Empty(HidHide.Unpack(new byte[4]));
        var me = HidHide.KernelPath(Environment.ProcessPath!); Assert.StartsWith(@"\Device\", me); Assert.EndsWith(Path.GetFileName(Environment.ProcessPath!), me, StringComparison.OrdinalIgnoreCase);
    }
    [Fact]
    public void ANewlyWantedDeviceIsNotADroppedOne()
    {
        using var hub = Hub(); hub["B1"]!.Wanted = false; Assert.True(hub.Up); Assert.False(hub.Waiting); hub.Pad.Wanted = true; Assert.False(hub.Up); Assert.True(hub.Waiting);
        using (Plug(hub)) { Assert.True(hub.Up); Assert.False(hub.Waiting); } for (int i = 0; i < 100 && hub.Pad.Connected; i++) Thread.Sleep(10); Assert.False(hub.Up); Assert.False(hub.Waiting);
    }

    /* The microphone. */
    static byte[] Out(PadLink link, int expect) { var b = Enumerable.Repeat((byte)0xEE, 547).ToArray(); Assert.Equal(expect, link.Next(b)); if (expect > 0) Assert.All(b[expect..], x => Assert.Equal(0, x)); return b; }
    /// <summary>Whether this PC has Windows' Opus decoder. Windows N and some servers come without.</summary>
    static bool Opus() { try { using var o = new OpusDecoder(); return true; } catch (AudioException) { return false; } }
    static void Speak(PadLink link, PadMic mic, IEnumerable<int> numbers) { var rnd = new Random(7); long want = mic.Decoded; foreach (int n in numbers) { link.Handle(Voice(rnd, 2, n), 0); want++; var w = Stopwatch.StartNew(); while (mic.Decoded < want && w.ElapsedMilliseconds < 3000) Thread.Sleep(0); Assert.Equal(want, mic.Decoded); } }

    [Fact]
    public void TheMicrophoneIsOnlyOnWhileAnInputUsesItAndNobodyElseCanRead()
    {
        var usb = new UsbPad(9); using var link = new PadLink(usb) { Here = true }; Out(link, 0); using (var mic = new PadMic(link, true))
        {
            // Another program still has the controller open: it would take the sound for buttons.
            Out(link, 0); link.Safe = true; var on = Out(link, 142); Assert.Equal("320091010300", Convert.ToHexString(on, 0, 6)); Out(link, 0);
            // It comes back after a while without sound, and is asked for again. While sound comes, it isn't.
            link.Handle(Voice(new Random(1)), 1000); link.Handle(Buttons(), 2900); link.Check(2900); Out(link, 0); link.Handle(Buttons(), 3100); link.Check(3100); Assert.Equal(3, Out(link, 142)[4]); link.Check(3200); Out(link, 0);
            link.Safe = false; Assert.Equal(2, Out(link, 142)[4]); Out(link, 0); link.Safe = true; Assert.Equal(3, Out(link, 142)[4]);
        }
        Assert.Equal(2, Out(link, 142)[4]); Out(link, 0);
    }
    [Fact]
    public void TheMicrophoneSwitchHasTheRightChecksumAndLeavesNothingBehind()
    {
        // Checksums from Python's zlib again.
        var b = Enumerable.Repeat((byte)0xEE, 547).ToArray(); PadFormat.MicSwitch(true, 3, b); Assert.Equal("3230910103", Convert.ToHexString(b, 0, 5)); Assert.Equal("3825A317", Convert.ToHexString(b, 138, 4)); Assert.All(b[5..138], x => Assert.Equal(0, x));
        PadFormat.MicSwitch(false, 20, b); Assert.Equal("3240910102", Convert.ToHexString(b, 0, 5)); Assert.Equal("E0CECFAB", Convert.ToHexString(b, 138, 4));
    }
    [Fact]
    public void AFrameThatGotLostIsSilenceOfTheSameLength()
    {
        if (!Opus()) return; using var link = new PadLink(new UsbPad(9)); using var mic = new PadMic(link, true); Speak(link, mic, [.. Enumerable.Range(250, 10), .. Enumerable.Range(262, 8)]);
        Assert.Equal(20 * 480, mic.Fifo.Count); var l = new float[20 * 480]; for (int i = 0; i < l.Length; i++) mic.Fifo.Pop(out l[i], out _);
        float Loud(int from, int count) => l.AsSpan(from * 480 + 240, count * 480 - 240).ToArray().Max(MathF.Abs); Assert.True(Loud(2, 8) > .01f); Assert.True(l.Max(MathF.Abs) <= 1); Assert.True(Loud(10, 2) < 1e-4f); Assert.True(Loud(12, 8) > .01f);
        // No jumps where the sound stops and starts again, or it clicks.
        Assert.True(MathF.Abs(l[4800] - l[4799]) < .1f * Loud(2, 8) + 1e-3f); Assert.True(MathF.Abs(l[5760]) < .05f);
        // The same frame twice counts once. After a longer break nothing is filled in, or old silence would only add delay.
        Speak(link, mic, [13]); Assert.Equal(0, mic.Fifo.Count); Speak(link, mic, [90]); Assert.Equal(480, mic.Fifo.Count);
    }
    [Fact]
    public void WhenTheMicrophoneStopsThereIsSilenceAndNeverOldSound()
    {
        if (!Opus()) return; using var link = new PadLink(new UsbPad(9)); using var mic = new PadMic(link, true); float[] l = new float[120], r = new float[120]; float Play(int blocks) { float m = 0; for (int i = 0; i < blocks; i++) { mic.Read(l, r); m = MathF.Max(m, l.Max(MathF.Abs)); } return m; }
        Assert.Equal(0, Play(20)); Speak(link, mic, Enumerable.Range(0, 12)); Assert.True(Play(20) > .01f); Play(40); Assert.True(Play(200) < 1e-6f);
        Speak(link, mic, Enumerable.Range(40, 12)); Assert.True(Play(20) > .01f); Play(40); Assert.True(Play(50) < 1e-6f);
    }
    [Fact]
    public void ReadingTheMicrophoneAllocatesNothing()
    {
        using var link = new PadLink(new UsbPad(9)); using var mic = new PadMic(link, true); float[] l = new float[120], r = new float[120], x = new float[3000]; mic.Fifo.Write(x, x); mic.Read(l, r); long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 400; i++) { if (i % 20 == 0 && i < 200) mic.Fifo.Write(x, x); mic.Read(l, r); } Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }
    [Fact]
    public void TheMicrophoneComesOverTheCableOnlyWhileBluetoothIsDown()
    {
        var src = new SourceState { Kind = SourceKind.DualSense }; DeviceInfo mic = new("m", "Microphone (Webcam)", true, true), wired = new("w", "Headset Microphone (DualSense Wireless Controller)", true, false, "", true), speakers = new("s", "Speakers (DualSense Wireless Controller)", false, false, "", true);
        Assert.Equal((SourceKind.DualSense, ""), DeviceManager.Way(src, [mic, speakers], false)); Assert.Equal((SourceKind.Device, "w"), DeviceManager.Way(src, [mic, speakers, wired], false));
        // Seen on 2027-01-02: with both connected, the controller sends nothing at all over the cable.
        Assert.Equal((SourceKind.DualSense, ""), DeviceManager.Way(src, [mic, speakers, wired], true)); Assert.Equal((SourceKind.DualSense, ""), DeviceManager.Way(src, [mic, speakers], true));
        src = new() { Kind = SourceKind.Device, Id = "m" }; foreach (bool up in new[] { false, true }) Assert.Equal((SourceKind.Device, "m"), DeviceManager.Way(src, [mic, wired], up));
        Assert.True(Native.IsPad(@"{1}.USB\VID_054C&PID_0CE6&MI_00\6&C2155A6&0&0000")); Assert.False(Native.IsPad(@"{1}.USB\VID_054C&PID_09CC&MI_00\6&1&0&0000")); Assert.False(Native.IsPad(""));
    }

    /* Setting it up. */
    [Fact]
    public void ADriversSetupIsOnlyUsedWhenItIsExactlyTheFileThatWasChecked()
    {
        var dir = Folder(); byte[] good = [1, 2, 3, 4], sent = good; int asked = 0; string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(good));
        using var web = new System.Net.HttpListener(); int port = 47000 + Random.Shared.Next(700); web.Prefixes.Add($"http://localhost:{port}/"); web.Start(); var url = $"http://localhost:{port}/a/Setup.exe";
        var serve = new Thread(() => { try { while (true) { var x = web.GetContext(); asked++; x.Response.OutputStream.Write(sent); x.Response.Close(); } } catch (Exception e) when (e is System.Net.HttpListenerException or ObjectDisposedException or InvalidOperationException) { } }) { IsBackground = true }; serve.Start();
        try
        {
            using (var f = PinnedSetup.Fetch(dir, url, hash)) { Assert.Equal(Path.Combine(dir, "Setup.exe"), f.Name); Assert.Equal(1, asked); /* Nobody can swap it between the check and the start. */ Assert.Throws<IOException>(() => File.WriteAllBytes(f.Name, [9])); Assert.ThrowsAny<IOException>(() => File.Delete(f.Name)); }
            PinnedSetup.Fetch(dir, url, hash).Dispose(); Assert.Equal(1, asked); File.WriteAllBytes(Path.Combine(dir, "Setup.exe"), [9]); PinnedSetup.Fetch(dir, url, hash).Dispose(); Assert.Equal(2, asked);
            sent = [1, 2, 3, 5]; File.Delete(Path.Combine(dir, "Setup.exe")); Assert.Contains("checksum", Assert.Throws<InvalidOperationException>(() => PinnedSetup.Fetch(dir, url, hash)).Message); Assert.False(File.Exists(Path.Combine(dir, "Setup.exe")));
        }
        finally { web.Stop(); Directory.Delete(dir, true); }
    }
    [Fact]
    public void TheWirelessControllerWaitsForItsDriverAndForARestart()
    {
        var dir = Folder(); var note = Path.Combine(dir, "hidhide-installed-by-tributary.txt"); var door = new Door();
        try
        {
            // Not there: it says so and installs nothing by itself, at a start of Tributary for example.
            using (var link = new PadLink(new UsbPad(9), new HidHide(dir, () => null))) { link.Enable(false); Assert.Equal("error", link.Phase); Assert.False(link.Installed); Assert.False(link.Here); link.Stop(); Assert.Equal("", link.Phase); }
            // Just installed. Until Windows starts again, nothing would really be hidden.
            var h = new HidHide(dir, () => door); Assert.False(h.NeedsRestart); File.WriteAllText(note, "1.5.230"); Assert.True(h.NeedsRestart); using (var link = new PadLink(new UsbPad(9), h)) { link.Enable(false); Assert.Equal("restart", link.Phase); Assert.Empty(door.Hidden); }
            File.SetLastWriteTime(note, DateTime.Now.AddMilliseconds(-Environment.TickCount64).AddMinutes(-5)); Assert.False(h.NeedsRestart);
        }
        finally { Directory.Delete(dir, true); }
    }

    /* Switching the controller off and on. Windows may keep its entry, and everybody who has it open keeps it too. */
    [Fact]
    public void AControllerThatComesBackIsAskedForItsFullReportsAgain()
    {
        bool up = true; using var link = new PadLink(new UsbPad(9), null, _ => up) { Here = true, Message = "x" }; var brief = new byte[78]; brief[0] = 1;
        link.Handle(Buttons(), 10_000); Assert.True(link.Check(10_400)); Assert.True(link.Here);
        // A gap in the radio, with the connection still up: it just goes on.
        Assert.True(link.Check(10_600)); Assert.False(link.Here); link.Handle(Buttons(), 11_000); Assert.True(link.Here); Assert.True(link.Check(11_100));
        // Switched off, for as long as you like. Then it comes back in its short format, which says nothing about most buttons.
        up = false; Assert.True(link.Check(12_000)); Assert.False(link.Here); up = true; Assert.False(link.Check(12_100)); up = false; Assert.True(link.Check(600_000)); up = true; link.Handle(brief, 600_100); Assert.False(link.Here); Assert.False(link.Check(600_200));
    }
    [Fact]
    public void AControllerThatStaysSilentIsStartedAgainEvenWhenWindowsNeverNoticedItWasGone()
    {
        using var link = new PadLink(new UsbPad(9), null, _ => true) { Here = true }; link.Handle(Buttons(), 1000); Assert.True(link.Check(2000)); Assert.True(link.Check(3900)); Assert.False(link.Check(4100));
    }
    [Fact]
    public void NothingIsSentToAControllerThatIsAwayAndItsMicrophoneGoesOnAgainAfterwards()
    {
        var usb = new UsbPad(9); bool up = true; using var link = new PadLink(usb, null, _ => up) { Here = true, Safe = true }; using var mic = new PadMic(link, true); link.Handle(Buttons(), 1000); Assert.Equal(3, Out(link, 142)[4]);
        up = false; link.Check(1600); Out(link, 0); Assert.False(link.Here); link.Handle(Buttons(), 2000); Assert.True(link.Here); Assert.Equal(3, Out(link, 142)[4]);
    }
    [Fact]
    public void OthersThatStillHaveTheControllerOpenKeepTheMicrophoneOffAndTheUserIsToldWhatHelps()
    {
        using var link = new PadLink(new UsbPad(9)) { Here = true, Hidden = true }; Assert.True(link.Taken); link.Safe = true; Assert.False(link.Taken); link.Here = link.Safe = false; Assert.False(link.Taken);
    }
    [Fact]
    public void TheAddressForEndingTheConnectionComesFromTheControllersOwnEntry()
    {
        Assert.Equal(0xA1B2C3D4E5F6UL, PadRadio.Address(@"BTHENUM\{00001124-0000-1000-8000-00805f9b34fb}_VID&0002054c_PID&0ce6\8&1&0&A1B2C3D4E5F6_C00000000")); foreach (var no in new[] { "", "_", @"USB\VID_054C&PID_0CE6\1", @"BTHENUM\X\8&1&0&NOTANADDRESS_C00000000" }) Assert.Equal(0UL, PadRadio.Address(no));
        Assert.True(PadLink.Ours(@"HID\{00001124-0000-1000-8000-00805F9B34FB}_VID&0002054C_PID&0CE6\9&DC1B069&2&0000")); Assert.False(PadLink.Ours(@"HID\VID_054C&PID_0CE6\8&1&0&0000"));
    }
}
