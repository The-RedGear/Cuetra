using System.Collections.Specialized;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Tools;

/// <summary>One incoming webhook. Its secret key lives in SecretStore, never here.</summary>
public sealed class IncomingWebhook
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>Accept it through the public address (a tunnel), not only from this PC.</summary>
    public bool Public { get; set; }
    public DateTimeOffset? LastReceived { get; set; }
    public long Received { get; set; }
}

/// <summary>What webhooks.json holds.</summary>
public sealed class WebhooksFile
{
    public List<IncomingWebhook> Hooks { get; set; } = new();
    /// <summary>The public address the streamer's tunnel gives, like https://cuetra.example.com. Empty: only this PC.</summary>
    public string? PublicAddress { get; set; }
    /// <summary>Start a Cloudflare quick tunnel when Cuetra starts.</summary>
    public bool StartTunnel { get; set; }
}

/// <summary>One request as the webhook server read it.</summary>
public sealed record WebhookRequest(string Method, string Path, string? Query, string Host, IReadOnlyDictionary<string, string> Headers, byte[] Body);

/// <summary>
/// Incoming webhooks: other apps and services telling Cuetra something happened, so a recipe with
/// the Webhook received trigger runs. Each webhook has its own address with a secret key in it:
/// http://127.0.0.1:18765/hook/&lt;id&gt;/&lt;key&gt;. Anything on this PC can call it (Stream Deck,
/// scripts, other apps); a webhook marked public also answers through the public address a tunnel
/// gives (Ko-fi, Patreon, Fourthwall, IFTTT, Zapier). JSON, form fields (with JSON inside them,
/// like Ko-fi's) and the address's ?query all become %variables%. Names and settings are in
/// Connections/webhooks.json; keys in SecretStore.
/// </summary>
public sealed class WebhookInbox
{
    public const string FileName = "webhooks.json";
    public const string Source = "webhook";
    public const string ReceivedType = "webhook.received";
    public const string NameKey = "webhookName";
    public const int LargestBody = 256 * 1024;
    public const int PerMinute = 60;
    const string SecretPrefix = "webhook-key-";

    readonly UserDataPaths _paths;
    readonly SecretStore _secrets;
    readonly EventBus _bus;
    readonly ActivityLog _activity;
    readonly TimeProvider _time;
    readonly object _gate = new();
    readonly Dictionary<string, Queue<DateTimeOffset>> _recent = new();
    readonly Dictionary<string, IReadOnlyDictionary<string, object?>> _last = new();
    DateTimeOffset _lastRejectWarning = DateTimeOffset.MinValue;
    WebhooksFile _file;

    public WebhookInbox(UserDataPaths paths, SecretStore secrets, EventBus bus, ActivityLog activity, TimeProvider? time = null)
    {
        _paths = paths;
        _secrets = secrets;
        _bus = bus;
        _activity = activity;
        _time = time ?? TimeProvider.System;
        try { _file = AtomicFile.ReadJson<WebhooksFile>(PathOf) ?? new(); }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            _activity.Error("webhooks", $"Connections/{FileName} could not be read ({ex.Message}). Webhooks are off until it is fixed or deleted; nothing is saved over it.");
            _file = new();
            Broken = true;
        }
        _file.Hooks ??= new();
    }

    string PathOf => Path.Combine(_paths.Connections, FileName);

    /// <summary>True when webhooks.json could not be read. Nothing is saved over it.</summary>
    public bool Broken { get; }

    /// <summary>Raised after any change, and after a webhook is received. May come from any thread.</summary>
    public event Action? Changed;

    /// <summary>The local address the server listens on, like http://127.0.0.1:18765. Set by the server.</summary>
    public string LocalBase { get; set; } = "http://127.0.0.1:18765";

    public IReadOnlyList<IncomingWebhook> All { get { lock (_gate) return _file.Hooks.Select(Copy).ToList(); } }

    static IncomingWebhook Copy(IncomingWebhook h) => new() { Id = h.Id, Name = h.Name, Enabled = h.Enabled, Public = h.Public, LastReceived = h.LastReceived, Received = h.Received };

    public IncomingWebhook? Find(string? name)
    {
        lock (_gate) return _file.Hooks.FirstOrDefault(h => string.Equals(h.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase)) is { } h ? Copy(h) : null;
    }

    public string? PublicAddress
    {
        get { lock (_gate) return _file.PublicAddress; }
        set
        {
            var v = value?.Trim().TrimEnd('/');
            if (v is { Length: 0 }) v = null;
            if (v is not null && PublicAddressProblem(v) is { } bad) throw new ArgumentException(bad);
            lock (_gate) { if (_file.PublicAddress == v) return; _file.PublicAddress = v; Write(); }
        }
    }

    /// <summary>Set by a tunnel Cuetra started: its address for now, not saved (a quick tunnel's address changes each start).</summary>
    public string? TunnelAddress { get; private set; }

    public void SetTunnelAddress(string? address)
    {
        TunnelAddress = address?.TrimEnd('/');
        Raise();
    }

    /// <summary>The public address in use: the tunnel Cuetra started, else the one you typed. Null: this PC only.</summary>
    public string? PublicBase => TunnelAddress ?? PublicAddress;

    public bool StartTunnel
    {
        get { lock (_gate) return _file.StartTunnel; }
        set { lock (_gate) { if (_file.StartTunnel == value) return; _file.StartTunnel = value; Write(); } }
    }

    public static string? PublicAddressProblem(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || u.Host.Length == 0)
            return "Paste the address your tunnel gives, starting with https://, like https://cuetra.example.com.";
        if (u.IsLoopback) return "That is an address on this PC. The public address is the one your tunnel gives, which works from the internet.";
        return null;
    }

    public string? NameProblem(string name, string? current)
    {
        name = name.Trim();
        if (name.Length == 0) return "Give the webhook a name, like Ko-fi or Stream Deck.";
        if (name.Length > 40) return "Keep the name to 40 characters.";
        if (Find(name) is { } other && !string.Equals(other.Name, current, StringComparison.OrdinalIgnoreCase)) return $"There is already a webhook called {other.Name}.";
        return null;
    }

    /// <summary>Adds a webhook with a new secret key. Throws with a readable message when the name will not do.</summary>
    public IncomingWebhook Add(string name, bool isPublic = false)
    {
        if (NameProblem(name, null) is { } bad) throw new ArgumentException(bad);
        var hook = new IncomingWebhook { Id = Token(8), Name = name.Trim(), Public = isPublic };
        _secrets.Save(SecretPrefix + hook.Id, Token(24));
        lock (_gate) { _file.Hooks.Add(hook); Write(); }
        _activity.Info("webhooks", $"Added the webhook {hook.Name}. Copy its address from Connections > Webhooks.");
        return Copy(hook);
    }

    /// <summary>Changes a webhook's name, on/off and public switch.</summary>
    public void Update(string current, string name, bool enabled, bool isPublic)
    {
        if (NameProblem(name, current) is { } bad) throw new ArgumentException(bad);
        lock (_gate)
        {
            var hook = _file.Hooks.FirstOrDefault(h => string.Equals(h.Name, current, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"There is no webhook called {current}.");
            hook.Name = name.Trim(); hook.Enabled = enabled; hook.Public = isPublic;
            Write();
        }
    }

    /// <summary>Gives a webhook a new key, so its old address stops working. Paste the new address where it is used.</summary>
    public void NewKey(string name)
    {
        var hook = Find(name) ?? throw new ArgumentException($"There is no webhook called {name}.");
        _secrets.Save(SecretPrefix + hook.Id, Token(24));
        _activity.Info("webhooks", $"Made a new address for the webhook {hook.Name}. The old one no longer works; paste the new one where it is used.");
        Raise();
    }

    public void Delete(string name)
    {
        lock (_gate)
        {
            var hook = _file.Hooks.FirstOrDefault(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase));
            if (hook is null) return;
            _file.Hooks.Remove(hook);
            _secrets.Delete(SecretPrefix + hook.Id);
            _last.Remove(hook.Id);
            Write();
        }
    }

    /// <summary>The address to give a tool on this PC.</summary>
    public string LocalAddress(string name) => Address(LocalBase, name);

    /// <summary>The address to give an online service, or null when there is no public address yet or the webhook is not public.</summary>
    public string? PublicAddressFor(string name) =>
        PublicBase is { } b && Find(name) is { Public: true } ? Address(b, name) : null;

    string Address(string root, string name)
    {
        var hook = Find(name) ?? throw new ArgumentException($"There is no webhook called {name}.");
        return $"{root.TrimEnd('/')}/hook/{hook.Id}/{_secrets.Load(SecretPrefix + hook.Id)}";
    }

    /// <summary>What the last request to this webhook carried (since Cuetra started), to see which %variables% it sets.</summary>
    public IReadOnlyDictionary<string, object?>? LastData(string name)
    {
        lock (_gate) return Find(name) is { } h && _last.TryGetValue(h.Id, out var d) ? d : null;
    }

    // ------------------------------------------------------------------ receiving

    /// <summary>
    /// Handles one request. Returns the HTTP status and a short JSON reply. A wrong address gets 404
    /// whether the webhook exists or not, so nobody can guess names or keys.
    /// </summary>
    public async Task<(int Status, string Body)> HandleAsync(WebhookRequest req, CancellationToken ct = default)
    {
        var parts = req.Path.Trim('/').Split('/');
        if (Broken) return (503, Reply("Webhooks are off: Connections/webhooks.json could not be read."));
        if (parts.Length != 3 || parts[0] != "hook") return (404, Reply("Not found."));
        IncomingWebhook? hook;
        lock (_gate) hook = _file.Hooks.FirstOrDefault(h => h.Id == parts[1]);
        var key = hook is null ? null : _secrets.Load(SecretPrefix + hook.Id);
        if (hook is null || key is null || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(parts[2])))
        {
            WarnRejected("an address that is not one of your webhooks (or an old key)");
            return (404, Reply("Not found."));
        }
        var local = IsLocalHost(req.Host);
        if (!local && !hook.Public)
        {
            WarnRejected($"the public address for {hook.Name}, which only answers on this PC. Turn on Public for it on Connections > Webhooks if that was you");
            return (404, Reply("Not found."));
        }
        if (!hook.Enabled)
        {
            _activity.Info("webhooks", $"The webhook {hook.Name} was called but is turned off, so nothing ran.");
            return (503, Reply("This webhook is turned off in Cuetra."));
        }
        if (req.Method is not ("GET" or "POST" or "PUT" or "PATCH"))
            return (405, Reply("Use GET or POST."));
        if (!Allow(hook.Id))
        {
            WarnRejected($"{hook.Name} more than {PerMinute} times in a minute, so the extra calls were dropped");
            return (429, Reply("Too many calls. Try again in a minute."));
        }

        Dictionary<string, object?> data;
        try { data = Read(req); }
        catch (FormatException ex)
        {
            _activity.Warn("webhooks", $"The webhook {hook.Name} got something Cuetra could not read: {ex.Message} Nothing ran.");
            return (400, Reply(ex.Message));
        }
        data[NameKey] = hook.Name;
        data["webhookId"] = hook.Id;
        data["webhookMethod"] = req.Method;
        data["webhookFrom"] = local ? "this PC" : "the internet";

        lock (_gate)
        {
            if (_file.Hooks.FirstOrDefault(h => h.Id == hook.Id) is { } live) { live.LastReceived = _time.GetUtcNow(); live.Received++; }
            _last[hook.Id] = data;
            Save();
        }
        var fields = data.Keys.Where(k => !k.StartsWith("webhook", StringComparison.Ordinal) && !k.StartsWith("header.", StringComparison.Ordinal)).Take(8).ToList();
        _activity.Info("webhooks", $"Webhook {hook.Name} received from {data["webhookFrom"]}{(fields.Count > 0 ? $", with {string.Join(", ", fields.Select(f => "%" + f + "%"))}" : "")}.");
        Raise();
        await _bus.PublishAsync(new ShowEvent { Source = Source, Type = ReceivedType, Data = data, Text = data.GetValueOrDefault("webhookBody") as string }, ct).ConfigureAwait(false);
        return (200, "{\"ok\":true}");
    }

    static string Reply(string error) => JsonSerializer.Serialize(new { ok = false, error });

    static bool IsLocalHost(string host)
    {
        var h = host.Trim().ToLowerInvariant();
        var colon = h.LastIndexOf(':');
        if (colon > 0 && !h.EndsWith(']')) h = h[..colon];
        return h is "127.0.0.1" or "localhost" or "[::1]" or "";
    }

    bool Allow(string id)
    {
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            if (!_recent.TryGetValue(id, out var q)) _recent[id] = q = new();
            while (q.Count > 0 && now - q.Peek() > TimeSpan.FromMinutes(1)) q.Dequeue();
            if (q.Count >= PerMinute) return false;
            q.Enqueue(now);
            return true;
        }
    }

    void WarnRejected(string what)
    {
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            if (now - _lastRejectWarning < TimeSpan.FromMinutes(1)) return;
            _lastRejectWarning = now;
        }
        _activity.Warn("webhooks", $"Something called {what}. It was turned away.");
    }

    /// <summary>
    /// The request as variables: every JSON field by its path (%amount%, %shipping.name%, %items.0.name%),
    /// form fields (a field holding JSON, like Ko-fi's data, is opened up too), the ?query, headers as
    /// %header.name%, and the body itself as %webhookBody%.
    /// </summary>
    public static Dictionary<string, object?> Read(WebhookRequest req)
    {
        var data = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        var body = Encoding.UTF8.GetString(req.Body);
        var type = req.Headers.GetValueOrDefault("content-type")?.Split(';')[0].Trim().ToLowerInvariant() ?? "";
        if (req.Query is { Length: > 0 } q) foreach (var (k, v) in Form(q)) Put(data, k, v);
        if (body.Trim().Length > 0)
        {
            var trimmed = body.TrimStart();
            if (type.Contains("json") || (type.Length == 0 && trimmed.Length > 0 && trimmed[0] is '{' or '['))
            {
                try { using var doc = JsonDocument.Parse(body); Flatten(data, "", doc.RootElement); }
                catch (JsonException ex) { throw new FormatException($"The body is not valid JSON ({ex.Message})."); }
            }
            else if (type is "application/x-www-form-urlencoded" || (type.Length == 0 && body.Contains('=')))
                foreach (var (k, v) in Form(body)) Put(data, k, v);
        }
        foreach (var (k, v) in req.Headers)
            if (k is not ("host" or "content-length" or "connection" or "authorization" or "cookie")) data["header." + k] = v;
        data["webhookBody"] = body;
        data["webhookQuery"] = req.Query ?? "";
        data["webhookContentType"] = type;
        return data;
    }

    static IEnumerable<(string, string)> Form(string text)
    {
        foreach (var pair in text.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var i = pair.IndexOf('=');
            var k = WebUtility.UrlDecode(i < 0 ? pair : pair[..i]);
            var v = i < 0 ? "" : WebUtility.UrlDecode(pair[(i + 1)..]);
            if (k.Length > 0) yield return (k, v);
        }
    }

    /// <summary>A form or query field; if it holds a JSON object or list, its fields come out too (data.amount and amount).</summary>
    static void Put(Dictionary<string, object?> data, string key, string value)
    {
        data[key] = value;
        var t = value.TrimStart();
        if (t.Length > 0 && t[0] is '{' or '[')
        {
            try
            {
                using var doc = JsonDocument.Parse(value);
                Flatten(data, key, doc.RootElement);
                if (doc.RootElement.ValueKind == JsonValueKind.Object) Flatten(data, "", doc.RootElement, overwrite: false);
            }
            catch (JsonException) { }
        }
    }

    internal static void Flatten(Dictionary<string, object?> data, string prefix, JsonElement e, bool overwrite = true, int depth = 0)
    {
        if (depth > 8) return;
        void Set(string k, object? v) { if (overwrite || !data.ContainsKey(k)) data[k] = v; }
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                if (prefix.Length > 0) Set(prefix, e.GetRawText());
                foreach (var p in e.EnumerateObject()) Flatten(data, prefix.Length == 0 ? p.Name : prefix + "." + p.Name, p.Value, overwrite, depth + 1);
                break;
            case JsonValueKind.Array:
                if (prefix.Length > 0) { Set(prefix, e.GetRawText()); Set(prefix + ".count", e.GetArrayLength()); }
                var i = 0;
                foreach (var item in e.EnumerateArray().Take(50)) Flatten(data, (prefix.Length == 0 ? "" : prefix + ".") + i++.ToString(CultureInfo.InvariantCulture), item, overwrite, depth + 1);
                break;
            case JsonValueKind.String: Set(prefix, e.GetString()); break;
            case JsonValueKind.Number: Set(prefix, e.TryGetInt64(out var l) ? l : e.GetDouble()); break;
            case JsonValueKind.True: Set(prefix, true); break;
            case JsonValueKind.False: Set(prefix, false); break;
            default: Set(prefix, ""); break;
        }
    }

    static string Token(int length)
    {
        const string chars = "abcdefghijkmnopqrstuvwxyz23456789";
        return string.Create(length, 0, (span, _) => { for (var i = 0; i < span.Length; i++) span[i] = chars[RandomNumberGenerator.GetInt32(chars.Length)]; });
    }

    void Save() { if (!Broken) AtomicFile.WriteJson(PathOf, _file); }

    void Write()
    {
        Directory.CreateDirectory(_paths.Connections);
        Save();
        Raise();
    }

    void Raise() { try { Changed?.Invoke(); } catch { } }
}
