using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Net.WebSockets;
using System.Text.Json;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Obs;

/// <summary>
/// One Streamlabs Desktop connection. Same JSON-RPC either way: the named pipe "slobs" on this PC, or the
/// Remote Control WebSocket (SockJS raw endpoint /api/websocket) plus TcpServerService.auth(token) elsewhere.
/// </summary>
public sealed class StreamlabsSession(ConnectionProfile profile, string? token, AppListener listener, string pipe = "slobs")
{
    ConnectionProfile Profile { get; } = profile;
    string Secret { get; } = token ?? "";

    /// <summary>On this PC without a token, Cuetra uses the local pipe; otherwise Remote Control.</summary>
    public static bool UsesPipeFor(ConnectionProfile profile, string? token) => profile.IsThisPc && string.IsNullOrEmpty(token);
    bool UsesPipe => UsesPipeFor(Profile, Secret);
    public static string AddressOf(ConnectionProfile profile, string? token) => UsesPipeFor(profile, token) ? "This PC" : $"{profile.Host}:{profile.Port}";
    string Address => AddressOf(Profile, Secret);

    /// <summary>What went wrong, in Streamlabs Desktop's words where it gave some, plus what to do.</summary>
    public static string Describe(Exception ex, ConnectionProfile profile, string? token) => ex switch
    {
        StepException s when s.Message.Contains("Invalid token", StringComparison.OrdinalIgnoreCase) =>
            "Streamlabs Desktop says the token is wrong. Copy it again from Settings > Remote Control, then edit this connection.",
        StepException s => s.Message,
        TimeoutException when UsesPipeFor(profile, token) => "Cannot find Streamlabs Desktop. Open it on this PC.",
        _ when UsesPipeFor(profile, token) => $"Streamlabs Desktop stopped answering ({ex.GetType().Name}).",
        _ => $"Cannot reach Streamlabs Desktop at {profile.Host}:{profile.Port}. Check that it is open, Remote Control is on with remote connections allowed, and the firewall allows the port.",
    };

    Task Emit(string type, string? scene = null)
    {
        Dictionary<string, object?> data = new() { ["sd.id"] = Profile.Id, ["sd.name"] = Profile.Name, ["sd.host"] = Profile.Host };
        if (scene != null) data["sd.sceneName"] = scene;
        return listener.Emit(type, data);
    }

    /// <summary>JSON-RPC lines in and out, over the pipe or the WebSocket.</summary>
    interface ILines : IDisposable
    {
        Task<string?> ReadLineAsync(CancellationToken ct);
        Task WriteLineAsync(string line, CancellationToken ct);
    }

    sealed class PipeLines(NamedPipeClientStream pipe) : ILines
    {
        readonly StreamReader _reader = new(pipe);
        readonly StreamWriter _writer = new(pipe) { AutoFlush = true, NewLine = "\n" };
        public Task<string?> ReadLineAsync(CancellationToken ct) => _reader.ReadLineAsync(ct).AsTask();
        public Task WriteLineAsync(string line, CancellationToken ct) => _writer.WriteLineAsync(line.AsMemory(), ct);
        public void Dispose() { _reader.Dispose(); _writer.Dispose(); pipe.Dispose(); }
    }

    sealed class SocketLines(ClientWebSocket socket) : ILines
    {
        readonly Queue<string> _waiting = new();
        readonly byte[] _buffer = new byte[16384];
        public async Task<string?> ReadLineAsync(CancellationToken ct)
        {
            while (_waiting.Count == 0)
            {
                using var bytes = new MemoryStream();
                while (true)
                {
                    var part = await socket.ReceiveAsync(_buffer.AsMemory(), ct);
                    if (part.MessageType == WebSocketMessageType.Close) return null;
                    if (bytes.Length + part.Count > 16777216) throw new InvalidDataException("Streamlabs Desktop sent a message that is too large.");
                    bytes.Write(_buffer, 0, part.Count);
                    if (part.EndOfMessage) break;
                }
                foreach (var line in System.Text.Encoding.UTF8.GetString(bytes.ToArray()).Split('\n'))
                    if (line.Trim().Length > 0) _waiting.Enqueue(line);
            }
            return _waiting.Dequeue();
        }
        public Task WriteLineAsync(string line, CancellationToken ct) =>
            socket.SendAsync(System.Text.Encoding.UTF8.GetBytes(line + "\n").AsMemory(), WebSocketMessageType.Text, true, ct).AsTask();
        public void Dispose() => socket.Dispose();
    }

    async Task<ILines> OpenAsync(CancellationToken ct)
    {
        if (UsesPipe)
        {
            var stream = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
            try { await stream.ConnectAsync(3000, ct); }
            catch { stream.Dispose(); throw; }
            return new PipeLines(stream);
        }
        var socket = new ClientWebSocket();
        socket.Options.Proxy = null;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(8000);
            await socket.ConnectAsync(new UriBuilder("ws", Profile.Host, Profile.Port, "/api/websocket").Uri, limit.Token);
        }
        catch { socket.Dispose(); throw; }
        return new SocketLines(socket);
    }

    const string SceneSwitched = "ScenesService.sceneSwitched";
    const string StreamingChanged = "StreamingService.streamingStatusChange";
    const string RecordingChanged = "StreamingService.recordingStatusChange";

    /// <summary>Connect, then run until the connection ends (throws) or ct is cancelled.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        var ready = false;
        using var lines = await OpenAsync(ct);
        using var life = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var sending = new SemaphoreSlim(1);
        var pending = new ConcurrentDictionary<int, TaskCompletionSource<JsonElement>>();
        int serial = 0;

        async Task<JsonElement> Call(string resource, string method, CancellationToken token, params object[] args)
        {
            int id = Interlocked.Increment(ref serial);
            var reply = pending[id] = new(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                var line = JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method, @params = new { resource, args } });
                await sending.WaitAsync(token);
                try { await lines.WriteLineAsync(line, token); }
                finally { sending.Release(); }
                return await reply.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            }
            finally { pending.TryRemove(id, out _); }
        }

        // The reader loop must run before any call can be answered.
        var states = new Dictionary<string, string>();
        var events = System.Threading.Channels.Channel.CreateUnbounded<JsonElement>();
        var reading = Task.Run(async () => {
            try
            {
                while (true)
                {
                    var line = await lines.ReadLineAsync(life.Token) ?? throw new EndOfStreamException();
                    var message = JsonSerializer.Deserialize<JsonElement>(line);
                    if (message.TryGetProperty("id", out var number) && number.ValueKind == JsonValueKind.Number)
                    {
                        if (!pending.TryGetValue(number.GetInt32(), out var reply)) continue;
                        if (message.TryGetProperty("error", out var error))
                            reply.TrySetException(new StepException("Streamlabs Desktop refused: " +
                                (error.TryGetProperty("message", out var text) ? text.GetString() : error.GetRawText())));
                        else reply.TrySetResult(message.TryGetProperty("result", out var result) ? result : default);
                    }
                    else if (message.TryGetProperty("result", out var ev) && ev.ValueKind == JsonValueKind.Object &&
                        ev.TryGetProperty("_type", out var kind) && kind.GetString() == "EVENT")
                        await events.Writer.WriteAsync(ev, life.Token);
                }
            }
            finally { events.Writer.TryComplete(); }
        });

        try
        {
            using (var opening = CancellationTokenSource.CreateLinkedTokenSource(life.Token))
            {
                opening.CancelAfter(5000);
                if (!UsesPipe) await Call("TcpServerService", "auth", opening.Token, Secret);
                foreach (var subscription in new[] { SceneSwitched, StreamingChanged, RecordingChanged })
                {
                    var parts = subscription.Split('.');
                    var ack = await Call(parts[0], parts[1], opening.Token);
                    if (ack.ValueKind != JsonValueKind.Object || ack.GetProperty("_type").GetString() != "SUBSCRIPTION" ||
                        ack.GetProperty("resourceId").GetString() != subscription)
                        throw new InvalidDataException($"Streamlabs Desktop did not accept the {subscription} subscription.");
                }
                var model = await Call("StreamingService", "getModel", opening.Token);
                // Anything but offline counts as on, so stopping what was running at connect still fires Stopped.
                states["streaming"] = model.TryGetProperty("streamingStatus", out var s) && s.GetString() is not (null or "offline") ? "on" : "offline";
                states["recording"] = model.TryGetProperty("recordingStatus", out var r) && r.GetString() is not (null or "offline") ? "on" : "offline";
            }

            var gate = new SemaphoreSlim(1);
            listener.Streaming(states["streaming"] == "on" ? "Live" : "Off");
            listener.Recording(states["recording"] == "on" ? "Recording" : "Off");
            Func<string, Dictionary<string, string>, CancellationToken, Task> execute = async (kind, args, token) => {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(token, life.Token);
                await gate.WaitAsync(limit.Token);
                try { await Run(kind, args, (resource, method, a) => Call(resource, method, limit.Token, a)); }
                catch (StepException) { throw; }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
                { throw new StepException("Streamlabs Desktop did not answer in time. Check it is open, then check its state before trying again."); }
                catch (Exception)
                { throw new StepException("Streamlabs Desktop did not accept the request. Check the connection and the exact names."); }
                finally { gate.Release(); }
            };

            ready = true;
            listener.Ready(execute, Address);
            await Emit("connected");
            // The live panel waits its turn with steps, so its questions never land in the middle of a step's.
            Task LivePanel(JsonElement? scene) => Task.Run(async () =>
            {
                await gate.WaitAsync(life.Token);
                try { await ShowSceneAsync(scene, (r, m, a) => Call(r, m, life.Token, a)); }
                finally { gate.Release(); }
            });
            _ = LivePanel(null);
            await foreach (var ev in events.Reader.ReadAllAsync(life.Token))
            {
                var resourceId = ev.GetProperty("resourceId").GetString();
                var data = ev.TryGetProperty("data", out var d) ? d : default;
                if (resourceId == SceneSwitched && data.ValueKind == JsonValueKind.Object &&
                    data.TryGetProperty("name", out var name) && name.GetString() is string scene)
                {
                    await Emit("scene-changed", scene);
                    _ = LivePanel(data.Clone());
                }
                else if (resourceId is StreamingChanged or RecordingChanged && data.ValueKind == JsonValueKind.String)
                {
                    var output = resourceId == StreamingChanged ? "streaming" : "recording";
                    // "On" lasts from live (or recording) until offline, so a dropped stream that
                    // reconnects does not fire Streaming Started a second time.
                    var next = data.GetString()!;
                    var on = output == "streaming" ? "live" : "recording";
                    if (output == "streaming") listener.Streaming(next == "live" ? "Live" : next == "offline" ? "Off" : next);
                    else listener.Recording(next == "recording" ? "Recording" : next == "offline" ? "Off" : next);
                    if (next == on && states[output] != "on") { states[output] = "on"; await Emit(output + "-started"); }
                    else if (next == "offline" && states[output] == "on") { states[output] = "offline"; await Emit(output + "-stopped"); }
                }
            }
            await reading; // surfaces the reason the pipe closed
        }
        finally
        {
            if (ready) listener.Ended();
            life.Cancel();
            foreach (var reply in pending.Values) reply.TrySetCanceled();
            try { await reading; } catch (Exception) { }
            if (ready)
            {
                listener.Log($"Disconnected from {Profile.Name}.");
                await Emit("disconnected");
            }
        }
    }

    /// <summary>Live panel: the scene, its sources, every scene and the audio. Best effort, never holds up the connection.</summary>
    async Task ShowSceneAsync(JsonElement? scene, Func<string, string, object[], Task<JsonElement>> call)
    {
        try
        {
            var model = scene ?? await call("ScenesService", "activeScene", []);
            listener.Scene(model.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "");
            var id = model.GetProperty("id").GetString();
            var items = await call($"Scene[\"{id}\"]", "getItems", []);
            listener.Items(items.ValueKind == JsonValueKind.Array
                ? items.EnumerateArray().Select(i => i.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "").Where(x => x.Length > 0).ToList()
                : []);
            var scenes = await call("ScenesService", "getScenes", []);
            var sceneModels = scenes.ValueKind == JsonValueKind.Array ? scenes.EnumerateArray().ToList() : [];
            if (scenes.ValueKind == JsonValueKind.Array)
                listener.Scenes(sceneModels.Select(x => x.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "").Where(x => x.Length > 0).ToList());
            await ShowNestsAsync(sceneModels, call);
            var audio = await call("AudioService", "getSourcesForCurrentScene", []);
            if (audio.ValueKind == JsonValueKind.Array)
                listener.Audio(audio.EnumerateArray()
                    .Select(x => (Name: x.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "", Muted: x.TryGetProperty("muted", out var m) && m.ValueKind == JsonValueKind.True))
                    .Where(x => x.Name.Length > 0).ToList());
        }
        catch (Exception) { }
    }

    /// <summary>
    /// Streamlabs can tell nested scenes: a source whose type is scene, used inside another scene.
    /// If it cannot list sources, Live says so and the streamer groups scenes by hand.
    /// </summary>
    async Task ShowNestsAsync(List<JsonElement> scenes, Func<string, string, object[], Task<JsonElement>> call)
    {
        try
        {
            var sources = await call("SourcesService", "getSources", []);
            if (sources.ValueKind != JsonValueKind.Array)
            {
                listener.NestedScenes(new Dictionary<string, IReadOnlyList<string>>(), false);
                return;
            }
            var sceneSources = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var source in sources.EnumerateArray())
            {
                var type = source.TryGetProperty("type", out var t) ? t.GetString() : null;
                var sid = source.TryGetProperty("sourceId", out var id) ? id.GetString()
                    : source.TryGetProperty("id", out var id2) ? id2.GetString() : null;
                var name = source.TryGetProperty("name", out var nm) ? nm.GetString() : null;
                if (type == "scene" && sid is { Length: > 0 } && name is { Length: > 0 }) sceneSources[sid] = name;
            }
            var kids = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            foreach (var scene in scenes)
            {
                var parent = scene.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "";
                var sid = scene.TryGetProperty("id", out var id) ? id.GetString() : null;
                if (parent.Length == 0 || sid is null) continue;
                var items = await call($"Scene[\"{sid}\"]", "getItems", []);
                var nested = new List<string>();
                if (items.ValueKind == JsonValueKind.Array)
                    foreach (var item in items.EnumerateArray())
                    {
                        var sourceId = item.TryGetProperty("sourceId", out var src) ? src.GetString() : null;
                        if (sourceId is not null && sceneSources.TryGetValue(sourceId, out var child) && child != parent && !nested.Contains(child, StringComparer.Ordinal))
                            nested.Add(child);
                    }
                kids[parent] = nested;
            }
            listener.NestedScenes(kids, true);
        }
        catch (Exception)
        {
            listener.NestedScenes(new Dictionary<string, IReadOnlyList<string>>(), false);
        }
    }

    static async Task Run(string kind, Dictionary<string, string> args, Func<string, string, object[], Task<JsonElement>> call)
    {
        string action = args.GetValueOrDefault("action") ?? "";
        switch (kind)
        {
            case "slobs.mute":
            case "slobs.unmute":
            {
                var sources = await call("AudioService", "getSourcesForCurrentScene", []);
                var input = Named(sources, args["input"], "audio source in the current scene");
                await call(Id(input), "setMuted", [kind == "slobs.mute"]);
                break;
            }
            case "slobs.scene":
            {
                var scene = Named(await call("ScenesService", "getScenes", []), args["scene"], "scene");
                await call("ScenesService", "makeSceneActive", [Text(scene, "id")]);
                break;
            }
            case "slobs.source":
            {
                var item = await ItemInScene(args, call);
                bool visible = action switch
                {
                    "show" => true,
                    "hide" => false,
                    _ => !On(item),
                };
                await call(Id(item), "setVisibility", [visible]);
                break;
            }
            case "slobs.record":
            case "slobs.stream":
            {
                bool stream = kind == "slobs.stream";
                if (action != "toggle")
                {
                    var model = await call("StreamingService", "getModel", []);
                    var state = model.GetProperty(stream ? "streamingStatus" : "recordingStatus").GetString();
                    var on = stream ? "live" : "recording";
                    if (state != on && state != "offline")
                        throw new StepException($"Streamlabs Desktop is busy {(stream ? "streaming" : "recording")} ({state}). Wait a moment and try again.");
                    if ((action == "start") == (state == on)) return; // already where the recipe wants it
                }
                await call("StreamingService", stream ? "toggleStreaming" : "toggleRecording", []);
                break;
            }
            case "slobs.get-scene":
            {
                var current = await call("ScenesService", "activeScene", []);
                var name = Text(current, "name");
                if (name.Length == 0) throw new StepException("Streamlabs Desktop did not say which scene is live. Check it is open and try again.");
                args["var:sdScene"] = name;
                break;
            }
            case "slobs.filter":
            {
                var item = await ItemInScene(args, call);
                var sourceId = SourceIdOf(item, args["source"]);
                var filter = Named(await call("SourceFiltersService", "getFilters", [sourceId]), args["filter"], $"filter on {args["source"]}");
                await SetFilter(call, sourceId, filter, action);
                break;
            }
            case "slobs.scene-filter":
            {
                var scene = Named(await call("ScenesService", "getScenes", []), args["scene"], "scene");
                var sourceId = Text(scene, "id");
                var filter = Named(await call("SourceFiltersService", "getFilters", [sourceId]), args["filter"], $"filter on the scene {args["scene"]}");
                await SetFilter(call, sourceId, filter, action);
                break;
            }
            case "slobs.random-filter":
            {
                string sourceId, label;
                if (args.GetValueOrDefault("source") is { Length: > 0 } source)
                {
                    sourceId = SourceIdOf(await ItemInScene(args, call), source);
                    label = source;
                }
                else
                {
                    var scene = Named(await call("ScenesService", "getScenes", []), args["scene"], "scene");
                    sourceId = Text(scene, "id");
                    label = args["scene"];
                }
                var filters = ArrayOf(await call("SourceFiltersService", "getFilters", [sourceId]));
                if (filters.Count == 0) throw new StepException($"Streamlabs Desktop has no filters on \"{label}\".");
                var pick = filters[Random.Shared.Next(filters.Count)];
                await SetFilter(call, sourceId, pick, action);
                args["var:sdFilter"] = Text(pick, "name");
                break;
            }
            case "slobs.filters-off":
            {
                var item = await ItemInScene(args, call);
                var sourceId = SourceIdOf(item, args["source"]);
                var filters = ArrayOf(await call("SourceFiltersService", "getFilters", [sourceId]));
                if (filters.Count == 0) throw new StepException($"Streamlabs Desktop has no filters on \"{args["source"]}\".");
                foreach (var filter in filters)
                    await SetFilter(call, sourceId, filter, "disable");
                break;
            }
            case "slobs.hide-group":
            case "slobs.random-source":
            {
                var scene = Named(await call("ScenesService", "getScenes", []), args["scene"], "scene");
                var folder = Named(await call(SceneResource(scene), "getFolders", []), args["group"], $"group in the scene {args["scene"]}");
                var items = ArrayOf(await call(Id(folder), "getNestedItems", []));
                var what = kind == "slobs.hide-group" ? "hide" : "pick from";
                if (items.Count == 0) throw new StepException($"Streamlabs Desktop group \"{args["group"]}\" has no sources to {what}.");
                var pick = kind == "slobs.random-source" ? items[Random.Shared.Next(items.Count)] : default;
                foreach (var item in items)
                    await call(Id(item), "setVisibility", [kind == "slobs.random-source" && Id(item) == Id(pick)]);
                if (kind == "slobs.random-source") args["var:sdSource"] = Text(pick, "name");
                break;
            }
            case "slobs.flip":
            {
                var item = await ItemInScene(args, call);
                var resource = Id(item);
                if (action is "horizontal" or "both") await call(resource, "flipX", []);
                if (action is "vertical" or "both") await call(resource, "flipY", []);
                break;
            }
            case "slobs.rotate":
            {
                if (!double.TryParse(args["degrees"], System.Globalization.CultureInfo.InvariantCulture, out var degrees) || degrees is < -360 or > 360)
                    throw new StepException("Rotate source: choose -360 to 360 degrees.");
                var item = await ItemInScene(args, call);
                if (string.Equals(args.GetValueOrDefault("additive"), "true", StringComparison.OrdinalIgnoreCase))
                    await call(Id(item), "rotate", [degrees]);
                else
                    await call(Id(item), "setTransform", [new { rotation = degrees }]);
                break;
            }
            case "slobs.browser-url":
            {
                if (!Uri.TryCreate(args["url"], UriKind.Absolute, out _))
                    throw new StepException($"Set browser source URL: \"{args["url"]}\" is not a full web address.");
                var item = await ItemInScene(args, call);
                await call(SourceResource(item, args["source"]), "updateSettings", [new { url = args["url"] }]);
                break;
            }
            case "slobs.text":
            {
                var item = await ItemInScene(args, call);
                await call(SourceResource(item, args["source"]), "updateSettings", [new { text = args.GetValueOrDefault("text") ?? "" }]);
                break;
            }
            default: throw new StepException($"Streamlabs Desktop cannot run {kind}.");
        }
    }

    static async Task<JsonElement> ItemInScene(Dictionary<string, string> args, Func<string, string, object[], Task<JsonElement>> call)
    {
        var scene = Named(await call("ScenesService", "getScenes", []), args["scene"], "scene");
        return Named(await call(SceneResource(scene), "getItems", []), args["source"], $"source in the scene {args["scene"]}");
    }

    static async Task SetFilter(Func<string, string, object[], Task<JsonElement>> call, string sourceId, JsonElement filter, string action)
    {
        bool visible = action switch { "enable" => true, "disable" => false, _ => !On(filter) };
        await call("SourceFiltersService", "setVisibility", [sourceId, Text(filter, "name"), visible]);
    }

    static JsonElement Named(JsonElement list, string name, string what)
    {
        if (list.ValueKind == JsonValueKind.Array)
            foreach (var entry in list.EnumerateArray())
                if (entry.TryGetProperty("name", out var n) && n.GetString() == name) return entry;
        throw new StepException($"Streamlabs Desktop has no {what} named \"{name}\". Names must match exactly.");
    }

    static List<JsonElement> ArrayOf(JsonElement list) =>
        list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().ToList() : [];

    static string Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";

    static bool On(JsonElement e) =>
        e.TryGetProperty("visible", out var v) && v.ValueKind == JsonValueKind.True;

    static string Id(JsonElement helper)
    {
        var id = Text(helper, "resourceId");
        if (id.Length > 0) return id;
        throw new StepException("Streamlabs Desktop did not give a resource id. Check the exact names and try again.");
    }

    static string SceneResource(JsonElement scene)
    {
        var id = Text(scene, "resourceId");
        return id.Length > 0 ? id : $"Scene[\"{Text(scene, "id")}\"]";
    }

    static string SourceIdOf(JsonElement item, string name)
    {
        var id = Text(item, "sourceId");
        if (id.Length > 0) return id;
        throw new StepException($"Streamlabs Desktop did not give a source id for \"{name}\". Check the exact names and try again.");
    }

    static string SourceResource(JsonElement item, string name) => $"Source[\"{SourceIdOf(item, name)}\"]";
}
