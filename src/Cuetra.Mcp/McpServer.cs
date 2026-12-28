using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Activity;
using Cuetra.Core.Ai;

namespace Cuetra.Mcp;

/// <summary>
/// Connections > AI apps: a Model Context Protocol server (Streamable HTTP, JSON replies) at
/// http://127.0.0.1:port/mcp. It listens on this PC only, needs the key as a Bearer token, turns away
/// pages in a browser (Origin and Host are checked), and runs one tool call at a time. What the
/// tools do lives in Cuetra.Core.Ai.AiTools; this class only carries calls there.
/// </summary>
public sealed class McpServer : IAsyncDisposable
{
    public const string Path = "/mcp";
    static readonly string[] Versions = { "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05" };
    const int MaxHeader = 16 * 1024;
    const int MaxBody = 4 * 1024 * 1024;

    readonly AiTools _tools;
    readonly ActivityLog _activity;
    readonly Func<string?> _key;
    readonly string _version;
    readonly TcpListener _listener;
    readonly CancellationTokenSource _stop = new();
    readonly SemaphoreSlim _oneAtATime = new(1, 1);
    readonly ConcurrentDictionary<string, string> _sessions = new();
    long _lastWrongKeyWarning;
    Task? _accept;

    public McpServer(AiTools tools, ActivityLog activity, Func<string?> key, int port, string version = "1.0.0")
    {
        _tools = tools;
        _activity = activity;
        _key = key;
        _version = version;
        _listener = new TcpListener(IPAddress.Loopback, port);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public string Url => $"http://127.0.0.1:{Port}{Path}";

    /// <summary>An app with the key started a session, with the name it gave (like claude-code). The AI apps page shows it as connected.</summary>
    public event Action<string>? Hello;

    /// <summary>Starts listening. Throws SocketException when the port is taken.</summary>
    public void Start()
    {
        _listener.Start();
        _accept = AcceptAsync(_stop.Token);
    }

    async Task AcceptAsync(CancellationToken ct)
    {
        using var slots = new SemaphoreSlim(16);
        try
        {
            while (true)
            {
                await slots.WaitAsync(ct).ConfigureAwait(false);
                var client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                _ = ServeAsync(client, slots, ct);
            }
        }
        catch (Exception) when (ct.IsCancellationRequested) { }
        catch (ObjectDisposedException) { }
    }

    sealed record Request(string Method, string Target, Dictionary<string, string> Headers, byte[] Body);
    sealed record Response(int Status, string? Json = null, Dictionary<string, string>? Headers = null);

    async Task ServeAsync(TcpClient client, SemaphoreSlim slots, CancellationToken ct)
    {
        try
        {
            using var _ = client;
            using var stream = client.GetStream();
            var buffer = new List<byte>();
            // One connection can carry several requests (keep-alive); each must arrive within two minutes.
            while (!ct.IsCancellationRequested)
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(TimeSpan.FromMinutes(2));
                var request = await ReadAsync(stream, buffer, limit.Token).ConfigureAwait(false);
                if (request is null) return;
                var response = await HandleAsync(request, ct).ConfigureAwait(false);
                var close = request.Headers.TryGetValue("connection", out var c) && c.Equals("close", StringComparison.OrdinalIgnoreCase);
                await WriteAsync(stream, response, close, ct).ConfigureAwait(false);
                if (close) return;
            }
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { /* the app hung up */ }
        finally { if (!ct.IsCancellationRequested) slots.Release(); }
    }

    static async Task<Request?> ReadAsync(NetworkStream stream, List<byte> pending, CancellationToken ct)
    {
        var chunk = new byte[8192];
        int end;
        while ((end = HeaderEnd(pending)) < 0)
        {
            if (pending.Count > MaxHeader) throw new IOException("headers too long");
            var n = await stream.ReadAsync(chunk, ct).ConfigureAwait(false);
            if (n == 0) return null;
            pending.AddRange(chunk.AsSpan(0, n).ToArray());
        }
        var head = Encoding.ASCII.GetString(pending.GetRange(0, end).ToArray()).Split("\r\n");
        pending.RemoveRange(0, end + 4);
        var first = head[0].Split(' ');
        if (first.Length < 3) throw new IOException("bad request line");
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in head.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }
        var length = headers.TryGetValue("content-length", out var l) && int.TryParse(l, out var len) ? len : 0;
        if (length is < 0 or > MaxBody) throw new IOException("body too large");
        while (pending.Count < length)
        {
            var n = await stream.ReadAsync(chunk, ct).ConfigureAwait(false);
            if (n == 0) return null;
            pending.AddRange(chunk.AsSpan(0, n).ToArray());
        }
        var body = pending.GetRange(0, length).ToArray();
        pending.RemoveRange(0, length);
        return new Request(first[0], first[1], headers, body);
    }

    static int HeaderEnd(List<byte> b)
    {
        for (var i = 3; i < b.Count; i++)
            if (b[i - 3] == '\r' && b[i - 2] == '\n' && b[i - 1] == '\r' && b[i] == '\n') return i - 3;
        return -1;
    }

    static async Task WriteAsync(NetworkStream stream, Response r, bool close, CancellationToken ct)
    {
        var body = r.Json is null ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(r.Json);
        var sb = new StringBuilder();
        sb.Append("HTTP/1.1 ").Append(r.Status).Append(' ').Append(Reason(r.Status)).Append("\r\n");
        if (r.Json is not null) sb.Append("Content-Type: application/json; charset=utf-8\r\n");
        sb.Append("Content-Length: ").Append(body.Length).Append("\r\n");
        sb.Append("Cache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n");
        if (close) sb.Append("Connection: close\r\n");
        foreach (var (k, v) in r.Headers ?? new()) sb.Append(k).Append(": ").Append(v).Append("\r\n");
        sb.Append("\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), ct).ConfigureAwait(false);
        if (body.Length > 0) await stream.WriteAsync(body, ct).ConfigureAwait(false);
    }

    static string Reason(int status) => status switch
    {
        200 => "OK", 202 => "Accepted", 400 => "Bad Request", 401 => "Unauthorized", 403 => "Forbidden",
        404 => "Not Found", 405 => "Method Not Allowed", 411 => "Length Required", _ => "Error",
    };

    static Response Plain(int status, string message, Dictionary<string, string>? headers = null) =>
        new(status, new JsonObject { ["error"] = message }.ToJsonString(), headers);

    async Task<Response> HandleAsync(Request req, CancellationToken ct)
    {
        // Only this PC, and not a web page: a page in a browser could otherwise reach 127.0.0.1.
        var authority = req.Headers.GetValueOrDefault("host") ?? "";
        if (authority != $"127.0.0.1:{Port}" && authority != $"localhost:{Port}")
            return Plain(403, "Cuetra only answers apps on this PC.");
        if (req.Headers.TryGetValue("origin", out var origin) && origin is not ("null" or "") && !IsLocalOrigin(origin))
            return Plain(403, "Cuetra does not answer web pages.");
        if (req.Target.Split('?')[0] != Path) return Plain(404, $"Use {Path}.");
        if (!KeyMatches(req.Headers.GetValueOrDefault("authorization")))
        {
            WarnWrongKey();
            return Plain(401, "Wrong or missing key. Press Connect again on Cuetra's Connections > AI apps.");
        }
        if (req.Headers.ContainsKey("transfer-encoding")) return Plain(411, "Send the body with a Content-Length.");

        var sessionId = req.Headers.GetValueOrDefault("mcp-session-id");
        switch (req.Method)
        {
            case "DELETE":
                if (sessionId is not null && _sessions.TryRemove(sessionId, out var who)) _activity.Info("ai", $"{who} disconnected from Cuetra.");
                return new Response(200);
            case "POST":
                break;
            default:
                return Plain(405, "Send JSON-RPC with POST.", new() { ["Allow"] = "POST, DELETE" });
        }

        JsonNode? message;
        try { message = JsonNode.Parse(req.Body); }
        catch (JsonException) { return new Response(400, Error(null, -32700, "That was not JSON.").ToJsonString()); }

        string? newSession = null;
        if (message is JsonObject { } init && (string?)init["method"] == "initialize")
        {
            newSession = Guid.NewGuid().ToString("n");
            var clientInfo = init["params"]?["clientInfo"];
            _sessions[newSession] = CallerName(clientInfo);
            try { Hello?.Invoke(((string?)clientInfo?["name"] ?? (string?)clientInfo?["title"] ?? "").Trim()); } catch (Exception ex) { _activity.Warn("ai", $"Could not show which AI app connected: {ex.Message}"); }
            sessionId = newSession;
        }
        else if (sessionId is not null && !_sessions.ContainsKey(sessionId))
            return Plain(404, "That session ended. Connect again.");
        var caller = sessionId is not null && _sessions.TryGetValue(sessionId, out var name) ? name : "An AI app";
        var headers = newSession is null ? null : new Dictionary<string, string> { ["Mcp-Session-Id"] = newSession };

        if (message is JsonArray batch)
        {
            var replies = new JsonArray();
            foreach (var item in batch)
                if (item is JsonObject o && await AnswerAsync(o, caller, ct).ConfigureAwait(false) is { } reply) replies.Add(reply);
            return replies.Count == 0 ? new Response(202, null, headers) : new Response(200, replies.ToJsonString(), headers);
        }
        if (message is not JsonObject single) return new Response(400, Error(null, -32600, "Send a JSON-RPC object.").ToJsonString());
        var answer = await AnswerAsync(single, caller, ct).ConfigureAwait(false);
        return answer is null ? new Response(202, null, headers) : new Response(200, answer.ToJsonString(), headers);
    }

    bool IsLocalOrigin(string origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var u) && (u.Host is "127.0.0.1" or "localhost" or "[::1]") && u.Port == Port;

    bool KeyMatches(string? authorization)
    {
        var key = _key();
        if (string.IsNullOrEmpty(key) || authorization is null || !authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return false;
        var given = Encoding.UTF8.GetBytes(authorization[7..].Trim());
        var want = Encoding.UTF8.GetBytes(key);
        return CryptographicOperations.FixedTimeEquals(given, want);
    }

    void WarnWrongKey()
    {
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref _lastWrongKeyWarning);
        if (last != 0 && now - last < 30_000) return;
        Interlocked.Exchange(ref _lastWrongKeyWarning, now);
        _activity.Warn("ai", "An app tried to reach Cuetra with a wrong or missing key and was turned away. If that was you, press Connect again on Connections > AI apps.");
    }

    /// <summary>Null for notifications and replies, which get no answer.</summary>
    async Task<JsonObject?> AnswerAsync(JsonObject msg, string caller, CancellationToken ct)
    {
        var method = (string?)msg["method"];
        var id = msg["id"]?.DeepClone();
        if (method is null || id is null) return null;
        var p = msg["params"] as JsonObject ?? new JsonObject();
        try
        {
            return method switch
            {
                "initialize" => Result(id, Initialize(p, caller)),
                "ping" => Result(id, new JsonObject()),
                "tools/list" => Result(id, ListTools()),
                "tools/call" => Result(id, await CallAsync(p, caller, ct).ConfigureAwait(false)),
                "resources/list" => Result(id, new JsonObject { ["resources"] = new JsonArray() }),
                "prompts/list" => Result(id, new JsonObject { ["prompts"] = new JsonArray() }),
                _ => Error(id, -32601, $"Cuetra does not know {method}."),
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Error(id, -32603, ex.Message);
        }
    }

    JsonObject Initialize(JsonObject p, string caller)
    {
        var asked = (string?)p["protocolVersion"];
        _activity.Info("ai", $"{caller} connected to Cuetra.");
        return new JsonObject
        {
            ["protocolVersion"] = asked is not null && Versions.Contains(asked) ? asked : Versions[1],
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
            ["serverInfo"] = new JsonObject { ["name"] = "cuetra", ["title"] = "Cuetra", ["version"] = _version },
            ["instructions"] =
                "Cuetra runs a streamer's show: recipes are triggers (chat commands, raids, subs, OBS events) plus steps. " +
                "Read with list_recipes and get_recipe, look up building blocks with find_steps and find_triggers, " +
                "write with save_recipe (whole recipe JSON) and try things with simulate_recipe, which never reaches chat or OBS. " +
                "For code, use a code.csharp or code.python step; check it with check_code and test it with test_code before saving. " +
                "The streamer decides what you may do; a refused call says which switch is off. Everything you do shows in their Activity.",
        };
    }

    JsonObject ListTools() => new()
    {
        ["tools"] = new JsonArray(_tools.All.Select(t => (JsonNode)new JsonObject
        {
            ["name"] = t.Name,
            ["title"] = t.Title,
            ["description"] = t.Description,
            ["inputSchema"] = t.InputSchema.DeepClone(),
            ["annotations"] = new JsonObject { ["readOnlyHint"] = t.ReadOnly, ["destructiveHint"] = false, ["openWorldHint"] = t.Needs is AiPermission.Chat or AiPermission.Run },
        }).ToArray()),
    };

    async Task<JsonObject> CallAsync(JsonObject p, string caller, CancellationToken ct)
    {
        var name = (string?)p["name"] ?? "";
        string text;
        var failed = false;
        await _oneAtATime.WaitAsync(ct).ConfigureAwait(false);
        try { text = await _tools.CallAsync(name, p["arguments"] as JsonObject, caller, ct).ConfigureAwait(false); }
        catch (AiToolException ex) { text = ex.Message; failed = true; }
        catch (TimeoutException) { text = "That took too long and Cuetra stopped waiting. Check Activity for what happened."; failed = true; }
        finally { _oneAtATime.Release(); }
        return new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
            ["isError"] = failed,
        };
    }

    /// <summary>"Claude", "ChatGPT", "Cursor": what Activity calls the app, from what it says it is.</summary>
    internal static string CallerName(JsonNode? clientInfo)
    {
        var raw = ((string?)clientInfo?["title"] ?? (string?)clientInfo?["name"] ?? "").Trim();
        var lower = raw.ToLowerInvariant();
        if (lower.Contains("claude")) return "Claude";
        if (lower.Contains("chatgpt") || lower.Contains("openai")) return "ChatGPT";
        if (lower.Contains("codex")) return "Codex";
        if (lower.Contains("cursor")) return "Cursor";
        if (lower.Contains("gemini")) return "Gemini";
        if (lower.Contains("visual studio code") || lower.Contains("vscode") || lower.Contains("copilot")) return "VS Code";
        if (raw.Length == 0) return "An AI app";
        return raw.Length <= 40 ? raw : raw[..40];
    }

    static JsonObject Result(JsonNode id, JsonObject result) => new() { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };

    static JsonObject Error(JsonNode? id, int code, string message) =>
        new() { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _listener.Stop();
        // The accept loop ends with the listener; anything it throws now is the shutdown itself.
        if (_accept is not null) { try { await _accept.ConfigureAwait(false); } catch (Exception) when (_stop.IsCancellationRequested) { } }
        _stop.Dispose();
    }
}
