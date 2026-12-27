using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Events;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Hosting;

/// <summary>Connections/udp-server.json.</summary>
public sealed class UdpServerSettings
{
    /// <summary>Start the server when Cuetra opens (Streamer.bot's Auto Start).</summary>
    public bool Enabled { get; set; }
    public int Port { get; set; } = UdpApi.DefaultPort;

    public UdpServerSettings Copy() => (UdpServerSettings)MemberwiseClone();
}

/// <summary>
/// Streamer.bot's UDP server: a message {"request":"DoAction","action":{"name":"..."},"args":{...}}
/// runs a recipe. Any other message fires UDP message received, so game telemetry, lighting desks
/// or a VoiceAttack plugin can start recipes too. It listens on every network card, like Streamer.bot,
/// because UDP tools often broadcast.
/// </summary>
public sealed class UdpApi : IDisposable
{
    public const int DefaultPort = 4242;
    public const string FileName = "udp-server.json";
    public const string Source = "cuetra";
    public const string ReceivedType = "udp.received";

    readonly ShowHost _host;
    readonly string _path;
    readonly object _gate = new();
    UdpServerSettings _settings;
    UdpClient? _socket;
    CancellationTokenSource? _stop;

    public UdpApi(ShowHost host)
    {
        _host = host;
        _path = Path.Combine(host.Paths.Connections, FileName);
        try { _settings = AtomicFile.ReadJson<UdpServerSettings>(_path) ?? new(); }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            host.Activity.Error("udp", $"Connections/{FileName} could not be read ({ex.Message}), so the UDP server stays off. Fix or delete the file.");
            _settings = new();
            Broken = true;
        }
    }

    public bool Broken { get; }
    public event Action? Changed;
    public UdpServerSettings Settings { get { lock (_gate) return _settings.Copy(); } }
    public bool IsRunning { get { lock (_gate) return _socket is not null; } }
    public int Port { get; private set; }
    public string? Problem { get; private set; }

    public void Apply(UdpServerSettings s)
    {
        if (Broken) throw new ArgumentException($"Connections/{FileName} could not be read. Fix or delete it, then restart Cuetra.");
        if (s.Port is < 1 or > 65535) throw new ArgumentException("The port is a number from 1 to 65535. Streamer.bot uses 4242.");
        lock (_gate)
        {
            _settings = s.Copy();
            Directory.CreateDirectory(_host.Paths.Connections);
            AtomicFile.WriteJson(_path, _settings);
        }
        Restart();
    }

    public void SetEnabled(bool on)
    {
        var s = Settings;
        s.Enabled = on;
        Apply(s);
    }

    /// <summary>Starts the server if it is turned on. Called when Cuetra starts.</summary>
    public void Start() => Restart();

    void Restart()
    {
        Stop();
        var s = Settings;
        if (!s.Enabled || Broken) { Problem = null; Raise(); return; }
        try
        {
            var socket = new UdpClient(AddressFamily.InterNetwork);
            socket.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, false);
            socket.Client.Bind(new IPEndPoint(IPAddress.Any, s.Port));
            var stop = new CancellationTokenSource();
            lock (_gate) { _socket = socket; _stop = stop; }
            Port = ((IPEndPoint)socket.Client.LocalEndPoint!).Port;
            Problem = null;
            _host.Activity.Info("udp", $"UDP server listening on port {Port}. Anything on your network can send to it.");
            _ = ReceiveAsync(socket, stop.Token);
        }
        catch (SocketException ex)
        {
            Problem = $"Port {s.Port} is in use, often by Streamer.bot or another app ({ex.SocketErrorCode}). Close it or pick another port.";
            _host.Activity.Error("udp", $"The UDP server could not start: {Problem}");
        }
        Raise();
    }

    void Stop()
    {
        UdpClient? socket; CancellationTokenSource? stop;
        lock (_gate) { socket = _socket; stop = _stop; _socket = null; _stop = null; }
        if (socket is null) return;
        stop!.Cancel();
        socket.Dispose();
        stop.Dispose();
    }

    async Task ReceiveAsync(UdpClient socket, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            UdpReceiveResult r;
            try { r = await socket.ReceiveAsync(token).ConfigureAwait(false); }
            catch (Exception) when (token.IsCancellationRequested) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { continue; } // A port that refused an earlier send; keep listening.
            try { await HandleAsync(r.Buffer, r.RemoteEndPoint).ConfigureAwait(false); }
            catch (Exception ex) { _host.Activity.Error("udp", $"A UDP message from {r.RemoteEndPoint.Address} could not be handled: {ex.Message}"); }
        }
    }

    internal async Task HandleAsync(byte[] bytes, IPEndPoint from)
    {
        var text = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        JsonObject? json = null;
        try { json = JsonNode.Parse(text) as JsonObject; } catch (JsonException) { }
        if (json?["request"]?.ToString() is { } request && string.Equals(request, "DoAction", StringComparison.OrdinalIgnoreCase))
        {
            DoAction(json, from);
            return;
        }
        var data = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (json is not null)
        {
            using var doc = JsonDocument.Parse(text);
            Tools.WebhookInbox.Flatten(data, "", doc.RootElement);
        }
        data["udpMessage"] = text;
        data["udpFrom"] = from.Address.ToString();
        data["udpFromPort"] = from.Port;
        await _host.Bus.PublishAsync(new ShowEvent { Source = Source, Type = ReceivedType, Data = data }).ConfigureAwait(false);
    }

    void DoAction(JsonObject json, IPEndPoint from)
    {
        var action = json["action"] as JsonObject;
        var wantId = action?["id"]?.ToString();
        var wantName = action?["name"]?.ToString();
        if (string.IsNullOrWhiteSpace(wantId) && string.IsNullOrWhiteSpace(wantName))
        {
            _host.Activity.Warn("udp", $"A DoAction over UDP from {from.Address} did not say which recipe. Send \"action\": {{\"name\": \"...\"}}.");
            return;
        }
        var recipe = _host.Runtime.Recipes.FirstOrDefault(r => wantId is { Length: > 0 } && string.Equals(r.Id, wantId, StringComparison.OrdinalIgnoreCase))
            ?? _host.Runtime.Recipes.FirstOrDefault(r => wantName is { Length: > 0 } && string.Equals(r.Name, wantName, StringComparison.OrdinalIgnoreCase));
        if (recipe is null)
        {
            _host.Activity.Warn("udp", $"A DoAction over UDP from {from.Address} asked for the recipe {wantName ?? wantId}, and there is none.");
            return;
        }
        if (!recipe.Enabled)
        {
            _host.Activity.Warn("udp", $"A DoAction over UDP from {from.Address} asked to run {recipe.Name}, but it is turned off.");
            return;
        }
        var vars = WebSocketApi.Args(json["args"]);
        vars["udpFrom"] = from.Address.ToString();
        _host.Activity.Info("udp", $"{from.Address} ran {recipe.Name} over UDP.");
        _ = _host.Runtime.RunAsync(recipe.Id, vars);
    }

    void Raise() { try { Changed?.Invoke(); } catch { } }

    public void Dispose() => Stop();
}
