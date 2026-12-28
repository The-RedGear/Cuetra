using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Storage;
using Cuetra.Core.Tools;

namespace Cuetra.Core.Hosting;

/// <summary>A folder or file the HTTP server shares at an address, like /files.</summary>
public sealed class HttpMapping
{
    /// <summary>The address part, like files for http://127.0.0.1:7474/files/.</summary>
    public string Path { get; set; } = "";
    /// <summary>A folder, or one file.</summary>
    public string Folder { get; set; } = "";

    public HttpMapping Copy() => (HttpMapping)MemberwiseClone();
}

/// <summary>Connections/http-server.json.</summary>
public sealed class HttpServerSettings
{
    /// <summary>Start the server when Cuetra opens (Streamer.bot's Auto Start).</summary>
    public bool Enabled { get; set; }
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = HttpApi.DefaultPort;
    public List<HttpMapping> Mappings { get; set; } = new();

    public HttpServerSettings Copy() => new() { Enabled = Enabled, Host = Host, Port = Port, Mappings = Mappings.Select(m => m.Copy()).ToList() };
}

/// <summary>
/// Streamer.bot's HTTP server: POST /DoAction runs a recipe, GET /GetActions lists them, GET
/// /GetCredits, /TestCredits, /ClearCredits and /ClearFirstWordsCache, and Mappings share folders,
/// like http://127.0.0.1:7474/files/logo.png. Web pages from other sites are turned away, so a page
/// you visit cannot run your recipes.
/// </summary>
public sealed class HttpApi : IDisposable
{
    public const int DefaultPort = 7474;
    public const string FileName = "http-server.json";
    const int MaxFileBytes = 64 * 1024 * 1024;

    readonly ShowHost _host;
    readonly string _path;
    readonly object _gate = new();
    HttpServerSettings _settings;
    TcpListener? _listener;
    CancellationTokenSource? _stop;

    public HttpApi(ShowHost host)
    {
        _host = host;
        _path = System.IO.Path.Combine(host.Paths.Connections, FileName);
        try { _settings = AtomicFile.ReadJson<HttpServerSettings>(_path) ?? new(); }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            host.Activity.Error("http", $"Connections/{FileName} could not be read ({ex.Message}), so the HTTP server stays off. Fix or delete the file.");
            _settings = new();
            Broken = true;
        }
    }

    /// <summary>True when http-server.json could not be read. The server stays off and nothing is saved over it.</summary>
    public bool Broken { get; }

    /// <summary>The server started or stopped, or a setting changed. Any thread.</summary>
    public event Action? Changed;

    public HttpServerSettings Settings { get { lock (_gate) return _settings.Copy(); } }
    public bool IsRunning { get { lock (_gate) return _listener is not null; } }
    public int Port { get; private set; }
    /// <summary>Why the server is not running when it should be, or null.</summary>
    public string? Problem { get; private set; }
    public string Address => $"http://{ShownHost(Settings.Host)}:{(IsRunning ? Port : Settings.Port)}/";

    static string ShownHost(string host) => host is "" or "0.0.0.0" or "*" or "+" ? "127.0.0.1" : host;

    /// <summary>Saves settings and restarts the server to match. Throws with a readable message when they will not do.</summary>
    public void Apply(HttpServerSettings s)
    {
        if (Broken) throw new ArgumentException($"Connections/{FileName} could not be read. Fix or delete it, then restart Cuetra.");
        s = s.Copy();
        if (s.Port is < 1 or > 65535) throw new ArgumentException("The port is a number from 1 to 65535. Streamer.bot uses 7474.");
        s.Host = string.IsNullOrWhiteSpace(s.Host) ? "127.0.0.1" : s.Host.Trim();
        if (Bind(s.Host) is null) throw new ArgumentException("Host is 127.0.0.1 for this PC only, or 0.0.0.0 to let other PCs on your network in.");
        foreach (var m in s.Mappings)
        {
            m.Path = m.Path.Trim().Trim('/');
            m.Folder = m.Folder.Trim().Trim('"');
            if (m.Path.Length == 0 || m.Path.Contains('/') || m.Path.Contains('\\') || m.Path.Contains("..")) throw new ArgumentException("Give each shared folder a one-word address, like files.");
            if (!System.IO.Path.IsPathFullyQualified(m.Folder)) throw new ArgumentException($"Use the full path for {m.Path}, like C:\\Stream\\images.");
            if (Reserved(m.Path)) throw new ArgumentException($"{m.Path} is one of the server's own addresses. Pick another, like files.");
        }
        var dupe = s.Mappings.GroupBy(m => m.Path, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (dupe is not null) throw new ArgumentException($"Two shared folders use the address {dupe.Key}.");
        lock (_gate)
        {
            _settings = s;
            Directory.CreateDirectory(_host.Paths.Connections);
            AtomicFile.WriteJson(_path, _settings);
        }
        Restart();
    }

    static bool Reserved(string path) => path.ToLowerInvariant() is "doaction" or "getactions" or "getcredits" or "testcredits" or "clearcredits" or "clearfirstwordscache";

    static IPAddress? Bind(string host) => host.ToLowerInvariant() switch
    {
        "localhost" or "127.0.0.1" => IPAddress.Loopback,
        "0.0.0.0" or "*" or "+" => IPAddress.Any,
        _ => IPAddress.TryParse(host, out var ip) ? ip : null,
    };

    /// <summary>Starts the server if it is turned on. Called when Cuetra starts.</summary>
    public void Start() => Restart();

    /// <summary>Starts or stops it now, like the page's switch. The choice is saved.</summary>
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
            _host.Activity.Info("http", $"HTTP server on at {Address}{(IPAddress.IsLoopback(ip) ? "" : ". Other PCs on your network can run your recipes through it")}.");
            _ = AcceptAsync(l, stop.Token);
        }
        catch (SocketException ex)
        {
            Problem = AiUses(s.Port)
                ? $"Port {s.Port} is used by Connections > AI assistants. Give one of them another port."
                : $"Port {s.Port} is in use, often by Streamer.bot or another app ({ex.SocketErrorCode}). Close it or pick another port.";
            _host.Activity.Error("http", $"The HTTP server could not start: {Problem}");
        }
        Raise();
    }

    /// <summary>AI assistants listen on 7474 too, unless moved.</summary>
    bool AiUses(int port)
    {
        try { return AtomicFile.ReadJson<Ai.AiSettings>(System.IO.Path.Combine(_host.Paths.Connections, Ai.AiSettings.FileName)) is { Enabled: true } ai && ai.Port == port; }
        catch (Exception ex) when (ex is IOException or JsonException) { return false; }
    }

    void Stop()
    {
        TcpListener? l; CancellationTokenSource? stop;
        lock (_gate) { l = _listener; stop = _stop; _listener = null; _stop = null; }
        if (l is null) return;
        stop!.Cancel();
        l.Stop();
        stop.Dispose();
    }

    async Task AcceptAsync(TcpListener listener, CancellationToken token)
    {
        using var slots = new SemaphoreSlim(16);
        try
        {
            while (true)
            {
                await slots.WaitAsync(token).ConfigureAwait(false);
                var client = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                _ = ServeAsync(client, slots, token);
            }
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (ObjectDisposedException) { }
    }

    async Task ServeAsync(TcpClient client, SemaphoreSlim slots, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var stream = client.GetStream();
            Reply reply;
            WebhookRequest? req = null;
            try
            {
                req = await WebhookServer.ReadAsync(stream, timeout.Token).ConfigureAwait(false);
                if (req is null) return;
                reply = Handle(req);
            }
            catch (InvalidDataException ex) { reply = Json(ex.Message.StartsWith("413") ? 413 : 400, Err("That request could not be read.")); }
            var origin = req?.Headers.GetValueOrDefault("origin");
            var head = new StringBuilder($"HTTP/1.1 {reply.Status} {StatusText(reply.Status)}\r\n");
            if (reply.Type is not null) head.Append($"Content-Type: {reply.Type}\r\n");
            if (origin is not null && WebSocketApi.LocalOrigin(origin))
                head.Append($"Access-Control-Allow-Origin: {origin}\r\nAccess-Control-Allow-Methods: GET, POST, OPTIONS\r\nAccess-Control-Allow-Headers: Content-Type\r\nVary: Origin\r\n");
            head.Append($"Cache-Control: no-store\r\nConnection: close\r\nContent-Length: {reply.Body.Length}\r\n\r\n");
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()), timeout.Token).ConfigureAwait(false);
            if (req?.Method != "HEAD") await stream.WriteAsync(reply.Body, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
        catch (Exception e) { _host.Activity.Error("http", $"An HTTP request failed: {e.Message}"); }
        finally { client.Dispose(); if (!token.IsCancellationRequested) slots.Release(); }
    }

    internal sealed record Reply(int Status, string? Type, byte[] Body);

    static Reply Json(int status, JsonNode body) => new(status, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(body.ToJsonString()));
    static Reply NoContent() => new(204, null, Array.Empty<byte>());
    static JsonObject Err(string error) => new() { ["error"] = error };

    static string StatusText(int status) => status switch
    {
        200 => "OK", 204 => "No Content", 400 => "Bad Request", 403 => "Forbidden", 404 => "Not Found",
        405 => "Method Not Allowed", 413 => "Payload Too Large", _ => "Internal Server Error",
    };

    internal Reply Handle(WebhookRequest req)
    {
        var origin = req.Headers.GetValueOrDefault("origin");
        if (origin is not null && !WebSocketApi.LocalOrigin(origin))
        {
            _host.Activity.Warn("http", $"Turned away a web page at {origin}: only pages on this PC may use Cuetra's HTTP server.");
            return Json(403, Err("Only pages on this PC may use Cuetra's HTTP server."));
        }
        if (req.Method == "OPTIONS") return NoContent();
        var path = Uri.UnescapeDataString(req.Path).TrimStart('/');
        var name = path.TrimEnd('/').ToLowerInvariant();
        var get = req.Method is "GET" or "HEAD";
        switch (name)
        {
            case "doaction":
                return req.Method == "POST" ? DoAction(req) : Json(405, Err("Send DoAction as a POST with a JSON body, like {\"action\":{\"name\":\"Hello\"}}."));
            case "getactions" when get: return Json(200, GetActions());
            case "getcredits" when get: return Json(200, Credits(test: false));
            case "testcredits" when get: return Json(200, Credits(test: true));
            case "clearcredits" when get:
                _host.Credits.Reset("by an app over HTTP");
                return NoContent();
            case "clearfirstwordscache" when get:
                _host.FirstWords.Reset();
                _host.Activity.Info("http", "An app cleared First Words over HTTP, so everyone's next message counts as their first again.");
                return NoContent();
        }
        if (get && File(path) is { } file) return file;
        return Json(404, Err($"Nothing at /{path}. Cuetra answers DoAction, GetActions, GetCredits, TestCredits, ClearCredits, ClearFirstWordsCache and the shared folders."));
    }

    Reply DoAction(WebhookRequest req)
    {
        JsonObject? body;
        try { body = JsonNode.Parse(req.Body.Length == 0 ? "{}"u8 : req.Body) as JsonObject; }
        catch (JsonException) { return Json(400, Err("The body is not JSON. Send {\"action\":{\"name\":\"Hello\"}}.")); }
        var action = body?["action"] as JsonObject;
        var wantId = action?["id"]?.ToString();
        var wantName = action?["name"]?.ToString();
        if (string.IsNullOrWhiteSpace(wantId) && string.IsNullOrWhiteSpace(wantName))
            return Json(400, Err("Say which recipe: {\"action\":{\"id\":\"...\"}} or {\"action\":{\"name\":\"...\"}}."));
        var recipe = _host.Runtime.Recipes.FirstOrDefault(r => wantId is { Length: > 0 } && string.Equals(r.Id, wantId, StringComparison.OrdinalIgnoreCase))
            ?? _host.Runtime.Recipes.FirstOrDefault(r => wantName is { Length: > 0 } && string.Equals(r.Name, wantName, StringComparison.OrdinalIgnoreCase));
        if (recipe is null)
        {
            _host.Activity.Warn("http", $"An app asked over HTTP for the recipe {wantName ?? wantId}, and there is none. GetActions lists them.");
            return Json(404, Err($"There is no recipe {wantName ?? wantId}. GetActions lists them."));
        }
        if (!recipe.Enabled)
        {
            _host.Activity.Warn("http", $"An app asked over HTTP to run {recipe.Name}, but it is turned off.");
            return Json(400, Err($"{recipe.Name} is turned off."));
        }
        var vars = WebSocketApi.Args(body?["args"]);
        _host.Activity.Info("http", $"An app ran {recipe.Name} over HTTP.");
        _ = _host.Runtime.RunAsync(recipe.Id, vars);
        return NoContent();
    }

    JsonObject GetActions()
    {
        var list = new JsonArray();
        foreach (var r in _host.Runtime.Recipes.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
            list.Add(new JsonObject { ["id"] = r.Id, ["name"] = r.Name, ["enabled"] = r.Enabled, ["group"] = r.Group ?? "" });
        return new JsonObject { ["actions"] = list };
    }

    /// <summary>Streamer.bot's GetCredits shape. TestCredits fills it with made-up names and changes nothing.</summary>
    JsonObject Credits(bool test)
    {
        JsonArray Names(string key, params string[] fake) =>
            new((test ? fake : _host.Credits.Section(key).Select(e => e.Name)).Select(n => (JsonNode)n).ToArray());
        JsonArray Top(string key, string field, params (string Name, long Amount)[] fake) =>
            new((test ? fake : _host.Credits.Section(key).Select(e => (e.Name, e.Amount)))
                .OrderByDescending(e => e.Item2).Select(e => (JsonNode)new JsonObject { ["name"] = e.Item1, [field] = e.Item2 }).ToArray());
        return new JsonObject
        {
            ["Events"] = new JsonObject
            {
                ["Follows"] = Names(CreditsService.Follows, "TestFollower"),
                ["Cheers"] = Names(CreditsService.Cheers, "TestCheerer"),
                ["Subs"] = Names(CreditsService.Subs, "TestSub"),
                ["ReSubs"] = new JsonArray(),
                ["GiftSubs"] = Names(CreditsService.Gifts, "TestGifter"),
                ["GiftBombs"] = new JsonArray(),
                ["Raided"] = Names(CreditsService.Raids, "TestRaider"),
                ["RewardRedemptions"] = Names(CreditsService.Rewards, "TestRedeemer"),
                ["GoalContributions"] = new JsonArray(),
                ["GameUpdates"] = new JsonArray(),
                ["Pyramids"] = new JsonArray(),
            },
            ["HypeTrainConductor"] = new JsonArray(),
            ["HypeTrainContributors"] = new JsonArray(),
            ["User"] = new JsonObject
            {
                ["Editors"] = new JsonArray(),
                ["Moderator"] = Names(CreditsService.Moderators, "TestModerator"),
                ["Subscriber"] = Names(CreditsService.Subs, "TestSub"),
                ["VIPs"] = Names(CreditsService.Vips, "TestVip"),
                ["Users"] = Names(CreditsService.Chatters, "TestChatter"),
                ["regulars"] = new JsonArray(),
            },
            ["Custom"] = new JsonObject(),
            ["TopBits"] = new JsonObject
            {
                ["All"] = Top(CreditsService.Cheers, "bits", ("TestCheerer", 500)),
                ["Month"] = new JsonArray(),
                ["Week"] = new JsonArray(),
            },
            ["TopChannelRewards"] = new JsonArray(),
        };
    }

    /// <summary>A file from a shared folder, or null. Never anything outside the folder.</summary>
    Reply? File(string path)
    {
        var slash = path.IndexOf('/');
        var first = slash < 0 ? path : path[..slash];
        var rest = slash < 0 ? "" : path[(slash + 1)..];
        var m = Settings.Mappings.FirstOrDefault(x => string.Equals(x.Path, first, StringComparison.OrdinalIgnoreCase));
        if (m is null) return null;
        string target;
        if (System.IO.File.Exists(m.Folder) && rest.Length == 0) target = m.Folder;
        else
        {
            if (!Directory.Exists(m.Folder))
            {
                _host.Activity.Warn("http", $"The shared folder {m.Path} points at {m.Folder}, which is not there. Fix it on Connections > HTTP server.");
                return Json(404, Err($"The folder for /{m.Path} is not there."));
            }
            var root = System.IO.Path.GetFullPath(m.Folder).TrimEnd('\\', '/') + System.IO.Path.DirectorySeparatorChar;
            target = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, rest.Replace('/', System.IO.Path.DirectorySeparatorChar)));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase) && target + System.IO.Path.DirectorySeparatorChar != root)
                return Json(403, Err("That is outside the shared folder."));
            if (Directory.Exists(target)) target = System.IO.Path.Combine(target, "index.html");
        }
        if (!System.IO.File.Exists(target)) return Json(404, Err($"There is no {rest} in /{m.Path}."));
        var info = new FileInfo(target);
        if (info.Length > MaxFileBytes) return Json(413, Err("That file is too big to share, over 64 MB."));
        var bytes = FileWatchService.ReadShared(target, MaxFileBytes) ?? Array.Empty<byte>();
        return new Reply(200, ContentType(target), bytes);
    }

    internal static string ContentType(string file) => System.IO.Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".html" or ".htm" => "text/html; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".js" or ".mjs" => "text/javascript; charset=utf-8",
        ".json" => "application/json; charset=utf-8",
        ".txt" or ".log" => "text/plain; charset=utf-8",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".svg" => "image/svg+xml",
        ".ico" => "image/x-icon",
        ".mp3" => "audio/mpeg",
        ".wav" => "audio/wav",
        ".ogg" => "audio/ogg",
        ".mp4" => "video/mp4",
        ".webm" => "video/webm",
        ".woff2" => "font/woff2",
        ".woff" => "font/woff",
        ".ttf" => "font/ttf",
        _ => "application/octet-stream",
    };

    void Raise() { try { Changed?.Invoke(); } catch { } }

    public void Dispose() => Stop();
}
