using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Hosting;

/// <summary>What websocket.json holds. The password is in SecretStore.</summary>
public sealed class WebSocketSettings
{
    public bool Enabled { get; set; }
    public int Port { get; set; } = WebSocketApi.DefaultPort;
    /// <summary>Listen on every network card, so other PCs on your network (a second streaming PC, a tablet) can connect. Needs a password.</summary>
    public bool Lan { get; set; }
    /// <summary>Ask for the password. Off: only this PC can connect, and anything on it may.</summary>
    public bool Authentication { get; set; }
    /// <summary>With a password: every request needs it, not only Send message.</summary>
    public bool Enforce { get; set; } = true;
    /// <summary>Stays the same across restarts, for GetInfo.</summary>
    public string InstanceId { get; set; } = Guid.NewGuid().ToString();
}

/// <summary>One connected app, as the Connections page shows it.</summary>
public sealed record WebSocketClientInfo(string Id, string From, DateTimeOffset Since, bool Authenticated, int Subscriptions);

/// <summary>
/// A WebSocket server for Stream Deck, Touch Portal, scripts, bots and your own pages, at
/// ws://127.0.0.1:8080/. It speaks the request format Streamer.bot documents publicly
/// (docs.streamer.bot/api/websocket): Hello on connect, the optional password challenge, and
/// requests like GetActions, DoAction, Subscribe and SendMessage, with recipes standing in for
/// actions. Only what is listed in docs/websocket.md is built; anything else answers with an
/// error that says so. Off until you turn it on (Connections > WebSocket server).
/// </summary>
public sealed class WebSocketApi : IAsyncDisposable
{
    public const int DefaultPort = 8080;
    public const string FileName = "websocket.json";
    public const string ConnectedType = "websocket.client-connected";
    public const string DisconnectedType = "websocket.client-disconnected";
    const string PasswordSecret = "websocket-password";
    const string Guid1 = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";

    readonly ShowHost _host;
    readonly string _path;
    readonly object _gate = new();
    readonly List<Client> _clients = new();
    readonly IDisposable _busSubscription;
    WebSocketSettings _settings;
    TcpListener? _listener;
    CancellationTokenSource? _stop;
    int _nextClient;

    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null };

    public WebSocketApi(ShowHost host)
    {
        _host = host;
        _path = Path.Combine(host.Paths.Connections, FileName);
        try { _settings = AtomicFile.ReadJson<WebSocketSettings>(_path) ?? new(); }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            host.Activity.Error("websocket", $"Connections/{FileName} could not be read ({ex.Message}), so the WebSocket server stays off. Fix or delete the file.");
            _settings = new();
            Broken = true;
        }
        _busSubscription = host.Bus.Subscribe("websocket", (ev, _) => PushAsync(ev));
        host.Overlay.Sent += (name, data) => _ = PushAsync("Overlay", name, data);
    }

    /// <summary>True when websocket.json could not be read. The server stays off and nothing is saved over it.</summary>
    public bool Broken { get; }

    /// <summary>Raised when the server starts or stops, a setting changes, or an app connects or leaves. Any thread.</summary>
    public event Action? Changed;

    public WebSocketSettings Settings { get { lock (_gate) return Copy(_settings); } }
    static WebSocketSettings Copy(WebSocketSettings s) => new() { Enabled = s.Enabled, Port = s.Port, Lan = s.Lan, Authentication = s.Authentication, Enforce = s.Enforce, InstanceId = s.InstanceId };

    public bool IsRunning { get { lock (_gate) return _listener is not null; } }
    public int Port { get; private set; }
    /// <summary>Why the server is not running when it should be, or null.</summary>
    public string? Problem { get; private set; }
    public string Address => $"ws://127.0.0.1:{(IsRunning ? Port : Settings.Port)}/";
    public bool HasPassword => !string.IsNullOrEmpty(_host.Secrets.Load(PasswordSecret));

    public IReadOnlyList<WebSocketClientInfo> Clients
    {
        get { lock (_gate) return _clients.Select(c => new WebSocketClientInfo(c.Id, c.From, c.Since, c.Authenticated, c.Subscriptions.Count)).ToList(); }
    }

    /// <summary>Saves settings and restarts the server to match. Throws with a readable message when they will not do.</summary>
    public async Task ApplyAsync(WebSocketSettings s, string? newPassword = null)
    {
        if (s.Port is < 0 or > 65535) throw new ArgumentException("The port is a number from 1 to 65535. Streamer.bot and most tools use 8080.");
        if (newPassword is { Length: > 0 } && newPassword.Length < 6) throw new ArgumentException("Use a password of at least 6 characters.");
        if (newPassword is { Length: > 0 }) _host.Secrets.Save(PasswordSecret, newPassword);
        if (s.Lan && (!s.Authentication || !HasPassword)) throw new ArgumentException("Other PCs on your network can connect only with a password. Turn on Password and set one first.");
        if (s.Authentication && !HasPassword) throw new ArgumentException("Set a password first.");
        if (Broken) throw new ArgumentException($"Connections/{FileName} could not be read. Fix or delete it, then restart Cuetra.");
        lock (_gate)
        {
            s.InstanceId = _settings.InstanceId;
            _settings = Copy(s);
            Directory.CreateDirectory(_host.Paths.Connections);
            AtomicFile.WriteJson(_path, _settings);
        }
        await RestartAsync().ConfigureAwait(false);
    }

    /// <summary>Starts the server if it is turned on. Called when Cuetra starts.</summary>
    public Task StartAsync() => RestartAsync();

    async Task RestartAsync()
    {
        await StopAsync().ConfigureAwait(false);
        var s = Settings;
        if (!s.Enabled || Broken) { Problem = null; Raise(); return; }
        try
        {
            var l = new TcpListener(s.Lan ? IPAddress.Any : IPAddress.Loopback, s.Port);
            l.Start();
            var stop = new CancellationTokenSource();
            lock (_gate) { _listener = l; _stop = stop; }
            Port = ((IPEndPoint)l.LocalEndpoint).Port;
            Problem = null;
            _host.Activity.Info("websocket", $"WebSocket server on at ws://{(s.Lan ? "this PC's address" : "127.0.0.1")}:{Port}/{(s.Authentication ? ", with a password" : "")}.");
            _ = AcceptAsync(l, stop.Token);
        }
        catch (SocketException ex)
        {
            Problem = $"Port {s.Port} is in use, often by Streamer.bot or another app ({ex.SocketErrorCode}). Close it or pick another port.";
            _host.Activity.Error("websocket", $"The WebSocket server could not start: {Problem}");
        }
        Raise();
    }

    async Task StopAsync()
    {
        TcpListener? l; CancellationTokenSource? stop; List<Client> clients;
        lock (_gate) { l = _listener; stop = _stop; _listener = null; _stop = null; clients = _clients.ToList(); }
        if (l is null) return;
        stop!.Cancel();
        l.Stop();
        foreach (var c in clients) await c.CloseAsync("Cuetra's WebSocket server stopped.").ConfigureAwait(false);
        stop.Dispose();
    }

    async Task AcceptAsync(TcpListener listener, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                var tcp = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                _ = ServeAsync(tcp, token);
            }
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (ObjectDisposedException) { }
    }

    // ------------------------------------------------------------------ connection

    async Task ServeAsync(TcpClient tcp, CancellationToken token)
    {
        Client? client = null;
        try
        {
            var stream = tcp.GetStream();
            var from = tcp.Client.RemoteEndPoint is IPEndPoint ep ? (IPAddress.IsLoopback(ep.Address) ? "this PC" : ep.Address.ToString()) : "unknown";
            using (var handshake = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                handshake.CancelAfter(TimeSpan.FromSeconds(5));
                if (!await HandshakeAsync(stream, handshake.Token).ConfigureAwait(false)) { tcp.Dispose(); return; }
            }
            var ws = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true, KeepAliveInterval = TimeSpan.FromSeconds(30) });
            var s = Settings;
            client = new Client(ws, tcp, $"c{Interlocked.Increment(ref _nextClient)}", from, _host.Time.GetUtcNow());
            if (s.Authentication && HasPassword)
            {
                client.Salt = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
                client.Challenge = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            }
            else client.Authenticated = true;
            lock (_gate) _clients.Add(client);
            Raise();
            _host.Activity.Info("websocket", $"An app connected to the WebSocket server from {from}.");
            _ = _host.PublishCuetraAsync(ConnectedType, new Dictionary<string, object?> { ["websocketClient"] = client.Id, ["websocketFrom"] = from });

            await client.SendAsync(Hello(client), token).ConfigureAwait(false);
            await ReadLoopAsync(client, token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or SocketException or WebSocketException or OperationCanceledException or ObjectDisposedException) { }
        catch (Exception e) { _host.Activity.Error("websocket", $"A WebSocket connection failed: {e.Message}"); }
        finally
        {
            if (client is not null)
            {
                bool had;
                lock (_gate) had = _clients.Remove(client);
                if (had)
                {
                    _host.Activity.Info("websocket", $"An app left the WebSocket server ({client.From}).");
                    _ = _host.PublishCuetraAsync(DisconnectedType, new Dictionary<string, object?> { ["websocketClient"] = client.Id, ["websocketFrom"] = client.From });
                    Raise();
                }
                client.Dispose();
            }
            tcp.Dispose();
        }
    }

    /// <summary>
    /// Reads the HTTP upgrade and answers 101. Turns away web pages from other sites (their Origin
    /// header), so a page you visit cannot drive Cuetra; apps and local pages send none or a local one.
    /// </summary>
    static async Task<bool> HandshakeAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[8192];
        var n = 0;
        string text;
        do
        {
            var read = await stream.ReadAsync(buffer.AsMemory(n), ct).ConfigureAwait(false);
            if (read == 0) return false;
            n += read;
            text = Encoding.ASCII.GetString(buffer, 0, n);
        } while (!text.Contains("\r\n\r\n") && n < buffer.Length);
        var lines = text.Split("\r\n");
        var headers = lines.Skip(1).Select(l => l.Split(':', 2)).Where(p => p.Length == 2)
            .GroupBy(p => p[0].Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First()[1].Trim());
        async Task<bool> Refuse(string status, string why)
        {
            var body = Encoding.UTF8.GetBytes(why);
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/plain; charset=utf-8\r\nConnection: close\r\nContent-Length: {body.Length}\r\n\r\n"), ct).ConfigureAwait(false);
            await stream.WriteAsync(body, ct).ConfigureAwait(false);
            return false;
        }
        if (!lines[0].StartsWith("GET ", StringComparison.Ordinal) || !headers.TryGetValue("sec-websocket-key", out var key)
            || !headers.GetValueOrDefault("upgrade", "").Contains("websocket", StringComparison.OrdinalIgnoreCase))
            return await Refuse("426 Upgrade Required", "This is Cuetra's WebSocket server. Connect with a WebSocket client to ws://127.0.0.1:8080/.").ConfigureAwait(false);
        if (headers.TryGetValue("origin", out var origin) && !LocalOrigin(origin))
            return await Refuse("403 Forbidden", "Web pages from other sites cannot connect to Cuetra.").ConfigureAwait(false);
        var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + Guid1)));
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"), ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>No origin, a file, a browser extension, or a page served from this PC.</summary>
    public static bool LocalOrigin(string origin)
    {
        if (origin is "null" or "") return true;
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var u)) return false;
        if (u.Scheme is "file" or "chrome-extension" or "moz-extension") return true;
        // An overlay added with Add your own is other people's code. It hears events on its own address and gets nothing from here.
        if (u.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)) return false;
        return u.IsLoopback || u.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
    }

    async Task ReadLoopAsync(Client c, CancellationToken token)
    {
        var buffer = new byte[16 * 1024];
        var message = new MemoryStream();
        while (c.Socket.State == WebSocketState.Open && !token.IsCancellationRequested)
        {
            var r = await c.Socket.ReceiveAsync(buffer, token).ConfigureAwait(false);
            if (r.MessageType == WebSocketMessageType.Close) { await c.CloseAsync(null).ConfigureAwait(false); return; }
            message.Write(buffer, 0, r.Count);
            if (message.Length > 1024 * 1024) { await c.CloseAsync("Message too large.").ConfigureAwait(false); return; }
            if (!r.EndOfMessage) continue;
            var text = Encoding.UTF8.GetString(message.ToArray());
            message.SetLength(0);
            var reply = await HandleAsync(c, text).ConfigureAwait(false);
            if (reply is not null) await c.SendAsync(reply, token).ConfigureAwait(false);
        }
    }

    // ------------------------------------------------------------------ requests

    JsonObject Info() => new()
    {
        ["instanceId"] = Settings.InstanceId,
        ["name"] = "Cuetra",
        ["version"] = typeof(WebSocketApi).Assembly.GetName().Version?.ToString(3) ?? "0.1.0",
        ["os"] = OperatingSystem.IsWindows() ? "windows" : Environment.OSVersion.Platform.ToString().ToLowerInvariant(),
        ["osVersion"] = Environment.OSVersion.Version.ToString(),
        ["mode"] = "app",
        ["darkMode"] = true,
        ["source"] = "websocketServer",
    };

    JsonObject Hello(Client c)
    {
        var hello = new JsonObject
        {
            ["timestamp"] = _host.Time.GetUtcNow().ToString("o", CultureInfo.InvariantCulture),
            ["session"] = c.Id,
            ["request"] = "Hello",
            ["info"] = Info(),
        };
        if (c.Salt is not null) hello["authentication"] = new JsonObject { ["salt"] = c.Salt, ["challenge"] = c.Challenge };
        return hello;
    }

    /// <summary>The answer the documented scheme expects: base64(sha256(base64(sha256(password + salt)) + challenge)).</summary>
    public static string AuthString(string password, string salt, string challenge)
    {
        var secret = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(password + salt)));
        return Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(secret + challenge)));
    }

    /// <summary>Answers one message. Public for tests; the server calls it for every message from an app.</summary>
    internal async Task<JsonObject?> HandleAsync(Client c, string text)
    {
        JsonObject? req;
        try { req = JsonNode.Parse(text) as JsonObject; }
        catch (JsonException) { req = null; }
        if (req is null) return Error(null, "That is not JSON. Send an object like {\"request\":\"GetInfo\",\"id\":\"1\"}.");
        var id = req["id"]?.ToString();
        var name = req["request"]?.ToString() ?? "";

        if (name == "Authenticate")
        {
            var given = req["authentication"]?.ToString() ?? "";
            var password = _host.Secrets.Load(PasswordSecret);
            if (c.Salt is null) return Ok(id);
            if (password is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(AuthString(password, c.Salt, c.Challenge!)), Encoding.UTF8.GetBytes(given)))
            {
                c.Authenticated = true;
                Raise();
                return Ok(id);
            }
            c.Failures++;
            _host.Activity.Warn("websocket", $"An app from {c.From} gave the wrong WebSocket password.");
            if (c.Failures >= 3) { await c.CloseAsync("Wrong password too many times.").ConfigureAwait(false); return null; }
            return Error(id, "Wrong password.");
        }

        var s = Settings;
        var needs = name == "SendMessage" || s.Enforce || s.Lan;
        if (!c.Authenticated && needs) return Error(id, "Authenticate first: this server has a password.");

        try
        {
            return name switch
            {
                "GetInfo" => Ok(id, ("info", Info())),
                "GetActions" => GetActions(id),
                "DoAction" => DoAction(id, req, c),
                "Subscribe" => Subscribe(id, req, c, add: true),
                "UnSubscribe" => Subscribe(id, req, c, add: false),
                "GetEvents" => Ok(id, ("events", EventList())),
                "GetActiveViewers" => GetActiveViewers(id),
                "GetCommands" => GetCommands(id),
                "GetGlobals" => GetGlobals(id),
                "GetGlobal" => GetGlobal(id, req),
                "SendMessage" => await SendMessageAsync(id, req, $"An app ({c.From})").ConfigureAwait(false),
                "GetBroadcaster" => GetBroadcaster(id),
                "GetCredits" => GetCredits(id),
                "ClearCredits" => ClearCredits(id),
                "TestCredits" => TestCredits(id),
                "GetCodeTriggers" => GetCodeTriggers(id),
                "ExecuteCodeTrigger" => await ExecuteCodeTriggerAsync(id, req, c.Id).ConfigureAwait(false),
                "" => Error(id, "Say which request, like {\"request\":\"GetActions\",\"id\":\"1\"}."),
                _ => Error(id, $"Cuetra does not have the {name} request. See docs/websocket.md for the ones it has."),
            };
        }
        catch (ArgumentException ex) { return Error(id, ex.Message); }
    }

    /// <summary>
    /// A request from an overlay added with Add your own, which has its own server and has already checked
    /// that the page may ask this. Recipes are run there, because each page may only run the ones you picked.
    /// </summary>
    internal async Task<JsonObject> AnswerPageAsync(string name, JsonObject req, string overlay)
    {
        var id = req["id"]?.ToString();
        try
        {
            return name switch
            {
                "GetActions" => GetActions(id),
                "GetActiveViewers" => GetActiveViewers(id),
                "GetBroadcaster" => ForPage(GetBroadcaster(id)),
                "GetCredits" => GetCredits(id),
                "GetGlobals" => GetGlobals(id),
                "GetGlobal" => GetGlobal(id, req),
                "SendMessage" => await SendMessageAsync(id, req, overlay).ConfigureAwait(false),
                "ExecuteCodeTrigger" => await ExecuteCodeTriggerAsync(id, req, overlay).ConfigureAwait(false),
                _ => Error(id, $"Cuetra does not have the {name} request."),
            };
        }
        catch (ArgumentException ex) { return Error(id, ex.Message); }
    }

    static JsonObject Ok(string? id, params (string Key, JsonNode? Value)[] fields)
    {
        var o = new JsonObject();
        foreach (var (k, v) in fields) o[k] = v;
        o["status"] = "ok";
        o["id"] = id;
        return o;
    }

    static JsonObject Error(string? id, string error) => new() { ["status"] = "error", ["id"] = id, ["error"] = error };

    JsonObject GetActions(string? id)
    {
        var list = new JsonArray();
        foreach (var r in _host.Runtime.Recipes.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
            list.Add(new JsonObject
            {
                ["enabled"] = r.Enabled, ["group"] = r.Group ?? "", ["id"] = r.Id, ["name"] = r.Name,
                ["subaction_count"] = r.Steps.Count, ["trigger_count"] = r.Triggers.Count,
            });
        return Ok(id, ("count", list.Count), ("actions", list));
    }

    JsonObject DoAction(string? id, JsonObject req, Client c)
    {
        var action = req["action"] as JsonObject ?? throw new ArgumentException("Say which recipe: \"action\": {\"id\": \"...\"} or {\"name\": \"...\"}.");
        var wantId = action["id"]?.ToString();
        var wantName = action["name"]?.ToString();
        var recipe = _host.Runtime.FindAction(wantId, wantName)
            ?? throw new ArgumentException($"There is no recipe {(wantName ?? wantId ?? "")}. GetActions lists them.");
        if (!recipe.Enabled) throw new ArgumentException($"{recipe.Name} is turned off.");
        var vars = Args(req["args"]);
        vars["websocketClient"] = c.Id;
        _host.Activity.Info("websocket", $"An app ({c.From}) ran {recipe.Name} over WebSocket.");
        _ = _host.Runtime.RunAsync(recipe.Id, vars);
        return Ok(id);
    }

    internal static Dictionary<string, object?> Args(JsonNode? args)
    {
        var vars = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (args is not JsonObject o) return vars;
        foreach (var (k, v) in o)
            vars[k] = v switch
            {
                null => null,
                JsonValue jv when jv.TryGetValue<bool>(out var b) => b,
                JsonValue jv when jv.TryGetValue<long>(out var l) => l,
                JsonValue jv when jv.TryGetValue<double>(out var d) => d,
                JsonValue jv when jv.TryGetValue<string>(out var s) => s,
                _ => v.ToJsonString(),
            };
        return vars;
    }

    // ---- events

    /// <summary>The source name apps see for a Cuetra event source: twitch is Twitch, custom is General.</summary>
    public static string SourceName(string source) => source.ToLowerInvariant() switch
    {
        "twitch" => "Twitch", "youtube" => "YouTube", "kick" => "Kick", "obs" => "Obs", "streamlabs" or "slobs" => "Streamlabs",
        "streamelements" => "StreamElements", "meld" => "Meld", "custom" => "General", "webhook" => "Webhook", "cuetra" => "Cuetra",
        var other => other.Length == 0 ? "Cuetra" : char.ToUpperInvariant(other[0]) + other[1..],
    };

    /// <summary>The type name apps see: the trigger's title without spaces (Chat message is ChatMessage), or Cuetra's own type when it has no trigger.</summary>
    public static string TypeName(string source, string type)
    {
        if (type == Recipes.Steps.CustomEventStep.Type) return "Custom";
        var t = Catalog.Triggers.FirstOrDefault(x => x.Type == type && string.Equals(x.Source, source, StringComparison.OrdinalIgnoreCase))
            ?? Catalog.Triggers.FirstOrDefault(x => x.Type == type);
        if (t is null) return type;
        var name = new string(CultureInfo.InvariantCulture.TextInfo.ToTitleCase(t.Title.ToLowerInvariant()).Where(char.IsLetterOrDigit).ToArray());
        return name.Length == 0 ? type : name;
    }

    JsonObject EventList()
    {
        var map = new SortedDictionary<string, SortedSet<string>>(StringComparer.OrdinalIgnoreCase);
        void Add(string src, string type) { if (!map.TryGetValue(src, out var set)) map[src] = set = new(StringComparer.Ordinal); set.Add(type); }
        foreach (var t in Catalog.Triggers.Where(t => t.Live && t.Kind == TriggerKind.Event && t.Type is { Length: > 0 } && t.Type != "*"))
        {
            // Source names as events carry them (Twitch, General): the Streamer.bot client only subscribes to sources it finds here, by exact name.
            if (t.Source is { Length: > 0 } src) Add(SourceName(src), TypeName(src, t.Type!));
            else foreach (var p in new[] { "twitch", "youtube", "kick" }) Add(SourceName(p), TypeName(p, t.Type!));
        }
        Add("General", "Custom");
        Add("Overlay", "*");
        var o = new JsonObject();
        foreach (var (k, v) in map) o[k] = new JsonArray(v.Select(x => (JsonNode)x).ToArray());
        return o;
    }

    static JsonObject Subscribe(string? id, JsonObject req, Client c, bool add)
    {
        var events = req["events"] as JsonObject ?? throw new ArgumentException("Say which events: \"events\": {\"Twitch\": [\"ChatMessage\"]}. \"*\" means all of a source.");
        var echo = new JsonObject();
        var flat = new JsonArray();
        lock (c.Subscriptions)
            foreach (var (src, list) in events)
            {
                var names = (list as JsonArray)?.Select(x => x?.ToString() ?? "").Where(x => x.Length > 0).ToList() ?? new();
                foreach (var n in names)
                {
                    var key = $"{src.ToLowerInvariant()}|{n.ToLowerInvariant()}";
                    if (add) c.Subscriptions.Add(key); else c.Subscriptions.Remove(key);
                    flat.Add(n);
                }
                echo[src] = new JsonArray(names.Select(x => (JsonNode)x).ToArray());
            }
        return add ? Ok(id, ("events", echo)) : Ok(id, ("events", flat));
    }

    Task PushAsync(ShowEvent ev)
    {
        if (ev.Simulated) return Task.CompletedTask;   // Simulate tries recipes; apps hear only what really happened
        return PushAsync(SourceName(ev.Source), TypeName(ev.Source, ev.Type), EventData(ev), ev.Source, ev.Type);
    }

    /// <summary>Hands a broadcast to overlays added with Add your own, and says how many took it. Works with this server off.</summary>
    internal Func<string, int>? PagesHear { get; set; }

    /// <summary>A broadcast a simulated run would have sent, for the Overlays workspace preview. Any thread.</summary>
    public event Action<string>? SimulatedBroadcast;

    internal void ReportSimulated(string message) { try { SimulatedBroadcast?.Invoke(message); } catch { } }

    /// <summary>An event's data as apps get it: user, message, the event's own values, and Cuetra's source and type.</summary>
    public static JsonObject EventData(ShowEvent ev)
    {
        var data = new JsonObject();
        if (ev.Actor is { } a)
            data["user"] = new JsonObject { ["login"] = a.Login, ["name"] = a.DisplayName, ["display"] = a.DisplayName, ["id"] = a.UserId, ["platform"] = a.Platform, ["roles"] = new JsonArray(a.Roles.Select(r => (JsonNode)r).ToArray()) };
        if (ev.Text is { } t) { data["message"] = t; data["text"] = t; }
        foreach (var (k, v) in ev.Data)
        {
            if (k.StartsWith("header.", StringComparison.Ordinal) || k == "webhookBody") continue;
            try { data[k] = JsonSerializer.SerializeToNode(v); } catch (NotSupportedException) { data[k] = v?.ToString(); }
        }
        data["cuetraSource"] = ev.Source;
        data["cuetraType"] = ev.Type;
        return data;
    }

    async Task PushAsync(string source, string type, object? payload, string? rawSource = null, string? rawType = null)
    {
        List<Client> to;
        lock (_gate)
        {
            if (_listener is null || _clients.Count == 0) return;
            to = _clients.Where(c => c.Authenticated && c.Wants(source, type, rawSource, rawType)).ToList();
        }
        if (to.Count == 0) return;
        var message = new JsonObject
        {
            ["timeStamp"] = _host.Time.GetUtcNow().ToString("o", CultureInfo.InvariantCulture),
            ["event"] = new JsonObject { ["source"] = source, ["type"] = type },
            ["data"] = payload as JsonNode ?? (payload is null ? null : JsonSerializer.SerializeToNode(payload)),
        };
        foreach (var c in to)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await c.SendAsync(message, cts.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException or IOException) { }
        }
    }

    /// <summary>
    /// Sends a message to every connected app that is past the password, the way Streamer.bot's
    /// CPH.WebsocketBroadcastJson does: an app that subscribed to General.Custom (as Streamer.bot
    /// client pages do with client.on('General.Custom')) gets it as a General.Custom event, with the
    /// message parsed into data when it is JSON and as a string when it is not. An app that never
    /// subscribed to it gets the text exactly as written, so simple apps keep working. Returns how
    /// many apps got it. The Send to WebSocket apps step and CPH.WebsocketBroadcastJson/String use it.
    /// </summary>
    public async Task<int> BroadcastAsync(string text)
    {
        List<Client> to;
        lock (_gate) to = _listener is null ? new() : _clients.Where(c => c.Authenticated).ToList();
        var sent = PagesHear?.Invoke(text) ?? 0;
        if (to.Count == 0) return sent;
        string? wrapped = null;
        foreach (var c in to)
        {
            try
            {
                var custom = c.Wants("General", "Custom", null, null);
                if (custom) wrapped ??= CustomEvent(text).ToJsonString();
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await c.SendTextAsync(custom ? wrapped! : text, cts.Token).ConfigureAwait(false);
                sent++;
            }
            catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException or IOException) { }
        }
        return sent;
    }

    /// <summary>A broadcast as the General.Custom event Streamer.bot clients listen for: JSON parsed into data, other text as a string.</summary>
    public JsonObject CustomEvent(string text)
    {
        JsonNode? data;
        try { data = JsonNode.Parse(text); }
        catch (JsonException) { data = JsonValue.Create(text); }
        return new JsonObject
        {
            ["timeStamp"] = _host.Time.GetUtcNow().ToString("o", CultureInfo.InvariantCulture),
            ["event"] = new JsonObject { ["source"] = "General", ["type"] = "Custom" },
            ["data"] = data,
        };
    }

    // ---- the rest

    JsonObject GetActiveViewers(string? id)
    {
        var since = _host.Time.GetUtcNow() - TimeSpan.FromMinutes(30);
        var viewers = new JsonArray();
        foreach (var m in _host.Chat.History.Where(m => m.At >= since && !m.IsSelf && !m.Simulated)
                     .GroupBy(m => (m.Platform, m.Author.UserId)).Select(g => g.Last()))
        {
            var r = m.Author.Roles;
            viewers.Add(new JsonObject
            {
                ["id"] = m.Author.UserId, ["type"] = m.Platform, ["login"] = m.Author.Login, ["display"] = m.Author.DisplayName,
                ["subscribed"] = r.Contains(Roles.Subscriber),
                ["role"] = r.Contains(Roles.Broadcaster) ? "Broadcaster" : r.Contains(Roles.Moderator) ? "Moderator" : r.Contains(Roles.Vip) ? "VIP" : "Viewer",
                ["groups"] = new JsonArray(_host.Groups.GroupsOf(m.Author).Select(x => (JsonNode)x).ToArray()),
            });
        }
        return Ok(id, ("count", viewers.Count), ("viewers", viewers));
    }

    JsonObject GetCommands(string? id)
    {
        var list = new JsonArray();
        foreach (var r in _host.Runtime.Recipes)
            foreach (var t in r.Triggers.Where(t => t.Kind == TriggerKind.Command && t.Command is { Length: > 0 }))
                list.Add(new JsonObject
                {
                    ["id"] = r.Id, ["enabled"] = r.Enabled, ["name"] = r.Name, ["group"] = r.Group ?? "",
                    ["commands"] = new JsonArray(new[] { t.Command! }.Concat(t.Aliases ?? new()).Select(x => (JsonNode)x).ToArray()),
                });
        return Ok(id, ("commands", list), ("count", list.Count));
    }

    JsonObject GetGlobals(string? id)
    {
        var vars = new JsonObject();
        foreach (var g in _host.Variables.Globals)
            vars[g.Name] = new JsonObject { ["name"] = g.Name, ["value"] = g.Value, ["lastWrite"] = g.UpdatedAt.ToString("o", CultureInfo.InvariantCulture) };
        return Ok(id, ("variables", vars), ("count", vars.Count));
    }

    JsonObject GetGlobal(string? id, JsonObject req)
    {
        var name = req["variable"]?.ToString() ?? throw new ArgumentException("Say which variable: \"variable\": \"name\".");
        var g = _host.Variables.GetGlobal(name) ?? throw new ArgumentException($"There is no global variable {name}.");
        return Ok(id, ("variable", new JsonObject { ["name"] = g.Name, ["value"] = g.Value, ["lastWrite"] = g.UpdatedAt.ToString("o", CultureInfo.InvariantCulture) }));
    }

    async Task<JsonObject> SendMessageAsync(string? id, JsonObject req, string who)
    {
        var text = req["message"]?.ToString() ?? "";
        if (text.Trim().Length == 0) throw new ArgumentException("There is no message to send.");
        var platform = req["platform"]?.ToString() is { Length: > 0 } p ? p.ToLowerInvariant() : null;
        var asBot = !string.Equals(req["bot"]?.ToString(), "false", StringComparison.OrdinalIgnoreCase);
        var targets = _host.Chat.Writable.Where(w => platform is null || w.Platform == platform).ToList();
        if (targets.Count == 0) throw new ArgumentException(platform is null ? "No chat is connected to send to." : $"{platform} chat is not connected.");
        if (platform is null) targets = targets.Take(1).ToList();
        foreach (var (plat, channel) in targets)
        {
            var r = await _host.Chat.SendAsync(plat, channel, text, options: new Chat.SendOptions(AsBot: asBot)).ConfigureAwait(false);
            if (!r.Ok) throw new ArgumentException(r.Error ?? "The message was not sent.");
        }
        _host.Activity.Info("websocket", $"{who} sent a chat message over WebSocket.");
        return Ok(id);
    }

    /// <summary>
    /// Pages read platforms.twitch.broadcastUser without looking whether it is there, and stop at the first
    /// message when it is not. So every platform has a name here: yours, or the word Streamer while it is not
    /// connected (an empty one would make every message look like it names you).
    /// </summary>
    static JsonObject ForPage(JsonObject answer)
    {
        var platforms = (JsonObject)answer["platforms"]!;
        var mine = platforms.Select(p => p.Value?["broadcastUser"]?.ToString().TrimStart('#')).FirstOrDefault(n => n is { Length: > 0 }) ?? "Streamer";
        foreach (var platform in new[] { "twitch", "youtube", "kick" })
        {
            var name = platforms[platform]?["broadcastUser"]?.ToString().TrimStart('#') is { Length: > 0 } own ? own : mine;
            var login = name.ToLowerInvariant();
            platforms[platform] = new JsonObject
            {
                ["broadcastUser"] = name, ["broadcastUserName"] = login, ["broadcastUserId"] = "", ["broadcasterLogin"] = login, ["broadcasterUserName"] = name, ["broadcasterUserId"] = "",
                ["botUserName"] = platforms[platform]?["botUserName"]?.ToString() ?? "",
            };
        }
        return answer;
    }

    JsonObject GetBroadcaster(string? id)
    {
        var platforms = new JsonObject();
        var connected = new JsonArray();
        var disconnected = new JsonArray();
        foreach (var s in _host.Chat.Connections)
        {
            var on = s.State is Chat.ConnectionState.Connected or Chat.ConnectionState.ReadOnly;
            (on ? connected : disconnected).Add(s.Platform);
            platforms[s.Platform] = new JsonObject { ["broadcastUserName"] = s.Channel ?? "", ["broadcastUser"] = s.Channel ?? "", ["botUserName"] = s.Account ?? "" };
        }
        return Ok(id, ("platforms", platforms), ("connected", connected), ("disconnected", disconnected));
    }

    JsonObject GetCredits(string? id)
    {
        JsonArray Names(string key) => new(_host.Credits.Section(key).Select(e => (JsonNode)e.Name).ToArray());
        var events = new JsonObject
        {
            ["follows"] = Names(Tools.CreditsService.Follows), ["cheers"] = Names(Tools.CreditsService.Cheers), ["subs"] = Names(Tools.CreditsService.Subs),
            ["resubs"] = new JsonArray(), ["giftsubs"] = Names(Tools.CreditsService.Gifts), ["giftbombs"] = new JsonArray(),
            ["raided"] = Names(Tools.CreditsService.Raids), ["rewardredemptions"] = Names(Tools.CreditsService.Rewards),
        };
        var users = new JsonObject
        {
            ["moderators"] = Names(Tools.CreditsService.Moderators), ["vips"] = Names(Tools.CreditsService.Vips),
            ["subscribers"] = Names(Tools.CreditsService.Subs), ["users"] = Names(Tools.CreditsService.Chatters),
        };
        var top = new JsonObject
        {
            ["allBits"] = new JsonArray(_host.Credits.Section(Tools.CreditsService.Cheers).Select(e => (JsonNode)new JsonObject { ["name"] = e.Name, ["bits"] = e.Amount }).ToArray()),
        };
        var sections = JsonSerializer.SerializeToNode(_host.Credits.Sections());
        return Ok(id, ("events", events), ("users", users), ("top", top), ("sections", sections));
    }

    JsonObject ClearCredits(string? id) { _host.Credits.Reset("by an app over WebSocket"); return Ok(id); }

    JsonObject TestCredits(string? id)
    {
        foreach (var (section, name, amount) in new[] { ("subs", "TestSub", 0L), ("cheers", "TestCheer", 100L), ("follows", "TestFollow", 0L), ("raids", "TestRaid", 12L), ("chatters", "TestChatter", 0L) })
            _host.Credits.Add(section, name, amount, "test");
        return Ok(id);
    }

    JsonObject GetCodeTriggers(string? id)
    {
        var names = _host.Runtime.Recipes.SelectMany(r => r.Triggers)
            .Where(t => t.Kind == TriggerKind.Event && t.Type == Recipes.Steps.CustomEventStep.Type && t.EventName is { Length: > 0 })
            .Select(t => t.EventName!).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n).ToList();
        var list = new JsonArray(names.Select(n => (JsonNode)new JsonObject { ["name"] = n, ["eventName"] = n, ["category"] = "Custom event" }).ToArray());
        return Ok(id, ("count", list.Count), ("triggers", list));
    }

    async Task<JsonObject> ExecuteCodeTriggerAsync(string? id, JsonObject req, string client)
    {
        var name = req["triggerName"]?.ToString();
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Say which custom event: \"triggerName\": \"round-won\".");
        var data = Args(req["args"]);
        data[Recipes.Steps.CustomEventStep.NameKey] = name;
        data["websocketClient"] = client;
        await _host.Bus.PublishAsync(new ShowEvent { Source = Recipes.Steps.CustomEventStep.Source, Type = Recipes.Steps.CustomEventStep.Type, Data = data }).ConfigureAwait(false);
        return Ok(id);
    }

    void Raise() { try { Changed?.Invoke(); } catch { } }

    public async ValueTask DisposeAsync()
    {
        _busSubscription.Dispose();
        await StopAsync().ConfigureAwait(false);
    }

    internal sealed class Client(WebSocket socket, TcpClient tcp, string id, string from, DateTimeOffset since) : IDisposable
    {
        readonly SemaphoreSlim _send = new(1, 1);
        public WebSocket Socket { get; } = socket;
        public string Id { get; } = id;
        public string From { get; } = from;
        public DateTimeOffset Since { get; } = since;
        public bool Authenticated { get; set; }
        public string? Salt { get; set; }
        public string? Challenge { get; set; }
        public int Failures { get; set; }
        public HashSet<string> Subscriptions { get; } = new();

        public bool Wants(string source, string type, string? rawSource, string? rawType)
        {
            lock (Subscriptions)
            {
                if (Subscriptions.Count == 0) return false;
                string s = source.ToLowerInvariant(), t = type.ToLowerInvariant();
                if (Subscriptions.Contains($"{s}|{t}") || Subscriptions.Contains($"{s}|*") || Subscriptions.Contains("*|*")) return true;
                return rawSource is not null && rawType is not null
                    && (Subscriptions.Contains($"{rawSource.ToLowerInvariant()}|{rawType.ToLowerInvariant()}") || Subscriptions.Contains($"{rawSource.ToLowerInvariant()}|*"));
            }
        }

        public Task SendAsync(JsonNode message, CancellationToken ct) => SendTextAsync(message.ToJsonString(), ct);

        public async Task SendTextAsync(string text, CancellationToken ct)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            await _send.WaitAsync(ct).ConfigureAwait(false);
            try { if (Socket.State == WebSocketState.Open) await Socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct).ConfigureAwait(false); }
            finally { _send.Release(); }
        }

        public async Task CloseAsync(string? why)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                if (Socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                    await Socket.CloseOutputAsync(why is null ? WebSocketCloseStatus.NormalClosure : WebSocketCloseStatus.PolicyViolation, why, cts.Token).ConfigureAwait(false);
            }
            catch { }
            try { tcp.Close(); } catch { }
        }

        public void Dispose() { Socket.Dispose(); _send.Dispose(); }
    }
}
