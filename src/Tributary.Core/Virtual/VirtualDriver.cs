using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Win32;
using Tributary.Audio;
namespace Tributary.Virtual;

/// <summary>
/// Installs, connects and removes the signed usbip-win2 driver that plugs our virtual devices into Windows.
/// The release is pinned: anything that doesn't match the checksum is never run.
/// <para>
/// That driver runs in the kernel, and the known faults in this release all sit in moments of change: unplugging while audio
/// flows, unplugging a device that is still being set up, and plugging in while the driver is reconnecting by itself. So the
/// devices are plugged in once, one at a time, and unplugged once, in silence. Nothing here retries quickly.
/// </para>
/// </summary>
public sealed class VirtualDriver(VirtualHub hub, string dataDir) : IDisposable
{
    public const string Version = "0.9.8.1", Url = $"https://github.com/vadimgrn/usbip-win2/releases/download/v.{Version}/USBip-{Version}-x64.exe", Sha256 = "38CAD6D4432B52D5BB9409D9AD03B72FDFFC4ADA4CD3A48FBECA1A2752A8518A";
    /// <summary>off, busy, ready or error.</summary>
    public volatile string Phase = "off"; public volatile string Message = "";
    /// <summary>Whether Windows should use our speakers (false) or microphone (true) as its default. Asked right after plugging in.</summary>
    /// <summary>Whether the user wants Windows to use Tributary, and the real device to go back to. Both by input and Windows role.</summary>
    public Func<bool, int, bool> Chosen = (_, _) => false; public Func<bool, int, string> Real = (_, _) => "";
    /// <summary>Connected, and not about to be unplugged.</summary>
    public bool Steady => Phase == "ready" && hub.Up && !_end.IsSet;
    public Action? Changed; readonly object _gate = new(); readonly ManualResetEventSlim _end = new(); volatile bool _on, _busy, _dropped; int _tries; DateTime _tick, _lost, _calm;
    const string Task = "USBip Detach All On Reboot Or Shutdown"; const int CalmSeconds = 60, StartSeconds = 90;
    string Marker => Path.Combine(dataDir, "cable-driver-installed-by-tributary.txt" /* The first version called them cables. */);
    public bool Owned => File.Exists(Marker);
    string TaskMarker => Path.Combine(dataDir, "cable-driver-task-off.txt");
    /// <summary>The driver's setup adds a scheduled task that cuts every connection at shutdown. It can run late, just after the next start. Its author has since removed it.</summary>
    public bool TaskOff => File.Exists(TaskMarker);
    /// <summary>Exists while our devices are plugged in. Finding it at start-up means the last run ended without unplugging them.</summary>
    string LinkedMarker => Path.Combine(dataDir, "cables-connected.txt");

    public static (string exe, string uninstall)? Find()
    {
        using var root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"); if (root == null) return null;
        foreach (var n in root.GetSubKeyNames())
        {
            using var k = root.OpenSubKey(n); if (k?.GetValue("DisplayName") is not string d || !d.StartsWith("USBip", StringComparison.OrdinalIgnoreCase) || k.GetValue("InstallLocation") is not string dir) continue;
            var exe = Path.Combine(dir, "usbip.exe"); if (File.Exists(exe)) return (exe, (k.GetValue("UninstallString") as string ?? "").Trim('"'));
        }
        return null;
    }
    public bool Installed => Find() != null;
    void Say(string phase, string message) { Phase = phase; Message = message; Changed?.Invoke(); }

    void Work(Action a) => new Thread(() =>
    {
        lock (_gate)
        {
            _busy = true;
            try { a(); } catch (Win32Exception e) when (e.NativeErrorCode == 1223) { Say(Installed ? "ready" : "off", "Cancelled at the Windows prompt. Nothing was changed."); }
            catch (OperationCanceledException) { _tries = 1; Say("error", "The virtual devices connect again in a minute."); }
            catch (Exception e) { Say("error", e.Message); }
            finally { _busy = false; Changed?.Invoke(); }
        }
    }) { IsBackground = true, Name = "Device driver" }.Start();

    /// <summary>Plugs the devices in at start-up, when the user has them switched on.</summary>
    public void Enable() { if (_on) return; _on = true; if (Installed) Work(() => Connect(false)); }

    public void Install() { if (_dropped && Installed) throw new InvalidOperationException("The virtual devices lost their connection. Restart Windows to get them back."); if (_busy) throw new InvalidOperationException("The virtual devices are already being set up."); Work(() => { _on = true; if (!Installed) Setup(); Connect(true); }); }

    /// <summary>Plugs in what was just switched on. Switching off waits for the next start, because unplugging is the risky moment.</summary>
    public void Extend() { if (_on && !_busy && !_dropped && !_end.IsSet && Installed && hub.Running && hub.AnyUp && !hub.Up) Work(() => Connect(false)); }

    void Setup()
    {
        Say("busy", "Downloading the driver…"); var dir = Path.Combine(dataDir, "driver"); Directory.CreateDirectory(dir); var file = Path.Combine(dir, $"USBip-{Version}-x64.exe");
        if (!File.Exists(file) || !Matches(file)) { using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) }; using (var o = File.Create(file)) http.GetStreamAsync(Url).GetAwaiter().GetResult().CopyTo(o); }
        // Holding the file open without write sharing means nothing can swap it between the check and the launch.
        using var hold = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (Convert.ToHexString(SHA256.HashData(hold)) != Sha256) { hold.Dispose(); File.Delete(file); throw new InvalidOperationException("The downloaded driver doesn't match its known checksum, so it was not run. Try again later."); }
        Say("busy", "Installing. Accept the Windows prompt; USB devices may disconnect for a moment.");
        int code = Elevated(file, $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /TYPE=compact /MERGETASKS=\"!desktopicon\" /LOG=\"{Path.Combine(dir, "install.log")}\"");
        if (code != 0 || !Installed) throw new InvalidOperationException($"The driver setup ended with code {code}. Its log is in {dir}."); File.WriteAllText(Marker, Version);
        try { StopTask(); } catch (Exception e) when (e is Win32Exception or InvalidOperationException) { /* Optional. Without it, the virtual devices wait a little longer after Windows starts. */ }
    }
    void StopTask()
    {
        Say("busy", "One more Windows prompt. It switches off a driver task that can cut the virtual devices off while Windows starts.");
        int code = Elevated(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), $"/Change /TN \"{Task}\" /Disable"); if (code != 0) throw new InvalidOperationException($"Windows could not switch that task off (code {code})."); File.WriteAllText(TaskMarker, Version);
    }
    /// <summary>For a driver that was installed before Tributary knew about the task.</summary>
    public void Protect() { if (_busy) throw new InvalidOperationException("The virtual devices are still being set up."); Work(() => { StopTask(); Say(hub.Up ? "ready" : Phase, ""); }); }
    static bool Matches(string f) { using var s = File.OpenRead(f); return Convert.ToHexString(SHA256.HashData(s)) == Sha256; }
    static int Elevated(string exe, string args) { using var p = Process.Start(new ProcessStartInfo(exe, args) { Verb = "runas", UseShellExecute = true })!; p.WaitForExit(); return p.ExitCode; }

    /// <summary>Waits. Gives up when Tributary or Windows is closing.</summary>
    void Pause(int ms) { if (_end.Wait(ms)) throw new OperationCanceledException(); }
    static double SecondsSinceStart()
    {
        var ages = new List<double>(); int session = Process.GetCurrentProcess().SessionId;
        // With Fast Startup the tick count carries on from the last session, so the desktop's own age counts too.
        foreach (var p in Process.GetProcessesByName("explorer")) using (p) try { if (p.SessionId == session) ages.Add((DateTime.Now - p.StartTime).TotalSeconds); } catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
        return SinceStart(Environment.TickCount64 / 1000.0, ages);
    }
    /// <summary>The oldest Explorer is the desktop. Younger ones are only windows, and come and go all day.</summary>
    public static double SinceStart(double up, IReadOnlyCollection<double> explorers) => explorers.Count == 0 ? up : Math.Min(up, explorers.Max());

    void Connect(bool first)
    {
        var d = Find() ?? throw new InvalidOperationException("The driver is not installed."); if (hub.Up) { Say("ready", ""); return; }
        double wait = TaskOff ? 0 : StartSeconds - SecondsSinceStart(); if (wait > 0) { Say("busy", "Windows has just started. The virtual devices connect in a moment."); Pause((int)(wait * 1000)); }
        Say("busy", "Connecting the virtual devices…"); bool leftOver = !hub.AnyUp && File.Exists(LinkedMarker) && File.GetLastWriteTime(LinkedMarker) > DateTime.Now.AddMilliseconds(-Environment.TickCount64); hub.Start(); var before = WindowsAudio.Defaults(); string trouble = "";
        // After a crash the driver reconnects by itself, first after 30 seconds. Plugging in a second set on top is what must not happen.
        if (leftOver) for (int i = 0; i < 90 && !hub.Up; i++) Pause(500);
        foreach (var p in hub.Ports)
        {
            if (p.Connected || !p.Wanted) continue; Pause(0);
            if (Vhci.Plugged()?.Any(x => x.BusId == p.Usb.BusId && x.Service == hub.TcpPort.ToString()) == true && !p.Connected) { _dropped = true; throw new InvalidOperationException("Windows still holds the virtual devices from before. Restart Windows to get them back."); }
            // Low-latency mode avoids the receive path behind usbip-win2 issue 209 (blue screen in 0.9.8.1).
            File.WriteAllText(LinkedMarker, Version); var (code, text) = Run(d.exe, $"--tcp-port {hub.TcpPort} attach --remote 127.0.0.1 --bus-id {p.Usb.BusId} --once --receive-mode low-latency --terse"); if (code != 0) { trouble = text.Trim(); continue; }
            for (int i = 0; i < 100 && !(p.Connected && p.Usb.Configured); i++) Pause(50); Pause(150);
        }
        if (!hub.Up) { _tries++; _calm = DateTime.UtcNow.AddSeconds(CalmSeconds); throw new InvalidOperationException("Some virtual devices did not connect. " + (first ? "Restart Windows, then open Tributary again. " : "") + trouble); }
        _tries = 0; Settle(before, first); Say("ready", "");
    }
    /// <summary>
    /// Waits for Windows to list our devices, then makes them pass audio unchanged. Windows may switch to a device it has never
    /// seen before, or forget one it has, so this also puts the defaults to what the user chose.
    /// </summary>
    void Settle(Dictionary<(int flow, int role), string> before, bool first)
    {
        for (int i = 0; i < 60 && WindowsAudio.OwnEndpoints().Count < hub.Ports.Sum(p => p.Wanted ? p.Usb.Interfaces - 1 : 0); i++) Thread.Sleep(250);
        var own = WindowsAudio.OwnEndpoints(); foreach (var d in own) { WindowsAudio.NoEnhancements(d.Id); if (first) WindowsAudio.UnityVolume(d.Id); }
        Thread.Sleep(1500);
        foreach (var ((flow, role), id) in WindowsAudio.Defaults())
        {
            bool input = flow == 1, ours = own.Exists(d => d.Id == id), here = Chosen(input, role); string main = own.Find(d => d.IsInput == input && WindowsAudio.OwnKey(d.Name, input) is "in" or "B1").Id ?? "", old = before[(flow, role)];
            string to = here ? main : !ours ? "" : old != "" && !own.Exists(d => d.Id == old) ? old : Real(input, role); if (to != "" && to != id) WindowsAudio.SetDefault(to, role);
        }
    }
    /// <summary>Called every control tick. A dropped device is plugged in again after a full minute, so it never races the driver's own attempt.</summary>
    public void Check()
    {
        var now = DateTime.UtcNow; if (now - _tick > TimeSpan.FromSeconds(10)) _calm = now.AddSeconds(CalmSeconds); /* The PC was asleep. */ _tick = now;
        if (!_on || _busy || _end.IsSet || Phase is not ("ready" or "error")) return; int off = hub.Ports.Count(p => p.Wanted && !p.Connected);
        if (off == 0) { _lost = default; if (Phase == "error") Say("ready", ""); return; }
        if (Phase == "error") { if (_tries is 0 or > 2 || now < _calm) return; } else if (_lost == default) { _lost = now; _dropped = true; return; }
        // All at once means Windows or its shutdown task cut them off. Plugging in again would put a second set on top of the first.
        else if (!hub.AnyUp && now - _lost > TimeSpan.FromSeconds(5)) { _tries = 0; Say("error", "Windows disconnected the virtual devices. Restart Windows to get them back."); return; }
        else if (now - _lost < TimeSpan.FromSeconds(CalmSeconds) || now < _calm) return;
        _lost = default; _calm = now.AddSeconds(CalmSeconds); Work(() => Connect(false));
    }

    public void Uninstall()
    {
        if (_busy) throw new InvalidOperationException("The virtual devices are still being set up."); Work(() =>
        {
            if (_dropped) throw new InvalidOperationException("The virtual devices lost their connection since Windows started. Restart Windows first, then remove them.");
            _on = false; Say("busy", "Removing the virtual devices…"); Detach(); hub.Stop(); for (int i = 0; i < 40 && WindowsAudio.OwnEndpoints().Count > 0; i++) Thread.Sleep(250); Thread.Sleep(2000);
            if (Owned && Find() is { } d) { int code = Elevated(d.uninstall, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART"); for (int i = 0; i < 40 && Installed; i++) Thread.Sleep(250); if (Installed) throw new InvalidOperationException($"The driver could not be removed (code {code})."); File.Delete(Marker); File.Delete(TaskMarker); try { Directory.Delete(Path.Combine(dataDir, "driver"), true); } catch (IOException) { } }
            Say("off", "Virtual devices removed. Restart Windows to finish.");
        });
    }
    /// <summary>
    /// Unplugs our devices in the order that is kindest to the driver: no audio in flight, no device still being set up, one at
    /// a time, and our end of each connection stays open until the driver has closed its own.
    /// </summary>
    void Detach()
    {
        if (!hub.Running || !hub.AnyUp) { if (hub.Running) File.Delete(LinkedMarker); return; }
        hub.Quiet = true; var w = Stopwatch.StartNew(); Thread.Sleep(200); while (w.ElapsedMilliseconds < 2500 && !hub.Settled) Thread.Sleep(20);
        var held = Vhci.Plugged() ?? [];
        foreach (var p in hub.Ports)
        {
            if (!p.Connected) continue; var x = held.FirstOrDefault(h => h.BusId == p.Usb.BusId && h.Service == hub.TcpPort.ToString()); if (!Vhci.Detach(x.Port)) continue;
            for (int i = 0; i < 100 && p.Connected; i++) Thread.Sleep(10);
        }
        if (!hub.AnyUp) File.Delete(LinkedMarker);
    }
    /// <summary>Tributary or Windows is closing, or Tributary is about to crash: nothing gets plugged in from here on, and what is plugged in comes out.</summary>
    public void Leave(int patience = 8000)
    {
        _end.Set(); if (!Monitor.TryEnter(_gate, patience)) return; try { Detach(); hub.Stop(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } finally { Monitor.Exit(_gate); }
    }
    /// <summary>Windows asks before it shuts down. From then on nothing may be plugged in.</summary>
    public void Hold() => _end.Set();
    /// <summary>The shutdown was called off.</summary>
    public void Resume() { _end.Reset(); hub.Quiet = false; _calm = DateTime.UtcNow.AddSeconds(CalmSeconds); if (_on && !hub.Running && Installed) { _tries = 1; Say("error", "The virtual devices connect again in a minute."); } }
    static (int, string) Run(string exe, string args)
    {
        using var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!; var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(15000)) { p.Kill(); return (-1, "The driver did not answer."); } return (p.ExitCode, p.ExitCode == 0 ? o.Result : e.Result + o.Result);
    }
    public void Dispose() { _on = false; Leave(); hub.Dispose(); }
}
