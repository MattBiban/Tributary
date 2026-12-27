using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.Midi;
namespace Tributary;

/// <summary>Global hotkeys and MIDI. Only keys that appear in a binding are ever checked, and nothing is logged.</summary>
public sealed class Bindings(Controller ctl) : IDisposable
{
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr process);
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] static extern uint MapVirtualKeyExW(uint code, uint type, IntPtr layout);
    static readonly Dictionary<string, int> Named = new() { ["Space"] = 32, ["Enter"] = 13, ["Tab"] = 9, ["Backspace"] = 8, ["Insert"] = 45, ["Delete"] = 46, ["Home"] = 36, ["End"] = 35, ["PageUp"] = 33, ["PageDown"] = 34, ["ArrowLeft"] = 37, ["ArrowUp"] = 38, ["ArrowRight"] = 39, ["ArrowDown"] = 40, ["Pause"] = 19, ["ScrollLock"] = 145, ["CapsLock"] = 20, ["NumpadMultiply"] = 106, ["NumpadAdd"] = 107, ["NumpadSubtract"] = 109, ["NumpadDecimal"] = 110, ["NumpadDivide"] = 111, ["Semicolon"] = 186, ["Equal"] = 187, ["Comma"] = 188, ["Minus"] = 189, ["Period"] = 190, ["Slash"] = 191, ["Backquote"] = 192, ["BracketLeft"] = 219, ["Backslash"] = 220, ["BracketRight"] = 221, ["Quote"] = 222, ["IntlBackslash"] = 226, ["IntlRo"] = 193, ["NumpadEnter"] = 13, ["NumLock"] = 144, ["PrintScreen"] = 44, ["ContextMenu"] = 93, ["AudioVolumeMute"] = 173, ["AudioVolumeDown"] = 174, ["AudioVolumeUp"] = 175, ["MediaTrackNext"] = 176, ["MediaTrackPrevious"] = 177, ["MediaStop"] = 178, ["MediaPlayPause"] = 179, ["Mouse4"] = 5, ["Mouse5"] = 6 };
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _held = new(); readonly List<MidiIn> _midi = []; Thread? _t; volatile bool _stop; public string[] MidiNames = []; public volatile Action<string>? Learn; string? _midiSeen;

    /* The keys that change with the keyboard's language, in the order of their scan codes from 2 on. */
    const string Places = "1234567890-=  QWERTYUIOP[]  ASDFGHJKL;'` \\ZXCVBNM,./"; static readonly Dictionary<string, char> Signs = new() { ["Minus"] = '-', ["Equal"] = '=', ["BracketLeft"] = '[', ["BracketRight"] = ']', ["Semicolon"] = ';', ["Quote"] = '\'', ["Backquote"] = '`', ["Backslash"] = '\\', ["Comma"] = ',', ["Period"] = '.', ["Slash"] = '/' };
    /// <summary>Parses "Ctrl+Alt+KeyM" (browser key codes) to a virtual key and modifier bits: 1 Ctrl, 2 Alt, 4 Shift.</summary>
    /// <param name="key">What the keyboard in use has at a scan code, or 0. The browser names a key by its place on a US keyboard, but Windows looks for the letter.</param>
    public static (int vk, int mods)? ParseKey(string s, Func<int, int>? key = null)
    {
        int mods = 0, vk = 0; char place = '\0';
        foreach (var p in s.Split('+'))
            if (p == "Ctrl") mods |= 1; else if (p == "Alt") mods |= 2; else if (p == "Shift") mods |= 4;
            else if (p.Length == 4 && p.StartsWith("Key")) vk = place = p[3]; else if (p.Length == 6 && p.StartsWith("Digit")) vk = place = p[5];
            else if (p.Length == 7 && p.StartsWith("Numpad") && char.IsDigit(p[6])) vk = 96 + p[6] - '0';
            else if (p.Length is 2 or 3 && p[0] == 'F' && int.TryParse(p[1..], out int f) && f is >= 1 and <= 24) vk = 111 + f;
            else if (Named.TryGetValue(p, out int n)) { vk = n; place = Signs.GetValueOrDefault(p); } else return null;
        if (key != null && place > ' ' && Places.IndexOf(place) is >= 0 and var at && key(at + 2) is > 0 and var here) vk = here;
        return vk == 0 ? null : (vk, mods);
    }
    public void Start()
    {
        _t = new Thread(() =>
        {
            long midi = 0, look = 0, last = Environment.TickCount64; IntPtr layout = 0; bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0; int Here(int scan) => (int)MapVirtualKeyExW((uint)scan, 3, layout);
            while (!_stop)
            {
                long time = Environment.TickCount64; if (time - last > 5000) { _midiSeen = null; midi = 0; /* The PC was asleep, and MIDI ports don't survive that. */ } last = time; if (time >= midi) { midi = time + 2000; OpenMidi(); } VolumeKeys();
                int mods = -1; if (time >= look) { look = time + 500; layout = GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), 0)); /* Every app can have its own. */ }
                foreach (var b in ctl.State.Bindings)
                {
                    if (!b.Trigger.StartsWith("key:") || ParseKey(b.Trigger[4..], Here) is not { } k) continue;
                    if (mods < 0) mods = (Down(17) ? 1 : 0) | (Down(18) ? 2 : 0) | (Down(16) ? 4 : 0);
                    // A held key stays held even if a modifier is released first; games also add modifiers mid-press.
                    // Macro pads can press and release between two looks. The lowest bit says a press happened since the last one.
                    int key = GetAsyncKeyState(k.vk); bool down = (key & 0x8000) != 0; if (!_held.TryGetValue(b.Id, out bool was)) { _held[b.Id] = down; continue; }
                    bool now = (down || !was && (key & 1) != 0) && (was || mods == k.mods || b.Action == "hold" && (mods & k.mods) == k.mods);
                    if (now != was) { _held[b.Id] = now; Fire(b, now, 0); }
                }
                Thread.Sleep(10);
            }
        }) { IsBackground = true, Name = "Hotkeys" }; _t.Start();
    }
    /* While the option is on, the volume keys move one mix and Windows never sees them. The hook only looks at those
       three keys, and hands the work to the hotkey thread because Windows drops hooks that answer slowly. */
    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookExW(int id, HookProc fn, IntPtr module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern int GetMessageW(out Message m, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PostThreadMessageW(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    struct Message { public IntPtr Hwnd; public uint Id; public IntPtr W, L; public uint Time; public int X, Y; }
    readonly System.Collections.Concurrent.ConcurrentQueue<int> _volume = new(); Thread? _hook; volatile uint _hookThread;
    void VolumeKeys()
    {
        var s = ctl.State.Settings; if (s.VolumeKeys && _hook == null) { _hook = new Thread(Hook) { IsBackground = true, Name = "Volume keys", Priority = ThreadPriority.AboveNormal }; _hook.Start(); } else if (!s.VolumeKeys && _hook != null) Unhook();
        while (_volume.TryDequeue(out int vk)) try { string p = $"buses.{s.VolumeBus}."; if (vk == 173) ctl.Set(p + "mute", !(bool)ctl.Get(p + "mute")!); else ctl.Set(p + "gain", (float)ctl.Get(p + "gain")! + (vk == 175 ? 2f : -2f)); } catch (ArgumentException) { }
    }
    void Hook()
    {
        IntPtr h = 0; HookProc fn = (code, w, l) => { int vk = code >= 0 ? Marshal.ReadInt32(l) : 0; if (vk is < 173 or > 175) return CallNextHookEx(h, code, w, l); if (w is 0x100 or 0x104) _volume.Enqueue(vk); return 1; };
        _hookThread = GetCurrentThreadId(); h = SetWindowsHookExW(13, fn, 0, 0); while (GetMessageW(out _, 0, 0, 0) > 0) { } if (h != 0) UnhookWindowsHookEx(h); GC.KeepAlive(fn);
    }
    void Unhook() { if (_hook == null) return; PostThreadMessageW(_hookThread, 0x12, 0, 0); _hook.Join(500); _hook = null; }
    void OpenMidi()
    {
        try
        {
            int n = ctl.State.Settings.Midi ? MidiIn.NumberOfDevices : 0; string seen = string.Join('\n', Enumerable.Range(0, n).Select(i => MidiIn.DeviceInfo(i).ProductName)); if (seen == _midiSeen) return; _midiSeen = seen; CloseMidi(); var names = new List<string>();
            for (int i = 0; i < n; i++)
                try { var m = new MidiIn(i); m.MessageReceived += OnMidi; m.Start(); _midi.Add(m); names.Add(MidiIn.DeviceInfo(i).ProductName); } catch { }
            MidiNames = [.. names];
        }
        catch { }
    }
    void CloseMidi() { foreach (var m in _midi) try { m.Stop(); m.Dispose(); } catch { } _midi.Clear(); }
    void OnMidi(object? _, MidiInMessageEventArgs e)
    {
        string t; bool down = true; int v = 0;
        if (e.MidiEvent is ControlChangeEvent cc) { t = $"cc:{cc.Channel}:{(int)cc.Controller}"; v = cc.ControllerValue; down = v >= 64; }
        else if (e.MidiEvent is NoteEvent n) { t = $"note:{n.Channel}:{n.NoteNumber}"; down = MidiEvent.IsNoteOn(n); v = n.Velocity; } else return;
        if (Learn is { } learn) { if (down || t[0] == 'c') { Learn = null; learn(t); } return; }
        foreach (var b in ctl.State.Bindings) if (b.Trigger == t) { if (b.Action != "value") { if (_held.GetValueOrDefault(b.Id) == down) continue; _held[b.Id] = down; } Fire(b, down, v); }
    }
    public void Fire(BindingState b, bool down, int value)
    {
        try
        {
            string at = StatePath.ByIndex(ctl.State, b.Target);
            switch (b.Action)
            {
                case "hold": if (ctl.Get(at) is bool) { bool mute = at.EndsWith("mute", StringComparison.OrdinalIgnoreCase); ctl.Set(at, mute ? !down : down); } break;
                case "value" when StatePath.RangeOf(ctl.State, at) is { } r: ctl.Set(at, (float)(r.Min + (r.Max - r.Min) * value / 127)); break;
                case "toggle" when down && ctl.Get(at) is bool on: ctl.Set(at, !on); break;
                case "step" when down && ctl.Get(at) is float now: ctl.Set(at, now + b.Amount); break;
                case "listen" when down && int.TryParse(b.Target, out int mix): ctl.Set("settings.listen", ctl.State.Settings.Listen == mix ? -1 : mix); break;
                case "scene" or "pad" or "record" or "replay" or "stop" or "player" when down:
                    object cmd = b.Action switch { "scene" => new { c = "sceneLoad", name = b.Target }, "pad" => new { c = "padPlay", i = int.Parse(b.Target) }, "record" => new { c = "record" }, "replay" => new { c = "replaySave" }, "player" => b.Target switch { "next" => new { c = "playerStep", by = 1 }, "previous" => new { c = "playerStep", by = -1 }, _ => new { c = "playerToggle" } }, _ => new { c = "padsStop" } };
                    if (ctl.Execute(JsonSerializer.SerializeToElement(cmd)) is { } reply) ctl.Send(reply); break;
            }
        }
        catch { /* The target was removed; the binding simply does nothing. */ }
    }
    public void Dispose() { _stop = true; _t?.Join(500); Unhook(); CloseMidi(); }
}
