using System.Text.Json;
using System.Text.Json.Nodes;
using Tributary.Audio;
using Tributary.Dsp;
using Tributary.Pad;
using Tributary.Virtual;
namespace Tributary;

/// <summary>Owns the state. Every change, from the UI, a hotkey, MIDI or the local API, goes through <see cref="Execute"/>.</summary>
public sealed class Controller : IDisposable
{
    public readonly Engine Engine; public readonly DeviceManager Devices; public readonly Bindings Bindings; public MixerState State { get; private set; }
    /// <summary>JSON message, and the sender that should not receive an echo (null for everyone).</summary>
    public event Action<string, object?>? Broadcast;
    /// <summary>Desktop window only: shows a file dialog. Argument is "sound", "sounds", "import" or "export".</summary>
    public Func<string, string[]?>? PickFile; public Action<string>? OpenTarget; public Action<bool>? Autostart; /* Closes the app the normal way, which also unplugs the virtual devices properly. */ public Action? Quit;
    public readonly VirtualHub Hub = new(); public readonly VirtualDriver Virtual; /* The real DualSense. */ public readonly PadLink Pad; public readonly Updater Updates;
    readonly string _dir; readonly object _lock = new(); readonly Thread _loop; readonly AutoResetEvent _wake = new(false); readonly object _saving = new(); volatile bool _stop; int _restart; long _dirty, _saidAt; string _status = "", _said = "", _scene = "", _sceneBefore = ""; /* Counts whole mixes, so a window knows when what it could undo is gone. */ int _mix;
    /* Inputs removed since the last scene change, newest on top, for Undo. */ readonly Stack<(StripState strip, int at)> _removed = new();
    readonly Fft _fft = new(2048); readonly float[] _re = new float[2048], _im = new float[2048];
    public string SceneDir => Path.Combine(_dir, "scenes");
    public string RecordFolder => State.Settings.RecordFolder != "" ? State.Settings.RecordFolder : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "Tributary");

    public Controller(string dataDir)
    {
        _dir = dataDir; Updates = new(dataDir) { Changed = () => _wake.Set() }; Directory.CreateDirectory(SceneDir); LoadPresets(); State = Load(Path.Combine(_dir, "state.json")); Engine = new Engine(State); Devices = new DeviceManager(Engine); Bindings = new Bindings(this);
        State.Settings.Listen = -1; Virtual = new VirtualDriver(Hub, dataDir) { Changed = () => _wake.Set(), Chosen = (input, role) => (input, role == 2) switch { (false, false) => State.Settings.PlayHere, (true, false) => State.Settings.RecordHere, (false, true) => State.Settings.CallPlayHere, _ => State.Settings.CallRecordHere } }; Virtual.Real = Devices.Real; Pad = new(Hub.Pad.Usb, new(dataDir)) { Changed = () => _wake.Set() }; Devices.Hub = Hub; Devices.Pad = Pad; Devices.Woken = () => _wake.Set(); MoreMics();
        Engine.Player.Next = NextFile; Engine.Player.Failed = Engine.Recorder.Failed = m => Send(Msg("error", m));
        Engine.Recorder.SetReplay(State.Settings.Replay, State.Settings.ReplayBus);
        _loop = new Thread(Loop) { IsBackground = true, Name = "Control" }; _loop.SetApartmentState(ApartmentState.MTA);
    }
    public void Start() { Engine.StartWatchdog(); _loop.Start(); Bindings.Start(); if (State.Settings.Virtual) Virtual.Enable(); if (State.Settings is { Virtual: true, DualSense: true }) Pad.Enable(false); else { Pad.Look(); Pad.Stop(); } }
    /// <summary>Tributary, Windows or a fault is about to end this. The real controller is shown again before the virtual one goes.</summary>
    public void Unplug(int patience) { Pad.Dispose(); Virtual.Leave(patience); }

    static MixerState Load(string file)
    {
        // The copy from the save before is there for a file that a power cut or a full disk left unreadable.
        foreach (var f in new[] { file, file + ".bak" })
            for (int i = 0; File.Exists(f); i++)
                try { var s = JsonSerializer.Deserialize<MixerState>(File.ReadAllText(f), StatePath.Lenient) ?? throw new JsonException(); s.Normalize(); return s; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException && i < 20) { Thread.Sleep(100); }
                catch (Exception) { try { File.Copy(f, f + ".bad", true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } break; }
        return MixerState.CreateDefault();
    }
    public void Save()
    {
        lock (_saving)
        {
            string json; lock (_lock) { _dirty = 0; json = JsonSerializer.Serialize(State, StatePath.Json); } var f = Path.Combine(_dir, "state.json");
            try
            {
                // On the disk before it takes the old one's place, so there is a complete file at every moment.
                using (var o = File.Create(f + ".tmp")) { o.Write(System.Text.Encoding.UTF8.GetBytes(json)); o.Flush(true); }
                if (File.Exists(f)) File.Replace(f + ".tmp", f, f + ".bak", true); else File.Move(f + ".tmp", f);
            }
            catch { if (_dirty == 0) Touch(); throw; }
        }
    }

    void Loop()
    {
        long scan = 0;
        for (int i = 0; i < MixerState.PadCount; i++) LoadPad(i);
        while (!_stop)
        {
            try
            {
                if (Environment.TickCount64 >= scan) { scan = Environment.TickCount64 + 1500; var last = (State.Settings.LastOutput, State.Settings.LastInput); if (Devices.RefreshDevices()) Send(DevicesJson()); Learn(); if (last != (State.Settings.LastOutput, State.Settings.LastInput)) Touch(); }
                Engine.Prepare(); Devices.Reconcile(Interlocked.Exchange(ref _restart, 0) != 0); if (Pad.Seen) Hub.Pad.Wanted = true; Virtual.Check(); Updates.Tick(State.Settings.Updates);
                var st = StatusJson(); if (st != _status) { _status = st; Send(st); }
                if (_dirty != 0 && Environment.TickCount64 - _dirty > 800) Save();
            }
            // Trouble that stays, such as a full disk, is told once and not twice a second.
            catch (Exception e) { string why = Plain(e); long now = Environment.TickCount64; if (why != _said || now - _saidAt > 60_000) { _said = why; _saidAt = now; Send(Msg("error", why)); } }
            _wake.WaitOne(500);
        }
    }
    internal void Send(string json, object? except = null) => Broadcast?.Invoke(json, except);
    static string Msg(string t, string text) => new JsonObject { ["t"] = t, ["text"] = text }.ToJsonString();
    static string J(object o) => JsonSerializer.Serialize(o, StatePath.Json);

    public string StateJson() { lock (_lock) return J(new { t = "state", state = State, scenes = Scenes(), scene = _scene, mix = _mix, presets = _presets, tags = MixerState.BusTags, recordFolder = RecordFolder }); }
    public string DevicesJson() => J(new { t = "devices", devices = Devices.Devices });
    public string StatusJson() => J(new
    {
        t = "status", strips = Engine.Strips.Select(s => new { ok = s.Source != null, error = s.SourceError, hint = s.SourceHint, blocked = s.BlockedSends & 255, direct = s.Direct, dry = s.BlockedSends >> 8 != 0, latency = Math.Round((s.Source?.LatencyMs ?? 0) + s.CleanMs), slow = s.Slow, gaps = (s.Source?.Underruns ?? 0) + (s.Voice?.Late ?? 0) }),
        buses = Engine.Buses.Select(b => new { ok = b.Sink != null, error = b.SinkError, master = b.Sink != null && Engine.Master == b.Sink, latency = Math.Round(b.Sink?.LatencyMs ?? 0), gaps = b.Sink?.Underruns ?? 0, direct = b.Sink is RenderStream { Direct: true }, refused = b.Sink is RenderStream { Refused: not 0 } no ? $"0x{no.Refused:X8}" : "", effects = b.Sink is RenderStream { Effects: true }, rate = (b.Sink as RenderStream)?.Rate ?? 0, rates = (b.Sink as RenderStream)?.Rates ?? [] }), midi = Bindings.MidiNames,
        update = new { phase = Updates.Phase, message = Updates.Message, percent = Updates.Percent, version = Updates.Newest?.ToString() ?? "", current = Updater.Current.ToString(), ready = Updates.Ready },
        @virtual = new { phase = Virtual.Phase, message = Virtual.Message, safe = Virtual.TaskOff, ports = Hub.Ports.Where(p => p.Wanted || p.Connected).Select(p => new { key = p.Usb.Key, on = p.Connected, recording = p.Usb.Recording }) },
        dualSense = new { phase = Pad.Phase, installed = Pad.Installed, here = Pad.Here, hidden = Pad.Hidden, plugged = Hub.Pad.Connected, taken = Pad.Taken, message = Pad.Message }
    });
    readonly Dictionary<string, JsonElement> _presets = [];
    /// <summary>Voice presets that only this user has, one file each. Read once, at the start. The ones everybody has are part of the interface.</summary>
    void LoadPresets()
    {
        var dir = Path.Combine(_dir, "presets"); if (!Directory.Exists(dir)) return;
        foreach (var f in Directory.GetFiles(dir, "*.json").Order()) try { var p = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(f)); if (p.ValueKind == JsonValueKind.Object) _presets[Path.GetFileNameWithoutExtension(f)] = p; } catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { /* One bad file costs only that preset. */ }
    }
    /// <summary>A scene as its file is called. Windows takes "call" for "Call".</summary>
    string Listed(string n) => Array.Find(Scenes(), x => x.Equals(n, StringComparison.OrdinalIgnoreCase)) ?? n;
    string[] Scenes() => [.. Directory.GetFiles(SceneDir, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!).Order()];

    public string TelemetryJson(bool spectrum)
    {
        var e = Engine; static double D(float v) => Math.Round(Db.FromLin(v), 1); static double R(float v) => Math.Round(v, 1);
        return JsonSerializer.Serialize(new
        {
            t = "m", s = e.Strips.Select(s => new[] { D(Engine.TakePeak(ref s.PeakL)), D(Engine.TakePeak(ref s.PeakR)), R(s.Gate.Reduction), R(s.Comp.Reduction), R(s.Deess.Reduction), R(s.Duck.Reduction), R(s.Limit.Reduction), D(Engine.TakePeak(ref s.Gate.In)), D(Engine.TakePeak(ref s.Comp.In)) }),
            b = e.Buses.Select(b => new[] { D(Engine.TakePeak(ref b.PeakL)), D(Engine.TakePeak(ref b.PeakR)), R(b.Limiter.Reduction), R(b.Comp.Reduction), R(b.Loudness.Momentary), R(b.Loudness.ShortTerm), R(b.Loudness.Integrated), D(Engine.TakePeak(ref b.Comp.In)) }),
            cpu = Math.Round(e.CpuLoad * 100, 1), xr = e.Strips.Sum(s => s.Source?.Underruns ?? 0) + e.Buses.Sum(b => b.Sink?.Underruns ?? 0),
            rec = e.Recorder.Active ? Math.Round(e.Recorder.Seconds, 1) : -1, drop = e.Recorder.Dropped, pads = Enumerable.Range(0, MixerState.PadCount).Where(e.Soundboard.Playing), pl = new[] { e.Player.Playing ? 1 : 0, Math.Round(e.Player.Position, 1), Math.Round(e.Player.Length, 1) }, sp = spectrum && e.SpectrumTap >= 0 ? Spectrum() : null
        });
    }
    int[] Spectrum()
    {
        Engine.CopyTap(_re); Array.Clear(_im); for (int i = 0; i < 2048; i++) _re[i] *= .5f - .5f * MathF.Cos(2 * MathF.PI * i / 2048); _fft.Run(_re, _im);
        var o = new int[96]; for (int b = 0; b < 96; b++)
        {
            double f0 = 20 * Math.Pow(1000, b / 96.0), f1 = 20 * Math.Pow(1000, (b + 1) / 96.0); int k0 = Math.Max(1, (int)(f0 / 23.4375)), k1 = Math.Max(k0 + 1, (int)Math.Ceiling(f1 / 23.4375)); float m = 0;
            for (int k = k0; k < k1 && k < 1024; k++) m = MathF.Max(m, _re[k] * _re[k] + _im[k] * _im[k]); o[b] = (int)Math.Clamp(10 * Math.Log10(m / (512.0 * 512) + 1e-12), -120, 20);
        }
        return o;
    }

    /// <summary>Runs one command. Returns a reply for the sender, or null.</summary>
    public string? Execute(JsonElement c, object? sender = null)
    {
        try { return Run(c, sender); }
        catch (Exception e) { return Msg("error", Plain(e)); }
    }
    /// <summary>Our own messages are written for people. Anything else is a fault, and its text would only confuse.</summary>
    static string Plain(Exception e) => e switch
    {
        AudioException or ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException => e.Message,
        System.Runtime.InteropServices.COMException => "Windows refused that audio request. Check that the file or device still works, then try again.",
        _ => "Something went wrong in the mixer. If the sound is affected, use Restart audio in Settings."
    };
    static string Str(JsonElement c, string k) => c.TryGetProperty(k, out var v) ? v.ToString() : "";
    static int Int(JsonElement c, string k, int max) { int v = c.GetProperty(k).GetInt32(); return v >= 0 && v < max ? v : throw new ArgumentException($"{k} is out of range"); }

    string? Run(JsonElement c, object? sender)
    {
        switch (Str(c, "c"))
        {
            case "set": Set(Str(c, "path"), c.GetProperty("value"), sender); return null;
            case "batch": foreach (var x in c.GetProperty("cmds").EnumerateArray()) Run(x, null); return null;
            case "state": return StateJson();
            case "devices": return DevicesJson();
            case "status": return StatusJson();
            case "apps": return Apps();
            case "appVolume": WindowsAudio.SetApp(Str(c, "id"), c.TryGetProperty("volume", out var av) ? av.GetSingle() : null, c.TryGetProperty("mute", out var am) ? am.GetBoolean() : null); return null;
            case "appRoute":
                try { WindowsAudio.SetRoute(Str(c, "id"), Str(c, "device")); return Apps(); }
                catch (System.Runtime.InteropServices.COMException) { throw new InvalidOperationException("Windows did not accept that yet. Play something in the app first, then choose its output again."); }
            case "windowsDefault": WindowsDefault(c.TryGetProperty("output", out var wo) ? wo.GetBoolean() : null, c.TryGetProperty("input", out var wi) ? wi.GetBoolean() : null); break;
            case "virtualInstall": Virtual.Install(); lock (_lock) { State.Settings.Virtual = true; Mics(); } break;
            case "virtualRemove": WindowsDefault(false, false); Pad.Stop(); Virtual.Uninstall(); lock (_lock) { State.Settings.Virtual = State.Settings.DualSense = false; foreach (var b in State.Buses) if (b.Device.StartsWith(DeviceManager.MicPrefix)) b.Device = b.DeviceLabel = ""; } break;
            case "dualSense":
                if (c.GetProperty("on").GetBoolean()) { if (!State.Settings.Virtual) throw new InvalidOperationException("Install Tributary’s devices first. The controller uses the same driver."); Pad.Look(); bool install = c.TryGetProperty("install", out var yes) && yes.GetBoolean(); if (!Pad.Installed && !install) throw new InvalidOperationException("This needs the driver HidHide. Switch it on in Tributary’s own window to install it."); Pad.Enable(install); State.Settings.DualSense = true; } else { Pad.Stop(); State.Settings.DualSense = false; }
                break;
            case "dualSenseReconnect": Pad.Reconnect(); return null;
            case "virtualProtect": Virtual.Protect(); return null;
            case "playerAdd": { var f = Pick("sounds"); if (f == null) return null; lock (_lock) { bool first = State.Player.Files.Count == 0; State.Player.Files = [.. State.Player.Files, .. f]; if (first) { State.Player.Index = 0; Engine.Player.Open(State.Player.Files[0], false); } } break; }
            case "playerRemove": { int i = Int(c, "i", State.Player.Files.Count); lock (_lock) { State.Player.Files = [.. State.Player.Files.Where((_, k) => k != i)]; if (i == State.Player.Index) Engine.Player.Open("", false); if (i <= State.Player.Index && State.Player.Index > 0) State.Player.Index--; } break; }
            case "playerPlay": lock (_lock) { State.Player.Index = Int(c, "i", State.Player.Files.Count); Engine.Player.Open(State.Player.Files[State.Player.Index]); } break;
            case "playerToggle": lock (_lock) { if (Engine.Player.Length == 0 && State.Player.Files.Count > 0) Engine.Player.Open(State.Player.Files[State.Player.Index]); else Engine.Player.Toggle(); } return null;
            case "playerStep": lock (_lock) { int n = State.Player.Files.Count; if (n == 0) return null; State.Player.Index = (State.Player.Index + (c.GetProperty("by").GetInt32() < 0 ? n - 1 : 1)) % n; Engine.Player.Open(State.Player.Files[State.Player.Index]); } break;
            case "playerSeek": Engine.Player.Seek(c.GetProperty("to").GetDouble()); return null;
            case "export": { var f = Pick("export"); if (f == null) return null; lock (_lock) File.WriteAllText(f[0], J(State)); return Msg("info", "Settings saved to " + f[0]); }
            case "import":
                {
                    var f = Pick("import"); if (f == null) return null; MixerState n; try { n = JsonSerializer.Deserialize<MixerState>(File.ReadAllText(f[0]), StatePath.Lenient)!; if (n.Strips is not { Count: > 0 } || n.Buses is not { Length: > 0 }) throw new JsonException(); } catch (JsonException) { throw new ArgumentException("That file isn't a Tributary settings file."); }
                    // What is installed on this PC stays as it is, whatever PC the file came from.
                    lock (_lock) { n.Settings ??= new(); var was = State.Settings; (n.Settings.Virtual, n.Settings.DualSense, n.Settings.MoreMics, n.Settings.LastOutput, n.Settings.LastInput, n.Settings.CallOutput, n.Settings.CallInput, n.Settings.PlayHere, n.Settings.RecordHere, n.Settings.CallPlayHere, n.Settings.CallRecordHere, n.Settings.StartWithWindows, n.Settings.Listen) = (was.Virtual, was.DualSense, was.MoreMics, was.LastOutput, was.LastInput, was.CallOutput, was.CallInput, was.PlayHere, was.RecordHere, was.CallPlayHere, was.CallRecordHere, was.StartWithWindows, -1); n.Normalize(); Engine.Soundboard.StopAll(); Array.Clear(Engine.Soundboard.Clips); State = n; _removed.Clear(); _scene = ""; _mix++; Engine.Apply(n); Devices.GuardFeedback(); Engine.Recorder.SetReplay(n.Settings.Replay, n.Settings.ReplayBus); } for (int i = 0; i < MixerState.PadCount; i++) LoadPad(i); break;
                }
            case "addStrip":
                lock (_lock)
                {
                    if (State.Strips.Count >= MixerState.MaxStrips) throw new InvalidOperationException($"{MixerState.MaxStrips} inputs is the maximum.");
                    var s = new StripState { Name = $"Input {State.Strips.Count + 1}", Color = c.TryGetProperty("color", out var ic) ? Math.Clamp(ic.GetInt32(), 0, 7) : State.Strips.Count % 8 }; s.Sends[0] = true; if (Str(c, "name") != "") s.Name = Str(c, "name");
                    if (Str(c, "kind") != "") { s.Source = new() { Kind = c.GetProperty("kind").Deserialize<SourceKind>(StatePath.Json), Id = Str(c, "id"), Label = Str(c, "label") }; }
                    State.Strips.Add(s); Engine.Apply(State);
                }
                break;
            case "removeStrip":
                lock (_lock) { int i = State.Strips.FindIndex(s => s.Id == Str(c, "id")); if (i < 0) return null; _removed.Push((State.Strips[i], i)); State.Strips.RemoveAt(i); Engine.Apply(State); }
                break;
            case "restoreStrip":
                lock (_lock)
                {
                    if (_removed.Count == 0) throw new InvalidOperationException("There is no removed input to bring back."); if (State.Strips.Count >= MixerState.MaxStrips) throw new InvalidOperationException($"{MixerState.MaxStrips} inputs is the maximum.");
                    var (s, i) = _removed.Pop(); State.Strips.Insert(Math.Min(i, State.Strips.Count), s); Engine.Apply(State); Devices.GuardFeedback();
                }
                break;
            case "moveStrip":
                lock (_lock) { int i = State.Strips.FindIndex(s => s.Id == Str(c, "id")), j = i + c.GetProperty("by").GetInt32(); if (i >= 0 && j >= 0 && j < State.Strips.Count) { var s = State.Strips[i]; State.Strips.RemoveAt(i); State.Strips.Insert(j, s); Engine.Apply(State); } }
                break;
            case "moveMix":
                lock (_lock) { var o = State.Settings.Layout.MixOrder; int i = Array.IndexOf(o, Int(c, "i", MixerState.BusCount)), j = i + c.GetProperty("by").GetInt32(); if (j >= 0 && j < o.Length && i < 5 == j < 5) { var l = o.ToList(); int m = l[i]; l.RemoveAt(i); l.Insert(j, m); State.Settings.Layout.MixOrder = [.. l]; } }
                break;
            case "setup":
                lock (_lock)
                {
                    State.Settings.SetupDone = true; Dev(State.Buses[0], Str(c, "listen"));
                    if (Str(c, "mic") is { Length: > 0 } mic)
                    {
                        // The microphone that is there, or an empty place for one, or a new one that only others hear. No other input changes.
                        var s = State.Strips.Find(s => s.Source.Kind == SourceKind.Device) ?? State.Strips.Find(s => s.Source.Kind == SourceKind.None && s.Color == 0);
                        if (s == null && State.Strips.Count < MixerState.MaxStrips) { State.Strips.Add(s = new StripState { Name = "Mic", Color = 0 }); s.Sends[5] = true; Engine.Apply(State); }
                        if (s != null) { s.Source = new() { Kind = SourceKind.Device, Id = mic, Label = Label(mic) }; Devices.GuardFeedback(); }
                    }
                    if (c.TryGetProperty("everything", out var all) && all.GetBoolean()) WindowsDefault(true, null);
                    void Dev(BusState b, string id) { b.Device = id; b.DeviceLabel = Label(id); }
                    string Label(string id) => id == "default" ? "Windows default" : Devices.Devices.FirstOrDefault(d => d.Id == id)?.Name ?? "";
                }
                break;
            case "sceneSave": { var n = SceneName(Str(c, "name")); lock (_lock) File.WriteAllText(Path.Combine(SceneDir, n + ".json"), J(new { State.Strips, State.Buses, State.Fx, State.Settings.Layout })); _scene = Listed(n); break; }
            case "sceneDelete": { var n = SceneName(Str(c, "name")); File.Delete(Path.Combine(SceneDir, n + ".json")); if (n.Equals(_scene, StringComparison.OrdinalIgnoreCase)) _scene = ""; break; }
            case "sceneLoad": LoadScene(Str(c, "name")); break;
            case "sceneUndo": UndoScene(); break;
            case "record": Record(); return null;
            case "replaySave": return Msg("info", "Saved " + Engine.Recorder.SaveReplay(RecordFolder));
            case "padPick":
                {
                    int i = Int(c, "i", MixerState.PadCount); var f = Pick("sound")?[0]; if (f == null) return null; var clip = Soundboard.Decode(f);
                    lock (_lock) { State.Pads[i].File = f; State.Pads[i].Name = Path.GetFileNameWithoutExtension(f); Engine.Soundboard.Clips[i] = clip; } break;
                }
            case "padClear": { int i = Int(c, "i", MixerState.PadCount); lock (_lock) { Engine.Soundboard.Stop(i); Engine.Soundboard.Clips[i] = null; State.Pads[i] = new(); } break; }
            case "padPlay": PlayPad(Int(c, "i", MixerState.PadCount)); return null;
            case "padsStop": Engine.Soundboard.StopAll(); return null;
            case "bindAdd": if (Str(c, "trigger") is var key && key.StartsWith("key:") && Bindings.ParseKey(key[4..]) == null) throw new ArgumentException("That key doesn’t work as a shortcut. Try another one."); lock (_lock) { var b = new BindingState { Trigger = Str(c, "trigger"), Action = Str(c, "action"), Target = StatePath.ById(State, Str(c, "target")), Label = Str(c, "label"), Amount = c.TryGetProperty("amount", out var am2) ? Math.Clamp(am2.GetSingle(), -24, 24) : 0 }; State.Bindings = [.. State.Bindings.Where(x => x.Trigger != b.Trigger || x.Target != b.Target), b]; } break;
            case "bindRemove": lock (_lock) State.Bindings = [.. State.Bindings.Where(b => b.Id != Str(c, "id"))]; break;
            case "learn": Bindings.Learn = c.GetProperty("on").GetBoolean() ? t => Send(new JsonObject { ["t"] = "learn", ["trigger"] = t }.ToJsonString()) : null; return null;
            case "tap": Engine.SpectrumTap = c.GetProperty("n").GetInt32(); return null;
            case "loudnessReset": Engine.Buses[Int(c, "i", MixerState.BusCount)].Loudness.Reset(); return null;
            case "updateCheck": _ = Updates.Check(true); return null;
            case "updateInstall": if (Engine.Recorder.Active) throw new InvalidOperationException("Stop the recording first. Updating closes Tributary for a moment."); _ = Updates.Install(); return null;
            case "quit": Quit?.Invoke(); return null;
            case "restart": Interlocked.Exchange(ref _restart, 1); _wake.Set(); return null;
            case "open":
                var what = Str(c, "what"); if (what is not ("volume" or "sound" or "recordings" or "privacy" or "release")) throw new ArgumentException("Unknown target");
                if (what == "recordings") Directory.CreateDirectory(RecordFolder); OpenTarget?.Invoke(what); return null;
            default: throw new ArgumentException("Unknown command");
        }
        Touch(); _wake.Set(); Send(StateJson()); return null;
    }
    string Apps() => J(new { t = "apps", apps = WindowsAudio.Apps() });
    string[]? Pick(string what) => PickFile == null ? throw new InvalidOperationException("Choosing files works in the desktop window only.") : PickFile(what);
    /// <summary>Points every mix that has a microphone of its own at it, unless the user chose something else there.</summary>
    void Mics() { for (int i = 5; i < 8; i++) if (State.Buses[i].Device == "" && (i == 5 || State.Settings.MoreMics)) { State.Buses[i].Device = DeviceManager.MicPrefix + MixerState.BusTags[i]; State.Buses[i].DeviceLabel = $"Microphone ({Hub[MixerState.BusTags[i]]!.Usb.Name})"; } }
    void MoreMics() { foreach (var p in Hub.Ports) p.Wanted = p.Usb.Speakers || State.Settings.MoreMics; }
    /// <summary>Makes Tributary the device Windows plays to or records from, or gives that role back to the real one.</summary>
    void WindowsDefault(bool? output, bool? input)
    {
        foreach (var (on, isInput) in new[] { (output, false), (input, true) })
        {
            if (on is not { } want) continue; var own = Devices.Devices.Find(d => d.IsInput == isInput && d.Own == (isInput ? "B1" : "in"));
            if (!want)
            {
                // Windows keeps a device of its own for calls. Only what points at Tributary changes.
                Choose(isInput, false); foreach (var ((flow, role), id) in WindowsAudio.Defaults()) if (flow == (isInput ? 1 : 0) && Devices.Devices.Exists(d => d.Id == id && d.Own != "") && Devices.Real(isInput, role) is { Length: > 0 } real) WindowsAudio.SetDefault(real, role);
                continue;
            }
            if (own == null) throw new InvalidOperationException("Tributary's devices aren't plugged in yet. Install them in Settings first.");
            lock (_lock) { if (isInput) Mics(); else Welcome(); }
            WindowsAudio.UnityVolume(own.Id); WindowsAudio.SetDefault(own.Id, 0, 1, 2); Choose(isInput, true);
        }
        Devices.RefreshDevices(); Learn(); Touch(); Send(DevicesJson());
        void Choose(bool isInput, bool on) { var set = State.Settings; if (isInput) set.RecordHere = set.CallRecordHere = on; else set.PlayHere = set.CallPlayHere = on; }
    }
    /// <summary>Remembers what Windows is set to, also when that was changed in Windows itself. The first time it plays into the mixer, the apps need somewhere to arrive.</summary>
    void Learn()
    {
        var set = State.Settings; if (!Virtual.Steady || Devices.Speakers is not { } own) return;
        var now = (own.IsDefault, Devices.Devices.Exists(d => d is { Own: "B1", IsDefault: true }), Devices.Calls.plays, Devices.Calls.records); if (now == (set.PlayHere, set.RecordHere, set.CallPlayHere, set.CallRecordHere)) return;
        bool fresh = own.IsDefault && !set.PlayHere; (set.PlayHere, set.RecordHere, set.CallPlayHere, set.CallRecordHere) = now; Touch(); if (fresh) { lock (_lock) Welcome(); Send(StateJson()); }
    }
    /// <summary>Makes sure nothing falls silent when Windows plays into the mixer: there is a place to listen, and every app without its own input reaches it.</summary>
    void Welcome()
    {
        if (State.Buses[..5].All(b => b.Device == "")) { string real = Devices.Resolve("default", false); State.Buses[0].Device = real; State.Buses[0].DeviceLabel = Devices.Devices.Find(d => d.Id == real)?.Name ?? ""; }
        var s = State.Strips.Find(s => s.Source.Kind == SourceKind.Rest); if (s != null) { if (!s.Sends.AsSpan(0, 5).Contains(true)) s.Sends[0] = true; return; }
        s = State.Strips.Find(s => s.Source.Kind == SourceKind.None && s.Name is "Desktop" or "Everything else"); if (s == null) { if (State.Strips.Count >= MixerState.MaxStrips) return; State.Strips.Add(s = new StripState { Name = "Everything else", Color = 1 }); s.Sends[6] = true; }
        s.Source = new() { Kind = SourceKind.Rest, Label = "Everything else" }; s.Sends[0] = true; Engine.Apply(State); Devices.GuardFeedback(); _wake.Set();
    }
    string? NextFile()
    {
        string? f = null; lock (_lock) { var p = State.Player; if (p.Files.Count > 0 && (p.Index + 1 < p.Files.Count || p.Loop)) { p.Index = (p.Index + 1) % p.Files.Count; f = p.Files[p.Index]; } }
        if (f != null) { Touch(); Send(JsonSerializer.Serialize(new { t = "patch", path = "player.index", value = State.Player.Index }, StatePath.Json)); } return f;
    }
    void Touch() => _dirty = Environment.TickCount64;
    static string SceneName(string n) { n = n.Trim(); if (n.Equals(DefaultScene, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Default is built in. Save your mix under another name."); if (n == "" || n.Length > 60 || n.StartsWith('.') || n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new ArgumentException("Use a scene name without \\ / : * ? \" < > |"); return n; }

    public void Set(string path, JsonElement value, object? sender = null)
    {
        // Pad files are only set through the picker, so nothing else can point the app at arbitrary files.
        if (path.StartsWith("pads.", StringComparison.OrdinalIgnoreCase) && path.EndsWith(".file", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Use the file picker to change a pad.");
        if (path.StartsWith("player.files", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Use the file picker to add files.");
        if (path.Equals("settings.virtual", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Use the install and remove buttons for the virtual devices.");
        if (path.Equals("settings.dualSense", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Use the switch for the wireless DualSense.");
        if (path.Equals("settings.startWithWindows", StringComparison.OrdinalIgnoreCase)) { if (Autostart == null) throw new InvalidOperationException("Starting with Windows can only be changed in the desktop window."); Autostart(value.GetBoolean()); }
        object? v; lock (_lock) { v = StatePath.Set(State, path, value); if (Has("sends") || Has("reverb") || Has("delay") || Has("listen")) Devices.GuardFeedback(); }
        if (Has("settings.listen") && Engine.ListenBlocked) { State.Settings.Listen = -1; Devices.GuardFeedback(); Send(StateJson()); throw new InvalidOperationException("That mix contains a recording of the device you listen on, so hearing it there would feed back."); }
        if (Has("settings.moreMics")) { MoreMics(); if (State.Settings.MoreMics) { lock (_lock) Mics(); Virtual.Extend(); } Send(StateJson()); }
        if (path.StartsWith("settings.replay", StringComparison.OrdinalIgnoreCase)) Engine.Recorder.SetReplay(State.Settings.Replay, State.Settings.ReplayBus);
        Touch(); if (Has("source") || Has("device") || Has("sends") || Has("extraBuffer") || Has("moreMics")) _wake.Set();
        Send(JsonSerializer.Serialize(new { t = "patch", path, value = v }, StatePath.Json), sender);
        bool Has(string part) => path.Contains(part, StringComparison.OrdinalIgnoreCase);
    }
    public void Set(string path, object value) => Set(path, JsonSerializer.SerializeToElement(value, StatePath.Json));
    public object? Get(string path) { lock (_lock) return StatePath.Get(State, path); }

    public const string DefaultScene = "Default"; string? _before;
    /// <summary>The mix a new user starts with, wired to the devices this PC already uses. An app that had an input keeps it when that input is part of the default mix.</summary>
    SceneFile Fresh()
    {
        var d = MixerState.CreateDefault(); var was = new List<StripState>(State.Strips); if (was.Find(s => s.Source.Kind is SourceKind.Device or SourceKind.DualSense) is { } mic) d.Strips[0].Source = mic.Source;
        // An input that plays the same part keeps its id, and with it its shortcuts.
        foreach (var s in d.Strips)
            if ((was.Find(o => s.Source.Kind != SourceKind.None && o.Source.Kind == s.Source.Kind && o.Source.Id == s.Source.Id) ?? was.Find(o => o.Name == s.Name)) is { } old) { s.Id = old.Id; was.Remove(old); if (s.Source.Kind == SourceKind.None && old.Source.Kind == SourceKind.App) s.Source = old.Source; }
        for (int i = 0; i < d.Buses.Length; i++) (d.Buses[i].Device, d.Buses[i].DeviceLabel, d.Buses[i].Name) = (State.Buses[i].Device, State.Buses[i].DeviceLabel, State.Buses[i].Name);
        return new() { Strips = d.Strips, Buses = d.Buses, Fx = d.Fx, Layout = new() };
    }
    void UndoScene() { var b = _before ?? throw new InvalidOperationException("There is no earlier mix to go back to."); Use(JsonSerializer.Deserialize<SceneFile>(b, StatePath.Json)!, _sceneBefore); _before = null; }
    void Use(SceneFile s, string name) { lock (_lock) { (_sceneBefore, _scene) = (_scene, name); _mix++; _before = J(new { State.Strips, State.Buses, State.Fx, State.Settings.Layout }); if (s.Layout != null) State.Settings.Layout = s.Layout; var n = new MixerState { Strips = s.Strips, Buses = s.Buses, Fx = s.Fx, Pads = State.Pads, Player = State.Player, Bindings = State.Bindings, Settings = State.Settings }; n.Normalize(); /* How a device is played belongs to the device, not to the mix. */ for (int i = 0; i < n.Buses.Length; i++) if (n.Buses[i].Device == State.Buses[i].Device) (n.Buses[i].Exclusive, n.Buses[i].Rate) = (State.Buses[i].Exclusive, State.Buses[i].Rate); State = n; _removed.Clear(); Engine.Apply(n); Devices.GuardFeedback(); } }
    sealed class SceneFile { public List<StripState> Strips = []; public BusState[] Buses = []; public FxState Fx = new(); /* Missing in older scenes, which leave the desk as it is. */ public LayoutState? Layout; }
    public void LoadScene(string name)
    {
        if (name.Trim() == DefaultScene) { lock (_lock) Use(Fresh(), DefaultScene); return; }
        var f = Path.Combine(SceneDir, SceneName(name) + ".json"); if (!File.Exists(f)) throw new ArgumentException($"There is no scene called {name}.");
        Use(JsonSerializer.Deserialize<SceneFile>(File.ReadAllText(f), StatePath.Lenient)!, Listed(name.Trim()));
    }
    public void Record()
    {
        var r = Engine.Recorder; if (r.Active) { r.Stop(); Send(Msg("info", "Recording saved to " + r.LastPath)); return; }
        lock (_lock) { Engine.Record(RecordFolder, State.Buses.Select((b, i) => (i, b.Name)).Where(x => State.Settings.RecordBuses[x.i]), State.Settings.RecordStrips ? State.Strips.Select((s, i) => (i, s.Name)) : []); }
    }
    public void PlayPad(int i) { if (Engine.Soundboard.Playing(i)) Engine.Soundboard.Stop(i); else Engine.Soundboard.Play(i, State.Pads[i]); }
    /// <summary>Decoding takes a while, so nothing waits for it. The pad may have been given another sound meanwhile.</summary>
    void LoadPad(int i) { var p = State.Pads[i]; string f = p.File; if (f == "" || !File.Exists(f)) return; try { var clip = Soundboard.Decode(f); lock (_lock) if (State.Pads[i] == p && p.File == f) Engine.Soundboard.Clips[i] = clip; } catch { } }

    public void Dispose()
    {
        _stop = true; _wake.Set(); if (_loop.IsAlive) _loop.Join(3000); Bindings.Dispose();
        // Whatever is wrong with the disk, the virtual devices have to be unplugged properly.
        if (_dirty != 0) try { Save(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Pad.Dispose(); Virtual.Dispose(); Engine.Dispose();
    }
}
