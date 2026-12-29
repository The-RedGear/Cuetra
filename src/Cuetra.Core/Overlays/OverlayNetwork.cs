using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cuetra.Core.Hosting;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Overlays;

/// <summary>What is saved in Connections/overlay-network.json. The key in the addresses is with the sign-ins instead.</summary>
public sealed class OverlayNetworkSettings
{
    public bool Enabled { get; set; }
    public int Port { get; set; } = OverlayNetwork.DefaultPort;

    /// <summary>What goes in the addresses: one of this PC's network addresses, or its name. Null: Cuetra picks.</summary>
    public string? Host { get; set; }

    /// <summary>What the addresses in OBS have now, as far as Cuetra knows. Different from the current one when the address changed.</summary>
    public string? Given { get; set; }
}

/// <summary>A home network address of this PC. Main: the one that goes to your router.</summary>
public sealed record LanAddress(string Address, string Name, bool Main);

/// <summary>Another PC that opened overlays: its address, whether that was OBS, and what it has open now.</summary>
public sealed record OverlayViewer(string Address, bool IsObs, IReadOnlyList<string> Pages, DateTimeOffset LastSeen)
{
    public bool IsConnected => Pages.Count > 0;
}

public enum OverlayNetworkState { Off, Waiting, Connected, NoNetwork, PortTaken, Moved, Broken }

/// <summary>
/// "OBS is on another PC": lets OBS on your home network open your overlays, every kind through this one
/// door. It answers only private network addresses and only with the key in the address, and it hands out
/// overlay pages, their files and the events they need. The chat dock, settings, sign-ins and the rest of
/// Cuetra are not behind it. Off until you turn it on.
/// </summary>
public sealed partial class OverlayNetwork : IDisposable
{
    public const int DefaultPort = 18767;
    public const string FileName = "overlay-network.json";
    const string KeySecret = "overlay-network-key", BuiltIn = "cuetra";
    /// <summary>A page that asks for news by itself counts as open this long after it last did.</summary>
    const int SeenFor = 6000;

    readonly ShowHost _host;
    readonly string _path;
    readonly Func<IReadOnlyList<LanAddress>> _addresses;
    readonly IPAddress _listenOn;
    readonly int? _testPort;
    readonly object _gate = new();
    readonly SemaphoreSlim _slots = new(96);
    readonly ConcurrentDictionary<string, Viewer> _viewers = new();
    readonly ConcurrentDictionary<string, long> _told = new();
    readonly ConcurrentDictionary<string, (long At, HashSet<string> Files)> _linked = new();
    readonly Timer _watch;
    OverlayNetworkSettings _settings;
    IReadOnlyList<LanAddress> _now = Array.Empty<LanAddress>();
    TcpListener? _listener;
    CancellationTokenSource? _stop;
    string? _key;
    string _shown = "";
    int _port, _ticks;

    sealed class Viewer
    {
        public bool IsObs;
        public DateTimeOffset LastSeen;
        public readonly Dictionary<string, (long At, int Open)> Pages = new();
    }

    /// <param name="addresses">Tests: this PC's addresses, and then it listens on this PC only, on a free port.</param>
    public OverlayNetwork(ShowHost host, Func<IReadOnlyList<LanAddress>>? addresses = null)
    {
        _host = host;
        _addresses = addresses ?? ThisPc;
        _listenOn = addresses is null ? IPAddress.Any : IPAddress.Loopback;
        _testPort = addresses is null ? null : 0;
        _path = Path.Combine(host.Paths.Connections, FileName);
        try { _settings = AtomicFile.ReadJson<OverlayNetworkSettings>(_path) ?? new(); }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            host.Activity.Error("overlays", $"Connections/{FileName} could not be read ({ex.Message}), so OBS on another PC cannot open your overlays. Fix or delete the file, then restart Cuetra.");
            _settings = new();
            Broken = true;
        }
        host.Overlay.NetworkUrl = () => Address(BuiltIn, "");
        _watch = new Timer(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);
        NetworkChange.NetworkAddressChanged += OnNetwork;
    }

    public bool Broken { get; }

    /// <summary>Turned on or off, another address, or another PC came or went. Any thread.</summary>
    public event Action? Changed;

    public bool IsOn { get { lock (_gate) return _settings.Enabled && !Broken; } }
    public bool IsListening { get { lock (_gate) return _listener is not null; } }
    public int Port { get { lock (_gate) return _listener is null ? _settings.Port : _port; } }

    /// <summary>What you can put in the addresses: this PC's network addresses, the best one first, then its name.</summary>
    public IReadOnlyList<LanAddress> Choices { get { lock (_gate) return _now.Append(new(Environment.MachineName, "This PC's name", false)).ToList(); } }

    /// <summary>The choice you made, or null when Cuetra picks.</summary>
    public string? Picked { get { lock (_gate) return _settings.Host; } }

    /// <summary>What goes in the addresses now, or null when this PC is on no home network.</summary>
    public string? HostNow { get { lock (_gate) return HostFor(_settings); } }

    /// <summary>What the addresses in OBS still have, when that is not the current one any more.</summary>
    public string? MovedFrom { get { lock (_gate) return HostFor(_settings) is { } now && _settings.Given is { } given && !given.Equals(now, StringComparison.OrdinalIgnoreCase) ? given : null; } }

    string? HostFor(OverlayNetworkSettings s)
    {
        if (_now.Count == 0) return null;
        if (s.Host is not { } h) return _now[0].Address;
        // A picked address this PC no longer has would send OBS nowhere. A name stays right.
        return !IPAddress.TryParse(h, out _) || _now.Any(a => a.Address == h) ? h : _now[0].Address;
    }

    public OverlayNetworkState State
    {
        get
        {
            if (Broken) return OverlayNetworkState.Broken;
            if (!IsOn) return OverlayNetworkState.Off;
            if (HostNow is null) return OverlayNetworkState.NoNetwork;
            if (!IsListening) return OverlayNetworkState.PortTaken;
            if (Viewers.Any(v => v.IsConnected)) return OverlayNetworkState.Connected;
            return MovedFrom is null ? OverlayNetworkState.Waiting : OverlayNetworkState.Moved;
        }
    }

    /// <summary>The other PCs that opened an overlay since Cuetra started, the ones connected now first.</summary>
    public IReadOnlyList<OverlayViewer> Viewers
    {
        get
        {
            var now = Environment.TickCount64;
            return _viewers.Select(v =>
            {
                lock (v.Value) return new OverlayViewer(v.Key, v.Value.IsObs, v.Value.Pages.Where(p => p.Value.Open > 0 || now - p.Value.At < SeenFor).Select(p => p.Key).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList(), v.Value.LastSeen);
            }).OrderByDescending(v => v.IsConnected).ThenByDescending(v => v.LastSeen).ToList();
        }
    }

    // ------------------------------------------------------------------ changing it

    public void Start()
    {
        if (!IsOn) return;
        Look();
        Listen();
    }

    public void TurnOn(bool on) => Change(s => { s.Enabled = on; s.Given = null; });

    /// <summary>The address to use, or null to let Cuetra pick. Addresses already in OBS need the new one.</summary>
    public void Use(string? host) => Change(s => s.Host = host);

    public void UsePort(int port)
    {
        if (port is < 1024 or > 65535) throw new ArgumentException($"The port is a number from 1024 to 65535. Cuetra's own is {DefaultPort}.");
        if (port is AddedOverlayServer.DefaultPort or 18764 or Tools.WebhookServer.DefaultPort) throw new ArgumentException($"Cuetra already uses port {port} for something else. Pick another one, like {DefaultPort}.");
        Change(s => s.Port = port);
    }

    /// <summary>OBS has the current address now, so the notice about the old one goes away.</summary>
    public void Updated() => Change(s => s.Given = HostFor(s), restart: false);

    /// <summary>New keys: every address given out before stops working at once, and open pages are cut off.</summary>
    public void NewKeys()
    {
        lock (_gate) _host.Secrets.Save(KeySecret, _key = MakeKey());
        _host.Activity.Info("overlays", "Made new overlay addresses for the other PC. The old ones no longer work. Copy each overlay's address into OBS again.");
        if (IsOn) Listen();
        Raise();
    }

    void Change(Action<OverlayNetworkSettings> change, bool restart = true)
    {
        if (Broken) throw new ArgumentException($"Connections/{FileName} could not be read, so this cannot change. Fix or delete the file, then restart Cuetra.");
        lock (_gate)
        {
            _now = _addresses().ToArray();
            var s = new OverlayNetworkSettings { Enabled = _settings.Enabled, Port = _settings.Port, Host = _settings.Host, Given = _settings.Given };
            change(s);
            if (s.Enabled) s.Given ??= HostFor(s);
            Directory.CreateDirectory(_host.Paths.Connections);
            AtomicFile.WriteJson(_path, s);
            _settings = s;
        }
        if (restart) { if (IsOn) Listen(); else Close(); }
        Raise();
    }

    void Raise() { try { Changed?.Invoke(); } catch { } }

    // ------------------------------------------------------------------ this PC's addresses

    void OnNetwork(object? sender, EventArgs e) { if (IsOn) _watch.Change(1500, 2000); }

    /// <summary>Looks at this PC's addresses again. Says so when the one OBS uses is gone.</summary>
    public void Look()
    {
        string? was, now;
        lock (_gate)
        {
            was = HostFor(_settings);
            _now = _addresses().ToArray();
            now = HostFor(_settings);
            if (_settings.Given is null && now is not null) _settings.Given = now;
        }
        if (was == now) return;
        if (now is not null && MovedFrom is { } old)
            _host.Activity.Warn("overlays", $"This PC's network address changed from {old} to {now}, so OBS on the other PC cannot find your overlays. Copy their addresses into OBS again, or have your router always give this PC the same address.");
        Raise();
    }

    void Tick()
    {
        if (!IsOn) return;
        if (++_ticks % 8 == 0) { Look(); if (!IsListening) Listen(); }
        // Only what the page shows counts as a change, not every request.
        var shown = State + string.Join("|", Viewers.Select(v => v.Address + v.IsObs + string.Join(",", v.Pages)));
        if (shown == _shown) return;
        _shown = shown;
        Raise();
    }

    /// <summary>10.x, 172.16 to 172.31, 192.168.x, a direct cable (169.254.x) and this PC. Nothing on the internet.</summary>
    public static bool IsHome(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254;
    }

    static IReadOnlyList<LanAddress> ThisPc()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .SelectMany(n =>
                {
                    var ip = n.GetIPProperties();
                    var router = ip.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                    return ip.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && IsHome(a.Address)).Select(a => (new LanAddress(a.Address.ToString(), n.Name, router), Real: n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.GigabitEthernet));
                })
                .OrderByDescending(a => a.Item1.Main).ThenByDescending(a => a.Real).ThenBy(a => a.Item1.Address.StartsWith("169.254.", StringComparison.Ordinal)).Select(a => a.Item1).ToList();
        }
        catch (NetworkInformationException) { return Array.Empty<LanAddress>(); }
    }

    // ------------------------------------------------------------------ addresses and their keys

    static string MakeKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    /// <summary>The key of one overlay, or of the ones Cuetra makes. Each has its own, so one page cannot open another.</summary>
    string KeyFor(string id)
    {
        string key;
        lock (_gate)
        {
            if (_key is null && (_key = _host.Secrets.Load(KeySecret)) is not { Length: >= 32 }) _host.Secrets.Save(KeySecret, _key = MakeKey());
            key = _key;
        }
        return Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(id)), 0, 18).Replace('+', '-').Replace('/', '_');
    }

    string? Address(string id, string rest)
    {
        if (!IsOn) return null;
        string? host;
        lock (_gate) host = HostFor(_settings) ?? _settings.Given;
        return host is null ? null : $"http://{host}:{Port}/{KeyFor(id)}/{rest}";
    }

    static string Escaped(string path) => string.Join('/', path.Replace('\\', '/').Split('/').Select(Uri.EscapeDataString));

    /// <summary>The address to give OBS for an overlay on the Workspace list, wherever OBS is.</summary>
    public string AddressFor(OverlayEntry e)
    {
        var library = _host.OverlayLibrary;
        var full = e.Connected?.WebAddress is null ? library.FullPathOf(e) : "";
        if (e.Connected is { } c) return Address(e.Id, c.WebAddress is not null ? "" : Escaped(Path.GetRelativePath(library.RootOf(c), full))) ?? _host.AddedOverlays.Address(e);
        if (library.IsServed(e)) return library.Address(e, _host.Overlay.ObsUrl);
        return Address(e.Id, Escaped(Path.GetRelativePath(OverlayAdder.RootFor(full), full))) ?? library.Address(e, _host.Overlay.Url);
    }

    // ------------------------------------------------------------------ the door

    void Listen()
    {
        Close();
        int port;
        // Tests listen on a free port, unless the test picked one, so two tests can run together.
        // Tests ask for a free port the first time, then keep it, so New keys does not move every address.
        lock (_gate) port = _testPort is not null && _settings.Port == DefaultPort ? (_port != 0 ? _port : _testPort.Value) : _settings.Port;
        try
        {
            var l = new TcpListener(_listenOn, port);
            // Without this, Windows lets another program share the port and take some of the requests.
            if (OperatingSystem.IsWindows()) l.ExclusiveAddressUse = true;
            l.Start();
            var stop = new CancellationTokenSource();
            lock (_gate) { _listener = l; _stop = stop; _port = ((IPEndPoint)l.LocalEndpoint).Port; }
            _told.TryRemove("port", out _);
            _host.Activity.Info("overlays", $"OBS on another PC can open your overlays, on port {_port}.");
            _ = AcceptAsync(l, stop.Token);
        }
        catch (SocketException ex)
        {
            if (Once("port")) _host.Activity.Error("overlays", $"OBS on another PC cannot open your overlays: {(ex.SocketErrorCode == SocketError.AccessDenied ? $"Windows keeps port {port} for itself" : $"another program is using port {port}")}. Close that program, or pick another port on Overlays > OBS on another PC and copy the addresses again. Cuetra keeps trying.");
        }
        _watch.Change(2000, 2000);
    }

    void Close()
    {
        TcpListener? l; CancellationTokenSource? stop;
        lock (_gate) { (l, stop) = (_listener, _stop); _listener = null; _stop = null; }
        _watch.Change(Timeout.Infinite, Timeout.Infinite);
        stop?.Cancel();
        l?.Stop();
        _viewers.Clear();
    }

    /// <summary>True the first time, and again after ten minutes, so one lost page cannot fill Activity.</summary>
    bool Once(string what)
    {
        var now = Environment.TickCount64;
        if (_told.TryGetValue(what, out var at) && now - at < 600_000) return false;
        if (_told.Count > 200) _told.Clear();
        _told[what] = now;
        return true;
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
        catch (Exception ex) when (ex is ObjectDisposedException or SocketException) { }
    }

    async Task ServeAsync(TcpClient tcp, CancellationToken token)
    {
        using var _ = tcp;
        var held = false;
        try
        {
            if (tcp.Client.RemoteEndPoint is not IPEndPoint { Address: var from } || tcp.Client.LocalEndPoint is not IPEndPoint { Address: var here }) return;
            if (!IsHome(from) || !IsHome(here))
            {
                if (Once("away " + from)) _host.Activity.Warn("overlays", $"Turned away {from}, which is not on your home network. Only PCs there can open your overlays.");
                return;
            }
            if (!(held = await _slots.WaitAsync(5000, token).ConfigureAwait(false))) return;
            using var stream = tcp.GetStream();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(TimeSpan.FromSeconds(10));
            if (await AddedOverlayServer.ReadAsync(stream, limit.Token).ConfigureAwait(false) is not { } req) return;
            Task Say(string status, string text, string extra = "") => AddedOverlayServer.WriteAsync(stream, status, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text), extra + "Referrer-Policy: same-origin\r\nX-Content-Type-Options: nosniff\r\n", req, limit.Token);

            var host = req.Header("host");
            // An address or this PC's name, so a website that points its own name here gets nothing.
            if (!IsThisPc(host)) { await Say("403 Forbidden", "This address is not one of Cuetra's.").ConfigureAwait(false); return; }

            if (req.Path == "/favicon.ico") { await Say("204 No Content", "").ConfigureAwait(false); return; }
            var (id, path, page) = Target(req, host);
            if (id is null)
            {
                if (Once("key " + from)) _host.Activity.Warn("overlays", $"{from} asked for an overlay with an address that does not work any more. Copy the overlay's address into OBS again.");
                await Say("404 Not Found", "This address does not work any more. Copy it from Cuetra again.").ConfigureAwait(false);
                return;
            }
            var entry = id == BuiltIn ? null : _host.OverlayLibrary.Find(id);
            var name = entry?.Name ?? NameOf(page);
            var other = !from.Equals(here) && !_now.Any(a => a.Address == from.ToString());
            if (other && name is not null) See(from, req.Header("user-agent"), name, 0, host);

            var key = "/" + KeyFor(id);
            if (AddedOverlayServer.IsSocket(req))
            {
                if (entry?.Connected is null) { await Say("404 Not Found", "Nothing here takes a WebSocket.").ConfigureAwait(false); return; }
                // This line stays open as long as the page does, so it does not use up a place in the queue.
                _slots.Release();
                held = false;
                if (other) See(from, req.Header("user-agent"), entry.Name, 1, host);
                try { await _host.AddedOverlays.HandleAsync(tcp, stream, req with { Path = path }, entry, new($"http://{host}", key), token).ConfigureAwait(false); }
                finally { if (other) See(from, req.Header("user-agent"), entry.Name, -1, host); }
                return;
            }
            if (req.Method is not ("GET" or "HEAD")) { await Say("405 Method Not Allowed", "Overlays can only be read.").ConfigureAwait(false); return; }

            // Asked for as /style.css, without the key. What a style or a script asks for next is looked up from where it is, so it gets the full address.
            if (!req.Path.StartsWith(key + "/", StringComparison.Ordinal) && !Data.Contains(path) && Path.GetExtension(path).ToLowerInvariant() is ".css" or ".js" or ".mjs" or ".html" or ".htm")
            {
                await Say("307 Temporary Redirect", "", $"Location: {key}{Escaped(path)}{(req.Query.Length > 0 ? "?" + req.Query : "")}\r\n").ConfigureAwait(false);
                return;
            }
            if (entry?.Connected is not null) { await _host.AddedOverlays.HandleAsync(tcp, stream, req with { Path = path }, entry, new($"http://{host}", key), token).ConfigureAwait(false); return; }

            var (status, type, body) = entry is null ? Own(path, req.Query, key) : Linked(entry, path, req.Query, key);
            limit.CancelAfter(TimeSpan.FromMinutes(5));   // a big video takes as long as it takes
            await AddedOverlayServer.WriteAsync(stream, status, type, body, "Referrer-Policy: same-origin\r\nX-Content-Type-Options: nosniff\r\nCross-Origin-Resource-Policy: same-origin\r\n", req, limit.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException or WebSocketException or UnauthorizedAccessException) { }
        catch (Exception e) { if (Once("failed " + e.Message)) _host.Activity.Error("overlays", $"An overlay could not be shown on the other PC: {e.Message}"); }
        finally { if (held) _slots.Release(); }
    }

    static bool IsThisPc(string host)
    {
        if (host.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or ':' or '_'))) return false;
        var name = host.Split(':')[0];
        return IPAddress.TryParse(name, out var ip) ? IsHome(ip) : name.Split('.')[0].Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase) && name.Split('.') is { Length: 1 } or { Length: 2 } && (!name.Contains('.') || name.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".lan", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".home", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Whose address this is, the path without the key, and the page it is for. A page's own /files come without the key, so the page that asks tells.</summary>
    (string? Id, string Path, string Page) Target(AddedOverlayServer.Request req, string host)
    {
        if (Split(req.Path) is var (id, path))
            return (id, path, Asker(req, host) is var (sameId, from) && sameId == id && NameOf(path) is null ? from : path);
        return Asker(req, host) is var (askerId, page) ? (askerId, req.Path, page) : (null, req.Path, "");
    }

    (string Id, string Path)? Asker(AddedOverlayServer.Request req, string host) =>
        Uri.TryCreate(req.Header("referer"), UriKind.Absolute, out var u) && u.Authority.Equals(host, StringComparison.OrdinalIgnoreCase) ? Split(Uri.UnescapeDataString(u.AbsolutePath)) : null;

    (string Id, string Path)? Split(string path)
    {
        var parts = path.Split('/', 3);
        if (parts.Length < 2 || parts[1].Length != 24) return null;
        var given = Encoding.UTF8.GetBytes(parts[1]);
        foreach (var id in _host.OverlayLibrary.All.Select(e => e.Id).Prepend(BuiltIn))
            if (CryptographicOperations.FixedTimeEquals(given, Encoding.UTF8.GetBytes(KeyFor(id)))) return (id, "/" + (parts.Length > 2 ? parts[2] : ""));
        return null;
    }

    /// <summary>What to call a page Cuetra makes or serves from UserData/Overlays. Null for a file or data.</summary>
    string? NameOf(string path)
    {
        if (OverlayTheme.Overlays.FirstOrDefault(o => "/" + o.Path == path) is { } own) return own.Title;
        if (!path.StartsWith("/o/", StringComparison.Ordinal) || Path.GetExtension(path).ToLowerInvariant() is not (".html" or ".htm" or "")) return null;
        return _host.OverlayLibrary.All.FirstOrDefault(e => e.Path.Equals(path[3..], StringComparison.OrdinalIgnoreCase))?.Name ?? path[3..];
    }

    void See(IPAddress from, string agent, string page, int open, string host)
    {
        var v = _viewers.GetOrAdd(from.ToString(), _ => new Viewer());
        bool first;
        lock (v)
        {
            first = v.Pages.Count == 0;
            var had = v.Pages.GetValueOrDefault(page);
            v.Pages[page] = (Environment.TickCount64, Math.Max(0, had.Open + open));
            v.LastSeen = DateTimeOffset.Now;
            v.IsObs |= agent.Contains("OBS/", StringComparison.OrdinalIgnoreCase);
        }
        if (first) _host.Activity.Info("overlays", $"{(v.IsObs ? "OBS" : "A browser")} on {from} opened {page}. The other PC can reach your overlays.");
        // It came in by the current address, so OBS has that one now.
        var name = host.Split(':')[0];
        if (MovedFrom is not null && name.Equals(HostNow, StringComparison.OrdinalIgnoreCase)) Updated();
        else if (first) { Tick(); }
    }

    // ------------------------------------------------------------------ what is behind it

    static (string, string, byte[]) Text(string status, string text) => (status, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text));

    /// <summary>What overlay pages read. Together with the overlays, their fonts and /o/, this is everything another PC gets from Cuetra's own server.</summary>
    static readonly HashSet<string> Data = new(StringComparer.Ordinal)
        { "/cuetra.js", "/theme.js", "/theme.json", "/alert", "/events", "/chat.json", "/credits.json", "/leaderboard.json", "/voice.json", "/timers", "/goals" };

    /// <summary>Cuetra's own overlays and your pages in UserData/Overlays. Not the dock, which has controls in it, and nothing else that is not named here.</summary>
    (string Status, string Type, byte[] Body) Own(string path, string query, string key)
    {
        var file = path.StartsWith("/o/", StringComparison.Ordinal);
        if (!file && !Data.Contains(path) && !path.StartsWith("/fonts/", StringComparison.Ordinal) && !OverlayTheme.Overlays.Any(o => "/" + o.Path == path)) return Text("404 Not Found", "That works only on the PC Cuetra is on.");
        if (file && !path.EndsWith('/') && !OverlayFiles.IsWeb(path)) return Text("404 Not Found", "Not a file overlays use.");
        var (status, type, body) = _host.Overlay.Route($"GET {Escaped(path)}{(query.Length > 0 ? "?" + query : "")} HTTP/1.1");
        return (status, type, file || Data.Contains(path) ? Reachable(file ? path[3..] : "An overlay", type, body, key) : body);
    }

    /// <summary>A page that is only listed and lives anywhere on this PC: the page and the files it names.</summary>
    (string Status, string Type, byte[] Body) Linked(OverlayEntry e, string path, string query, string key)
    {
        var page = _host.OverlayLibrary.FullPathOf(e);
        if (!File.Exists(page)) return Text("404 Not Found", $"{e.Name} is not there any more. Move the file back, or take it off the list in Cuetra.");
        var root = OverlayAdder.RootFor(page);
        if (AddedOverlayServer.Inside(root, path.TrimStart('/')) is not { } full) return Data.Contains(path) ? Own(path, query, key) : Text("404 Not Found", "There is no such file with this overlay.");
        if (!_linked.TryGetValue(e.Id, out var uses) || Environment.TickCount64 - uses.At > 5000 && !uses.Files.Contains(full) || Environment.TickCount64 - uses.At > 60_000)
            _linked[e.Id] = uses = (Environment.TickCount64, OverlayFiles.Used(page, root).ToHashSet(StringComparer.OrdinalIgnoreCase));
        if (!uses.Files.Contains(full)) return Text("404 Not Found", "The page does not name this file, so Cuetra does not give it out. Put the page in UserData/Overlays, or use Add your own.");
        var type = OverlayFiles.TypeOf(full);
        return ("200 OK", type, Reachable(e.Name, type, File.ReadAllBytes(full), key));
    }

    [GeneratedRegex("""(?:(?:src|href)\s*=\s*["']?|url\(\s*["']?|(?:fetch|Audio|import)\s*\(\s*["'`]|\.src\s*=\s*["'`])((?:file:///|https?://(?:127\.0\.0\.1|localhost)\b)[^"'`)\s>]{0,200})""", RegexOptions.IgnoreCase)] private static partial Regex OnlyHere();

    /// <summary>
    /// On the other PC, 127.0.0.1 is that PC. Cuetra's own addresses in a page are changed on the way out, never in
    /// the file. For anything else that is only on this PC, you are told which page and what.
    /// </summary>
    byte[] Reachable(string page, string type, byte[] body, string key)
    {
        if (!(type.StartsWith("text/", StringComparison.Ordinal) || type.StartsWith("application/json", StringComparison.Ordinal)) || body.Length > 4 * 1024 * 1024) return body;
        var text = Encoding.UTF8.GetString(body);
        var port = new Uri(_host.Overlay.Url).Port;
        var sent = text.Replace($"http://127.0.0.1:{port}/", key + "/", StringComparison.OrdinalIgnoreCase).Replace($"http://localhost:{port}/", key + "/", StringComparison.OrdinalIgnoreCase);
        if (OnlyHere().Match(sent) is { Success: true } m && Once("here " + page + m.Groups[1].Value))
            _host.Activity.Warn("overlays", $"{page} uses {m.Groups[1].Value}, which is only on this PC, so that part does not show in OBS on the other PC. Put the file next to the page and use just its name.");
        return sent == text ? body : Encoding.UTF8.GetBytes(sent);
    }

    public void Dispose()
    {
        NetworkChange.NetworkAddressChanged -= OnNetwork;
        Close();
        _watch.Dispose();
    }
}
