using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Obs;

/// <summary>One Meld Studio connection over its Qt WebChannel (see Meld's WebChannelAPI.md).</summary>
public sealed class MeldSession(ConnectionProfile profile, AppListener listener)
{
    ConnectionProfile Profile { get; } = profile;

    /// <summary>What went wrong, plus what to do.</summary>
    public static string Describe(Exception ex, ConnectionProfile profile) => profile.IsThisPc
        ? "Cannot reach Meld Studio. Open it on this PC."
        : $"Cannot reach Meld Studio at {profile.Host}. Check that it is open, Allow remote connections is on (File > Preferences > Advanced), and the firewall allows port {profile.Port}.";

    Task Emit(string type, Dictionary<string, object?>? extra = null)
    {
        var data = new Dictionary<string, object?>() { ["meldStudio.id"] = Profile.Id, ["meldStudio.name"] = Profile.Name, ["meldStudio.host"] = Profile.Host };
        if (extra != null) foreach (var (k, v) in extra) data[k] = v;
        return listener.Emit(type, data);
    }

    /// <summary>Live panel: the current scene and its layers.</summary>
    void ShowScene(JsonElement session)
    {
        listener.Scene(CurrentScene(session) ?? "");
        listener.Scenes(Items(session).Where(i => Is(i.Item, "scene")).Select(i => Text(i.Item, "name") ?? "").Where(n => n.Length > 0).ToList());
        var nests = MeldNests(session);
        listener.NestedScenes(nests, nests.Values.Any(v => v.Count > 0));
        // Global tracks only: the ones in Meld's mixer, not the audio inside each layer.
        listener.Audio(Items(session).Where(i => Is(i.Item, "track") && !i.Item.TryGetProperty("parent", out _))
            .Select(i => (Name: Text(i.Item, "name") ?? "", Muted: Flag(i.Item, "muted"))).Where(a => a.Name.Length > 0).ToList());
        var sceneId = Items(session).Where(i => Is(i.Item, "scene") && Flag(i.Item, "current")).Select(i => i.Id).FirstOrDefault();
        listener.Items(sceneId == null ? [] : Items(session)
            .Where(i => Is(i.Item, "layer") && Text(i.Item, "parent") == sceneId)
            .Select(i => Text(i.Item, "name") ?? "").Where(n => n.Length > 0).ToList());
    }

    /// <summary>The name of the scene Meld Studio is showing, from session.items (see Meld's WebChannelAPI.md).</summary>
    static string? CurrentScene(JsonElement session)
    {
        foreach (var (_, item) in Items(session))
            if (Is(item, "scene") && item.TryGetProperty("current", out var c) && c.ValueKind == JsonValueKind.True)
                return item.TryGetProperty("name", out var n) ? n.GetString() : null;
        return null;
    }
    static IEnumerable<(string Id, JsonElement Item)> Items(JsonElement session) =>
        session.ValueKind == JsonValueKind.Object && session.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Object
            ? items.EnumerateObject().Select(p => (p.Name, p.Value)) : [];
    static bool Is(JsonElement item, string type) => item.ValueKind == JsonValueKind.Object &&
        item.TryGetProperty("type", out var t) && t.GetString() == type;
    static string? Text(JsonElement item, string key) => item.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static bool Flag(JsonElement item, string key) => item.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;

    static bool IsLayerScene(JsonElement item) =>
        item.TryGetProperty("kind", out var k) && k.GetString() is "scene" or "Scene"
        || item.TryGetProperty("layerType", out var t) && t.GetString() is "scene" or "Scene";

    /// <summary>
    /// Meld's published session lists scenes and layers. A nested scene is a layer that names another
    /// scene. When no layer says that, Meld has not reported nesting.
    /// </summary>
    static IReadOnlyDictionary<string, IReadOnlyList<string>> MeldNests(JsonElement session)
    {
        var scenes = Items(session).Where(i => Is(i.Item, "scene")).ToDictionary(i => i.Id, i => Text(i.Item, "name") ?? "", StringComparer.Ordinal);
        var kids = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var name in scenes.Values.Where(n => n.Length > 0)) kids[name] = [];
        foreach (var (_, item) in Items(session))
        {
            if (!Is(item, "layer")) continue;
            var parentId = Text(item, "parent");
            if (parentId is null || !scenes.TryGetValue(parentId, out var parent) || parent.Length == 0) continue;
            string? child = null;
            if (Text(item, "scene") is { Length: > 0 } named) child = named;
            else if (Text(item, "sceneId") is { Length: > 0 } sid && scenes.TryGetValue(sid, out var byId)) child = byId;
            else if (IsLayerScene(item) && Text(item, "name") is { Length: > 0 } layerName && scenes.Values.Contains(layerName)) child = layerName;
            if (child is { Length: > 0 } && child != parent && !kids[parent].Contains(child, StringComparer.Ordinal))
                kids[parent].Add(child);
        }
        return kids.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)p.Value, StringComparer.Ordinal);
    }
    static string Find(JsonElement session, string type, string name, string? parent, string what)
    {
        foreach (var (id, item) in Items(session))
            if (Is(item, type) && Text(item, "name") == name && (parent == null || Text(item, "parent") == parent)) return id;
        throw new StepException($"Meld Studio has no {what} named \"{name}\". Names must match exactly.");
    }

    /// <summary>Connect, then run until the connection ends (throws) or ct is cancelled.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        using var ws = new ClientWebSocket();
        ws.Options.Proxy = null;
        using var life = CancellationTokenSource.CreateLinkedTokenSource(ct);
        life.CancelAfter(10000);
        var gate = new SemaphoreSlim(1);
        async Task Send(object packet, CancellationToken token)
        {
            await gate.WaitAsync(token);
            try { await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(packet).AsMemory(), WebSocketMessageType.Text, true, token); }
            finally { gate.Release(); }
        }
        var buffer = new byte[16384];
        async Task<JsonElement> Read()
        {
            using var bytes = new MemoryStream();
            while (bytes.Length < 16777216)
            {
                var part = await ws.ReceiveAsync(buffer.AsMemory(), life.Token);
                if (part.MessageType != WebSocketMessageType.Text) throw new IOException("Meld Studio closed the connection.");
                bytes.Write(buffer, 0, part.Count);
                if (part.EndOfMessage) return JsonSerializer.Deserialize<JsonElement>(bytes.ToArray());
            }
            throw new IOException("Meld Studio message too large.");
        }
        await ws.ConnectAsync(new UriBuilder("ws", Profile.Host, Profile.Port).Uri, life.Token);
        // Qt WebChannel: 3 init, 10 response, 2 property update, 4 idle, 6 invoke method.
        await Send(new { type = 3, id = 1 }, life.Token);
        var init = await Read();
        if (init.GetProperty("type").GetInt32() != 10 || init.GetProperty("id").GetInt32() != 1) throw new IOException("Expected Meld WebChannel.");

        var meld = init.GetProperty("data").GetProperty("meld");
        // Each property is [index, name, [signal], value]; each method is ["name(args)", index].
        var props = meld.GetProperty("properties").EnumerateArray().ToDictionary(x => x[0].ToString(), x => (Name: x[1].GetString()!, Value: x[3].Clone()));
        var methods = new Dictionary<string, int>();
        foreach (var m in meld.GetProperty("methods").EnumerateArray())
            methods.TryAdd(m[0].GetString()!.Split('(')[0], m[1].GetInt32());
        var values = props.ToDictionary(p => p.Value.Name, p => p.Value.Value);
        // Swapped as a whole box so a step on another thread never reads a half-updated session.
        var session = new StrongBox<JsonElement>(values.GetValueOrDefault("session"));
        var streamingNow = new StrongBox<bool>(values.GetValueOrDefault("isStreaming").ValueKind == JsonValueKind.True);
        var recordingNow = new StrongBox<bool>(values.GetValueOrDefault("isRecording").ValueKind == JsonValueKind.True);
        string? scene = CurrentScene(session.Value);
        await Send(new { type = 4 }, life.Token);
        life.CancelAfter(Timeout.Infinite);
        var pending = new System.Collections.Concurrent.ConcurrentDictionary<int,TaskCompletionSource<bool>>();
        int serial = 1;
        async Task Invoke(string name, object[] args, CancellationToken token)
        {
            if (!methods.TryGetValue(name, out var method))
                throw new StepException($"This version of Meld Studio does not offer {name}. Update Meld Studio and try again.");
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token, life.Token);
            limit.CancelAfter(5000);
            int id = Interlocked.Increment(ref serial);
            var reply = pending[id] = new(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                await Send(new { type = 6, @object = "meld", method, args, id }, limit.Token);
                await reply.Task.WaitAsync(limit.Token);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            { throw new StepException("Meld Studio did not confirm the command. Check its state before retrying."); }
            finally { pending.TryRemove(id, out _); }
        }
        Func<string, Dictionary<string, string>, CancellationToken, Task> execute = async (kind, args, token) =>
        {
            var now = Volatile.Read(ref session).Value;
            var action = args.GetValueOrDefault("action") ?? "toggle";
            switch (kind)
            {
                case "meld.record": await Invoke("toggleRecord", [], token); break;
                case "meld.stream": await Invoke("toggleStream", [], token); break;
                case "meld.scene":
                    await Invoke("showScene", [Find(now, "scene", args["scene"], null, "scene")], token);
                    break;
                case "meld.layer":
                {
                    var sceneId = Find(now, "scene", args["scene"], null, "scene");
                    var layerId = Find(now, "layer", args["layer"], sceneId, $"layer in the scene {args["scene"]}");
                    var visible = Flag(now.GetProperty("items").GetProperty(layerId), "visible");
                    if (action == "toggle" || (action == "show") != visible) await Invoke("toggleLayer", [sceneId, layerId], token);
                    break;
                }
                case "meld.mute":
                {
                    // Global tracks first, then the audio of a layer with that name.
                    var tracks = Items(now).Where(t => Is(t.Item, "track") && Text(t.Item, "name") == args["track"])
                        .OrderBy(t => t.Item.TryGetProperty("parent", out _)).ToList();
                    if (tracks.Count == 0) throw new StepException($"Meld Studio has no audio track named \"{args["track"]}\". Names must match exactly.");
                    var (trackId, track) = tracks[0];
                    if (action == "toggle" || (action == "mute") != Flag(track, "muted")) await Invoke("toggleMute", [trackId], token);
                    break;
                }
                case "meld.get-scene":
                {
                    var name = CurrentScene(now);
                    if (string.IsNullOrEmpty(name)) throw new StepException("Meld Studio did not say which scene is showing. Check it is open and try again.");
                    args["var:currentScene"] = name;
                    break;
                }
                case "meld.status":
                    args["var:meldStudio.isConnected"] = "true";
                    args["var:meldStudio.isRecording"] = recordingNow.Value ? "true" : "false";
                    args["var:meldStudio.isStreaming"] = streamingNow.Value ? "true" : "false";
                    break;
                case "meld.clip":
                {
                    if (args.TryGetValue("seconds", out var secondsText))
                    {
                        if (!int.TryParse(secondsText, out var seconds) || seconds is < 0 or > 90)
                            throw new StepException($"Record clip: Seconds must be from 0 to 90, not \"{secondsText}\".");
                        if (seconds == 0) await Invoke("sendCommand", ["meld.recordClip"], token);
                        else await Invoke("sendCommandWithArgs", ["meld.recordClip", new object[] { seconds }], token);
                    }
                    else await Invoke("sendCommand", ["meld.recordClip"], token);
                    break;
                }
                case "meld.screenshot":
                    await Invoke("sendCommand", ["meld.screenshot"], token);
                    break;
                case "meld.screenshot-vertical":
                    await Invoke("sendCommand", ["meld.screenshot.vertical"], token);
                    break;
                case "meld.effect":
                {
                    var sceneId = Find(now, "scene", args["scene"], null, "scene");
                    var layerId = Find(now, "layer", args["layer"], sceneId, $"layer in the scene {args["scene"]}");
                    var effectId = Find(now, "effect", args["effect"], layerId, $"effect on the layer {args["layer"]}");
                    var enabled = Flag(now.GetProperty("items").GetProperty(effectId), "enabled");
                    if (action == "toggle" || (action == "enable") != enabled) await Invoke("toggleEffect", [sceneId, layerId, effectId], token);
                    break;
                }
                case "meld.browser-url":
                {
                    var url = args["url"];
                    if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        throw new StepException($"Set browser layer URL: URL must start with http:// or https://, not \"{url}\".");
                    var sceneId = Find(now, "scene", args["scene"], null, "scene");
                    var layerId = Find(now, "layer", args["layer"], sceneId, $"layer in the scene {args["scene"]}");
                    if (!now.GetProperty("items").GetProperty(layerId).TryGetProperty("url", out _))
                        throw new StepException($"Meld Studio layer \"{args["layer"]}\" is not a browser layer.");
                    await Invoke("setProperty", [layerId, "url", url], token);
                    break;
                }
                case "meld.media":
                {
                    var sceneId = Find(now, "scene", args["scene"], null, "scene");
                    var layerId = Find(now, "layer", args["layer"], sceneId, $"layer in the scene {args["scene"]}");
                    if (!now.GetProperty("items").GetProperty(layerId).TryGetProperty("mediaSource", out _))
                        throw new StepException($"Meld Studio layer \"{args["layer"]}\" is not a media layer.");
                    await Invoke("setProperty", [layerId, "mediaSource", args["source"]], token);
                    break;
                }
                case "meld.layer-mute":
                {
                    var sceneId = Find(now, "scene", args["scene"], null, "scene");
                    var layerId = Find(now, "layer", args["layer"], sceneId, $"layer in the scene {args["scene"]}");
                    var tracks = Items(now).Where(t => Is(t.Item, "track") && Text(t.Item, "parent") == layerId).ToList();
                    if (tracks.Count == 0) throw new StepException($"Meld Studio layer \"{args["layer"]}\" has no audio to mute.");
                    var (trackId, track) = tracks[0];
                    if (action == "toggle" || (action == "mute") != Flag(track, "muted")) await Invoke("toggleMute", [trackId], token);
                    break;
                }
                default: throw new StepException($"Meld Studio cannot run {kind}.");
            }
        };
        listener.Streaming(streamingNow.Value ? "Live" : "Off");
        listener.Recording(recordingNow.Value ? "Recording" : "Off");
        ShowScene(session.Value);
        listener.Ready(execute, Profile.IsThisPc ? $"This PC, port {Profile.Port}" : $"{Profile.Host}:{Profile.Port}");
        try
        {
            await Emit("connected");
            while (true)
            {
                var packet = await Read();
                var type = packet.GetProperty("type").GetInt32();
                if (type == 10 && packet.TryGetProperty("id", out var replyId) && pending.TryGetValue(replyId.GetInt32(), out var ack)) ack.TrySetResult(true);
                if (type != 2) continue;
                foreach (var update in packet.GetProperty("data").EnumerateArray())
                {
                    if (update.GetProperty("object").GetString() != "meld" || !update.TryGetProperty("properties", out var changed)) continue;
                    foreach (var field in changed.EnumerateObject())
                    {
                        if (!props.TryGetValue(field.Name, out var prop)) continue;
                        var value = field.Value.Clone();
                        var before = values[prop.Name];
                        values[prop.Name] = value;
                        if (before.ValueKind != JsonValueKind.Undefined && before.GetRawText() == value.GetRawText()) continue;
                        // Meld Studio Event: every change Cuetra sees, named by the property that changed.
                        await Emit("event", new() { ["meld.event"] = prop.Name, ["meld.value"] = value.GetRawText() });
                        if (prop.Name == "isStreaming")
                        {
                            streamingNow.Value = value.ValueKind == JsonValueKind.True;
                            listener.Streaming(streamingNow.Value ? "Live" : "Off");
                        }
                        if (prop.Name == "isRecording")
                        {
                            recordingNow.Value = value.ValueKind == JsonValueKind.True;
                            listener.Recording(recordingNow.Value ? "Recording" : "Off");
                        }
                        if (prop.Name is "isRecording" or "isStreaming" && value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                            await Emit((prop.Name == "isRecording" ? "recording" : "streaming") + (value.GetBoolean() ? "-started" : "-stopped"));
                        if (prop.Name == "session")
                        {
                            Volatile.Write(ref session, new StrongBox<JsonElement>(value));
                            ShowScene(value);
                            var next = CurrentScene(value);
                            if (next != null && next != scene)
                                await Emit("scene-changed", new() { ["meldStudio.sceneName"] = next, ["meldStudio.oldSceneName"] = scene ?? "" });
                            scene = next ?? scene;
                        }
                    }
                }
                await Send(new { type = 4 }, life.Token);
            }
        }
        finally
        {
            listener.Ended();
            life.Cancel();
            listener.Log($"Disconnected from {Profile.Name}.");
            await Emit("disconnected");
        }
    }
}
