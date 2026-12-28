using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

public sealed record SceneButton(string Name, bool IsCurrent, ICommand Show);

public sealed record AudioButton(string Name, bool Muted, ICommand Toggle)
{
    public string State => Muted ? "Muted" : "On";
}

/// <summary>A recipe that ran because of a feed entry.</summary>
public sealed record FeedRun(string RunId, string RecipeId, string RecipeName, RunState State, string? Error)
{
    public bool Failed => State == RunState.Failed;
    public string Text => State switch
    {
        RunState.Failed => $"{RecipeName} failed: {Error}",
        RunState.Queued => $"{RecipeName} is waiting in its queue",
        RunState.Running => $"{RecipeName} is running",
        RunState.Stopped => $"{RecipeName} stopped",
        RunState.Cancelled => $"{RecipeName} was cancelled",
        _ => $"{RecipeName} ran",
    };
}

/// <summary>Something that just happened on stream, and what Cuetra did about it.</summary>
public sealed class FeedEntry : ObservableObject
{
    readonly List<FeedRun> _runs = new();

    public FeedEntry(ShowEvent ev, string title, string glyph)
    {
        Event = ev;
        Title = title;
        Glyph = glyph;
        Detail = string.Join(": ", new[] { TipEvents.Line(ev) ?? ev.Actor?.DisplayName, ev.Text }.Where(t => !string.IsNullOrWhiteSpace(t)));
        Time = ev.At.ToLocalTime().ToString("t");
    }

    public ShowEvent Event { get; }
    public string Title { get; }
    public string Glyph { get; }
    public string Detail { get; }
    public string Time { get; }
    public bool Simulated => Event.Simulated;
    public IReadOnlyList<FeedRun> Runs => _runs;
    public bool HasRuns => _runs.Count > 0;
    public FeedRun? Failed => _runs.FirstOrDefault(r => r.Failed);
    public bool CanFix => Failed is not null;
    /// <summary>Nothing reacted, so offer to make a recipe for it.</summary>
    public bool CanAutomate => _runs.Count == 0;
    public string Outcome => _runs.Count == 0 ? "No recipe for this yet" : string.Join(" · ", _runs.Select(r => r.Text));
    public ICommand? Automate { get; init; }
    public ICommand? Fix { get; init; }

    internal void Update(FeedRun run)
    {
        var at = _runs.FindIndex(r => r.RunId == run.RunId);
        if (at >= 0) _runs[at] = run; else _runs.Add(run);
        foreach (var name in new[] { nameof(Runs), nameof(HasRuns), nameof(Failed), nameof(CanFix), nameof(CanAutomate), nameof(Outcome) }) Raise(name);
    }
}

/// <summary>
/// Live: the control room. Scenes, audio, Go live and Record for the app you stream with, and a
/// feed of what just happened with what Cuetra did about it. Nothing reacted? Automate makes a
/// recipe for it. A recipe failed? Fix opens it.
/// </summary>
public sealed class LiveRoomViewModel : PageViewModel, IPageMenu
{
    const int MaxFeed = 60;
    // Not worth a line: chat has its own window, and raw app events repeat what the named ones say.
    static readonly HashSet<string> Quiet = new(StringComparer.OrdinalIgnoreCase) { EventTypes.ChatMessage, "event", "vendor-event" };

    readonly AppSession _s;
    readonly IShellServices _ui;
    readonly ShellViewModel _shell;
    readonly ConnectionsPage[] _pages;
    readonly Dictionary<string, List<FeedRun>> _early = new();
    AppLink? _app;
    string? _chosenId;
    string? _problem;

    public LiveRoomViewModel(AppSession s, IShellServices ui, ShellViewModel shell, IReadOnlyList<GuideItem> guide)
    {
        _s = s;
        _ui = ui;
        _shell = shell;
        Guide = guide;
        _pages = new ConnectionsPage[] { s.Obs, s.Streamlabs, s.Meld };
        ToggleStream = new AsyncCommand(ToggleStreamAsync, Fail);
        ToggleRecord = new AsyncCommand(ToggleRecordAsync, Fail);
        OpenConnections = new RelayCommand(() => shell.OpenConnections.Execute(null));
        Choose = new RelayCommand(p => { if (p is AppLink link) { _chosenId = link.Profile.Id; Refresh(); } });

        foreach (var page in _pages)
        {
            page.Links.CollectionChanged += (_, e) =>
            {
                foreach (var link in e.NewItems?.OfType<AppLink>() ?? []) Watch(link);
                ui.Post(Refresh);
            };
            foreach (var link in page.Links) Watch(link);
        }
        s.Host.Bus.Subscribe("live room", (ev, _) => { if (Shows(ev)) ui.Post(() => Add(ev)); return Task.CompletedTask; });
        s.Host.Runtime.History.Changed += run => { if (run.EventId is not null) ui.Post(() => Track(run)); };
        s.Host.Runtime.History.Cleared += () => ui.Post(() => _early.Clear());
        Refresh();
    }

    public override string Title => "Live";

    /// <summary>The right-click menu for this page.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Open chat in a window", () => _shell.OpenChat.Execute(null), Glyphs.Window),
        MenuEntry.Do("Try a recipe without going live", () => _shell.Go(_shell.Find("Recipes")), Glyphs.Play),
        MenuEntry.Separator,
        MenuEntry.Do("Open Connections", () => OpenConnections.Execute(null), Glyphs.Link),
    };
    public override string Subtitle => "Your show, right now.";

    // ---- The app you stream with ----

    public ObservableCollection<AppLink> Apps { get; } = new();
    public AppLink? App { get => _app; private set { if (Set(ref _app, value)) Raise(nameof(HasApp)); } }
    public bool HasApp => _app is not null;
    /// <summary>The picker above the buttons, shown when more than one app is connected.</summary>
    public AppLink? PickedApp
    {
        get => _app;
        set { if (value is not null && !ReferenceEquals(value, _app)) { _chosenId = value.Profile.Id; Refresh(); } }
    }
    public bool HasManyApps => Apps.Count > 1;
    public string AppName => _app is null ? "" : _app.Name == AppTitle(_app) ? _app.Name : $"{_app.Name} ({AppTitle(_app)})";
    public IReadOnlyList<SceneButton> Scenes { get; private set; } = [];
    public IReadOnlyList<AudioButton> Audio { get; private set; } = [];
    public bool HasAudio => Audio.Count > 0;
    public bool IsStreaming => _app?.Streaming == "Live";
    public bool IsRecording => _app?.Recording == "Recording";
    public string StreamText => IsStreaming ? "End stream" : "Go live";
    public string RecordText => IsRecording ? "Stop recording" : "Record";
    public IReadOnlyList<GuideItem> Guide { get; }

    /// <summary>The last thing that went wrong with a button here, in words a streamer can act on.</summary>
    public string? Problem { get => _problem; private set { if (Set(ref _problem, value)) Raise(nameof(HasProblem)); } }
    public bool HasProblem => _problem is not null;

    public ICommand ToggleStream { get; }
    public ICommand ToggleRecord { get; }
    public ICommand OpenConnections { get; }
    public ICommand Choose { get; }

    // ---- Just happened ----

    public ObservableCollection<FeedEntry> Feed { get; } = new();
    public bool FeedEmpty => Feed.Count == 0;

    static string AppTitle(AppLink link) => link switch
    {
        ObsLink => "OBS Studio",
        StreamlabsLink => "Streamlabs Desktop",
        _ => "Meld Studio",
    };

    void Watch(AppLink link)
    {
        link.PropertyChanged += OnLinkChanged;
        link.Connection.StatusChanged += () => _ui.Post(Refresh);
    }

    void OnLinkChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppLink.Scene) or nameof(AppLink.Scenes) or nameof(AppLink.Audio) or nameof(AppLink.Streaming)
            or nameof(AppLink.Recording) or nameof(AppLink.Profile) or nameof(AppLink.IsDefault))
            _ui.Post(Refresh);
    }

    /// <summary>Which app Live controls: the one you picked, else the default connection of the first connected app.</summary>
    internal void Refresh()
    {
        var connected = _pages.SelectMany(p => p.Links.OrderByDescending(l => l.IsDefault)).Where(l => l.Connection.Phase == ConnectionPhase.Connected).ToList();
        if (!connected.SequenceEqual(Apps))
        {
            Apps.Clear();
            foreach (var link in connected) Apps.Add(link);
        }
        App = connected.FirstOrDefault(l => l.Profile.Id == _chosenId) ?? connected.FirstOrDefault();
        var app = App;
        Scenes = app is null ? [] : app.Scenes.Select(name => new SceneButton(name, name == app.Scene,
            new AsyncCommand(() => Do(() => app.SwitchSceneAsync(name)), Fail))).ToList();
        Audio = app is null ? [] : app.Audio.Select(a => new AudioButton(a.Name, a.Muted,
            new AsyncCommand(() => Do(() => app.ToggleMuteAsync(a)), Fail))).ToList();
        foreach (var name in new[] { nameof(Scenes), nameof(Audio), nameof(HasAudio), nameof(IsStreaming), nameof(IsRecording),
            nameof(StreamText), nameof(RecordText), nameof(HasManyApps), nameof(AppName), nameof(PickedApp) }) Raise(name);
    }

    async Task Do(Func<Task> action)
    {
        Problem = null;
        await action();
    }

    void Fail(Exception ex)
    {
        Problem = ex.Message;
        _s.Host.Activity.Error("live", $"Live: {ex.Message}");
    }

    Task ToggleStreamAsync()
    {
        var app = _app ?? throw new StepException("Connect OBS, Streamlabs Desktop or Meld Studio first.");
        var ending = IsStreaming;
        var confirm = ending
            ? new ConfirmDialog("End stream", $"End your stream in {AppTitle(app)}? Viewers will see you go offline.", "End stream")
            : new ConfirmDialog("Go live", $"Start streaming in {AppTitle(app)}? You will be live for everyone.", "Go live");
        _ui.ShowDialog(confirm);
        if (!confirm.Accepted) return Task.CompletedTask;
        return Do(app.ToggleStreamAsync);
    }

    Task ToggleRecordAsync()
    {
        var app = _app ?? throw new StepException("Connect OBS, Streamlabs Desktop or Meld Studio first.");
        return Do(app.ToggleRecordAsync);
    }

    // ---- Feed ----

    internal static bool Shows(ShowEvent ev) => !Quiet.Contains(ev.Type) && ev.Source != "timer";

    void Add(ShowEvent ev)
    {
        var info = Catalog.TriggerFor(new Trigger { Kind = TriggerKind.Event, Source = ev.Source, Type = ev.Type });
        var title = info is not null && info.Type != "*" ? info.Title : Humanize(ev.Type);
        FeedEntry? entry = null;
        entry = new FeedEntry(ev, title, GlyphFor(ev))
        {
            Automate = new RelayCommand(() => AutomateEvent(entry!)),
            Fix = new RelayCommand(() => { if (entry!.Failed is { } run) _shell.OpenRecipe(run.RecipeId, edit: true); }),
        };
        if (_early.Remove(ev.Id, out var runs)) foreach (var run in runs) entry.Update(run);
        Feed.Insert(0, entry);
        while (Feed.Count > MaxFeed) Feed.RemoveAt(Feed.Count - 1);
        Raise(nameof(FeedEmpty));
    }

    /// <summary>Runs can be queued before their event reaches the feed, so early ones wait here.</summary>
    void Track(RunRecord record)
    {
        var run = new FeedRun(record.RunId, record.RecipeId, record.RecipeName, record.State, record.Error);
        if (Feed.FirstOrDefault(f => f.Event.Id == record.EventId) is { } entry) { entry.Update(run); return; }
        if (!_early.TryGetValue(record.EventId!, out var list)) _early[record.EventId!] = list = new();
        var at = list.FindIndex(r => r.RunId == run.RunId);
        if (at >= 0) list[at] = run; else list.Add(run);
        if (_early.Count > 200) _early.Remove(_early.Keys.First());
    }

    /// <summary>A new recipe that fires on this kind of event. It starts turned off, and opens so you can add steps.</summary>
    internal void AutomateEvent(FeedEntry entry)
    {
        var store = _s.Host.Store;
        var recipe = store.Create($"When {entry.Title.ToLowerInvariant()}", null, _s.Host.Runtime.Recipes.Select(r => r.Id));
        recipe.Triggers.Add(new Trigger { Kind = TriggerKind.Event, Source = entry.Event.Source, Type = entry.Event.Type });
        store.Save(recipe);
        _s.Host.ReloadRecipes();
        _shell.OpenRecipe(recipe.Id, edit: true);
    }

    static string Humanize(string type)
    {
        var words = type.Replace('.', ' ').Replace('-', ' ').Replace('_', ' ').Trim();
        return words.Length == 0 ? "Event" : char.ToUpperInvariant(words[0]) + words[1..];
    }

    static string GlyphFor(ShowEvent ev) => ev.Source switch
    {
        "twitch" => Glyphs.Twitch,
        _ when TipEvents.Is(ev.Source, ev.Type) => Glyphs.Tips,
        "obs" or "slobs" or "streamlabs" or "meld" => Glyphs.Live,
        _ when ev.Type == EventTypes.Manual => Glyphs.Play,
        _ => Glyphs.Activity,
    };
}
