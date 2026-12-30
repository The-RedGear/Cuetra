using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Tools;

/// <summary>
/// Lumia Stream (smart lights) through its Developers API on this PC, and IFTTT through its Webhooks
/// service. The Lumia token and the IFTTT key live only in SecretStore and never reach Activity or logs:
/// error messages have them taken out before anyone sees them.
/// </summary>
public sealed class LightsAndApps
{
    public const string LumiaSecret = "lumia-token";
    public const string IftttSecret = "ifttt-key";
    public const string LumiaAddress = "http://localhost:39231/api/";
    public const string IftttAddress = "https://maker.ifttt.com/trigger/";

    readonly SecretStore _secrets;
    HttpClient _http;
    string _lumia = LumiaAddress, _ifttt = IftttAddress;

    public LightsAndApps(SecretStore secrets, HttpClient? http = null)
    {
        _secrets = secrets;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
    }

    /// <summary>Tests point both at a local fake.</summary>
    internal void Redirect(HttpClient http, string lumia, string ifttt) { _http = http; _lumia = lumia; _ifttt = ifttt; }

    public event Action? Changed;

    public bool HasLumia => _secrets.Load(LumiaSecret) is { Length: > 0 };
    public bool HasIfttt => _secrets.Load(IftttSecret) is { Length: > 0 };

    public void SetLumiaToken(string token) { Keep(LumiaSecret, token); }
    public void SetIftttKey(string key) { Keep(IftttSecret, key); }

    void Keep(string name, string value)
    {
        if (value.Trim().Length == 0) _secrets.Delete(name);
        else _secrets.Save(name, value.Trim());
        Changed?.Invoke();
    }

    // ------------------------------------------------------------------ Lumia Stream

    /// <summary>A Lumia command by name: a chat command (Shortcuts in Lumia), a chatbot command or an alert.</summary>
    public Task LumiaCommandAsync(string type, string name, CancellationToken ct = default) =>
        LumiaSendAsync(new JsonObject { ["type"] = type, ["params"] = new JsonObject { ["value"] = name } }, ct);

    /// <summary>Sets your lights to a hex color. Brightness 0 to 100 (null keeps Lumia's own), times in milliseconds. Duration 0 keeps it until something else changes it.</summary>
    public Task LumiaColorAsync(string hex, int? brightness, int transition, int duration, CancellationToken ct = default)
    {
        var p = new JsonObject { ["value"] = hex, ["transition"] = transition };
        if (brightness is { } b) p["brightness"] = b;
        if (duration > 0) p["duration"] = duration;
        else p["hold"] = true;
        return LumiaSendAsync(new JsonObject { ["type"] = "hex-color", ["params"] = p }, ct);
    }

    /// <summary>Back to the default light state set in Lumia.</summary>
    public Task LumiaDefaultAsync(CancellationToken ct = default) => LumiaSendAsync(new JsonObject { ["type"] = "to-default" }, ct);

    /// <summary>Lumia's chat commands from the last check, for the Command box's list.</summary>
    public IReadOnlyList<string> LumiaCommands { get; private set; } = [];

    /// <summary>Asks Lumia what it has, to check the token works. Returns its chat commands, and keeps them for the step's list.</summary>
    public async Task<IReadOnlyList<string>> LumiaCheckAsync(CancellationToken ct = default)
    {
        var token = LumiaToken();
        try
        {
            using var response = await _http.GetAsync(_lumia + "retrieve?token=" + Uri.EscapeDataString(token), ct).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException(LumiaProblem((int)response.StatusCode, body));
            using var doc = JsonDocument.Parse(body);
            var found = Find(doc.RootElement, "chat-command") is { } c ? c : default;
            if (found.ValueKind == JsonValueKind.Object && found.TryGetProperty("values", out var values)) found = values;
            var names = found.ValueKind == JsonValueKind.Array
                ? found.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!).ToList()
                : new List<string>();
            LumiaCommands = names;
            return names;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { throw Unreachable(ex, token); }
    }

    static JsonElement? Find(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in e.EnumerateObject())
        {
            if (p.NameEquals(name)) return p.Value;
            if (Find(p.Value, name) is { } inner) return inner;
        }
        return null;
    }

    string LumiaToken() => _secrets.Load(LumiaSecret) is { Length: > 0 } t ? t
        : throw new InvalidOperationException("Lumia Stream is not set up. Paste your Lumia token on Connections > Lumia and IFTTT.");

    async Task LumiaSendAsync(JsonObject body, CancellationToken ct)
    {
        var token = LumiaToken();
        try
        {
            using var response = await _http.PostAsync(_lumia + "send?token=" + Uri.EscapeDataString(token), JsonContent.Create(body), ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return;
            throw new InvalidOperationException(LumiaProblem((int)response.StatusCode, await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false)));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { throw Unreachable(ex, token); }
    }

    static string LumiaProblem(int status, string body)
    {
        string? message = null;
        try { using var doc = JsonDocument.Parse(body); if (doc.RootElement.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String) message = m.GetString(); }
        catch (JsonException) { }
        return status is 401 or 403 ? "Lumia Stream did not accept the token. Copy it again from the API part of Lumia's settings and paste it on Connections > Lumia and IFTTT."
            : $"Lumia Stream said no ({status}){(message is { Length: > 0 } ? ": " + message : ".")}";
    }

    static InvalidOperationException Unreachable(Exception ex, string secret) =>
        new("Could not reach Lumia Stream on this PC. Open Lumia and turn on the API in its settings. (" + ex.Message.Replace(secret, "(token)") + ")");

    // ------------------------------------------------------------------ IFTTT

    /// <summary>Starts an IFTTT applet made with Webhooks "Receive a web request": Text becomes Value1, Value2 and Value3 follow.</summary>
    public Task IftttSendAsync(string eventName, string? value1, string? value2 = null, string? value3 = null, CancellationToken ct = default) =>
        IftttPostAsync(eventName, "/with/key/", new JsonObject { ["value1"] = value1 ?? "", ["value2"] = value2 ?? "", ["value3"] = value3 ?? "" }, ct);

    /// <summary>Starts an applet made with "Receive a web request with a JSON payload", with your own fields.</summary>
    public Task IftttSendJsonAsync(string eventName, IReadOnlyDictionary<string, string> fields, CancellationToken ct = default)
    {
        var body = new JsonObject();
        foreach (var (k, v) in fields) body[k] = v;
        return IftttPostAsync(eventName, "/json/with/key/", body, ct);
    }

    async Task IftttPostAsync(string eventName, string path, JsonObject body, CancellationToken ct)
    {
        var key = _secrets.Load(IftttSecret) is { Length: > 0 } k ? k
            : throw new InvalidOperationException("IFTTT is not set up. Paste your Webhooks key on Connections > Lumia and IFTTT.");
        eventName = eventName.Trim();
        if (eventName.Length == 0) throw new InvalidOperationException("Type the event name your IFTTT applet listens for.");
        try
        {
            using var response = await _http.PostAsync(_ifttt + Uri.EscapeDataString(eventName) + path + Uri.EscapeDataString(key), JsonContent.Create(body), ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return;
            throw new InvalidOperationException((int)response.StatusCode is 401 or 403
                ? "IFTTT did not accept the key. Copy it again from the Webhooks service's Documentation page and paste it on Connections > Lumia and IFTTT."
                : $"IFTTT said no ({(int)response.StatusCode}). Check the event name matches your applet.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new InvalidOperationException("Could not reach IFTTT. Check your internet connection. (" + ex.Message.Replace(key, "(key)") + ")");
        }
    }
}
