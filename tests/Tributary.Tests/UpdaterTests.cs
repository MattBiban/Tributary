using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using Xunit;
namespace Tributary.Tests;

public class UpdaterTests : IDisposable
{
    const string From = "https://github.com/MattBiban/Tributary/releases/download/v99.0.0/Tributary-Setup.exe";
    readonly string _dir = Directory.CreateTempSubdirectory("tributary-update").FullName; readonly byte[] _file = [.. Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7))]; readonly List<string> _ran = []; readonly List<HttpRequestMessage> _asked = []; string _feed = ""; bool _offline;
    public void Dispose() => Directory.Delete(_dir, true);
    sealed class Net(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c) => Task.FromResult(answer(r)); }
    Updater Make(bool installed = true) => new(_dir, new Net(r => { _asked.Add(r); if (_offline) throw new HttpRequestException(); return new(HttpStatusCode.OK) { Content = r.RequestUri!.Host == "api.github.com" ? new StringContent(_feed) : new ByteArrayContent(_file) }; })) { Installed = installed, Launch = f => { Assert.Equal(_file, File.ReadAllBytes(f)); _ran.Add(f); return null; } };
    string Release(string tag, string url = From, string? hash = null) => $$"""{ "tag_name": "{{tag}}", "assets": [ { "name": "notes.txt", "size": 3, "browser_download_url": "x" }, { "name": "Tributary-Setup.exe", "size": {{_file.Length}}, "browser_download_url": "{{url}}", "digest": "sha256:{{hash ?? Convert.ToHexString(SHA256.HashData(_file)).ToLower()}}" } ] }""";

    [Fact]
    public async Task InstallsANewerVersionOnlyWhenAsked()
    {
        var u = Make(); _feed = Release("v99.0.0"); await u.Check(false); Assert.Equal("found", u.Phase); Assert.Equal(new Version(99, 0, 0), u.Newest); Assert.True(u.Ready); Assert.Empty(_ran); Assert.EndsWith("/releases/tag/v99.0.0", u.Page);
        await u.Install(); Assert.Equal("installing", u.Phase); Assert.Single(_ran); await Assert.ThrowsAsync<InvalidOperationException>(u.Install);
        // The new version finds itself up to date and throws the setup file away.
        Assert.True(File.Exists(_ran[0])); var next = Make(); _feed = Release("v" + Updater.Current); await next.Check(false); Assert.Equal("latest", next.Phase); Assert.False(File.Exists(_ran[0]));
        // Nothing about the user or the PC goes along.
        Assert.All(_asked, r => { Assert.Equal("Tributary", r.Headers.UserAgent.ToString()); Assert.Single(r.Headers); });
    }
    [Theory, InlineData("v0.9.0"), InlineData("same"), InlineData("same v")]
    public async Task SaysWhenThisIsTheNewest(string tag)
    {
        var u = Make(); _feed = Release(tag.StartsWith("same") ? (tag == "same" ? "" : "v") + Updater.Current : tag); await u.Check(true); Assert.Equal("latest", u.Phase); Assert.False(u.Ready); await Assert.ThrowsAsync<InvalidOperationException>(u.Install);
    }
    [Fact]
    public async Task ADamagedDownloadIsNeverStarted()
    {
        var u = Make(); _feed = Release("v99.0.0", hash: new string('a', 64)); await u.Check(true); await u.Install(); Assert.Empty(_ran); Assert.Equal("found", u.Phase); Assert.Contains("damaged", u.Message); Assert.Empty(Directory.GetFiles(_dir, "*.exe", SearchOption.AllDirectories));
    }
    [Fact]
    public async Task OnlyTakesFilesOfItsOwnReleasesWithAChecksum()
    {
        var u = Make(); foreach (var feed in new[] { Release("v99.0.0", "https://example.com/Tributary-Setup.exe"), Release("v99.0.0", hash: ""), """{ "tag_name": "v99.0.0", "assets": [] }""" }) { _feed = feed; await u.Check(true); Assert.Equal("found", u.Phase); Assert.False(u.Ready); await Assert.ThrowsAsync<InvalidOperationException>(u.Install); }
        var own = Make(false); _feed = Release("v99.0.0"); await own.Check(true); Assert.Equal("found", own.Phase); Assert.False(own.Ready); Assert.Empty(_ran);
    }
    [Fact]
    public async Task NoAnswerOnlyMattersToWhoeverAsked()
    {
        var u = Make(); _offline = true; await u.Check(false); Assert.Equal("", u.Phase); await u.Check(true); Assert.Equal("failed", u.Phase); _offline = false; foreach (var bad in new[] { "no json", "{}", Release("nightly") }) { _feed = bad; await u.Check(true); Assert.Equal("failed", u.Phase); }
        _feed = Release("v99.0.0"); await u.Check(true); _offline = true; await u.Install(); Assert.Equal("found", u.Phase); Assert.Contains("internet", u.Message); _offline = false; await u.Install(); Assert.Single(_ran);
    }
}
