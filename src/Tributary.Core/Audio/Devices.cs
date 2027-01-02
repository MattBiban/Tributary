using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using Tributary.Dsp;
using Tributary.Pad;
using Tributary.Virtual;
namespace Tributary.Audio;

/// <param name="Own">"in" for Tributary's speakers, "B1" to "B3" for its microphones, otherwise "".</param><param name="Pad">The microphone of a DualSense on a cable.</param>
public sealed record DeviceInfo(string Id, string Name, bool IsInput, bool IsDefault, string Own = "", bool Pad = false);

/// <summary>Finds devices and apps, and keeps the open streams matching what the state asks for. Runs on the control thread.</summary>
public sealed class DeviceManager(Engine engine)
{
    /// <summary>Bus device ids that start with this mean one of Tributary's own microphones.</summary>
    public const string MicPrefix = "mic:";
    readonly Dictionary<StripRt, (string key, long retry)> _src = []; readonly (string key, long retry)[] _out = new (string, long)[MixerState.BusCount];
    /* When to ask again for a direct output that was refused for now. Each try is a short gap in the sound, so they get rarer and then stop. */ readonly (long at, int tries)[] _ask = new (long, int)[MixerState.BusCount];
    public volatile List<DeviceInfo> Devices = []; public VirtualHub? Hub; public PadLink? Pad;
    /// <summary>Called when Windows' volume changes or an app opens Tributary's speakers. May come from any thread.</summary>
    public Action? Woken;
    /// <summary>Tributary's speakers, or null while they aren't plugged in.</summary>
    public DeviceInfo? Speakers => Devices.Find(d => d.Own == "in");

    public bool RefreshDevices()
    {
        var list = new List<DeviceInfo>(); var set = engine.State.Settings;
        try
        {
            using var en = new MMDeviceEnumerator(); string Default(DataFlow f, Role r = Role.Multimedia) { try { if (en.HasDefaultAudioEndpoint(f, r)) { using var d = en.GetDefaultAudioEndpoint(f, r); return d.ID; } } catch (COMException) { } return ""; }
            string play = Default(DataFlow.Render), record = Default(DataFlow.Capture), callOut = Default(DataFlow.Render, Role.Communications), callIn = Default(DataFlow.Capture, Role.Communications);
            foreach (var (id, name, input, pad) in Native.Endpoints()) list.Add(new(id, name, input, id == (input ? record : play), WindowsAudio.OwnKey(name, input), pad));
            foreach (var d in list) if (d.Own == "") { if (d.Id == callIn) set.CallInput = d.Id; if (d.Id == callOut) set.CallOutput = d.Id; }
            Calls = (list.Exists(d => d.Own == "in" && d.Id == callOut), list.Exists(d => d.Own == "B1" && d.Id == callIn));
        }
        catch (Exception e) when (e is COMException or AudioException or InvalidCastException) { return false; }
        foreach (var d in list) if (d is { IsDefault: true, Own: "" }) if (d.IsInput) set.LastInput = d.Id; else set.LastOutput = d.Id;
        bool changed = !list.SequenceEqual(Devices); Devices = list;
        // Captures of apps show up as sound on a device too, in our own name.
        var outside = new Dictionary<string, HashSet<int>>(); if (engine.Strips.Any(s => s.State.Source.Kind == SourceKind.App)) foreach (var d in list) if (d is { IsInput: false, Own: "" }) outside[d.Id] = WindowsAudio.PlayingTo(d.Id, true); _outside = outside;
        return changed;
    }
    /* Per real device, the processes playing there, so past the mixer. And per app the device it played on last, so nothing flips when it pauses. */ volatile Dictionary<string, HashSet<int>> _outside = []; readonly Dictionary<string, string> _direct = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The A mixes that play to the device where an app is already heard directly. They leave their copy out, or it would sound twice.</summary>
    public static int DirectMask(string on, string[] to) { int m = 0; if (on != "") for (int b = 0; b < 5; b++) if (to[b] == on) m |= 1 << b; return m; }

    /// <summary>Without hardware volume, Windows applies the device volume before loopback capture sees the audio.</summary>
    static string VolumeHint(string id)
    {
        try
        {
            using var en = new MMDeviceEnumerator(); using var d = en.GetDevice(id); var v = d.AudioEndpointVolume; if (v.Mute) return "Device is muted in Windows";
            return (v.HardwareSupport & EEndpointHardwareSupport.Volume) == 0 && v.MasterVolumeLevelScalar < .97f ? $"Device volume is {v.MasterVolumeLevelScalar:P0}" : "";
        }
        catch { return ""; }
    }
    /// <summary>"default" means the device Windows uses. While that is Tributary itself, it means the real one Windows used before.</summary>
    public string Resolve(string id, bool input)
    {
        if (id != "default") return id; var l = Devices.FindAll(d => d.IsInput == input && d.Own == ""); string last = input ? engine.State.Settings.LastInput : engine.State.Settings.LastOutput;
        return (l.Find(d => d.IsDefault) ?? l.Find(d => d.Id == last) ?? l.FirstOrDefault())?.Id ?? "";
    }
    /// <summary>The real device Windows used last in one of its roles. Role 2 is for calls, which can have a device of their own.</summary>
    public string Real(bool input, int role)
    {
        string call = input ? engine.State.Settings.CallInput : engine.State.Settings.CallOutput; return role == 2 && Devices.Exists(d => d.Id == call) ? call : Resolve("default", input);
    }
    /// <summary>Whether Windows is set to use Tributary for calls.</summary>
    public (bool plays, bool records) Calls { get; private set; }
    /// <summary>What an input opens. For the microphone of a DualSense that is Bluetooth while it is connected that way, also with the cable in: the cable's microphone is silent then. Without Bluetooth it is the Windows device.</summary>
    public static (SourceKind kind, string id) Way(SourceState s, List<DeviceInfo> all, bool wireless) => s.Kind != SourceKind.DualSense ? (s.Kind, s.Id) : !wireless && all.Find(d => d is { IsInput: true, Pad: true }) is { } wired ? (SourceKind.Device, wired.Id) : (SourceKind.DualSense, "");
    /// <summary>For listening in on a device, "default" is whatever Windows plays to, Tributary's speakers included.</summary>
    string Heard(string id) => id == "default" ? Devices.Find(d => !d.IsInput && d.IsDefault)?.Id ?? "" : id;
    /// <summary>Without a single app that has its own input, "everything else" is simply all Tributary's speakers play, Windows' own sounds included.</summary>
    string WholeRest() => engine.Strips.Any(s => s.State.Source is { Kind: SourceKind.App, Id: not "" }) ? "" : Speakers?.Id ?? "";

    MMDevice? _own; string _ownId = "";
    /// <summary>
    /// Follows the volume Windows shows for Tributary's speakers. Apps are captured before that volume applies, so the mixer
    /// applies it itself, and the volume keys and the taskbar slider keep working.
    /// </summary>
    void Follow()
    {
        var d = Speakers; string id = d?.Id ?? "";
        try
        {
            if (id != _ownId)
            {
                _own?.Dispose(); _own = null; _ownId = "";
                if (id != "") { using var en = new MMDeviceEnumerator(); _own = en.GetDevice(id); _own.AudioEndpointVolume.OnVolumeNotification += _ => Woken?.Invoke(); _own.AudioSessionManager.OnSessionCreated += (_, _) => Woken?.Invoke(); _ownId = id; }
            }
            engine.WindowsGain = _own == null || !d!.IsDefault ? 1 : _own.AudioEndpointVolume.Mute || _own.AudioEndpointVolume.MasterVolumeLevelScalar == 0 ? 0 : Db.Raw(Math.Min(0, _own.AudioEndpointVolume.MasterVolumeLevel));
        }
        catch (COMException) { try { _own?.Dispose(); } catch (COMException) { } _own = null; _ownId = ""; engine.WindowsGain = 1; }
        foreach (var b in engine.Buses) (b.Sink as RenderStream)?.Follow();
    }

    /// <summary>Opens, closes and reconnects streams. Safe to call as often as you like.</summary>
    public void Reconcile(bool restart = false)
    {
        var st = engine.State; long now = Environment.TickCount64; bool quick = !st.Settings.ExtraBuffer; var strips = engine.Strips; Follow();
        // Which processes to capture. Listing them costs time, so only when an input needs it.
        var procs = strips.Any(s => s.State.Source.Kind is SourceKind.App or SourceKind.Rest) ? WindowsAudio.Processes() : []; string whole = WholeRest(); var own = Speakers;
        var roots = strips.Where(s => s.State.Source is { Kind: SourceKind.App, Id: not "" }).Select(s => s.State.Source.Id).Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(n => n, n => AppTree.Root(procs, n), StringComparer.OrdinalIgnoreCase);

        // Everything that changes closes first, then the guard runs, and only then does anything open. That way no loop gets even one block of audio.
        var ins = new (bool redo, string key, string id, int pid, SourceKind kind, string from)[strips.Length];
        var inside = own == null ? [] : WindowsAudio.PlayingTo(own.Id, true);
        string[] to = [.. engine.Buses.Select(b => Resolve(b.State.Device, false))];
        for (int i = 0; i < strips.Length; i++)
        {
            var s = strips[i]; var src = s.State.Source; var (kind, id) = Way(src, Devices, Pad?.Here == true); int pid = 0; bool heard = s.State.Sends.AsSpan(0, 5).Contains(true);
            string key = kind switch
            {
                SourceKind.Device => "d" + (id = Resolve(id, true)), SourceKind.Loopback => "l" + (id = Heard(id)), SourceKind.Rest => whole != "" ? "l" + (id = whole) : "rest",
                SourceKind.App => id == "" ? "" : "a" + (pid = roots[id]), SourceKind.None or SourceKind.Cable => "", SourceKind.DualSense => Pad?.NoMic == "" ? "pad" : "pad?", _ => src.Kind.ToString()
            };
            string on = src.Kind == SourceKind.Rest && own == null ? Heard("default") : "";
            if (src.Kind == SourceKind.App && id != "")
            {
                on = pid == 0 ? "" : _outside.FirstOrDefault(d => AppTree.Any(procs, d.Value, pid)).Key ?? (AppTree.Any(procs, inside, pid) ? "" : _direct.GetValueOrDefault(id, ""));
                if (on == "") _direct.Remove(id); else _direct[id] = on;
            }
            s.Direct = DirectMask(on, to); bool twice = false; for (int b = 0; b < 5; b++) twice |= s.State.Sends[b] && (s.Direct >> b & 1) == 0;
            s.SourceHint = src.Kind switch
            {
                SourceKind.Loopback => VolumeHint(id),
                SourceKind.App or SourceKind.Rest when on != "" => twice ? "Also plays on its own device" : heard ? "You hear this directly" : "",
                SourceKind.App when pid != 0 => !heard && AppTree.Any(procs, inside, pid) ? "You don’t hear this app" : "",
                SourceKind.Rest => own == null ? "" : !own.IsDefault ? "Windows doesn’t play here yet" : heard ? "" : "You don’t hear these apps",
                _ => ""
            };
            if (kind is SourceKind.Device or SourceKind.Loopback && id == "") key = ""; else if (quick && kind is SourceKind.Device or SourceKind.Loopback or SourceKind.App && key != "") key += "!"; bool raw = kind == SourceKind.Device && key != "" && s.State.WantsRaw; if (raw) key += "~";
            _src.TryGetValue(s, out var cur); bool fault = s.Source?.Faulted == true, same = cur.key == key; if (fault) s.SourceError = s.Source!.Error;
            bool keep = same && (fault ? now < cur.retry : !restart && (s.Source != null || key == "" || now < cur.retry));
            if (keep && !fault && pid == 0 && src.Kind == SourceKind.App && id != "") s.SourceError = "Waiting for the app to start";
            ins[i] = (!keep, key, id, pid, kind, From(src)); if (keep) continue;
            var old = s.Source; s.Source = null; s.Open = ""; old?.Dispose(); _src[s] = (key, now + 3000); s.SourceError = "";
        }
        foreach (var k in _src.Keys.Where(k => !engine.Strips.Contains(k)).ToList()) _src.Remove(k);
        var outs = new (bool redo, string key, string id)[engine.Buses.Length];
        for (int i = 0; i < outs.Length; i++)
        {
            var b = engine.Buses[i]; string id = Resolve(b.State.Device, false), key = id == "" ? "" : id + (quick ? "!" : "") + (b.State.Exclusive ? $"x{b.State.Rate}" : ""); bool fault = b.Sink?.Faulted == true, same = (_out[i].key ?? "") == key; if (fault) b.SinkError = b.Sink!.Error;
            if (!same || restart) _ask[i] = default; bool again = b.Sink is RenderStream { Direct: false, MayPass: true } && _ask[i].tries < 8 && now >= _ask[i].at;
            bool keep = same && !again && (fault ? now < _out[i].retry : !restart && (b.Sink != null || key == "" || now < _out[i].retry)); outs[i] = (!keep, key, id); if (keep) continue;
            // The clock goes first: a device that is being closed may not pull blocks for the others any more.
            var old = b.Sink; if (engine.Master == old) engine.Master = null; b.Sink = null; b.Open = ""; old?.Dispose(); _out[i] = (key, now + 3000); b.SinkError = "";
        }
        GuardFeedback();

        for (int i = 0; i < strips.Length; i++)
        {
            // As it was above, and not as it is now: the user may have picked something else since, which the next turn opens.
            var (redo, key, id, pid, kind, from) = ins[i]; var s = strips[i]; if (!redo) continue;
            if (kind == SourceKind.App && id != "" && pid == 0) { s.SourceError = "Waiting for the app to start"; continue; }
            if (key == "") continue; bool device = key[0] is 'd' or 'l' && kind is SourceKind.Device or SourceKind.Loopback;
            if (device && !Devices.Any(d => d.Id == id)) { s.SourceError = "Device not connected"; continue; }
            if (kind == SourceKind.Soundboard && Taken<Soundboard>(s)) { s.SourceError = "Another input already plays the soundboard"; continue; }
            if (kind == SourceKind.Player && Taken<Player>(s)) { s.SourceError = "Another input already plays files"; continue; }
            if (kind == SourceKind.Rest && Array.FindIndex(ins, x => x.kind == SourceKind.Rest) != i) { s.SourceError = "Another input already has everything else"; continue; }
            if (kind == SourceKind.DualSense && (Pad?.NoMic ?? "Controller not connected") is { Length: > 0 } why) { s.SourceError = why; continue; }
            if (kind == SourceKind.DualSense && Taken<PadMic>(s)) { s.SourceError = "Another input already uses this microphone"; continue; }
            IAudioSource made = kind switch
            {
                SourceKind.Soundboard => engine.Soundboard, SourceKind.Player => engine.Player, SourceKind.Tone => new ToneSource(false), SourceKind.Noise => new ToneSource(true), SourceKind.DualSense => new PadMic(Pad!, quick),
                SourceKind.Rest => whole != "" ? new CaptureStream(SourceKind.Loopback, id, 0, quick) : new RestStream(), _ => new CaptureStream(kind, id, pid, quick, key.EndsWith('~'))
            };
            // Captured per app means captured before Windows' volume. A whole device already has it in.
            s.FromApps = made is RestStream || kind == SourceKind.App;
            if (made.Faulted) { s.SourceError = made.Error; made.Dispose(); } else if (!engine.Attach(s, made)) made.Dispose(); else s.Open = from;
        }
        foreach (var s in strips) if (s.Source is RestStream all) all.Track(AppTree.Rest(procs, WindowsAudio.PlayingTo(own?.Id ?? Heard("default")), roots.Values, Environment.ProcessId), quick);
        for (int i = 0; i < outs.Length; i++)
        {
            var (redo, key, id) = outs[i]; var b = engine.Buses[i]; string k = id.StartsWith(MicPrefix) ? id[MicPrefix.Length..] : ""; var mic = k == "" ? null : Hub?[k];
            bool twice = k != "" && engine.Buses.Take(i).Any(x => x.State.Device == id); if (k != "") b.SinkError = twice ? "Another mix already uses this mic" : mic?.Connected == true ? "" : k != "B1" && !st.Settings.MoreMics ? "Switch this mic on in Settings" : "Virtual mic is not plugged in"; if (!redo || key == "" || twice) continue;
            if (k != "") { b.Sink = mic?.OpenSink(); b.Open = id; continue; }
            if (!Devices.Any(d => d.Id == id && !d.IsInput)) { b.SinkError = "Device not connected"; continue; }
            var r = new RenderStream(engine, id, quick, b.State.Exclusive ? b.State.Rate : 0, Woken); if (r.Faulted) { b.SinkError = r.Error; r.Dispose(); } else { b.Open = Node(id); b.Sink = r; _ask[i] = r.MayPass ? (Environment.TickCount64 + (1500L << _ask[i].tries), _ask[i].tries + 1) : default; }
        }
        var m = engine.Buses.Select(b => b.Sink).FirstOrDefault(x => x is { Faulted: false, CanClock: true }); if (!ReferenceEquals(engine.Master, m)) engine.Master = m;
        bool Taken<T>(StripRt s) => engine.Strips.Any(x => x != s && x.Source is T);
    }

    /// <summary>
    /// Capturing a device while also playing to it is a feedback loop, directly, through other inputs, through the effects or by
    /// listening in on a mix. Any route that would close such a loop is held off, whatever the user clicks. Streams that are
    /// still open from before the last change count as well.
    /// </summary>
    public void GuardFeedback()
    {
        var st = engine.State; var strips = engine.Strips; bool[][] sends = [.. strips.Select(s => s.State.Sends)]; bool[] effects = [.. strips.Select(s => s.State.Reverb > 0 || s.State.Delay > 0)];
        var next = LoopMasks([.. strips.Select(s => From(s.State.Source))], sends, [.. engine.Buses.Select(b => Node(Resolve(b.State.Device, false)))], effects, st.Fx.Sends, st.Settings.Listen);
        var open = LoopMasks([.. strips.Select(s => s.Open)], sends, [.. engine.Buses.Select(b => b.Open)], effects, st.Fx.Sends, st.Settings.Listen);
        for (int i = 0; i < strips.Length; i++) strips[i].BlockedSends = next.masks[i] | open.masks[i] | strips[i].Direct; engine.ListenBlocked = next.listen || open.listen;
    }
    /// <summary>What a mix plays into one of our microphones comes out of its recording side, so both count as one place.</summary>
    string Node(string id) => Devices.Find(d => d.Id == id) is { IsInput: true, Own: not "" } d ? MicPrefix + d.Own : id;
    string From(SourceState s) => s.Kind switch
    {
        SourceKind.Loopback => Node(Heard(s.Id)), SourceKind.Rest => WholeRest(), SourceKind.Device => Node(Resolve(s.Id, true)) is var n && n.StartsWith(MicPrefix) ? n : "", _ => ""
    };
    /// <summary>Bit in a mask, next to the eight sends, that holds back reverb and echo.</summary>
    public const int EffectsBit = 1 << MixerState.BusCount;
    /// <summary>Per input, the sends to hold off. And whether listening in on that mix has to wait.</summary>
    public static (int[] masks, bool listen) LoopMasks(string[] from, bool[][] sends, string[] to, bool[]? effects = null, bool[]? returns = null, int listen = -1)
    {
        const string fx = "effects"; var mask = new int[from.Length]; var edges = new List<(string a, string b)>(); if (returns != null) for (int b = 0; b < to.Length; b++) if (returns[b] && to[b] != "") edges.Add((fx, to[b]));
        bool Reaches(string x, string goal) { var seen = new HashSet<string> { x }; var q = new Queue<string>(seen); while (q.TryDequeue(out var c)) { if (c == goal) return true; foreach (var (a, b) in edges) if (a == c && seen.Add(b)) q.Enqueue(b); } return false; }
        for (int s = 0; s < from.Length; s++)
        {
            if (from[s] == "") continue;
            for (int b = 0; b < to.Length; b++) if (to[b] != "" && sends[s][b]) { if (Reaches(to[b], from[s])) mask[s] |= 1 << b; else edges.Add((from[s], to[b])); }
            if (effects?[s] == true) { if (Reaches(fx, from[s])) mask[s] |= EffectsBit; else edges.Add((from[s], fx)); }
        }
        bool cut = false; if (listen > 0 && to[0] != "")
            for (int s = 0; s < from.Length; s++) cut |= from[s] != "" && (sends[s][listen] && (mask[s] >> listen & 1) == 0 || effects?[s] == true && returns?[listen] == true && (mask[s] & EffectsBit) == 0) && Reaches(to[0], from[s]);
        return (mask, cut);
    }
}

/// <summary>Works out which processes belong to which app. Windows captures a process together with everything it started.</summary>
public static class AppTree
{
    /// <summary>The first process of an app: the one that wasn't started by another process of the same name. 0 when it isn't running.</summary>
    public static int Root(Dictionary<int, (string Name, int Parent)> all, string name)
    {
        var l = all.Where(p => p.Value.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && !(all.TryGetValue(p.Value.Parent, out var up) && up.Name.Equals(name, StringComparison.OrdinalIgnoreCase))).Select(p => p.Key).ToList();
        return l.Count < 2 ? l.FirstOrDefault() : l.MinBy(id => { try { using var p = Process.GetProcessById(id); return p.StartTime; } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException) { return DateTime.MaxValue; } });
    }
    /// <summary>Whoever started this process, whoever started that one, and so on.</summary>
    static IEnumerable<int> Up(Dictionary<int, (string Name, int Parent)> all, int id) { for (int i = 0; i < 64 && all.TryGetValue(id, out var p) && p.Parent != 0 && p.Parent != id; i++) yield return id = p.Parent; }
    /// <summary>Whether any of these processes belongs to the app with this first process.</summary>
    public static bool Any(Dictionary<int, (string Name, int Parent)> all, HashSet<int> some, int root) => some.Contains(root) || some.Any(x => Up(all, x).Contains(root));
    /// <summary>
    /// The processes to capture so that every app with sound is heard once: not the ones that have their own input, not
    /// Tributary, and nothing twice. An app that started one of those can't be captured, because their sound would come along.
    /// </summary>
    public static HashSet<int> Rest(Dictionary<int, (string Name, int Parent)> all, IEnumerable<int> playing, IEnumerable<int> taken, int own)
    {
        var stop = taken.Where(x => x != 0).Append(own).ToHashSet(); var above = stop.SelectMany(x => Up(all, x)).ToHashSet();
        var want = playing.Where(x => all.ContainsKey(x) && !stop.Contains(x) && !above.Contains(x) && !Up(all, x).Any(stop.Contains)).ToHashSet();
        return [.. want.Where(x => !Up(all, x).Any(want.Contains))];
    }
}
