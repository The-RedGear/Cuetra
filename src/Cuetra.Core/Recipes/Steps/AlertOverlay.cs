using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Overlays;
using Cuetra.Core.PngTuber;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// Cuetra's browser source server: this PC only, or other PCs on your network too when
/// <see cref="OtherPcs"/> is on, for OBS on a second PC. / is the built-in five second alert.
/// /o/... serves the streamer's own pages from UserData/Overlays. /events hands out what recipes sent
/// with Send to overlay (and votes and scores), numbered, and /cuetra.js is the small script a page
/// uses to receive them: Cuetra.on("wheel", data => ...).
/// </summary>
public sealed class AlertOverlay : IDisposable, IStepHandler
{
    TcpListener listener;
    readonly CancellationTokenSource stop = new();
    readonly object _listenGate = new();
    volatile bool _otherPcs;
    volatile string current = "null";
    readonly object _gate = new();
    readonly LinkedList<(long Seq, string Json)> _events = new();
    long _seq;
    long _lastPoll;

    /// <summary>UserData/Overlays: pages and files served under /o/. Null serves nothing.</summary>
    public string? Folder { get; set; }

    /// <summary>What the built-in overlays wear. Set by the host.</summary>
    public OverlayThemes? Themes { get; set; }

    /// <summary>Every countdown and stopwatch as /timers gives it, for a page that just opened. Set by TimerOutputs.</summary>
    public Func<object>? TimersState { get; set; }

    /// <summary>Every goal as /goals gives it, for a page that just opened. Set by GoalOutputs.</summary>
    public Func<object>? GoalsState { get; set; }

    /// <summary>The last words Listen for speech heard, as /speech-to-text.json gives them. Set by SpeechToText.</summary>
    public Func<object>? SpeechToTextState { get; set; }

    /// <summary>The last few live captions, as /captions.json gives them. Set by SpeechToText.</summary>
    public Func<object>? CaptionsState { get; set; }

    /// <summary>OBS audio input levels as /audio.json gives them. Set by AudioLevels; reading it keeps levels coming.</summary>
    public Func<object>? AudioState { get; set; }

    /// <summary>Viewers, chat speed and hype now, as /live.json gives them. Set by ShowWatch.</summary>
    public Func<object>? LiveState { get; set; }

    /// <summary>Every request list, as /lists.json gives them. Set by ListOutputs.</summary>
    public Func<object>? ListsState { get; set; }

    /// <summary>This stream so far, or the last one, as /summary.json gives it. Set by StreamSummary.</summary>
    public Func<object>? SummaryState { get; set; }

    /// <summary>Your Twitch ads as /ads.json gives them: next ad, running ad, snoozes. Set by AdOutputs.</summary>
    public Func<object>? AdsState { get; set; }

    /// <summary>What is being said now, as /voice.json gives it to the captions page. Set by SpeechOutputs.</summary>
    public Func<object>? SpeechState { get; set; }

    /// <summary>The chat settings and lines /chat.json gives the chat page when it opens. Set by ChatOverlay.</summary>
    public Func<object>? ChatState { get; set; }

    /// <summary>
    /// Answers /dock and everything under it: the chat window as an OBS dock. Set by ChatDock, which
    /// checks the key. These answers never carry Access-Control-Allow-Origin, so other pages can not read them.
    /// </summary>
    public Func<DockRequest, Task<(string Status, string Type, byte[] Body)>>? Dock { get; set; }

    /// <summary>The credits as /credits.json gives them to the rolling credits page. Set by the host.</summary>
    public Func<object>? CreditsState { get; set; }

    /// <summary>The leaderboard as /leaderboard.json gives it, with the address's query (stat, count, period). Set by the host.</summary>
    public Func<string, object>? LeaderboardState { get; set; }

    /// <summary>The avatar as /pngtuber.json gives it to the PNG Tuber page. Set by the host.</summary>
    public Func<object>? PngTuberState { get; set; }

    /// <summary>UserData/PngTuber/default: the avatar's pictures, served under /pngtuber/files/. Set by the host.</summary>
    public string? PngTuberFolder { get; set; }

    /// <summary>
    /// Answers /pngtuber/live?after=N: waits until talking starts or stops, then answers. Set by the host.
    /// This is a long wait on purpose, so the mouth moves the moment you talk instead of on the next poll.
    /// </summary>
    public Func<long, CancellationToken, Task<string>>? PngTuberLive { get; set; }

    /// <summary>
    /// Every PNG Tuber avatar. When set, /pngtuber, /pngtuber.json, /pngtuber/live and /pngtuber/files show the
    /// avatar on show, or the one named by ?avatar=Name. Set by the host; the three above are for a single avatar.
    /// </summary>
    public PngTuberAvatars? PngTubers { get; set; }

    /// <summary>One value from an address's query, unescaped. Empty when it is not there.</summary>
    static string QueryValue(string query, string name) =>
        query.Split('&').Where(p => p.StartsWith(name + "=", StringComparison.Ordinal)).Select(p => Uri.UnescapeDataString(p[(name.Length + 1)..].Replace('+', ' '))).FirstOrDefault() ?? "";

    /// <summary>Starts the rolling credits on every page showing them; the event carries the credits too, for your own pages.</summary>
    public long RollCredits() => Send("credits.roll", CreditsState?.Invoke());

    /// <summary>The newest events kept for pages that poll a little late.</summary>
    public const int Kept = 200;

    /// <summary>True when a page asked for events in the last five seconds.</summary>
    public bool HasListeners => Environment.TickCount64 - Interlocked.Read(ref _lastPoll) < 5000 && Interlocked.Read(ref _lastPoll) != 0;

    /// <summary>Sends an event to every page that uses /cuetra.js. Returns its number.</summary>
    public long Send(string name, object? data)
    {
        long seq;
        lock (_gate)
        {
            seq = ++_seq;
            var json = JsonSerializer.Serialize(new { seq, @event = name, data, at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
            _events.AddLast((seq, json));
            while (_events.Count > Kept) _events.RemoveFirst();
        }
        try { Sent?.Invoke(name, data); } catch { }
        return seq;
    }

    /// <summary>Raised for every event sent to pages, so WebSocket apps can hear them too (source Overlay).</summary>
    public event Action<string, object?>? Sent;

    /// <summary>The events after <paramref name="after"/>, as a JSON array. A page that just opened (after = -1) gets none, only the current number.</summary>
    public string EventsAfter(long after)
    {
        Interlocked.Exchange(ref _lastPoll, Environment.TickCount64);
        lock (_gate)
        {
            if (after < 0) return $"{{\"seq\":{_seq},\"boot\":\"{Boot}\",\"events\":[]}}";
            return $"{{\"seq\":{_seq},\"boot\":\"{Boot}\",\"events\":[{string.Join(",", _events.Where(e => e.Seq > after).Select(e => e.Json))}]}}";
        }
    }

    /// <summary>The port browser sources use when it is free.</summary>
    public const int UsualPort = 18764;

    /// <summary>
    /// Serves browser sources on <paramref name="port"/> (0 takes any free port, as tests do). When the port is
    /// busy, like while the last Cuetra is still closing, it tries again for up to <paramref name="waitForPort"/>
    /// before taking another one, which <see cref="FellBackFrom"/> then names.
    /// </summary>
    public AlertOverlay(int port = 0, TimeSpan waitForPort = default)
    {
        var until = Environment.TickCount64 + (long)waitForPort.TotalMilliseconds;
        while (true)
        {
            listener = new(IPAddress.Loopback, port);
            try { listener.Start(); break; }
            catch (SocketException) when (port != 0)
            {
                if (Environment.TickCount64 < until) { Thread.Sleep(250); continue; }
                listener = new(IPAddress.Loopback, 0);
                listener.Start();
                FellBackFrom = port;
                break;
            }
        }
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = Accept(listener, stop.Token);
    }

    /// <summary>The port Cuetra wanted but found busy, so browser sources use <see cref="Port"/> instead. Null when it got it.</summary>
    public int? FellBackFrom { get; }

    /// <summary>Different every time Cuetra starts, so an open page can tell Cuetra restarted and reload itself.</summary>
    public string Boot { get; } = Guid.NewGuid().ToString("N")[..12];

    readonly HashSet<string> _refreshed = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True the first time it is asked about this OBS since Cuetra started: its browser sources may have loaded while Cuetra was closed.</summary>
    public bool FirstTimeSinceStart(string obs) { lock (_refreshed) return _refreshed.Add(obs); }

    /// <summary>The port browser sources use, like 18764.</summary>
    public int Port { get; }

    /// <summary>This PC's own address for its browser sources, always 127.0.0.1.</summary>
    public string LocalUrl => $"http://127.0.0.1:{Port}/";

    /// <summary>
    /// Where browser sources are: this PC's network address while other PCs are let in, so a link
    /// pasted into OBS on another PC works, otherwise 127.0.0.1.
    /// </summary>
    public string Url => _otherPcs && NetworkAddress() is { } ip ? $"http://{ip}:{Port}/" : LocalUrl;

    /// <summary>What Other PCs listens on: every network card. Tests use 127.0.0.1 so Windows Firewall never asks about the test run.</summary>
    internal IPAddress OtherPcsBind { get; set; } = IPAddress.Any;

    /// <summary>True while other PCs on your network can load browser sources.</summary>
    public bool OtherPcs => _otherPcs;

    /// <summary>
    /// Lets other PCs on your network load browser sources, or stops them. Null when it worked,
    /// otherwise what went wrong; this PC keeps working either way.
    /// </summary>
    public string? SetOtherPcs(bool on)
    {
        lock (_listenGate)
        {
            if (on == _otherPcs) return null;
            var old = listener;
            old.Stop();
            var next = new TcpListener(on ? OtherPcsBind : IPAddress.Loopback, Port);
            try { next.Start(); }
            catch (SocketException e)
            {
                next = new TcpListener(IPAddress.Loopback, Port);
                try { next.Start(); } catch (SocketException) { }
                listener = next;
                _ = Accept(next, stop.Token);
                return $"Cuetra could not open port {Port} to other PCs ({e.Message}).";
            }
            listener = next;
            _otherPcs = on;
            _ = Accept(next, stop.Token);
            return null;
        }
    }

    (string? Ip, long At) _address;

    /// <summary>
    /// This PC's address on your home network, like 192.168.1.20: the network card that reaches your
    /// router. Looked up again every 30 seconds in case it changed. Null when there is none.
    /// </summary>
    public string? NetworkAddress()
    {
        var now = Environment.TickCount64;
        if (_address.At != 0 && now - _address.At < 30_000) return _address.Ip;
        string? found = null;
        try
        {
            var cards = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .Where(c => c.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up
                    && c.NetworkInterfaceType is not (System.Net.NetworkInformation.NetworkInterfaceType.Loopback or System.Net.NetworkInformation.NetworkInterfaceType.Tunnel))
                .Select(c => (Props: c.GetIPProperties(), Card: c))
                .ToList();
            static IEnumerable<string> V4(System.Net.NetworkInformation.IPInterfaceProperties p) => p.UnicastAddresses
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !a.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                .Select(a => a.Address.ToString());
            // A card with a router first: virtual cards (Hyper-V, VPNs) usually have none.
            found = cards.Where(c => c.Props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
                .SelectMany(c => V4(c.Props)).FirstOrDefault()
                ?? cards.SelectMany(c => V4(c.Props)).FirstOrDefault();
        }
        catch (System.Net.NetworkInformation.NetworkInformationException) { }
        _address = (found, now);
        return found;
    }

    /// <summary>
    /// The addresses a request may name: this PC as 127.0.0.1 or localhost, and while other PCs are let in,
    /// its own network addresses and name. Anything else is turned away, so a web page can not reach Cuetra
    /// through a made-up name that points here.
    /// </summary>
    /// <summary>True when a page's Origin header is one of Cuetra's own addresses, like http://127.0.0.1:18764.</summary>
    public bool AllowedOrigin(string origin) =>
        Uri.TryCreate(origin.Trim(), UriKind.Absolute, out var u) && u.Scheme == "http" && u.AbsolutePath == "/" && AllowedHost(u.Authority);

    public bool AllowedHost(string host)
    {
        host = host.Trim();
        var colon = host.LastIndexOf(':');
        if (colon <= 0 || !int.TryParse(host[(colon + 1)..], out var port) || port != Port) return false;
        var name = host[..colon].ToLowerInvariant();
        if (name is "127.0.0.1" or "localhost") return true;
        if (!_otherPcs) return false;
        var machine = Environment.MachineName.ToLowerInvariant();
        if (name == machine || name == machine + ".local") return true;
        if (!IPAddress.TryParse(name, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork) return false;
        try
        {
            return System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .SelectMany(c => c.GetIPProperties().UnicastAddresses).Any(a => a.Address.Equals(ip));
        }
        catch (System.Net.NetworkInformation.NetworkInformationException) { return false; }
    }

    volatile string? practiceAlert;

    public void Show(string message, bool practice = false)
    {
        var until = DateTimeOffset.UtcNow.AddSeconds(5).ToUnixTimeMilliseconds();
        var alert = JsonSerializer.Serialize(new { message, until });
        practiceAlert = practice ? alert : null;
        current = alert;
        Interlocked.Exchange(ref _alertUntil, until);
    }

    long _alertUntil;

    /// <summary>True while the built-in alert is on screen, for the block list's "the alert overlay is showing".</summary>
    public bool IsShowing => current != "null" && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() < Interlocked.Read(ref _alertUntil);

    /// <summary>Simulate chat was turned off: an alert one of its quick actions shows goes away.</summary>
    public void HidePracticeAlert()
    {
        if (practiceAlert is not { } alert) return;
        practiceAlert = null;
        Interlocked.CompareExchange(ref current, "null", alert);
    }

    async Task Accept(TcpListener from, CancellationToken token)
    {
        using var slots = new SemaphoreSlim(32);
        try
        {
            while (true)
            {
                await slots.WaitAsync(token).ConfigureAwait(false);
                var client = await from.AcceptTcpClientAsync(token).ConfigureAwait(false);
                _ = Serve(client, slots, token);
            }
        }
        // Closing, or Other PCs switched and this listener was replaced.
        catch (Exception) when (token.IsCancellationRequested || !ReferenceEquals(from, listener)) { }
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
            var request = host.Length == 1 && AllowedHost(host[0][5..]) ? lines[0] : "";
            var target = request.Split(' ') is { Length: 3 } rl ? rl[1] : "";
            string status, type; byte[] body; string extra;
            if (PngTubers is { } tubers && (target == "/pngtuber/live" || target.StartsWith("/pngtuber/live?", StringComparison.Ordinal)))
            {
                timeout.CancelAfter(30000);
                var q = target.IndexOf('?') is var at and >= 0 ? target[(at + 1)..] : "";
                var after = long.TryParse(QueryValue(q, "after"), out var a) ? a : -1;
                (status, type, body) = Text("200 OK", "application/json",
                    await tubers.WaitAsync(QueryValue(q, "avatar"), after, QueryValue(q, "seen"), TimeSpan.FromSeconds(10), timeout.Token).ConfigureAwait(false));
                extra = "Access-Control-Allow-Origin: *\r\n";
            }
            else if (PngTuberLive is { } live && (target == "/pngtuber/live" || target.StartsWith("/pngtuber/live?", StringComparison.Ordinal)))
            {
                timeout.CancelAfter(30000);
                var after = target.IndexOf('?') is var q and >= 0 ? target[(q + 1)..].Split('&').Select(p => p.Split('='))
                    .Where(p => p.Length == 2 && p[0] == "after").Select(p => long.TryParse(p[1], out var a) ? a : -1).DefaultIfEmpty(-1).First() : -1;
                (status, type, body) = Text("200 OK", "application/json", await live(after, timeout.Token).ConfigureAwait(false));
                extra = "Access-Control-Allow-Origin: *\r\n";
            }
            else if (CanvasLiveTarget(target) is { } liveCanvas && (liveCanvas.Widget ? Widgets : Canvases) is { } canvasStore)
            {
                // A canvas browser source waits here until a step or the editor changes something.
                timeout.CancelAfter(30000);
                var ver = await canvasStore.Live.WaitAsync(liveCanvas.After, TimeSpan.FromSeconds(10), timeout.Token).ConfigureAwait(false);
                (status, type, body) = canvasStore.Json(liveCanvas.Id) is { } json
                    ? Text("200 OK", "application/json", json.Insert(1, $"\"ver\":{ver},"))
                    : Text("404 Not Found", "application/json", "{\"missing\":true}");
                extra = "Access-Control-Allow-Origin: *\r\n";
            }
            else if (Dock is { } dock && (target == "/dock" || target.StartsWith("/dock/", StringComparison.Ordinal) || target.StartsWith("/dock?", StringComparison.Ordinal)))
            {
                // The dock sends messages and runs recipes: a longer wait, a body, and no reading from other pages.
                timeout.CancelAfter(30000);
                var req = await ReadDock(stream, buffer, n, headers, request, timeout.Token).ConfigureAwait(false);
                (status, type, body) = req is null ? Text("400 Bad Request", "text/plain", "Bad request") : await dock(req).ConfigureAwait(false);
                extra = "Content-Security-Policy: frame-ancestors 'none'\r\nX-Frame-Options: DENY\r\nReferrer-Policy: no-referrer\r\n";
            }
            else
            {
                (status, type, body) = Route(request);
                extra = "Access-Control-Allow-Origin: *\r\n";
            }
            var head = $"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n{extra}Connection: close\r\nContent-Length: {body.Length}\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), timeout.Token).ConfigureAwait(false);
            await stream.WriteAsync(body, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException) { /* disconnected */ }
        finally { client.Dispose(); if (!token.IsCancellationRequested) slots.Release(); }
    }

    /// <summary>The dock request: line, headers and up to 64 KB of body. Null when it is malformed or too big.</summary>
    static async Task<DockRequest?> ReadDock(NetworkStream stream, byte[] buffer, int read, string headers, string requestLine, CancellationToken ct)
    {
        var end = headers.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        if (end < 0) return null;
        var parts = requestLine.Split(' ');
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in headers[..end].Split("\r\n").Skip(1))
            if (l.IndexOf(':') is var i and > 0) map[l[..i].Trim()] = l[(i + 1)..].Trim();
        const int Most = 64 * 1024;
        var chunked = map.TryGetValue("Transfer-Encoding", out var te) && te.Contains("chunked", StringComparison.OrdinalIgnoreCase);
        var length = map.TryGetValue("Content-Length", out var cl) && int.TryParse(cl, out var len) ? len : 0;
        if (length is < 0 or > Most) return null;
        var raw = new MemoryStream();
        raw.Write(buffer, end + 4, read - end - 4);
        var chunk = new byte[8192];
        // A length: read that much. Chunks: read until the last, empty one.
        while (chunked ? !EndsChunks(raw) : raw.Length < length)
        {
            if (raw.Length > Most + 4096) return null;
            var got = await stream.ReadAsync(chunk, ct).ConfigureAwait(false);
            if (got == 0) return null;
            raw.Write(chunk, 0, got);
        }
        var body = chunked ? Unchunk(raw.ToArray()) : raw.ToArray().AsSpan(0, length).ToArray();
        if (body is null || body.Length > Most) return null;
        var target = parts[1];
        var q = target.IndexOf('?');
        return new DockRequest(parts[0], Uri.UnescapeDataString(q < 0 ? target : target[..q]), q < 0 ? "" : target[(q + 1)..], map, body);
    }

    static bool EndsChunks(MemoryStream raw)
    {
        var b = raw.GetBuffer();
        var n = (int)raw.Length;
        return n >= 5 && b[n - 5] == (byte)'0' && b[n - 4] == '\r' && b[n - 3] == '\n' && b[n - 2] == '\r' && b[n - 1] == '\n';
    }

    /// <summary>Chunked body to plain bytes: size line in hex, the bytes, and so on until size 0. Null when malformed.</summary>
    static byte[]? Unchunk(byte[] raw)
    {
        var body = new MemoryStream();
        var at = 0;
        while (true)
        {
            var eol = Array.IndexOf(raw, (byte)'\n', at);
            if (eol < 0) return null;
            var line = Encoding.ASCII.GetString(raw, at, eol - at).Trim().Split(';')[0];
            if (!int.TryParse(line, System.Globalization.NumberStyles.HexNumber, null, out var size) || size < 0) return null;
            if (size == 0) return body.ToArray();
            at = eol + 1;
            if (at + size > raw.Length) return null;
            body.Write(raw, at, size);
            at += size + 2;
        }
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
            case "/": return Themed("alerts");
            case "/theme.js": return Text("200 OK", "text/javascript", OverlayThemePages.Script);
            case "/theme.json": return ThemeJson(query, preview: false);
            case "/theme-preview": return Text("200 OK", "text/html", OverlayThemePages.Scene);
            case "/theme-preview/theme.json": return ThemeJson(query, preview: true);
            case "/alert": return Text("200 OK", "application/json", current);
            case "/cuetra.js": return Text("200 OK", "text/javascript", Script);
            case "/timer": return Themed("timer");
            case "/credits": return Themed("credits");
            case "/chat": return Themed("chat");
            case "/chat.json": return Text("200 OK", "application/json", JsonSerializer.Serialize(ChatState?.Invoke() ?? new { lines = Array.Empty<object>() }));
            case "/credits.json": return Text("200 OK", "application/json", JsonSerializer.Serialize(CreditsState?.Invoke() ?? new { sections = Array.Empty<object>() }));
            case "/leaderboard": return Themed("leaderboard");
            case "/leaderboard.json": return Text("200 OK", "application/json", JsonSerializer.Serialize(LeaderboardState?.Invoke(query) ?? new { entries = Array.Empty<object>() }));
            case "/voice/captions": return Themed("captions");
            case "/voice.json": return Text("200 OK", "application/json", JsonSerializer.Serialize(SpeechState?.Invoke() ?? new { speaking = false }));
            case "/timers": return Text("200 OK", "application/json", JsonSerializer.Serialize(TimersState?.Invoke() ?? Array.Empty<object>()));
            case "/ads": return Text("200 OK", "text/html", AdsPage);
            case "/captions": return Text("200 OK", "text/html", LiveCaptionsPage);
            case "/captions.json": return Text("200 OK", "application/json", JsonSerializer.Serialize(CaptionsState?.Invoke() ?? new { on = false, lines = Array.Empty<string>(), text = "" }));
            case "/speech-to-text.json": return Text("200 OK", "application/json", JsonSerializer.Serialize(SpeechToTextState?.Invoke() ?? new { text = "" }));
            case "/hype": return Text("200 OK", "text/html", HypePage);
            case "/summary.json": return Text("200 OK", "application/json", JsonSerializer.Serialize(SummaryState?.Invoke() ?? new { found = false }));
            case "/lists.json": return Text("200 OK", "application/json", JsonSerializer.Serialize(ListsState?.Invoke() ?? new { lists = Array.Empty<object>() }));
            case "/live.json": return Text("200 OK", "application/json", JsonSerializer.Serialize(LiveState?.Invoke() ?? new { viewers = 0 }));
            case "/audio.json": return Text("200 OK", "application/json", JsonSerializer.Serialize(AudioState?.Invoke() ?? new { inputs = Array.Empty<object>() }));
            case "/ads.json": return Text("200 OK", "application/json", JsonSerializer.Serialize(AdsState?.Invoke() ?? new { status = "unknown" }));
            case "/pngtuber": return Text("200 OK", "text/html", PngTuberSource.Html);
            case "/pngtuber.json":
                if (PngTubers is { } tubers)
                    return tubers.DataJson(QueryValue(query, "avatar")) is { } data ? Text("200 OK", "application/json", data)
                        : Text("404 Not Found", "application/json", JsonSerializer.Serialize(new { missing = QueryValue(query, "avatar"), avatars = tubers.All.Select(t => t.Avatar.Name) }));
                return Text("200 OK", "application/json", JsonSerializer.Serialize(PngTuberState?.Invoke() ?? new { parts = Array.Empty<object>() }));
            case "/goal": return Themed("goal");
            case "/goals": return Text("200 OK", "application/json", JsonSerializer.Serialize(GoalsState?.Invoke() ?? Array.Empty<object>()));
            case "/events":
                var after = query.Split('&').Select(p => p.Split('=')).Where(p => p.Length == 2 && p[0] == "after")
                    .Select(p => long.TryParse(p[1], out var n) ? n : -1).DefaultIfEmpty(-1).First();
                return Text("200 OK", "application/json", EventsAfter(after));
        }
        if (path.StartsWith("/fonts/", StringComparison.Ordinal) && OverlayFonts.Read(path[7..]) is { } font) return ("200 OK", "font/woff2", font);
        if (path.StartsWith("/theme-preview/", StringComparison.Ordinal) && Themes is { } themes && PageOf(path[15..]) is { } sample)
            return Text("200 OK", "text/html", OverlayThemePages.Dress(sample, path[15..], themes.PreviewCssFor(path[15..]), preview: true));
        if (path.StartsWith("/pngtuber/files/", StringComparison.Ordinal) && (PngTubers is { } avatars ? avatars.FolderFor(QueryValue(query, "avatar")) : PngTuberFolder) is { } tuber
            && File(tuber, path[16..]) is { } picture)
            return ("200 OK", TypeOf(picture), System.IO.File.ReadAllBytes(picture));
        if (path.StartsWith("/o/", StringComparison.Ordinal) && Folder is { } folder && File(folder, path[3..]) is { } file)
            return ("200 OK", TypeOf(file), System.IO.File.ReadAllBytes(file));
        if (path.StartsWith("/canvas/", StringComparison.Ordinal) && Canvases is { } canvases && CanvasRoute(canvases, path[8..]) is { } canvas)
            return canvas;
        if (path.StartsWith("/widget/", StringComparison.Ordinal) && Widgets is { } dataStore && DataRoute(dataStore, path[8..], query) is { } dataWidget)
            return dataWidget;
        if (path.StartsWith("/widget/", StringComparison.Ordinal) && Widgets is { } widgets && CanvasRoute(widgets, path[8..]) is { } widget)
            return widget;
        return Text("404 Not Found", "text/plain", "Not found");
    }

    /// <summary>The canvases made on Overlays > Canvas, each one browser source at /canvas/{id}.</summary>
    public CanvasStore? Canvases { get; set; }

    /// <summary>The Widgets library: widgets made once and placed on many canvases, each also at /widget/{id}.</summary>
    public CanvasStore? Widgets { get; set; }

    /// <summary>What data widgets show. Set by the host.</summary>
    public DataWidgets? DataWidgets { get; set; }

    /// <summary>/widget/{id} and /widget/{id}/data.json for a data widget: its page, and what it shows now. ?preview=1 adds the Try buttons and notes.</summary>
    (string Status, string Type, byte[] Body)? DataRoute(CanvasStore widgets, string rest, string query)
    {
        if (DataWidgets is not { } data) return null;
        var slash = rest.IndexOf('/');
        var id = slash < 0 ? rest : rest[..slash];
        if (widgets.Find(id) is not { } w || !WidgetTypes.Of(w.Type).Data) return null;
        if (slash < 0) return Text("200 OK", "text/html", DataWidgetPage.Html);
        if (rest[(slash + 1)..] == "data.json") return Text("200 OK", "application/json", data.Json(w, QueryValue(query, "preview") == "1"));
        return null;
    }

    /// <summary>/canvas/{id}/live?after=N or /widget/{id}/live?after=N: the canvas once it changes after version N.</summary>
    static (string Id, long After, bool Widget)? CanvasLiveTarget(string target)
    {
        var widget = target.StartsWith("/widget/", StringComparison.Ordinal);
        if (!widget && !target.StartsWith("/canvas/", StringComparison.Ordinal)) return null;
        var q = target.IndexOf('?');
        var path = q < 0 ? target : target[..q];
        if (!path.EndsWith("/live", StringComparison.Ordinal)) return null;
        var id = path[8..^5];
        if (id.Length == 0 || id.Contains('/')) return null;
        return (id, long.TryParse(QueryValue(q < 0 ? "" : target[(q + 1)..], "after"), out var a) ? a : -1, widget);
    }

    /// <summary>/canvas/{id}, its .json, its media, a code layer's page, and a project folder layer's files.</summary>
    static (string Status, string Type, byte[] Body)? CanvasRoute(CanvasStore canvases, string rest)
    {
        var slash = rest.IndexOf('/');
        var id = slash < 0 ? rest : rest[..slash];
        if (slash < 0)
        {
            if (id.EndsWith(".json", StringComparison.Ordinal))
                return canvases.Json(id[..^5]) is { } json ? Text("200 OK", "application/json", json) : Text("404 Not Found", "application/json", "{\"missing\":true}");
            return canvases.Find(id) is not { } found
                ? Text("404 Not Found", "text/plain", $"This {canvases.Noun} is not in Cuetra any more. Make it again on Overlays > Canvas, or remove this browser source.")
                // A widget that shows a Cuetra source or a web page fills the browser source with it.
                : found.Type is { } t && t != WidgetTypes.Layers
                    ? Text("200 OK", "text/html", WidgetFrame(found.Id, WidgetTypes.Src(found)))
                    : Text("200 OK", "text/html", CanvasPage.Html);
        }
        var tail = rest[(slash + 1)..];
        if (tail.StartsWith("media/", StringComparison.Ordinal) && canvases.MediaFile(id, tail) is { } media)
            return ("200 OK", TypeOf(media), System.IO.File.ReadAllBytes(media));
        if (tail.StartsWith("code/", StringComparison.Ordinal) && canvases.CodePage(id, tail[5..]) is { } code)
            return Text("200 OK", "text/html", code);
        if (tail.StartsWith("files/", StringComparison.Ordinal) && canvases.WidgetFile(id, tail[6..]) is { } own)
            return ("200 OK", TypeOf(own), System.IO.File.ReadAllBytes(own));
        if (tail.StartsWith("folder/", StringComparison.Ordinal))
        {
            var parts = tail[7..].Split('/', 2);
            if (canvases.FolderFile(id, parts[0], parts.Length > 1 ? parts[1] : "") is { } file)
                return ("200 OK", TypeOf(file), System.IO.File.ReadAllBytes(file));
        }
        return null;
    }

    /// <summary>
    /// A widget's own browser source when it is a Cuetra source, a web page or your page: that page, full size.
    /// It waits on the widget's live link, so turning the widget off fades it out and on fades it back in. The page
    /// inside hears it too, as a message {cuetra: "widget", on: true or false}, for its own slide in or out.
    /// </summary>
    static string WidgetFrame(string id, string? src) => src is null
        ? "<!DOCTYPE html><html><body style=\"margin:0;background:transparent\"></body></html>"
        : "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><style>html,body{margin:0;height:100%;overflow:hidden;background:transparent}"
          + "iframe{border:0;width:100%;height:100%;display:block;background:transparent;}iframe.off{opacity:0}</style></head>"
          + $"<body><iframe id=\"w\" src=\"{System.Net.WebUtility.HtmlEncode(src)}\" allow=\"autoplay\"></iframe>"
          + "<script>(function(){var f=document.getElementById('w'),ver=-1,on=null;"
          + "function tell(){try{f.contentWindow.postMessage({cuetra:'widget',on:on},'*')}catch(e){}}"
          + "f.addEventListener('load',function(){if(on!==null)tell()});"
          + $"function ask(){{fetch('/widget/{Uri.EscapeDataString(id)}/live?after='+ver,{{cache:'no-store'}}).then(function(r){{return r.json()}}).then(function(d){{"
          + "if(d.missing){setTimeout(ask,3000);return}ver=d.ver;f.style.transition='opacity '+(d.fade==null?0.4:d.fade)+'s ease';var now=d.on!==false;if(now!==on){on=now;f.classList.toggle('off',!on);tell()}ask()"
          + "}).catch(function(){setTimeout(ask,2000)})}ask()})();</script></body></html>";

    /// <summary>The page behind an overlay id from OverlayTheme.Overlays.</summary>
    static string? PageOf(string overlay) => overlay switch
    {
        "alerts" => Page, "timer" => TimerPage, "credits" => CreditsPage, "chat" => ChatPage,
        "leaderboard" => LeaderboardPage, "captions" => CaptionsPage, "goal" => GoalPage, _ => null,
    };

    (string Status, string Type, byte[] Body) Themed(string overlay) => Text("200 OK", "text/html",
        OverlayThemePages.Dress(PageOf(overlay)!, overlay, Themes?.CssFor(overlay) ?? ("", "")));

    /// <summary>What an open page asks twice a second: the mark of its look, and the CSS only when it is not the look the page has.</summary>
    (string Status, string Type, byte[] Body) ThemeJson(string query, bool preview)
    {
        string Asked(string name) => query.Split('&').Where(p => p.StartsWith(name + "=", StringComparison.Ordinal)).Select(p => Uri.UnescapeDataString(p[(name.Length + 1)..])).FirstOrDefault() ?? "";
        var overlay = Asked("for");
        // Cuetra is still opening: keep the look the page has.
        var (rev, css) = Themes is not { } t ? (Asked("rev"), "") : preview ? t.PreviewCssFor(overlay) : t.CssFor(overlay);
        return Text("200 OK", "application/json", JsonSerializer.Serialize(new { rev, css = rev == Asked("rev") ? null : css }));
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
        ".apng" => "image/apng",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".mp3" => "audio/mpeg",
        ".wav" => "audio/wav",
        ".ogg" => "audio/ogg",
        ".webm" => "video/webm",
        ".mp4" or ".m4v" => "video/mp4",
        ".mov" => "video/quicktime",
        ".m4a" or ".aac" => "audio/mp4",
        ".flac" => "audio/flac",
        ".bmp" => "image/bmp",
        ".woff2" => "font/woff2",
        ".woff" => "font/woff",
        ".ttf" => "font/ttf",
        _ => "application/octet-stream",
    };

    /// <summary>The script pages include with &lt;script src="/cuetra.js"&gt;. Cuetra.on(name, fn) and Cuetra.onAny(fn).</summary>
    const string Script = """
        (function(){
          const handlers = {}, any = [];
          let after = -1, boot = null;
          window.Cuetra = {
            on(name, fn) { (handlers[name] = handlers[name] || []).push(fn); },
            onAny(fn) { any.push(fn); }
          };
          function deliver(e) {
            for (const fn of handlers[e.event] || []) try { fn(e.data, e); } catch (x) { console.error(x); }
            for (const fn of any) try { fn(e.event, e.data, e); } catch (x) { console.error(x); }
          }
          // In Cuetra's Overlays workspace preview, events come from the preview instead.
          if (window.__cuetraPreview) { window.__cuetraPreview.attach(deliver); return; }
          async function poll() {
            try {
              const r = await (await fetch('/events?after=' + after, { cache: 'no-store' })).json();
              // Cuetra restarted: load the page again, so it starts from Cuetra's chat, settings and data as they are now.
              if (boot && r.boot && r.boot !== boot) { location.reload(); return; }
              boot = r.boot || boot;
              if (r.seq < after) { after = r.seq; return; }
              if (after >= 0) for (const e of r.events) deliver(e);
              after = r.seq;
            } catch (x) { } finally { setTimeout(poll, 150); }
          }
          poll();
        })();
        """;

    /// <summary>
    /// A ready timer for a browser source: /timer?id=subathon. Optional: size (pixels), color, font,
    /// align (left, center, right), done (text shown at zero). Counts by itself between updates.
    /// To restyle it fully, copy it into UserData/Overlays.
    /// </summary>
    const string CaptionsPage = """
        <!doctype html>
        <meta charset="utf-8">
        <title>Cuetra captions</title>
        <style>
          html, body { margin: 0; height: 100%; background: transparent; overflow: hidden; }
          #c { position: absolute; left: 0; right: 0; bottom: 0; padding: 16px 24px; text-align: var(--align, center);
               font: 600 var(--size, 36px)/1.3 var(--font, system-ui, sans-serif); color: var(--color, white);
               text-shadow: 0 2px 8px rgba(0,0,0,.7); opacity: 0; transform: translateY(8px); transition: opacity .25s, transform .25s; }
          #c.on { opacity: 1; transform: none; }
          #c.box span.t { background: rgba(0,0,0,.6); padding: .1em .35em; border-radius: .25em; box-decoration-break: clone; -webkit-box-decoration-break: clone; }
          #w { display: block; font-size: .6em; font-weight: 700; margin-bottom: .2em; }
        </style>
        <div id="c"><span id="w"></span><span class="t" id="t"></span></div>
        <script src="/cuetra.js"></script>
        <script>
          const q = new URLSearchParams(location.search), c = document.getElementById('c'), w = document.getElementById('w'), t = document.getElementById('t');
          if (q.get('size')) c.style.setProperty('--size', q.get('size') + 'px');
          if (q.get('color')) CuetraTheme.color(c, q.get('color').match(/^[0-9a-f]{3,8}$/i) ? '#' + q.get('color') : q.get('color'));
          if (q.get('font')) c.style.setProperty('--font', q.get('font'));
          if (q.get('align')) c.style.setProperty('--align', q.get('align'));
          if (q.get('box') !== '0') c.classList.add('box');
          const showName = q.get('name') !== '0';
          const theme = window.CuetraTheme;
          let last = null;
          function take(s) {
            last = s;
            if (!s || !s.speaking) { c.classList.remove('on'); return; }
            t.textContent = s.part || s.text;
            w.textContent = showName ? [s.user, s.voice].filter(Boolean).join(' \u00b7 ') : '';
            w.style.color = theme.readable(s.color) || 'inherit';
            c.classList.add('on');
          }
          fetch('/voice.json', { cache: 'no-store' }).then(r => r.json()).then(take).catch(() => {});
          Cuetra.on('speech', take);
          theme.onChange(() => take(last));
        </script>
        """;

    const string TimerPage = """
        <!doctype html>
        <meta charset="utf-8">
        <title>Cuetra timer</title>
        <style>
          html, body { margin: 0; background: transparent; }
          #t { font: 700 var(--size, 72px) var(--font, system-ui, sans-serif); color: var(--color, white);
               text-align: var(--align, left); text-shadow: 0 2px 8px rgba(0,0,0,.6); font-variant-numeric: tabular-nums; }
          #t.paused { opacity: .7; }
        </style>
        <div id="t"></div>
        <script src="/cuetra.js"></script>
        <script>
          const q = new URLSearchParams(location.search), el = document.getElementById('t'), id = (q.get('id') || '').toLowerCase();
          if (q.get('size')) el.style.setProperty('--size', q.get('size') + 'px');
          if (q.get('color')) CuetraTheme.color(el, q.get('color').match(/^[0-9a-f]{3,8}$/i) ? '#' + q.get('color') : q.get('color'));
          if (q.get('font')) el.style.setProperty('--font', q.get('font'));
          if (q.get('align')) el.style.setProperty('--align', q.get('align'));
          let timer = null, skew = 0;
          const theme = window.CuetraTheme;
          function fmt(s) {
            s = Math.max(0, Math.ceil(s - 0.0001));
            const d = Math.floor(s / 86400), h = Math.floor(s % 86400 / 3600), m = Math.floor(s % 3600 / 60), x = s % 60;
            const p = n => String(n).padStart(2, '0');
            return d > 0 ? `${d}d ${h}:${p(m)}:${p(x)}` : h > 0 ? `${h}:${p(m)}:${p(x)}` : `${m}:${p(x)}`;
          }
          // A theme draws a box around the text, and gives digits one width so the box does not wobble.
          function show(text) {
            if (!theme.on) { el.textContent = text; return; }
            if (el.firstElementChild && el.textContent === text) return;
            const box = document.createElement('span'), clock = /^[\dd: ]+$/.test(text);
            for (const c of text) {
              if (clock && /\d/.test(c)) box.appendChild(document.createElement('i')).textContent = c;
              else box.append(c);
            }
            el.replaceChildren(box);
          }
          function take(t) { if ((t.id || '').toLowerCase() !== id) return; timer = t; skew = t.now - Date.now(); draw(); }
          function draw() {
            if (!timer) { show(id ? '' : 'Add ?id=your-timer to the address'); return; }
            const now = Date.now() + skew;
            let text = timer.display;
            if (timer.state === 'running' && timer.endsAt) text = fmt((timer.endsAt - now) / 1000);
            else if (timer.state === 'running' && timer.startedAt) text = fmt((now - timer.startedAt) / 1000);
            if (timer.mode === 'countdown' && q.get('done') && (timer.state === 'finished' || (timer.endsAt && timer.endsAt <= now))) text = q.get('done');
            show(text);
            el.className = timer.state === 'paused' ? 'paused' : '';
          }
          fetch('/timers', { cache: 'no-store' }).then(r => r.json()).then(all => all.forEach(take)).catch(() => {});
          Cuetra.on('timer', take);
          theme.onChange(draw);
          setInterval(draw, 200);
        </script>
        """;

    /// <summary>
    /// A goal bar for a browser source: /goal?id=sub-goal. Optional: size (text pixels), color (the text), bar
    /// (the filled part), font, align, title (0 hides the name), numbers (0 hides them), percent (1 shows it).
    /// Its look can be set from outside with the --cuetra-... values. A bar color picked for the goal or in the
    /// address comes before those, and the goal's usual color after. The bar moves the way GoalBarMotion
    /// says: 600 ms ease out, a short glow going up and a bigger one when reached, and no motion at all
    /// when the viewer's system asks for reduced motion.
    /// </summary>
    /// <summary>
    /// Your Twitch ads for a browser source: /ads. Shows "Ad in 1:30" before an ad and "Back in 0:45" during
    /// one, counting by itself. Optional: before (seconds ahead to start showing, 300; 0 hides the warning),
    /// soon and running (the words, {time} is the countdown), size, color, font.
    /// </summary>
    const string AdsPage = """
        <!doctype html>
        <meta charset="utf-8">
        <title>Cuetra ads</title>
        <style>
          html, body { margin: 0; background: transparent; overflow: hidden; }
          #a { display: inline-block; margin: 10px; padding: .3em .7em; font: 700 var(--size, 32px)/1.3 var(--font, system-ui, sans-serif); color: var(--color, white);
               text-shadow: 0 2px 6px rgba(0,0,0,.7); font-variant-numeric: tabular-nums; }
        </style>
        <div id="a" hidden></div>
        <script src="/cuetra.js"></script>
        <script>
          const q = new URLSearchParams(location.search), a = document.getElementById("a");
          const before = Number(q.get("before") ?? 300), soon = q.get("soon") || "Ad in {time}", running = q.get("running") || "Back in {time}";
          if (q.get("size")) a.style.setProperty("--size", q.get("size") + "px");
          if (q.get("color")) a.style.setProperty("--color", /^[0-9a-f]{3,8}$/i.test(q.get("color")) ? "#" + q.get("color") : q.get("color"));
          if (q.get("font")) a.style.setProperty("--font", q.get("font"));
          let s = null, skew = 0;
          const clock = ms => { const t = Math.max(0, Math.ceil(ms / 1000)); const h = Math.floor(t / 3600), m = Math.floor(t % 3600 / 60), x = t % 60;
            return (h ? h + ":" + String(m).padStart(2, "0") : m) + ":" + String(x).padStart(2, "0"); };
          function take(state) { s = state; skew = state.now - Date.now(); draw(); }
          function draw() {
            const now = Date.now() + skew;
            let text = "";
            if (s && s.endsAt && s.endsAt > now) text = running.replace("{time}", clock(s.endsAt - now));
            else if (s && s.nextAdAt && s.nextAdAt > now && s.nextAdAt - now <= before * 1000) text = soon.replace("{time}", clock(s.nextAdAt - now));
            a.textContent = text;
            a.hidden = text === "";
          }
          const read = () => fetch("/ads.json", { cache: "no-store" }).then(r => r.json()).then(take).catch(() => {});
          read();
          setInterval(read, 30000);
          setInterval(draw, 250);
          Cuetra.on("ads", take);
        </script>
        """;

    /// <summary>Live captions: the last lines you said, each fading after ?hold= seconds (8). ?size=, ?color=, ?font=, ?lines=.</summary>
    const string LiveCaptionsPage = """
        <!doctype html>
        <meta charset="utf-8">
        <title>Cuetra captions</title>
        <style>
          html, body { margin: 0; background: transparent; overflow: hidden; }
          #c { position: absolute; left: 0; right: 0; bottom: 0; padding: 12px; display: flex; flex-direction: column; align-items: center; gap: 6px;
               font: 700 var(--size, 34px)/1.25 var(--font, system-ui, sans-serif); color: var(--color, white); }
          #c div { max-width: 90%; padding: .15em .5em; border-radius: .3em; background: rgba(0,0,0,.6); text-align: center; transition: opacity .6s; }
          #c div.gone { opacity: 0; }
        </style>
        <div id="c"></div>
        <script src="/cuetra.js"></script>
        <script>
          const q = new URLSearchParams(location.search), c = document.getElementById("c");
          const hold = Number(q.get("hold") ?? 8) * 1000, most = Number(q.get("lines") ?? 2);
          if (q.get("size")) c.style.setProperty("--size", q.get("size") + "px");
          if (q.get("color")) c.style.setProperty("--color", /^[0-9a-f]{3,8}$/i.test(q.get("color")) ? "#" + q.get("color") : q.get("color"));
          if (q.get("font")) c.style.setProperty("--font", q.get("font"));
          let shown = [], gen = 0;
          // The line being said shows live as it grows, and stays until it is finished.
          function take(s) {
            const all = (s.lines || []).concat(s.partial ? [s.partial] : []);
            const lines = all.slice(-most);
            if (!s.on || lines.length === 0) { c.replaceChildren(); shown = []; return; }
            if (lines.join("\n") === shown.join("\n")) return;
            shown = lines;
            c.replaceChildren(...lines.map(t => { const d = document.createElement("div"); d.textContent = t; return d; }));
            const g = ++gen;
            setTimeout(() => { if (g === gen) for (const d of c.children) d.classList.add("gone"); }, hold);
          }
          fetch("/captions.json", { cache: "no-store" }).then(r => r.json()).then(take).catch(() => {});
          Cuetra.on("captions", take);
        </script>
        """;

    /// <summary>A bar that fills as chat speeds up. ?color=, ?width= and ?height= change it; ?label=0 hides the words.</summary>
    const string HypePage = """
        <!doctype html>
        <meta charset="utf-8">
        <title>Cuetra hype</title>
        <style>
          html, body { margin: 0; background: transparent; overflow: hidden; font: 700 18px/1.3 var(--font, system-ui, sans-serif); color: white; }
          #h { margin: 10px; width: var(--width, 400px); }
          #bar { height: var(--height, 18px); border-radius: 999px; background: rgba(0,0,0,.45); overflow: hidden; }
          #fill { height: 100%; width: 0; border-radius: inherit; background: var(--color, #FF3B6B); transition: width .8s cubic-bezier(.2,.8,.2,1); }
          #l { margin-top: 4px; text-shadow: 0 2px 6px rgba(0,0,0,.7); font-variant-numeric: tabular-nums; }
        </style>
        <div id="h"><div id="bar"><div id="fill"></div></div><div id="l"></div></div>
        <script src="/cuetra.js"></script>
        <script>
          const q = new URLSearchParams(location.search), h = document.getElementById("h"), fill = document.getElementById("fill"), l = document.getElementById("l");
          if (q.get("color")) h.style.setProperty("--color", /^[0-9a-f]{3,8}$/i.test(q.get("color")) ? "#" + q.get("color") : q.get("color"));
          if (q.get("width")) h.style.setProperty("--width", q.get("width") + "px");
          if (q.get("height")) h.style.setProperty("--height", q.get("height") + "px");
          if (q.get("font")) h.style.setProperty("--font", q.get("font"));
          if (q.get("label") === "0") l.hidden = true;
          function take(s) { fill.style.width = Math.round((s.hype || 0) * 100) + "%"; l.textContent = "Hype " + Math.round((s.hype || 0) * 100) + "%  " + (s.chatPerMinute || 0) + " a minute"; }
          const read = () => fetch("/live.json", { cache: "no-store" }).then(r => r.json()).then(take).catch(() => {});
          read();
          setInterval(read, 30000);
          Cuetra.on("live", take);
        </script>
        """;

    const string GoalPage = """
        <!doctype html>
        <meta charset="utf-8">
        <title>Cuetra goal</title>
        <style>
          html, body { margin: 0; background: transparent; overflow: hidden; }
          #g { margin: 10px; padding: .35em .6em .5em; font: 700 var(--size, 28px)/1.3 var(--font, var(--cuetra-font, system-ui, sans-serif)); color: var(--color, var(--cuetra-text, white)); text-shadow: var(--cuetra-outline, 0 2px 6px rgba(0,0,0,.7)); background: var(--cuetra-box, transparent); border-radius: var(--cuetra-corners, 0); --fill: var(--bar, var(--cuetra-accent, var(--usual, #ff6b4a))); }
          #top { display: flex; gap: .6em; align-items: baseline; margin-bottom: .3em; }
          #n { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
          #v { margin-left: auto; white-space: nowrap; font-variant-numeric: tabular-nums; }
          #bar { height: .7em; border-radius: 1em; background: var(--cuetra-line, rgba(10,12,18,.65)); overflow: hidden; }
          #fill { position: relative; height: 100%; width: 0; min-width: .7em; border-radius: inherit; background: var(--fill); transition: width 600ms cubic-bezier(.33, 1, .68, 1); }
          #fill::after { content: ""; position: absolute; inset: 0; border-radius: inherit; background: #fff; opacity: 0; pointer-events: none; }
          #g.still #fill { transition: none; }
          #g.up #fill::after { animation: up 700ms ease-out; }
          #g.reach #fill::after { animation: reach 1100ms ease-out; }
          @keyframes up { 25% { opacity: .35; } to { opacity: 0; } }
          @keyframes reach { 25% { opacity: .6; } to { opacity: 0; } }
          @media (prefers-reduced-motion: reduce) { #fill { transition: none; } #fill::after { animation: none !important; } }
          #g.empty #fill { min-width: 0; }
          #g.center #top { justify-content: center; } #g.center #v { margin-left: 0; }
          #g.paused #fill { opacity: .55; }
          #g.done #bar { box-shadow: 0 0 .5em var(--fill); }
        </style>
        <div id="g" class="still" hidden><div id="top"><span id="n"></span><span id="v"></span></div><div id="bar"><div id="fill"></div></div></div>
        <div id="help" style="font:600 20px system-ui,sans-serif;color:white;text-shadow:0 2px 6px black"></div>
        <script src="/cuetra.js"></script>
        <script>
          const q = new URLSearchParams(location.search), $ = i => document.getElementById(i), g = $("g"), id = (q.get("id") || "").toLowerCase();
          const color = c => /^[0-9a-f]{3,8}$/i.test(c) ? "#" + c : c;
          if (q.get("size")) g.style.setProperty("--size", q.get("size") + "px");
          if (q.get("color")) CuetraTheme.color(g, color(q.get("color")));
          if (q.get("font")) g.style.setProperty("--font", q.get("font"));
          if (q.get("align") === "center") g.classList.add("center");
          let shown = null;   // the fill last drawn, in percent; null until the first draw, which does not move
          function glow(name) {
            g.classList.remove("up", "reach");
            void g.offsetWidth;   // starts the glow again if it was still running
            g.classList.add(name);
          }
          function take(s) {
            if ((s.id || "").toLowerCase() !== id) return;
            $("help").textContent = "";
            g.hidden = s.state === "deleted";
            if (g.hidden) return;
            const bar = q.get("bar") || (s.colorPicked ? s.color : "");
            g.style.setProperty("--usual", s.color);
            if (bar) g.style.setProperty("--bar", color(bar)); else g.style.removeProperty("--bar");
            $("n").textContent = q.get("title") === "0" ? "" : q.get("title") || s.name;
            $("v").textContent = [q.get("numbers") === "0" ? "" : s.display, q.get("percent") === "1" ? s.percent + "%" : ""].filter(Boolean).join("  ");
            const pct = Math.max(0, Math.min(100, s.target > 0 ? s.value / s.target * 100 : 0));
            // A width change while the bar is still moving bends toward the new value: CSS starts from where it is.
            $("fill").style.width = pct + "%";
            if (shown === null) requestAnimationFrame(() => requestAnimationFrame(() => g.classList.remove("still")));
            else if (pct > shown) glow(pct >= 100 ? "reach" : "up");
            shown = pct;
            g.classList.toggle("empty", !(s.value > 0));
            g.classList.toggle("paused", s.state === "paused");
            g.classList.toggle("done", s.reached);
          }
          const read = help => fetch("/goals", { cache: "no-store" }).then(r => r.json()).then(all => { all.forEach(take); if (help && g.hidden) $("help").textContent = id ? "Cuetra has no goal called " + id : "Add ?id=your-goal to the address"; }).catch(() => {});
          read(true);
          setInterval(read, 15000);   // OBS keeps the page open while Cuetra restarts, and a goal can start over then
          Cuetra.on("goal", take);
        </script>
        """;

    /// <summary>
    /// Rolling credits for a browser source: /credits. Follows the Credits widget on Overlays > Canvas; the address can
    /// override title (the first line), speed (pixels a second), size (name size in pixels), color,
    /// font, loop (true starts over at the end) and wait (true: blank until a Roll credits step).
    /// Reads the credits and settings again each time it starts.
    /// </summary>
    const string CreditsPage = """
        <!doctype html>
        <meta charset="utf-8">
        <title>Cuetra credits</title>
        <style>
          html, body { margin: 0; height: 100%; overflow: hidden; background: transparent; }
          #roll { position: absolute; left: 0; right: 0; text-align: center; color: var(--color, white);
                  font-family: var(--font, system-ui, sans-serif); text-shadow: 0 2px 8px rgba(0,0,0,.7); will-change: transform; }
          h1 { font-size: calc(var(--size, 34px) * 1.6); margin: 0 0 1.2em; }
          h2 { font-size: calc(var(--size, 34px) * 0.8); text-transform: uppercase; letter-spacing: .12em; opacity: .8; margin: 2.2em 0 .6em; }
          p { font-size: var(--size, 34px); font-weight: 600; margin: .25em 0; }
          p small { font-weight: 400; opacity: .75; font-size: .7em; margin-left: .4em; }
        </style>
        <div id="roll"></div>
        <script src="/cuetra.js"></script>
        <script>
          const q = new URLSearchParams(location.search), roll = document.getElementById('roll');
          let speed = 50, loop = true;
          if (q.get('color')) CuetraTheme.color(document.body, q.get('color').match(/^[0-9a-f]{3,8}$/i) ? '#' + q.get('color') : q.get('color'));
          if (q.get('font')) document.body.style.setProperty('--font', q.get('font'));
          const esc = t => String(t).replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
          let y = 0, last = 0, running = false;
          async function load() {
            try { return await (await fetch('/credits.json', { cache: 'no-store' })).json(); } catch (x) { return {}; }
          }
          async function start(data) {
            data = data || await load();
            const sections = data.sections || [], look = data.look || {};
            speed = Math.max(5, Number(q.get('speed')) || look.speed || 50);
            loop = q.has('loop') ? q.get('loop') !== 'false' : look.loop !== false;
            document.body.style.setProperty('--size', (Number(q.get('size')) || look.size || 34) + 'px');
            let html = `<h1>${esc(q.get('title') || look.title || 'Thanks for watching')}</h1>`;
            for (const s of sections) {
              html += `<h2>${esc(s.title)}</h2>`;
              for (const e of s.entries) html += `<p>${esc(e.name)}${s.amountWord && e.amount > 0 ? `<small>${Number(e.amount).toLocaleString()} ${esc(s.amountWord)}</small>` : ''}</p>`;
            }
            if (sections.length === 0) html += '<p>Thanks to everyone who stopped by</p>';
            roll.innerHTML = html;
            y = innerHeight; last = 0; running = true;
            requestAnimationFrame(step);
          }
          function step(t) {
            if (!running) return;
            if (last) y -= speed * (t - last) / 1000;
            last = t;
            roll.style.transform = `translateY(${y}px)`;
            if (y < -roll.offsetHeight) { running = false; if (loop) setTimeout(start, 1500); return; }
            requestAnimationFrame(step);
          }
          Cuetra.on('credits.roll', () => { running = false; setTimeout(start, 50); });
          load().then(data => {
            const wait = q.has('wait') ? q.get('wait') === 'true' : (data.look || {}).wait === true;
            if (!wait) start(data);
          });
        </script>
        """;

    /// <summary>
    /// Chat for a browser source: /chat. Follows the Chat overlay widget on Overlays > Canvas; the address can override
    /// max (lines), fade (seconds, 0 never), size (pixels), bg (0 for no box) and align (left or right).
    /// </summary>
    const string ChatPage = """
        <!doctype html>
        <meta charset="utf-8">
        <title>Cuetra chat</title>
        <style>
          html, body { margin: 0; height: 100%; overflow: hidden; background: transparent; }
          #list { position: absolute; left: 0; right: 0; bottom: 0; padding: 12px; display: flex; flex-direction: column; gap: 6px;
                  font: 500 var(--size, 22px)/1.35 var(--font, system-ui, sans-serif); color: #fff; align-items: var(--align, flex-start); }
          .l { max-width: 100%; padding: .25em .55em; border-radius: .45em; text-shadow: 0 1px 4px rgba(0,0,0,.8);
               overflow-wrap: anywhere; transition: opacity .6s, transform .35s; animation: in .3s ease-out; }
          .bg .l { background: rgba(14,16,22,.72); text-shadow: none; }
          .l.out { opacity: 0; }
          .ev { border-left: .22em solid var(--ev, #9b7bff); font-weight: 650; }
          .ev .said { display: block; font-weight: 400; opacity: .85; }
          .n { font-weight: 700; margin-right: .35em; }
          .p { display: inline-block; width: .55em; height: .55em; border-radius: 50%; margin-right: .4em; vertical-align: .08em; }
          .b, .e { height: 1.15em; vertical-align: -.22em; }
          .b { margin-right: .2em; }
          .g { display: block; height: 5em; margin: .2em 0 .1em; }
          .g img, .g canvas { height: 5em; width: auto; max-width: 100%; object-fit: contain; border-radius: .3em; }
          @keyframes in { from { opacity: 0; transform: translateY(.4em); } }
          @keyframes fadein { from { opacity: 0; } }
          @keyframes popin { from { opacity: 0; transform: scale(.6); } 70% { transform: scale(1.06); } }
          .enter-fade .l { animation-name: fadein; animation-duration: .45s; }
          .enter-pop .l { animation-name: popin; animation-duration: .35s; transform-origin: left center; }
          .enter-none .l { animation: none; }
        </style>
        <div id="list"></div>
        <script src="/cuetra.js"></script>
        <script>
          const q = new URLSearchParams(location.search), list = document.getElementById('list');
          const platformColor = { twitch: '#9146ff', youtube: '#ff3b3b', kick: '#53fc18' };
          const eventColor = { raid: '#ff8a3d', follow: '#4cc38a', money: '#f5c542', membership: '#ff5fa2', reward: '#3db8ff', sub: '#9b7bff' };
          let s = { max: 12, fade: 30, size: 22, badges: true, platform: true, background: true };
          const esc = t => String(t ?? '').replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
          const theme = window.CuetraTheme;
          const safeUrl = u => /^https:\/\//i.test(u || '') ? esc(u) : '';
          function apply(next) {
            s = Object.assign(s, next || {});
            if (q.get('max')) s.max = Number(q.get('max')) || s.max;
            if (q.get('fade')) s.fade = Number(q.get('fade'));
            if (q.get('size')) s.size = Number(q.get('size')) || s.size;
            if (q.get('bg')) s.background = q.get('bg') !== '0';
            document.body.style.setProperty('--size', s.size + 'px');
            if (q.get('font')) document.body.style.setProperty('--font', q.get('font'));
            if (q.get('align') === 'right') document.body.style.setProperty('--align', 'flex-end');
            list.classList.toggle('bg', !!s.background);
            for (const e of ['slide', 'fade', 'pop', 'none']) list.classList.toggle('enter-' + e, (q.get('enter') || s.enter || 'slide') === e);
            trim();
          }
          function trim() { while (list.children.length > s.max) list.firstElementChild.remove(); }
          function add(l) {
            if (!l || document.getElementById('m-' + l.Id)) return;
            const age = (Date.now() - l.At) / 1000;
            if (s.fade > 0 && age > s.fade) return;
            const d = document.createElement('div');
            d.className = 'l' + (l.Kind === 'event' ? ' ev' : '');
            d.id = 'm-' + l.Id;
            let html = '';
            if (l.Kind === 'event') {
              d.style.setProperty('--ev', eventColor[l.EventKind] || '#9b7bff');
              for (const p of l.Parts) html += p.Said ? `<span class="said">${esc(p.Text)}</span>` : esc(p.Text);
            } else {
              if (s.platform && platformColor[l.Platform]) html += `<span class="p" style="background:${platformColor[l.Platform]}"></span>`;
              if (s.badges) for (const b of l.Badges || []) if (safeUrl(b)) html += `<img class="b" src="${safeUrl(b)}">`;
              const color = /^#[0-9a-f]{3,8}$/i.test(l.Color || '') ? l.Color : '#c8b6ff';
              html += `<span class="n" data-color="${color}" style="color:${theme.readable(color)}">${esc(l.Name)}</span>`;
              for (const p of l.Parts) html += p.Gif && safeUrl(p.Emote) ? `<span class="g"><img class="${p.Gif === 'still' ? 'still' : ''}" src="${safeUrl(p.Emote)}" alt="${esc(p.Text)}" data-name="${esc(p.Text)}"></span>`
                : p.Emote && safeUrl(p.Emote) ? `<img class="e" src="${safeUrl(p.Emote)}" alt="${esc(p.Text)}">` : esc(p.Text);
            }
            d.innerHTML = html;
            // GIFs keep a fixed height, so lines do not jump. Still shows the first frame; one that will not load shows its name.
            for (const i of d.querySelectorAll('.g img')) {
              if (i.classList.contains('still')) {
                i.style.visibility = 'hidden';
                i.addEventListener('load', () => { const c = document.createElement('canvas'); c.width = i.naturalWidth; c.height = i.naturalHeight; c.getContext('2d').drawImage(i, 0, 0); i.replaceWith(c); }, { once: true });
              }
              i.addEventListener('error', () => i.parentElement.replaceWith(document.createTextNode('GIF: ' + i.dataset.name)), { once: true });
            }
            list.appendChild(d);
            trim();
            if (s.fade > 0) setTimeout(() => { d.classList.add('out'); setTimeout(() => d.remove(), 700); }, Math.max(0, s.fade - age) * 1000);
          }
          function drop(r) { for (const id of (r && r.ids) || []) document.getElementById('m-' + id)?.remove(); }
          fetch('/chat.json', { cache: 'no-store' }).then(r => r.json()).then(st => { apply(st.settings); (st.lines || []).forEach(add); }).catch(() => apply());
          Cuetra.on('chat.line', add);
          Cuetra.on('chat.removed', drop);
          Cuetra.on('chat.cleared', drop);
          Cuetra.on('chat.settings', apply);
          // Simulate chat ended: the lines from before it are back in /chat.json, even ones that had scrolled away.
          Cuetra.on('chat.reload', () => { list.replaceChildren(); fetch('/chat.json', { cache: 'no-store' }).then(r => r.json()).then(st => { apply(st.settings); (st.lines || []).forEach(add); }).catch(() => {}); });
          theme.onChange(() => list.querySelectorAll('.n').forEach(n => n.style.color = theme.readable(n.dataset.color)));
        </script>
        """;

    /// <summary>
    /// Leaderboard for a browser source: /leaderboard. Optional: stat (messages, bits, watch, ...),
    /// count (1 to 25, 10), period (all, stream, today, week, month, year), present (1 for who is in
    /// chat now), name (for uses of one command), title, size, color, font, align.
    /// </summary>
    const string LeaderboardPage = """
        <!doctype html>
        <meta charset="utf-8">
        <title>Cuetra leaderboard</title>
        <style>
          html, body { margin: 0; background: transparent; }
          #box { padding: 12px 16px; color: var(--color, white); font: 600 var(--size, 28px)/1.35 var(--font, system-ui, sans-serif);
                 text-align: var(--align, left); text-shadow: 0 2px 8px rgba(0,0,0,.7); }
          h1 { font-size: .7em; font-weight: 700; letter-spacing: .08em; text-transform: uppercase; opacity: .8; margin: 0 0 .5em; }
          ol { margin: 0; padding: 0; list-style: none; }
          li { display: flex; gap: .6em; margin: .2em 0; }
          .n { opacity: .6; min-width: 1.6em; }
          .v { margin-left: auto; font-variant-numeric: tabular-nums; opacity: .9; }
        </style>
        <div id="box"><h1 id="title"></h1><ol id="list"></ol></div>
        <script src="/cuetra.js"></script>
        <script>
          const q = new URLSearchParams(location.search), box = document.getElementById('box'), title = document.getElementById('title'), list = document.getElementById('list');
          if (q.get('size')) box.style.setProperty('--size', q.get('size') + 'px');
          if (q.get('color')) CuetraTheme.color(box, q.get('color').match(/^[0-9a-f]{3,8}$/i) ? '#' + q.get('color') : q.get('color'));
          if (q.get('font')) box.style.setProperty('--font', q.get('font'));
          if (q.get('align')) box.style.setProperty('--align', q.get('align'));
          const esc = t => String(t ?? '').replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
          function draw(d) {
            if (!d) return;
            title.textContent = q.get('title') || d.statTitle || 'Leaderboard';
            list.innerHTML = (d.entries || []).map(e =>
              `<li><span class="n">${esc(e.rank)}</span><span class="u">${esc(e.user)}</span><span class="v">${esc(e.display)}</span></li>`).join('');
          }
          function load() {
            fetch('/leaderboard.json' + location.search, { cache: 'no-store' }).then(r => r.json()).then(draw).catch(() => {});
          }
          load();
          Cuetra.on('leaderboard', load);
        </script>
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
            } else box.textContent='';
          } finally {setTimeout(poll,400)}
        } poll();</script>
        """;

    public void Dispose() { stop.Cancel(); lock (_listenGate) listener.Stop(); }
    public string Kind => "overlay.alert";
    public string Summary => "Show a browser source alert for five seconds";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "message");
    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var message = ctx.RequireArg(step, "message");
        if (!ctx.Simulated) Show(message, ctx.Practice);
        ctx.Activity.Info("overlay", "Browser alert: " + message, ctx.RunId, simulated: ctx.Simulated);
        return Task.FromResult(StepOutcome.Continue);
    }
}

/// <summary>One request to /dock on the overlay server.</summary>
public sealed record DockRequest(string Method, string Path, string Query, IReadOnlyDictionary<string, string> Headers, byte[] Body)
{
    public string? Header(string name) => Headers.TryGetValue(name, out var v) ? v : null;
}
