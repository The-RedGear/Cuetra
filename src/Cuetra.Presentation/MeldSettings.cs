using System.Net.WebSockets;
using System.Text.Json;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Storage;

namespace Cuetra.Presentation;

public sealed class MeldSettings : PageViewModel, IAsyncDisposable
{
    public override string Title => "Meld Studio";
    public override string Subtitle => "Open Meld Studio on this computer. Local WebChannel uses port 13376.";
    readonly ShowHost host;
    readonly string file;
    readonly Uri endpoint;
    readonly CancellationTokenSource stop = new();
    readonly SemaphoreSlim changes = new(1);
    Task? loop;
    string status = "Off";
    public string Status { get => status; private set => Set(ref status, value); }
    public RelayCommand Connect { get; }
    public RelayCommand Disconnect { get; }
    public MeldSettings(ShowHost host, int port = 13376)
    {
        this.host = host;
        endpoint = new($"ws://127.0.0.1:{port}/");
        file = Path.Combine(host.Paths.Connections, "meld.json");
        Connect = new(() => _ = EnableAsync(true));
        Disconnect = new(() => _ = EnableAsync(false));
    }
    public void Start()
    {
        try { if (AtomicFile.ReadJson<bool>(file)) _ = EnableAsync(true); }
        catch (Exception ex) { host.Activity.Error("meld", ex.Message); }
    }
    public async Task EnableAsync(bool enabled)
    {
        await changes.WaitAsync().ConfigureAwait(false);
        try
        {
            if (stop.IsCancellationRequested) return;
            AtomicFile.WriteJson(file, enabled);
            if (!enabled) await Close();
            else if (loop == null)
            {
                active = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                loop = Task.Run(() => Run(active.Token));
            }
        }
        catch (Exception ex) { host.Activity.Error("meld", ex.Message); }
        finally { changes.Release(); }
    }
    CancellationTokenSource? active;
    async Task Close()
    {
        active?.Cancel();
        if (loop != null) await loop.ConfigureAwait(false);
        active?.Dispose();
        active = null;
        loop = null;
        Status = "Off";
    }
    public async ValueTask DisposeAsync()
    {
        stop.Cancel();
        await changes.WaitAsync().ConfigureAwait(false);
        try { await Close(); }
        finally { changes.Release(); }
    }
    async Task Run(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            Status = "Connecting...";
            try { await Session(ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                Status = "Check Meld Studio. Retrying in 3 seconds.";
                host.Activity.Error("meld", Status + " " + ex.Message);
                try { await Task.Delay(3000, ct); } catch (OperationCanceledException) { return; }
            }
            catch (Exception) when (ct.IsCancellationRequested) { return; }
        }
    }
    Task Emit(string type) => host.Bus.PublishAsync(new ShowEvent { Source = "meld", Type = type,
        Data = new Dictionary<string, object?>() { ["meldStudio.id"] = "local", ["meldStudio.name"] = Title, ["meldStudio.host"] = endpoint.Host } });

    async Task Session(CancellationToken ct)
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
        await ws.ConnectAsync(endpoint, life.Token);
        await Send(new { type = 3, id = 1 }, life.Token);
        var init = await Read();
        if (init.GetProperty("type").GetInt32() != 10 || init.GetProperty("id").GetInt32() != 1) throw new IOException("Expected Meld WebChannel.");

        var meld = init.GetProperty("data").GetProperty("meld");
        var props = meld.GetProperty("properties").EnumerateArray().ToArray();
        var methods = meld.GetProperty("methods").EnumerateArray().ToArray();
        var states = new Dictionary<string,(string Name,bool Value)>();
        var actions = new Dictionary<string,int>();
        foreach (var (name, verb) in new[] { ("Recording", "Record"), ("Streaming", "Stream") })
        {
            var p = props.First(x => x[1].GetString() == "is" + name);
            states[p[0].ToString()] = (name.ToLowerInvariant(), p[3].GetBoolean());
            var method = methods.First(x => x[0].GetString()?.Split('(')[0] == "toggle" + verb);
            actions["meld." + verb.ToLowerInvariant()] = method[1].GetInt32();
        }
        await Send(new { type = 4 }, life.Token);
        life.CancelAfter(Timeout.Infinite);
        var pending = new System.Collections.Concurrent.ConcurrentDictionary<int,TaskCompletionSource<bool>>();
        int serial = 1;
        host.Meld.Execute = async (kind, _, token) =>
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token, life.Token);
            limit.CancelAfter(5000);
            int id = Interlocked.Increment(ref serial);
            var reply = pending[id] = new(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                await Send(new { type = 6, @object = "meld", method = actions[kind], args = Array.Empty<object>(), id }, limit.Token);
                await reply.Task.WaitAsync(limit.Token);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new IOException("Meld Studio did not confirm the command. Check its state before retrying."); }
            finally { pending.TryRemove(id, out var ignored); }
        };
        Status = "Connected";
        try
        {
            await Emit("connected");
            while (true)
            {
                var packet = await Read();
                var type = packet.GetProperty("type").GetInt32();
                if (type == 10 && pending.TryGetValue(packet.GetProperty("id").GetInt32(), out var ack)) ack.TrySetResult(true);
                if (type != 2) continue;
                foreach (var update in packet.GetProperty("data").EnumerateArray())
                {
                    if (update.GetProperty("object").GetString() != "meld" || !update.TryGetProperty("properties", out var values)) continue;
                    foreach (var field in values.EnumerateObject())
                    {
                        if (!states.TryGetValue(field.Name, out var state)) continue;
                        bool value = field.Value.GetBoolean();
                        if (state.Value == value) continue;
                        states[field.Name] = (state.Name, value);
                        await Emit(state.Name + (value ? "-started" : "-stopped"));
                    }
                }
                await Send(new { type = 4 }, life.Token);
            }
        }
        finally
        {
            host.Meld.Execute = null;
            life.Cancel();
            await Emit("disconnected");
        }
    }
}

