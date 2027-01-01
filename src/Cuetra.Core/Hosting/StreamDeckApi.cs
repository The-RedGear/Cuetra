using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Events;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Hosting;

/// <summary>Connections/streamdeck.json. Password is not used: Streamer.bot's public Stream Deck setup has host and port only.</summary>
public sealed class StreamDeckSettings
{
    /// <summary>Start the Stream Deck server when Cuetra opens (Streamer.bot's Auto Start).</summary>
    public bool Enabled { get; set; }
    /// <summary>127.0.0.1 is this PC only. 0.0.0.0 lets a Stream Deck on another PC on your network connect.</summary>
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = StreamDeckApi.DefaultPort;
    /// <summary>Stays the same across restarts, for GetInfo.</summary>
    public string InstanceId { get; set; } = Guid.NewGuid().ToString();

    public StreamDeckSettings Copy() => new() { Enabled = Enabled, Host = Host, Port = Port, InstanceId = InstanceId };
}

/// <summary>One connected Stream Deck plugin.</summary>
public sealed record StreamDeckClientInfo(string Id, string From, DateTimeOffset Since);

/// <summary>
/// The Stream Deck server Streamer.bot documents for its plugin: host 127.0.0.1, port 8059,
/// Auto Start. Cuetra's own Stream Deck plugin connects here, lists recipes and runs them, and
/// hears Set Title, Set Background, Set State, Toggle State, Set Value, Show OK and Show Alert.
/// Streamer.bot does not publish the messages its plugin sends, so this server speaks Cuetra's
/// documented protocol (docs/stream-deck.md). Streamer.bot's official plugin cannot connect.
/// The general WebSocket server on port 8080 is a different door.
/// </summary>
public sealed class StreamDeckApi : IAsyncDisposable
{
    public const int DefaultPort = 8059;
    public const string FileName = "streamdeck.json";
    public const string ConnectedType = "stream-deck.connected";
    public const string DisconnectedType = "stream-deck.disconnected";
    public const string InfoType = "stream-deck.info";
    public const string Source = "elgato";
    const string Guid1 = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";

    readonly ShowHost _host;
    readonly string _path;
    readonly object _gate = new();
    readonly List<Client> _clients = new();
    StreamDeckSettings _settings;
    TcpListener? _listener;
    CancellationTokenSource? _stop;
    ITimer? _liveTick;
    int _nextClient;

    public StreamDeckApi(ShowHost host)
    {
        _host = host;
        _path = Path.Combine(host.Paths.Connections, FileName);
        host.Runtime.StateBook.Changed += OnRecipeState;
        host.Timers.Changed += PushLive;
        host.Timers.Ticked += PushLive;
        host.Speech.Changed += PushLive;
        host.Rewards.Changed += PushLive;
        host.RecipesReloaded += OnRecipes;
        host.Icons.Changed += OnIcons;
        try { _settings = AtomicFile.ReadJson<StreamDeckSettings>(_path) ?? new(); }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            host.Activity.Error("streamdeck", $"Connections/{FileName} could not be read ({ex.Message}), so the Stream Deck server stays off. Fix or delete the file.");
            _settings = new();
            Broken = true;
        }
    }

    /// <summary>True when streamdeck.json could not be read. The server stays off and nothing is saved over it.</summary>
    public bool Broken { get; }

    public event Action? Changed;

    public StreamDeckSettings Settings { get { lock (_gate) return _settings.Copy(); } }
    public bool IsRunning { get { lock (_gate) return _listener is not null; } }
    public int Port { get; private set; }
    public string? Problem { get; private set; }
    public string Address => $"ws://{ShownHost(Settings.Host)}:{(IsRunning ? Port : Settings.Port)}/";

    public IReadOnlyList<StreamDeckClientInfo> Clients
    {
        get { lock (_gate) return _clients.Select(c => new StreamDeckClientInfo(c.Id, c.From, c.Since)).ToList(); }
    }

    static string ShownHost(string host) => host is "" or "0.0.0.0" or "*" or "+" ? "127.0.0.1" : host;

    static IPAddress? Bind(string host) => host.ToLowerInvariant() switch
    {
        "localhost" or "127.0.0.1" => IPAddress.Loopback,
        "0.0.0.0" or "*" or "+" => IPAddress.Any,
        _ => IPAddress.TryParse(host, out var ip) ? ip : null,
    };

    /// <summary>Saves settings and restarts the server to match. Throws with a readable message when they will not do.</summary>
    public void Apply(StreamDeckSettings s)
    {
        if (Broken) throw new ArgumentException($"Connections/{FileName} could not be read. Fix or delete it, then restart Cuetra.");
        s = s.Copy();
        if (s.Port is < 1 or > 65535) throw new ArgumentException("The port is a number from 1 to 65535. Streamer.bot uses 8059.");
        s.Host = string.IsNullOrWhiteSpace(s.Host) ? "127.0.0.1" : s.Host.Trim();
        if (Bind(s.Host) is null) throw new ArgumentException("Host is 127.0.0.1 for this PC only, or 0.0.0.0 to let a Stream Deck on another PC connect.");
        lock (_gate)
        {
            s.InstanceId = _settings.InstanceId;
            _settings = s;
            Directory.CreateDirectory(_host.Paths.Connections);
            AtomicFile.WriteJson(_path, _settings);
        }
        Restart();
    }

    public void Start() => Restart();

    public void SetEnabled(bool on)
    {
        var s = Settings;
        s.Enabled = on;
        Apply(s);
    }

    void Restart()
    {
        Stop();
        var s = Settings;
        if (!s.Enabled || Broken) { Problem = null; Raise(); return; }
        var ip = Bind(s.Host) ?? IPAddress.Loopback;
        try
        {
            var l = new TcpListener(ip, s.Port);
            l.Start();
            var stop = new CancellationTokenSource();
            lock (_gate) { _listener = l; _stop = stop; }
            Port = ((IPEndPoint)l.LocalEndpoint).Port;
            Problem = null;
            _host.Activity.Info("streamdeck", $"Stream Deck server on at {Address}");
            _liveTick = _host.Time.CreateTimer(_ => PushLive(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
            KickIcons();
            _ = AcceptAsync(l, stop.Token);
        }
        catch (SocketException ex)
        {
            Problem = $"Port {s.Port} is in use, often by Streamer.bot or another app ({ex.SocketErrorCode}). Close it or pick another port.";
            _host.Activity.Error("streamdeck", $"The Stream Deck server could not start: {Problem}");
        }
        Raise();
    }

    void Stop()
    {
        TcpListener? l; CancellationTokenSource? stop; List<Client> clients; ITimer? tick;
        lock (_gate) { l = _listener; stop = _stop; tick = _liveTick; _listener = null; _stop = null; _liveTick = null; clients = _clients.ToList(); _clients.Clear(); }
        tick?.Dispose();
        if (l is null) return;
        stop!.Cancel();
        l.Stop();
        foreach (var c in clients) c.Dispose();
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
            client = new Client(ws, tcp, $"sd{Interlocked.Increment(ref _nextClient)}", from, _host.Time.GetUtcNow());
            lock (_gate) _clients.Add(client);
            Raise();
            _host.Activity.Info("streamdeck", $"A Stream Deck plugin connected from {from}.");
            _ = Publish(ConnectedType, client);
            await client.SendAsync(Hello(), token).ConfigureAwait(false);
            await ReadLoopAsync(client, token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or SocketException or WebSocketException or OperationCanceledException or ObjectDisposedException) { }
        catch (Exception e) { _host.Activity.Error("streamdeck", $"A Stream Deck connection failed: {e.Message}"); }
        finally
        {
            if (client is not null)
            {
                bool had;
                lock (_gate) had = _clients.Remove(client);
                if (had)
                {
                    _host.Activity.Info("streamdeck", $"A Stream Deck plugin left ({client.From}).");
                    _ = Publish(DisconnectedType, client);
                    Raise();
                }
                client.Dispose();
            }
            tcp.Dispose();
        }
    }

    async Task<bool> HandshakeAsync(NetworkStream stream, CancellationToken ct)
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
            return await Refuse("426 Upgrade Required", "This is Cuetra's Stream Deck server. Connect the Cuetra Stream Deck plugin.").ConfigureAwait(false);
        if (headers.TryGetValue("origin", out var origin) && !WebSocketApi.LocalOrigin(origin))
            return await Refuse("403 Forbidden", "Web pages from other sites cannot connect to Cuetra.").ConfigureAwait(false);
        var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + Guid1)));
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"), ct).ConfigureAwait(false);
        return true;
    }

    async Task ReadLoopAsync(Client c, CancellationToken token)
    {
        var buffer = new byte[16 * 1024];
        var message = new MemoryStream();
        while (c.Socket.State == WebSocketState.Open && !token.IsCancellationRequested)
        {
            var r = await c.Socket.ReceiveAsync(buffer, token).ConfigureAwait(false);
            if (r.MessageType == WebSocketMessageType.Close) { await c.CloseAsync().ConfigureAwait(false); return; }
            message.Write(buffer, 0, r.Count);
            if (message.Length > 1024 * 1024) { await c.CloseAsync().ConfigureAwait(false); return; }
            if (!r.EndOfMessage) continue;
            var text = Encoding.UTF8.GetString(message.ToArray());
            message.SetLength(0);
            var reply = await HandleAsync(c, text).ConfigureAwait(false);
            if (reply is not null) await c.SendAsync(reply, token).ConfigureAwait(false);
        }
    }

    JsonObject Hello() => new()
    {
        ["event"] = "hello",
        ["info"] = Info(),
    };

    JsonObject Info() => new()
    {
        ["name"] = "Cuetra",
        ["version"] = typeof(StreamDeckApi).Assembly.GetName().Version?.ToString(3) ?? "0.1.0",
        ["instanceId"] = Settings.InstanceId,
    };

    async Task<JsonObject?> HandleAsync(Client c, string text)
    {
        JsonObject req;
        try { req = JsonNode.Parse(text) as JsonObject ?? throw new JsonException("not an object"); }
        catch (JsonException) { return Error(null, "Send a JSON object with request and id."); }
        var id = req["id"]?.ToString();
        var name = req["request"]?.ToString() ?? "";
        try
        {
            if (name == "ResolveImage") return await ResolveImageRequest(id, req).ConfigureAwait(false);
            return name switch
            {
                "GetInfo" => Ok(id, ("info", Info())),
                "GetActions" => GetActions(id),
                "GetShow" => GetShow(id),
                "DoAction" => DoAction(id, req, c),
                "DoTimer" => DoTimer(id, req),
                "DoVoice" => DoVoice(id, req),
                "DoMode" => await DoMode(id, req).ConfigureAwait(false),
                "DoTag" => await DoTag(id, req).ConfigureAwait(false),
                "StreamDeckInfo" => StreamDeckInfo(id, req, c),
                "" => Error(id, "Say which request, like {\"request\":\"GetActions\",\"id\":\"1\"}."),
                _ => Error(id, $"Cuetra's Stream Deck server does not have the {name} request. See docs/stream-deck.md."),
            };
        }
        catch (ArgumentException ex) { return Error(id, ex.Message); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
        { return Error(id, ex.Message); }
    }

    static async Task<JsonObject> ResolveImageRequest(string? id, JsonObject req)
    {
        var image = await ResolveImageAsync(req["image"]?.ToString()).ConfigureAwait(false);
        return Ok(id, ("image", image));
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
        KickIcons();
        var groups = _host.LastLoad.Groups ?? Array.Empty<Cuetra.Core.Recipes.RecipeGroup>();
        var list = new JsonArray();
        foreach (var r in _host.Runtime.Recipes.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
            list.Add(StreamDeckShow.RecipeJson(_host, r, groups));
        return Ok(id, ("count", list.Count), ("actions", list));
    }

    JsonObject GetShow(string? id)
    {
        KickIcons();
        var show = StreamDeckShow.Snapshot(_host);
        show["status"] = "ok";
        show["id"] = id;
        return show;
    }

    JsonObject DoTimer(string? id, JsonObject req)
    {
        var name = req["timer"]?.ToString()?.Trim() ?? "";
        var timer = _host.Timers.All().FirstOrDefault(t => t.Id.Equals(name, StringComparison.OrdinalIgnoreCase) || t.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException(name.Length == 0 ? "Pick a timer." : $"There is no timer {name}.");
        var press = (req["press"]?.ToString() ?? "toggle").Trim().ToLowerInvariant();
        var snap = press switch
        {
            "start" or "resume" => _host.Timers.Start(timer.Id),
            "pause" => _host.Timers.Pause(timer.Id),
            "reset" => _host.Timers.Reset(timer.Id),
            _ => timer.State == Cuetra.Core.Timers.TimerState.Running ? _host.Timers.Pause(timer.Id) : _host.Timers.Start(timer.Id),
        };
        _host.Activity.Info("streamdeck", $"Stream Deck {(press is "reset" ? "reset" : snap.State == Cuetra.Core.Timers.TimerState.Running ? "started" : "paused")} {snap.Name}.");
        return Ok(id, ("timer", StreamDeckShow.TimerJson(_host, snap)));
    }

    JsonObject DoVoice(string? id, JsonObject req)
    {
        var action = (req["action"]?.ToString() ?? "").Trim().ToLowerInvariant();
        var q = _host.Speech;
        switch (action)
        {
            case "pause": q.Pause(); break;
            case "resume": q.Resume(); break;
            case "toggle" or "toggle pause": if (q.IsPaused) q.Resume(); else q.Pause(); break;
            case "skip": q.Skip(); break;
            case "stop": q.StopAll(); break;
            default: throw new ArgumentException("Voice keys pause, resume, skip or stop speech.");
        }
        _host.Activity.Info("streamdeck", $"Stream Deck {action} speech.");
        return Ok(id);
    }

    async Task<JsonObject> DoMode(string? id, JsonObject req)
    {
        var mode = req["mode"]?.ToString()?.Trim() ?? "";
        if (mode.Length == 0) throw new ArgumentException("Pick a mode from Modes, or Normal.");
        if (mode.Equals("Default", StringComparison.OrdinalIgnoreCase)) mode = global::Cuetra.Core.Modes.StreamModeService.Normal;
        try { await _host.Modes.SetCurrentAsync(mode).ConfigureAwait(false); }
        catch (global::Cuetra.Core.Modes.ModeException ex) { throw new ArgumentException(ex.Message); }
        _host.Activity.Info("streamdeck", $"Stream Deck put the stream in {_host.Modes.Current} mode.");
        return Ok(id, ("mode", _host.Modes.Current));
    }

    async Task<JsonObject> DoTag(string? id, JsonObject req)
    {
        var tag = req["tag"]?.ToString()?.Trim() ?? "";
        if (tag.Length == 0) throw new ArgumentException("Pick a tag from Modes > Tags.");
        // Tags are labels now: the key pauses every reward with the tag, or resumes them when they all are.
        // Older plugins may still send a state: off or pause pauses, on, auto or resume resumes.
        var asked = req["state"]?.ToString()?.Trim().ToLowerInvariant();
        var pause = string.IsNullOrEmpty(asked) ? !_host.Rewards.TaggedPaused(tag) : asked is "off" or "pause" or "paused";
        int count;
        try { count = await _host.Rewards.PauseTaggedAsync(tag, pause).ConfigureAwait(false); }
        catch (Cuetra.Core.Rewards.RewardException ex) { throw new ArgumentException(ex.Message); }
        _host.Activity.Info("streamdeck", $"Stream Deck {(pause ? "paused" : "resumed")} the {count} reward(s) tagged {tag}.");
        return Ok(id, ("tag", tag), ("state", pause ? "paused" : "on"));
    }

    void OnRecipeState(string _) => PushLive();
    void OnRecipes(Cuetra.Core.Recipes.RecipeLoadReport _)
    {
        StreamDeckShow.ForgetMissedIcons();
        KickIcons();
        PushLive();
    }
    void OnIcons()
    {
        StreamDeckShow.ForgetMissedIcons();
        KickIcons();
        PushLive();
    }

    string? _lastLive;
    int _liveBusy;
    int _iconBusy;
    int _iconAgain;

    void PushLive()
    {
        if (!IsRunning) return;
        if (Interlocked.Exchange(ref _liveBusy, 1) == 1) return;
        _ = PushLiveAsync();
    }

    /// <summary>Downloads icones.js.org icons in the background so GetActions can list recipes at once.</summary>
    void KickIcons()
    {
        if (!IsRunning) return;
        if (Interlocked.CompareExchange(ref _iconBusy, 1, 0) != 0)
        {
            Interlocked.Exchange(ref _iconAgain, 1);
            return;
        }
        _ = FetchIconsAsync();
    }

    async Task FetchIconsAsync()
    {
        try
        {
            do
            {
                Interlocked.Exchange(ref _iconAgain, 0);
                await StreamDeckShow.EnsureIconsAsync(_host).ConfigureAwait(false);
                _lastLive = null;
                PushLive();
            } while (Interlocked.Exchange(ref _iconAgain, 0) == 1);
        }
        catch (Exception ex) { _host.Activity.Error("streamdeck", $"Stream Deck could not load icons: {ex.Message}"); }
        finally
        {
            Interlocked.Exchange(ref _iconBusy, 0);
            if (Interlocked.CompareExchange(ref _iconAgain, 0, 1) == 1) KickIcons();
        }
    }

    Task PushLiveAsync()
    {
        try
        {
            var show = StreamDeckShow.Snapshot(_host);
            show["event"] = "live";
            var text = show.ToJsonString();
            if (text == _lastLive) return Task.CompletedTask;
            _lastLive = text;
            _ = SendAsync(show);
        }
        catch (Exception ex) { _host.Activity.Error("streamdeck", $"Stream Deck live update failed: {ex.Message}"); }
        finally { Interlocked.Exchange(ref _liveBusy, 0); }
        return Task.CompletedTask;
    }

    JsonObject DoAction(string? id, JsonObject req, Client c)
    {
        var action = req["action"] as JsonObject ?? throw new ArgumentException("Say which recipe: \"action\": {\"id\": \"...\"} or {\"name\": \"...\"}.");
        var wantId = action["id"]?.ToString();
        var wantName = action["name"]?.ToString();
        var recipe = _host.Runtime.Recipes.FirstOrDefault(r => wantId is { Length: > 0 } && string.Equals(r.Id, wantId, StringComparison.OrdinalIgnoreCase))
            ?? _host.Runtime.Recipes.FirstOrDefault(r => wantName is { Length: > 0 } && string.Equals(r.Name, wantName, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"There is no recipe {(wantName ?? wantId ?? "")}. GetActions lists them.");
        if (!recipe.Enabled) throw new ArgumentException($"{recipe.Name} is turned off.");
        var vars = WebSocketApi.Args(req["args"]);
        if (req["buttonId"]?.ToString() is { Length: > 0 } button) vars["sdButtonId"] = button;
        vars["streamDeckClient"] = c.Id;
        _host.Activity.Info("streamdeck", $"Stream Deck ran {recipe.Name}.");
        if (Cuetra.Core.Recipes.RecipeStates.HasStates(recipe))
        {
            var does = vars.GetValueOrDefault(Cuetra.Core.Recipes.RecipeStates.DoVariable)?.ToString()?.Trim();
            // A Stream Deck key is one press. Momentary recipes normally wait for a start trigger and
            // a matching end trigger, so a key flips them instead of only turning them on.
            if (string.IsNullOrWhiteSpace(does))
                does = recipe.Type == Cuetra.Core.Recipes.RecipeType.Momentary
                    ? Cuetra.Core.Recipes.RecipeStates.Flip
                    : Cuetra.Core.Recipes.RecipeStates.DefaultDoes(recipe.Type);
            _ = _host.Runtime.SetStateAsync(recipe.Id, does, vars: vars);
        }
        else _ = _host.Runtime.RunAsync(recipe.Id, vars);
        return Ok(id);
    }

    JsonObject StreamDeckInfo(string? id, JsonObject req, Client c)
    {
        c.Info = req["devices"]?.ToJsonString() ?? req["info"]?.ToJsonString() ?? "";
        _ = Publish(InfoType, c, req["devices"] ?? req["info"]);
        return Ok(id);
    }

    Task Publish(string type, Client c, JsonNode? extra = null)
    {
        var data = new Dictionary<string, object?> { ["streamDeckClient"] = c.Id, ["streamDeckFrom"] = c.From };
        if (extra is not null) data["streamDeckInfo"] = extra.ToJsonString();
        return _host.Bus.PublishAsync(new ShowEvent { Source = Source, Type = type, Data = data });
    }

    /// <summary>Sends a button command to every connected plugin. Simulated runs send nothing.</summary>
    public async Task<int> SendAsync(JsonObject command)
    {
        List<Client> to;
        lock (_gate) to = _listener is null ? new() : _clients.ToList();
        if (to.Count == 0) return 0;
        var sent = 0;
        foreach (var c in to)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await c.SendAsync(command, cts.Token).ConfigureAwait(false);
                sent++;
            }
            catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException or IOException) { }
        }
        return sent;
    }

    /// <summary>Turns a Set Background image into something the plugin can draw: a data URI, SVG, or a URL.</summary>
    public static async Task<string?> ResolveImageAsync(string? image)
    {
        if (string.IsNullOrWhiteSpace(image)) return null;
        var text = image.Trim();
        if (text.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return text;
        if (text.StartsWith("<svg", StringComparison.OrdinalIgnoreCase))
            return "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
        if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            var bytes = await http.GetByteArrayAsync(text).ConfigureAwait(false);
            var mime = text.Contains(".svg", StringComparison.OrdinalIgnoreCase) || (bytes.Length > 4 && bytes[0] == (byte)'<') ? "image/svg+xml" : "image/png";
            return $"data:{mime};base64," + Convert.ToBase64String(bytes);
        }
        if (!Path.IsPathFullyQualified(text) || !File.Exists(text)) throw new ArgumentException($"There is no image at {text}. Use a full path, a URL, a data URI or SVG.");
        var file = await File.ReadAllBytesAsync(text).ConfigureAwait(false);
        var ext = Path.GetExtension(text).ToLowerInvariant();
        var type = ext switch { ".jpg" or ".jpeg" => "image/jpeg", ".gif" => "image/gif", ".webp" => "image/webp", ".svg" => "image/svg+xml", ".bmp" => "image/bmp", _ => "image/png" };
        return $"data:{type};base64," + Convert.ToBase64String(file);
    }

    void Raise() { try { Changed?.Invoke(); } catch { } }

    public async ValueTask DisposeAsync()
    {
        _host.Runtime.StateBook.Changed -= OnRecipeState;
        _host.Timers.Changed -= PushLive;
        _host.Timers.Ticked -= PushLive;
        _host.Speech.Changed -= PushLive;
        _host.Rewards.Changed -= PushLive;
        _host.RecipesReloaded -= OnRecipes;
        _host.Icons.Changed -= OnIcons;
        Stop();
        await Task.CompletedTask;
    }

    sealed class Client : IDisposable
    {
        public Client(WebSocket socket, TcpClient tcp, string id, string from, DateTimeOffset since)
        {
            Socket = socket; _tcp = tcp; Id = id; From = from; Since = since;
        }
        public WebSocket Socket { get; }
        readonly TcpClient _tcp;
        public string Id { get; }
        public string From { get; }
        public DateTimeOffset Since { get; }
        public string Info { get; set; } = "";
        readonly SemaphoreSlim _send = new(1, 1);

        public async Task SendAsync(JsonObject message, CancellationToken ct)
        {
            var bytes = Encoding.UTF8.GetBytes(message.ToJsonString());
            await _send.WaitAsync(ct).ConfigureAwait(false);
            try { await Socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct).ConfigureAwait(false); }
            finally { _send.Release(); }
        }

        public async Task CloseAsync()
        {
            try { await Socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None).ConfigureAwait(false); } catch { }
        }

        public void Dispose()
        {
            try { Socket.Dispose(); } catch { }
            try { _tcp.Dispose(); } catch { }
            _send.Dispose();
        }
    }
}
