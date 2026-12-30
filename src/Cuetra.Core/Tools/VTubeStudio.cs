using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Tools;

/// <summary>
/// VTube Studio through its public plugin API, a WebSocket on this PC (port 8001 unless you changed it in
/// VTube Studio). The first Connect asks you to allow Cuetra inside VTube Studio; the token it gives back
/// lives only in SecretStore. Steps never ask: with no token they stop and say to press Connect.
/// The port is kept in Connections/vtube-studio.json.
/// </summary>
public sealed class VTubeStudio : IDisposable
{
    public const string TokenSecret = "vtube-studio-token";
    public const int DefaultPort = 8001;
    public const string PluginName = "Cuetra";
    public const string PluginDeveloper = "Cuetra";
    const string ApiName = "VTubeStudioPublicAPI";
    static readonly TimeSpan AnswerTime = TimeSpan.FromSeconds(10);
    /// <summary>How long Connect waits while you decide on VTube Studio's Allow popup.</summary>
    static readonly TimeSpan AllowTime = TimeSpan.FromSeconds(60);

    sealed class Settings { public int Port { get; set; } = DefaultPort; }

    readonly SecretStore _secrets;
    readonly string _file;
    readonly SemaphoreSlim _gate = new(1, 1);
    Settings _settings;
    ClientWebSocket? _socket;
    bool _authenticated;
    string _host = "localhost";
    int _next;

    public VTubeStudio(string connectionsFolder, SecretStore secrets)
    {
        _secrets = secrets;
        Directory.CreateDirectory(connectionsFolder);
        _file = Path.Combine(connectionsFolder, "vtube-studio.json");
        try { _settings = AtomicFile.ReadJson<Settings>(_file) ?? new(); }
        catch (JsonException) { _settings = new(); }
    }

    /// <summary>Tests point it at a local fake.</summary>
    internal void Redirect(string host, int port) { _host = host; _settings.Port = port; }

    public event Action? Changed;

    public int Port => _settings.Port;
    public bool HasToken => _secrets.Load(TokenSecret) is { Length: > 0 };
    public bool Connected => _authenticated && _socket?.State == WebSocketState.Open;

    /// <summary>Hotkey and model names from the last check, for the step boxes' lists.</summary>
    public IReadOnlyList<string> Hotkeys { get; private set; } = [];
    public IReadOnlyList<string> Models { get; private set; } = [];
    public IReadOnlyList<string> Expressions { get; private set; } = [];

    public void SetPort(int port)
    {
        if (port is < 1 or > 65535) throw new ArgumentException($"The port is a number from 1 to 65535, not {port}.");
        _settings.Port = port;
        AtomicFile.WriteJson(_file, _settings);
        Drop();
        Changed?.Invoke();
    }

    /// <summary>Forgets the token, so VTube Studio asks again on the next Connect.</summary>
    public void Forget()
    {
        _secrets.Delete(TokenSecret);
        Drop();
        Changed?.Invoke();
    }

    void Drop()
    {
        _authenticated = false;
        try { _socket?.Abort(); } catch { }
        _socket?.Dispose();
        _socket = null;
    }

    /// <summary>Connects and signs in, asking you to allow Cuetra in VTube Studio when there is no token yet. Then reads the lists.</summary>
    public async Task<string> ConnectAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try { await OpenAsync(ask: true, ct).ConfigureAwait(false); }
        finally { _gate.Release(); }
        Changed?.Invoke();
        await RefreshAsync(ct).ConfigureAwait(false);
        return $"VTube Studio answered. The model has {Hotkeys.Count} hotkey{(Hotkeys.Count == 1 ? "" : "s")} and {Expressions.Count} expression{(Expressions.Count == 1 ? "" : "s")}; you have {Models.Count} model{(Models.Count == 1 ? "" : "s")}.";
    }

    /// <summary>Reads hotkeys, expressions and models for the lists.</summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        var hotkeys = await RequestAsync("HotkeysInCurrentModelRequest", null, ct).ConfigureAwait(false);
        Hotkeys = Names(hotkeys["availableHotkeys"], "name");
        var expressions = await RequestAsync("ExpressionStateRequest", new JsonObject { ["details"] = false }, ct).ConfigureAwait(false);
        Expressions = Names(expressions["expressions"], "name");
        var models = await RequestAsync("AvailableModelsRequest", null, ct).ConfigureAwait(false);
        Models = Names(models["availableModels"], "modelName");
        Changed?.Invoke();
    }

    static IReadOnlyList<string> Names(JsonNode? list, string field) =>
        list is JsonArray a ? a.Select(i => i?[field]?.GetValue<string>() ?? "").Where(n => n.Length > 0).ToList() : [];

    async Task OpenAsync(bool ask, CancellationToken ct)
    {
        if (Connected) return;
        Drop();
        var socket = new ClientWebSocket();
        try
        {
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
            wait.CancelAfter(TimeSpan.FromSeconds(5));
            await socket.ConnectAsync(new Uri($"ws://{_host}:{Port}"), wait.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            socket.Dispose();
            throw new InvalidOperationException($"VTube Studio is not answering on port {Port}. Open it, and in its settings turn on Start API (allow plugins). Check the port there too.");
        }
        _socket = socket;
        var token = _secrets.Load(TokenSecret);
        if (token is { Length: > 0 } && await SignInAsync(token, ct).ConfigureAwait(false)) return;
        if (!ask)
        {
            Drop();
            throw new InvalidOperationException(token is { Length: > 0 }
                ? "VTube Studio no longer allows Cuetra. Press Connect on Connections > VTube Studio and allow it again."
                : "Cuetra is not connected to VTube Studio yet. Press Connect on Connections > VTube Studio and allow it in VTube Studio.");
        }
        // VTube Studio shows an Allow popup now; its answer comes when you click.
        var answer = await SendAsync("AuthenticationTokenRequest", new JsonObject { ["pluginName"] = PluginName, ["pluginDeveloper"] = PluginDeveloper }, AllowTime, ct).ConfigureAwait(false);
        var fresh = answer["authenticationToken"]?.GetValue<string>() ?? throw new InvalidOperationException("VTube Studio did not give Cuetra a token.");
        _secrets.Save(TokenSecret, fresh);
        if (!await SignInAsync(fresh, ct).ConfigureAwait(false))
        {
            Drop();
            throw new InvalidOperationException("VTube Studio gave a token but then did not accept it. Press Connect again.");
        }
    }

    async Task<bool> SignInAsync(string token, CancellationToken ct)
    {
        var answer = await SendAsync("AuthenticationRequest", new JsonObject { ["pluginName"] = PluginName, ["pluginDeveloper"] = PluginDeveloper, ["authenticationToken"] = token }, AnswerTime, ct).ConfigureAwait(false);
        _authenticated = answer["authenticated"]?.GetValue<bool>() == true;
        return _authenticated;
    }

    /// <summary>One request, after connecting with the saved token. Throws InvalidOperationException with what went wrong.</summary>
    public async Task<JsonObject> RequestAsync(string type, JsonObject? data, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await OpenAsync(ask: false, ct).ConfigureAwait(false);
            try { return await SendAsync(type, data, AnswerTime, ct).ConfigureAwait(false); }
            catch (WebSocketException)
            {
                // VTube Studio was closed and opened again: one fresh try.
                Drop();
                await OpenAsync(ask: false, ct).ConfigureAwait(false);
                return await SendAsync(type, data, AnswerTime, ct).ConfigureAwait(false);
            }
        }
        finally { _gate.Release(); }
    }

    async Task<JsonObject> SendAsync(string type, JsonObject? data, TimeSpan limit, CancellationToken ct)
    {
        var socket = _socket ?? throw new InvalidOperationException("Cuetra is not connected to VTube Studio.");
        var id = "cuetra-" + Interlocked.Increment(ref _next).ToString(CultureInfo.InvariantCulture);
        var frame = new JsonObject { ["apiName"] = ApiName, ["apiVersion"] = "1.0", ["requestID"] = id, ["messageType"] = type };
        if (data is not null) frame["data"] = data;
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wait.CancelAfter(limit);
        try
        {
            await socket.SendAsync(Encoding.UTF8.GetBytes(frame.ToJsonString()), WebSocketMessageType.Text, true, wait.Token).ConfigureAwait(false);
            var buffer = new byte[1 << 16];
            while (true)
            {
                using var bytes = new MemoryStream();
                WebSocketReceiveResult part;
                do
                {
                    part = await socket.ReceiveAsync(buffer, wait.Token).ConfigureAwait(false);
                    if (part.MessageType == WebSocketMessageType.Close) throw new WebSocketException("VTube Studio closed the connection.");
                    bytes.Write(buffer, 0, part.Count);
                } while (!part.EndOfMessage);
                if (JsonNode.Parse(bytes.ToArray()) is not JsonObject answer) continue;
                if (answer["requestID"]?.GetValue<string>() != id) continue;   // an event or an old answer
                var body = answer["data"] as JsonObject ?? new JsonObject();
                if (answer["messageType"]?.GetValue<string>() == "APIError")
                    throw new InvalidOperationException("VTube Studio said: " + (body["message"]?.GetValue<string>() ?? "something went wrong") + ".");
                return body;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Drop();
            throw new InvalidOperationException(type == "AuthenticationTokenRequest"
                ? "Nobody pressed Allow in VTube Studio in time. Press Connect and allow Cuetra there."
                : "VTube Studio did not answer in time.");
        }
    }

    // ------------------------------------------------------------------ what steps do

    public Task TriggerHotkeyAsync(string nameOrId, CancellationToken ct = default) =>
        RequestAsync("HotkeyTriggerRequest", new JsonObject { ["hotkeyID"] = nameOrId }, ct);

    public Task ExpressionAsync(string file, bool active, double fade, CancellationToken ct = default) =>
        RequestAsync("ExpressionActivationRequest", new JsonObject { ["expressionFile"] = file, ["active"] = active, ["fadeTime"] = fade }, ct);

    /// <summary>The expression file for a name or file name, from VTube Studio's list for the model loaded now.</summary>
    public async Task<string> ExpressionFileAsync(string nameOrFile, CancellationToken ct = default)
    {
        var state = await RequestAsync("ExpressionStateRequest", new JsonObject { ["details"] = false }, ct).ConfigureAwait(false);
        var all = (state["expressions"] as JsonArray ?? []).OfType<JsonObject>().Select(e => (Name: e["name"]?.GetValue<string>() ?? "", File: e["file"]?.GetValue<string>() ?? "")).ToList();
        Expressions = all.Select(e => e.Name).Where(n => n.Length > 0).ToList();
        var hit = all.FirstOrDefault(e => string.Equals(e.Name, nameOrFile, StringComparison.OrdinalIgnoreCase) || string.Equals(e.File, nameOrFile, StringComparison.OrdinalIgnoreCase)
            || string.Equals(e.File, nameOrFile + ".exp3.json", StringComparison.OrdinalIgnoreCase));
        return hit.File is { Length: > 0 } f ? f
            : throw new InvalidOperationException($"the model loaded in VTube Studio has no expression called {nameOrFile}." + (all.Count > 0 ? " It has: " + string.Join(", ", all.Select(e => e.Name)) + "." : " It has none."));
    }

    /// <summary>Loads a model by its name or id.</summary>
    public async Task<string> LoadModelAsync(string nameOrId, CancellationToken ct = default)
    {
        var list = await RequestAsync("AvailableModelsRequest", null, ct).ConfigureAwait(false);
        var models = (list["availableModels"] as JsonArray ?? []).OfType<JsonObject>().Select(m => (Name: m["modelName"]?.GetValue<string>() ?? "", Id: m["modelID"]?.GetValue<string>() ?? "")).ToList();
        Models = models.Select(m => m.Name).Where(n => n.Length > 0).ToList();
        var hit = models.FirstOrDefault(m => string.Equals(m.Name, nameOrId, StringComparison.OrdinalIgnoreCase) || m.Id == nameOrId);
        if (hit.Id is not { Length: > 0 }) throw new InvalidOperationException($"VTube Studio has no model called {nameOrId}." + (models.Count > 0 ? " It has: " + string.Join(", ", Models) + "." : ""));
        await RequestAsync("ModelLoadRequest", new JsonObject { ["modelID"] = hit.Id }, ct).ConfigureAwait(false);
        return hit.Name;
    }

    public Task MoveAsync(double seconds, bool relative, double? x, double? y, double? rotation, double? size, CancellationToken ct = default)
    {
        var data = new JsonObject { ["timeInSeconds"] = seconds, ["valuesAreRelativeToModel"] = relative };
        if (x is { } px) data["positionX"] = px;
        if (y is { } py) data["positionY"] = py;
        if (rotation is { } r) data["rotation"] = r;
        if (size is { } s) data["size"] = s;
        return RequestAsync("MoveModelRequest", data, ct);
    }

    /// <summary>Tints art meshes whose names contain any of these words, or the whole model with none. White puts the colors back.</summary>
    public async Task<int> TintAsync(byte r, byte g, byte b, byte a, double mix, IReadOnlyList<string> nameContains, CancellationToken ct = default)
    {
        var matcher = new JsonObject { ["tintAll"] = nameContains.Count == 0 };
        if (nameContains.Count > 0) matcher["nameContains"] = new JsonArray(nameContains.Select(n => (JsonNode)n).ToArray());
        var answer = await RequestAsync("ColorTintRequest", new JsonObject
        {
            ["colorTint"] = new JsonObject { ["colorR"] = r, ["colorG"] = g, ["colorB"] = b, ["colorA"] = a, ["mixWithSceneLightingColor"] = mix },
            ["artMeshMatcher"] = matcher,
        }, ct).ConfigureAwait(false);
        return answer["matchedArtMeshes"]?.GetValue<int>() ?? 0;
    }

    public Task<JsonObject> CurrentModelAsync(CancellationToken ct = default) => RequestAsync("CurrentModelRequest", null, ct);

    public void Dispose()
    {
        Drop();
        _gate.Dispose();
    }
}
