using System.Security.Cryptography;
using System.Text;
namespace Tributary.App;

/// <summary>
/// One Tributary per settings folder, and how others reach it: a second start opens the window of the first, and the installer
/// asks it to close. The names stay until the virtual device is unplugged, so whoever waits for them to go can replace the files.
/// </summary>
sealed class Instance : IDisposable
{
    readonly Mutex _one; readonly string _id; readonly List<(EventWaitHandle signal, RegisteredWaitHandle wait)> _on = [];
    public bool First { get; }

    /// <param name="main">The user's own settings folder. Only there the names are plain, for the installer to find.</param>
    public Instance(string data, bool main)
    {
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(data).ToLowerInvariant())))[..16];
        _id = main ? "" : "-" + hash; _one = new Mutex(true, "Tributary-" + hash, out bool first); First = first;
    }

    /// <summary>Runs act each time another process signals this name.</summary>
    public void On(string what, Action act)
    {
        var e = new EventWaitHandle(false, EventResetMode.AutoReset, Name(what));
        // Right after the start there may be no window yet to pass this on to.
        void Run() { for (int i = 0; i < 50; i++) try { act(); return; } catch (InvalidOperationException) { Thread.Sleep(200); } }
        _on.Add((e, ThreadPool.RegisterWaitForSingleObject(e, (_, _) => Run(), null, Timeout.Infinite, false)));
    }
    /// <returns>False when the running Tributary doesn't listen for this.</returns>
    public bool Signal(string what) { if (!EventWaitHandle.TryOpenExisting(Name(what), out var e)) return false; using (e) return e.Set(); }
    string Name(string what) => $"Tributary-{what}{_id}";

    public void Dispose() { foreach (var (signal, wait) in _on) { wait.Unregister(null); signal.Dispose(); } _one.Dispose(); }
}
