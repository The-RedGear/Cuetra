using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text.Json;
using Cuetra.Core.Hosting;
using Cuetra.Core.Storage;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>
/// Streamlabs Desktop on this PC, through its documented JSON-RPC named pipe "slobs".
/// Follows scene, streaming and recording changes and runs the slobs.* steps.
/// </summary>
public sealed class StreamlabsSettings : PageViewModel, IConnectionPage, IAsyncDisposable
{
    public override string Title => "Streamlabs Desktop";
    public override string Subtitle => "Switch scenes, show and hide sources, mute audio and start or stop recording and streaming from recipes, and react when they change in Streamlabs Desktop.";
    readonly ShowHost host;
    readonly string file, pipe;
    CancellationTokenSource? stop;
    Task? worker;
    public PlatformStatus Connection { get; } = new("Streamlabs Desktop");
    /// <summary>Remembered: connect again when Cuetra starts.</summary>
    public bool Enabled { get; private set; }
    public System.Windows.Input.ICommand Connect { get; }
    public System.Windows.Input.ICommand Disconnect { get; }

    public StreamlabsSettings(ShowHost host, string pipe = "slobs")
    {
        this.host = host;
        this.pipe = pipe;
        file = Path.Combine(host.Paths.Connections, "slobs.json");
        try { Enabled = File.Exists(file) && AtomicFile.ReadJson<bool>(file); }
        catch (Exception) { Error("Cannot read Connections/slobs.json. Fix or delete the file, then press Connect."); }
        Connect = new AsyncCommand(ConnectAsync, ex => Error("Cannot connect: " + ex.Message));
        Disconnect = new AsyncCommand(DisconnectAsync, ex => Error("Cannot disconnect: " + ex.Message));
    }
    void Error(string text)
    {
        Connection.SetProblem(text, "This PC");
        host.Activity.Error("slobs", text);
    }

    /// <summary>Connects and keeps reconnecting, also after a restart.</summary>
    public async Task ConnectAsync()
    {
        Enabled = true;
        AtomicFile.WriteJson(file, true);
        await StopAsync();
        Start();
    }

    /// <summary>Stops and stays off after a restart.</summary>
    public async Task DisconnectAsync()
    {
        Enabled = false;
        AtomicFile.WriteJson(file, false);
        await StopAsync();
    }

    internal void Start()
    {
        if (!Enabled || stop != null) return;
        stop = new();
        var ct = stop.Token;
        Connection.SetConnecting("This PC");
        worker = Task.Run(async () => {
            while (!ct.IsCancellationRequested)
            {
                try { await Listen(ct); }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    Error(ex is TimeoutException
                        ? "Cannot find Streamlabs Desktop. Open it on this PC. Cuetra keeps trying every 3 seconds."
                        : $"Streamlabs Desktop stopped answering ({ex.GetType().Name}). Cuetra keeps trying every 3 seconds.");
                }
                catch (Exception) when (ct.IsCancellationRequested) { return; }
                try { await Task.Delay(3000, ct); } catch (OperationCanceledException) { return; }
            }
        });
    }

    async Task StopAsync()
    {
        stop?.Cancel();
        if (worker != null) await worker.ConfigureAwait(false);
        stop?.Dispose();
        stop = null;
        worker = null;
        Connection.SetOff();
    }

    public ValueTask DisposeAsync() => new(StopAsync());

    Task Emit(string type, string? scene = null)
    {
        Dictionary<string, object?> data = new() { ["sd.id"] = "default", ["sd.name"] = Title, ["sd.host"] = "localhost" };
        if (scene != null) data["sd.sceneName"] = scene;
        return host.Bus.PublishAsync(new ShowEvent { Source = "slobs", Type = type, Data = data });
    }

    const string SceneSwitched = "ScenesService.sceneSwitched";
    const string StreamingChanged = "StreamingService.streamingStatusChange";
    const string RecordingChanged = "StreamingService.recordingStatusChange";

    async Task Listen(CancellationToken ct)
    {
        using var socket = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
        await socket.ConnectAsync(3000, ct);
        using var reader = new StreamReader(socket);
        using var writer = new StreamWriter(socket) { AutoFlush = true, NewLine = "\n" };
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
                try { await writer.WriteLineAsync(line.AsMemory(), token); }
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
                    var line = await reader.ReadLineAsync(life.Token) ?? throw new EndOfStreamException();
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
            host.Streamlabs.Execute = async (kind, args, token) => {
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

            Connection.SetConnected("This PC");
            host.Activity.Info("slobs", "Connected to Streamlabs Desktop.");
            await Emit("connected");
            await foreach (var ev in events.Reader.ReadAllAsync(life.Token))
            {
                var resourceId = ev.GetProperty("resourceId").GetString();
                var data = ev.TryGetProperty("data", out var d) ? d : default;
                if (resourceId == SceneSwitched && data.ValueKind == JsonValueKind.Object &&
                    data.TryGetProperty("name", out var name) && name.GetString() is string scene)
                    await Emit("scene-changed", scene);
                else if (resourceId is StreamingChanged or RecordingChanged && data.ValueKind == JsonValueKind.String)
                {
                    var output = resourceId == StreamingChanged ? "streaming" : "recording";
                    // "On" lasts from live (or recording) until offline, so a dropped stream that
                    // reconnects does not fire Streaming Started a second time.
                    var next = data.GetString()!;
                    var on = output == "streaming" ? "live" : "recording";
                    if (next == on && states[output] != "on") { states[output] = "on"; await Emit(output + "-started"); }
                    else if (next == "offline" && states[output] == "on") { states[output] = "offline"; await Emit(output + "-stopped"); }
                }
            }
            await reading; // surfaces the reason the pipe closed
        }
        finally
        {
            host.Streamlabs.Execute = null;
            life.Cancel();
            foreach (var reply in pending.Values) reply.TrySetCanceled();
            try { await reading; } catch (Exception) { }
            if (Connection.Phase == ConnectionPhase.Connected)
            {
                host.Activity.Info("slobs", "Disconnected from Streamlabs Desktop.");
                await Emit("disconnected");
            }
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
