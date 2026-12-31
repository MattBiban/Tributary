using System.Diagnostics;
using System.Security.Cryptography;
namespace Tributary.Virtual;

/// <summary>Setups of drivers by others. Each is one certain file, known by its checksum. Anything else is never run.</summary>
public static class PinnedSetup
{
    /// <summary>Gets the file, or takes the one from before. While the result is open nothing can change it, so what was checked is what runs.</summary>
    public static FileStream Fetch(string dir, string url, string sha256)
    {
        Directory.CreateDirectory(dir); var file = Path.Combine(dir, url[(url.LastIndexOf('/') + 1)..]);
        if (!File.Exists(file) || !Matches(file, sha256)) { using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) }; using var o = File.Create(file); http.GetStreamAsync(url).GetAwaiter().GetResult().CopyTo(o); }
        var hold = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read); if (Convert.ToHexString(SHA256.HashData(hold)) == sha256) return hold;
        hold.Dispose(); File.Delete(file); throw new InvalidOperationException("The downloaded driver doesn't match its known checksum, so it was not run. Try again later.");
    }
    static bool Matches(string f, string sha256) { using var s = File.OpenRead(f); return Convert.ToHexString(SHA256.HashData(s)) == sha256; }
    /// <summary>Runs something as administrator, which Windows asks the user about, and waits for it.</summary>
    public static int Elevated(string exe, string args) { using var p = Process.Start(new ProcessStartInfo(exe, args) { Verb = "runas", UseShellExecute = true })!; p.WaitForExit(); return p.ExitCode; }
}
