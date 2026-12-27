using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;

namespace Cuetra.Core.Overlays;

/// <summary>
/// The Overlays workspace's own server, on a free port on this PC, for the preview only. It has two
/// sides: /cuetra carries events to pages that use /cuetra.js, and every other address is a pretend
/// Streamer.bot WebSocket server (the request format docs.streamer.bot documents), so pages built for
/// Streamer.bot connect and get test events without reaching the real Streamer.bot, Cuetra's own
/// WebSocket server, chat or OBS. The preview page's script sends every WebSocket the page opens here.
/// Every message either way becomes a console line.
/// </summary>
public sealed class OverlayPreviewServer : IAsyncDisposable
{
    const string Guid1 = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
    public const string CuetraPath = "/cuetra";

    readonly ShowHost _host;
    readonly TcpListener _listener;
    readonly CancellationTokenSource _stop = new();
    readonly object _gate = new();
    readonly List<Peer> _peers = new();
    readonly IDisposable _bus;
    int _next;
    volatile bool _live;

    public OverlayPreviewServer(ShowHost host)
    {
        _host = host;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptAsync(_stop.Token);
        _bus = host.Bus.Subscribe("overlay-preview", (ev, _) => OnBusAsync(ev));
        host.Overlay.Sent += OnOverlaySent;
        host.Kit.SimulatedOverlaySent += OnSimulatedOverlay;
        host.WebSocket.SimulatedBroadcast += OnSimulatedBroadcast;
    }

    public int Port { get; }

    /// <summary>On: the page also gets what really happens (real follows, real Send to overlay steps). Off: only tests.</summary>
    public bool Live { get => _live; set => _live = value; }

    /// <summary>Every message between Cuetra and the page, and what the server noticed. Any thread.</summary>
    public event Action<OverlayConsoleLine>? Line;

    /// <summary>How many pages are connected now, as cuetra.js pages and as WebSocket pages.</summary>
    public (int Cuetra, int WebSocket) Connected
    {
        get { lock (_gate) return (_peers.Count(p => p.IsCuetra), _peers.Count(p => !p.IsCuetra)); }
    }

    /// <summary>Drops every page's connection, before the preview loads a new page.</summary>
    public void DisconnectAll()
    {
        List<Peer> all;
        lock (_gate) { all = _peers.ToList(); _peers.Clear(); }
        foreach (var p in all) p.Dispose();
    }

    // ------------------------------------------------------------------ sending

    /// <summary>A /cuetra.js event, as a Send to overlay step sends it. Returns how many pages got it.</summary>
    public Task<int> SendCuetraAsync(string name, object? data, string? why = null)
    {
        var node = data as JsonNode ?? (data is null ? null : JsonSerializer.SerializeToNode(data));
        var msg = new JsonObject { ["event"] = name, ["data"] = node, ["at"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
        return SendAsync(p => p.IsCuetra, msg.ToJsonString(), $"{name}{(why is null ? "" : " " + why)}", "cuetra.js",
            "The page is not using /cuetra.js, so it did not get this. Pages in UserData/Overlays add <script src=\"/cuetra.js\"></script>.");
    }

    /// <summary>A WebSocket event like Twitch.Follow, to pages that subscribed to it. Returns how many pages got it.</summary>
    public Task<int> SendEventAsync(string source, string type, JsonNode? data, string? why = null)
    {
        var msg = new JsonObject
        {
            ["timeStamp"] = DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture),
            ["event"] = new JsonObject { ["source"] = source, ["type"] = type },
            ["data"] = data?.DeepClone(),
        };
        List<Peer> ws;
        lock (_gate) ws = _peers.Where(p => !p.IsCuetra).ToList();
        if (ws.Count > 0 && !ws.Any(p => p.Wants(source, type)))
        {
            Say(OverlayLineKind.Note, $"Not sent {source}.{type}{(why is null ? "" : " " + why)}: the page did not subscribe to it.",
                "Pages subscribe to the events they want, like client.on('Twitch.Follow', ...). This page subscribed to: " + string.Join(", ", ws.SelectMany(p => p.SubscriptionList).Distinct()) + ".");
            return Task.FromResult(0);
        }
        return SendAsync(p => !p.IsCuetra && p.Wants(source, type), msg.ToJsonString(), $"{source}.{type}{(why is null ? "" : " " + why)}", "WebSocket",
            "The page has no WebSocket open, so it did not get this.");
    }

    /// <summary>
    /// What a WebSocket broadcast (CPH.WebsocketBroadcastJson) looks like to a page: a General.Custom
    /// event carrying the message. Text that is not JSON goes as a string.
    /// </summary>
    public Task<int> SendCustomAsync(string message, string? why = null)
    {
        JsonNode? data;
        try { data = JsonNode.Parse(message); }
        catch (JsonException) { data = JsonValue.Create(message); }
        return SendEventAsync("General", "Custom", data, why);
    }

    async Task<int> SendAsync(Func<Peer, bool> to, string text, string summary, string side, string none)
    {
        List<Peer> peers;
        lock (_gate) peers = _peers.Where(to).ToList();
        if (peers.Count == 0) { Say(OverlayLineKind.Note, $"Not sent {summary}: no {side} connection.", none); return 0; }
        var sent = 0;
        foreach (var p in peers)
        {
            try { await p.SendAsync(text, _stop.Token).ConfigureAwait(false); sent++; }
            catch (Exception e) when (e is WebSocketException or IOException or ObjectDisposedException or OperationCanceledException) { }
        }
        Say(OverlayLineKind.Sent, summary, Pretty(text));
        return sent;
    }

    // ------------------------------------------------------------------ what happens elsewhere

    Task OnBusAsync(ShowEvent ev)
    {
        // Tests are sent by the workspace itself; Live adds what really happens.
        if (!_live || ev.Simulated) return Task.CompletedTask;
        return SendEventAsync(WebSocketApi.SourceName(ev.Source), WebSocketApi.TypeName(ev.Source, ev.Type), WebSocketApi.EventData(ev), "(live)");
    }

    void OnOverlaySent(string name, object? data)
    {
        if (_live) _ = SendCuetraAsync(name, data, "(live)");
    }

    void OnSimulatedOverlay(string name, object? data) => _ = SendCuetraAsync(name, data, "(from a simulated recipe)");

    void OnSimulatedBroadcast(string message) => _ = SendCustomAsync(message, "(from a simulated recipe)");

    void Say(OverlayLineKind kind, string text, string? detail = null)
    {
        try { Line?.Invoke(new OverlayConsoleLine(DateTimeOffset.Now, kind, text, null, detail)); } catch { }
    }

    static string Pretty(string json)
    {
        try { return JsonNode.Parse(json)?.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) ?? json; }
        catch (JsonException) { return json; }
    }

    // ------------------------------------------------------------------ connections

    async Task AcceptAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                var tcp = await _listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                _ = ServeAsync(tcp, token);
            }
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (ObjectDisposedException) { }
    }

    async Task ServeAsync(TcpClient tcp, CancellationToken token)
    {
        Peer? peer = null;
        try
        {
            var stream = tcp.GetStream();
            string? path;
            using (var hs = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                hs.CancelAfter(TimeSpan.FromSeconds(5));
                path = await HandshakeAsync(stream, hs.Token).ConfigureAwait(false);
            }
            if (path is null) { tcp.Dispose(); return; }
            var ws = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true, KeepAliveInterval = TimeSpan.FromSeconds(30) });
            var cuetra = path.StartsWith(CuetraPath, StringComparison.Ordinal);
            peer = new Peer(ws, tcp, $"p{Interlocked.Increment(ref _next)}", cuetra);
            lock (_gate) _peers.Add(peer);
            if (cuetra) Say(OverlayLineKind.Note, "The page is listening with /cuetra.js.");
            else
            {
                var asked = Query(path, "to");
                Say(OverlayLineKind.Note, asked is { Length: > 0 }
                    ? $"The page opened a WebSocket to {asked}. The preview answers it as a pretend Streamer.bot, so nothing real is reached."
                    : "The page opened a WebSocket. The preview answers it as a pretend Streamer.bot.");
                await peer.SendAsync(Hello(peer).ToJsonString(), token).ConfigureAwait(false);
            }
            await ReadLoopAsync(peer, token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or SocketException or WebSocketException or OperationCanceledException or ObjectDisposedException) { }
        catch (Exception e) { Say(OverlayLineKind.Error, $"A preview connection failed: {e.Message}"); }
        finally
        {
            if (peer is not null)
            {
                bool had;
                lock (_gate) had = _peers.Remove(peer);
                if (had) Say(OverlayLineKind.Note, peer.IsCuetra ? "The page stopped listening with /cuetra.js." : "The page closed its WebSocket.");
                peer.Dispose();
            }
            tcp.Dispose();
        }
    }

    /// <summary>Reads the upgrade and answers 101. Returns the address asked for, or null when it was not a WebSocket from a local page.</summary>
    static async Task<string?> HandshakeAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[8192];
        var n = 0;
        string text;
        do
        {
            var read = await stream.ReadAsync(buffer.AsMemory(n), ct).ConfigureAwait(false);
            if (read == 0) return null;
            n += read;
            text = Encoding.ASCII.GetString(buffer, 0, n);
        } while (!text.Contains("\r\n\r\n") && n < buffer.Length);
        var lines = text.Split("\r\n");
        var headers = lines.Skip(1).Select(l => l.Split(':', 2)).Where(p => p.Length == 2)
            .GroupBy(p => p[0].Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First()[1].Trim());
        var parts = lines[0].Split(' ');
        if (parts.Length != 3 || parts[0] != "GET" || !headers.TryGetValue("sec-websocket-key", out var key)
            || (headers.TryGetValue("origin", out var origin) && !WebSocketApi.LocalOrigin(origin)))
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 403 Forbidden\r\nConnection: close\r\nContent-Length: 0\r\n\r\n"), ct).ConfigureAwait(false);
            return null;
        }
        var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + Guid1)));
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"), ct).ConfigureAwait(false);
        return parts[1];
    }

    static string? Query(string path, string name)
    {
        var q = path.IndexOf('?');
        if (q < 0) return null;
        foreach (var pair in path[(q + 1)..].Split('&'))
        {
            var kv = pair.Split('=', 2);
            if (kv.Length == 2 && kv[0] == name) return Uri.UnescapeDataString(kv[1]);
        }
        return null;
    }

    async Task ReadLoopAsync(Peer p, CancellationToken token)
    {
        var buffer = new byte[16 * 1024];
        var message = new MemoryStream();
        while (p.Socket.State == WebSocketState.Open && !token.IsCancellationRequested)
        {
            var r = await p.Socket.ReceiveAsync(buffer, token).ConfigureAwait(false);
            if (r.MessageType == WebSocketMessageType.Close) return;
            message.Write(buffer, 0, r.Count);
            if (message.Length > 1024 * 1024) return;
            if (!r.EndOfMessage) continue;
            var text = Encoding.UTF8.GetString(message.ToArray());
            message.SetLength(0);
            if (p.IsCuetra) continue;   // cuetra.js pages only listen
            var reply = await HandleAsync(p, text).ConfigureAwait(false);
            if (reply is not null) await p.SendAsync(reply.ToJsonString(), token).ConfigureAwait(false);
        }
    }

    // ------------------------------------------------------------------ the pretend Streamer.bot

    JsonObject Hello(Peer p) => new()
    {
        ["timestamp"] = DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture),
        ["session"] = p.Id,
        ["request"] = "Hello",
        ["info"] = Info(),
    };

    static JsonObject Info() => new()
    {
        ["instanceId"] = "cuetra-overlay-preview",
        ["name"] = "Cuetra overlay preview",
        ["version"] = typeof(OverlayPreviewServer).Assembly.GetName().Version?.ToString(3) ?? "0.1.0",
        ["os"] = "windows",
        ["mode"] = "app",
        ["source"] = "websocketServer",
    };

    /// <summary>Answers one request from the page. Internal for tests.</summary>
    internal async Task<JsonObject?> HandleAsync(Peer p, string text)
    {
        JsonObject? req;
        try { req = JsonNode.Parse(text) as JsonObject; }
        catch (JsonException) { req = null; }
        if (req is null)
        {
            Say(OverlayLineKind.Warning, "The page sent something that is not JSON over its WebSocket.", text);
            return null;
        }
        var id = req["id"]?.ToString();
        var name = req["request"]?.ToString() ?? "";
        Say(OverlayLineKind.Received, name.Length == 0 ? "A message with no request" : name, Pretty(text));
        JsonObject Ok(params (string Key, JsonNode? Value)[] more)
        {
            var o = new JsonObject { ["id"] = id, ["status"] = "ok" };
            foreach (var (k, v) in more) o[k] = v;
            return o;
        }
        switch (name)
        {
            case "GetInfo": return Ok(("info", Info()));
            case "Authenticate": return Ok();
            case "Subscribe":
            case "UnSubscribe":
                if (req["events"] is JsonObject events)
                    foreach (var (source, types) in events)
                        foreach (var t in (types as JsonArray ?? new JsonArray()).Select(x => x?.ToString() ?? ""))
                            p.Subscribe(source, t, name == "Subscribe");
                return Ok(("events", p.SubscriptionsJson()));
            // Source names as Streamer.bot writes them (General, Twitch): its client refuses to subscribe to a source it does not find here.
            case "GetEvents": return Ok(("events", new JsonObject
            {
                ["General"] = new JsonArray("Custom"),
                ["Twitch"] = new JsonArray(OverlayTestEvents.Kinds.Select(k => (JsonNode)OverlayTestEvents.Build(k, null, 1, null).Type).ToArray()),
                ["Overlay"] = new JsonArray("*"),
            }));
            case "GetActions":
                var actions = new JsonArray(_host.Runtime.Recipes.OrderBy(r => r.Name).Select(r => (JsonNode)new JsonObject
                {
                    ["id"] = r.Id, ["name"] = r.Name, ["enabled"] = r.Enabled, ["group"] = r.Group ?? "", ["subaction_count"] = r.Steps.Count,
                }).ToArray());
                return Ok(("actions", actions), ("count", actions.Count));
            case "DoAction":
                return await DoActionAsync(req).ConfigureAwait(false) is { } problem ? Error(id, problem) : Ok();
            case "GetGlobals":
                var vars = new JsonObject();
                foreach (var g in _host.Variables.Globals) vars[g.Name] = new JsonObject { ["name"] = g.Name, ["value"] = g.Value };
                return Ok(("variables", vars), ("count", vars.Count));
            case "GetGlobal":
                var vn = req["variable"]?.ToString() ?? "";
                return _host.Variables.GetGlobal(vn) is { } gv ? Ok(("variable", new JsonObject { ["name"] = gv.Name, ["value"] = gv.Value })) : Error(id, $"There is no global variable {vn}.");
            case "GetBroadcaster":
                return Ok(("platforms", new JsonObject { ["twitch"] = new JsonObject { ["broadcastUserName"] = "TestStreamer", ["broadcastUser"] = "teststreamer" } }),
                    ("connected", new JsonArray("twitch")), ("disconnected", new JsonArray()));
            case "SendMessage":
                Say(OverlayLineKind.Note, $"The page asked to send a chat message. The preview never sends to chat: {req["message"]}");
                return Ok();
            default:
                Say(OverlayLineKind.Warning, $"The page asked for {name}, which the preview does not answer. On stream, Streamer.bot or Cuetra's WebSocket server would.");
                return Error(id, $"The Cuetra overlay preview does not answer {name}.");
        }
    }

    /// <summary>Runs the recipe the page asked for, simulated. Returns a problem, or null.</summary>
    async Task<string?> DoActionAsync(JsonObject req)
    {
        var action = req["action"] as JsonObject;
        var key = action?["id"]?.ToString() is { Length: > 0 } aid ? aid : action?["name"]?.ToString() ?? "";
        var recipe = _host.Runtime.Recipes.FirstOrDefault(r => r.Id == key) ?? _host.Runtime.Recipes.FirstOrDefault(r => string.Equals(r.Name, key, StringComparison.OrdinalIgnoreCase));
        if (recipe is null)
        {
            var problem = $"The page asked to run {(key.Length == 0 ? "an action" : key)}, and no recipe has that id or name.";
            Say(OverlayLineKind.Warning, problem);
            return problem;
        }
        var args = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (req["args"] is JsonObject a) foreach (var (k, v) in a) args[k] = v is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : v?.ToJsonString();
        Say(OverlayLineKind.Note, $"The page asked to run {recipe.Name}. It runs simulated, so nothing reaches chat or OBS.");
        var result = await _host.Runtime.RunAsync(recipe.Id, args, simulated: true).ConfigureAwait(false);
        if (!result.Success) Say(OverlayLineKind.Warning, $"{recipe.Name} did not finish: {result.Error}");
        return null;
    }

    static JsonObject Error(string? id, string why) => new() { ["id"] = id, ["status"] = "error", ["error"] = why };

    // ------------------------------------------------------------------ the page's script

    /// <summary>
    /// Runs in the preview before the page's own scripts: sends every WebSocket the page opens to this
    /// server, and gives /cuetra.js its preview channel (so it stops asking Cuetra's real /events).
    /// </summary>
    public string PageScript() => Script.Replace("__PORT__", Port.ToString(CultureInfo.InvariantCulture));

    const string Script = """
        (function () {
          if (window.__cuetraPreview) return;
          var Native = window.WebSocket, base = 'ws://127.0.0.1:__PORT__';
          var listeners = [], early = [];
          function open() {
            var ch = new Native(base + '/cuetra');
            ch.onmessage = function (m) {
              var e; try { e = JSON.parse(m.data); } catch (x) { return; }
              if (!listeners.length) early.push(e); else listeners.forEach(function (f) { f(e); });
            };
            ch.onclose = function () { setTimeout(open, 1000); };
          }
          window.__cuetraPreview = {
            attach: function (f) { listeners.push(f); early.splice(0).forEach(f); }
          };
          function Preview(url, protocols) {
            var to = base + '/sb?to=' + encodeURIComponent(String(url));
            return protocols === undefined ? new Native(to) : new Native(to, protocols);
          }
          Preview.prototype = Native.prototype;
          Preview.CONNECTING = 0; Preview.OPEN = 1; Preview.CLOSING = 2; Preview.CLOSED = 3;
          window.WebSocket = Preview;
          open();
        })();
        """;

    public async ValueTask DisposeAsync()
    {
        _host.Overlay.Sent -= OnOverlaySent;
        _host.Kit.SimulatedOverlaySent -= OnSimulatedOverlay;
        _host.WebSocket.SimulatedBroadcast -= OnSimulatedBroadcast;
        _bus.Dispose();
        _stop.Cancel();
        _listener.Stop();
        DisconnectAll();
        await Task.CompletedTask.ConfigureAwait(false);
        _stop.Dispose();
    }

    internal sealed class Peer(WebSocket socket, TcpClient tcp, string id, bool isCuetra) : IDisposable
    {
        readonly SemaphoreSlim _send = new(1, 1);
        readonly HashSet<string> _subs = new(StringComparer.OrdinalIgnoreCase);
        public WebSocket Socket { get; } = socket;
        public string Id { get; } = id;
        public bool IsCuetra { get; } = isCuetra;

        public void Subscribe(string source, string type, bool add)
        {
            lock (_subs) { if (add) _subs.Add(source + "." + type); else _subs.Remove(source + "." + type); }
        }

        public bool Wants(string source, string type)
        {
            lock (_subs) return _subs.Contains(source + "." + type) || _subs.Contains(source + ".*") || _subs.Contains("*.*");
        }

        public IReadOnlyList<string> SubscriptionList { get { lock (_subs) return _subs.OrderBy(s => s).ToList(); } }

        public JsonObject SubscriptionsJson()
        {
            var o = new JsonObject();
            foreach (var g in SubscriptionList.Select(s => s.Split('.', 2)).GroupBy(p => p[0], StringComparer.OrdinalIgnoreCase))
                o[g.Key] = new JsonArray(g.Select(p => (JsonNode)p[1]).ToArray());
            return o;
        }

        public async Task SendAsync(string text, CancellationToken ct)
        {
            await _send.WaitAsync(ct).ConfigureAwait(false);
            try { await Socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, ct).ConfigureAwait(false); }
            finally { _send.Release(); }
        }

        public void Dispose()
        {
            try { Socket.Abort(); } catch { }
            Socket.Dispose();
            tcp.Dispose();
        }
    }
}
