using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows.Input;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Storage;

namespace Cuetra.Presentation;

/// <summary>
/// A live connection to one app. Subclasses speak the app's protocol in SessionAsync; this class keeps it
/// going (retry, reconnect off, stop), tracks where it stands, and shows what the app is doing right now.
/// </summary>
/// <summary>Who hears an audio input: only the stream (Off), only you (MonitorOnly), or both.</summary>
public enum AudioMonitor { Off, MonitorOnly, MonitorAndOutput }

/// <summary>
/// One audio source or track an app can mute. The rest is filled in only by apps that report it
/// (OBS): null means the app does not say.
/// </summary>
/// <param name="Active">True while it is in a scene on air.</param>
public sealed record AudioSource(string Name, bool Muted, double? VolumeDb = null, AudioMonitor? Monitor = null, bool? Active = null);

/// <summary>
/// The latest sound levels per audio input, written by the connection's thread many times a second and
/// read by Live on a timer. Levels are 0 to 1 on the app's own scale. A level older than half a second
/// reads as silence, so a meter falls when the app stops sending.
/// </summary>
public sealed class AudioMeters
{
    readonly object _lock = new();
    readonly Dictionary<string, (float Left, float Right, long At)> _levels = new(StringComparer.Ordinal);

    public void Set(string input, float left, float right)
    {
        lock (_lock) _levels[input] = (left, right, Environment.TickCount64);
    }

    public (float Left, float Right) Read(string input)
    {
        lock (_lock)
            return _levels.TryGetValue(input, out var l) && Environment.TickCount64 - l.At < 500 ? (l.Left, l.Right) : (0, 0);
    }

    public void Clear() { lock (_lock) _levels.Clear(); }
}

public abstract class AppLink : ObservableObject, IConnectionPage, IAsyncDisposable
{
    protected readonly ShowHost Host;
    readonly bool _quiet;
    /// <summary>A quiet link (a test from a page) reports nothing and changes nothing outside itself.</summary>
    protected bool Quiet => _quiet;
    readonly object _lock = new();
    CancellationTokenSource? _stop;
    Task _loop = Task.CompletedTask;
    ConnectionProfile _profile;
    string _scene = "", _streaming = "", _recording = "", _version = "";
    IReadOnlyList<string> _items = [];

    protected AppLink(ShowHost host, ConnectionProfile profile, string? secret, bool quiet)
    {
        Host = host;
        _profile = profile;
        Secret = secret ?? "";
        _quiet = quiet;
        Connection = new PlatformStatus(profile.Name);
        Connect = new AsyncCommand(RestartAsync, ex => Connection.SetProblem("Cannot connect: " + ex.Message));
        Disconnect = new AsyncCommand(StopAsync, ex => Connection.SetProblem("Cannot disconnect: " + ex.Message));
    }

    public ConnectionProfile Profile { get => _profile; internal set { _profile = value; Raise(); Raise(nameof(Name)); Raise(nameof(Address)); } }
    public string Name => Profile.Name;
    protected string Secret { get; private set; }
    public PlatformStatus Connection { get; }
    public ICommand Connect { get; }
    public ICommand Disconnect { get; }

    /// <summary>Shown in the list, like "127.0.0.1:4455" or "This PC".</summary>
    public virtual string Address => Profile.IsThisPc ? $"This PC, port {Profile.Port}" : $"{Profile.Host}:{Profile.Port}";

    // What the app is doing right now, for the live panel. Updated from the connection's own thread.
    public string Version { get => _version; protected internal set => Set(ref _version, value); }
    public string Scene { get => _scene; protected internal set { if (Set(ref _scene, value)) Host.Watch.SetScene(StepPrefix, value ?? ""); } }
    public string Streaming
    {
        get => _streaming;
        protected internal set { var was = _streaming; if (Set(ref _streaming, value)) StreamingSince = value != "Live" ? null : was == "Live" ? StreamingSince : DateTime.UtcNow; }
    }
    public string Recording
    {
        get => _recording;
        protected internal set { var was = _recording; if (Set(ref _recording, value)) RecordingSince = value != "Recording" ? null : was == "Recording" ? RecordingSince : DateTime.UtcNow; }
    }
    /// <summary>When the stream or recording started, as far as Cuetra knows. OBS says how long it has run when Cuetra connects.</summary>
    public DateTime? StreamingSince { get; protected internal set; }
    public DateTime? RecordingSince { get; protected internal set; }
    /// <summary>Sources (or layers) in the current scene.</summary>
    public IReadOnlyList<string> Items { get => _items; protected internal set => Set(ref _items, value); }
    public abstract string ItemsLabel { get; }

    IReadOnlyList<string> _scenes = [];
    IReadOnlyList<AudioSource> _audio = [];
    IReadOnlyList<string> _inputs = [];
    /// <summary>Every scene, in the app's own order. Live shows these as buttons.</summary>
    public IReadOnlyList<string> Scenes { get => _scenes; protected internal set => Set(ref _scenes, value); }
    IReadOnlyDictionary<string, IReadOnlyList<string>> _nested = new Dictionary<string, IReadOnlyList<string>>();
    bool _nestingKnown;
    /// <summary>Scenes used as sources inside each parent scene, when the app reported nesting.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> NestedScenes { get => _nested; protected internal set => Set(ref _nested, value); }
    /// <summary>True when the connected app told Cuetra which scenes are nested. False when it cannot.</summary>
    public bool NestingKnown { get => _nestingKnown; protected internal set => Set(ref _nestingKnown, value); }
    bool _nestingReported;
    /// <summary>True once the app has answered whether it can tell nested scenes apart.</summary>
    public bool NestingReported { get => _nestingReported; protected internal set => Set(ref _nestingReported, value); }
    /// <summary>Audio the app can mute, with whether each is muted right now.</summary>
    public IReadOnlyList<AudioSource> Audio { get => _audio; protected internal set => Set(ref _audio, value); }
    /// <summary>Every input or source the app listed, for recipe editors. Empty until the app says.</summary>
    public IReadOnlyList<string> Inputs { get => _inputs; protected internal set => Set(ref _inputs, value); }

    /// <summary>The start of this app's step kinds: obs, slobs or meld.</summary>
    protected abstract string StepPrefix { get; }

    /// <summary>One audio source changed without the list changing, so Live updates that one row. Raised on the connection's thread.</summary>
    public event Action<AudioSource>? AudioChanged;

    /// <summary>Replaces one source in Audio without raising a change for the whole list.</summary>
    protected internal void ChangeAudio(AudioSource source)
    {
        var list = _audio;
        var at = -1;
        for (var i = 0; i < list.Count; i++) if (list[i].Name == source.Name) { at = i; break; }
        if (at < 0 || list[at] == source) return;
        var copy = list.ToArray();
        copy[at] = source;
        _audio = copy;
        AudioChanged?.Invoke(source);
    }

    /// <summary>Live sound levels, for apps that send them. See WatchMeters.</summary>
    public AudioMeters Meters { get; } = new();
    /// <summary>True for apps that can send live sound levels and change volume and monitoring (OBS).</summary>
    public virtual bool HasMixer => false;
    /// <summary>Asks the app to send live sound levels, or to stop. Levels cost the app and Cuetra work, so Live asks only while it shows them.</summary>
    public virtual Task WatchMeters(bool on) => Task.CompletedTask;

    // Live room controls. They run the same code as recipe steps, so a button and a step behave the same.
    public Task SetVolumeAsync(AudioSource source, double db) => HasMixer
        ? RunAsync(StepPrefix + ".volume", new() { ["input"] = source.Name, ["volume"] = db.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) })
        : throw new StepException($"{Name} cannot change volume from Cuetra.");
    public Task SetMonitorAsync(AudioSource source, AudioMonitor monitor) => HasMixer
        ? RunAsync(StepPrefix + ".monitor", new() { ["input"] = source.Name, ["action"] = monitor switch { AudioMonitor.MonitorOnly => "monitor only", AudioMonitor.MonitorAndOutput => "monitor and output", _ => "off" } })
        : throw new StepException($"{Name} cannot change audio monitoring from Cuetra.");
    public Task SwitchSceneAsync(string scene) => RunAsync(StepPrefix + ".scene", new() { ["scene"] = scene });
    public Task ToggleStreamAsync() => RunAsync(StepPrefix + ".stream", OutputToggle());
    public Task ToggleRecordAsync() => RunAsync(StepPrefix + ".record", OutputToggle());
    public virtual Task ToggleMuteAsync(AudioSource source) =>
        RunAsync(StepPrefix + ".mute", new() { ["input"] = source.Name, ["action"] = "toggle" });
    protected virtual Dictionary<string, string> OutputToggle() => new() { ["action"] = "toggle" };
    protected Task RunAsync(string kind, Dictionary<string, string> args) =>
        (Execute ?? throw new StepException($"{Name} is not connected. Connect it on Connections, then try again."))(kind, args, CancellationToken.None);

    /// <summary>Filters on a source or a scene, when the app can list them. Empty when it cannot, or when it is not connected.</summary>
    public virtual Task<IReadOnlyList<string>> ListFiltersAsync(string source) => Task.FromResult<IReadOnlyList<string>>([]);
    /// <summary>The sources in one scene or group, for a Source list that follows the picked scene. Null when the app cannot say, so every source is listed.</summary>
    public virtual Task<IReadOnlyList<string>?> ListSceneSourcesAsync(string scene) => Task.FromResult<IReadOnlyList<string>?>(null);
    /// <summary>The scene transitions the app has, for the Set transition list. Empty where the app has none to pick.</summary>
    public virtual Task<IReadOnlyList<string>> ListTransitionsAsync() => Task.FromResult<IReadOnlyList<string>>([]);

    /// <summary>Set while connected: runs one step. The page routes steps here by connection name.</summary>
    internal volatile Func<string, Dictionary<string, string>, CancellationToken, Task>? Execute;

    public bool IsRunning { get { lock (_lock) return _stop != null; } }

    bool _isDefault, _isForced;
    /// <summary>Steps without a connection name use this one. Shown as a tag in the list.</summary>
    public bool IsDefault { get => _isDefault; internal set => Set(ref _isDefault, value); }
    /// <summary>Every step goes here until Cuetra restarts.</summary>
    public bool IsForced { get => _isForced; internal set => Set(ref _isForced, value); }

    /// <summary>The app's own words for what went wrong, plus what to do.</summary>
    protected abstract string Describe(Exception error);

    /// <summary>Connect, then run until the connection ends (throw) or ct is cancelled. Call Connected() once ready.</summary>
    protected abstract Task SessionAsync(CancellationToken ct);

    protected internal void Connected(string detail)
    {
        Connection.SetConnected(detail);
        Log($"Connected to {Name}.");
    }

    protected internal Task Emit(string source, string type, Dictionary<string, object?> data) =>
        _quiet ? Task.CompletedTask : Host.Bus.PublishAsync(new ShowEvent { Source = source, Type = type, Data = data });

    protected internal void Log(string text) { if (!_quiet) Host.Activity.Info(LogSource, text); }
    protected void LogError(string text) { if (!_quiet) Host.Activity.Error(LogSource, text); }
    protected abstract string LogSource { get; }

    public void Start()
    {
        lock (_lock)
        {
            if (_stop != null) return;
            var stop = _stop = new CancellationTokenSource();
            Connection.SetConnecting(Address);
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
        Execute = null;
        ClearLive();
        Connection.SetOff();
    }

    public async Task RestartAsync()
    {
        await StopAsync();
        Start();
    }

    internal void UseSecret(string secret) => Secret = secret;

    void ClearLive()
    {
        Scene = Streaming = Recording = Version = "";
        Items = [];
        Scenes = [];
        NestedScenes = new Dictionary<string, IReadOnlyList<string>>();
        NestingKnown = false;
        NestingReported = false;
        Audio = [];
        Inputs = [];
        Meters.Clear();
    }

    async Task RunAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            Connection.SetConnecting(Address);
            string problem;
            try
            {
                await SessionAsync(stop);
                if (stop.IsCancellationRequested) return;
                problem = $"{Name} closed the connection.";
            }
            catch (Exception) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                problem = Describe(ex);
                LogError($"{Name}: {problem} ({ex.GetType().Name})");
            }
            Execute = null;
            ClearLive();
            var retry = Math.Clamp(Profile.RetrySeconds, 1, 3600);
            if (!Profile.Reconnect)
            {
                // Not running any more, before the status says so, so whoever reacts to the status sees it stopped.
                CancellationTokenSource? mine = null;
                lock (_lock) { if (_stop?.Token == stop) { mine = _stop; _stop = null; } }
                mine?.Dispose();
                Connection.SetProblem(problem + " Reconnect is off, so Cuetra stopped trying. Press Connect to try again.", Address);
                return;
            }
            Connection.SetProblem(problem + $" Trying again every {retry} seconds.", Address);
            try { await Task.Delay(TimeSpan.FromSeconds(retry), stop); }
            catch (OperationCanceledException) { return; }
        }
    }

    public ValueTask DisposeAsync() => new(StopAsync());
}

/// <summary>Passes what a Streamlabs Desktop or Meld Studio session reports to its page and Live.</summary>
internal sealed class LinkListener(AppLink link, string source) : Cuetra.Obs.AppListener
{
    public override void Ready(Func<string, Dictionary<string, string>, CancellationToken, Task> execute, string detail)
    {
        link.Execute = execute;
        link.Connected(detail);
    }
    public override void Ended() => link.Execute = null;
    public override void Scene(string name) => link.Scene = name;
    public override void Items(IReadOnlyList<string> items) => link.Items = items;
    public override void Scenes(IReadOnlyList<string> scenes) => link.Scenes = scenes;
    public override void NestedScenes(IReadOnlyDictionary<string, IReadOnlyList<string>> children, bool known)
    {
        link.NestedScenes = children;
        link.NestingKnown = known;
        link.NestingReported = true;
    }
    public override void Audio(IReadOnlyList<(string Name, bool Muted)> audio) => link.Audio = audio.Select(a => new AudioSource(a.Name, a.Muted)).ToList();
    public override void Streaming(string state) => link.Streaming = state;
    public override void Recording(string state) => link.Recording = state;
    public override Task Emit(string type, Dictionary<string, object?> data) => link.Emit(source, type, data);
    public override void Log(string text) => link.Log(text);
}

/// <summary>
/// Connections > OBS Studio, Streamlabs Desktop or Meld Studio: a list of named connections, like
/// Streamer.bot's, with a right-click menu, a live panel for the selected one and a Test button.
/// Steps pick a connection by name; empty means the forced one, then the default, then the first.
/// </summary>
public abstract class ConnectionsPage : PageViewModel, IRowMenus, IListMenus, IAsyncDisposable, IPageMenu
{
    protected readonly ShowHost Host;
    readonly string _file;
    readonly ObsControl _control;
    AppLink? _selected;
    string? _defaultId, _forcedId;
    IShellServices? _ui;

    sealed record Stored(string? Default, List<ConnectionProfile> Connections);

    protected ConnectionsPage(ShowHost host, string fileName, ObsControl control, string appName)
    {
        Host = host;
        AppName = appName;
        _file = Path.Combine(host.Paths.Connections, fileName);
        _control = control;
        Summary = new PlatformStatus(appName);
        Add = new RelayCommand(() => OpenEditor(null));
        Load();
        _control.Execute = RouteAsync;
        UpdateSummary();
    }

    public string AppName { get; }
    public override string Title => AppName;
    public ObservableCollection<AppLink> Links { get; } = new();
    public AppLink? Selected { get => _selected; set { if (Set(ref _selected, value)) Raise(nameof(HasSelection)); } }
    public bool HasSelection => _selected != null;
    public bool IsEmpty => Links.Count == 0;
    /// <summary>All connections as one status, for the Connections overview and the top bar.</summary>
    public PlatformStatus Summary { get; }
    public ICommand Add { get; }

    /// <summary>Text for the "How to connect" section.</summary>
    public abstract string HelpText { get; }
    public abstract string EmptyText { get; }
    protected abstract string LogSource { get; }

    // What the edit dialog asks for.
    public abstract int DefaultPort { get; }
    public virtual bool UsesPort => true;

    /// <summary>The OBS dock card, on the OBS page only.</summary>
    public virtual ObsDockCard? DockCard => null;
    /// <summary>"Password" or "Token", or null when the app needs neither.</summary>
    public abstract string? SecretLabel { get; }
    public abstract string SecretHint { get; }
    public abstract string HostHint { get; }

    protected abstract AppLink CreateLink(ConnectionProfile profile, string? secret, bool quiet);
    protected virtual string SecretName(ConnectionProfile p) => $"{LogSource}-{p.Id}";
    /// <summary>Turns a file from before named connections into the first connection. Null when it is not old.</summary>
    protected abstract (ConnectionProfile Profile, string? OldSecretName)? Migrate(JsonElement old);

    public bool IsDefault(AppLink link) => link.Profile.Id == (Links.Any(l => l.Profile.Id == _defaultId) ? _defaultId : Links.FirstOrDefault()?.Profile.Id);
    public bool IsForced(AppLink link) => link.Profile.Id == _forcedId;

    void RefreshMarks()
    {
        foreach (var l in Links) { l.IsDefault = IsDefault(l); l.IsForced = IsForced(l); }
    }

    /// <summary>The desktop app gives the page a way to show dialogs.</summary>
    public void AttachUi(IShellServices ui) => _ui = ui;

    void Load()
    {
        if (!File.Exists(_file)) return;
        try
        {
            var root = JsonDocument.Parse(File.ReadAllText(_file)).RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("connections", out _))
            {
                var stored = AtomicFile.ReadJson<Stored>(_file)!;
                _defaultId = stored.Default;
                foreach (var p in stored.Connections) Attach(CreateLink(p, SecretOf(p), false));
            }
            else if (Migrate(root) is { } old)
            {
                var p = old.Profile;
                if (old.OldSecretName is { } name && Host.Secrets.Load(name) is { Length: > 0 } secret)
                {
                    Host.Secrets.Save(SecretName(p), secret);
                    Host.Secrets.Delete(name);
                }
                Attach(CreateLink(p, SecretOf(p), false));
                Save();
                Host.Activity.Info(LogSource, $"Moved your {AppName} setting into the connection list as \"{p.Name}\".");
            }
        }
        catch (Exception ex)
        {
            Summary.SetProblem($"Cannot read Connections/{Path.GetFileName(_file)}. Fix or delete the file, then add your connection again.");
            Host.Activity.Error(LogSource, $"Cannot read Connections/{Path.GetFileName(_file)}: {ex.Message}");
        }
    }

    string? SecretOf(ConnectionProfile p) => SecretLabel == null ? null : Host.Secrets.Load(SecretName(p));

    void Attach(AppLink link)
    {
        link.Connection.StatusChanged += UpdateSummary;
        Links.Add(link);
        Selected ??= link;
        Raise(nameof(IsEmpty));
        RefreshMarks();
    }

    void Save() => AtomicFile.WriteJson(_file, new Stored(_defaultId, Links.Select(l => l.Profile).ToList()));

    /// <summary>Connects everything set to connect on startup.</summary>
    internal void Start()
    {
        foreach (var link in Links.Where(l => l.Profile.AutoConnect)) link.Start();
    }

    public AppLink? Find(string name) => Links.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Which connection a step uses: the forced one, then the one it names, then the default.</summary>
    public AppLink? Pick(string? name)
    {
        if (_forcedId != null && Links.FirstOrDefault(l => l.Profile.Id == _forcedId) is { } forced) return forced;
        if (!string.IsNullOrWhiteSpace(name)) return Find(name);
        return Links.FirstOrDefault(IsDefault);
    }

    async Task RouteAsync(string kind, Dictionary<string, string> args, CancellationToken ct)
    {
        var name = args.GetValueOrDefault("connection");
        var link = Pick(name);
        if (link == null)
            throw new StepException(Links.Count == 0
                ? $"Add a connection in Connections > {AppName} before running this step."
                : $"There is no {AppName} connection named \"{name}\". Check the name on Connections > {AppName}, or leave it empty for the default.");
        var execute = link.Execute ?? throw new StepException($"{AppName} connection \"{link.Name}\" is not connected. Open Connections > {AppName} and press Connect.");
        await execute(kind, args, ct);
    }

    void UpdateSummary()
    {
        var on = Links.Where(l => l.Connection.IsOn).ToList();
        if (on.Count == 0) { Summary.SetOff(); return; }
        var problem = on.FirstOrDefault(l => l.Connection.Phase == ConnectionPhase.Problem);
        if (problem != null) { Summary.SetProblem(problem.Connection.Problem ?? "", on.Count > 1 ? problem.Name : problem.Connection.Detail); return; }
        if (on.Any(l => l.Connection.Phase == ConnectionPhase.Connecting)) { Summary.SetConnecting(on.Count > 1 ? $"{on.Count} connections" : on[0].Connection.Detail); return; }
        Summary.SetConnected(on.Count > 1 ? $"{on.Count} connections" : on[0].Connection.Detail);
    }

    // ---- Changes (the dialog and menus call these; tests call them directly) ----

    /// <summary>Checks a name, address and port the way the edit dialog does. Null when fine.</summary>
    public string? Check(ConnectionProfile p, AppLink? editing)
    {
        if (string.IsNullOrWhiteSpace(p.Name)) return "Give the connection a name, like Stream PC.";
        if (Links.Any(l => l != editing && string.Equals(l.Name, p.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
            return $"There is already a connection named {p.Name.Trim()}. Names must be different, because steps use them.";
        if (Uri.CheckHostName(p.Host) == UriHostNameType.Unknown)
            return "Enter the address of the PC running " + AppName + ", like 127.0.0.1 for this PC or 192.168.1.20 for another one.";
        if (p.Port is < 1 or > 65535) return $"Enter a port between 1 and 65535. {AppName} usually uses {DefaultPort}.";
        if (p.RetrySeconds is < 1 or > 3600) return "Retry every 1 to 3600 seconds.";
        return null;
    }

    /// <summary>A connection was added here: Settings > Platforms turns this app on.</summary>
    public event Action? ConnectionAdded;

    /// <summary>Adds a connection and connects it right away when it is set to connect on startup.</summary>
    public AppLink AddConnection(ConnectionProfile profile, string? secret)
    {
        if (Check(profile, null) is { } error) throw new ArgumentException(error);
        profile = profile with { Name = profile.Name.Trim(), Host = profile.Host.Trim() };
        if (SecretLabel != null && !string.IsNullOrEmpty(secret)) Host.Secrets.Save(SecretName(profile), secret);
        var link = CreateLink(profile, secret, false);
        Attach(link);
        Selected = link;
        ConnectionAdded?.Invoke();
        Save();
        Host.Activity.Info(LogSource, $"Added the {AppName} connection \"{profile.Name}\".");
        if (profile.AutoConnect) link.Start();
        return link;
    }

    /// <summary>Saves edits. An empty secret keeps the saved one. Reconnects when it was running.</summary>
    public async Task UpdateConnectionAsync(AppLink link, ConnectionProfile profile, string? secret)
    {
        if (Check(profile, link) is { } error) throw new ArgumentException(error);
        profile = profile with { Id = link.Profile.Id, Name = profile.Name.Trim(), Host = profile.Host.Trim() };
        var reconnect = link.IsRunning;
        if (SecretLabel != null && !string.IsNullOrEmpty(secret))
        {
            Host.Secrets.Save(SecretName(profile), secret);
            link.UseSecret(secret);
        }
        link.Profile = profile;
        link.Connection.Rename(profile.Name);
        Save();
        if (reconnect) await link.RestartAsync();
    }

    public async Task DeleteConnectionAsync(AppLink link)
    {
        await link.StopAsync();
        link.Connection.StatusChanged -= UpdateSummary;
        Links.Remove(link);
        if (SecretLabel != null) Host.Secrets.Delete(SecretName(link.Profile));
        if (_defaultId == link.Profile.Id) _defaultId = null;
        if (_forcedId == link.Profile.Id) _forcedId = null;
        if (Selected == link) Selected = Links.FirstOrDefault();
        RefreshMarks();
        Save();
        Raise(nameof(IsEmpty));
        UpdateSummary();
        Host.Activity.Info(LogSource, $"Deleted the {AppName} connection \"{link.Name}\".");
    }

    public void SetAutoConnect(AppLink link, bool on) { link.Profile = link.Profile with { AutoConnect = on }; Save(); }
    public void SetReconnect(AppLink link, bool on) { link.Profile = link.Profile with { Reconnect = on }; Save(); }

    public void MakeDefault(AppLink link)
    {
        _defaultId = link.Profile.Id;
        RefreshMarks();
        Save();
        Host.Activity.Info(LogSource, $"Steps without a connection name now use \"{link.Name}\".");
    }

    /// <summary>Sends every step to this connection, whatever it names, until Cuetra restarts. Again to stop.</summary>
    public void ToggleForce(AppLink link)
    {
        _forcedId = IsForced(link) ? null : link.Profile.Id;
        RefreshMarks();
        Host.Activity.Info(LogSource, _forcedId == null
            ? $"Steps use their own {AppName} connection again."
            : $"Every {AppName} step now goes to \"{link.Name}\" until Cuetra restarts.");
    }

    /// <summary>
    /// Connects once with these settings, without saving them and without firing any triggers, then disconnects.
    /// </summary>
    public async Task<(bool Ok, string Text)> TestAsync(ConnectionProfile profile, string? secret, AppLink? editing = null, TimeSpan? limit = null)
    {
        if (string.IsNullOrEmpty(secret) && editing != null) secret = SecretOf(editing.Profile);
        await using var probe = CreateLink(profile with { Reconnect = false }, secret, quiet: true);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        probe.Connection.StatusChanged += () => { if (probe.Connection.Phase is ConnectionPhase.Connected or ConnectionPhase.Problem) done.TrySetResult(); };
        probe.Start();
        try { await done.Task.WaitAsync(limit ?? TimeSpan.FromSeconds(12)); }
        catch (TimeoutException) { return (false, $"No answer from {AppName} at {probe.Address}. Check the address, the port and the firewall on that PC."); }
        return probe.Connection.Phase == ConnectionPhase.Connected
            ? (true, $"It works: {probe.Connection.Detail}.")
            : (false, (probe.Connection.Problem ?? "").Replace(" Reconnect is off, so Cuetra stopped trying. Press Connect to try again.", ""));
    }

    // ---- Menus and the edit dialog ----

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row is AppLink link ? new List<MenuEntry>
    {
        link.IsRunning
            ? new MenuEntry("Disconnect", link.Disconnect, Glyphs.Plug)
            : new MenuEntry("Connect", link.Connect, Glyphs.Plug),
        new MenuEntry("Test connection", new AsyncCommand(async () => {
            var (ok, text) = await TestAsync(link.Profile, null, link);
            Host.Activity.Info(LogSource, $"Test of \"{link.Name}\": {text}");
            _ui?.ShowDialog(new ConfirmDialog(ok ? "Connection works" : "Connection failed", text, "OK"));
        }, ex => Host.Activity.Error(LogSource, ex.Message))),
        MenuEntry.Separator,
        new MenuEntry("Edit...", new RelayCommand(() => OpenEditor(link))),
        new MenuEntry("Delete", new RelayCommand(() => ConfirmDelete(link))),
        MenuEntry.Separator,
        new MenuEntry("Connect on startup", new RelayCommand(() => SetAutoConnect(link, !link.Profile.AutoConnect)), isChecked: link.Profile.AutoConnect),
        new MenuEntry("Reconnect when it drops", new RelayCommand(() => SetReconnect(link, !link.Profile.Reconnect)), isChecked: link.Profile.Reconnect),
        new MenuEntry("Default for steps", new RelayCommand(() => MakeDefault(link)), isChecked: IsDefault(link)),
        new MenuEntry("Send all steps here until restart", new RelayCommand(() => ToggleForce(link)), isChecked: IsForced(link)),
        MenuEntry.Separator,
        new MenuEntry("Copy name", new RelayCommand(() => _ui?.CopyText(link.Name))),
    } : null;

    /// <summary>The right-click menu for the page: add a connection.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => [new MenuEntry("Add connection...", Add, "\uE710")];

    public IReadOnlyList<MenuEntry>? ListMenu(string key) => key == "connections"
        ? [new MenuEntry("Add connection...", Add, "\uE710")]
        : null;

    public ICommand EditSelected => new RelayCommand(() => { if (Selected != null) OpenEditor(Selected); });

    void ConfirmDelete(AppLink link)
    {
        var confirm = new ConfirmDialog("Delete connection", $"Delete \"{link.Name}\"? Steps that name it will stop working until you add a connection with the same name.", "Delete");
        _ui?.ShowDialog(confirm);
        if (confirm.Accepted) _ = DeleteConnectionAsync(link);
    }

    void OpenEditor(AppLink? link)
    {
        var dialog = new ConnectionDialog(this, link);
        if (_ui == null) return;
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        if (link == null) AddConnection(dialog.Result!, dialog.Secret);
        else _ = UpdateConnectionAsync(link, dialog.Result!, dialog.Secret).ContinueWith(t =>
            Host.Activity.Error(LogSource, t.Exception!.GetBaseException().Message), TaskContinuationOptions.OnlyOnFaulted);
    }

    public async ValueTask DisposeAsync()
    {
        _control.Execute = null;
        foreach (var link in Links.ToList()) await link.StopAsync().ConfigureAwait(false);
    }
}

/// <summary>Add or edit one connection. Test checks the settings without saving them.</summary>
public sealed class ConnectionDialog : DialogViewModel, ISecretField
{
    readonly ConnectionsPage _page;
    readonly AppLink? _editing;
    string _name, _host, _port, _retry, _testResult = "", _testLevel = "idle";
    bool _autoConnect, _reconnect;

    public ConnectionDialog(ConnectionsPage page, AppLink? editing)
    {
        _page = page;
        _editing = editing;
        var p = editing?.Profile ?? new ConnectionProfile
        {
            Name = page.Links.Count == 0 ? page.AppName : $"{page.AppName} {page.Links.Count + 1}",
            Port = page.DefaultPort,
        };
        _name = p.Name;
        _host = p.Host;
        _port = p.Port.ToString();
        _retry = p.RetrySeconds.ToString();
        _autoConnect = p.AutoConnect;
        _reconnect = p.Reconnect;
        Test = new AsyncCommand(TestAsync, ex => { TestResult = ex.Message; TestLevel = "error"; });
    }

    public override string Title => _editing == null ? $"Add {_page.AppName} connection" : $"Edit {_editing.Name}";
    public override string OkText => _editing == null ? "Add" : "Save";
    public override double Width => 500;

    public ConnectionsPage Page => _page;
    public string Name { get => _name; set => Set(ref _name, value); }
    public string Host { get => _host; set => Set(ref _host, value); }
    public string Port { get => _port; set => Set(ref _port, value); }
    public string RetrySeconds { get => _retry; set => Set(ref _retry, value); }
    public bool AutoConnect { get => _autoConnect; set => Set(ref _autoConnect, value); }
    public bool Reconnect { get => _reconnect; set => Set(ref _reconnect, value); }
    /// <summary>Typed into the password box. Empty keeps the saved one.</summary>
    public string Secret { get; set; } = "";
    public bool HasSecret => _page.SecretLabel != null;
    public string SecretHint => _editing != null && HasSecret ? _page.SecretHint + " Leave empty to keep the saved one." : _page.SecretHint;
    public string TestResult { get => _testResult; private set => Set(ref _testResult, value); }
    public string TestLevel { get => _testLevel; private set => Set(ref _testLevel, value); }
    public ICommand Test { get; }

    public ConnectionProfile? Result { get; private set; }

    ConnectionProfile? Build()
    {
        if (!int.TryParse(Port.Trim(), out var port)) port = -1;
        if (!int.TryParse(RetrySeconds.Trim(), out var retry)) retry = -1;
        var p = (_editing?.Profile ?? new ConnectionProfile()) with
        {
            Name = Name.Trim(), Host = Host.Trim(), Port = port, RetrySeconds = retry,
            AutoConnect = AutoConnect, Reconnect = Reconnect,
        };
        Error = _page.Check(p, _editing);
        return Error == null ? p : null;
    }

    async Task TestAsync()
    {
        if (Build() is not { } p) return;
        TestLevel = "warn";
        TestResult = "Testing...";
        var (ok, text) = await _page.TestAsync(p, Secret, _editing);
        TestLevel = ok ? "ok" : "error";
        TestResult = text;
    }

    protected override bool TryAccept()
    {
        Result = Build();
        return Result != null;
    }
}
