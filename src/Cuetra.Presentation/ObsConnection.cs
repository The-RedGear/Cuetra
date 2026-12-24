using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>One OBS WebSocket v5 connection. See docs/obs.md.</summary>
internal sealed class ObsLink(ShowHost host, ConnectionProfile profile, string? password, bool quiet) : AppLink(host, profile, password, quiet)
{
    protected override string LogSource => "obs";
    public override string ItemsLabel => "Sources in this scene";
    protected override string StepPrefix => "obs";
    Uri Endpoint => new UriBuilder("ws", Profile.Host, Profile.Port).Uri;

    protected override string Describe(Exception ex) => ex switch
    {
        ObsClosedException { Code: 4009 } => "OBS says the password is wrong. Copy it from Tools > WebSocket Server Settings > Show Connect Info, then edit this connection.",
        ObsClosedException closed => $"OBS closed the connection ({closed.Reason}).",
        _ => Profile.IsThisPc
            ? "Cannot reach OBS. Check that OBS is open and its WebSocket server is on (Tools > WebSocket Server Settings), and that the port matches."
            : $"Cannot reach OBS at {Profile.Host}. Check that OBS is open on that PC, its WebSocket server is on, the address and port match, and its firewall allows port {Profile.Port}.",
    };

    /// <summary>OBS closed the socket on purpose, with a close code from its protocol (4009 is a wrong password).</summary>
    sealed class ObsClosedException(int code, string reason) : IOException(reason)
    {
        public int Code { get; } = code;
        public string Reason { get; } = reason.Length > 0 ? reason : $"code {code}";
    }

    static string Hash(string text) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    protected override async Task SessionAsync(CancellationToken stop)
    {
        using var socket = new ClientWebSocket();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        var ct = timeout.Token;
        await socket.ConnectAsync(Endpoint, ct);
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
            identify["authentication"] = Hash(Hash(Secret + auth.GetProperty("salt").GetString()) + auth.GetProperty("challenge").GetString());
        await Send(new { op = 1, d = identify });
        if ((await Read()).GetProperty("op").GetInt32() != 2) throw new InvalidDataException();
        var metadata = new Dictionary<string, object?> {
            ["obs.id"] = Profile.Id, ["obs.name"] = Profile.Name, ["obs.host"] = Profile.Host,
            ["obs.websocketVersion"] = hello.GetProperty("obsWebSocketVersion").GetString(),
            ["obs.studioVersion"] = hello.TryGetProperty("obsStudioVersion", out var version) ? version.GetString() : ""
        };
        Task Emit(string type, Dictionary<string, object?>? data = null) => base.Emit("obs", type, data ?? new(metadata));
        Task Ask(string requestType, string requestId, object? requestData = null) =>
            Send(new { op = 6, d = new { requestType, requestId, requestData = requestData ?? new { } } });
        void ShowScene(string? name)
        {
            Scene = name ?? "";
            Items = [];
            if (name != null) _ = Ask("GetSceneItemList", "live:items", new { sceneName = name });
        }
        // Answers to these feed the live panel; the session never waits on them.
        await Ask("GetCurrentProgramScene", "initial");
        await Ask("GetStreamStatus", "live:stream");
        await Ask("GetRecordStatus", "live:record");
        await Ask("GetSceneList", "live:scenes");
        await Ask("GetInputList", "live:inputs");
        // Audio: OBS has no list of only audio inputs, so every input is asked for its mute state and
        // the ones that answer are the ones that have audio.
        var inputOrder = new List<string>();
        var muted = new Dictionary<string, bool>();
        void ShowAudio() => Audio = inputOrder.Where(muted.ContainsKey).Select(n => new AudioSource(n, muted[n])).ToList();
        timeout.CancelAfter(Timeout.Infinite);
        var gate = new SemaphoreSlim(1);
        var pending = new System.Collections.Concurrent.ConcurrentDictionary<string, TaskCompletionSource<JsonElement>>();
        async Task Execute(string kind, Dictionary<string,string> args, CancellationToken cancellation)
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
        base.Execute = Execute;
        var studio = metadata["obs.studioVersion"] as string ?? "";
        Version = studio.Length > 0 ? $"OBS {studio}, WebSocket {metadata["obs.websocketVersion"]}" : $"WebSocket {metadata["obs.websocketVersion"]}";
        Connected(studio.Length > 0 ? $"{Address}, OBS {studio}" : Address);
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
                        else LogError("OBS could not report the current scene.");
                    }
                    else if (answered is "live:stream" or "live:record" && result.ValueKind == JsonValueKind.Object && result.TryGetProperty("outputActive", out var active))
                    {
                        if (answered == "live:stream") Streaming = active.GetBoolean() ? "Live" : "Off";
                        else Recording = active.GetBoolean() ? "Recording" : "Off";
                    }
                    else if (answered == "live:scenes" && result.ValueKind == JsonValueKind.Object && result.TryGetProperty("scenes", out var sceneList))
                        Scenes = SceneNames(sceneList);
                    else if (answered == "live:inputs" && result.ValueKind == JsonValueKind.Object && result.TryGetProperty("inputs", out var inputs))
                    {
                        inputOrder = inputs.EnumerateArray().Select(i => i.TryGetProperty("inputName", out var n) ? n.GetString() ?? "" : "").Where(n => n.Length > 0).ToList();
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
                        Items = list.EnumerateArray().Select(i => i.TryGetProperty("sourceName", out var n) ? n.GetString() ?? "" : "").Where(n => n.Length > 0).ToList();
                }
                if (op != 5) continue;
                var kind = d.GetProperty("eventType").GetString();
                var generic = new Dictionary<string,object?>(metadata);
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
                    Scenes = SceneNames(changedScenes);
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
                            if (prefix == "streaming") Streaming = "Live"; else Recording = "Recording";
                            await Emit(prefix + "-started");
                            break;
                        case "OBS_WEBSOCKET_OUTPUT_STOPPED":
                            if (prefix == "streaming") Streaming = "Off"; else Recording = "Off";
                            await Emit(prefix + "-stopped");
                            break;
                    }
                }
            }
        }
        finally
        {
            base.Execute = null;
            timeout.Cancel();
            Log($"Disconnected from {Name}.");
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

    static async Task Apply(string kind, Dictionary<string,string> args, Func<string,object,Task<JsonElement>> request)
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
            case "obs.stream":
            case "obs.record":
                var verb = action switch { "start" => "Start", "stop" => "Stop", "toggle" => "Toggle", _ => throw new StepException("Invalid output action.") };
                await request(verb + (kind == "obs.stream" ? "Stream" : "Record"), new {});
                break;
            default: throw new StepException("Unknown OBS action.");
        }
    }
}
