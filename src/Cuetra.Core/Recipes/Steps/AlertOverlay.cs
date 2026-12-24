using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// Cuetra's local browser source server, on this PC only. / is the built-in five second alert.
/// /o/... serves the streamer's own pages from UserData/Overlays. /events hands out what recipes sent
/// with Send to overlay (and votes and scores), numbered, and /cuetra.js is the small script a page
/// uses to receive them: Cuetra.on("wheel", data => ...).
/// </summary>
public sealed class AlertOverlay : IDisposable, IStepHandler
{
    readonly TcpListener listener;
    readonly CancellationTokenSource stop = new();
    volatile string current = "null";
    readonly object _gate = new();
    readonly LinkedList<(long Seq, string Json)> _events = new();
    long _seq;
    long _lastPoll;
    public string Url { get; }

    /// <summary>UserData/Overlays: pages and files served under /o/. Null serves nothing.</summary>
    public string? Folder { get; set; }

    /// <summary>The newest events kept for pages that poll a little late.</summary>
    public const int Kept = 200;

    /// <summary>True when a page asked for events in the last five seconds.</summary>
    public bool HasListeners => Environment.TickCount64 - Interlocked.Read(ref _lastPoll) < 5000 && Interlocked.Read(ref _lastPoll) != 0;

    /// <summary>Sends an event to every page that uses /cuetra.js. Returns its number.</summary>
    public long Send(string name, object? data)
    {
        lock (_gate)
        {
            var seq = ++_seq;
            var json = JsonSerializer.Serialize(new { seq, @event = name, data, at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
            _events.AddLast((seq, json));
            while (_events.Count > Kept) _events.RemoveFirst();
            return seq;
        }
    }

    /// <summary>The events after <paramref name="after"/>, as a JSON array. A page that just opened (after = -1) gets none, only the current number.</summary>
    public string EventsAfter(long after)
    {
        Interlocked.Exchange(ref _lastPoll, Environment.TickCount64);
        lock (_gate)
        {
            if (after < 0) return $"{{\"seq\":{_seq},\"events\":[]}}";
            return $"{{\"seq\":{_seq},\"events\":[{string.Join(",", _events.Where(e => e.Seq > after).Select(e => e.Json))}]}}";
        }
    }

    public AlertOverlay(int port = 18764)
    {
        listener = new(IPAddress.Loopback, port);
        try { listener.Start(); }
        catch (SocketException) when (port != 0)
        {
            listener = new(IPAddress.Loopback, 0);
            listener.Start();
        }
        Url = $"http://{listener.LocalEndpoint}/";
        _ = Accept(stop.Token);
    }

    public void Show(string message) => current = JsonSerializer.Serialize(new {
        message, until = DateTimeOffset.UtcNow.AddSeconds(5).ToUnixTimeMilliseconds()
    });

    async Task Accept(CancellationToken token)
    {
        using var slots = new SemaphoreSlim(32);
        try
        {
            while (true)
            {
                await slots.WaitAsync(token).ConfigureAwait(false);
                var client = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                _ = Serve(client, slots, token);
            }
        }
        catch (Exception) when (token.IsCancellationRequested) { }
    }

    async Task Serve(TcpClient client, SemaphoreSlim slots, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(3000);
        try
        {
            using var stream = client.GetStream();
            var buffer = new byte[8192];
            int n = 0;
            string headers;
            do
            {
                int read = await stream.ReadAsync(buffer.AsMemory(n), timeout.Token).ConfigureAwait(false);
                if (read == 0) return;
                headers = Encoding.ASCII.GetString(buffer, 0, n += read);
            } while (!headers.Contains("\r\n\r\n") && n < buffer.Length);
            var lines = headers.Split("\r\n");
            var host = lines.Where(l => l.StartsWith("Host:", StringComparison.OrdinalIgnoreCase)).ToArray();
            var request = host.Length == 1 && host[0][5..].Trim() == new Uri(Url).Authority ? lines[0] : "";
            var (status, type, body) = Route(request);
            var head = $"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nAccess-Control-Allow-Origin: *\r\nConnection: close\r\nContent-Length: {body.Length}\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), timeout.Token).ConfigureAwait(false);
            await stream.WriteAsync(body, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException) { /* disconnected */ }
        finally { client.Dispose(); if (!token.IsCancellationRequested) slots.Release(); }
    }

    static (string Status, string Type, byte[] Body) Text(string status, string type, string body) => (status, type + "; charset=utf-8", Encoding.UTF8.GetBytes(body));

    /// <summary>Answers one GET request line. Public for tests: no network needed.</summary>
    public (string Status, string Type, byte[] Body) Route(string requestLine)
    {
        var parts = requestLine.Split(' ');
        if (parts.Length != 3 || parts[0] != "GET" || parts[2] != "HTTP/1.1") return Text("404 Not Found", "text/plain", "Not found");
        var target = parts[1];
        var q = target.IndexOf('?');
        var path = Uri.UnescapeDataString(q < 0 ? target : target[..q]);
        var query = q < 0 ? "" : target[(q + 1)..];
        switch (path)
        {
            case "/": return Text("200 OK", "text/html", Page);
            case "/alert": return Text("200 OK", "application/json", current);
            case "/cuetra.js": return Text("200 OK", "text/javascript", Script);
            case "/events":
                var after = query.Split('&').Select(p => p.Split('=')).Where(p => p.Length == 2 && p[0] == "after")
                    .Select(p => long.TryParse(p[1], out var n) ? n : -1).DefaultIfEmpty(-1).First();
                return Text("200 OK", "application/json", EventsAfter(after));
        }
        if (path.StartsWith("/o/", StringComparison.Ordinal) && Folder is { } folder && File(folder, path[3..]) is { } file)
            return ("200 OK", TypeOf(file), System.IO.File.ReadAllBytes(file));
        return Text("404 Not Found", "text/plain", "Not found");
    }

    /// <summary>A file inside the folder, never outside it (no .., no other drive).</summary>
    static string? File(string folder, string relative)
    {
        if (relative.Length == 0 || relative.EndsWith('/')) relative += "index.html";
        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(full) ? full : null;
    }

    static string TypeOf(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".html" or ".htm" => "text/html; charset=utf-8",
        ".js" or ".mjs" => "text/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".json" => "application/json; charset=utf-8",
        ".txt" => "text/plain; charset=utf-8",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".mp3" => "audio/mpeg",
        ".wav" => "audio/wav",
        ".ogg" => "audio/ogg",
        ".webm" => "video/webm",
        ".mp4" => "video/mp4",
        ".woff2" => "font/woff2",
        ".woff" => "font/woff",
        ".ttf" => "font/ttf",
        _ => "application/octet-stream",
    };

    /// <summary>The script pages include with &lt;script src="/cuetra.js"&gt;. Cuetra.on(name, fn) and Cuetra.onAny(fn).</summary>
    const string Script = """
        (function(){
          const handlers = {}, any = [];
          let after = -1;
          window.Cuetra = {
            on(name, fn) { (handlers[name] = handlers[name] || []).push(fn); },
            onAny(fn) { any.push(fn); }
          };
          async function poll() {
            try {
              const r = await (await fetch('/events?after=' + after, { cache: 'no-store' })).json();
              if (r.seq < after) { after = r.seq; return; }   // Cuetra restarted: count again from its number
              if (after >= 0) for (const e of r.events) {
                for (const fn of handlers[e.event] || []) try { fn(e.data, e); } catch (x) { console.error(x); }
                for (const fn of any) try { fn(e.event, e.data, e); } catch (x) { console.error(x); }
              }
              after = r.seq;
            } catch (x) { } finally { setTimeout(poll, 150); }
          }
          poll();
        })();
        """;

    const string Page = """
        <!doctype html><style>body{color:white;text-shadow:0 2px 5px black;text-align:center;font:bold 40px sans-serif;overflow-wrap:anywhere}</style>
        <main></main><script>
        const box=document.querySelector('main'); let timer;
        async function poll(){
          try {
            const a=await (await fetch('/alert')).json();
            if(a && a.until>Date.now()){
              box.textContent=a.message;
              clearTimeout(timer); timer=setTimeout(()=>box.textContent='',a.until-Date.now());
            }
          } finally {setTimeout(poll,400)}
        } poll();</script>
        """;

    public void Dispose() { stop.Cancel(); listener.Stop(); }
    public string Kind => "overlay.alert";
    public string Summary => "Show a browser source alert for five seconds";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "message");
    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var message = ctx.RequireArg(step, "message");
        if (!ctx.Simulated) Show(message);
        ctx.Activity.Info("overlay", "Browser alert: " + message, ctx.RunId, simulated: ctx.Simulated);
        return Task.FromResult(StepOutcome.Continue);
    }
}
