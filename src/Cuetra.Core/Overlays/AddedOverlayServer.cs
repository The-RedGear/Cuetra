using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;

namespace Cuetra.Core.Overlays;

/// <summary>
/// Serves overlays added with Add your own and sends them live chat and events, each in the language the
/// page was made for. These pages are other people's code, so every one has an address of its own
/// (http://ID.localhost:18766/), can read only its own files and cannot reach Cuetra's other servers. It
/// listens, and does nothing else until you let it: run the recipes you pick, send chat or read variables,
/// each switched on per overlay. Starts with the first added overlay.
/// </summary>
public sealed class AddedOverlayServer : IAsyncDisposable
{
    public const int DefaultPort = 18766;
    const string WebSocketGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";

    readonly ShowHost _host;
    readonly OverlayLibrary _library;
    readonly int _wantedPort;
    readonly CancellationTokenSource _stop = new();
    readonly object _gate = new();
    readonly List<TcpListener> _listeners = new();
    readonly List<Peer> _peers = new();
    readonly Dictionary<string, FileSystemWatcher> _watchers = new();
    readonly ConcurrentDictionary<string, Timer> _reloads = new();
    readonly ConcurrentDictionary<string, byte> _told = new();
    readonly Dictionary<string, string> _known = new();
    readonly ConcurrentDictionary<string, string> _wants = new();
    readonly ConcurrentDictionary<string, (long At, List<string> Files)> _uses = new();
    readonly ConcurrentDictionary<string, (long At, IReadOnlyList<OverlayField> Fields)> _options = new();
    readonly ConcurrentDictionary<(string Id, string Request, string Key), OverlayAsk> _asks = new();
    readonly StreamElementsTotals _totals = new();
    readonly GiftBombs _bombs = new();
    readonly IDisposable _bus;
    readonly HttpClient _http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 4 * 1024 * 1024 };
    int _next;
    int _port;

    public AddedOverlayServer(ShowHost host, OverlayLibrary library, int port = DefaultPort)
    {
        _host = host;
        _library = library;
        _wantedPort = port;
        _bus = host.Bus.Subscribe("added-overlays", (ev, _) => { OnEvent(ev); return Task.CompletedTask; });
        host.Chat.MessageReceived += OnChat;
        host.Overlay.Sent += OnOverlaySent;
        host.WebSocket.PagesHear = Broadcast;
        library.Changed += OnLibrary;
        OnLibrary();
    }

    /// <summary>Messages between Cuetra and a page open in the Workspace preview: the overlay's id and the line. Any thread.</summary>
    public event Action<string, OverlayConsoleLine>? Line;

    /// <summary>A page asked for something you have not allowed. The overlay's id. Any thread.</summary>
    public event Action<string>? Asked;

    /// <summary>What a page asked to do and may not, since Cuetra opened.</summary>
    public IReadOnlyList<OverlayAsk> Asks(string id) => _asks.Where(a => a.Key.Id == id).Select(a => a.Value).OrderBy(a => a.Request).ThenBy(a => a.Name).ToList();

    /// <summary>On: the preview also gets what really happens. OBS always does.</summary>
    public bool PreviewLive { get; set; }

    /// <summary>On: the preview reloads when a file is saved. OBS always does.</summary>
    public bool PreviewReloads { get; set; } = true;

    public int Port { get { Start(); return _port; } }

    public string Origin(string id) => $"http://{id}.localhost:{Port}";

    /// <summary>The address for OBS and the preview.</summary>
    public string Address(OverlayEntry e)
    {
        var c = e.Connected ?? throw new ArgumentException($"{e.Name} is not connected.");
        var page = c.WebAddress is not null ? "" : Path.GetRelativePath(_library.RootOf(c), _library.FullPathOf(e)).Replace('\\', '/');
        return Origin(e.Id) + "/" + string.Join('/', page.Split('/').Select(Uri.EscapeDataString));
    }

    /// <summary>How many copies of a page are open: in OBS or a browser, and in the preview.</summary>
    public (int Obs, int Preview) Open(string id)
    {
        lock (_gate) return (_peers.Count(p => p.Id == id && !p.Preview && p.Session is null), _peers.Count(p => p.Id == id && p.Preview && p.Session is null));
    }

    /// <summary>True while any added overlay is open in OBS or a browser.</summary>
    public bool AnyOpen { get { lock (_gate) return _peers.Any(p => !p.Preview); } }

    // ------------------------------------------------------------------ starting

    void Start()
    {
        lock (_gate)
        {
            if (_listeners.Count > 0 || _stop.IsCancellationRequested) return;
            var main = new TcpListener(IPAddress.Loopback, _wantedPort);
            try { main.Start(); }
            catch (SocketException) when (_wantedPort != 0)
            {
                main = new TcpListener(IPAddress.Loopback, 0);
                main.Start();
                _host.Activity.Warn("overlays", $"Another program is using port {_wantedPort}, so overlays you added have a different address until Cuetra restarts. Close that program and restart Cuetra, or OBS will not find them.");
            }
            _port = ((IPEndPoint)main.LocalEndpoint).Port;
            _listeners.Add(main);
            // Windows takes two seconds to refuse a closed port, and browsers may try the IPv6 name first.
            try { var six = new TcpListener(IPAddress.IPv6Loopback, _port); six.Start(); _listeners.Add(six); } catch (SocketException) { }
            foreach (var l in _listeners) _ = AcceptAsync(l, _stop.Token);
        }
    }

    void OnLibrary()
    {
        var connected = _library.All.Where(e => e.Connected is not null).ToList();
        if (connected.Count > 0) Start();
        var changed = new List<string>();
        lock (_gate)
        {
            foreach (var e in connected)
            {
                var now = JsonSerializer.Serialize(e.Connected) + e.Path;
                if (_known.TryGetValue(e.Id, out var was) && was != now) { changed.Add(e.Id); Forget(e.Id); }
                _known[e.Id] = now;
            }
            var roots = connected.Where(e => e.Connected!.WebAddress is null).ToDictionary(e => e.Id, e => _library.RootOf(e.Connected!));
            foreach (var id in _watchers.Keys.Where(k => !roots.TryGetValue(k, out var r) || !_watchers[k].Path.Equals(r, StringComparison.OrdinalIgnoreCase)).ToList()) { _watchers[id].Dispose(); _watchers.Remove(id); }
            foreach (var (id, root) in roots) if (!_watchers.ContainsKey(id)) Watch(id, root);
        }
        foreach (var id in changed) _ = SendAsync(p => p.Id == id && p.Session is null, new JsonObject { ["t"] = "reload" });
    }

    void Watch(string id, string root)
    {
        if (!Directory.Exists(root)) return;
        try
        {
            var w = new FileSystemWatcher(root) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
            void Changed(object _, FileSystemEventArgs e)
            {
                if (!OverlayFiles.IsWeb(e.FullPath)) return;
                Forget(id);
                if (_library.Find(id) is not { Connected: { } c } entry) return;
                if (c.SingleFile && !Uses(entry, c).Contains(e.FullPath, StringComparer.OrdinalIgnoreCase)) return;
                // Editors save in bursts: reload once, after a quiet moment.
                _reloads.AddOrUpdate(id, _ => Soon(id, e.Name), (_, t) => { t.Dispose(); return Soon(id, e.Name); });
            }
            w.Changed += Changed; w.Created += Changed; w.Renamed += Changed;
            w.EnableRaisingEvents = true;
            _watchers[id] = w;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            _host.Activity.Warn("overlays", $"Cuetra cannot watch {root} for changes ({ex.Message}). Refresh the source in OBS after you save.");
        }
    }

    void Forget(string id) { _uses.TryRemove(id, out _); _options.TryRemove(id, out _); }

    Timer Soon(string id, string? file) => new(_ =>
    {
        if (PreviewReloads) Say(id, OverlayLineKind.Note, $"{file} changed, so the page reloaded.");
        _ = SendAsync(p => p.Id == id && p.Session is null && (!p.Preview || PreviewReloads), new JsonObject { ["t"] = "reload" });
    }, null, 300, Timeout.Infinite);

    /// <summary>The files a page is made of. Reading them all takes a moment, so the answer is kept until one is saved.</summary>
    List<string> Uses(OverlayEntry e, OverlayConnection c)
    {
        if (_uses.TryGetValue(e.Id, out var had) && Environment.TickCount64 - had.At < 30_000) return had.Files;
        try
        {
            var files = OverlayFiles.Used(_library.FullPathOf(e), _library.RootOf(c), new[] { c.Css, c.Js, c.Fields });
            _uses[e.Id] = (Environment.TickCount64, files);
            return files;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new(); }
    }

    // ------------------------------------------------------------------ live events

    void OnEvent(ShowEvent ev)
    {
        if (ev.Simulated) return;
        if (StreamerBotMore.From(ev) is var (source, type, data)) _ = SendAsync(p => p.Session?.Wants(source, type) == true && (!p.Preview || PreviewLive), StreamerBotSession.Event(source, type, data), $"{source}.{type} (live)");
        if (OverlayMoment.From(ev) is not { } m) return;
        m = _bombs.Mark(m);
        _ = DeliverAsync(m, p => !p.Preview || PreviewLive, count: true, "(live)");
    }

    void OnChat(ChatMessage m)
    {
        if (m.Simulated) return;
        lock (_gate) if (_peers.Count == 0) return;
        _ = DeliverAsync(OverlayMoment.From(m, _host.Look), p => !p.Preview || PreviewLive, count: false, "(live)");
    }

    void OnOverlaySent(string name, object? data) => _ = SendOverlayAsync(null, name, data, p => !p.Preview || PreviewLive);

    /// <summary>A test Send to overlay event, to the preview of one page.</summary>
    public Task<int> TestOverlayAsync(string id, string name, object? data) => SendOverlayAsync(id, name, data, p => p.Preview);

    async Task<int> SendOverlayAsync(string? id, string name, object? data, Func<Peer, bool> to)
    {
        lock (_gate) if (_peers.Count == 0) return 0;
        var node = data as JsonNode ?? (data is null ? null : JsonSerializer.SerializeToNode(data));
        var sent = await SendAsync(p => (id is null || p.Id == id) && p.Session is null && !p.Kind.IsWidget() && to(p),
            new JsonObject { ["t"] = "overlay", ["event"] = name, ["data"] = node?.DeepClone(), ["at"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() }, name).ConfigureAwait(false);
        return sent + await SendAsync(p => (id is null || p.Id == id) && p.Session?.Wants("Overlay", name) == true && to(p), StreamerBotSession.Event("Overlay", name, node), "Overlay." + name).ConfigureAwait(false);
    }

    /// <summary>A WebSocket broadcast from a recipe, as the General.Custom event Streamer.bot pages listen for. Returns how many pages got it.</summary>
    int Broadcast(string text) => BroadcastAsync(null, text, p => !p.Preview || PreviewLive);

    /// <summary>A test broadcast to the preview of one page.</summary>
    public int TestBroadcast(string id, string text) => BroadcastAsync(id, text, p => p.Preview);

    int BroadcastAsync(string? id, string text, Func<Peer, bool> to)
    {
        // As Streamer.bot does: an event for pages that subscribed to General.Custom, the text as written for the rest.
        bool Mine(Peer p) => p.Session is not null && (id is null || p.Id == id) && to(p);
        bool Subscribed(Peer p) => p.Session!.Wants("General", "Custom");
        int count;
        lock (_gate) count = _peers.Count(Mine);
        if (count == 0) return 0;
        _ = SendAsync(p => Mine(p) && Subscribed(p), _host.WebSocket.CustomEvent(text), "General.Custom");
        _ = SendTextAsync(p => Mine(p) && !Subscribed(p), text, "Broadcast, as written", text);
        return count;
    }

    /// <summary>
    /// A test button: only to this overlay, in the preview, and in OBS too when asked. It changes no totals.
    /// Returns how many open copies of the page got it.
    /// </summary>
    public Task<int> TestAsync(string id, OverlayMoment m, bool obsToo = false) => DeliverAsync(m with { Test = true }, p => p.Id == id && (p.Preview || obsToo), count: false, "(test)");

    /// <summary>A button in a widget's settings was pressed.</summary>
    public Task PressAsync(string id, string field, string value) => SendAsync(p => p.Id == id && p.Session is null, new JsonObject { ["t"] = "button", ["field"] = field, ["value"] = value }, "widget-button " + field);

    async Task<int> DeliverAsync(OverlayMoment m, Func<Peer, bool> to, bool count, string why)
    {
        try
        {
            var sent = 0;
            var se = StreamElementsEvents.From(m);
            JsonObject? session = null;
            if (se is not null && m.Kind != OverlayMomentKind.Chat) session = count ? _totals.Count(se) ? _totals.Snapshot() : null : _totals.With(se);
            if (se is not null) sent += await SendAsync(p => p.Kind == OverlayPageKind.StreamElements && p.Session is null && to(p), new JsonObject { ["t"] = "se", ["data"] = se, ["session"] = session }, $"{se["listener"]} {why}").ConfigureAwait(false);
            if (StreamlabsEvents.From(m) is { } sl)
                sent += await SendAsync(p => p.Kind is OverlayPageKind.StreamlabsWidget or OverlayPageKind.StreamlabsChat or OverlayPageKind.StreamlabsAlerts && p.Session is null && to(p), new JsonObject { ["t"] = "sl", ["data"] = sl }, $"{sl["type"]} {why}").ConfigureAwait(false);
            var (name, data) = CuetraPageEvents.From(m);
            sent += await SendAsync(p => p.Kind is OverlayPageKind.Cuetra or OverlayPageKind.Plain && p.Session is null && to(p), new JsonObject { ["t"] = "live", ["name"] = name, ["data"] = data }, $"{name} {why}").ConfigureAwait(false);
            if (StreamerBotEvents.From(m) is var (source, type, sb))
                sent += await SendAsync(p => p.Session?.Wants(source, type) == true && to(p), StreamerBotSession.Event(source, type, sb), $"{source}.{type} {why}").ConfigureAwait(false);
            return sent;
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException or NotSupportedException)
        {
            _host.Activity.Error("overlays", $"A {m.Kind.ToString().ToLowerInvariant()} did not reach your added overlays: {ex.Message}");
            return 0;
        }
    }

    Task<int> SendAsync(Func<Peer, bool> to, JsonObject message, string? shown = null) =>
        SendTextAsync(to, message.ToJsonString(), shown, shown is null ? null : message.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

    async Task<int> SendTextAsync(Func<Peer, bool> to, string text, string? shown, string? detail)
    {
        List<Peer> peers;
        lock (_gate) peers = _peers.Where(to).ToList();
        if (peers.Count == 0) return 0;
        var sent = 0;
        foreach (var p in peers)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                cts.CancelAfter(TimeSpan.FromSeconds(5));
                await p.SendAsync(text, cts.Token).ConfigureAwait(false);
                sent++;
                if (p.Preview && shown is not null) Say(p.Id, OverlayLineKind.Sent, shown, detail);
            }
            catch (Exception e) when (e is WebSocketException or IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException) { }
        }
        return sent;
    }

    void Say(string id, OverlayLineKind kind, string text, string? detail = null)
    {
        try { Line?.Invoke(id, new OverlayConsoleLine(DateTimeOffset.Now, kind, text, null, detail)); } catch { }
    }

    // ------------------------------------------------------------------ connections

    async Task AcceptAsync(TcpListener listener, CancellationToken token)
    {
        try { while (!token.IsCancellationRequested) _ = ServeAsync(await listener.AcceptTcpClientAsync(token).ConfigureAwait(false), token); }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (ObjectDisposedException) { }
    }

    /// <summary>
    /// The address a page is reached at: its own localhost name on this PC, or OverlayNetwork's address and
    /// key when OBS is on another PC. Base goes in front of every path and is empty on this PC.
    /// </summary>
    internal sealed record Door(string Origin, string Base);

    internal sealed record Request(string Method, string Path, string Query, IReadOnlyDictionary<string, string> Headers)
    {
        public string Header(string name) => Headers.GetValueOrDefault(name, "");
        public string? Asked(string name) => Query.Split('&').Select(p => p.Split('=', 2)).Where(p => p.Length == 2 && p[0] == name).Select(p => Uri.UnescapeDataString(p[1])).FirstOrDefault();
    }

    async Task ServeAsync(TcpClient tcp, CancellationToken token)
    {
        try
        {
            using var _ = tcp;
            using var stream = tcp.GetStream();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(TimeSpan.FromSeconds(10));
            if (await ReadAsync(stream, limit.Token).ConfigureAwait(false) is not { } req) return;
            var entry = EntryFor(req.Header("host"));
            if (entry?.Connected is null) { await WriteAsync(stream, "404 Not Found", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Cuetra has no added overlay at this address. Copy the address again from Overlays > Workspace."), "", req, limit.Token).ConfigureAwait(false); return; }
            await HandleAsync(tcp, stream, req, entry, new(Origin(entry.Id), ""), token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException or WebSocketException) { }
        catch (Exception e) { _host.Activity.Error("overlays", $"An added overlay could not be shown: {e.Message}"); }
    }

    internal static bool IsSocket(Request req) => req.Header("upgrade").Contains("websocket", StringComparison.OrdinalIgnoreCase);

    /// <summary>Answers one request for an added overlay: a file, or the line its events come over, which stays open until the page closes.</summary>
    internal async Task HandleAsync(TcpClient tcp, NetworkStream stream, Request req, OverlayEntry entry, Door door, CancellationToken token)
    {
        var c = entry.Connected!;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        if (IsSocket(req)) { await ListenAsync(tcp, stream, req, entry, c, door, token).ConfigureAwait(false); return; }
        if (req.Method is not ("GET" or "HEAD")) { await WriteAsync(stream, "405 Method Not Allowed", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Added overlays can only read."), "", req, limit.Token).ConfigureAwait(false); return; }
        var (status, type, body) = await AnswerAsync(req, entry, c, door, limit.Token).ConfigureAwait(false);
        limit.CancelAfter(TimeSpan.FromMinutes(5));   // a big video takes as long as it takes
        await WriteAsync(stream, status, type, body, $"Content-Security-Policy: {Policy(door)}\r\nReferrer-Policy: {(door.Base.Length > 0 ? "same-origin" : "no-referrer")}\r\nX-Content-Type-Options: nosniff\r\nCross-Origin-Resource-Policy: same-origin\r\n", req, limit.Token).ConfigureAwait(false);
    }

    OverlayEntry? EntryFor(string host)
    {
        var tail = $".localhost:{_port}";
        return host.EndsWith(tail, StringComparison.OrdinalIgnoreCase) ? _library.All.FirstOrDefault(e => e.Connected is not null && e.Id.Equals(host[..^tail.Length], StringComparison.OrdinalIgnoreCase)) : null;
    }

    /// <summary>
    /// What the browser lets the page do. It may load and call https addresses, as widgets do, but nothing on
    /// this PC except its own files: not Cuetra's other servers, not Streamer.bot, not OBS.
    /// </summary>
    static string Policy(Door door) =>
        $"default-src 'self' https: data: blob: 'unsafe-inline' 'unsafe-eval'; connect-src 'self' ws://{door.Origin[7..]} https: wss: data: blob:; frame-src https:; object-src 'none'; form-action 'none'";

    internal static async Task<Request?> ReadAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[16384];
        var n = 0;
        string text;
        do
        {
            var read = await stream.ReadAsync(buffer.AsMemory(n), ct).ConfigureAwait(false);
            if (read == 0) return null;
            text = Encoding.ASCII.GetString(buffer, 0, n += read);
        } while (!text.Contains("\r\n\r\n") && n < buffer.Length);
        var lines = text.Split("\r\n");
        var parts = lines[0].Split(' ');
        if (parts.Length != 3) return null;
        var headers = lines.Skip(1).Select(l => l.Split(':', 2)).Where(p => p.Length == 2).GroupBy(p => p[0].Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First()[1].Trim(), StringComparer.OrdinalIgnoreCase);
        var q = parts[1].IndexOf('?');
        return new(parts[0], Uri.UnescapeDataString(q < 0 ? parts[1] : parts[1][..q]), q < 0 ? "" : parts[1][(q + 1)..], headers);
    }

    /// <summary>Video and sound are asked for in pieces, so ranges are answered.</summary>
    internal static async Task WriteAsync(NetworkStream stream, string status, string type, byte[] body, string extra, Request req, CancellationToken ct)
    {
        int from = 0, length = body.Length;
        var range = System.Text.RegularExpressions.Regex.Match(req.Header("range"), @"^bytes=(\d+)-(\d*)$");
        if (status.StartsWith("200") && range.Success && long.TryParse(range.Groups[1].Value, out var start) && start < body.Length)
        {
            var end = long.TryParse(range.Groups[2].Value, out var e) ? Math.Min(e, body.Length - 1) : body.Length - 1;
            if (end >= start) { from = (int)start; length = (int)(end - start + 1); status = "206 Partial Content"; extra += $"Content-Range: bytes {start}-{end}/{body.Length}\r\n"; }
        }
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nCache-Control: no-store\r\nAccept-Ranges: bytes\r\n{extra}Connection: close\r\nContent-Length: {length}\r\n\r\n"), ct).ConfigureAwait(false);
        if (req.Method != "HEAD") await stream.WriteAsync(body.AsMemory(from, length), ct).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ files

    static readonly string[] FromCuetra = { "/timers", "/goals", "/credits.json", "/leaderboard.json", "/voice.json", "/chat.json", "/theme.js", "/theme.json" };

    static (string, string, byte[]) Text(string status, string type, string body) => (status, type + "; charset=utf-8", Encoding.UTF8.GetBytes(body));

    async Task<(string Status, string Type, byte[] Body)> AnswerAsync(Request req, OverlayEntry e, OverlayConnection c, Door door, CancellationToken ct)
    {
        var path = req.Path;
        if (path.StartsWith("/~cuetra/", StringComparison.Ordinal))
            return AddedOverlayPages.BuiltIn(path[9..]) is var (type, body) ? ("200 OK", type, body) : Text("404 Not Found", "text/plain", "Not found");
        if (path == "/favicon.ico") return ("204 No Content", "image/x-icon", Array.Empty<byte>());
        if (path == "/cuetra.js") return Text("200 OK", "text/javascript", "// Cuetra already added its script to this page.");
        if (path.StartsWith("/~picked/", StringComparison.Ordinal))
            return Inside(Path.Combine(_library.Folder, OverlayFiles.PickedFolder, e.Id), path[9..]) is { } picked ? await FileAsync(picked, ct).ConfigureAwait(false) : Text("404 Not Found", "text/plain", "Not found");
        if (c.WebAddress is not null) return path == "/" ? await WebPageAsync(e, c, door, ct).ConfigureAwait(false) : FromHost(path, req.Query);

        var root = _library.RootOf(c);
        var page = _library.FullPathOf(e);
        var full = Inside(root, path.TrimStart('/') is { Length: > 0 } p && !p.EndsWith('/') ? p : path.TrimStart('/') + "index.html");
        if (path == "/" && full is null) full = page;
        if (full is null) return FromHost(path, req.Query);
        var isPage = Path.GetExtension(full).ToLowerInvariant() is ".html" or ".htm" or ".txt" && full.Equals(page, StringComparison.OrdinalIgnoreCase);
        if (c.SingleFile && !isPage && (OverlayFiles.IsData(full) || Path.GetExtension(full).ToLowerInvariant() is ".html" or ".htm") && !Uses(e, c).Contains(full, StringComparer.OrdinalIgnoreCase))
            return Text("404 Not Found", "text/plain", "Only this page was added, so Cuetra serves only the files it names. Add its folder to include the rest.");
        if (isPage) return Text("200 OK", "text/html", Page(e, c, await File.ReadAllTextAsync(full, ct).ConfigureAwait(false), null, door));
        if (c.Kind.IsWidget() && Path.GetExtension(full).Equals(".css", StringComparison.OrdinalIgnoreCase))
            return Text("200 OK", "text/css", AddedOverlayPages.Https(OverlayFields.Fill(await File.ReadAllTextAsync(full, ct).ConfigureAwait(false), Settings(e, c).Text)));
        return await FileAsync(full, ct).ConfigureAwait(false);
    }

    static async Task<(string, string, byte[])> FileAsync(string full, CancellationToken ct) => ("200 OK", OverlayFiles.TypeOf(full), await File.ReadAllBytesAsync(full, ct).ConfigureAwait(false));

    /// <summary>Timers, goals and the rest of what overlays may read, answered on the page's own address.</summary>
    (string, string, byte[]) FromHost(string path, string query) =>
        FromCuetra.Contains(path) || path.StartsWith("/fonts/", StringComparison.Ordinal)
            ? _host.Overlay.Route($"GET {path}{(query.Length > 0 ? "?" + query : "")} HTTP/1.1") : Text("404 Not Found", "text/plain", "There is no such file in this overlay's folder.");

    /// <summary>A web file in the folder, or null. Never outside it, not through a link either.</summary>
    internal static string? Inside(string root, string relative)
    {
        if (relative.Contains('\0') || relative.Contains(':')) return null;
        var full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!OverlayFiles.IsInside(root, full) || !OverlayFiles.IsWeb(full) || !File.Exists(full)) return null;
        if (Path.GetRelativePath(root, full).Split(Path.DirectorySeparatorChar).Any(p => p.StartsWith('.'))) return null;
        for (var at = new FileInfo(full) as FileSystemInfo; at is not null && OverlayFiles.IsInside(root, at.FullName); at = Directory.GetParent(at.FullName))
            if (at.LinkTarget is not null) return null;
        return full;
    }

    async Task<(string, string, byte[])> WebPageAsync(OverlayEntry e, OverlayConnection c, Door door, CancellationToken ct)
    {
        var address = c.WebIsSecret ? _host.Secrets.Load(OverlayWeb.SecretName(e.Id)) : c.WebAddress;
        if (address is null) return Text("404 Not Found", "text/plain", $"Cuetra no longer has the address of {e.Name}. Add it again on Overlays > Workspace.");
        try
        {
            var (html, from) = await OverlayAdder.FetchAsync(_http, new Uri(address), ct).ConfigureAwait(false);
            return Text("200 OK", "text/html", Page(e, c, html, from.AbsoluteUri, door));
        }
        catch (ArgumentException ex)
        {
            if (_told.TryAdd(e.Id + " web", 0)) _host.Activity.Error("overlays", $"{e.Name} could not be loaded: {ex.Message}");
            // Blank on stream instead of an error, and it tries again.
            return Text("200 OK", "text/html", "<!doctype html><script>setTimeout(function(){location.reload()},15000)</script>");
        }
    }

    /// <summary>An overlay's settings and what they are set to, as the page gets them.</summary>
    internal (IReadOnlyList<OverlayField> Fields, JsonObject Json, IReadOnlyDictionary<string, string> Text) Settings(OverlayEntry e, OverlayConnection c)
    {
        var fields = FieldsOf(e, out _);
        var json = new JsonObject();
        var text = new Dictionary<string, string>();
        foreach (var f in fields)
        {
            var v = f.IsSecret ? JsonValue.Create(_host.Secrets.Load(SecretName(e.Id, f.Key)) ?? OverlayFields.AsText(f, f.Default)) : OverlayFields.ValueOf(f, c.Values);
            json[f.Key] = v;
            text[f.Key] = OverlayFields.AsText(f, v);
        }
        return (fields, json, text);
    }

    public static string SecretName(string id, string field) => $"overlay-{id}-{OverlayFiles.SafeName(field)}";

    /// <summary>The settings an overlay has: a widget's own fields with the ones Cuetra gives Streamlabs boxes, or the options any other page reads from its address.</summary>
    public IReadOnlyList<OverlayField> FieldsOf(OverlayEntry e, out string? problem)
    {
        problem = null;
        if (e.Connected is not { } c) return Array.Empty<OverlayField>();
        if (!c.Kind.IsWidget() && c.Fields is null)
            try
            {
                if (c.WebAddress is not null) return Array.Empty<OverlayField>();
                if (_options.TryGetValue(e.Id, out var had) && Environment.TickCount64 - had.At < 30_000) return had.Fields;
                var options = OverlayOptions.Of(_library.FullPathOf(e), _library.RootOf(c));
                _options[e.Id] = (Environment.TickCount64, options);
                return options;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { problem = ex.Message; return Array.Empty<OverlayField>(); }
        var list = new List<OverlayField>();
        if (OverlayFields.BuiltIn(c.Kind) is { } own) list.AddRange(OverlayFields.Read(own));
        if (c.Fields is { } file)
            try { list.AddRange(OverlayFields.Read(File.ReadAllText(Path.Combine(_library.RootOf(c), file))).Where(f => list.All(x => x.Key != f.Key))); }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { problem = ex.Message; }
        return list;
    }

    string Page(OverlayEntry e, OverlayConnection c, string html, string? site, Door door)
    {
        var (fields, json, text) = Settings(e, c);
        string? Part(string? file) => file is null ? null : Inside(_library.RootOf(c), file) is { } full ? File.ReadAllText(full) : null;
        var config = new JsonObject
        {
            ["kind"] = c.Kind.ToString(), ["base"] = door.Base, ["rev"] = Rev(e, c), ["fields"] = c.Kind.IsWidget() || c.Fields is not null ? json : new JsonObject(), ["options"] = Options(e, c, fields, text), ["names"] = new JsonArray(CuetraPageEvents.Names.Select(n => (JsonNode)n).ToArray()),
        };
        if (c.Kind == OverlayPageKind.StreamElements) { config["session"] = _totals.Snapshot(); config["channel"] = Channel(); }
        var css = AddedOverlayPages.FontLinks(fields.Where(f => f.Type == "googleFont").Select(f => text[f.Key])) + (c.Kind == OverlayPageKind.StreamlabsAlerts ? AddedOverlayPages.AlertCss(text) : "") + Part(c.Css);
        var theme = c.UseTheme ? AddedOverlayPages.ThemeCss(_host.OverlayThemes.For("added")) : "";
        return AddedOverlayPages.Build(c, new(html, css.Length == 0 ? null : css, Part(c.Js), text, config, theme, site, door.Origin + door.Base));
    }

    /// <summary>What goes in the page's own address: what a web page's address already had, then the options you changed.</summary>
    JsonObject Options(OverlayEntry e, OverlayConnection c, IReadOnlyList<OverlayField> fields, IReadOnlyDictionary<string, string> text)
    {
        var o = new JsonObject();
        if (c.WebAddress is not null && Uri.TryCreate(c.WebIsSecret ? _host.Secrets.Load(OverlayWeb.SecretName(e.Id)) : c.WebAddress, UriKind.Absolute, out var web))
            foreach (var p in web.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2))) o[Uri.UnescapeDataString(p[0])] = p.Length > 1 ? Uri.UnescapeDataString(p[1].Replace('+', ' ')) : "";
        if (c.Kind.IsWidget() || c.Fields is not null) return o;
        foreach (var f in fields.Where(f => f.IsSecret && _host.Secrets.Load(SecretName(e.Id, f.Key)) is not null)) o[f.Key] = text[f.Key];
        foreach (var (key, value) in c.Values) if (value is not null) o[key] = value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : value.ToJsonString();
        return o;
    }

    /// <summary>
    /// Takes the options from an address made by the page's own settings page, so you can keep using that.
    /// The address in OBS stays Cuetra's. Returns how many it took.
    /// </summary>
    public int UseOptionsFrom(string id, string address)
    {
        var set = OverlayOptions.FromAddress(address);
        if (set.Count == 0) throw new ArgumentException("That address has no options in it. They come after a ?, like Multi-Chat.html?showTwitch=true.");
        var e = _library.Find(id) ?? throw new ArgumentException("That overlay is not on the list any more.");
        var fields = FieldsOf(e, out _);
        foreach (var (key, value) in set.Where(s => fields.Any(f => f.Key == s.Key && f.IsSecret))) _host.Secrets.Save(SecretName(id, key), value);
        _library.Connect(id, c =>
        {
            c.Values = set.Where(s => !fields.Any(f => f.Key == s.Key && f.IsSecret)).GroupBy(s => s.Key).ToDictionary(g => g.Key, g => (JsonNode?)(g.Last().Value switch { "true" => JsonValue.Create(true), "false" => JsonValue.Create(false), var v => JsonValue.Create(v) }));
        });
        return set.Count;
    }

    string Channel() => _host.Chat.Connections.Where(s => !string.IsNullOrEmpty(s.Channel)).OrderBy(s => s.Platform == "twitch" ? 0 : 1).Select(s => s.Channel!.TrimStart('#')).FirstOrDefault() ?? "";

    /// <summary>Changes when a file or a setting does, so a page that was open while Cuetra was closed knows to reload.</summary>
    string Rev(OverlayEntry e, OverlayConnection c)
    {
        var mark = new StringBuilder(JsonSerializer.Serialize(c)).Append(c.UseTheme ? _host.OverlayThemes.CssFor("added").Rev : "");
        if (c.WebAddress is null) foreach (var f in Uses(e, c)) mark.Append(f).Append(File.GetLastWriteTimeUtc(f).Ticks);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(mark.ToString())))[..12];
    }

    // ------------------------------------------------------------------ listening pages

    async Task ListenAsync(TcpClient tcp, NetworkStream stream, Request req, OverlayEntry e, OverlayConnection c, Door door, CancellationToken token)
    {
        var key = req.Header("sec-websocket-key");
        // Only the overlay's own page: another site in a browser may not listen to chat from here.
        if (key.Length == 0 || req.Path is not ("/~cuetra/live" or "/~cuetra/sb") || !req.Header("origin").Equals(door.Origin, StringComparison.OrdinalIgnoreCase))
        {
            await stream.WriteAsync("HTTP/1.1 403 Forbidden\r\nConnection: close\r\nContent-Length: 0\r\n\r\n"u8.ToArray(), token).ConfigureAwait(false);
            return;
        }
        var preview = req.Asked("preview") == "1";
        var isStreamerBot = req.Path == "/~cuetra/sb";
        var other = isStreamerBot ? OtherApp(req.Asked("to")) : null;
        if (isStreamerBot && other is null && req.Asked("to") is { } wants) _wants[e.Id] = wants;
        var relay = other is not null ? req.Asked("to") : isStreamerBot ? c.StreamerBotAddress : null;
        using var real = relay is null ? null : other is not null ? await OtherAppAsync(e, c, other, relay, preview, token).ConfigureAwait(false) : await StreamerBotAsync(e, relay, preview, token).ConfigureAwait(false);
        if (relay is not null && real is null)
        {
            // The page sees what it would without Cuetra when that app is closed, and tries again its own way.
            await stream.WriteAsync("HTTP/1.1 502 Bad Gateway\r\nConnection: close\r\nContent-Length: 0\r\n\r\n"u8.ToArray(), token).ConfigureAwait(false);
            return;
        }
        var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + WebSocketGuid)));
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"), token).ConfigureAwait(false);
        using var ws = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true, KeepAliveInterval = TimeSpan.FromSeconds(30) });
        if (real is not null) { await RelayAsync(ws, real, token).ConfigureAwait(false); return; }
        var number = Interlocked.Increment(ref _next).ToString();
        var peer = new Peer(ws, tcp, e.Id, c.Kind, preview, isStreamerBot ? new StreamerBotSession(number, "Cuetra") : null);
        lock (_gate) _peers.Add(peer);
        try
        {
            if (peer.Session is { } s)
            {
                if (peer.Preview) Say(e.Id, OverlayLineKind.Note, $"The page connected to Streamer.bot at {req.Asked("to")}. Cuetra answers it.");
                await peer.SendAsync(s.Hello().ToJsonString(), token).ConfigureAwait(false);
            }
            else
            {
                if (peer.Preview) Say(e.Id, OverlayLineKind.Note, "The page is listening.");
                await peer.SendAsync(new JsonObject { ["t"] = "hello", ["rev"] = Rev(e, c), ["now"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() }.ToJsonString(), token).ConfigureAwait(false);
            }
            await ReadLoopAsync(peer, e.Name, token).ConfigureAwait(false);
        }
        finally { lock (_gate) _peers.Remove(peer); }
    }

    async Task ReadLoopAsync(Peer p, string name, CancellationToken token)
    {
        var buffer = new byte[8192];
        var message = new MemoryStream();
        while (p.Socket.State == WebSocketState.Open)
        {
            var r = await p.Socket.ReceiveAsync(buffer, token).ConfigureAwait(false);
            if (r.MessageType == WebSocketMessageType.Close) return;
            message.Write(buffer, 0, r.Count);
            if (message.Length > 256 * 1024) return;
            if (!r.EndOfMessage) continue;
            var text = Encoding.UTF8.GetString(message.ToArray());
            message.SetLength(0);
            if (p.Session is not null && await AnswerAsync(p, name, text).ConfigureAwait(false) is { } reply) await p.SendAsync(reply.ToJsonString(), token).ConfigureAwait(false);
        }
    }

    async Task<JsonObject> AnswerAsync(Peer p, string name, string text)
    {
        JsonObject? req;
        try { req = JsonNode.Parse(text) as JsonObject; } catch (JsonException) { req = null; }
        if (req is null) return StreamerBotSession.Error(null, "That is not a request.");
        var asked = req["request"]?.ToString() ?? "";
        if (p.Preview) Say(p.Id, OverlayLineKind.Received, asked.Length == 0 ? "A message with no request" : asked, text);
        if (p.Session!.Answer(asked, req) is { } answer) return answer;
        if (_library.Find(p.Id)?.Connected is not { } c) return StreamerBotSession.Error(req["id"], "This overlay is not on Cuetra's list any more.");
        if (asked == "DoAction") return Run(p, name, c, req);
        // Chat and the viewers in it are what overlays hear anyway. The rest is asked for first.
        if (asked is "GetBroadcaster" or "GetCredits" or "GetActiveViewers") return await _host.WebSocket.AnswerPageAsync(asked, req, name).ConfigureAwait(false);
        if (!OverlayAsk.Can.TryGetValue(asked, out var what)) return Refuse(p, name, req, new(asked, "", asked, $"use {asked}, which Cuetra does not have", false));
        if (!c.Allows.Contains(asked, StringComparer.OrdinalIgnoreCase))
        {
            var no = Refuse(p, name, req, new(asked, "", asked, what, true));
            // An empty list is an answer every page can take. A refused action stays an error, so a page can do it itself.
            return asked switch { "GetGlobals" => StreamerBotSession.Ok(req["id"], ("variables", new JsonObject()), ("count", 0)), "GetActions" => StreamerBotSession.Ok(req["id"], ("actions", new JsonArray()), ("count", 0)), _ => no };
        }
        if (p.Preview && asked is "SendMessage" or "ExecuteCodeTrigger")
        {
            Say(p.Id, OverlayLineKind.Note, $"In OBS this would {what}. The preview does not.");
            return StreamerBotSession.Ok(req["id"]);
        }
        return await _host.WebSocket.AnswerPageAsync(asked, req, name).ConfigureAwait(false);
    }

    /// <summary>Runs a recipe a page asked for as a Streamer.bot action, when you picked one for it. The preview only simulates.</summary>
    JsonObject Run(Peer p, string name, OverlayConnection c, JsonObject req)
    {
        var action = req["action"] as JsonObject;
        string? id = action?["id"]?.ToString(), called = action?["name"]?.ToString();
        var key = new[] { id, called }.FirstOrDefault(k => k is { Length: > 0 } && c.Runs.ContainsKey(k));
        if (key is null)
        {
            var known = _host.Runtime.FindAction(id, called);
            var shown = known?.Name ?? (called is { Length: > 0 } ? called : id ?? "");
            return Refuse(p, name, req, new("DoAction", id is { Length: > 0 } ? id : called ?? "", shown, $"run {(known is null ? "the action" : "the recipe")} {shown}", true) { Recipe = known?.Id });
        }
        if (_host.Runtime.Find(c.Runs[key]) is not { } recipe) return Refuse(p, name, req, new("DoAction", key, called is { Length: > 0 } ? called : key, $"run {called ?? key}, but its recipe is gone", true));
        if (!recipe.Enabled) return StreamerBotSession.Error(req["id"], $"{recipe.Name} is turned off.");
        var vars = WebSocketApi.Args(req["args"]);
        vars["overlay"] = name;
        if (p.Preview) Say(p.Id, OverlayLineKind.Note, $"Simulating {recipe.Name}. From OBS it runs for real.");
        else _host.Activity.Info("overlays", $"{name} ran {recipe.Name}.");
        _ = _host.Runtime.RunAsync(recipe.Id, vars, simulated: p.Preview);
        return StreamerBotSession.Ok(req["id"]);
    }

    JsonObject Refuse(Peer p, string name, JsonObject req, OverlayAsk ask)
    {
        Note(p.Id, name, ask, p.Preview);
        return StreamerBotSession.Error(req["id"], $"Cuetra did not {ask.What}.");
    }

    void Note(string id, string name, OverlayAsk ask, bool preview)
    {
        if (_asks.TryAdd((id, ask.Request, ask.Key), ask))
        {
            _host.Activity.Warn("overlays", $"{name} asked to {ask.What}. {(ask.CanAllow ? "Cuetra did not do it, because you have not allowed it. Open its settings on Overlays > Workspace to choose." : "That part of it does nothing.")} The rest of the overlay still works.");
            try { Asked?.Invoke(id); } catch { }
        }
        if (preview) Say(id, OverlayLineKind.Warning, $"Not allowed: {ask.What}.");
    }

    // ------------------------------------------------------------------ Speaker.bot and TikFinity

    /// <summary>The other app a page is trying to reach, by its port. Null: it means Streamer.bot.</summary>
    static string? OtherApp(string? address) => Uri.TryCreate(address, UriKind.Absolute, out var u) ? u.Port switch { 7580 => OverlayAsk.SpeakerBot, 21213 => OverlayAsk.TikFinity, _ => null } : null;

    async Task<ClientWebSocket?> OtherAppAsync(OverlayEntry e, OverlayConnection c, string app, string address, bool preview, CancellationToken token)
    {
        if (!c.Allows.Contains(app, StringComparer.OrdinalIgnoreCase)) { Note(e.Id, e.Name, new(app, "", app, OverlayAsk.Can[app], true), preview); return null; }
        var ws = new ClientWebSocket();
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(TimeSpan.FromSeconds(4));
            await ws.ConnectAsync(new Uri(address), limit.Token).ConfigureAwait(false);
            _told.TryRemove(e.Id + app, out _);
            if (preview) Say(e.Id, OverlayLineKind.Note, $"The page is connected to {app}.");
            return ws;
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException && !token.IsCancellationRequested)
        {
            ws.Dispose();
            if (preview) Say(e.Id, OverlayLineKind.Warning, $"{app} does not answer at {address}.");
            if (_told.TryAdd(e.Id + app, 0)) _host.Activity.Warn("overlays", $"{e.Name} uses {app}, which does not answer at {address}. Open {app}. The rest of the overlay still works.");
            return null;
        }
    }

    // ------------------------------------------------------------------ the real Streamer.bot

    /// <summary>Where a page looks for Streamer.bot, when it has said so. Otherwise Streamer.bot's own default.</summary>
    public string StreamerBotAddressFor(string id) => _wants.GetValueOrDefault(id) ?? "ws://127.0.0.1:8080/";

    /// <summary>
    /// Where a page gets its events: from Cuetra (null), or from Streamer.bot at an address, so you can go
    /// back and forth without touching the page or OBS. Throws with words for the streamer.
    /// </summary>
    public void UseStreamerBot(string id, string? address)
    {
        if (address is not null)
        {
            address = address.Trim();
            if (!address.Contains("://")) address = "ws://" + address;
            if (Uri.TryCreate(address, UriKind.Absolute, out var u) && Trouble(u) is { } why) throw new ArgumentException(why);
            if (u is null) throw new ArgumentException("That is not an address. Streamer.bot's is usually ws://127.0.0.1:8080/.");
            address = u.AbsoluteUri;
        }
        _library.Connect(id, c => c.StreamerBotAddress = address);
    }

    string? Trouble(Uri u)
    {
        if (u.Scheme is not ("ws" or "wss")) return "Streamer.bot's address starts with ws://, like ws://127.0.0.1:8080/.";
        if (u.Port == 4455) return "Port 4455 is OBS, not Streamer.bot. Streamer.bot's is usually ws://127.0.0.1:8080/.";
        if (_host.WebSocket.IsRunning && u.Port == _host.WebSocket.Port && IsThisPc(u.DnsSafeHost)) return $"Port {u.Port} is Cuetra's own WebSocket server right now, not Streamer.bot. Turn that off on Connections > WebSocket server, or give Streamer.bot another port.";
        return null;
    }

    static bool IsThisPc(string host)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) || host.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)) return true;
        if (!IPAddress.TryParse(host, out var ip)) return false;
        return IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().SelectMany(n => n.GetIPProperties().UnicastAddresses).Any(a => a.Address.Equals(ip));
    }

    async Task<ClientWebSocket?> StreamerBotAsync(OverlayEntry e, string address, bool preview, CancellationToken token)
    {
        var ws = new ClientWebSocket();
        string why;
        try
        {
            var to = new Uri(address);
            if (Trouble(to) is { } trouble) why = trouble;
            else
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
                limit.CancelAfter(TimeSpan.FromSeconds(4));
                await ws.ConnectAsync(to, limit.Token).ConfigureAwait(false);
                if (preview) Say(e.Id, OverlayLineKind.Note, $"The page is connected to Streamer.bot at {address}.");
                _told.TryRemove(e.Id + " streamerbot", out _);
                return ws;
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or UriFormatException && !token.IsCancellationRequested) { why = $"Streamer.bot does not answer at {address}. Open it and check Servers/Clients > WebSocket Server, or set this overlay to get its events from Cuetra."; }
        ws.Dispose();
        if (preview) Say(e.Id, OverlayLineKind.Warning, why);
        if (_told.TryAdd(e.Id + " streamerbot", 0)) _host.Activity.Warn("overlays", $"{e.Name} is set to use Streamer.bot. {why}");
        return null;
    }

    static async Task RelayAsync(WebSocket page, WebSocket streamerBot, CancellationToken token)
    {
        using var both = CancellationTokenSource.CreateLinkedTokenSource(token);
        async Task Pump(WebSocket from, WebSocket to)
        {
            var buffer = new byte[16384];
            while (from.State == WebSocketState.Open && to.State == WebSocketState.Open)
            {
                var r = await from.ReceiveAsync(buffer, both.Token).ConfigureAwait(false);
                if (r.MessageType == WebSocketMessageType.Close) return;
                await to.SendAsync(buffer.AsMemory(0, r.Count), r.MessageType, r.EndOfMessage, both.Token).ConfigureAwait(false);
            }
        }
        var ways = new[] { Pump(page, streamerBot), Pump(streamerBot, page) };
        await Task.WhenAny(ways).ConfigureAwait(false);
        foreach (var ws in new[] { page, streamerBot })
            try
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                if (ws.State is WebSocketState.Open or WebSocketState.CloseReceived) await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, limit.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException or ObjectDisposedException) { }
        both.Cancel();
        try { await Task.WhenAll(ways).ConfigureAwait(false); }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException or ObjectDisposedException) { }
    }

    public async ValueTask DisposeAsync()
    {
        _library.Changed -= OnLibrary;
        _host.Chat.MessageReceived -= OnChat;
        _host.Overlay.Sent -= OnOverlaySent;
        _host.WebSocket.PagesHear = null;
        _bus.Dispose();
        _stop.Cancel();
        List<Peer> peers;
        lock (_gate)
        {
            foreach (var l in _listeners) l.Stop();
            foreach (var w in _watchers.Values) w.Dispose();
            _watchers.Clear();
            peers = _peers.ToList();
        }
        foreach (var t in _reloads.Values) t.Dispose();
        foreach (var p in peers) p.Close();
        _http.Dispose();
        await Task.CompletedTask.ConfigureAwait(false);
    }

    sealed class Peer(WebSocket socket, TcpClient tcp, string id, OverlayPageKind kind, bool preview, StreamerBotSession? session)
    {
        readonly SemaphoreSlim _send = new(1, 1);
        public WebSocket Socket { get; } = socket;
        public string Id { get; } = id;
        public OverlayPageKind Kind { get; } = kind;
        public bool Preview { get; } = preview;
        /// <summary>Set when this is the page's connection to Streamer.bot instead of Cuetra's own line.</summary>
        public StreamerBotSession? Session { get; } = session;

        public async Task SendAsync(string text, CancellationToken ct)
        {
            await _send.WaitAsync(ct).ConfigureAwait(false);
            try { await Socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, ct).ConfigureAwait(false); }
            finally { _send.Release(); }
        }

        public void Close() { try { Socket.Abort(); } catch { } tcp.Dispose(); }
    }
}

/// <summary>
/// Something an added page asked to do beyond listening. Key is what the page sent, Name is for reading,
/// and What finishes the sentence "it asked to". Recipe is the one that matches by id or name, if any.
/// </summary>
public sealed record OverlayAsk(string Request, string Key, string Name, string What, bool CanAllow)
{
    public string? Recipe { get; init; }

    /// <summary>Apps on your PC that a page can be allowed to talk to. The rest of what is in Can are Streamer.bot requests.</summary>
    public const string SpeakerBot = "Speaker.bot", TikFinity = "TikFinity";

    /// <summary>What a page can be allowed to do besides running recipes, by Streamer.bot's request name.</summary>
    public static readonly IReadOnlyDictionary<string, string> Can = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["SendMessage"] = "send chat messages", ["GetGlobals"] = "read your global variables", ["GetGlobal"] = "read a global variable",
        ["GetActions"] = "read the names of your recipes", ["ExecuteCodeTrigger"] = "fire custom events",
        [SpeakerBot] = "use Speaker.bot, which reads text out loud", [TikFinity] = "use TikFinity, which has your TikTok chat and gifts",
    };
}
