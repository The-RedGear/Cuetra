using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Recipes;

namespace Cuetra.Obs;

/// <summary>
/// Hears what one OBS session does. The desktop page shows it; the headless client only needs
/// events and log lines, so everything else does nothing unless overridden.
/// </summary>
public abstract class ObsListener
{
    /// <summary>Signed in: steps can run through execute until Ended.</summary>
    public virtual void Ready(Func<string, Dictionary<string, string>, CancellationToken, Task> execute, string studioVersion, string websocketVersion) { }
    public virtual void Ended() { }
    /// <summary>The scene on air changed. Its sources follow in Items.</summary>
    public virtual void Scene(string name) { }
    public virtual void Items(IReadOnlyList<string> sources) { }
    public virtual void Scenes(IReadOnlyList<string> scenes) { }
    /// <summary>
    /// Nested scenes OBS reported: each parent scene, and the scenes used as sources inside it.
    /// Known is true once OBS has listed the items of every scene. A scene used as a source is nested.
    /// </summary>
    public virtual void NestedScenes(IReadOnlyDictionary<string, IReadOnlyList<string>> children, bool known) { }
    public virtual void Audio(IReadOnlyList<(string Name, bool Muted)> inputs) { }
    /// <summary>Every input OBS has, with or without audio. Recipe editors pick sources from this.</summary>
    public virtual void Inputs(IReadOnlyList<string> inputs) { }
    public virtual void Streaming(bool on) { }
    public virtual void Recording(bool on) { }
    /// <summary>An OBS trigger: connected, scene-changed, streaming-started and so on.</summary>
    public abstract Task Emit(string type, Dictionary<string, object?> data);
    public abstract void Log(string text);
    public abstract void LogError(string text);
}

/// <summary>OBS closed the socket on purpose, with a close code from its protocol (4009 is a wrong password).</summary>
public sealed class ObsClosedException(int code, string reason) : IOException(reason)
{
    public int Code { get; } = code;
    public string Reason { get; } = reason.Length > 0 ? reason : $"code {code}";
}

/// <summary>
/// One OBS WebSocket v5 session: connect, sign in, run steps, turn OBS events into triggers, until
/// the socket closes. Keeping it going (retry, stop) is the caller's job. See docs/obs.md.
/// </summary>
public sealed class ObsSession(Uri endpoint, string password, string id, string name, string host, ObsListener listener)
{
    /// <summary>What went wrong, in words a streamer can act on.</summary>
    public static string Describe(Exception ex, string host, int port, bool thisPc) => ex switch
    {
        ObsClosedException { Code: 4009 } => "OBS says the password is wrong. Copy it from Tools > WebSocket Server Settings > Show Connect Info, then edit this connection.",
        ObsClosedException closed => $"OBS closed the connection ({closed.Reason}).",
        _ => thisPc
            ? "Cannot reach OBS. Check that OBS is open and its WebSocket server is on (Tools > WebSocket Server Settings), and that the port matches."
            : $"Cannot reach OBS at {host}. Check that OBS is open on that PC, its WebSocket server is on, the address and port match, and its firewall allows port {port}.",
    };

    static string Hash(string text) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public async Task RunAsync(CancellationToken stop)
    {
        using var socket = new ClientWebSocket();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        var ct = timeout.Token;
        await socket.ConnectAsync(endpoint, ct);
        var buffer = new byte[8192];
        async Task<JsonElement> Read()
        {
            using var bytes = new MemoryStream();
            while (true)
            {
                var part = await socket.ReceiveAsync(buffer.AsMemory(), ct);
                if (part.MessageType == WebSocketMessageType.Close)
                    throw new ObsClosedException((int?)socket.CloseStatus ?? 0, socket.CloseStatusDescription ?? "");
                if (part.MessageType != WebSocketMessageType.Text || bytes.Length + part.Count > 1048576)
                    throw new InvalidDataException();
                bytes.Write(buffer, 0, part.Count);
                if (part.EndOfMessage) return JsonSerializer.Deserialize<JsonElement>(bytes.ToArray());
            }
        }
        // A WebSocket takes one send at a time: steps and live-panel requests share this lock.
        var sending = new SemaphoreSlim(1);
        async Task SendBytes(byte[] bytes, CancellationToken token)
        {
            await sending.WaitAsync(token);
            try { await socket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, true, token); }
            finally { sending.Release(); }
        }
        Task Send(object frame) => SendBytes(JsonSerializer.SerializeToUtf8Bytes(frame), ct);
        var first = await Read();
        if (first.GetProperty("op").GetInt32() != 0) throw new InvalidDataException();
        var hello = first.GetProperty("d");
        var identify = new Dictionary<string, object> { ["rpcVersion"] = 1, ["eventSubscriptions"] = 2047 };
        if (hello.TryGetProperty("authentication", out var auth))
            identify["authentication"] = Hash(Hash(password + auth.GetProperty("salt").GetString()) + auth.GetProperty("challenge").GetString());
        await Send(new { op = 1, d = identify });
        if ((await Read()).GetProperty("op").GetInt32() != 2) throw new InvalidDataException();
        var websocketVersion = hello.GetProperty("obsWebSocketVersion").GetString() ?? "";
        var studio = hello.TryGetProperty("obsStudioVersion", out var version) ? version.GetString() ?? "" : "";
        var metadata = new Dictionary<string, object?> {
            ["obs.id"] = id, ["obs.name"] = name, ["obs.host"] = host,
            ["obs.websocketVersion"] = websocketVersion, ["obs.studioVersion"] = studio,
        };
        Task Emit(string type, Dictionary<string, object?>? data = null) => listener.Emit(type, data ?? new(metadata));
        Task Ask(string requestType, string requestId, object? requestData = null) =>
            Send(new { op = 6, d = new { requestType, requestId, requestData = requestData ?? new { } } });
        void ShowScene(string? scene)
        {
            listener.Scene(scene ?? "");
            listener.Items([]);
            if (scene != null) _ = Ask("GetSceneItemList", "live:items", new { sceneName = scene });
        }
        // Answers to these feed the live panel; the session never waits on them.
        await Ask("GetCurrentProgramScene", "initial");
        await Ask("GetStreamStatus", "live:stream");
        await Ask("GetRecordStatus", "live:record");
        await Ask("GetSceneList", "live:scenes");
        await Ask("GetInputList", "live:inputs");
        // Nested scenes: OBS lists every scene, including ones used as sources inside another scene.
        // Each scene's item list says which of those sources are scenes.
        IReadOnlyList<string> sceneOrder = [];
        var nestKids = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var nestLeft = 0;
        var nestRound = 0;
        void AskNests(IReadOnlyList<string> names)
        {
            sceneOrder = names;
            nestKids.Clear();
            nestRound++;
            nestLeft = names.Count;
            if (names.Count == 0) { listener.NestedScenes(nestKids, true); return; }
            for (var i = 0; i < names.Count; i++)
                _ = Ask("GetSceneItemList", $"live:nest:{nestRound}:{i}", new { sceneName = names[i] });
        }
        void ShowNests()
        {
            if (nestLeft > 0) return;
            listener.NestedScenes(nestKids, true);
        }
        // Audio: OBS has no list of only audio inputs, so every input is asked for its mute state and
        // the ones that answer are the ones that have audio.
        var inputOrder = new List<string>();
        var muted = new Dictionary<string, bool>();
        void ShowAudio() => listener.Audio(inputOrder.Where(muted.ContainsKey).Select(n => (n, muted[n])).ToList());
        timeout.CancelAfter(Timeout.Infinite);
        var gate = new SemaphoreSlim(1);
        var pending = new ConcurrentDictionary<string, TaskCompletionSource<JsonElement>>();
        async Task Execute(string kind, Dictionary<string, string> args, CancellationToken cancellation)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct, cancellation);
            limit.CancelAfter(10000);
            var token = limit.Token;
            async Task<JsonElement> Request(string requestType, object requestData)
            {
                token.ThrowIfCancellationRequested();
                var requestId = Guid.NewGuid().ToString("N");
                var reply = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
                pending[requestId] = reply;
                try
                {
                    var bytes = JsonSerializer.SerializeToUtf8Bytes(new { op = 6, d = new { requestType, requestId, requestData } });
                    await SendBytes(bytes, token);
                    var response = await reply.Task.WaitAsync(token);
                    var result = response.GetProperty("requestStatus");
                    if (!result.GetProperty("result").GetBoolean())
                        throw new StepException($"OBS rejected {requestType} (code {result.GetProperty("code")}). Check names and current state.");
                    return response.TryGetProperty("responseData", out var data) ? data : default;
                }
                finally { pending.TryRemove(requestId, out _); }
            }
            try
            {
                await gate.WaitAsync(token);
                try { await Apply(kind, args, Request); }
                finally { gate.Release(); }
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                throw new StepException("OBS disconnected or took too long. Check OBS before trying again.");
            }
        }
        listener.Ready(Execute, studio, websocketVersion);
        string? scene = null;
        try
        {
            await Emit("connected");
            while (true)
            {
                var frame = await Read();
                var op = frame.GetProperty("op").GetInt32();
                var d = frame.GetProperty("d");
                if (op == 7 && pending.TryGetValue(d.GetProperty("requestId").GetString()!, out var reply))
                    reply.TrySetResult(d);
                if (op == 7 && d.GetProperty("requestId").GetString() is { } answered)
                {
                    d.TryGetProperty("responseData", out var result);
                    if (answered == "initial" && scene == null)
                    {
                        if (result.ValueKind == JsonValueKind.Object) { scene = result.GetProperty("currentProgramSceneName").GetString(); ShowScene(scene); }
                        else listener.LogError("OBS could not report the current scene.");
                    }
                    else if (answered is "live:stream" or "live:record" && result.ValueKind == JsonValueKind.Object && result.TryGetProperty("outputActive", out var active))
                    {
                        if (answered == "live:stream") listener.Streaming(active.GetBoolean());
                        else listener.Recording(active.GetBoolean());
                    }
                    else if (answered == "live:scenes" && result.ValueKind == JsonValueKind.Object && result.TryGetProperty("scenes", out var sceneList))
                    {
                        var names = SceneNames(sceneList);
                        listener.Scenes(names);
                        AskNests(names);
                    }
                    else if (answered.StartsWith("live:nest:", StringComparison.Ordinal))
                    {
                        var parts = answered.Split(':');
                        if (parts.Length == 4 && int.TryParse(parts[2], out var round) && round == nestRound
                            && int.TryParse(parts[3], out var at) && at >= 0 && at < sceneOrder.Count)
                        {
                            var parent = sceneOrder[at];
                            nestKids[parent] = result.ValueKind == JsonValueKind.Object && result.TryGetProperty("sceneItems", out var nestItems)
                                ? NestedIn(nestItems, sceneOrder) : [];
                            nestLeft--;
                            ShowNests();
                        }
                    }
                    else if (answered == "live:inputs" && result.ValueKind == JsonValueKind.Object && result.TryGetProperty("inputs", out var inputs))
                    {
                        inputOrder = inputs.EnumerateArray().Select(i => i.TryGetProperty("inputName", out var n) ? n.GetString() ?? "" : "").Where(n => n.Length > 0).ToList();
                        listener.Inputs(inputOrder);
                        foreach (var gone in muted.Keys.Except(inputOrder).ToList()) muted.Remove(gone);
                        ShowAudio();
                        foreach (var input in inputOrder) _ = Ask("GetInputMute", "live:mute:" + input, new { inputName = input });
                    }
                    else if (answered.StartsWith("live:mute:", StringComparison.Ordinal) && Succeeded(d) && result.ValueKind == JsonValueKind.Object && result.TryGetProperty("inputMuted", out var isMuted))
                    {
                        muted[answered["live:mute:".Length..]] = isMuted.GetBoolean();
                        ShowAudio();
                    }
                    else if (answered == "live:items" && result.ValueKind == JsonValueKind.Object && result.TryGetProperty("sceneItems", out var list))
                        listener.Items(list.EnumerateArray().Select(i => i.TryGetProperty("sourceName", out var n) ? n.GetString() ?? "" : "").Where(n => n.Length > 0).ToList());
                }
                if (op != 5) continue;
                var kind = d.GetProperty("eventType").GetString();
                var generic = new Dictionary<string, object?>(metadata);
                if (d.TryGetProperty("eventData", out var payload) && payload.ValueKind == JsonValueKind.Object)
                    foreach (var field in payload.EnumerateObject()) generic["obsEvent." + field.Name] = field.Value.ToString();
                generic["obsEvent.eventType"] = kind;
                generic["obsEvent.eventData"] = payload.ValueKind == JsonValueKind.Object ? payload.GetRawText() : "{}";
                await Emit("event", generic);
                if (payload.ValueKind != JsonValueKind.Object) continue;
                if (kind == "VendorEvent")
                    await Emit("vendor-event", new(generic) {
                        ["obsVendorEvent.vendor"] = payload.GetProperty("vendorName").GetString(),
                        ["obsVendorEvent.event"] = payload.GetProperty("eventType").GetString(),
                        ["obsVendorEvent.data"] = payload.TryGetProperty("eventData", out var body) ? body.GetRawText() : "{}"
                    });
                if (kind == "SceneListChanged" && payload.TryGetProperty("scenes", out var changedScenes))
                {
                    var names = SceneNames(changedScenes);
                    listener.Scenes(names);
                    AskNests(names);
                }
                if (kind is "SceneItemCreated" or "SceneItemRemoved" or "SceneItemListReindexed")
                    AskNests(sceneOrder);
                if (kind == "InputMuteStateChanged" && payload.TryGetProperty("inputName", out var mutedName) && mutedName.GetString() is { } mutedInput
                    && payload.TryGetProperty("inputMuted", out var nowMuted))
                {
                    muted[mutedInput] = nowMuted.GetBoolean();
                    ShowAudio();
                }
                if (kind is "InputCreated" or "InputRemoved" or "InputNameChanged")
                    _ = Ask("GetInputList", "live:inputs");
                if (kind == "CurrentProgramSceneChanged")
                {
                    var next = payload.GetProperty("sceneName").GetString();
                    await Emit("scene-changed", new(metadata) { ["obs.sceneName"] = next, ["obs.oldSceneName"] = scene ?? "" });
                    scene = next;
                    ShowScene(scene);
                }
                if (kind is "RecordStateChanged" or "StreamStateChanged")
                {
                    var prefix = kind == "RecordStateChanged" ? "recording" : "streaming";
                    switch (payload.GetProperty("outputState").GetString())
                    {
                        case "OBS_WEBSOCKET_OUTPUT_STARTED":
                            if (prefix == "streaming") listener.Streaming(true); else listener.Recording(true);
                            await Emit(prefix + "-started");
                            break;
                        case "OBS_WEBSOCKET_OUTPUT_STOPPED":
                            if (prefix == "streaming") listener.Streaming(false); else listener.Recording(false);
                            await Emit(prefix + "-stopped");
                            break;
                    }
                }
            }
        }
        finally
        {
            listener.Ended();
            timeout.Cancel();
            listener.Log($"Disconnected from {name}.");
            await Emit("disconnected");
        }
    }

    static bool Succeeded(JsonElement reply) => !reply.TryGetProperty("requestStatus", out var status) ||
        (status.TryGetProperty("result", out var ok) && ok.ValueKind == JsonValueKind.True);

    /// <summary>OBS lists scenes bottom first; its own window shows the highest index at the top.</summary>
    static IReadOnlyList<string> SceneNames(JsonElement scenes) => scenes.ValueKind != JsonValueKind.Array ? [] :
        scenes.EnumerateArray()
            .Select(s => (Name: s.TryGetProperty("sceneName", out var n) ? n.GetString() ?? "" : "", Index: s.TryGetProperty("sceneIndex", out var i) && i.TryGetInt32(out var x) ? x : 0))
            .Where(s => s.Name.Length > 0).OrderByDescending(s => s.Index).Select(s => s.Name).ToList();

    /// <summary>Scenes used as sources in this item list. Groups are not scenes. Reads OBS's own fields, not the scene name.</summary>
    static IReadOnlyList<string> NestedIn(JsonElement items, IReadOnlyList<string> scenes)
    {
        if (items.ValueKind != JsonValueKind.Array) return [];
        var known = scenes.ToHashSet(StringComparer.Ordinal);
        var found = new List<string>();
        foreach (var item in items.EnumerateArray())
        {
            var name = item.TryGetProperty("sourceName", out var n) ? n.GetString() ?? "" : "";
            if (name.Length == 0 || found.Contains(name, StringComparer.Ordinal)) continue;
            var group = item.TryGetProperty("isGroup", out var g) && g.ValueKind == JsonValueKind.True;
            if (group) continue;
            var type = item.TryGetProperty("sourceType", out var t) ? t.GetString() : null;
            if (type == "OBS_SOURCE_TYPE_SCENE" || (type is null && known.Contains(name))) found.Add(name);
        }
        return found;
    }

    /// <summary>
    /// Runs one OBS step as OBS WebSocket requests. Steps that read something write their answers
    /// back into args as "var:name", which the step turns into run variables.
    /// </summary>
    internal static async Task Apply(string kind, Dictionary<string, string> args, Func<string, object, Task<JsonElement>> request)
    {
        var action = args.GetValueOrDefault("action");
        var sceneName = args.GetValueOrDefault("scene");
        var sourceName = args.GetValueOrDefault("source");
        switch (kind)
        {
            case "obs.scene":
                await request("SetCurrentProgramScene", new { sceneName });
                break;
            case "obs.source":
                var item = await request("GetSceneItemId", new { sceneName, sourceName });
                var sceneItemId = item.GetProperty("sceneItemId").GetInt32();
                var sceneItemEnabled = action == "toggle"
                    ? !(await request("GetSceneItemEnabled", new { sceneName, sceneItemId })).GetProperty("sceneItemEnabled").GetBoolean()
                    : action == "show";
                await request("SetSceneItemEnabled", new { sceneName, sceneItemId, sceneItemEnabled });
                break;
            case "obs.mute":
                var inputName = args["input"];
                if (action == "toggle") await request("ToggleInputMute", new { inputName });
                else await request("SetInputMute", new { inputName, inputMuted = action == "mute" });
                break;
            case "obs.filter":
                var filterName = args["filter"];
                var filterEnabled = action == "toggle"
                    ? !(await request("GetSourceFilter", new { sourceName, filterName })).GetProperty("filterEnabled").GetBoolean()
                    : action == "enable";
                await request("SetSourceFilterEnabled", new { sourceName, filterName, filterEnabled });
                break;
            case "obs.text":
                await request("SetInputSettings", new { inputName = sourceName, inputSettings = new { text = args.GetValueOrDefault("text") ?? "" }, overlay = true });
                break;
            case "obs.stream":
            case "obs.record":
                var verb = action switch { "start" => "Start", "stop" => "Stop", "toggle" => "Toggle", _ => throw new StepException("Invalid output action.") };
                await request(verb + (kind == "obs.stream" ? "Stream" : "Record"), new { });
                break;
            case "obs.replay":
                await request(action switch { "start" => "StartReplayBuffer", "stop" => "StopReplayBuffer", "toggle" => "ToggleReplayBuffer", _ => "SaveReplayBuffer" }, new { });
                break;
            case "obs.chapter":
                if (args.GetValueOrDefault("chapter") is { Length: > 0 } chapterName) await request("CreateRecordChapter", new { chapterName });
                else await request("CreateRecordChapter", new { });
                break;
            case "obs.screenshot":
            {
                var file = args["file"];
                var format = Path.GetExtension(file).TrimStart('.').ToLowerInvariant() switch { "png" => "png", "jpg" or "jpeg" => "jpg", "bmp" => "bmp", "webp" => "webp", _ => throw new StepException("Take screenshot: the file must end in .png, .jpg, .bmp or .webp.") };
                if (!Path.IsPathFullyQualified(file)) throw new StepException("Take screenshot: give the full path, like C:\\Clips\\shot.png.");
                var shotSource = sourceName is { Length: > 0 } ? sourceName : Str(await request("GetCurrentProgramScene", new { }), "currentProgramSceneName");
                await request("SaveSourceScreenshot", new { sourceName = shotSource, imageFormat = format, imageFilePath = file });
                args["var:obsScreenshot"] = file;
                break;
            }
            case "obs.get-scene":
            {
                var current = await request("GetCurrentProgramScene", new { });
                args["var:obsScene"] = Str(current, "currentProgramSceneName");
                try { args["var:obsPreviewScene"] = Str(await request("GetCurrentPreviewScene", new { }), "currentPreviewSceneName"); }
                catch (StepException) { args["var:obsPreviewScene"] = ""; }   // not in Studio Mode
                break;
            }
            case "obs.status":
            {
                var stream = await request("GetStreamStatus", new { });
                var record = await request("GetRecordStatus", new { });
                args["var:obsStreaming"] = Bool(stream, "outputActive") ? "true" : "false";
                args["var:obsStreamTime"] = Str(stream, "outputTimecode");
                args["var:obsRecording"] = Bool(record, "outputActive") ? "true" : "false";
                args["var:obsRecordingPaused"] = Bool(record, "outputPaused") ? "true" : "false";
                args["var:obsRecordTime"] = Str(record, "outputTimecode");
                break;
            }
            case "obs.item-properties":
            {
                var id = await ItemId(request, sceneName!, sourceName!);
                var t = (await request("GetSceneItemTransform", new { sceneName, sceneItemId = id })).GetProperty("sceneItemTransform");
                args["var:obsVisible"] = (await request("GetSceneItemEnabled", new { sceneName, sceneItemId = id })).GetProperty("sceneItemEnabled").GetBoolean() ? "true" : "false";
                foreach (var (name, key) in new[] { ("obsX", "positionX"), ("obsY", "positionY"), ("obsRotation", "rotation"), ("obsScaleX", "scaleX"), ("obsScaleY", "scaleY"), ("obsWidth", "width"), ("obsHeight", "height") })
                    args["var:" + name] = Str(t, key);
                break;
            }
            case "obs.raw":
            {
                object data = new { };
                if (args.GetValueOrDefault("data") is { Length: > 0 } json)
                {
                    try { data = JsonSerializer.Deserialize<JsonElement>(json); }
                    catch (JsonException ex) { throw new StepException($"Send raw request: the request data is not valid JSON ({ex.Message})."); }
                }
                var answer = await request(args["request"], data);
                args["var:obsResponse"] = answer.ValueKind == JsonValueKind.Undefined ? "{}" : answer.GetRawText();
                break;
            }
            case "obs.hide-all":
            case "obs.random-source":
            {
                var items = await Items(request, sceneName!);
                if (items.Count == 0) throw new StepException($"\"{sceneName}\" has no sources to {(kind == "obs.hide-all" ? "hide" : "pick from")}.");
                var pick = kind == "obs.random-source" ? items[Random.Shared.Next(items.Count)] : default;
                foreach (var it in items)
                    await request("SetSceneItemEnabled", new { sceneName, sceneItemId = it.Id, sceneItemEnabled = kind == "obs.random-source" && it.Id == pick.Id });
                if (kind == "obs.random-source") args["var:obsSource"] = pick.Name;
                break;
            }
            case "obs.flip":
            {
                var id = await ItemId(request, sceneName!, sourceName!);
                var t = (await request("GetSceneItemTransform", new { sceneName, sceneItemId = id })).GetProperty("sceneItemTransform");
                object change = action == "horizontal" ? new { scaleX = -Num(t, "scaleX", 1) } : new { scaleY = -Num(t, "scaleY", 1) };
                await request("SetSceneItemTransform", new { sceneName, sceneItemId = id, sceneItemTransform = change });
                break;
            }
            case "obs.rotate":
            {
                var degrees = double.Parse(args["degrees"], System.Globalization.CultureInfo.InvariantCulture);
                if (degrees is < 0 or > 360) throw new StepException("Rotate source: choose 0 to 360 degrees.");
                var id = await ItemId(request, sceneName!, sourceName!);
                await request("SetSceneItemTransform", new { sceneName, sceneItemId = id, sceneItemTransform = new { rotation = degrees } });
                break;
            }
            case "obs.browser-url":
                if (!Uri.TryCreate(args["url"], UriKind.Absolute, out _)) throw new StepException($"Set browser source URL: \"{args["url"]}\" is not a full web address.");
                await request("SetInputSettings", new { inputName = sourceName, inputSettings = new { url = args["url"] }, overlay = true });
                break;
            case "obs.image":
                await request("SetInputSettings", new { inputName = sourceName, inputSettings = new { file = args["file"] }, overlay = true });
                break;
            case "obs.media-file":
                await request("SetInputSettings", new { inputName = sourceName, inputSettings = new { local_file = args["file"] }, overlay = true });
                break;
            case "obs.color":
                await request("SetInputSettings", new { inputName = sourceName, inputSettings = new { color = ObsColor(args["color"]) }, overlay = true });
                break;
            case "obs.media":
                await request("TriggerMediaInputAction", new { inputName = sourceName, mediaAction = "OBS_WEBSOCKET_MEDIA_INPUT_ACTION_" + action!.ToUpperInvariant() });
                break;
            case "obs.audio-track":
            {
                var tracks = new Dictionary<string, bool> { [args["track"]] = action == "on" };
                await request("SetInputAudioTracks", new { inputName = args["input"], inputAudioTracks = tracks });
                break;
            }
            case "obs.random-filter":
            case "obs.filters-off":
            {
                var list = await request("GetSourceFilterList", new { sourceName });
                var filters = list.TryGetProperty("filters", out var f) && f.ValueKind == JsonValueKind.Array
                    ? f.EnumerateArray().Select(x => (Name: Str(x, "filterName"), On: Bool(x, "filterEnabled"))).Where(x => x.Name.Length > 0).ToList() : [];
                if (filters.Count == 0) throw new StepException($"\"{sourceName}\" has no filters.");
                if (kind == "obs.filters-off")
                {
                    foreach (var x in filters.Where(x => x.On)) await request("SetSourceFilterEnabled", new { sourceName, filterName = x.Name, filterEnabled = false });
                    break;
                }
                var one = filters[Random.Shared.Next(filters.Count)];
                await request("SetSourceFilterEnabled", new { sourceName, filterName = one.Name, filterEnabled = action == "toggle" ? !one.On : action == "enable" });
                args["var:obsFilter"] = one.Name;
                break;
            }
            default: throw new StepException("Unknown OBS action.");
        }
    }

    static async Task<int> ItemId(Func<string, object, Task<JsonElement>> request, string sceneName, string sourceName) =>
        (await request("GetSceneItemId", new { sceneName, sourceName })).GetProperty("sceneItemId").GetInt32();

    /// <summary>Every source in a scene, or in a group when the name is a group (OBS asks for groups differently).</summary>
    static async Task<List<(int Id, string Name)>> Items(Func<string, object, Task<JsonElement>> request, string sceneName)
    {
        JsonElement list;
        try { list = await request("GetSceneItemList", new { sceneName }); }
        catch (StepException) { list = await request("GetGroupSceneItemList", new { sceneName }); }
        return list.TryGetProperty("sceneItems", out var items) && items.ValueKind == JsonValueKind.Array
            ? items.EnumerateArray().Select(i => (Id: i.GetProperty("sceneItemId").GetInt32(), Name: Str(i, "sourceName"))).ToList() : [];
    }

    /// <summary>#RRGGBB or #AARRGGBB as OBS stores colors: alpha, blue, green, red.</summary>
    internal static long ObsColor(string text)
    {
        var hex = text.Trim().TrimStart('#');
        if (hex.Length == 6) hex = "FF" + hex;
        if (hex.Length != 8 || !uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var argb))
            throw new StepException($"Set color source color: \"{text}\" is not a color. Use #RRGGBB, like #FF6A3D.");
        uint a = argb >> 24, r = (argb >> 16) & 0xFF, g = (argb >> 8) & 0xFF, b = argb & 0xFF;
        return (a << 24) | (b << 16) | (g << 8) | r;
    }

    static string Str(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind != JsonValueKind.Null
            ? v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.GetRawText() : "";
    static bool Bool(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;
    static double Num(JsonElement e, string key, double fallback) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.TryGetDouble(out var d) ? d : fallback;
}
