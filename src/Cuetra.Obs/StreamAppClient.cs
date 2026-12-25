using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Storage;

namespace Cuetra.Obs;

/// <summary>
/// One Streamlabs Desktop or Meld Studio connection without a window: keeps its session going (retry,
/// reconnect off, stop), routes its steps to it and publishes its triggers. The headless runner uses it;
/// the desktop app has its own pages around the same sessions.
/// </summary>
public sealed class StreamAppClient : AppListener, IAsyncDisposable
{
    readonly ShowHost _host;
    readonly ObsControl _control;
    readonly string _source, _app, _page;
    readonly Func<AppListener, CancellationToken, Task> _session;
    readonly Func<Exception, string> _describe;
    readonly object _lock = new();
    CancellationTokenSource? _stop;
    Task _loop = Task.CompletedTask;
    volatile Func<string, Dictionary<string, string>, CancellationToken, Task>? _execute;
    Func<string, Dictionary<string, string>, CancellationToken, Task>? _route;

    StreamAppClient(ShowHost host, ConnectionProfile profile, ObsControl control, string source, string app,
        Func<AppListener, CancellationToken, Task> session, Func<Exception, string> describe)
    {
        _host = host;
        Profile = profile;
        _control = control;
        _source = source;
        _app = app;
        _page = $"Connections > {app}";
        _session = session;
        _describe = describe;
    }

    /// <summary>Streamlabs Desktop: the local pipe on this PC without a token, otherwise Remote Control.</summary>
    public static StreamAppClient Streamlabs(ShowHost host, ConnectionProfile profile, string? token, string pipe = "slobs") =>
        new(host, profile, host.Streamlabs, "slobs", "Streamlabs Desktop",
            (l, ct) => new StreamlabsSession(profile, token, l, pipe).RunAsync(ct), ex => StreamlabsSession.Describe(ex, profile, token));

    public static StreamAppClient Meld(ShowHost host, ConnectionProfile profile) =>
        new(host, profile, host.Meld, "meld", "Meld Studio",
            (l, ct) => new MeldSession(profile, l).RunAsync(ct), ex => MeldSession.Describe(ex, profile));

    /// <summary>
    /// The default Streamlabs Desktop connection saved in the desktop app (Connections/slobs.json, token in
    /// SecretStore), or null when there is none. A file Cuetra cannot read is reported in Activity.
    /// </summary>
    public static StreamAppClient? StreamlabsFromSaved(ShowHost host) =>
        Saved(host, "slobs.json", "slobs", "Streamlabs Desktop") is { } p ? Streamlabs(host, p, host.Secrets.Load($"slobs-{p.Id}")) : null;

    /// <summary>The default Meld Studio connection saved in the desktop app (Connections/meld.json), or null.</summary>
    public static StreamAppClient? MeldFromSaved(ShowHost host) =>
        Saved(host, "meld.json", "meld", "Meld Studio") is { } p ? Meld(host, p) : null;

    sealed record Stored(string? Default, List<ConnectionProfile>? Connections);

    static ConnectionProfile? Saved(ShowHost host, string name, string source, string app)
    {
        var file = Path.Combine(host.Paths.Connections, name);
        if (!File.Exists(file)) return null;
        try
        {
            var stored = AtomicFile.ReadJson<Stored>(file);
            var list = stored?.Connections ?? [];
            return list.FirstOrDefault(c => c.Id == stored?.Default) ?? list.FirstOrDefault();
        }
        catch (Exception ex)
        {
            // Older files were a single true or false; the desktop app moves those into the list the next time it opens.
            host.Activity.Error(source, $"Cannot read Connections/{name}: {ex.Message}. Open Connections > {app} in the desktop app once, or add the connection again.");
            return null;
        }
    }

    public ConnectionProfile Profile { get; }
    public bool IsConnected => _execute != null;
    /// <summary>Raised when the connection becomes ready or ends. For tests and status.</summary>
    public event Action? StateChanged;

    public void Start()
    {
        lock (_lock)
        {
            if (_stop != null) return;
            var stop = _stop = new CancellationTokenSource();
            _route = RouteAsync;
            _control.Execute = _route;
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
        if (_route != null && _control.Execute == _route) _control.Execute = null;
        _execute = null;
    }

    public ValueTask DisposeAsync() => new(StopAsync());

    Task RouteAsync(string kind, Dictionary<string, string> args, CancellationToken ct)
    {
        if (args.GetValueOrDefault("connection") is { Length: > 0 } wanted && !string.Equals(wanted, Profile.Name, StringComparison.OrdinalIgnoreCase))
            throw new StepException($"There is no {_app} connection named \"{wanted}\" here. Only \"{Profile.Name}\" is connected; leave the name empty or check it on {_page}.");
        var execute = _execute ?? throw new StepException($"{_app} connection \"{Profile.Name}\" is not connected. Check that {_app} is open; Cuetra keeps trying while Reconnect is on.");
        return execute(kind, args, ct);
    }

    async Task RunAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await _session(this, stop);
                if (stop.IsCancellationRequested) return;
                LogError($"{Profile.Name} closed the connection.");
            }
            catch (Exception) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex) { LogError($"{Profile.Name}: {_describe(ex)} ({ex.GetType().Name})"); }
            _execute = null;
            if (!Profile.Reconnect)
            {
                LogError($"Reconnect is off for {Profile.Name}, so Cuetra stopped trying.");
                return;
            }
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(Profile.RetrySeconds, 1, 3600)), stop); }
            catch (OperationCanceledException) { return; }
        }
    }

    public override void Ready(Func<string, Dictionary<string, string>, CancellationToken, Task> execute, string detail)
    {
        _execute = execute;
        Log($"Connected to {Profile.Name} ({detail}).");
        StateChanged?.Invoke();
    }

    public override void Ended()
    {
        _execute = null;
        StateChanged?.Invoke();
    }

    public override Task Emit(string type, Dictionary<string, object?> data) =>
        _host.Bus.PublishAsync(new ShowEvent { Source = _source, Type = type, Data = data });

    public override void Log(string text) => _host.Activity.Info(_source, text);
    void LogError(string text) => _host.Activity.Error(_source, text);
}
