using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

internal sealed class ObsConnection(ShowHost host, Uri endpoint, string password, PlatformStatus status)
{
    public async Task RunAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            status.SetConnecting(Address);
            try { await Session(stop); }
            catch (Exception) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                var message = ex is ObsClosedException { Code: 4009 }
                    ? "OBS says the password is wrong. Copy it from Tools > WebSocket Server Settings > Show Connect Info, then press Connect. Retrying in 3 seconds."
                    : ex is ObsClosedException closed
                        ? $"OBS closed the connection ({closed.Reason}). Retrying in 3 seconds."
                        : "Cannot reach OBS. Check that OBS is open, its WebSocket server is on (Tools > WebSocket Server Settings), and the host and port match. Retrying in 3 seconds.";
                status.SetProblem(message, Address);
                host.Activity.Error("obs", $"{message} ({ex.GetType().Name})");
                try { await Task.Delay(3000, stop); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    string Address => $"{endpoint.Host}:{endpoint.Port}";

    /// <summary>OBS closed the socket on purpose, with a close code from its protocol (4009 is a wrong password).</summary>
    sealed class ObsClosedException(int code, string reason) : IOException(reason)
    {
        public int Code { get; } = code;
        public string Reason { get; } = reason.Length > 0 ? reason : $"code {code}";
    }

    static string Hash(string text) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    async Task Session(CancellationToken stop)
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
        Task Send(object frame) => socket.SendAsync(new ArraySegment<byte>(JsonSerializer.SerializeToUtf8Bytes(frame)), WebSocketMessageType.Text, true, ct);
        var first = await Read();
        if (first.GetProperty("op").GetInt32() != 0) throw new InvalidDataException();
        var hello = first.GetProperty("d");
        var identify = new Dictionary<string, object> { ["rpcVersion"] = 1, ["eventSubscriptions"] = 2047 };
        if (hello.TryGetProperty("authentication", out var auth))
            identify["authentication"] = Hash(Hash(password + auth.GetProperty("salt").GetString()) + auth.GetProperty("challenge").GetString());
        await Send(new { op = 1, d = identify });
        if ((await Read()).GetProperty("op").GetInt32() != 2) throw new InvalidDataException();
        var metadata = new Dictionary<string, object?> {
            ["obs.id"] = "default", ["obs.name"] = "OBS Studio", ["obs.host"] = endpoint.Host,
            ["obs.websocketVersion"] = hello.GetProperty("obsWebSocketVersion").GetString(),
            ["obs.studioVersion"] = hello.TryGetProperty("obsStudioVersion", out var version) ? version.GetString() : ""
        };
        Task Emit(string type, Dictionary<string, object?>? data = null) => host.Bus.PublishAsync(
            new ShowEvent { Source = "obs", Type = type, Data = data ?? new(metadata) });
        await Send(new { op = 6, d = new { requestType = "GetCurrentProgramScene", requestId = "initial" } });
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
                    await socket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, true, token);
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
        host.Obs.Execute = Execute;
        status.SetConnected(metadata["obs.studioVersion"] is string { Length: > 0 } studio ? $"{Address}, OBS {studio}" : Address);
        host.Activity.Info("obs", "Connected to OBS Studio.");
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
                if (op == 7 && d.GetProperty("requestId").GetString() == "initial" && scene == null)
                {
                    if (d.TryGetProperty("responseData", out var result)) scene = result.GetProperty("currentProgramSceneName").GetString();
                    else host.Activity.Error("obs", "OBS could not report the current scene.");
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
                if (kind == "CurrentProgramSceneChanged")
                {
                    var next = payload.GetProperty("sceneName").GetString();
                    await Emit("scene-changed", new(metadata) { ["obs.sceneName"] = next, ["obs.oldSceneName"] = scene ?? "" });
                    scene = next;
                }
                if (kind is "RecordStateChanged" or "StreamStateChanged")
                {
                    var prefix = kind == "RecordStateChanged" ? "recording" : "streaming";
                    switch (payload.GetProperty("outputState").GetString())
                    {
                        case "OBS_WEBSOCKET_OUTPUT_STARTED": await Emit(prefix + "-started"); break;
                        case "OBS_WEBSOCKET_OUTPUT_STOPPED": await Emit(prefix + "-stopped"); break;
                    }
                }
            }
        }
        finally
        {
            host.Obs.Execute = null;
            timeout.Cancel();
            host.Activity.Info("obs", "Disconnected from OBS Studio.");
            await Emit("disconnected");
        }
    }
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
