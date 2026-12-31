using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using NAudio.CoreAudioApi;
namespace Tributary.Audio;

/// <param name="Route">Playback device this app is sent to, or "" for the Windows default.</param>
public sealed record AppInfo(string Id, string Name, bool Active, float Volume, bool Mute, string Route);

/// <summary>Windows' own sound settings: default devices, and each app's volume and output device.</summary>
public static unsafe partial class WindowsAudio
{
    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] class PolicyConfigCo { }
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig { void S0(); void S1(); void S2(); void S3(); void S4(); void S5(); void S6(); void S7(); void S8();
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, int effects, in PropKey key, in PropUInt value); [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role); }
    [StructLayout(LayoutKind.Sequential)] struct PropUInt { public ushort Type, A, B, C; public ulong Value, Pad; }
    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int WindowsCreateString(string s, int len, out IntPtr h);
    [LibraryImport("combase.dll")] private static partial int WindowsDeleteString(IntPtr h);
    [LibraryImport("combase.dll")] private static partial char* WindowsGetStringRawBuffer(IntPtr h, out uint len);
    [LibraryImport("combase.dll")] private static partial int RoGetActivationFactory(IntPtr cls, in Guid iid, out IntPtr factory);

    [GeneratedRegex(@"\((?:\d+- ?)?Tributary(?: (Mic|Cable) (\w+))?\)$")] private static partial Regex OwnName();
    /// <summary>The mix behind a device of ours: "B1" to "B3" for a microphone and "in" for the speakers. "" when it isn't ours.</summary>
    public static string OwnKey(string deviceName, bool input) => OwnName().Match(deviceName) is not { Success: true } m || m.Groups[1].Value == "Cable" ? "" : !input ? "in" : m.Groups[2].Success ? m.Groups[2].Value : "B1";

    public static List<(string Id, string Name, bool IsInput, bool Pad)> OwnEndpoints() => Native.Endpoints().FindAll(d => OwnKey(d.Name, d.IsInput) != "");
    /// <summary>0 dB, not "100%": the top of a Windows recording volume is +30 dB of boost.</summary>
    public static void UnityVolume(string id) { try { using var en = new MMDeviceEnumerator(); using var d = en.GetDevice(id); d.AudioEndpointVolume.MasterVolumeLevel = 0; d.AudioEndpointVolume.Mute = false; } catch (COMException) { } }
    /// <summary>Turns off Windows' "audio enhancements" for one device. On microphones they add automatic gain and noise removal, which would rewrite a finished mix.</summary>
    public static void NoEnhancements(string id)
    {
        var p = (IPolicyConfig)new PolicyConfigCo(); p.SetPropertyValue(id, 1, new PropKey { Set = new("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), Id = 5 }, new PropUInt { Type = 19, Value = 1 }); Marshal.ReleaseComObject(p);
    }
    /// <summary>Default device per (flow, role).</summary>
    public static Dictionary<(int, int), string> Defaults()
    {
        var r = new Dictionary<(int, int), string>(); using var en = new MMDeviceEnumerator();
        foreach (var f in new[] { DataFlow.Render, DataFlow.Capture }) foreach (var role in new[] { Role.Console, Role.Multimedia, Role.Communications })
            { string id = ""; try { if (en.HasDefaultAudioEndpoint(f, role)) { using var d = en.GetDefaultAudioEndpoint(f, role); id = d.ID; } } catch (COMException) { } r[((int)f, (int)role)] = id; }
        return r;
    }
    public static void SetDefault(string id, params ReadOnlySpan<int> roles)
    {
        var p = (IPolicyConfig)new PolicyConfigCo(); if (roles.Length == 0) roles = [0, 1];
        try { foreach (var r in roles) Native.Check(p.SetDefaultEndpoint(id, r), "Can't change the Windows default device"); } finally { Marshal.ReleaseComObject(p); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct ProcessEntry { public int Size; public uint Usage; public int Pid; public IntPtr Heap; public uint Module, Threads; public int Parent, Priority; public uint Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Exe; }
    [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr h, ref ProcessEntry e);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr h, ref ProcessEntry e);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    /// <summary>Every running process: its name without ".exe", and who started it.</summary>
    public static Dictionary<int, (string Name, int Parent)> Processes()
    {
        var r = new Dictionary<int, (string, int)>(); var h = CreateToolhelp32Snapshot(2, 0); if (h == -1) return r;
        try { var e = new ProcessEntry { Size = Marshal.SizeOf<ProcessEntry>() }; for (bool on = Process32FirstW(h, ref e); on; on = Process32NextW(h, ref e)) r[e.Pid] = (Path.GetFileNameWithoutExtension(e.Exe), e.Parent); } finally { CloseHandle(h); }
        return r;
    }
    /// <summary>Processes that have opened this output. With now, only the ones that are playing.</summary>
    public static HashSet<int> PlayingTo(string device, bool now = false)
    {
        var r = new HashSet<int>(); if (device == "") return r;
        try { using var en = new MMDeviceEnumerator(); using var d = en.GetDevice(device); var ss = d.AudioSessionManager.Sessions; for (int i = 0; i < ss.Count; i++) using (var s = ss[i]) if ((now ? s.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive : s.State != NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateExpired) && s.GetProcessID is > 0 and var pid) r.Add((int)pid); }
        catch (COMException) { /* The device was unplugged a moment ago. */ }
        return r;
    }

    static void EachSession(Action<AudioSessionControl, int, string> act)
    {
        using var en = new MMDeviceEnumerator(); int own = Environment.ProcessId;
        foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            using (d)
            {
                SessionCollection? ss; try { ss = d.AudioSessionManager.Sessions; } catch (COMException) { continue; } if (ss == null) continue;
                for (int i = 0; i < ss.Count; i++)
                    try { using var s = ss[i]; int pid = (int)s.GetProcessID; if (pid == 0 || pid == own) continue; using var p = Process.GetProcessById(pid); act(s, pid, p.ProcessName); } catch (Exception e) when (e is ArgumentException or COMException or InvalidOperationException) { }
            }
    }
    public static List<AppInfo> Apps()
    {
        var found = new Dictionary<string, AppInfo>(StringComparer.OrdinalIgnoreCase);
        try
        {
            EachSession((s, pid, name) =>
            {
                bool act = s.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive; if (found.TryGetValue(name, out var old) && (old.Active || !act)) return;
                string title = name; try { using var p = Process.GetProcessById(pid); var v = p.MainModule?.FileVersionInfo.FileDescription; if (!string.IsNullOrWhiteSpace(v)) title = v; } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException) { }
                found[name] = new(name, title, act, s.SimpleAudioVolume.Volume, s.SimpleAudioVolume.Mute, Route(pid));
            });
        }
        catch (COMException) { }
        return [.. found.Values.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)];
    }
    public static void SetApp(string name, float? volume, bool? mute) => EachSession((s, _, n) =>
    {
        if (!n.Equals(name, StringComparison.OrdinalIgnoreCase)) return; if (volume is { } v) s.SimpleAudioVolume.Volume = Math.Clamp(v, 0, 1); if (mute is { } m) s.SimpleAudioVolume.Mute = m;
    });

    // Windows keeps "App volume and device preferences" behind this interface. It has no public documentation, so a failure
    // here is reported and never treated as fatal.
    static IntPtr Factory()
    {
        const string cls = "Windows.Media.Internal.AudioPolicyConfig"; WindowsCreateString(cls, cls.Length, out var h);
        try { Guid now = new("ab3d4648-e242-459f-b02f-541c70306324"), old = new("2a59116d-6c4f-45e0-a74f-707e3fef9258"); return RoGetActivationFactory(h, now, out var f) >= 0 || RoGetActivationFactory(h, old, out f) >= 0 ? f : 0; }
        finally { WindowsDeleteString(h); }
    }
    const string Prefix = @"\\?\SWD#MMDEVAPI#", RenderSuffix = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";
    static string Route(int pid)
    {
        var f = Factory(); if (f == 0) return "";
        try
        {
            IntPtr h = 0; int hr = ((delegate* unmanaged<IntPtr, uint, int, int, IntPtr*, int>)(*(void***)f)[26])(f, (uint)pid, 0, 1, &h); if (hr < 0 || h == 0) return "";
            var s = new string(WindowsGetStringRawBuffer(h, out uint n), 0, (int)n); WindowsDeleteString(h); return s.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) && s.EndsWith(RenderSuffix, StringComparison.OrdinalIgnoreCase) ? s[Prefix.Length..^RenderSuffix.Length] : "";
        }
        finally { Marshal.Release(f); }
    }
    /// <summary>Sends an app to a playback device, or back to the Windows default when the id is empty.</summary>
    public static void SetRoute(string name, string deviceId)
    {
        var f = Factory(); if (f == 0) throw new InvalidOperationException("This version of Windows doesn't let Tributary move apps. Use App volume settings instead."); IntPtr h = 0; int done = 0, bad = 0;
        try
        {
            if (deviceId != "") { var s = Prefix + deviceId + RenderSuffix; WindowsCreateString(s, s.Length, out h); }
            foreach (var p in Process.GetProcessesByName(name))
                using (p) foreach (int role in stackalloc[] { 0, 1 }) { int hr = ((delegate* unmanaged<IntPtr, uint, int, int, IntPtr, int>)(*(void***)f)[25])(f, (uint)p.Id, 0, role, h); if (hr < 0) bad = hr; else done++; }
        }
        finally { if (h != 0) WindowsDeleteString(h); Marshal.Release(f); }
        if (done == 0) throw new InvalidOperationException(bad == 0 ? $"{name} is not running." : $"Windows would not move {name} (error 0x{bad:X8}).");
    }
}
