using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Tributary.Audio;
using Tributary.Virtual;
namespace Tributary.Pad;

/// <summary>
/// The real controller, over Bluetooth. One thread finds it, hides it from everybody else, reads it and writes to it, and waits for it to
/// come back when it goes. A press is handed on the moment it arrives.
/// </summary>
public sealed unsafe partial class PadLink(UsbPad pad, HidHide? hide = null, Func<string, bool>? linked = null) : IDisposable
{
    /// <summary>Bluetooth takes up to 20 seconds to notice that a controller is gone. Until then a held button would stay down.</summary>
    const int SilentMs = 500;
    static readonly Guid HidDevices = new("4D1E55B2-F16F-11CF-88CB-001111000030");
    /* Calibration, address, firmware and hardware, with their lengths. Reading the first also switches the controller to its full reports. */ static readonly (byte Id, int Bytes)[] Known = [(5, 41), (9, 20), (0x20, 64), (0x22, 64)];
    Thread? _thread; readonly ManualResetEvent _stop = new(false); readonly AutoResetEvent _send = new(false);

    /// <summary>It is connected now, it was connected at least once, and no other program can see it.</summary>
    public volatile bool Here, Seen, Hidden; public volatile string Message = ""; public Action? Changed;

    /// <summary>A DualSense over Bluetooth. A wired one, which includes our own virtual one, and other models don't count.</summary>
    public static bool Ours(string path) => path.Contains("{00001124-", StringComparison.OrdinalIgnoreCase) && path.Replace('\\', '#').Contains("_VID&0002054C_PID&0CE6#", StringComparison.OrdinalIgnoreCase);
    /// <summary>The device behind an interface, as Device Manager shows it.</summary>
    public static string InstanceOf(string path) => path[4..path.LastIndexOf('#')].Replace('#', '\\').ToUpperInvariant();

    readonly Func<string, bool> _linked = linked ?? PadRadio.Linked; volatile string _entry = ""; long _last; bool _held, _away, _off;
    /// <summary>One report from the real controller. Only buttons go on to the virtual one, and only the microphone to the input.</summary>
    internal void Handle(ReadOnlySpan<byte> report, long now)
    {
        if (PadFormat.Buttons(report) is { IsEmpty: false } state) { _last = now; _held = true; pad.Feed(state); if (_away) { _away = false; Here = true; Changed?.Invoke(); } }
        else if (PadFormat.Microphone(report) is { IsEmpty: false } frame) { _heard = now; _ear?.Take(frame, PadFormat.FrameNumber(report)); }
    }
    /// <summary>
    /// Lets go of everything when no buttons came for a while, and asks for the microphone again when that went quiet. False when it is time
    /// to start over: a controller that was switched off comes back in a short format, until somebody reads its features again.
    /// </summary>
    internal bool Check(long now)
    {
        if (now - _last <= SilentMs) { if (_micOn && now - _heard > 2000) { _micOn = false; _heard = now; _send.Set(); } return true; }
        if (!_away) { _away = true; _off = _micOn = false; if (_held) Release(); if (Here) { Here = false; Changed?.Invoke(); } }
        bool up = _linked(_entry); _off |= !up; return !up || !_off && now - _last <= 3000;
    }
    void Release() { _held = false; pad.Release(); }

    volatile PadMic? _ear; bool _micOn; long _heard;
    /// <summary>
    /// Nobody else can read the real controller: it is hidden, and no program from before has it open. The microphone stays off until then,
    /// because other programs would take its sound for buttons.
    /// </summary>
    internal volatile bool Safe;
    /// <summary>Why the microphone can't be had over Bluetooth, or "".</summary>
    public string NoMic => Phase == "restart" ? "Restart Windows first" : _thread == null ? "Plug in the controller, or switch on Wireless DualSense in Settings" : !Here ? "Controller not connected" : Safe ? "" : Hidden ? "Reconnect the controller in Settings" : "The driver that hides the controller isn’t installed";
    /// <summary>
    /// Another program has had it open since before it was hidden. Windows itself does that with every controller the moment it appears. Such
    /// a program only loses it when the PC ends the connection.
    /// </summary>
    public bool Taken => Here && Hidden && !Safe;
    /// <summary>Ends the connection, so that the next one belongs to Tributary alone. The user brings the controller back with its PS button.</summary>
    public void Reconnect() { if (!PadRadio.Drop(_entry)) throw new InvalidOperationException("Windows didn’t end the connection. Switch Bluetooth off and on, then press the PS button."); }
    /// <summary>The controller sends its microphone from now on, to this.</summary>
    internal void Listen(PadMic mic) { _ear = mic; _send.Set(); }
    internal void Unlisten(PadMic mic) { if (_ear != mic) return; _ear = null; _send.Set(); }

    readonly object _lock = new(); readonly byte[] _wish = new byte[PadFormat.StateOut]; bool _wished; int _number;
    /// <summary>A game's report. It waits here while the one before it is still being sent, and later ones join it.</summary>
    void Wish(ReadOnlySpan<byte> usb)
    {
        Span<byte> s = stackalloc byte[PadFormat.StateOut]; if (!Here || !PadFormat.State(usb, s)) return;
        lock (_lock) { if (_wished) PadFormat.Merge(_wish, s); else s.CopyTo(_wish); _wished = true; } _send.Set();
    }

    /// <summary>Puts the next report for the controller together, and says how long it is. 0 when there is nothing to say.</summary>
    internal int Next(Span<byte> to)
    {
        bool mic = _ear != null && Safe; to.Clear(); if (_away) return 0; if (mic != _micOn) { _micOn = mic; _heard = Math.Max(_heard, _last); PadFormat.MicSwitch(mic, _number++, to); return PadFormat.Switch; }
        lock (_lock) { if (!_wished) return 0; _wished = false; PadFormat.ToPad(_wish, _number++, to); return PadFormat.Report; }
    }

    /// <summary>Empty, or what keeps it from running: "busy" while the hiding driver is being installed, "restart" until Windows starts again, "error".</summary>
    public volatile string Phase = ""; /// <summary>Whether the hiding driver was there at the last look.</summary>
    public volatile bool Installed;
    public void Look() => Installed = hide?.Installed != false;
    /// <summary>Switches it on. Without the hiding driver games would see two controllers, so it doesn't run then. It is only installed when the user said so.</summary>
    public void Enable(bool install)
    {
        if (_thread != null || Phase == "busy") return; Look(); if (Installed) { if (hide?.NeedsRestart == true) Tell("restart", ""); else { Phase = ""; Start(); } return; }
        if (!install) { Tell("error", "HidHide isn’t installed, so the controller can’t be hidden from games."); return; }
        Phase = "busy"; new Thread(() =>
        {
            try { hide!.Setup(m => Tell("busy", m)); Look(); Tell("restart", ""); }
            catch (Win32Exception e) when (e.NativeErrorCode == 1223) { Tell("error", "Cancelled at the Windows prompt. Nothing was changed."); }
            catch (Exception e) { Tell("error", e.Message); }
        }) { IsBackground = true, Name = "Controller setup" }.Start();
        void Tell(string phase, string message) { Phase = phase; Message = message; Changed?.Invoke(); }
    }
    public void Start() { if (_thread != null) return; _stop.Reset(); pad.Written += Wish; _thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Controller" }; _thread.Start(); }
    /// <summary>Lets the controller go and shows it to everybody again. Also when it never ran: a crash leaves the controller hidden.</summary>
    public void Stop() { if (_thread is { } t) { _stop.Set(); if (t != Thread.CurrentThread) t.Join(3000); _thread = null; pad.Written -= Wish; } if (Phase != "busy") Phase = Message = ""; Show(); }
    public void Dispose() => Stop();
    void Show() { try { hide?.Show(); Hidden = false; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Message = e.Message; } }
    void Say(string m) { if (Message == m) return; Message = m; Changed?.Invoke(); }

    void Run()
    {
        var mm = Native.ProAudio(); string app = ""; string[] covered = []; try { app = HidHide.KernelPath(Environment.ProcessPath!); } catch (IOException e) { Message = e.Message; }
        do
        {
            try
            {
                var path = Array.Find(Vhci.Interfaces(HidDevices), Ours); if (path != null) { _entry = InstanceOf(path); if (!_linked(_entry)) path = null; }
                // Hidden before it appears, or Windows itself opens it first and keeps it. A new one is hidden before it is opened here.
                string[] all = [.. PadRadio.Known().Union(path == null ? [] : [_entry])]; if (path != null || !all.SequenceEqual(covered)) { Hidden = app != "" && all.Length > 0 && hide?.Hide(all, app) == true; covered = all; }
                if (path == null) { if (app != "") Say(""); continue; }
                using var h = Open(path, out bool alone); if (h == null) continue;
                Say(!Hidden ? "The driver that hides the controller isn’t installed." : alone ? "" : "Another program still has the controller open, so its microphone stays off. Press Reconnect, then the PS button."); Safe = Hidden && alone; Serve(h);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say(e.Message); }
            finally { Safe = false; if (Here) { Here = false; Changed?.Invoke(); } if (_held) Release(); }
        }
        while (!_stop.WaitOne(1000));
        Native.Revert(mm);
    }
    /// <summary>Opens it for this program alone. That fails while another one has it open, and then it is shared.</summary>
    SafeFileHandle? Open(string path, out bool alone)
    {
        var h = CreateFileW(path, 0xC0000000, 0, 0, 3, 0x40000000, 0); alone = !h.IsInvalid; if (alone) return h; h.Dispose(); h = CreateFileW(path, 0xC0000000, 3, 0, 3, 0x40000000, 0); if (!h.IsInvalid) return h;
        int why = Marshal.GetLastPInvokeError(); h.Dispose(); if (why is not (2 or 3 or 1167)) Say($"Windows doesn’t let Tributary open the controller (error {why})."); return null; // Gone again.
    }

    void Serve(SafeFileHandle h)
    {
        var (longestIn, longestOut, longestFeature) = Sizes(h); if (longestIn < PadFormat.Report || longestOut < PadFormat.Switch || longestFeature < 64) throw new IOException("This controller answers in a way Tributary doesn’t know.");
        var known = new Dictionary<byte, byte[]>(); foreach (var (id, bytes) in Known) { var f = new byte[longestFeature]; f[0] = id; if (HidD_GetFeature(h, f, f.Length)) known[id] = f[..bytes]; else if (id == 5) return; } pad.Features = known;
        // Everything Windows writes to while a request runs has to stay where it is until that request has ended.
        using var got = new ManualResetEvent(false); using var sent = new ManualResetEvent(false); WaitHandle[] wait = [_stop, got, sent, _send];
        var reading = (NativeOverlapped*)NativeMemory.AllocZeroed((nuint)(2 * sizeof(NativeOverlapped) + longestIn + longestOut)); var writing = reading + 1; byte* room = (byte*)(writing + 1), @out = room + longestIn; bool busy = false, open = false;
        try
        {
            // Over Bluetooth the light plays its own show and ignores colours until it is told to stop. Games only know the cable. Blue is what it shows by itself.
            Span<byte> light = stackalloc byte[PadFormat.StateOut]; light.Clear(); light[38] = 2; light[41] = 2; light[1] = 4; light[46] = 128; lock (_lock) { light.CopyTo(_wish); _wished = true; } _send.Set();
            _last = _heard = Environment.TickCount64; _micOn = _away = false; Here = Seen = true; Changed?.Invoke(); reading->EventHandle = got.SafeWaitHandle.DangerousGetHandle(); writing->EventHandle = sent.SafeWaitHandle.DangerousGetHandle(); if (!Read()) return;
            while (true)
            {
                int what = WaitHandle.WaitAny(wait, SilentMs); long now = Environment.TickCount64; if (!Check(now)) return;
                switch (what)
                {
                    // The microphone never stays on by itself.
                    case 0: Safe = false; while ((!busy || sent.WaitOne(300)) && Write() && busy) { } return;
                    case 1: open = false; got.Reset(); if (!GetOverlappedResult(h, reading, out int n, false)) return; Handle(new(room, n), now); if (!Read()) return; break;
                    case 2: busy = false; sent.Reset(); if (!GetOverlappedResult(h, writing, out _, false)) return; if (!Write()) return; break;
                    case 3: if (!busy && !Write()) return; break;
                }
            }
        }
        finally
        {
            CancelIoEx(h, null); if (open) GetOverlappedResult(h, reading, out _, true); if (busy) GetOverlappedResult(h, writing, out _, true); NativeMemory.Free(reading); lock (_lock) _wished = false;
        }
        bool Read() => open = ReadFile(h, room, longestIn, null, reading) || Marshal.GetLastPInvokeError() == 997;
        bool Write()
        {
            sent.Reset(); busy = false; if (Next(new(@out, longestOut)) == 0) return true; return busy = WriteFile(h, @out, longestOut, null, writing) || Marshal.GetLastPInvokeError() == 997;
        }
    }
    static (int, int, int) Sizes(SafeFileHandle h)
    {
        if (!HidD_GetPreparsedData(h, out var p)) return default; try { var c = stackalloc ushort[32]; return HidP_GetCaps(p, c) == 0x110000 ? (c[2], c[3], c[4]) : default; } finally { HidD_FreePreparsedData(p); }
    }

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)] private static partial SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr sec, uint create, uint flags, IntPtr template);
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ReadFile(SafeFileHandle h, byte* to, int bytes, int* got, NativeOverlapped* o);
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool WriteFile(SafeFileHandle h, byte* from, int bytes, int* put, NativeOverlapped* o);
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetOverlappedResult(SafeFileHandle h, NativeOverlapped* o, out int bytes, [MarshalAs(UnmanagedType.Bool)] bool wait);
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CancelIoEx(SafeFileHandle h, NativeOverlapped* o);
    [LibraryImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static partial bool HidD_GetFeature(SafeFileHandle h, byte[] b, int bytes);
    [LibraryImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static partial bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
    [LibraryImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static partial bool HidD_FreePreparsedData(IntPtr data);
    [LibraryImport("hid.dll")] private static partial int HidP_GetCaps(IntPtr data, ushort* caps);
}
