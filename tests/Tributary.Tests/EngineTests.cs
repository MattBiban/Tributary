using System.Text.Json;
using Tributary.Audio;
using Tributary.Dsp;
using Xunit;
namespace Tributary.Tests;

public class EngineTests
{
    sealed class Sink : IBusSink { public float Peak; public void Push(ReadOnlySpan<float> l, ReadOnlySpan<float> r) { Peak = 0; foreach (var x in l) Peak = MathF.Max(Peak, MathF.Abs(x)); } public bool Faulted => false; public string Error => ""; public long Underruns => 0; public float LatencyMs => 0; public void Dispose() { } }
    static JsonElement V(object o) => JsonSerializer.SerializeToElement(o, StatePath.Json);
    static (Engine e, MixerState s, Sink[] k) Make(int strips)
    {
        var s = new MixerState { Strips = [.. Enumerable.Range(0, strips).Select(_ => new StripState())] }; s.Normalize(); s.Fx.Sends = new bool[8]; var e = new Engine(s); var k = e.Buses.Select(_ => new Sink()).ToArray();
        for (int i = 0; i < 8; i++) e.Buses[i].Sink = k[i]; foreach (var x in e.Strips) x.Source = new ToneSource(false); return (e, s, k);
    }
    static void Go(Engine e, int n = 400) { for (int i = 0; i < n; i++) e.ProcessBlock(); }

    [Fact]
    public void TheDeskRemembersItsLayout()
    {
        var dir = Directory.CreateTempSubdirectory("tributary-test").FullName; using (var c = new Controller(dir))
        {
            string? X(object o) => c.Execute(V(o)); X(new { c = "moveMix", i = 0, by = 2 }); Assert.Equal([1, 2, 0, 3, 4, 5, 6, 7], c.State.Settings.Layout.MixOrder); X(new { c = "moveMix", i = 4, by = 1 }); X(new { c = "moveMix", i = 5, by = -1 }); X(new { c = "moveMix", i = 7, by = 9 }); Assert.Equal([1, 2, 0, 3, 4, 5, 6, 7], c.State.Settings.Layout.MixOrder);
            X(new { c = "set", path = "settings.zoom", value = 9 }); Assert.Equal(1.4f, c.State.Settings.Zoom); X(new { c = "sceneSave", name = "Turned" });
            X(new { c = "sceneLoad", name = "Default" }); Assert.Equal((0, 1.4f), (c.State.Settings.Layout.MixOrder[0], c.State.Settings.Zoom)); X(new { c = "sceneUndo" }); Assert.Equal(1, c.State.Settings.Layout.MixOrder[0]);
            X(new { c = "sceneLoad", name = "Default" }); X(new { c = "sceneLoad", name = "Turned" }); Assert.Equal(1, c.State.Settings.Layout.MixOrder[0]); c.State.Settings.Layout.MixOrder = [0, 0, 2, 3, 4, 5, 6, 7]; c.State.Normalize(); Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7], c.State.Settings.Layout.MixOrder);
        }
        Directory.Delete(dir, true);
    }

    [Fact]
    public void TheSceneViewRemembersItsStrips()
    {
        var dir = Directory.CreateTempSubdirectory("tributary-test").FullName; using (var c = new Controller(dir))
        {
            string? X(object o) => c.Execute(V(o)); var s = () => (c.State.Strips[1].Lane, c.State.Buses[0].Folded, c.State.Settings.Layout.Knobs);
            X(new { c = "set", path = "strips.1.lane", value = 9999 }); X(new { c = "set", path = "buses.0.folded", value = true }); X(new { c = "set", path = "settings.layout.knobs", value = 0 }); Assert.Equal((600f, true, 0f), s()); X(new { c = "sceneSave", name = "Wide" });
            X(new { c = "sceneLoad", name = "Default" }); Assert.Equal((0f, false, -1f), s()); X(new { c = "sceneUndo" }); Assert.Equal((600f, true, 0f), s()); X(new { c = "sceneLoad", name = "Default" }); X(new { c = "sceneLoad", name = "Wide" }); Assert.Equal((600f, true, 0f), s());
        }
        Directory.Delete(dir, true);
    }

    [Fact]
    public async Task TheChosenViewIsServedAndSurvivesARestart()
    {
        var dir = Directory.CreateTempSubdirectory("tributary-test").FullName; var ui = Path.Combine(dir, "ui"); Directory.CreateDirectory(Path.Combine(ui, "scene")); File.WriteAllText(Path.Combine(ui, "index.html"), "stream"); File.WriteAllText(Path.Combine(ui, "scene", "index.html"), "scene");
        using var http = new HttpClient(); string? X(Controller c, object o) => c.Execute(V(o));
        using (var c = new Controller(dir)) using (var s = new Server(c, ui, 47930, "t"))
        {
            Assert.Equal("scene", await http.GetStringAsync(s.Url)); X(c, new { c = "set", path = "settings.view", value = "stream" }); Assert.Equal("stream", await http.GetStringAsync(s.Url));
            X(c, new { c = "sceneLoad", name = "Default" }); Assert.Equal(ViewKind.Stream, c.State.Settings.View); X(c, new { c = "set", path = "settings.view", value = "sideways" }); Assert.True(Enum.IsDefined(c.State.Settings.View)); X(c, new { c = "set", path = "settings.view", value = "stream" }); c.Save();
        }
        using (var c = new Controller(dir)) Assert.Equal(ViewKind.Stream, c.State.Settings.View); Directory.Delete(dir, true);
    }

    [Fact] public void RoutesOnlyWhereSent() { var (e, s, k) = Make(1); s.Strips[0].Sends[0] = s.Strips[0].Sends[6] = true; Go(e); Assert.Equal(.1f, k[0].Peak, 3); Assert.Equal(.1f, k[6].Peak, 3); Assert.Equal(0, k[1].Peak); }
    [Fact] public void MuteIsSilence() { var (e, s, k) = Make(1); s.Strips[0].Sends[0] = true; s.Strips[0].Mute = true; Go(e); Assert.Equal(0, k[0].Peak); }
    [Fact] public void SoloNeverChangesWhatOthersHear() { var (e, s, k) = Make(2); foreach (var x in s.Strips) x.Sends[0] = x.Sends[5] = true; s.Strips[0].Solo = true; Go(e); Assert.Equal(.1f, k[0].Peak, 3); Assert.Equal(.2f, k[5].Peak, 3); }
    [Fact] public void DuckingFollowsItsKey() { var (e, s, k) = Make(2); s.Strips[1].Sends[0] = true; s.Strips[1].Duck = new() { On = true, Key = s.Strips[0].Id, Depth = 20, Threshold = -30 }; Go(e, 2000); Assert.Equal(.01f, k[0].Peak, 3); s.Strips[0].Mute = true; Go(e, 3000); Assert.Equal(.1f, k[0].Peak, 3); }
    [Fact]
    public void ListeningReplacesOnlyWhatA1Hears()
    {
        var (e, s, k) = Make(2); s.Strips[0].Sends[0] = true; s.Strips[1].Sends[6] = true; s.Strips[1].Gain = 6; Go(e); Assert.Equal(.1f, k[0].Peak, 3); Assert.Equal(.2f, k[6].Peak, 2);
        s.Settings.Listen = 6; Go(e); Assert.Equal(.2f, k[0].Peak, 2); Assert.Equal(.2f, k[6].Peak, 2); s.Settings.Listen = -1; Go(e); Assert.Equal(.1f, k[0].Peak, 3);
    }
    [Fact] public void InputLimiterHoldsItsCeiling() { var (e, s, k) = Make(1); s.Strips[0].Sends[0] = true; s.Strips[0].Trim = 20; s.Strips[0].Limit = new() { On = true, Ceiling = -12 }; Go(e); Assert.InRange(k[0].Peak, .2f, .2513f); s.Strips[0].Limit.On = false; s.Strips[0].Trim = 0; Go(e); Assert.Equal(.1f, k[0].Peak, 3); }
    [Fact]
    public void OurDeviceEnumeratorAndNAudiosCanLiveSideBySide()
    {
        var ours = Native.NewEnumerator(); using (new NAudio.CoreAudioApi.MMDeviceEnumerator()) { Assert.NotNull(Native.NewEnumerator()); } GC.KeepAlive(ours);
    }
    [Fact]
    public void NewShortcutsAndGuards()
    {
        var dir = Directory.CreateTempSubdirectory("tributary-test").FullName; using (var c = new Controller(dir))
        {
            c.Bindings.Fire(new() { Action = "step", Target = "buses.0.gain", Amount = -3 }, true, 0); Assert.Equal(-3, c.State.Buses[0].Gain); c.Bindings.Fire(new() { Action = "listen", Target = "6" }, true, 0); Assert.Equal(6, c.State.Settings.Listen); c.Bindings.Fire(new() { Action = "listen", Target = "6" }, true, 0); Assert.Equal(-1, c.State.Settings.Listen);
            c.Bindings.Fire(new() { Action = "toggle", Target = "strips.0.sends.3" }, true, 0); Assert.True(c.State.Strips[0].Sends[3]);
            foreach (var o in new object[] { new { c = "set", path = "player.files.0", value = "C:\\x" }, new { c = "set", path = "settings.virtual", value = true }, new { c = "set", path = "settings.dualSense", value = true }, new { c = "dualSense", on = true }, new { c = "set", path = "settings.startWithWindows", value = true }, new { c = "import" } }) Assert.Contains("error", c.Execute(V(o))); Assert.False(c.State.Settings.DualSense); Assert.False(c.Hub.Pad.Wanted); // It needs the driver behind Tributary's own devices.
            var file = Path.Combine(dir, "out.json"); c.PickFile = _ => [file]; Assert.DoesNotContain("error", c.Execute(V(new { c = "export" })) ?? ""); c.Execute(V(new { c = "set", path = "buses.0.gain", value = 5 })); Assert.DoesNotContain("error", c.Execute(V(new { c = "import" })) ?? ""); Assert.Equal(-3, c.State.Buses[0].Gain); Assert.Equal(-3, c.Engine.Buses[0].State.Gain);
            File.WriteAllText(file, "{\"hello\":1}"); Assert.Contains("error", c.Execute(V(new { c = "import" }))); Assert.Equal(-3, c.State.Buses[0].Gain);
        }
        Directory.Delete(dir, true);
    }
    [Fact]
    public void ShortcutsAndRecordingsFollowTheirInput()
    {
        var dir = Directory.CreateTempSubdirectory("tributary-test").FullName; using (var c = new Controller(dir))
        {
            var mic = c.State.Strips[2].Id; c.Execute(V(new { c = "bindAdd", trigger = "key:F13", action = "toggle", target = "strips.2.mute", label = "x" })); var b = c.State.Bindings[0]; Assert.Equal($"strips.#{mic}.mute", b.Target);
            c.Execute(V(new { c = "removeStrip", id = c.State.Strips[0].Id })); c.Bindings.Fire(b, true, 0); Assert.Equal(mic, c.State.Strips[1].Id); Assert.True(c.State.Strips[1].Mute); Assert.False(c.State.Strips[2].Mute);
            c.State.Settings.RecordFolder = dir; c.State.Settings.RecordStrips = true; c.Record(); var rt = c.Engine.Strips[1]; Assert.Equal(1, rt.Track); c.Execute(V(new { c = "moveStrip", id = mic, by = -1 })); Assert.Same(rt, c.Engine.Strips[0]); Assert.Equal(1, rt.Track);
            c.Execute(V(new { c = "addStrip" })); Assert.Equal(-1, c.Engine.Strips[^1].Track); Go(c.Engine, 20); c.Record();
            c.Execute(V(new { c = "removeStrip", id = mic })); c.Bindings.Fire(b, true, 0); Assert.DoesNotContain(c.State.Strips, s => s.Mute);
        }
        // Older files name inputs by position.
        var old = new MixerState { Strips = [new(), new()], Bindings = [new() { Target = "strips.1.gain" }, new() { Target = "strips.9.gain" }, new() { Target = "buses.1.gain" }] }; old.Normalize(); Assert.Equal([$"strips.#{old.Strips[1].Id}.gain", "strips.9.gain", "buses.1.gain"], old.Bindings.Select(b => b.Target));
        Directory.Delete(dir, true);
    }
    [Fact]
    public void OwnVoicePresetsComeFromTheSettingsFolder()
    {
        var dir = Directory.CreateTempSubdirectory("tributary-test").FullName; JsonElement Presets() { using var c = new Controller(dir); return JsonDocument.Parse(c.StateJson()).RootElement.GetProperty("presets").Clone(); }
        Assert.Empty(Presets().EnumerateObject()); Directory.CreateDirectory(Path.Combine(dir, "presets"));
        File.WriteAllText(Path.Combine(dir, "presets", "My mic.json"), "{\"trim\":-6,\"eq.bands.0.on\":true}"); File.WriteAllText(Path.Combine(dir, "presets", "Broken.json"), "{oops"); File.WriteAllText(Path.Combine(dir, "presets", "List.json"), "[1]");
        var p = Assert.Single(Presets().EnumerateObject()); Assert.Equal("My mic", p.Name); Assert.Equal(-6, p.Value.GetProperty("trim").GetInt32()); Assert.True(p.Value.GetProperty("eq.bands.0.on").GetBoolean());
        Directory.Delete(dir, true);
    }
    [Fact]
    public void AScenePlaysTheWayTheDeviceIsSetUp()
    {
        var dir = Directory.CreateTempSubdirectory("tributary-test").FullName; using (var c = new Controller(dir))
        {
            void X(object o) { var r = c.Execute(V(o)); Assert.DoesNotContain("error", r ?? ""); }
            bool Direct() => c.State.Buses[0].Exclusive && c.Engine.Buses[0].State.Exclusive;
            c.Set("buses.0.device", "spk"); X(new { c = "sceneSave", name = "Old" }); c.Set("buses.0.exclusive", true); X(new { c = "sceneSave", name = "New" });
            // Saved before the switch was on, or before it existed.
            X(new { c = "sceneLoad", name = "Old" }); Assert.True(Direct()); X(new { c = "sceneUndo" }); Assert.True(Direct()); X(new { c = "sceneLoad", name = "Default" }); Assert.True(Direct());
            // And one that was saved with it does not switch it on again.
            c.Set("buses.0.exclusive", false); X(new { c = "sceneLoad", name = "New" }); Assert.False(Direct());
            // A scene that changes the device brings the setting that goes with it, and undoing takes it back.
            c.Set("buses.0.device", "tv"); X(new { c = "sceneLoad", name = "New" }); Assert.True(Direct()); X(new { c = "sceneUndo" }); Assert.False(Direct()); Assert.Equal("tv", c.State.Buses[0].Device);
            // The same goes for the rate, and only rates that exist get in.
            c.Set("buses.0.rate", 96000); X(new { c = "sceneLoad", name = "Default" }); Assert.Equal(96000, c.State.Buses[0].Rate); X(new { c = "sceneLoad", name = "Old" }); Assert.Equal(48000, c.State.Buses[0].Rate);
            foreach (var (ask, get) in new[] { (44100, 44100), (50000, 48000), (-1, 44100), (999999, 192000) }) { c.Set("buses.0.rate", ask); Assert.Equal(get, c.State.Buses[0].Rate); }
            c.State.Buses[0].Rate = 12345; c.State.Normalize(); Assert.Equal(44100, c.State.Buses[0].Rate);
        }
        Directory.Delete(dir, true);
    }
    [Fact]
    public void TheDefaultSceneResetsTheMixAndCanBeUndone()
    {
        var dir = Directory.CreateTempSubdirectory("tributary-test").FullName; using (var c = new Controller(dir))
        {
            var mic = c.State.Strips[0].Id; c.State.Strips[0].Source = new() { Kind = SourceKind.Device, Id = "headset", Label = "Headset" }; c.Set("strips.0.gain", -20); c.Set("strips.0.tone.bass", 9); c.Set("buses.0.device", "spk"); c.Set("buses.0.gain", -9); c.Set("fx.reverb.size", .1); c.Execute(V(new { c = "removeStrip", id = c.State.Strips[3].Id })); c.Execute(V(new { c = "addStrip", name = "Mine" })); var mine = c.State.Strips.Select(s => s.Id).ToArray();
            Assert.Null(c.Execute(V(new { c = "sceneLoad", name = "Default" }))); var s = c.State; Assert.Equal(["Mic", "Everything else", "Game", "Music", "Chat", "Soundboard"], s.Strips.Select(x => x.Name)); Assert.Equal((0f, 0f, "headset", mic), (s.Strips[0].Gain, s.Strips[0].Tone.Bass, s.Strips[0].Source.Id, s.Strips[0].Id)); Assert.Equal((0f, "spk"), (s.Buses[0].Gain, s.Buses[0].Device)); Assert.Equal(.6f, s.Fx.Reverb.Size); Assert.Equal(6, s.Strips.Select(x => x.Id).Distinct().Count());
            Assert.Null(c.Execute(V(new { c = "sceneUndo" }))); s = c.State; Assert.Equal(mine, s.Strips.Select(x => x.Id)); Assert.Equal((-20f, 9f, -9f, .1f), (s.Strips[0].Gain, s.Strips[0].Tone.Bass, s.Buses[0].Gain, s.Fx.Reverb.Size)); Assert.Equal(mine, c.Engine.Strips.Select(x => x.State.Id)); Assert.Contains("error", c.Execute(V(new { c = "sceneUndo" })));
            Assert.Contains("built in", c.Execute(V(new { c = "sceneSave", name = "default" }))); Assert.Contains("built in", c.Execute(V(new { c = "sceneDelete", name = "Default" })));
        }
        Directory.Delete(dir, true);
    }
    [Fact]
    public void EffectSendsCanBeBeforeOrAfterTheFader()
    {
        float Echo(bool post, bool mute) { var (e, s, k) = Make(1); s.Fx.Sends[0] = true; s.Fx.Delay = new() { Time = 20, Level = 0, Tone = 1 }; var x = s.Strips[0]; x.Gain = -60; x.Mute = mute; x.Delay = 1; x.DelayPost = post; Go(e, 1500); return k[0].Peak; }
        Assert.InRange(Echo(true, false), 0, 1e-9f); Assert.True(Echo(false, false) > .01f); Assert.InRange(Echo(false, true), 0, 1e-9f);
    }
    [Fact]
    public void RemovedInputsComeBackWhereTheyWere()
    {
        var dir = Directory.CreateTempSubdirectory("tributary-test").FullName; using (var c = new Controller(dir))
        {
            var was = c.State.Strips.Select(s => s.Id).ToArray(); c.Set("strips.2.gain", -7); c.Set("strips.2.sends.3", true);
            c.Execute(V(new { c = "removeStrip", id = was[2] })); c.Execute(V(new { c = "removeStrip", id = was[0] })); Assert.Equal(was.Length - 2, c.State.Strips.Count); Assert.Null(c.Execute(V(new { c = "removeStrip", id = "nothing" })));
            c.Execute(V(new { c = "restoreStrip" })); c.Execute(V(new { c = "restoreStrip" })); Assert.Equal(was, c.State.Strips.Select(s => s.Id)); Assert.Equal(was, c.Engine.Strips.Select(s => s.State.Id)); Assert.Equal(-7, c.State.Strips[2].Gain); Assert.True(c.State.Strips[2].Sends[3]);
            Assert.Contains("error", c.Execute(V(new { c = "restoreStrip" })));
            // Undo after a scene change would bring back an input the scene doesn't have.
            c.Execute(V(new { c = "sceneSave", name = "x" })); c.Execute(V(new { c = "removeStrip", id = was[1] })); c.Execute(V(new { c = "sceneLoad", name = "x" })); Assert.Contains("error", c.Execute(V(new { c = "restoreStrip" })));
            while (c.State.Strips.Count > 0) c.Execute(V(new { c = "removeStrip", id = c.State.Strips[0].Id })); Go(c.Engine); c.Execute(V(new { c = "restoreStrip" })); Assert.Single(c.State.Strips);
        }
        Directory.Delete(dir, true);
    }
    [Fact] public void BlockedSendIsSilent() { var (e, s, k) = Make(1); s.Strips[0].Sends[0] = true; e.Strips[0].BlockedSends = 1; Go(e); Assert.Equal(0, k[0].Peak); }
    [Fact]
    public void ProcessingNeverAllocatesAndIsFast()
    {
        var (e, s, _) = Make(16);
        foreach (var x in s.Strips) { x.Denoise.On = x.Hpf.On = x.Gate.On = x.Comp.On = x.Deess.On = x.Eq.On = x.Duck.On = true; x.Duck.Key = s.Strips[0].Id; x.Tone = new() { Bass = 3, Mid = -2, Treble = 4 }; x.Depth = .5f; x.NoCentre = true; x.Pitch = 3; x.Drive = .5f; x.Limit.On = true; x.Reverb = x.Delay = .5f; Array.Fill(x.Sends, true); foreach (var b in x.Eq.Bands) b.Gain = 3; x.Denoise.Kind = DenoiseKind.Light; }
        s.Strips[0].Denoise.Kind = DenoiseKind.Best; s.Strips[1].Denoise.Kind = DenoiseKind.Quick; e.Prepare(); while (e.Strips[0].Voice?.Idle != true || e.Strips[1].Voice?.Idle != true) Thread.Sleep(5); Assert.Null(e.Strips[2].Voice); s.Strips[0].Enhance.On = true;
        foreach (var b in s.Buses) { b.Eq.On = b.Comp.On = true; b.DelayMs = 100; foreach (var x in b.Eq.Bands) x.Gain = 2; }
        s.Settings.Listen = 6; Go(e, 3000); long a = GC.GetAllocatedBytesForCurrentThread(); Go(e, 2000); Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - a); Assert.True(e.CpuLoad < .6, $"load {e.CpuLoad:P0}");
    }
    [Fact]
    public void EnhanceVoiceBringsItsOwnNoiseRemoval()
    {
        var (e, s, _) = Make(5); var x = s.Strips; foreach (var i in new[] { 0, 1, 2 }) x[i].Enhance.On = true;
        x[1].Denoise.On = true; x[1].Denoise.Kind = DenoiseKind.Light; x[2].Denoise.Kind = DenoiseKind.Quick; x[3].Denoise.On = true; x[3].Denoise.Kind = DenoiseKind.Light;
        e.Prepare(); Assert.Null(e.Strips[3].Voice); Assert.Null(e.Strips[4].Voice); for (int i = 0; i < 100; i++) { while (e.Strips.Any(z => z.Voice?.Idle == false)) Thread.Sleep(1); Go(e, 1); }
        // Best holds a voice back for 65 ms, Quick for 25 ms. Who chose Light wants little delay, and gets Quick.
        Assert.Equal(65, e.Strips[0].CleanMs, .01); Assert.Equal(25, e.Strips[1].CleanMs, .01); Assert.Equal(25, e.Strips[2].CleanMs, .01); Assert.InRange(e.Strips[3].CleanMs, 10, 11); Assert.Equal(0, e.Strips[4].CleanMs);
        // A microphone that a network looks after comes as it is, without Windows cleaning it first.
        Assert.Equal([true, true, true, false, false], x.Select(z => z.WantsRaw)); x[0].Denoise.Raw = false; Assert.False(x[0].WantsRaw);
    }
    [Fact]
    public void FeedbackLoopsAreBlocked()
    {
        bool[] T(params int[] on) { var b = new bool[3]; foreach (var i in on) b[i] = true; return b; }
        Assert.Equal([1], DeviceManager.LoopMasks(["X"], [T(0)], ["X", "Y", ""]).masks); Assert.Equal([0], DeviceManager.LoopMasks(["X"], [T(1)], ["X", "Y", ""]).masks);
        Assert.Equal([0, 1], DeviceManager.LoopMasks(["X", "Y"], [T(1), T(0)], ["X", "Y", ""]).masks); Assert.Equal([0], DeviceManager.LoopMasks([""], [T(0, 1, 2)], ["X", "Y", ""]).masks);
        // Reverb and echo come back on every mix that has their returns on, so they can close a loop as well.
        Assert.Equal([DeviceManager.EffectsBit], DeviceManager.LoopMasks(["X"], [T()], ["X", "Y", ""], [true], T(0)).masks); Assert.Equal([0], DeviceManager.LoopMasks(["X"], [T()], ["X", "Y", ""], [true], T(1)).masks); Assert.Equal([0], DeviceManager.LoopMasks([""], [T()], ["X", "Y", ""], [true], T(0)).masks);
        Assert.Equal([0, 1], DeviceManager.LoopMasks(["X", "Y"], [T(), T(0)], ["X", "Y", ""], [true, false], T(1)).masks);
        // So can listening in on a mix that never reaches a device itself.
        Assert.True(DeviceManager.LoopMasks(["X"], [T(2)], ["X", "Y", ""], [false], T(), 2).listen); Assert.True(DeviceManager.LoopMasks(["X"], [T()], ["X", "Y", ""], [true], T(2), 2).listen); Assert.False(DeviceManager.LoopMasks(["X"], [T(1)], ["X", "Y", ""], [false], T(), 2).listen); Assert.False(DeviceManager.LoopMasks(["X"], [T(2)], ["Y", "X", ""], [false], T(), 2).listen);
    }
    [Fact]
    public void ListeningInNeverClosesALoop()
    {
        var dir = Directory.CreateTempSubdirectory("tributary-test").FullName; using (var c = new Controller(dir))
        {
            c.Devices.Devices = [new("spk", "Speakers", false, false)]; c.State.Buses[0].Device = "spk"; c.State.Strips[2].Source = new() { Kind = SourceKind.Loopback, Id = "spk" }; c.Set("strips.2.sends.6", true); c.Set("strips.2.sends.0", true); Assert.Equal(1, c.Engine.Strips[2].BlockedSends);
            Assert.Contains("feed back", c.Execute(V(new { c = "set", path = "settings.listen", value = 6 }))); Assert.Equal(-1, c.State.Settings.Listen); Assert.False(c.Engine.ListenBlocked); Assert.Null(c.Execute(V(new { c = "set", path = "settings.listen", value = 7 }))); Assert.Equal(7, c.State.Settings.Listen);
            c.Set("strips.2.reverb", .8); Assert.Equal(1 | DeviceManager.EffectsBit, c.Engine.Strips[2].BlockedSends); c.Set("fx.sends.0", false); c.Set("settings.listen", -1); Assert.Equal(1, c.Engine.Strips[2].BlockedSends);
        }
        Directory.Delete(dir, true);
    }
    [Fact]
    public void WindowsVolumeOnlyChangesWhatAppsPlay() { var (e, s, k) = Make(2); s.Strips[0].Sends[0] = s.Strips[1].Sends[1] = true; e.Strips[0].FromApps = true; e.WindowsGain = .5f; Go(e); Assert.Equal(.05f, k[0].Peak, 3); Assert.Equal(.1f, k[1].Peak, 3); e.WindowsGain = 0; Go(e); Assert.Equal(0, k[0].Peak); }
    [Fact]
    public void ADeletedInputNeverGetsAStream()
    {
        var (e, s, _) = Make(2); var gone = e.Strips[0]; s.Strips.RemoveAt(0); e.Apply(s); Assert.Null(gone.Source); Assert.False(e.Attach(gone, new ToneSource(false))); Assert.Null(gone.Source); Assert.True(e.Attach(e.Strips[0], new ToneSource(true)));
    }
    [Fact]
    public void DamagedSettingsComeBackFromTheCopy()
    {
        var dir = Directory.CreateTempSubdirectory("tributary-test").FullName; var file = Path.Combine(dir, "state.json"); using (var c = new Controller(dir)) { c.Set("strips.0.gain", -7); c.Save(); c.Save(); }
        // What a power cut in the middle of a write leaves behind.
        File.WriteAllText(file, ""); using (var c = new Controller(dir)) Assert.Equal(-7, c.State.Strips[0].Gain); Assert.True(File.Exists(file + ".bad"));
        using (var c = new Controller(dir)) c.Save(); using (var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)) { var t = new Thread(() => { Thread.Sleep(300); held.Dispose(); }); t.Start(); using var c = new Controller(dir); Assert.Equal(-7, c.State.Strips[0].Gain); t.Join(); }
        Directory.Delete(dir, true);
    }
    [Fact]
    public void AnInterruptedRecordingStillPlays()
    {
        var dir = Directory.CreateTempSubdirectory("tributary-test").FullName; var (e, s, _) = Make(1); s.Strips[0].Sends[0] = true; e.Record(dir, [(0, "A")], []); for (int i = 0; i < 80; i++) { Go(e, 20); Thread.Sleep(50); }
        // Copied while it is still being written: the same as what a crash leaves behind.
        var copy = Path.Combine(dir, "copy.wav"); using (var from = new FileStream(Directory.GetFiles(dir, "Bus*.wav", SearchOption.AllDirectories)[0], FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var to = File.Create(copy)) from.CopyTo(to);
        using (var w = new NAudio.Wave.WaveFileReader(copy)) Assert.InRange(w.TotalTime.TotalSeconds, 2, 5); e.Recorder.Stop(); Directory.Delete(dir, true);
    }
    [Fact]
    public void SettingsAreClampedAndChecked()
    {
        var s = MixerState.CreateDefault(); Assert.Equal(12f, StatePath.Set(s, "strips.0.gain", V(999))); Assert.Equal(-60f, StatePath.Set(s, "strips.0.sendGain.2", V(-500))); Assert.Equal(BandType.Notch, StatePath.Set(s, "buses.1.eq.bands.3.type", V("notch")));
        Assert.Throws<ArgumentException>(() => StatePath.Set(s, "strips.99.gain", V(1))); Assert.Throws<ArgumentException>(() => StatePath.Set(s, "strips.0.nope", V(1))); Assert.Throws<ArgumentException>(() => StatePath.Set(s, "strips.0.eq", V(1)));
    }
    [Fact]
    public void DamagedFilesAreRepaired()
    {
        var s = JsonSerializer.Deserialize<MixerState>("{\"strips\":[{\"gain\":400,\"sends\":[true],\"eq\":null},null],\"buses\":[],\"fx\":null}", StatePath.Json)!; s.Normalize();
        Assert.Single(s.Strips); Assert.Equal(12, s.Strips[0].Gain); Assert.Equal(8, s.Strips[0].Sends.Length); Assert.Equal(6, s.Strips[0].Eq.Bands.Length); Assert.Equal(8, s.Buses.Length); new Engine(s).ProcessBlock();
    }
    [Fact]
    public void ScenesHotkeysAndPersistence()
    {
        var dir = Directory.CreateTempSubdirectory("tributary-test").FullName;
        using (var c = new Controller(dir))
        {
            void X(object o) { var r = c.Execute(V(o)); Assert.DoesNotContain("error", r ?? ""); }
            X(new { c = "set", path = "strips.0.gain", value = -12 }); X(new { c = "sceneSave", name = "Quiet" }); X(new { c = "set", path = "strips.0.gain", value = 3 }); X(new { c = "sceneLoad", name = "Quiet" }); Assert.Equal(-12, c.State.Strips[0].Gain); Assert.Equal(-12, c.Engine.Strips[0].State.Gain);
            c.Bindings.Fire(new() { Action = "toggle", Target = "strips.0.mute" }, true, 0); Assert.True(c.State.Strips[0].Mute); c.Bindings.Fire(new() { Action = "hold", Target = "strips.0.mute" }, true, 0); Assert.False(c.State.Strips[0].Mute); c.Bindings.Fire(new() { Action = "value", Target = "strips.0.gain" }, true, 127); Assert.Equal(12, c.State.Strips[0].Gain);
            Assert.Contains("error", c.Execute(V(new { c = "sceneSave", name = "..\\evil" }))); Assert.Contains("error", c.Execute(V(new { c = "set", path = "pads.0.file", value = "C:\\x" })));
        }
        using (var c = new Controller(dir)) Assert.Equal(12, c.State.Strips[0].Gain); Directory.Delete(dir, true);
    }
    [Fact] public void KeyParsing() { Assert.Equal((77, 3), Bindings.ParseKey("Ctrl+Alt+KeyM")); Assert.Equal((124, 0), Bindings.ParseKey("F13")); Assert.Null(Bindings.ParseKey("Ctrl")); Assert.Null(Bindings.ParseKey("Bogus")); }
    [Fact]
    public void AShortcutIsTheKeyThatWasPressed()
    {
        // The browser names a key by its place on a US keyboard. On a German one, Z and Y have changed places.
        int German(int scan) => scan switch { 0x15 => 'Z', 0x2C => 'Y', _ => 0 }; Assert.Equal((90, 1), Bindings.ParseKey("Ctrl+KeyY", German)); Assert.Equal((89, 0), Bindings.ParseKey("KeyZ", German)); Assert.Equal((77, 0), Bindings.ParseKey("KeyM", German)); Assert.Equal((112, 0), Bindings.ParseKey("F1", German));
        foreach (var (name, vk) in new[] { ("NumpadEnter", 13), ("NumLock", 144), ("MediaPlayPause", 179), ("MediaTrackNext", 176) }) Assert.Equal((vk, 0), Bindings.ParseKey(name));
        var dir = Directory.CreateTempSubdirectory("tributary-test").FullName;
        using (var c = new Controller(dir))
        {
            string? Bind(string t) => c.Execute(V(new { c = "bindAdd", trigger = t, action = "toggle", target = "strips.0.mute", label = "x" }));
            Assert.Contains("error", Bind("key:Ctrl+LaunchApp9")); Assert.Empty(c.State.Bindings); Assert.Null(Bind("key:Ctrl+KeyM")); Assert.Null(Bind("cc:1:7")); Assert.Equal(2, c.State.Bindings.Count);
        }
        Directory.Delete(dir, true);
    }
    [Fact]
    public void TheNameOfTheSceneFollowsTheMix()
    {
        var dir = Directory.CreateTempSubdirectory("tributary-test").FullName;
        using (var c = new Controller(dir))
        {
            void X(object o) => Assert.DoesNotContain("error", c.Execute(V(o)) ?? ""); (string, int) Now() { var s = V(JsonDocument.Parse(c.StateJson()).RootElement); return (s.GetProperty("scene").GetString()!, s.GetProperty("mix").GetInt32()); }
            Assert.Equal(("", 0), Now()); X(new { c = "sceneSave", name = " Call " }); Assert.Equal(("Call", 0), Now()); X(new { c = "sceneSave", name = "Stream" }); Assert.Equal(("Stream", 0), Now());
            // By a shortcut, so not from the window.
            c.Bindings.Fire(new BindingState { Action = "scene", Target = "Call" }, true, 0); Assert.Equal(("Call", 1), Now()); X(new { c = "sceneUndo" }); Assert.Equal(("Stream", 2), Now());
            Assert.Contains("error", c.Execute(V(new { c = "sceneLoad", name = "Nothing" }))); Assert.Equal(("Stream", 2), Now()); X(new { c = "sceneDelete", name = "Call" }); Assert.Equal(("Stream", 2), Now()); X(new { c = "sceneDelete", name = "Stream" }); Assert.Equal(("", 2), Now());
            X(new { c = "sceneLoad", name = "Default" }); Assert.Equal(("Default", 3), Now());
        }
        Directory.Delete(dir, true);
    }
    [Fact]
    public void SetupFindsTheMicrophone()
    {
        var dir = Directory.CreateTempSubdirectory("tributary-test").FullName;
        using (var c = new Controller(dir))
        {
            void X(string mic) => Assert.DoesNotContain("error", c.Execute(V(new { c = "setup", listen = "", mic, everything = false })) ?? ""); var s = c.State.Strips; string[] Kinds() => [.. c.State.Strips.Select(x => $"{x.Source.Kind} {x.Source.Id}".Trim())];
            // Whatever comes first stays what it is.
            c.Execute(V(new { c = "moveStrip", id = s[0].Id, by = 2 })); var was = Kinds(); X("one"); Assert.Equal("Mic", s[2].Name); was[2] = "Device one"; Assert.Equal(was, Kinds()); X("two"); was[2] = "Device two"; Assert.Equal(was, Kinds()); X(""); Assert.Equal(was, Kinds());
            // Without one, a new input for others to hear.
            c.Execute(V(new { c = "removeStrip", id = s[2].Id })); int n = c.State.Strips.Count; X("three"); Assert.Equal(n + 1, c.State.Strips.Count); var mic = c.State.Strips[^1]; Assert.Equal((SourceKind.Device, "three", false, true, 0), (mic.Source.Kind, mic.Source.Id, mic.Sends[0], mic.Sends[5], mic.Color)); Assert.Equal(n + 1, c.Engine.Strips.Length);
        }
        Directory.Delete(dir, true);
    }
    [Fact]
    public void AFullDiskNeverStopsTheGoodbye()
    {
        // A folder where the new file should go: as good as a full disk or a file that is held open.
        var dir = Directory.CreateTempSubdirectory("tributary-test").FullName; Directory.CreateDirectory(Path.Combine(dir, "state.json.tmp")); var c = new Controller(dir); c.Hub.Start(0);
        c.Set("strips.0.gain", -7); Assert.ThrowsAny<Exception>(c.Save); c.Dispose(); Assert.False(c.Hub.Running); Directory.Delete(dir, true);
    }
    [Fact]
    public void TheSameTroubleIsToldOnce()
    {
        var dir = Directory.CreateTempSubdirectory("tributary-test").FullName; Directory.CreateDirectory(Path.Combine(dir, "state.json.tmp")); int told = 0;
        using (var c = new Controller(dir)) { c.State.Strips.RemoveAll(s => s.Source.Kind == SourceKind.Rest); c.Engine.Apply(c.State); c.Broadcast += (m, _) => { if (m.Contains("\"error\"") && m.StartsWith("{\"t\":\"error\"")) Interlocked.Increment(ref told); }; c.Start(); c.Set("strips.0.gain", -7); Thread.Sleep(3500); Assert.Equal(1, told); }
        Directory.Delete(dir, true);
    }
    [Fact]
    public void AnOutputThatIsGoneSaysSo()
    {
        // Straight to a device that was unplugged a moment ago. The other outputs have to open all the same.
        var (e, _, _) = Make(1); using var r = new RenderStream(e, $"{{0.0.0.00000000}}.{{{Guid.NewGuid()}}}", true, 48000); Assert.True(r.Faulted); Assert.NotEqual("", r.Error);
    }
    [Fact]
    public void NothingIsCapturedForAnInputThatIsGone() { var r = new RestStream(); r.Dispose(); r.Track(new HashSet<int> { Environment.ProcessId }, true); Assert.Equal(0, r.LatencyMs); r.Dispose(); }
    [Fact]
    public void AReplayStartsWithTheOldestSound()
    {
        var dir = Directory.CreateTempSubdirectory("tributary-test").FullName; using var rec = new Recorder(); rec.SetReplay(true, 0); int at = 0; bool stop = false; var l = new float[Engine.Block];
        void Push() { Array.Fill(l, ++at * 1e-5f); rec.PushBus(0, l, l); } for (int i = 0; i < 25000; i++) Push();
        // The mixer goes on while the file is written.
        var t = new Thread(() => { while (!Volatile.Read(ref stop)) { Push(); Thread.SpinWait(20000); } }); t.Start(); Thread.Sleep(20); var f = rec.SaveReplay(dir); Volatile.Write(ref stop, true); t.Join();
        using (var w = new NAudio.Wave.WaveFileReader(f)) { Assert.InRange(w.TotalTime.TotalSeconds, 59, 60); float last = 0; for (float[] x; (x = w.ReadNextSampleFrame()) != null; last = x[0]) Assert.True(x[0] >= last, $"{x[0]} after {last}"); }
        Directory.Delete(dir, true);
    }
    [Fact]
    public void AVeryLongNameStillRecords()
    {
        var dir = Directory.CreateTempSubdirectory("tributary-test").FullName; var (e, _, _) = Make(1); e.Record(dir, [(0, "A"), (1, new string('x', 900))], []); Assert.True(e.Recorder.Active); e.Recorder.Stop(); Assert.Equal(2, Directory.GetFiles(dir, "*.wav", SearchOption.AllDirectories).Length); Directory.Delete(dir, true);
    }
    [Fact]
    public void RecordingAndReplayAreValidWav()
    {
        var dir = Directory.CreateTempSubdirectory("tributary-test").FullName; var (e, s, _) = Make(1); s.Strips[0].Sends[0] = true; e.Recorder.SetReplay(true, 0); e.Record(dir, [(0, "A/B")], [(0, "Mic")]);
        for (int i = 0; i < 400; i++) { e.ProcessBlock(); if (i % 40 == 0) Thread.Sleep(5); } e.Recorder.Stop(); var f = Directory.GetFiles(dir, "*.wav", SearchOption.AllDirectories); Assert.Equal(2, f.Length); Assert.Equal(0, e.Recorder.Dropped);
        foreach (var x in f.Append(e.Recorder.SaveReplay(dir))) { using var w = new NAudio.Wave.WaveFileReader(x); Assert.Equal(48000, w.SampleCount); Assert.Equal(24, w.WaveFormat.BitsPerSample); var fr = new float[2]; float p = 0; while ((fr = w.ReadNextSampleFrame()) != null) p = MathF.Max(p, MathF.Abs(fr[0])); Assert.Equal(.1f, p, 2); }
        Assert.Equal(48000 * 2, Soundboard.Decode(f[0]).Length); Directory.Delete(dir, true);
    }
}
