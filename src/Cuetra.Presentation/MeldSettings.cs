using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;

namespace Cuetra.Presentation;

/// <summary>Connections > Meld Studio: on this PC, or another PC with remote connections allowed.</summary>
public sealed class MeldSettings(ShowHost host, int port = 13376) : ConnectionsPage(host, "meld.json", host.Meld, "Meld Studio")
{
    public override string Subtitle => "Switch scenes, show and hide layers, mute tracks and toggle recording and streaming from recipes, and react when they change in Meld Studio. On this PC or another one.";
    protected override string LogSource => "meld";
    public override int DefaultPort => port;
    public override string? SecretLabel => null;
    public override string SecretHint => "";
    public override string HostHint => "127.0.0.1 is this PC. For Meld Studio on another PC, enter that PC's local address, like 192.168.1.20.";
    public override string EmptyText => "No Meld Studio connection yet. Add one to control Meld Studio from recipes and react to what happens in it.";
    public override string HelpText =>
        "Meld Studio listens on port 13376 and needs no password. On this PC there is nothing to set up. " +
        "On another PC: in Meld Studio open File > Preferences > Advanced, turn on Allow remote connections, and allow port 13376 in that PC's firewall.";

    protected override AppLink CreateLink(ConnectionProfile profile, string? secret, bool quiet) => new MeldLink(Host, profile, quiet);

    /// <summary>Before named connections: meld.json was true or false, for Meld on this PC.</summary>
    protected override (ConnectionProfile Profile, string? OldSecretName)? Migrate(JsonElement old) =>
        old.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? (new ConnectionProfile { Name = "Meld Studio", Port = DefaultPort, AutoConnect = old.ValueKind == JsonValueKind.True }, null)
            : null;
}

/// <summary>One Meld Studio connection over its Qt WebChannel (see Meld's WebChannelAPI.md).</summary>
internal sealed class MeldLink(ShowHost host, ConnectionProfile profile, bool quiet) : AppLink(host, profile, null, quiet)
{
    protected override string LogSource => "meld";
    public override string ItemsLabel => "Layers in this scene";
    protected override string StepPrefix => "meld";
    protected override Dictionary<string, string> OutputToggle() => new();
    public override Task ToggleMuteAsync(AudioSource source) =>
        RunAsync("meld.mute", new() { ["track"] = source.Name, ["action"] = "toggle" });
    protected override string Describe(Exception ex) => Profile.IsThisPc
        ? "Cannot reach Meld Studio. Open it on this PC."
        : $"Cannot reach Meld Studio at {Profile.Host}. Check that it is open, Allow remote connections is on (File > Preferences > Advanced), and the firewall allows port {Profile.Port}.";

    Task Emit(string type, Dictionary<string, object?>? extra = null)
    {
        var data = new Dictionary<string, object?>() { ["meldStudio.id"] = Profile.Id, ["meldStudio.name"] = Profile.Name, ["meldStudio.host"] = Profile.Host };
        if (extra != null) foreach (var (k, v) in extra) data[k] = v;
        return Emit("meld", type, data);
    }

    /// <summary>Live panel: the current scene and its layers.</summary>
    void ShowScene(JsonElement session)
    {
        Scene = CurrentScene(session) ?? "";
        Scenes = Items(session).Where(i => Is(i.Item, "scene")).Select(i => Text(i.Item, "name") ?? "").Where(n => n.Length > 0).ToList();
        // Global tracks only: the ones in Meld's mixer, not the audio inside each layer.
        Audio = Items(session).Where(i => Is(i.Item, "track") && !i.Item.TryGetProperty("parent", out _))
            .Select(i => new AudioSource(Text(i.Item, "name") ?? "", Flag(i.Item, "muted"))).Where(a => a.Name.Length > 0).ToList();
        var sceneId = Items(session).Where(i => Is(i.Item, "scene") && Flag(i.Item, "current")).Select(i => i.Id).FirstOrDefault();
        base.Items = sceneId == null ? [] : Items(session)
            .Where(i => Is(i.Item, "layer") && Text(i.Item, "parent") == sceneId)
            .Select(i => Text(i.Item, "name") ?? "").Where(n => n.Length > 0).ToList();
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
    static string Find(JsonElement session, string type, string name, string? parent, string what)
    {
        foreach (var (id, item) in Items(session))
            if (Is(item, type) && Text(item, "name") == name && (parent == null || Text(item, "parent") == parent)) return id;
        throw new StepException($"Meld Studio has no {what} named \"{name}\". Names must match exactly.");
    }

    protected override async Task SessionAsync(CancellationToken ct)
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
        Execute = async (kind, args, token) =>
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
                default: throw new StepException($"Meld Studio cannot run {kind}.");
            }
        };
        Streaming = values.GetValueOrDefault("isStreaming").ValueKind == JsonValueKind.True ? "Live" : "Off";
        Recording = values.GetValueOrDefault("isRecording").ValueKind == JsonValueKind.True ? "Recording" : "Off";
        ShowScene(session.Value);
        Connected(Profile.IsThisPc ? $"This PC, port {Profile.Port}" : $"{Profile.Host}:{Profile.Port}");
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
                        if (prop.Name == "isStreaming") Streaming = value.ValueKind == JsonValueKind.True ? "Live" : "Off";
                        if (prop.Name == "isRecording") Recording = value.ValueKind == JsonValueKind.True ? "Recording" : "Off";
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
            Execute = null;
            life.Cancel();
            Log($"Disconnected from {Name}.");
            await Emit("disconnected");
        }
    }
}
