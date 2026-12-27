using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Tributary;

/// <summary>
/// Looks on GitHub for a newer Tributary, and installs it when the user says so. Asking sends nothing but the request itself.
/// The setup file has to match the checksum GitHub keeps for it. From then on the setup does the work: it closes Tributary the
/// normal way, replaces it and opens it again.
/// </summary>
public sealed partial class Updater(string dataDir, HttpMessageHandler? via = null)
{
    const string Home = "https://github.com/MattBiban/Tributary/releases", Setup = "Tributary-Setup.exe"; const int Day = 24 * 3600_000;
    /// <summary>Where to ask, and where a setup file may come from. Only tests look elsewhere.</summary>
    public string Feed = "https://api.github.com/repos/MattBiban/Tributary/releases/latest", Files = Home + "/download/";
    public static readonly Version Current = typeof(Updater).Assembly.GetName().Version is { } v ? new(v.Major, v.Minor, v.Build) : new(0, 0, 0);
    /// <summary>Whether this copy came from the setup, and so can be replaced by it. A build of one's own can't.</summary>
    public bool Installed { get; init; } = File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));
    public Func<string, Process?> Launch { get; init; } = file => Process.Start(new ProcessStartInfo(file, "/SILENT /SUPPRESSMSGBOXES /NORESTART /WINDOW=1") { UseShellExecute = false });
    public Action? Changed;
    /// <summary>Empty, checking, latest, found, loading, installing or failed.</summary>
    public string Phase { get; private set; } = ""; public string Message { get; private set; } = ""; public int Percent { get; private set; } public Version? Newest { get; private set; }
    public string Page => Newest == null ? Home : $"{Home}/tag/v{Newest}";
    readonly HttpClient _web = new(via ?? new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(15) }) { Timeout = Timeout.InfiniteTimeSpan, DefaultRequestHeaders = { { "User-Agent", "Tributary" } } };
    readonly object _lock = new(); long _next = Environment.TickCount64 + 20_000, _size; string _url = "", _hash = "";
    bool Busy => Phase is "checking" or "loading" or "installing";
    [GeneratedRegex(@"^v?(\d{1,5}\.\d{1,5}\.\d{1,5})$")] private static partial Regex Tag();

    void Say(string phase, string message = "", int percent = 0) { lock (_lock) (Phase, Message, Percent) = (phase, message, percent); Changed?.Invoke(); }
    /// <summary>Called all the time by the control thread. Asks once a day, and again after an hour when there was no answer.</summary>
    public void Tick(bool allowed) { long now = Environment.TickCount64; if (!allowed || !Installed || now < _next || Busy) return; _next = now + Day; _ = Check(false); }

    /// <param name="asked">The user is waiting for an answer, so a failure is worth telling.</param>
    public async Task Check(bool asked)
    {
        lock (_lock) { if (Busy) return; if (asked) (Phase, Message) = ("checking", ""); } if (asked) Changed?.Invoke();
        try
        {
            using var limit = new CancellationTokenSource(20_000); using var doc = JsonDocument.Parse(await _web.GetStringAsync(Feed, limit.Token)); var r = doc.RootElement;
            var tag = Tag().Match(r.GetProperty("tag_name").GetString() ?? ""); if (!tag.Success) throw new JsonException(); var version = Version.Parse(tag.Groups[1].Value);
            if (version <= Current) { lock (_lock) Newest = null; Tidy(); Say("latest"); return; }
            var file = r.GetProperty("assets").EnumerateArray().FirstOrDefault(a => a.GetProperty("name").GetString() == Setup); string url = "", hash = ""; long size = 0;
            if (file.ValueKind == JsonValueKind.Object) { url = file.GetProperty("browser_download_url").GetString() ?? ""; size = file.GetProperty("size").GetInt64(); hash = file.TryGetProperty("digest", out var d) && d.GetString() is { } s && s.StartsWith("sha256:") ? s[7..] : ""; }
            // Not from here, or without a checksum: then the user can still get it from the page.
            if (!url.StartsWith(Files, StringComparison.Ordinal) || hash.Length != 64 || size is <= 0 or > 1L << 30) url = "";
            lock (_lock) { Newest = version; _url = url; _hash = hash; _size = size; } Say("found");
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            _next = Environment.TickCount64 + 3600_000; if (asked) Say("failed", "GitHub didn’t answer. Check your internet connection and try again.");
        }
    }

    string Download => Path.Combine(dataDir, "update", Setup);
    /// <summary>Removes a setup file that is damaged or has done its work.</summary>
    void Tidy() { try { File.Delete(Download); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    /// <summary>Whether the update can be installed with one click, or has to be downloaded by hand.</summary>
    public bool Ready => Installed && _url != "";
    /// <summary>Downloads the setup and starts it. It then asks this Tributary to close.</summary>
    public async Task Install()
    {
        lock (_lock) { if (Phase != "found") throw new InvalidOperationException("There is no update to install."); if (!Ready) throw new InvalidOperationException("This update has to be downloaded from its page."); (Phase, Message, Percent) = ("loading", "", 0); } Changed?.Invoke();
        var path = Download;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                using var limit = new CancellationTokenSource(30_000); using var answer = await _web.GetAsync(_url, HttpCompletionOption.ResponseHeadersRead, limit.Token); answer.EnsureSuccessStatusCode();
                await using (var from = await answer.Content.ReadAsStreamAsync(limit.Token)) await using (var to = File.Create(path))
                {
                    var part = new byte[1 << 16]; long done = 0;
                    for (int n; (n = await from.ReadAsync(part, limit.Token)) > 0;)
                    {
                        if ((done += n) > _size) throw new InvalidDataException(); await to.WriteAsync(part.AsMemory(0, n), limit.Token); sha.AppendData(part, 0, n);
                        limit.CancelAfter(30_000); int p = (int)(done * 100 / _size); if (p != Percent) Say("loading", "", p);
                    }
                }
                if (!Convert.ToHexString(sha.GetHashAndReset()).Equals(_hash, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
            }
            Say("installing"); using var setup = Launch(path); if (setup == null) return;
            // Normally Tributary is closed long before the setup ends. Still being here means it gave up.
            await setup.WaitForExitAsync(); Say("found", setup.ExitCode == 0 ? "" : $"The setup could not finish (code {setup.ExitCode}). Nothing was changed. Try again, or download it from its page.");
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or InvalidDataException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Tidy();
            Say("found", e is InvalidDataException ? "The download arrived damaged, so it was thrown away. Try again." : "The update could not be downloaded. Check your internet connection and try again.");
        }
    }
}
