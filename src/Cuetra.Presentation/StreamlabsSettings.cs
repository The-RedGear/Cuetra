using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Net.WebSockets;
using System.Text.Json;
using Cuetra.Core.Hosting;
using Cuetra.Core.Storage;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>Connections > Streamlabs Desktop: on this PC through its pipe, or on any PC through Remote Control.</summary>
public sealed class StreamlabsSettings(ShowHost host, string pipe = "slobs") : ConnectionsPage(host, "slobs.json", host.Streamlabs, "Streamlabs Desktop")
{
    public override string Subtitle => "Switch scenes, show and hide sources, mute audio and start or stop recording and streaming from recipes, and react when they change in Streamlabs Desktop. On this PC or another one.";
    protected override string LogSource => "slobs";
    public override int DefaultPort => 59650;
    public override string? SecretLabel => "Token";
    public override string SecretHint => "Only for Remote Control: Streamlabs Desktop > Settings > Remote Control, click the QR code area and copy the API token. Leave empty for Streamlabs on this PC.";
    public override string HostHint => "127.0.0.1 with no token connects straight to Streamlabs on this PC. For another PC, enter its address and the Remote Control token.";
    public override string EmptyText => "No Streamlabs Desktop connection yet. Add one to control Streamlabs from recipes and react to what happens in it.";
    public override string HelpText =>
        "On this PC: keep the address 127.0.0.1 and leave the token empty. Nothing to set up in Streamlabs. " +
        "On another PC: in Streamlabs Desktop open Settings > Remote Control, turn it on, allow remote connections, and copy the port (usually 59650) and API token here. Allow the port in that PC's firewall.";

    protected override AppLink CreateLink(ConnectionProfile profile, string? secret, bool quiet) => new StreamlabsLink(Host, profile, secret, quiet, pipe);

    /// <summary>Before named connections: slobs.json was true or false, for Streamlabs on this PC.</summary>
    protected override (ConnectionProfile Profile, string? OldSecretName)? Migrate(JsonElement old) =>
        old.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? (new ConnectionProfile { Name = "Streamlabs Desktop", Port = DefaultPort, AutoConnect = old.ValueKind == JsonValueKind.True }, null)
            : null;
}

/// <summary>
/// One Streamlabs Desktop connection. Same JSON-RPC either way: the named pipe "slobs" on this PC, or the
/// Remote Control WebSocket (SockJS raw endpoint /api/websocket) plus TcpServerService.auth(token) elsewhere.
/// </summary>
internal sealed class StreamlabsLink(ShowHost host, ConnectionProfile profile, string? token, bool quiet, string pipe) : AppLink(host, profile, token, quiet)
{
    protected override string LogSource => "slobs";
    public override string ItemsLabel => "Sources in this scene";
    protected override string StepPrefix => "slobs";
    /// <summary>Streamlabs has mute and unmute, not toggle, and sends no event when audio changes, so the list is updated here.</summary>
    public override async Task ToggleMuteAsync(AudioSource source)
    {
        await RunAsync(source.Muted ? "slobs.unmute" : "slobs.mute", new() { ["input"] = source.Name });
        Audio = Audio.Select(a => a.Name == source.Name ? a with { Muted = !source.Muted } : a).ToList();
    }
    bool UsesPipe => Profile.IsThisPc && string.IsNullOrEmpty(Secret);
    public override string Address => UsesPipe ? "This PC" : $"{Profile.Host}:{Profile.Port}";

    protected override string Describe(Exception ex) => ex switch
    {
        StepException s when s.Message.Contains("Invalid token", StringComparison.OrdinalIgnoreCase) =>
            "Streamlabs Desktop says the token is wrong. Copy it again from Settings > Remote Control, then edit this connection.",
        StepException s => s.Message,
        TimeoutException when UsesPipe => "Cannot find Streamlabs Desktop. Open it on this PC.",
        _ when UsesPipe => $"Streamlabs Desktop stopped answering ({ex.GetType().Name}).",
        _ => $"Cannot reach Streamlabs Desktop at {Profile.Host}:{Profile.Port}. Check that it is open, Remote Control is on with remote connections allowed, and the firewall allows the port.",
    };

    Task Emit(string type, string? scene = null)
    {
        Dictionary<string, object?> data = new() { ["sd.id"] = Profile.Id, ["sd.name"] = Profile.Name, ["sd.host"] = Profile.Host };
        if (scene != null) data["sd.sceneName"] = scene;
        return Emit("slobs", type, data);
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

    protected override async Task SessionAsync(CancellationToken ct)
    {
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
            Streaming = states["streaming"] == "on" ? "Live" : "Off";
            Recording = states["recording"] == "on" ? "Recording" : "Off";
            Execute = async (kind, args, token) => {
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

            Connected(Address);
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
                    if (output == "streaming") Streaming = next == "live" ? "Live" : next == "offline" ? "Off" : next;
                    else Recording = next == "recording" ? "Recording" : next == "offline" ? "Off" : next;
                    if (next == on && states[output] != "on") { states[output] = "on"; await Emit(output + "-started"); }
                    else if (next == "offline" && states[output] == "on") { states[output] = "offline"; await Emit(output + "-stopped"); }
                }
            }
            await reading; // surfaces the reason the pipe closed
        }
        finally
        {
            Execute = null;
            life.Cancel();
            foreach (var reply in pending.Values) reply.TrySetCanceled();
            try { await reading; } catch (Exception) { }
            if (Connection.Phase == ConnectionPhase.Connected)
            {
                Log($"Disconnected from {Name}.");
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
            Scene = model.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            var id = model.GetProperty("id").GetString();
            var items = await call($"Scene[\"{id}\"]", "getItems", []);
            Items = items.ValueKind == JsonValueKind.Array
                ? items.EnumerateArray().Select(i => i.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "").Where(x => x.Length > 0).ToList()
                : [];
            var scenes = await call("ScenesService", "getScenes", []);
            if (scenes.ValueKind == JsonValueKind.Array)
                Scenes = scenes.EnumerateArray().Select(x => x.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "").Where(x => x.Length > 0).ToList();
            var audio = await call("AudioService", "getSourcesForCurrentScene", []);
            if (audio.ValueKind == JsonValueKind.Array)
                Audio = audio.EnumerateArray()
                    .Select(x => new AudioSource(x.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "", x.TryGetProperty("muted", out var m) && m.ValueKind == JsonValueKind.True))
                    .Where(x => x.Name.Length > 0).ToList();
        }
        catch (Exception) { }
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
                await call(input.GetProperty("resourceId").GetString()!, "setMuted", [kind == "slobs.mute"]);
                break;
            }
            case "slobs.scene":
            {
                var scene = Named(await call("ScenesService", "getScenes", []), args["scene"], "scene");
                await call("ScenesService", "makeSceneActive", [scene.GetProperty("id").GetString()!]);
                break;
            }
            case "slobs.source":
            {
                var scene = Named(await call("ScenesService", "getScenes", []), args["scene"], "scene");
                var sceneResource = scene.TryGetProperty("resourceId", out var res) && res.GetString() is { Length: > 0 } given
                    ? given : $"Scene[\"{scene.GetProperty("id").GetString()}\"]";
                var item = Named(await call(sceneResource, "getItems", []), args["source"], $"source in the scene {args["scene"]}");
                bool visible = action switch
                {
                    "show" => true,
                    "hide" => false,
                    _ => !(item.TryGetProperty("visible", out var v) && v.GetBoolean()),
                };
                await call(item.GetProperty("resourceId").GetString()!, "setVisibility", [visible]);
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
            default: throw new StepException($"Streamlabs Desktop cannot run {kind}.");
        }
    }

    static JsonElement Named(JsonElement list, string name, string what)
    {
        if (list.ValueKind == JsonValueKind.Array)
            foreach (var entry in list.EnumerateArray())
                if (entry.TryGetProperty("name", out var n) && n.GetString() == name) return entry;
        throw new StepException($"Streamlabs Desktop has no {what} named \"{name}\". Names must match exactly.");
    }
}
