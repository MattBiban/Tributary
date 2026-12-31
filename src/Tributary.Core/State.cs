using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
namespace Tributary;

[AttributeUsage(AttributeTargets.Field)]
public class RangeAttribute(double min, double max) : Attribute { public double Min => min; public double Max => max; }

/// <summary>Rest is every app without an input of its own. Cable only exists to read settings from the first version.</summary>
public enum SourceKind { None, Device, Loopback, App, Soundboard, Tone, Noise, Cable, Player, Rest, /* The microphone of a DualSense, over the cable or Bluetooth. */ DualSense }
/// <summary>The two ways to show the mixer: strips on a desk, or streams between sounds and listeners.</summary>
public enum ViewKind { Scene, Stream }
public enum BandType { Bell, LowShelf, HighShelf, LowPass, HighPass, Notch }

public sealed class SourceState { public SourceKind Kind; public string Id = ""; public string Label = ""; }
/// <summary>Best and Quick know a voice from everything else, and hold it back for about 70 and 30 ms. Light only takes out steady noise, within 11 ms and with hardly any work.</summary>
public enum DenoiseKind { Best, Quick, Light }
public sealed class DenoiseState
{
    public bool On; public DenoiseKind Kind; [Range(0, 1)] public float Amount = .7f; /* Take the microphone before Windows and its driver clean it. */ public bool Raw = true;
}
/// <summary>Makes a microphone sound like one in a studio: without noise and echo, with an even tone and level. Noise removal says how much noise goes, if it is on.</summary>
public sealed class EnhanceState { public bool On; [Range(0, 1)] public float Amount = 1; }
public sealed class HpfState { public bool On; [Range(20, 500)] public float Freq = 80; }
public sealed class GateState
{
    public bool On; [Range(-80, 0)] public float Threshold = -45; [Range(-80, 0)] public float Range = -40;
    [Range(.1, 100)] public float Attack = 2; [Range(0, 1000)] public float Hold = 120; [Range(5, 2000)] public float Release = 180;
}
public sealed class CompState
{
    public bool On; [Range(-60, 0)] public float Threshold = -20; [Range(1, 20)] public float Ratio = 3; [Range(0, 24)] public float Knee = 6;
    [Range(.1, 200)] public float Attack = 8; [Range(5, 2000)] public float Release = 140; [Range(0, 24)] public float Makeup = 3; [Range(0, 1)] public float Mix = 1;
}
public sealed class DeessState { public bool On; [Range(2000, 12000)] public float Freq = 6000; [Range(-60, 0)] public float Threshold = -30; [Range(0, 24)] public float Amount = 8; }
public sealed class BandState
{
    public bool On = true; public BandType Type; [Range(20, 20000)] public float Freq = 1000; [Range(-24, 24)] public float Gain; [Range(.1, 18)] public float Q = 1;
}
public sealed class EqState
{
    public bool On; public BandState[] Bands = Defaults();
    public static BandState[] Defaults() => [
        new() { Type = BandType.LowShelf, Freq = 90, Q = .7f }, new() { Freq = 250 }, new() { Freq = 800 },
        new() { Freq = 2500 }, new() { Freq = 6000 }, new() { Type = BandType.HighShelf, Freq = 11000, Q = .7f }];
}
/// <summary>Holds an input under a level, before its fader.</summary>
public sealed class LimitState { public bool On; [Range(-30, 0)] public float Ceiling = -6; }
/// <summary>The three knobs on every input. Separate from the six-band equaliser, so neither changes the other.</summary>
public sealed class ToneState { [Range(-12, 12)] public float Bass; [Range(-12, 12)] public float Mid; [Range(-12, 12)] public float Treble; }
public sealed class DuckState
{
    public bool On; public string Key = ""; [Range(-60, 0)] public float Threshold = -35; [Range(0, 40)] public float Depth = 12;
    [Range(1, 500)] public float Attack = 25; [Range(20, 4000)] public float Release = 450;
}
public sealed class StripState
{
    public string Id = Guid.NewGuid().ToString("N")[..8]; public string Name = "Input"; /* Which of the interface's eight channel icons to show. */ [Range(0, 7)] public int Color;
    public SourceState Source = new();
    [Range(-24, 36)] public float Trim; [Range(-1, 1)] public float Pan; [Range(0, 2)] public float Width = 1; public bool Mono;
    /* Front is -1, rear is 1. */ [Range(-1, 1)] public float Depth; /* Mute centre. */ public bool NoCentre; public ToneState Tone = new();
    public bool Mute; public bool Solo; [Range(-60, 12)] public float Gain;
    [Range(-12, 12)] public float Pitch; [Range(0, 1)] public float Drive;
    public DenoiseState Denoise = new(); public EnhanceState Enhance = new(); public HpfState Hpf = new(); public GateState Gate = new(); public CompState Comp = new();
    public DeessState Deess = new(); public EqState Eq = new(); public LimitState Limit = new(); public DuckState Duck = new();
    [Range(0, 1)] public float Reverb; [Range(0, 1)] public float Delay; /* Whether the effect follows the fader. */ public bool ReverbPost = true; public bool DelayPost = true;
    public bool[] Sends = new bool[MixerState.BusCount]; [Range(-60, 12)] public float[] SendGain = new float[MixerState.BusCount];
    /// <summary>One network takes the noise out for both. Whether it is needed, whether it may look ahead, and how much noise goes.</summary>
    internal bool Network => Enhance.On || Denoise is { On: true, Kind: not DenoiseKind.Light }; internal bool Best => Denoise.Kind == DenoiseKind.Best; internal float Quiet => Denoise.On ? Denoise.Amount : Enhance.Amount;
    /// <summary>What was cleaned once, badly, can't be cleaned well again. So the microphone comes untouched, but only while a network looks after it.</summary>
    internal bool WantsRaw => Network && Denoise.Raw;
    /* How wide its strip is in the Scene view, 0 for the standard width, and whether it is folded to a slim column. */ [Range(0, 600)] public float Lane; public bool Folded;
}
/// <summary>Takes only the rates that sound devices use. Anything else becomes the nearest one.</summary>
[AttributeUsage(AttributeTargets.Field)] public sealed class SampleRateAttribute() : RangeAttribute(44100, 192000);
public sealed class BusState
{
    public string Name = ""; public string Device = ""; public string DeviceLabel = "";
    [Range(-60, 12)] public float Gain; public bool Mute; public bool Mono; [Range(0, 500)] public float DelayMs;
    public EqState Eq = new(); public CompState Comp = new() { Ratio = 2, Makeup = 0 };
    public bool Limiter = true; [Range(-12, 0)] public float Ceiling = -1;
    /// <summary>Plays straight to the device, past Windows' own effects. No other app can use it meanwhile.</summary>
    public bool Exclusive;
    /// <summary>What the device runs at while it is played directly, in samples a second. Otherwise Windows decides.</summary>
    [SampleRate] public int Rate = Engine.Rate;
    /* As for inputs. */ [Range(0, 600)] public float Lane; public bool Folded;
}
/// <summary>How the mixer is laid out. Mixes keep their names; MixOrder only says where each one stands.</summary>
public sealed class LayoutState
{
    public int[] MixOrder = [0, 1, 2, 3, 4, 5, 6, 7];
    /* Scene view only. Height of the controls above the faders in pixels: -1 is automatic, 0 hides them. */ [Range(-1, 1000)] public float Knobs = -1;
    /* Height of its detail panel, 0 is automatic. */ [Range(0, 1400)] public float Panel;
    /// <summary>A mixes stay left of B mixes, and every mix appears once.</summary>
    public void Normalize() { if (MixOrder is not { Length: 8 } o || !o[..5].Order().SequenceEqual(Enumerable.Range(0, 5)) || !o[5..].Order().SequenceEqual(Enumerable.Range(5, 3))) MixOrder = [0, 1, 2, 3, 4, 5, 6, 7]; }
}
public sealed class ReverbState { [Range(0, 1)] public float Size = .6f; [Range(0, 1)] public float Damp = .4f; [Range(0, 120)] public float PreDelay = 15; [Range(-60, 12)] public float Level = -6; }
public sealed class DelayState { [Range(20, 1500)] public float Time = 320; [Range(0, .92)] public float Feedback = .35f; [Range(0, 1)] public float Tone = .5f; public bool PingPong = true; [Range(-60, 12)] public float Level = -6; }
public sealed class FxState { public ReverbState Reverb = new(); public DelayState Delay = new(); public bool[] Sends = [true, false, false, false, false, true, true, false]; }
public sealed class PadState { public string Name = ""; public string File = ""; [Range(-60, 12)] public float Gain; public bool Loop; }
/// <summary>Files are only added through the file picker, like soundboard pads.</summary>
public sealed class PlayerState { public List<string> Files = []; public int Index; public bool Loop; }
/// <summary>Trigger is "key:Ctrl+Alt+M", "cc:channel:number" or "note:channel:number".</summary>
public sealed class BindingState { public string Id = Guid.NewGuid().ToString("N")[..8]; public string Trigger = ""; public string Action = "toggle"; public string Target = ""; public string Label = ""; [Range(-24, 24)] public float Amount; }
public sealed class SettingsState
{
    /// <summary>Holds more sound back, for devices that crackle with the shortest delay.</summary>
    public bool ExtraBuffer; public bool CloseToTray = true; public bool Midi = true; public bool Replay; [Range(0, 7)] public int ReplayBus;
    public bool[] RecordBuses = [true, false, false, false, false, false, false, false]; public bool RecordStrips; public bool SetupDone;
    public string RecordFolder = ""; /* Look on GitHub once a day whether there is a newer Tributary. */ public bool Updates = true;
    /// <summary>Mix heard on A1 instead of its own, or -1. Never survives a restart.</summary>
    [Range(-1, 7)] public int Listen = -1;
    public bool StartWithWindows; public bool VolumeKeys; [Range(0, 7)] public int VolumeBus;
    /// <summary>Whether the virtual speakers and microphone should be plugged in while Tributary runs, and whether B2 and B3 get a microphone too.</summary>
    public bool Virtual; public bool MoreMics;
    /// <summary>Whether a wireless DualSense is hidden from other programs and shown to them as a wired one, which is what makes its microphone usable.</summary>
    public bool DualSense;
    /// <summary>The real devices Windows used last. "Windows default" in the mixer means these while Windows itself is set to Tributary.</summary>
    public string LastOutput = ""; public string LastInput = ""; /* The ones Windows uses for calls. */ public string CallOutput = ""; public string CallInput = "";
    /// <summary>Whether Windows was set to play into, or record from, Tributary when its device was last seen. Windows may pick any new device by itself, so this is what tells a choice from an accident.</summary>
    public bool PlayHere; public bool RecordHere; /* The same for calls. */ public bool CallPlayHere; public bool CallRecordHere;
    /// <summary>Only read, from the first version's settings.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Cables;
    /// <summary>The black look, off means white, and how large everything is drawn.</summary>
    public bool Dark = true; [Range(.7, 1.4)] public float Zoom = 1; public ViewKind View; public LayoutState Layout = new();
}

public sealed class MixerState
{
    public const int BusCount = 8, MaxStrips = 16, PadCount = 16;
    public static readonly string[] BusTags = ["A1", "A2", "A3", "A4", "A5", "B1", "B2", "B3"];
    public int Version = 1;
    public List<StripState> Strips = []; public BusState[] Buses = []; public FxState Fx = new();
    public PadState[] Pads = []; public PlayerState Player = new(); public List<BindingState> Bindings = []; public SettingsState Settings = new();

    /// <summary>The rates an output can be set to.</summary>
    public static readonly int[] Rates = [44100, 48000, 88200, 96000, 176400, 192000];
    public static MixerState CreateDefault()
    {
        StripState S(string n, int c, SourceKind k, params int[] sends)
        { var s = new StripState { Name = n, Color = c, Source = { Kind = k, Label = k == SourceKind.Soundboard ? "Soundboard" : k == SourceKind.Rest ? "Everything else" : "" } }; foreach (var i in sends) s.Sends[i] = true; return s; }
        var m = new MixerState { Strips = [S("Mic", 0, SourceKind.None, 5, 6), S("Everything else", 1, SourceKind.Rest, 0, 6), S("Game", 2, SourceKind.None, 0, 6),
            S("Music", 3, SourceKind.None, 0, 6), S("Chat", 4, SourceKind.None, 0, 6), S("Soundboard", 5, SourceKind.Soundboard, 0, 5, 6)] };
        m.Strips[0].Hpf.On = true;
        m.Normalize(); return m;
    }

    /// <summary>Repairs anything a hand-edited or older file could get wrong, so the engine can trust its shape.</summary>
    public void Normalize()
    {
        string[] names = ["Headphones", "Speakers", "Out 3", "Out 4", "Out 5", "Chat mic", "Stream", "Aux"];
        Strips ??= []; Bindings ??= []; Fx ??= new(); Settings ??= new(); Player ??= new(); Player.Files ??= []; Player.Files.RemoveAll(f => f is null); Player.Index = Math.Clamp(Player.Index, 0, Math.Max(0, Player.Files.Count - 1));
        if (Strips.Count > MaxStrips) Strips.RemoveRange(MaxStrips, Strips.Count - MaxStrips);
        Strips.RemoveAll(s => s is null); Bindings.RemoveAll(b => b is null);
        Buses = Fit(Buses, BusCount, i => new BusState { Name = names[i] });
        Pads = Fit(Pads, PadCount, _ => new PadState());
        Fx.Sends = Fit(Fx.Sends, BusCount); Settings.RecordBuses = Fit(Settings.RecordBuses, BusCount);
        FillNulls(Settings); Settings.Layout.Normalize(); var ids = new HashSet<string>(); bool rest = false; if (Settings.Cables) { Settings.Virtual = true; Settings.Cables = false; }
        foreach (var s in Strips)
        {
            if (string.IsNullOrEmpty(s.Id) || !ids.Add(s.Id)) ids.Add(s.Id = Guid.NewGuid().ToString("N")[..8]);
            s.Sends = Fit(s.Sends, BusCount); s.SendGain = Fit(s.SendGain, BusCount);
            FillNulls(s); s.Eq.Bands = Fit(s.Eq.Bands, 6, i => EqState.Defaults()[i]);
            // Cable A was where Windows sent everything. The other cables only existed to split apps, which now happens directly.
            if (s.Source.Kind == SourceKind.Cable) s.Source = s.Source.Id == "A" && !rest ? new() { Kind = SourceKind.Rest, Label = "Everything else" } : new(); rest |= s.Source.Kind == SourceKind.Rest;
        }
        // Shortcuts name an input by its id, so deleting or moving another input never changes what they control.
        foreach (var b in Bindings) { FillNulls(b); b.Target = StatePath.ById(this, b.Target); }
        foreach (var b in Buses) { FillNulls(b); if (b.Device.StartsWith("cable:")) (b.Device, b.DeviceLabel) = b.Device == "cable:B1" ? ("mic:B1", "Microphone (Tributary)") : ("", ""); b.Eq.Bands = Fit(b.Eq.Bands, 6, i => EqState.Defaults()[i]); }
        FillNulls(Fx); foreach (var p in Pads) FillNulls(p);
        StatePath.ClampAll(this);
    }
    static void FillNulls(object o)
    {
        foreach (var f in o.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            if (f.GetValue(o) is null) f.SetValue(o, f.FieldType == typeof(string) ? "" : Activator.CreateInstance(f.FieldType));
    }
    static T[] Fit<T>(T[]? a, int n, Func<int, T>? make = null)
    {
        var r = new T[n];
        for (int i = 0; i < n; i++) r[i] = a != null && i < a.Length && a[i] is not null ? a[i] : make != null ? make(i) : default!;
        return r;
    }
}

public static class StatePath
{
    public static readonly JsonSerializerOptions Json = new() { IncludeFields = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true, Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };
    /// <summary>For files. A word this version doesn't know becomes that setting's first choice, instead of making the whole file unreadable.</summary>
    public static readonly JsonSerializerOptions Lenient = new() { IncludeFields = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true, Converters = { new AnyWords() } };
    sealed class AnyWords : JsonConverterFactory
    {
        public override bool CanConvert(Type t) => t.IsEnum;
        public override JsonConverter CreateConverter(Type t, JsonSerializerOptions o) => (JsonConverter)Activator.CreateInstance(typeof(AnyWord<>).MakeGenericType(t))!;
    }
    sealed class AnyWord<T> : JsonConverter<T> where T : struct, Enum
    {
        public override T Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) { if (r.TokenType == JsonTokenType.String) return Enum.TryParse<T>(r.GetString(), true, out var v) && Enum.IsDefined(v) ? v : default; r.Skip(); return default; }
        public override void Write(Utf8JsonWriter w, T v, JsonSerializerOptions o) => w.WriteStringValue(JsonNamingPolicy.CamelCase.ConvertName(v.ToString()));
    }

    /// <summary>"strips.2.mute" to "strips.#id.mute". Anything else stays as it is.</summary>
    public static string ById(MixerState s, string path) { var p = path.Split('.'); if (p.Length < 3 || p[0] != "strips" || !int.TryParse(p[1], out int i) || i < 0 || i >= s.Strips.Count) return path; p[1] = "#" + s.Strips[i].Id; return string.Join('.', p); }
    /// <summary>The way back, to the input's present place. Throws when that input is gone.</summary>
    public static string ByIndex(MixerState s, string path)
    {
        if (!path.StartsWith("strips.#")) return path; var p = path.Split('.'); int i = s.Strips.FindIndex(x => x.Id == p[1][1..]); if (i < 0) throw new ArgumentException("That input was deleted."); p[1] = i.ToString(); return string.Join('.', p);
    }

    static (object owner, FieldInfo? field, IList? list, int index, RangeAttribute? range) Resolve(object root, string path)
    {
        object cur = root; var parts = path.Split('.'); RangeAttribute? inherited = null;
        for (int i = 0; ; i++)
        {
            bool last = i == parts.Length - 1;
            if (cur is IList l)
            {
                if (!int.TryParse(parts[i], out int ix) || ix < 0 || ix >= l.Count) throw new ArgumentException($"No such item: {path}");
                if (last) return (cur, null, l, ix, inherited);
                cur = l[ix]!;
            }
            else
            {
                var f = cur.GetType().GetField(parts[i], BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase) ?? throw new ArgumentException($"No such setting: {path}");
                inherited = f.GetCustomAttribute<RangeAttribute>();
                if (last) return (cur, f, null, 0, inherited);
                cur = f.GetValue(cur) ?? throw new ArgumentException($"No such setting: {path}");
            }
        }
    }
    public static object? Get(object root, string path) { var r = Resolve(root, path); return r.list != null ? r.list[r.index] : r.field!.GetValue(r.owner); }
    public static RangeAttribute? RangeOf(object root, string path) => Resolve(root, path).range;

    /// <summary>Sets one leaf value, clamped to its declared range. Returns the value actually stored.</summary>
    public static object? Set(object root, string path, JsonElement value)
    {
        var r = Resolve(root, path);
        var type = r.list != null ? r.list[r.index]!.GetType() : r.field!.FieldType;
        if (type != typeof(string) && !type.IsPrimitive && !type.IsEnum) throw new ArgumentException($"Not a single setting: {path}");
        object v = value.Deserialize(type, Json) ?? throw new ArgumentException("Missing value");
        if (v is string s && s.Length > 1000) v = s[..1000];
        v = Clamp(v, r.range);
        if (r.list != null) r.list[r.index] = v; else r.field!.SetValue(r.owner, v);
        return v;
    }
    static object Clamp(object v, RangeAttribute? r) => (v, r) switch
    {
        (float f, null) => float.IsFinite(f) ? f : 0f,
        (float f, _) => float.IsFinite(f) ? Math.Clamp(f, (float)r!.Min, (float)r.Max) : (float)Math.Clamp(0, r!.Min, r.Max),
        (int i, SampleRateAttribute) => MixerState.Rates.MinBy(x => Math.Abs(x - i)),
        (int i, not null) => Math.Clamp(i, (int)r.Min, (int)r.Max),
        _ => v
    };
    public static void ClampAll(object? o)
    {
        if (o is null or string || o.GetType().IsPrimitive || o.GetType().IsEnum) return;
        if (o is IList list) { foreach (var x in list) ClampAll(x); return; }
        foreach (var f in o.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            var v = f.GetValue(o); var range = f.GetCustomAttribute<RangeAttribute>();
            if (v is float or int) f.SetValue(o, Clamp(v, range));
            else if (v is float[] a) { for (int i = 0; i < a.Length; i++) a[i] = (float)Clamp(a[i], range); }
            else ClampAll(v);
        }
    }
}
