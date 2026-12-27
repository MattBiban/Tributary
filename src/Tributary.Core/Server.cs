using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
namespace Tributary;

/// <summary>
/// Serves the interface and control API on localhost only. Every API call needs the token, and WebSockets also need a
/// matching Origin, so websites open in a browser can't drive the mixer.
/// </summary>
public sealed class Server : IDisposable
{
    sealed class Peer(WebSocket ws) { public readonly WebSocket Ws = ws; public readonly Channel<string> Out = Channel.CreateUnbounded<string>(); public int Pending; public void Send(string s) { Interlocked.Increment(ref Pending); Out.Writer.TryWrite(s); } }
    readonly HttpListener _http = new(); readonly Controller _c; readonly string _ui, _origin; readonly byte[] _token; readonly ConcurrentDictionary<Peer, byte> _peers = new(); readonly CancellationTokenSource _cts = new();
    public string Url { get; }
    public Server(Controller c, string uiDir, int port, string token)
    {
        _c = c; _ui = Path.GetFullPath(uiDir) + Path.DirectorySeparatorChar; _token = Encoding.UTF8.GetBytes(token);
        for (int i = 0; ; i++)
            try { _http.Prefixes.Clear(); _http.Prefixes.Add($"http://localhost:{port + i}/"); _http.Start(); port += i; break; } catch (HttpListenerException) when (i < 20) { _http = new(); }
        _origin = $"http://localhost:{port}"; Url = $"{_origin}/?token={token}";
        c.Broadcast += OnBroadcast; _ = Accept(); _ = Telemetry();
    }
    void OnBroadcast(string s, object? except) { foreach (var p in _peers.Keys) if (p != except) p.Send(s); }
    bool Authed(HttpListenerRequest r) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(r.Headers["X-Token"] ?? r.QueryString["token"] ?? ""), _token);

    async Task Accept()
    {
        while (_http.IsListening) { HttpListenerContext x; try { x = await _http.GetContextAsync(); } catch (HttpListenerException) when (_http.IsListening) { /* One caller hung up too early. */ await Task.Delay(20); continue; } catch { return; } _ = Task.Run(() => Handle(x)); }
    }
    async Task Handle(HttpListenerContext x)
    {
        try
        {
            string path = x.Request.Url!.AbsolutePath;
            if (path == "/ws")
            {
                if (!x.Request.IsWebSocketRequest || !Authed(x.Request) || x.Request.Headers["Origin"] != _origin) { x.Response.StatusCode = 403; x.Response.Close(); return; }
                await Run(new Peer((await x.AcceptWebSocketAsync(null)).WebSocket)); return;
            }
            if (path.StartsWith("/api/"))
            {
                if (!Authed(x.Request)) { await Reply(x, 403, "application/json", "{\"error\":\"token required\"}"u8.ToArray()); return; }
                string? res = path == "/api/state" ? _c.StateJson() : path == "/api/meters" ? _c.TelemetryJson(false) : null;
                if (path == "/api/cmd" && x.Request.HttpMethod == "POST" && x.Request.ContentLength64 is > 0 and < 100_000) { using var d = await JsonDocument.ParseAsync(x.Request.InputStream); res = _c.Execute(d.RootElement) ?? "{\"t\":\"ok\"}"; }
                await Reply(x, res == null ? 404 : 200, "application/json", Encoding.UTF8.GetBytes(res ?? "{}")); return;
            }
            var file = Path.GetFullPath(Path.Combine(_ui, path != "/" ? Uri.UnescapeDataString(path[1..]) : _c.State.Settings.View == ViewKind.Scene ? "scene/index.html" : "index.html"));
            if (!file.StartsWith(_ui, StringComparison.OrdinalIgnoreCase) || !File.Exists(file)) { await Reply(x, 404, "text/plain", "Not found"u8.ToArray()); return; }
            await Reply(x, 200, Path.GetExtension(file) switch { ".html" => "text/html; charset=utf-8", ".js" => "text/javascript; charset=utf-8", ".css" => "text/css; charset=utf-8", ".svg" => "image/svg+xml", ".ttf" => "font/ttf", _ => "application/octet-stream" }, await File.ReadAllBytesAsync(file));
        }
        catch { try { x.Response.Abort(); } catch { } }
    }
    static async Task Reply(HttpListenerContext x, int code, string type, byte[] b)
    {
        var r = x.Response; r.StatusCode = code; r.ContentType = type; r.Headers["Cache-Control"] = "no-store"; r.Headers["X-Content-Type-Options"] = "nosniff"; r.Headers["Referrer-Policy"] = "no-referrer"; r.Headers["X-Frame-Options"] = "DENY";
        r.ContentLength64 = b.Length; await r.OutputStream.WriteAsync(b); r.Close();
    }
    async Task Run(Peer p)
    {
        _peers[p] = 0; p.Send(_c.StateJson()); p.Send(_c.DevicesJson()); p.Send(_c.StatusJson());
        var send = Task.Run(async () => { await foreach (var s in p.Out.Reader.ReadAllAsync(_cts.Token)) { Interlocked.Decrement(ref p.Pending); await p.Ws.SendAsync(Encoding.UTF8.GetBytes(s), WebSocketMessageType.Text, true, _cts.Token); } });
        var buf = new byte[1 << 17];
        try
        {
            while (p.Ws.State == WebSocketState.Open)
            {
                int n = 0; WebSocketReceiveResult r;
                do { r = await p.Ws.ReceiveAsync(new ArraySegment<byte>(buf, n, buf.Length - n), _cts.Token); n += r.Count; } while (!r.EndOfMessage && n < buf.Length);
                if (r.MessageType == WebSocketMessageType.Close || !r.EndOfMessage) break;
                using var d = JsonDocument.Parse(buf.AsMemory(0, n)); if (_c.Execute(d.RootElement, p) is { } reply) p.Send(reply);
            }
        }
        catch { }
        finally { _peers.TryRemove(p, out _); p.Out.Writer.TryComplete(); try { await send; } catch { } p.Ws.Dispose(); if (_peers.IsEmpty) _c.Engine.SpectrumTap = -1; }
    }
    async Task Telemetry()
    {
        using var t = new PeriodicTimer(TimeSpan.FromMilliseconds(33));
        try { while (await t.WaitForNextTickAsync(_cts.Token)) { if (_peers.IsEmpty) continue; string s; try { s = _c.TelemetryJson(true); } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { /* A number that can't be written costs one picture, not all that follow. */ continue; } foreach (var p in _peers.Keys) if (p.Pending < 4) p.Send(s); } } catch (OperationCanceledException) { }
    }
    public void Dispose() { _c.Broadcast -= OnBroadcast; _cts.Cancel(); try { _http.Close(); } catch { } }
}
