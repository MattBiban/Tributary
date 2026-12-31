using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;
namespace Tributary.App;

static class Program
{
    static string? Arg(string[] a, string n) { int i = Array.IndexOf(a, n); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

    static void Autostart(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"); if (on) k.SetValue("Tributary", $"\"{Environment.ProcessPath}\" --minimized"); else k.DeleteValue("Tributary", false);
    }
    /// <summary>Repairs an entry that is gone or leads nowhere. One that works stays, so a fresh build never takes over from the installed Tributary.</summary>
    static void KeepAutostart()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"); if (!File.Exists((k?.GetValue("Tributary") as string)?.Split('"').ElementAtOrDefault(1))) Autostart(true);
    }
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);

    [STAThread]
    static int Main(string[] args)
    {
        string data = Arg(args, "--data") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tributary"); Directory.CreateDirectory(data);
        using var one = new Instance(data, Arg(args, "--data") == null);
        // For the uninstaller. After a crash the wireless controller is still hidden, and nobody else would show it again. Never while Tributary runs: its microphone may be on.
        if (args.Contains("--show-controller")) { if (!one.First) return 1; try { new Tributary.Pad.HidHide(data).Show(); return 0; } catch (IOException) { return 1; } }
        if (!one.First)
        {
            if (args.Contains("--minimized")) return 0; if (args.Contains("--headless")) { Console.Error.WriteLine("Another Tributary uses this data folder."); return 1; } AllowSetForegroundWindow(-1);
            if (!one.Signal("show")) MessageBox.Show("Tributary is already running. Look for its icon in the system tray.", "Tributary"); return 0;
        }
        GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency; Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.High;
        // The token persists so Stream Deck style integrations keep working after a restart.
        string tokenFile = Path.Combine(data, "api-token.txt"), token = Arg(args, "--token") ?? (File.Exists(tokenFile) ? File.ReadAllText(tokenFile).Trim() : "");
        if (token == "") File.WriteAllText(tokenFile, token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)));
        using var ctl = new Controller(data); ctl.OpenTarget = Open; if (Arg(args, "--updates") is { } feed) { ctl.Updates.Feed = feed; ctl.Updates.Files = new Uri(feed).GetLeftPart(UriPartial.Authority) + "/"; } // For tools/installer-check.ps1.
        // A crash still unplugs the virtual devices first. Leaving that to the driver is how its rarer faults come up.
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { try { File.WriteAllText(Path.Combine(data, "crash.txt"), $"{DateTime.Now:u}\n{e.ExceptionObject}"); } catch { } ctl.Unplug(2000); };
        // Development runs pass --data and must not touch what starts with Windows.
        if (Arg(args, "--data") == null) { ctl.Autostart = Autostart; if (ctl.State.Settings.StartWithWindows) KeepAutostart(); }
        using var srv = new Server(ctl, Arg(args, "--ui") ?? Path.Combine(AppContext.BaseDirectory, "ui"), int.TryParse(Arg(args, "--port"), out int p) ? p : 47800, token); ctl.Start();
        one.On("quit", () => (ctl.Quit ?? throw new InvalidOperationException())());
        void Open(string what) => Process.Start(new ProcessStartInfo(what switch { "volume" => "ms-settings:apps-volume", "privacy" => "ms-settings:privacy-microphone", "sound" => "ms-settings:sound", "release" => ctl.Updates.Page, _ => ctl.RecordFolder }) { UseShellExecute = true });
        if (args.Contains("--headless")) { File.WriteAllText(Path.Combine(data, "url.txt"), srv.Url); using var end = new ManualResetEventSlim(); ctl.Quit = end.Set; end.Wait(int.TryParse(Arg(args, "--seconds"), out int s) ? s * 1000 : Timeout.Infinite); return 0; }
        ApplicationConfiguration.Initialize(); var form = new MainForm(ctl, srv.Url, data, args.Contains("--minimized")); one.On("show", () => form.BeginInvoke(form.Restore)); Application.Run(form); return 0;
    }
}

sealed class MainForm : Form
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    readonly Controller _c; readonly WebView2 _web = new() { Dock = DockStyle.Fill }; readonly NotifyIcon _tray; bool _quit, _hidden; string _blank = "";
    public MainForm(Controller c, string url, string data, bool hidden)
    {
        _c = c; _hidden = hidden; Text = "Tributary"; Icon = new Icon(typeof(MainForm).Assembly.GetManifestResourceStream("icon")!); Paint();
        c.Broadcast += (json, _) => { if (IsHandleCreated && (json.Contains("\"path\":\"settings.dark\"") || json.Contains("\"path\":\"settings.zoom\"") || json.StartsWith("{\"t\":\"state\""))) try { BeginInvoke(Paint); } catch (InvalidOperationException) { } };
        AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(1440, 880); MinimumSize = new Size(900, 620); StartPosition = FormStartPosition.CenterScreen; Controls.Add(_web);
        var m = new ContextMenuStrip(); m.Items.Add("Open", null, (_, _) => Restore()); m.Items.Add("Restart audio", null, (_, _) => c.Execute(System.Text.Json.JsonSerializer.SerializeToElement(new { c = "restart" }))); m.Items.Add(new ToolStripSeparator()); m.Items.Add("Quit", null, (_, _) => { _quit = true; Close(); });
        _tray = new NotifyIcon { Icon = Icon, Text = "Tributary", Visible = true, ContextMenuStrip = m }; _tray.DoubleClick += (_, _) => Restore();
        c.Quit = () => BeginInvoke(() => { _quit = true; Close(); });
        c.PickFile = what => (string[]?)Invoke(() =>
        {
            const string sound = "Audio|*.wav;*.mp3;*.m4a;*.aac;*.wma;*.flac", settings = "Tributary settings|*.json";
            using FileDialog d = what switch
            {
                "export" => new SaveFileDialog { Filter = settings, Title = "Save settings", FileName = "Tributary settings.json" }, "import" => new OpenFileDialog { Filter = settings, Title = "Load settings" },
                "sounds" => new OpenFileDialog { Filter = sound, Title = "Add files to the player", Multiselect = true }, _ => new OpenFileDialog { Filter = sound, Title = "Choose a sound" }
            };
            return d.ShowDialog(this) == DialogResult.OK ? d.FileNames : null;
        });
        Load += async (_, _) =>
        {
            try
            {
                await _web.EnsureCoreWebView2Async(await CoreWebView2Environment.CreateAsync(null, Path.Combine(data, "webview")));
                var s = _web.CoreWebView2.Settings; s.AreDefaultContextMenusEnabled = false; s.IsStatusBarEnabled = false; s.IsZoomControlEnabled = false; s.AreDevToolsEnabled = Debugger.IsAttached; s.AreBrowserAcceleratorKeysEnabled = Debugger.IsAttached;
                var origin = new Uri(url).GetLeftPart(UriPartial.Authority) + "/"; _web.CoreWebView2.NavigationStarting += (_, e) => e.Cancel = !e.Uri.StartsWith(origin); _web.CoreWebView2.NewWindowRequested += (_, e) => e.Handled = true;
                // The sound never depends on the interface. When its process ends, it just comes back.
                _web.CoreWebView2.ProcessFailed += (_, e) => { if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive) BeginInvoke(_web.CoreWebView2.Reload); }; _web.CoreWebView2.Navigate(url); Paint();
            }
            catch (Exception e) { _blank = "Tributary's window needs Microsoft Edge WebView2. Run the Tributary setup again, which adds it. Until then your mix keeps playing, and Tributary stays in the system tray.\n\n" + e.Message; BeginInvoke(() => { Hide(); MessageBox.Show(_blank, "Tributary"); }); }
        };
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Paint(); }
    /// <summary>Gives the title bar and the moment before the page loads the colours of the page, and the page its size.</summary>
    new void Paint()
    {
        bool dark = _c.State.Settings.Dark; if (_web.CoreWebView2 != null) _web.ZoomFactor = _c.State.Settings.Zoom; BackColor = _web.DefaultBackgroundColor = dark ? Color.FromArgb(11, 9, 11) : Color.White; if (!IsHandleCreated) return;
        int on = dark ? 1 : 0, col = dark ? 0x0B090B : 0xFFFFFF; DwmSetWindowAttribute(Handle, 20, ref on, 4); DwmSetWindowAttribute(Handle, 35, ref col, 4);
    }
    protected override void SetVisibleCore(bool v) { if (_hidden && v) { _hidden = false; if (!IsHandleCreated) CreateHandle(); v = false; } base.SetVisibleCore(v); }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool ShutdownBlockReasonCreate(IntPtr h, string why);
    [DllImport("user32.dll")] static extern bool ShutdownBlockReasonDestroy(IntPtr h);
    /// <summary>Windows is signing out or shutting down: unplug the virtual devices while the driver still can.</summary>
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x11) { ShutdownBlockReasonCreate(Handle, "Unplugging the virtual devices"); _c.Virtual.Hold(); }
        if (m.Msg == 0x16) { if (m.WParam != 0) { try { _c.Unplug(3000); _c.Engine.Recorder.Stop(); _c.Save(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } } else _c.Virtual.Resume(); ShutdownBlockReasonDestroy(Handle); }
        base.WndProc(ref m);
    }
    public void Restore() { /* Without WebView2 there is nothing to show but the reason. */ if (_blank != "") { MessageBox.Show(_blank, "Tributary"); return; } Show(); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; Activate(); }
    protected override void OnFormClosing(FormClosingEventArgs e) { if (!_quit && e.CloseReason == CloseReason.UserClosing && _c.State.Settings.CloseToTray) { e.Cancel = true; Hide(); return; } _tray.Visible = false; _tray.Dispose(); base.OnFormClosing(e); }
}
