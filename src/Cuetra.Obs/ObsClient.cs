using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;

namespace Cuetra.Obs;

/// <summary>
/// One OBS connection without a window: keeps an ObsSession going (retry, reconnect off, stop),
/// routes OBS steps to it and publishes OBS triggers. The headless runner uses it; the desktop app
/// has its own page around the same session.
/// </summary>
public sealed class ObsClient : ObsListener, IAsyncDisposable
{
    readonly ShowHost _host;
    readonly ConnectionProfile _profile;
    readonly string _password;
    readonly object _lock = new();
    CancellationTokenSource? _stop;
    Task _loop = Task.CompletedTask;
    volatile Func<string, Dictionary<string, string>, CancellationToken, Task>? _execute;
    Func<string, Dictionary<string, string>, CancellationToken, Task>? _route;

    public ObsClient(ShowHost host, ConnectionProfile profile, string? password)
    {
        _host = host;
        _profile = profile;
        _password = password ?? "";
    }

    public ConnectionProfile Profile => _profile;
    public bool IsConnected => _execute != null;
    /// <summary>Set once signed in to OBS, cleared when the connection ends. For tests and status.</summary>
    public event Action? StateChanged;

    sealed record Stored(string? Default, List<ConnectionProfile>? Connections);

    /// <summary>
    /// The default connection saved on Connections > OBS Studio (Connections/obs.json, password in
    /// SecretStore), or null when there is none. A file Cuetra cannot read is reported in Activity.
    /// </summary>
    public static ObsClient? FromSaved(ShowHost host)
    {
        var file = Path.Combine(host.Paths.Connections, "obs.json");
        if (!File.Exists(file)) return null;
        try
        {
            var stored = AtomicFile.ReadJson<Stored>(file);
            var list = stored?.Connections ?? [];
            var pick = list.FirstOrDefault(c => c.Id == stored?.Default) ?? list.FirstOrDefault();
            return pick == null ? null : new ObsClient(host, pick, host.Secrets.Load($"obs-{pick.Id}"));
        }
        catch (Exception ex)
        {
            host.Activity.Error("obs", $"Cannot read Connections/obs.json: {ex.Message}. Fix or delete the file, then add your OBS connection again.");
            return null;
        }
    }

    public void Start()
    {
        lock (_lock)
        {
            if (_stop != null) return;
            var stop = _stop = new CancellationTokenSource();
            _route = RouteAsync;
            _host.Obs.Execute = _route;
            _loop = Task.Run(() => RunAsync(stop.Token));
        }
    }

    public async Task StopAsync()
    {
        CancellationTokenSource? stop;
        Task loop;
        lock (_lock) { stop = _stop; loop = _loop; _stop = null; }
        stop?.Cancel();
        try { await loop.ConfigureAwait(false); } catch (Exception) { }
        stop?.Dispose();
        if (_route != null && _host.Obs.Execute == _route) _host.Obs.Execute = null;
        _execute = null;
    }

    public ValueTask DisposeAsync() => new(StopAsync());

    Task RouteAsync(string kind, Dictionary<string, string> args, CancellationToken ct)
    {
        if (args.GetValueOrDefault("connection") is { Length: > 0 } wanted && !string.Equals(wanted, _profile.Name, StringComparison.OrdinalIgnoreCase))
            throw new StepException($"There is no OBS Studio connection named \"{wanted}\" here. Only \"{_profile.Name}\" is connected; leave the name empty or check it on Connections > OBS Studio.");
        var execute = _execute ?? throw new StepException($"OBS Studio connection \"{_profile.Name}\" is not connected. Open Connections > OBS Studio and press Connect, and check that OBS is open.");
        return execute(kind, args, ct);
    }

    async Task RunAsync(CancellationToken stop)
    {
        var endpoint = new UriBuilder("ws", _profile.Host, _profile.Port).Uri;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await new ObsSession(endpoint, _password, _profile.Id, _profile.Name, _profile.Host, this).RunAsync(stop);
                if (stop.IsCancellationRequested) return;
                LogError($"{_profile.Name} closed the connection.");
            }
            catch (Exception) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                LogError($"{_profile.Name}: {ObsSession.Describe(ex, _profile.Host, _profile.Port, _profile.IsThisPc)} ({ex.GetType().Name})");
            }
            if (!_profile.Reconnect)
            {
                LogError($"Reconnect is off for {_profile.Name}, so Cuetra stopped trying.");
                return;
            }
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(_profile.RetrySeconds, 1, 3600)), stop); }
            catch (OperationCanceledException) { return; }
        }
    }

    public override void Ready(Func<string, Dictionary<string, string>, CancellationToken, Task> execute, string studioVersion, string websocketVersion)
    {
        _execute = execute;
        _ = KeepLinksAsync(execute);
        Log(studioVersion.Length > 0 ? $"Connected to {_profile.Name} (OBS {studioVersion})." : $"Connected to {_profile.Name}.");
        StateChanged?.Invoke();
    }

    /// <summary>Points Cuetra's browser sources in this OBS at Cuetra's address, a moment after connecting.</summary>
    async Task KeepLinksAsync(Func<string, Dictionary<string, string>, CancellationToken, Task> execute)
    {
        await Task.Delay(1500).ConfigureAwait(false);
        if (_execute != execute) return;
        await Cuetra.Core.Overlays.ObsBrowserSources.KeepAsync(_host, _profile.Host, _profile.Name, Cuetra.Core.Overlays.ObsBrowserSources.FromRaw(execute), CancellationToken.None).ConfigureAwait(false);
    }

    public override void Ended()
    {
        _execute = null;
        StateChanged?.Invoke();
    }

    public override Task Emit(string type, Dictionary<string, object?> data) =>
        _host.Bus.PublishAsync(new ShowEvent { Source = "obs", Type = type, Data = data });

    public override void Log(string text) => _host.Activity.Info("obs", text);
    public override void LogError(string text) => _host.Activity.Error("obs", text);
}
