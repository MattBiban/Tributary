using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Tributary.Virtual;
namespace Tributary.Pad;

/// <summary>
/// Keeps other programs away from the real controller, through the HidHide driver. That driver is somebody else's and may be in use for
/// something else, so only entries made here are ever taken out again. They are written down first: after a crash they are still known,
/// and old ones can't pile up, which is what breaks HidHide in the end (its issue 215).
/// </summary>
public sealed unsafe partial class HidHide(string dataDir, Func<HidHide.IDoor?>? open = null)
{
    /// <summary>What the driver keeps: devices nobody may open, programs that may anyway, and whether that is in force. Inverted turns the second list into programs that may not.</summary>
    public interface IDoor : IDisposable { string[] Hidden { get; set; } string[] Allowed { get; set; } bool Active { get; set; } bool Inverted { get; } }
    readonly Func<IDoor?> _open = open ?? Door.Open; readonly object _lock = new();
    string Marker => Path.Combine(dataDir, "controller-hidden.txt");
    /// <summary>Whether the driver is there. Busy with somebody else also means it is.</summary>
    public bool Installed { get { lock (_lock) try { using var d = _open(); return d != null; } catch (IOException) { return true; } } }

    /* Signed by its author, and its driver by Microsoft. Both were checked once, together with this checksum, on 2026-12-31. */
    public const string Version = "1.5.230", Url = $"https://github.com/nefarius/HidHide/releases/download/v{Version}.0/HidHide_{Version}_x64.exe", Sha256 = "F4BBBCB82E6258641B887C74BC81C4C5F66E4AA811808DFC304347687B7605F6";
    string Note => Path.Combine(dataDir, "hidhide-installed-by-tributary.txt");
    /// <summary>It was installed since Windows started. The driver only gets in front of a controller when Windows starts, so until then nothing is really hidden.</summary>
    public bool NeedsRestart => File.Exists(Note) && File.GetLastWriteTime(Note) > DateTime.Now.AddMilliseconds(-Environment.TickCount64);
    /// <summary>Downloads and installs the driver. Windows asks the user first.</summary>
    public void Setup(Action<string> say)
    {
        say("Downloading HidHide…"); var dir = Path.Combine(dataDir, "driver"); using var setup = PinnedSetup.Fetch(dir, Url, Sha256); say("Installing HidHide. Accept the Windows prompt.");
        // 3010 is how Windows' installer says that it wants a restart.
        int code = PinnedSetup.Elevated(setup.Name, "/exenoui /qn /norestart"); if (code is not (0 or 3010) || !Installed) throw new InvalidOperationException($"The setup of HidHide ended with code {code}. Nothing is hidden."); File.WriteAllText(Note, Version);
    }

    static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
    static bool In(string[] l, string x) => Array.Exists(l, y => Same(x, y));

    public bool Hide(string device, string app) => Hide([device], app);
    /// <summary>Hides these devices from every program but this one. They needn't be there yet. False when the driver isn't there.</summary>
    /// <param name="devices">Their instance paths, as Device Manager shows them.</param><param name="app">The program that keeps access, as the kernel spells it.</param>
    public bool Hide(string[] devices, string app)
    {
        lock (_lock)
        {
            using var d = _open(); if (d == null) return false; var old = Ours(); string[] hidden = d.Hidden, allowed = d.Allowed; bool active = d.Active, inverted = d.Inverted;
            string[] others = [.. hidden.Where(x => In(devices, x) || !old.Contains("device " + x, StringComparer.OrdinalIgnoreCase))], apps = [.. allowed.Where(x => (Same(x, app) && !inverted) || (!Same(x, app) && !old.Contains("app " + x, StringComparer.OrdinalIgnoreCase)))];
            var ours = new List<string>(); void Keep(string kind, string x, string[] was) { if (!In(was, x) || old.Contains(kind + x, StringComparer.OrdinalIgnoreCase)) ours.Add(kind + x); }
            foreach (var x in devices) Keep("device ", x, hidden); if (!inverted) Keep("app ", app, allowed); if (!active || old.Contains("on")) ours.Add("on");
            Directory.CreateDirectory(dataDir); File.WriteAllLines(Marker, ours);
            others = [.. others, .. devices.Where(x => !In(others, x))]; if (!inverted && !In(apps, app)) apps = [.. apps, app];
            // This program first, or it would lock itself out for a moment.
            if (!apps.SequenceEqual(allowed)) d.Allowed = apps; if (!others.SequenceEqual(hidden)) d.Hidden = others; if (!active) d.Active = true; return true;
        }
    }
    /// <summary>Takes out what was entered here, now or by a run that crashed.</summary>
    public void Show()
    {
        lock (_lock)
        {
            var ours = Ours(); if (ours.Length == 0) return; using var d = _open(); if (d == null) return;
            string[] hidden = d.Hidden, allowed = d.Allowed, stay = [.. hidden.Where(x => !ours.Contains("device " + x, StringComparer.OrdinalIgnoreCase))], apps = [.. allowed.Where(x => !ours.Contains("app " + x, StringComparer.OrdinalIgnoreCase))];
            if (stay.Length != hidden.Length) d.Hidden = stay; if (apps.Length != allowed.Length) d.Allowed = apps; if (ours.Contains("on")) d.Active = false; File.Delete(Marker);
        }
    }
    string[] Ours() { try { return File.Exists(Marker) ? File.ReadAllLines(Marker) : []; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; } }

    /// <summary>The driver's list format: texts that end in a zero, and one more zero. Nothing at all is how it takes an empty list.</summary>
    public static byte[] Pack(IEnumerable<string> list) { var s = string.Concat(list.Select(x => x + "\0")); return s == "" ? [] : Encoding.Unicode.GetBytes(s + "\0"); }
    public static string[] Unpack(ReadOnlySpan<byte> b) { var s = Encoding.Unicode.GetString(b); int end = s.StartsWith('\0') ? 0 : s.IndexOf("\0\0", StringComparison.Ordinal); return s[..(end < 0 ? s.Length : end)].Split('\0', StringSplitOptions.RemoveEmptyEntries); }
    /// <summary>A file the way the kernel spells it, with the volume in place of a drive letter.</summary>
    public static string KernelPath(string file)
    {
        using var h = File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); var b = stackalloc char[1024]; int n = GetFinalPathNameByHandleW(h, b, 1024, 2);
        return n is > 0 and < 1024 ? new string(b, 0, n) : throw new IOException("Windows doesn't say where Tributary is installed.");
    }
    [LibraryImport("kernel32.dll")] private static partial int GetFinalPathNameByHandleW(SafeFileHandle h, char* to, int size, uint flags);
    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)] private static partial SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr sec, uint create, uint flags, IntPtr template);
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeviceIoControl(SafeFileHandle h, uint code, byte[]? input, int inBytes, byte[]? output, int outBytes, out int got, IntPtr overlapped);

    sealed class Door(SafeFileHandle h) : IDoor
    {
        public static IDoor? Open()
        {
            for (int i = 0; ; i++)
            {
                var h = CreateFileW(@"\\.\HidHide", 0x80000000, 7, 0, 3, 0x80, 0); if (!h.IsInvalid) return new Door(h); int why = Marshal.GetLastPInvokeError(); h.Dispose();
                // It lets in one program at a time. Its own window, for one, keeps it to itself while it is open.
                if (why != 5) return null; if (i == 40) throw new IOException("Another program is changing HidHide's settings. Close it, then try again."); Thread.Sleep(50);
            }
        }
        static uint Code(int n) => 32769u << 16 | 1 << 14 | (uint)(2048 + n) << 2;
        byte[] Ask(int n, int room) { var b = new byte[room]; return DeviceIoControl(h, Code(n), null, 0, room == 0 ? null : b, room, out int got, 0) ? room == 0 ? new byte[got] : b[..Math.Min(got, room)] : throw Trouble(); }
        void Tell(int n, byte[] b) { if (!DeviceIoControl(h, Code(n), b.Length == 0 ? null : b, b.Length, null, 0, out _, 0)) throw Trouble(); }
        static IOException Trouble() => new($"HidHide refused a request (error {Marshal.GetLastPInvokeError()}).");
        string[] List(int n) => Unpack(Ask(n, Ask(n, 0).Length));
        public string[] Allowed { get => List(0); set => Tell(1, Pack(value)); } public string[] Hidden { get => List(2); set => Tell(3, Pack(value)); }
        public bool Active { get => Ask(4, 1)[0] != 0; set => Tell(5, [(byte)(value ? 1 : 0)]); } public bool Inverted => Ask(6, 1)[0] != 0;
        public void Dispose() => h.Dispose();
    }
}
