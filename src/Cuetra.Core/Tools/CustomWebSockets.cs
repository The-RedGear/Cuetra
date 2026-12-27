using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Tools;

/// <summary>A WebSocket server of your own, for overlays and tools: messages fire WebSocket Custom Server Message.</summary>
public sealed class CustomWsServer
{
    public string Name { get; set; } = "";
    public int Port { get; set; } = 8090;
    /// <summary>The address part, like / or /overlay.</summary>
    public string Endpoint { get; set; } = "/";
    /// <summary>Start it when Cuetra opens.</summary>
    public bool Enabled { get; set; } = true;

    public CustomWsServer Copy() => (CustomWsServer)MemberwiseClone();
}

/// <summary>A WebSocket another app serves, like a game or a tool: Cuetra connects and its messages fire Websocket Client Message.</summary>
public sealed class CustomWsClient
{
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    /// <summary>Connect when Cuetra opens.</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>Try again every few seconds when the connection drops.</summary>
    public bool Reconnect { get; set; } = true;

    public CustomWsClient Copy() => (CustomWsClient)MemberwiseClone();
}

/// <summary>
/// Connections > Custom WebSockets: Streamer.bot's Websocket Clients and Custom Servers.
/// Saved in Connections/websockets.json. Triggers carry Streamer.bot's names: %message% for clients,
/// %data% and %wsSessionId% for servers, plus %wsClientName% or %wsServerName%.
/// </summary>
public sealed class CustomWebSockets : IDisposable
{
    public const string Source = "cuetra";
    public const string ClientOpenedType = "websocket.client.websocket-client-opened";
    public const string ClientClosedType = "websocket.client.websocket-client-closed";
    public const string ClientMessageType = "websocket.client.websocket-client-message";
    public const string ServerOpenedType = "websocket.custom-server.connection-opened";
    public const string ServerClosedType = "websocket.custom-server.connection-closed";
    public const string ServerMessageType = "websocket.custom-server.message";
    public const string ClientKey = "wsClientName";
    public const string ServerKey = "wsServerName";
    const string FileName = "websockets.json";
    const string WsGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";

    sealed class Saved
    {
        public List<CustomWsServer> Servers { get; set; } = new();
        public List<CustomWsClient> Clients { get; set; } = new();
    }

    readonly string _path;
    readonly EventBus _bus;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    readonly Saved _saved = new();
    readonly Dictionary<string, ServerRun> _servers = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, ClientRun> _clients = new(StringComparer.OrdinalIgnoreCase);
    readonly string? _broken;
    bool _disposed;

    public CustomWebSockets(string connectionsDirectory, EventBus bus, ActivityLog activity, bool start = true)
    {
        Directory.CreateDirectory(connectionsDirectory);
        _path = Path.Combine(connectionsDirectory, FileName);
        _bus = bus;
        _activity = activity;
        try
        {
            if (AtomicFile.ReadJson<Saved>(_path) is { } saved)
            {
                _saved.Servers.AddRange(saved.Servers.Where(s => !string.IsNullOrWhiteSpace(s.Name)));
                _saved.Clients.AddRange(saved.Clients.Where(c => !string.IsNullOrWhiteSpace(c.Name)));
            }
        }
        catch (JsonException ex)
        {
            _broken = $"Connections/{FileName} could not be read ({ex.Message}). Fix or remove the file, then restart Cuetra; until then WebSocket clients and servers cannot be changed.";
            _activity.Error("websocket", _broken);
        }
        if (start)
        {
            foreach (var s in Servers.Where(s => s.Enabled)) StartServer(s.Name);
            foreach (var c in Clients.Where(c => c.Enabled)) Connect(c.Name);
        }
    }

    /// <summary>How long a client waits before trying again. Short in tests.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(5);

    public event Action? Changed;

    public IReadOnlyList<CustomWsServer> Servers { get { lock (_gate) return _saved.Servers.Select(s => s.Copy()).ToList(); } }
    public IReadOnlyList<CustomWsClient> Clients { get { lock (_gate) return _saved.Clients.Select(c => c.Copy()).ToList(); } }

    public bool ServerRunning(string name) { lock (_gate) return _servers.ContainsKey(name); }
    public int SessionCount(string name) { lock (_gate) return _servers.TryGetValue(name, out var r) ? r.Count : 0; }
    public IReadOnlyList<string> Sessions(string name) { lock (_gate) return _servers.TryGetValue(name, out var r) ? r.Ids : Array.Empty<string>(); }
    public string ServerStatus(string name)
    {
        lock (_gate)
        {
            if (_servers.TryGetValue(name, out var r)) return r.Count == 0 ? "On, nobody connected" : $"On, {r.Count} connected";
            return _serverProblems.TryGetValue(name, out var p) ? p : "Off";
        }
    }
    readonly Dictionary<string, string> _serverProblems = new(StringComparer.OrdinalIgnoreCase);

    public bool ClientConnected(string name) { lock (_gate) return _clients.TryGetValue(name, out var r) && r.Connected; }
    public string ClientStatus(string name)
    {
        lock (_gate)
        {
            if (!_clients.TryGetValue(name, out var r)) return "Off";
            return r.Connected ? "Connected" : r.Problem ?? "Connecting";
        }
    }

    static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ editing

    public void Save(string? current, CustomWsServer server)
    {
        Check();
        server = server.Copy();
        server.Name = server.Name.Trim();
        server.Endpoint = "/" + (server.Endpoint ?? "").Trim().Trim('/');
        if (server.Name.Length == 0) throw new ArgumentException("Give the server a name, like Overlay.");
        if (server.Port is < 1 or > 65535) throw new ArgumentException("The port is a number from 1 to 65535.");
        lock (_gate)
        {
            if (_saved.Servers.Any(s => Same(s.Name, server.Name) && (current is null || !Same(s.Name, current))))
                throw new ArgumentException($"There is already a server called {server.Name}.");
            if (_saved.Servers.Any(s => s.Port == server.Port && (current is null || !Same(s.Name, current))))
                throw new ArgumentException($"Another server already uses port {server.Port}.");
            var i = current is null ? -1 : _saved.Servers.FindIndex(s => Same(s.Name, current));
            if (i >= 0) _saved.Servers[i] = server; else _saved.Servers.Add(server);
            Write();
        }
        if (current is not null) StopServer(current, save: false);
        if (server.Enabled) StartServer(server.Name, save: false);
        _activity.Info("websocket", current is null ? $"Added the WebSocket server {server.Name} on port {server.Port}." : $"Saved the WebSocket server {server.Name}.");
        Raise();
    }

    public void Save(string? current, CustomWsClient client)
    {
        Check();
        client = client.Copy();
        client.Name = client.Name.Trim();
        client.Url = client.Url.Trim();
        if (client.Name.Length == 0) throw new ArgumentException("Give the client a name, like Game.");
        if (!Uri.TryCreate(client.Url, UriKind.Absolute, out var u) || u.Scheme is not ("ws" or "wss"))
            throw new ArgumentException("Use a WebSocket address, like ws://127.0.0.1:8080/.");
        lock (_gate)
        {
            if (_saved.Clients.Any(c => Same(c.Name, client.Name) && (current is null || !Same(c.Name, current))))
                throw new ArgumentException($"There is already a client called {client.Name}.");
            var i = current is null ? -1 : _saved.Clients.FindIndex(c => Same(c.Name, current));
            if (i >= 0) _saved.Clients[i] = client; else _saved.Clients.Add(client);
            Write();
        }
        if (current is not null) Disconnect(current, save: false);
        if (client.Enabled) Connect(client.Name, save: false);
        _activity.Info("websocket", current is null ? $"Added the WebSocket client {client.Name} for {client.Url}." : $"Saved the WebSocket client {client.Name}.");
        Raise();
    }

    public void DeleteServer(string name)
    {
        Check();
        StopServer(name, save: false);
        lock (_gate) { if (_saved.Servers.RemoveAll(s => Same(s.Name, name)) == 0) return; Write(); }
        _activity.Info("websocket", $"Deleted the WebSocket server {name}.");
        Raise();
    }

    public void DeleteClient(string name)
    {
        Check();
        Disconnect(name, save: false);
        lock (_gate) { if (_saved.Clients.RemoveAll(c => Same(c.Name, name)) == 0) return; Write(); }
        _activity.Info("websocket", $"Deleted the WebSocket client {name}.");
        Raise();
    }

    void Check() { if (_broken is not null) throw new InvalidOperationException(_broken); }
    void Write() => AtomicFile.WriteJson(_path, _saved);
    void Raise() { try { Changed?.Invoke(); } catch { } }

    void Remember(Action<Saved> change)
    {
        if (_broken is not null) return;
        lock (_gate) { change(_saved); Write(); }
    }

    // ------------------------------------------------------------------ servers

    /// <summary>Starts a server. Returns false with the reason in Activity when it cannot. save keeps it on after a restart.</summary>
    public bool StartServer(string name, bool save = true)
    {
        CustomWsServer? s;
        lock (_gate)
        {
            if (_disposed) return false;
            s = _saved.Servers.FirstOrDefault(x => Same(x.Name, name))?.Copy();
            if (s is null) return false;
            if (_servers.ContainsKey(s.Name)) return true;
        }
        if (save) Remember(d => d.Servers.First(x => Same(x.Name, name)).Enabled = true);
        try
        {
            var run = new ServerRun(this, s);
            lock (_gate) { _servers[s.Name] = run; _serverProblems.Remove(s.Name); }
            _activity.Info("websocket", $"WebSocket server {s.Name} on at ws://127.0.0.1:{s.Port}{s.Endpoint}.");
            Raise();
            return true;
        }
        catch (SocketException ex)
        {
            var why = $"Port {s.Port} is in use ({ex.SocketErrorCode}). Pick another port.";
            lock (_gate) _serverProblems[s.Name] = why;
            _activity.Error("websocket", $"WebSocket server {s.Name} could not start: {why}");
            Raise();
            return false;
        }
    }

    public void StopServer(string name, bool save = true)
    {
        ServerRun? run;
        lock (_gate) { _servers.Remove(name, out run); _serverProblems.Remove(name); }
        if (save) Remember(d => { if (d.Servers.FirstOrDefault(x => Same(x.Name, name)) is { } s) s.Enabled = false; });
        if (run is null) return;
        run.Dispose();
        _activity.Info("websocket", $"WebSocket server {run.Name} stopped.");
        Raise();
    }

    /// <summary>Sends text to one session, or every session when session is empty. Returns how many got it.</summary>
    public async Task<int> SendToServerAsync(string name, string? session, string text, CancellationToken ct = default)
    {
        ServerRun? run;
        lock (_gate) _servers.TryGetValue(name, out run);
        if (run is null) throw new InvalidOperationException($"The WebSocket server {name} is not running.");
        return await run.SendAsync(session, text, ct).ConfigureAwait(false);
    }

    sealed class ServerRun : IDisposable
    {
        readonly CustomWebSockets _owner;
        readonly CustomWsServer _def;
        readonly TcpListener _listener;
        readonly CancellationTokenSource _stop = new();
        readonly Dictionary<string, Session> _sessions = new();

        public ServerRun(CustomWebSockets owner, CustomWsServer def)
        {
            _owner = owner;
            _def = def;
            _listener = new TcpListener(IPAddress.Loopback, def.Port);
            _listener.Start();
            _ = AcceptAsync();
        }

        public string Name => _def.Name;
        public int Count { get { lock (_sessions) return _sessions.Count; } }
        public IReadOnlyList<string> Ids { get { lock (_sessions) return _sessions.Keys.ToList(); } }

        async Task AcceptAsync()
        {
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    var tcp = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
                    _ = ServeAsync(tcp);
                }
            }
            catch (Exception) when (_stop.IsCancellationRequested) { }
            catch (ObjectDisposedException) { }
        }

        async Task ServeAsync(TcpClient tcp)
        {
            Session? session = null;
            try
            {
                var stream = tcp.GetStream();
                using (var hs = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
                {
                    hs.CancelAfter(TimeSpan.FromSeconds(5));
                    if (!await HandshakeAsync(stream, _def.Endpoint, hs.Token).ConfigureAwait(false)) return;
                }
                var ws = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true, KeepAliveInterval = TimeSpan.FromSeconds(30) });
                session = new Session(Guid.NewGuid().ToString("N")[..12], ws);
                lock (_sessions) _sessions[session.Id] = session;
                _owner.Raise();
                _owner.Publish(ServerOpenedType, ServerData(session.Id));
                await ReadAsync(ws, _stop.Token, text =>
                {
                    var data = ServerData(session.Id);
                    data["data"] = text;
                    data["message"] = text;
                    _owner.Publish(ServerMessageType, data);
                }).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or SocketException or WebSocketException or OperationCanceledException or ObjectDisposedException) { }
            catch (Exception e) { _owner._activity.Error("websocket", $"A connection to the WebSocket server {Name} failed: {e.Message}"); }
            finally
            {
                if (session is not null)
                {
                    lock (_sessions) _sessions.Remove(session.Id);
                    session.Dispose();
                    if (!_stop.IsCancellationRequested) _owner.Publish(ServerClosedType, ServerData(session.Id));
                    _owner.Raise();
                }
                tcp.Dispose();
            }
        }

        Dictionary<string, object?> ServerData(string id) => new() { [ServerKey] = Name, ["wsSessionId"] = id };

        public async Task<int> SendAsync(string? sessionId, string text, CancellationToken ct)
        {
            List<Session> to;
            lock (_sessions)
            {
                if (string.IsNullOrWhiteSpace(sessionId)) to = _sessions.Values.ToList();
                else if (_sessions.TryGetValue(sessionId.Trim(), out var one)) to = new() { one };
                else throw new InvalidOperationException($"Nobody with session {sessionId} is connected to {Name}.");
            }
            var sent = 0;
            foreach (var s in to)
                if (await s.SendAsync(text, ct).ConfigureAwait(false)) sent++;
            return sent;
        }

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
            List<Session> all;
            lock (_sessions) { all = _sessions.Values.ToList(); _sessions.Clear(); }
            foreach (var s in all) s.Dispose();
        }
    }

    sealed class Session(string id, WebSocket ws) : IDisposable
    {
        readonly SemaphoreSlim _send = new(1, 1);
        public string Id { get; } = id;

        public async Task<bool> SendAsync(string text, CancellationToken ct)
        {
            await _send.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (ws.State != WebSocketState.Open) return false;
                await ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
                return true;
            }
            catch (Exception e) when (e is WebSocketException or IOException or ObjectDisposedException) { return false; }
            finally { _send.Release(); }
        }

        public void Dispose() { try { ws.Abort(); } catch { } ws.Dispose(); }
    }

    /// <summary>Reads the upgrade for this endpoint and answers 101. Pages from other sites are turned away.</summary>
    static async Task<bool> HandshakeAsync(NetworkStream stream, string endpoint, CancellationToken ct)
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
        var first = lines[0].Split(' ');
        var path = first.Length > 1 ? first[1].Split('?')[0] : "";
        if (first[0] != "GET" || !headers.TryGetValue("sec-websocket-key", out var key)
            || !headers.GetValueOrDefault("upgrade", "").Contains("websocket", StringComparison.OrdinalIgnoreCase))
            return await Refuse("426 Upgrade Required", "Connect with a WebSocket client.").ConfigureAwait(false);
        if (!string.Equals(path.TrimEnd('/'), endpoint.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
            return await Refuse("404 Not Found", $"This server answers at {endpoint}.").ConfigureAwait(false);
        if (headers.TryGetValue("origin", out var origin) && !Hosting.WebSocketApi.LocalOrigin(origin))
            return await Refuse("403 Forbidden", "Web pages from other sites cannot connect to Cuetra.").ConfigureAwait(false);
        var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + WsGuid)));
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"), ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>Reads whole text messages until the socket closes. Binary messages are skipped.</summary>
    static async Task ReadAsync(WebSocket ws, CancellationToken ct, Action<string> onText)
    {
        var buffer = new byte[16 * 1024];
        var message = new MemoryStream();
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            var r = await ws.ReceiveAsync(buffer, ct).ConfigureAwait(false);
            if (r.MessageType == WebSocketMessageType.Close)
            {
                try { await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, ct).ConfigureAwait(false); } catch { }
                return;
            }
            message.Write(buffer, 0, r.Count);
            if (message.Length > 1024 * 1024) { message.SetLength(0); continue; }
            if (!r.EndOfMessage) continue;
            if (r.MessageType == WebSocketMessageType.Text) onText(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length));
            message.SetLength(0);
        }
    }

    // ------------------------------------------------------------------ clients

    /// <summary>Connects a client, and keeps it connected when it has Reconnect. save keeps it on after a restart.</summary>
    public bool Connect(string name, bool save = true)
    {
        CustomWsClient? c;
        lock (_gate)
        {
            if (_disposed) return false;
            c = _saved.Clients.FirstOrDefault(x => Same(x.Name, name))?.Copy();
            if (c is null) return false;
            if (_clients.ContainsKey(c.Name)) return true;
            _clients[c.Name] = new ClientRun(this, c);
        }
        if (save) Remember(d => d.Clients.First(x => Same(x.Name, name)).Enabled = true);
        Raise();
        return true;
    }

    public void Disconnect(string name, bool save = true)
    {
        ClientRun? run;
        lock (_gate) _clients.Remove(name, out run);
        if (save) Remember(d => { if (d.Clients.FirstOrDefault(x => Same(x.Name, name)) is { } c) c.Enabled = false; });
        run?.Dispose();
        Raise();
    }

    public async Task SendToClientAsync(string name, string text, CancellationToken ct = default)
    {
        ClientRun? run;
        lock (_gate) _clients.TryGetValue(name, out run);
        if (run is null || !run.Connected) throw new InvalidOperationException($"The WebSocket client {name} is not connected.");
        if (!await run.SendAsync(text, ct).ConfigureAwait(false)) throw new InvalidOperationException($"The WebSocket client {name} lost its connection while sending.");
    }

    sealed class ClientRun : IDisposable
    {
        readonly CustomWebSockets _owner;
        readonly CustomWsClient _def;
        readonly CancellationTokenSource _stop = new();
        readonly SemaphoreSlim _send = new(1, 1);
        ClientWebSocket? _ws;

        public ClientRun(CustomWebSockets owner, CustomWsClient def)
        {
            _owner = owner;
            _def = def;
            _ = RunAsync();
        }

        public bool Connected => _ws?.State == WebSocketState.Open;
        public string? Problem { get; private set; }

        async Task RunAsync()
        {
            var warned = false;
            while (!_stop.IsCancellationRequested)
            {
                using var ws = new ClientWebSocket();
                _ws = ws;
                var opened = false;
                try
                {
                    using (var connect = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
                    {
                        connect.CancelAfter(TimeSpan.FromSeconds(10));
                        await ws.ConnectAsync(new Uri(_def.Url), connect.Token).ConfigureAwait(false);
                    }
                    opened = true;
                    warned = false;
                    Problem = null;
                    _owner._activity.Info("websocket", $"WebSocket client {_def.Name} connected to {_def.Url}.");
                    _owner.Raise();
                    _owner.Publish(ClientOpenedType, Data());
                    await ReadAsync(ws, _stop.Token, text =>
                    {
                        var data = Data();
                        data["message"] = text;
                        _owner.Publish(ClientMessageType, data);
                    }).ConfigureAwait(false);
                }
                catch (Exception e) when (e is WebSocketException or IOException or OperationCanceledException or SocketException or HttpRequestException)
                {
                    if (!opened && !_stop.IsCancellationRequested)
                    {
                        Problem = "Cannot reach it";
                        if (!warned)
                        {
                            _owner._activity.Warn("websocket", $"WebSocket client {_def.Name} cannot reach {_def.Url}. Check that the app is running{(_def.Reconnect ? "; Cuetra keeps trying" : "")}.");
                            warned = true;
                        }
                        _owner.Raise();
                    }
                }
                _ws = null;
                if (opened)
                {
                    if (!_stop.IsCancellationRequested) _owner._activity.Info("websocket", $"WebSocket client {_def.Name} lost its connection to {_def.Url}.");
                    _owner.Publish(ClientClosedType, Data());
                    _owner.Raise();
                }
                if (!_def.Reconnect || _stop.IsCancellationRequested) break;
                try { await Task.Delay(_owner.RetryDelay, _stop.Token).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
            }
            if (!_stop.IsCancellationRequested) Problem ??= "Disconnected";
            _owner.Raise();
        }

        Dictionary<string, object?> Data() => new() { [ClientKey] = _def.Name };

        public async Task<bool> SendAsync(string text, CancellationToken ct)
        {
            var ws = _ws;
            if (ws is null) return false;
            await _send.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (ws.State != WebSocketState.Open) return false;
                await ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
                return true;
            }
            catch (Exception e) when (e is WebSocketException or IOException or ObjectDisposedException) { return false; }
            finally { _send.Release(); }
        }

        public void Dispose()
        {
            _stop.Cancel();
            try { _ws?.Abort(); } catch { }
        }
    }

    void Publish(string type, Dictionary<string, object?> data) =>
        _ = _bus.PublishAsync(new ShowEvent { Source = Source, Type = type, Data = data });

    public void Dispose()
    {
        List<ServerRun> servers; List<ClientRun> clients;
        lock (_gate)
        {
            _disposed = true;
            servers = _servers.Values.ToList();
            clients = _clients.Values.ToList();
            _servers.Clear();
            _clients.Clear();
        }
        foreach (var s in servers) s.Dispose();
        foreach (var c in clients) c.Dispose();
    }
}
