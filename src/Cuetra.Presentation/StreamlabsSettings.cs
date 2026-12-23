using System.IO.Pipes;
using System.Text.Json;
using Cuetra.Core.Hosting;
using Cuetra.Core.Storage;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

public sealed class StreamlabsSettings : PageViewModel, IAsyncDisposable
{
    public override string Title => "Streamlabs Desktop";
    public override string Subtitle => "Open Streamlabs Desktop on this PC. Cuetra listens for scene changes and can mute or unmute audio sources.";
    readonly ShowHost host;
    readonly string file, pipe;
    CancellationTokenSource? stop;
    Task? worker;
    string status = "Off";
    public string Status { get => status; private set => Set(ref status, value); }
    public bool Enabled { get; set; }
    public AsyncCommand Apply { get; }

    public StreamlabsSettings(ShowHost host, string pipe = "slobs")
    {
        this.host = host;
        this.pipe = pipe;
        file = Path.Combine(host.Paths.Connections, "slobs.json");
        try { Enabled = File.Exists(file) && AtomicFile.ReadJson<bool>(file); }
        catch (Exception) { Error("Check Connections/slobs.json. Cannot read settings."); }
        Apply = new AsyncCommand(async _ => {
            AtomicFile.WriteJson(file, Enabled);
            await DisposeAsync();
            Start();
        }, _ => Error("Cannot apply settings. Check UserData access."));
    }
    void Error(string text) => host.Activity.Error("slobs", Status = text);
    internal void Start()
    {
        if (!Enabled || stop != null) return;
        stop = new();
        var ct = stop.Token;
        Status = "Connecting...";
        worker = Task.Run(async () => {
            while (!ct.IsCancellationRequested)
            {
                try { await Listen(ct); }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                { Error($"Open Streamlabs Desktop. Retrying in 3 seconds ({ex.GetType().Name})."); }
                catch (Exception) when (ct.IsCancellationRequested) { return; }
                try { await Task.Delay(3000, ct); } catch (OperationCanceledException) { return; }
            }
        });
    }
    public async ValueTask DisposeAsync()
    {
        stop?.Cancel();
        if (worker != null) await worker.ConfigureAwait(false);
        stop?.Dispose();
        stop = null;
        Status = "Off";
    }
    Task Emit(string type, string? scene = null)
    {
        Dictionary<string, object?> data = new() { ["sd.id"] = "default", ["sd.name"] = Title, ["sd.host"] = "localhost" };
        if (scene != null) data["sd.sceneName"] = scene;
        return host.Bus.PublishAsync(new ShowEvent { Source = "slobs", Type = type, Data = data });
    }
    async Task Listen(CancellationToken ct)
    {
        using var socket = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
        await socket.ConnectAsync(3000, ct);
        using var reader = new StreamReader(socket);
        using var writer = new StreamWriter(socket) { AutoFlush = true, NewLine = "\n" };
        const string resourceId = "ScenesService.sceneSwitched";
        int id = 0;
        Task Send(string resource, string method, params object[] args) => writer.WriteLineAsync(
            JsonSerializer.Serialize(new { jsonrpc = "2.0", id = ++id, method, @params = new { resource, args } }).AsMemory(), ct);
        async Task<JsonElement> Read(CancellationToken token) => JsonSerializer.Deserialize<JsonElement>(
            await reader.ReadLineAsync(token) ?? throw new EndOfStreamException());
        await Send("ScenesService", "sceneSwitched");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(5000);
        var ack = (await Read(timeout.Token)).GetProperty("result");
        if (ack.GetProperty("_type").GetString() != "SUBSCRIPTION" || ack.GetProperty("resourceId").GetString() != resourceId)
            throw new InvalidDataException();
        var gate = new SemaphoreSlim(1);
        TaskCompletionSource<JsonElement>? pending = null;
        async Task<JsonElement> Call(string resource, string method, params object[] args)
        {
            var reply = pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await Send(resource, method, args);
            return await reply.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        }
        host.Streamlabs.Execute = async (kind, args, token) => {
            await gate.WaitAsync(token);
            try
            {
                var sources = await Call("AudioService", "getSourcesForCurrentScene");
                var input = sources.EnumerateArray().Single(s => s.GetProperty("name").GetString() == args["input"]);
                token.ThrowIfCancellationRequested();
                await Call(input.GetProperty("resourceId").GetString()!, "setMuted", kind == "slobs.mute");
            }
            catch (Exception) when (!token.IsCancellationRequested)
            { throw new StepException("Check the Streamlabs Desktop connection and exact audio source name in the current scene."); }
            finally { gate.Release(); }
        };
        try
        {
            Status = "Connected";
            await Emit("connected");
            while (true)
            {
                var message = await Read(ct);
                if (message.TryGetProperty("id", out var number) && number.ValueKind == JsonValueKind.Number)
                {
                    if (number.GetInt32() != id) continue;
                    if (message.TryGetProperty("error", out _)) pending?.TrySetException(new InvalidDataException());
                    else pending?.TrySetResult(message.GetProperty("result"));
                }
                else if (message.TryGetProperty("result", out var ev) && ev.GetProperty("_type").GetString() == "EVENT" &&
                    ev.GetProperty("resourceId").GetString() == resourceId && ev.GetProperty("data").GetProperty("name").GetString() is string scene)
                    await Emit("scene-changed", scene);
            }
        }
        finally
        {
            host.Streamlabs.Execute = null;
            pending?.TrySetCanceled();
            await Emit("disconnected");
        }
    }
}
