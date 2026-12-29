using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;

namespace Cuetra.Presentation;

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

/// <summary>One filter button over the mixer: its name, how many inputs it would show, and whether it is the one picked.</summary>
public sealed class AudioFilterChip(string name, System.Windows.Input.ICommand pick) : ObservableObject
{
    int _count;
    bool _on;
    public string Name { get; } = name;
    public System.Windows.Input.ICommand Pick { get; } = pick;
    public int Count { get => _count; set => Set(ref _count, value); }
    public bool IsOn { get => _on; set => Set(ref _on, value); }
}

/// <summary>
/// Live: the control room. Scenes, an audio mixer, Go live and Record for the app you stream with, and
/// a feed of what just happened with what Cuetra did about it. Nothing reacted? Automate makes a
/// recipe for it. A recipe failed? Fix opens it.
/// A busy app sends many changes a second, so changes are gathered into one update, and a change
/// that only flips a state (the scene on air, a mute, a volume) updates that row instead of the list.
/// </summary>
public sealed class LiveRoomViewModel : PageViewModel, IPageMenu, IRowMenus, IListMenus, IDragRows
{
    const int MaxFeed = 60;
    /// <summary>Meters redraw about 15 times a second, however often the app sends levels.</summary>
    internal static readonly TimeSpan MeterTick = TimeSpan.FromMilliseconds(66);
    // Not worth a line: chat has its own window, and raw app events repeat what the named ones say.
    static readonly HashSet<string> Quiet = new(StringComparer.OrdinalIgnoreCase) { EventTypes.ChatMessage, "event", "vendor-event" };
    public static IReadOnlyList<string> AudioFilters { get; } = ["All", "In use", "Muted", "Hearing"];

    readonly AppSession _s;
    readonly IShellServices _ui;
    readonly ShellViewModel _shell;
    readonly ConnectionsPage[] _pages;
    readonly Dictionary<string, List<FeedRun>> _early = new();
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, AudioSource> _audioNews = new(StringComparer.Ordinal);
    int _refreshQueued, _audioQueued;
    AppLink? _app;
    string? _chosenId;
    string? _problem;
    string? _listId;
    LiveLooks? _looks;
    GroupedList<LiveSceneRow>? _scenes;
    GroupedList<LiveAudioRow>? _audio;
    List<LiveSceneRow> _sceneItems = [];
    List<LiveAudioRow> _audioItems = [];
    // What the lists were built from. Same lists from the app: update rows, do not build again.
    object? _builtScenes, _builtNested, _builtAudio;
    bool _builtNestingKnown, _scenesDirty, _audioDirty;
    string _sceneSearch = "", _audioSearch = "", _audioFilter = "All";
    // Level meters: on while Live is on screen, the switch is on and the app sends levels.
    bool _shown, _metersOn = true;
    Action<bool>? _saveMeters;
    AppLink? _metering;
    IDisposable? _ticker, _clock;
    double _pageWidth, _audioWidth;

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
        NewSceneCategory = new RelayCommand(() => _scenes?.NewCategory());
        NewAudioCategory = new RelayCommand(() => _audio?.NewCategory());
        PickAudioFilter = new RelayCommand(p => { if (p is string f) AudioFilter = f; });
        ClearSceneSearch = new RelayCommand(() => SceneSearch = "");
        ClearAudioSearch = new RelayCommand(() => AudioSearch = "");
        FilterChips = AudioFilters.Select(f => new AudioFilterChip(f, new RelayCommand(() => AudioFilter = f)) { IsOn = f == "All" }).ToList();

        foreach (var page in _pages)
        {
            page.Links.CollectionChanged += (_, e) =>
            {
                foreach (var link in e.NewItems?.OfType<AppLink>() ?? []) Watch(link);
                QueueRefresh();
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
    public AppLink? App { get => _app; private set { if (Set(ref _app, value)) { Raise(nameof(HasApp)); Raise(nameof(HasMixer)); Raise(nameof(ShowsMeters)); } } }
    public bool HasApp => _app is not null;
    /// <summary>The app reports levels, volume and monitoring (OBS).</summary>
    public bool HasMixer => _app?.HasMixer == true;
    /// <summary>The picker above the buttons, shown when more than one app is connected.</summary>
    public AppLink? PickedApp
    {
        get => _app;
        set { if (value is not null && !ReferenceEquals(value, _app)) { _chosenId = value.Profile.Id; Refresh(); } }
    }
    public bool HasManyApps => Apps.Count > 1;
    public string AppName => _app is null ? "" : _app.Name == AppTitle(_app) ? _app.Name : $"{_app.Name} ({AppTitle(_app)})";
    /// <summary>Scenes and audio as simple buttons, built when asked.</summary>
    public IReadOnlyList<SceneButton> Scenes => _app is not { } app ? [] : app.Scenes.Select(name => new SceneButton(name, name == app.Scene,
        new AsyncCommand(() => Do(() => app.SwitchSceneAsync(name)), Fail))).ToList();
    public IReadOnlyList<AudioButton> Audio => _app is not { } app ? [] : app.Audio.Select(a => new AudioButton(a.Name, a.Muted,
        new AsyncCommand(() => Do(() => app.ToggleMuteAsync(a)), Fail))).ToList();
    public bool HasAudio => _app?.Audio.Count > 0;
    public bool IsStreaming => _app?.Streaming == "Live";
    public bool IsRecording => _app?.Recording == "Recording";
    public string StreamText => IsStreaming ? "End stream" : "Go live";
    public string RecordText => IsRecording ? "Stop recording" : "Record";
    public IReadOnlyList<GuideItem> Guide { get; }
    public GroupedList<LiveSceneRow>? SceneList => _scenes;
    public GroupedList<LiveAudioRow>? AudioList => _audio;
    public IReadOnlyList<LiveSceneRow> SceneItems => _sceneItems;
    public IReadOnlyList<LiveAudioRow> AudioItems => _audioItems;
    public int SceneCount => _app?.Scenes.Count ?? 0;
    public int AudioCount => _audioItems.Count;
    public RelayCommand NewSceneCategory { get; }
    public RelayCommand NewAudioCategory { get; }
    /// <summary>Shown when the connected app cannot tell nested scenes apart.</summary>
    public string? NestingNote { get; private set; }
    public bool HasNestingNote => NestingNote is not null;

    /// <summary>Find a scene by name. While it has text, categories open and nested scenes show in the list.</summary>
    public string SceneSearch { get => _sceneSearch; set { if (Set(ref _sceneSearch, value ?? "")) { _scenesDirty = true; Refresh(); } } }
    public string AudioSearch { get => _audioSearch; set { if (Set(ref _audioSearch, value ?? "")) { _audioDirty = true; Refresh(); } } }
    public RelayCommand ClearSceneSearch { get; }
    public RelayCommand ClearAudioSearch { get; }
    /// <summary>All, In use, Muted or Hearing (monitored, so you hear it).</summary>
    public string AudioFilter
    {
        get => _audioFilter;
        set
        {
            if (!AudioFilters.Contains(value) || !Set(ref _audioFilter, value)) return;
            foreach (var chip in FilterChips) chip.IsOn = chip.Name == value;
            _audioDirty = true;
            Refresh();
        }
    }
    public RelayCommand PickAudioFilter { get; }
    /// <summary>The All, In use, Muted and Hearing buttons over the mixer, with how many each would show.</summary>
    public IReadOnlyList<AudioFilterChip> FilterChips { get; }
    public int InUseCount => _audioItems.Count(a => a.InUse);
    public int MutedCount => _audioItems.Count(a => a.Muted);
    public int HearingCount => _audioItems.Count(a => a.Hearing);

    /// <summary>The Level meters switch. Saved, and on by default.</summary>
    public bool MetersOn
    {
        get => _metersOn;
        set { if (Set(ref _metersOn, value)) { _saveMeters?.Invoke(value); Raise(nameof(ShowsMeters)); WatchMeters(); } }
    }
    public bool ShowsMeters => _metersOn && HasMixer;
    internal void LoadMeters(bool on, Action<bool> save)
    {
        _metersOn = on;
        _saveMeters = save;
        Raise(nameof(MetersOn));
        Raise(nameof(ShowsMeters));
        WatchMeters();
    }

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

    // ---- What tests watch ----

    /// <summary>How many times the scene list or the audio list was built from scratch.</summary>
    internal int ListBuilds;
    /// <summary>How many meter ticks moved a meter, and how many volumes went to the app.</summary>
    internal int MeterUpdates, VolumeSends;

    public override void OnShown()
    {
        _shown = true;
        WatchMeters();
        _clock ??= _ui.Every(TimeSpan.FromSeconds(1), RaiseTimes);
        RaiseTimes();
    }

    public override void OnHidden()
    {
        _shown = false;
        WatchMeters();
        _clock?.Dispose();
        _clock = null;
    }

    // ---- Stream and recording time ----

    public string StreamTime => Running(_app?.StreamingSince);
    public string RecordTime => Running(_app?.RecordingSince);
    public bool HasStreamTime => IsStreaming && _app?.StreamingSince is not null;
    public bool HasRecordTime => IsRecording && _app?.RecordingSince is not null;

    static string Running(DateTime? since)
    {
        if (since is not { } at) return "";
        var t = DateTime.UtcNow - at;
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}";
    }

    void RaiseTimes()
    {
        Raise(nameof(StreamTime));
        Raise(nameof(RecordTime));
        Raise(nameof(HasStreamTime));
        Raise(nameof(HasRecordTime));
    }

    // ---- Fitting the window ----

    /// <summary>The page's width, from the view. Narrow windows get narrower side columns, and below 900 the feed hides (Activity still has it).</summary>
    public double PageWidth
    {
        get => _pageWidth;
        set
        {
            if (Math.Abs(_pageWidth - value) < 1) return;
            _pageWidth = value;
            foreach (var n in new[] { nameof(PageWidth), nameof(ShowFeed), nameof(SceneColumnWidth), nameof(FeedColumnWidth) }) Raise(n);
        }
    }
    public bool ShowFeed => _pageWidth <= 0 || _pageWidth >= 900;
    public double SceneColumnWidth => _pageWidth is > 0 and < 1180 ? 240 : 300;
    public double FeedColumnWidth => _pageWidth is > 0 and < 1180 ? 220 : 260;
    /// <summary>The mixer's width, from the view. Narrow: each input takes two lines, with the meter and volume under its name.</summary>
    public double AudioWidth
    {
        get => _audioWidth;
        set
        {
            if (Math.Abs(_audioWidth - value) < 1) return;
            var was = WideStrips;
            _audioWidth = value;
            Raise(nameof(AudioWidth));
            if (was != WideStrips) Raise(nameof(WideStrips));
        }
    }
    public bool WideStrips => _audioWidth <= 0 || _audioWidth >= 620;

    static string AppTitle(AppLink link) => link switch
    {
        ObsLink => "OBS Studio",
        StreamlabsLink => "Streamlabs Desktop",
        _ => "Meld Studio",
    };

    void Watch(AppLink link)
    {
        link.PropertyChanged += OnLinkChanged;
        link.Connection.StatusChanged += QueueRefresh;
        link.AudioChanged += source =>
        {
            if (!ReferenceEquals(link, _app)) return;
            _audioNews[source.Name] = source;
            if (Interlocked.Exchange(ref _audioQueued, 1) == 0) _ui.Post(ApplyAudioNews);
        };
    }

    void OnLinkChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppLink.Scene) or nameof(AppLink.Scenes) or nameof(AppLink.Audio) or nameof(AppLink.Streaming)
            or nameof(AppLink.Recording) or nameof(AppLink.Profile) or nameof(AppLink.IsDefault)
            or nameof(AppLink.NestedScenes) or nameof(AppLink.NestingKnown) or nameof(AppLink.NestingReported))
            QueueRefresh();
    }

    /// <summary>One update for a burst of changes: the next one waits for the one already on its way.</summary>
    void QueueRefresh()
    {
        if (Interlocked.Exchange(ref _refreshQueued, 1) == 0)
            _ui.Post(() => { Volatile.Write(ref _refreshQueued, 0); Refresh(); });
    }

    /// <summary>Inputs that changed since the last update: each updates its own row.</summary>
    void ApplyAudioNews()
    {
        Volatile.Write(ref _audioQueued, 0);
        var changed = false;
        foreach (var name in _audioNews.Keys.ToList())
        {
            if (!_audioNews.TryRemove(name, out var source)) continue;
            foreach (var row in _audioItems) if (row.Name == name) { row.Source = source; changed = true; }
        }
        if (!changed) return;
        RaiseCounts();
        // A filter that depends on state (In use, Muted, Hearing) changes which rows show.
        if (_audioFilter != "All") { _audioDirty = true; Refresh(); }
    }

    void RaiseCounts()
    {
        foreach (var chip in FilterChips)
            chip.Count = chip.Name switch { "In use" => InUseCount, "Muted" => MutedCount, "Hearing" => HearingCount, _ => _audioItems.Count };
        Raise(nameof(InUseCount));
        Raise(nameof(MutedCount));
        Raise(nameof(HearingCount));
    }

    /// <summary>Which app Live controls: the one you picked, else the default connection of the first connected app.</summary>
    internal void Refresh()
    {
        var connected = _pages.SelectMany(p => p.Links.OrderByDescending(l => l.IsDefault)).Where(l => l.Connection.Phase == ConnectionPhase.Connected).ToList();
        if (!connected.SequenceEqual(Apps))
        {
            Apps.Clear();
            foreach (var link in connected) Apps.Add(link);
            Raise(nameof(HasManyApps));
        }
        App = connected.FirstOrDefault(l => l.Profile.Id == _chosenId) ?? connected.FirstOrDefault();
        var app = App;
        var rebound = BindLists(app);
        if (app is null || _looks is null || _scenes is null || _audio is null)
        {
            _sceneItems = [];
            _audioItems = [];
            _builtScenes = _builtNested = _builtAudio = null;
            NestingNote = null;
        }
        else
        {
            if (rebound || _scenesDirty || !ReferenceEquals(_builtScenes, app.Scenes) || !ReferenceEquals(_builtNested, app.NestedScenes) || _builtNestingKnown != app.NestingKnown)
                BuildScenes(app);
            else
                foreach (var row in _scenes.Rows.OfType<LiveSceneRow>()) row.IsCurrent = row.Name == app.Scene;
            if (rebound || _audioDirty || !ReferenceEquals(_builtAudio, app.Audio) && !SameInputs(app.Audio))
                BuildAudio(app);
            else
            {
                _builtAudio = app.Audio;
                foreach (var row in _audioItems)
                    if (app.Audio.FirstOrDefault(a => a.Name == row.Name) is { } source) row.Source = source;
            }
        }
        WatchMeters();
        RaiseCounts();
        foreach (var name in new[] { nameof(HasAudio), nameof(IsStreaming), nameof(IsRecording), nameof(StreamText), nameof(RecordText),
            nameof(AppName), nameof(PickedApp), nameof(SceneCount), nameof(AudioCount), nameof(NestingNote), nameof(HasNestingNote) }) Raise(name);
        RaiseTimes();
        if (rebound) foreach (var name in new[] { nameof(SceneList), nameof(AudioList), nameof(SceneItems), nameof(AudioItems), nameof(Scenes), nameof(Audio) }) Raise(name);
    }

    /// <summary>Same inputs in the same order as the rows: only their state changed.</summary>
    bool SameInputs(IReadOnlyList<AudioSource> audio)
    {
        if (_audioFilter != "All" || _audioSearch.Length > 0) return false;
        if (audio.Count != _audioItems.Count) return false;
        for (var i = 0; i < audio.Count; i++) if (audio[i].Name != _audioItems[i].Name) return false;
        return true;
    }

    /// <summary>A category, folder, icon or color changed: build both lists again.</summary>
    void Rebuild()
    {
        _scenesDirty = _audioDirty = true;
        Refresh();
    }

    /// <summary>True when Live now shows another connection (or none), so the lists start over.</summary>
    bool BindLists(AppLink? app)
    {
        if (app is null)
        {
            var had = _listId is not null;
            _listId = null;
            _looks = null;
            _scenes = null;
            _audio = null;
            return had;
        }
        if (_listId == app.Profile.Id && _looks is not null) return false;
        _listId = app.Profile.Id;
        var folder = _s.Host.Paths.Live;
        Directory.CreateDirectory(folder);
        _looks = new LiveLooks(LiveLooks.FileFor(folder, app.Profile.Id), _s.Host.Activity);
        _scenes = new GroupedList<LiveSceneRow>(new ListGroups(LiveLooks.GroupsFile(folder, app.Profile.Id, "scenes"), _s.Host.Activity),
            "scene", "scenes", _s, _ui, (row, group, folderName) => SaveScene(row.Name, group, folderName, LookOfScene(row.Name).Icon, LookOfScene(row.Name).Color),
            m => Problem = m, Rebuild)
        {
            Reorder = (row, other, after) => { Join(row, other, SaveScene, LookOfScene); _looks!.MoveScene(row.Name, other.Name, after, _sceneItems.Select(i => i.Name).ToList()); },
        };
        _audio = new GroupedList<LiveAudioRow>(new ListGroups(LiveLooks.GroupsFile(folder, app.Profile.Id, "audio"), _s.Host.Activity),
            "input", "inputs", _s, _ui, (row, group, folderName) => SaveAudio(row.Name, group, folderName, LookOfAudio(row.Name).Icon, LookOfAudio(row.Name).Color),
            m => Problem = m, Rebuild)
        {
            Reorder = (row, other, after) => { Join(row, other, SaveAudio, LookOfAudio); _looks!.MoveAudio(row.Name, other.Name, after, _audioItems.Select(i => i.Name).ToList()); },
        };
        return true;
    }

    /// <summary>Dropped next to another row: it also joins that row's category and folder.</summary>
    static void Join(IGroupedItem row, IGroupedItem other, Action<string, string?, string?, string?, string?> save, Func<string, LiveLook> lookOf)
    {
        if (string.Equals(row.Group, other.Group, StringComparison.OrdinalIgnoreCase) && string.Equals(row.Folder, other.Folder, StringComparison.OrdinalIgnoreCase)) return;
        var name = NameOf(row);
        var look = lookOf(name);
        save(name, Empty(other.Group), Empty(other.Folder), look.Icon, look.Color);
    }

    static string NameOf(IGroupedItem row) => row switch { LiveSceneRow s => s.Name, LiveAudioRow a => a.Name, _ => throw new ArgumentException("Not a Live row.") };
    static string? Empty(string s) => s.Length == 0 ? null : s;

    void BuildScenes(AppLink app)
    {
        ListBuilds++;
        _scenesDirty = false;
        _builtScenes = app.Scenes;
        _builtNested = app.NestedScenes;
        _builtNestingKnown = app.NestingKnown;
        _sceneItems = [];
        NestingNote = app.NestingReported && !app.NestingKnown
            ? AppTitle(app) + " cannot tell nested scenes apart. Group those scenes by hand." : null;

        var nestedKids = app.NestingKnown ? app.NestedScenes : new Dictionary<string, IReadOnlyList<string>>();
        _nestKids = app.NestingKnown && _sceneSearch.Trim().Length == 0 ? nestedKids : null;
        var nestedOnly = new HashSet<string>(nestedKids.Values.SelectMany(v => v), StringComparer.Ordinal);
        var search = _sceneSearch.Trim();
        foreach (var name in _looks?.SortScenes(app.Scenes) ?? app.Scenes)
        {
            if (search.Length > 0)
            {
                if (name.Contains(search, StringComparison.OrdinalIgnoreCase)) _sceneItems.Add(MakeScene(app, name, nested: false, LookOfScene(name)));
                continue;
            }
            var look = LookOfScene(name);
            if (app.NestingKnown && nestedOnly.Contains(name) && !Filed(look)) continue;
            _sceneItems.Add(MakeScene(app, name, nested: false, look));
        }
        _scenes!.Built = AddNested;
        _scenes.Build(_sceneItems, filtering: search.Length > 0);
        Raise(nameof(SceneItems));
    }

    /// <summary>A scene put in a category or folder, or given an icon or color, is listed where it was put, never also under another scene.</summary>
    static bool Filed(LiveLook look) => look.Group is not null || look.Folder is not null || look.Icon is not null || look.Color is not null;

    IReadOnlyDictionary<string, IReadOnlyList<string>>? _nestKids;
    readonly HashSet<string> _openNested = new(StringComparer.Ordinal);

    void AddNested()
    {
        if (_nestKids is { } kids && _app is { } app) InsertNested(app, kids);
    }

    /// <summary>Opens or closes the scenes listed under a scene.</summary>
    internal void ToggleNested(LiveSceneRow row)
    {
        if (!_openNested.Remove(row.Name)) _openNested.Add(row.Name);
        _scenes?.Redraw();
    }

    void BuildAudio(AppLink app)
    {
        ListBuilds++;
        _audioDirty = false;
        _builtAudio = app.Audio;
        var search = _audioSearch.Trim();
        var byName = app.Audio.GroupBy(a => a.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var ordered = _looks is null ? app.Audio : _looks.SortAudio(app.Audio.Select(a => a.Name)).Distinct(StringComparer.Ordinal).Select(n => byName[n]).ToList();
        _audioItems = ordered.Select(input => MakeAudio(app, input, LookOfAudio(input.Name))).ToList();
        var shown = _audioItems.Where(row => (search.Length == 0 || row.Name.Contains(search, StringComparison.OrdinalIgnoreCase)) && _audioFilter switch
        {
            "In use" => row.InUse,
            "Muted" => row.Muted,
            "Hearing" => row.Hearing,
            _ => true,
        }).ToList();
        _audio!.Build(shown, filtering: search.Length > 0 || _audioFilter != "All");
        Raise(nameof(AudioItems));
    }

    void InsertNested(AppLink app, IReadOnlyDictionary<string, IReadOnlyList<string>> kids)
    {
        var rows = _scenes!.Rows;
        var known = new HashSet<string>(app.Scenes, StringComparer.Ordinal);
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i] is not LiveSceneRow parent) continue;
            i = InsertKids(app, known, kids, rows, parent, i);
        }
    }

    int InsertKids(AppLink app, HashSet<string> known, IReadOnlyDictionary<string, IReadOnlyList<string>> kids, ObservableCollection<object> rows, LiveSceneRow parent, int at, HashSet<string>? seen = null)
    {
        seen ??= new HashSet<string>(StringComparer.Ordinal) { parent.Name };
        if (!kids.TryGetValue(parent.Name, out var nested) || nested.Count == 0) return at;
        var shown = nested.Where(c => known.Contains(c) && !seen.Contains(c) && !Filed(LookOfScene(c))).Distinct(StringComparer.Ordinal).ToList();
        parent.Kids = shown.Count;
        parent.KidsOpen = _openNested.Contains(parent.Name);
        if (!parent.KidsOpen) return at;
        foreach (var child in shown)
        {
            if (!seen.Add(child)) continue;
            var row = MakeScene(app, child, nested: true, LookOfScene(child));
            row.Indent = parent.Indent + 18;
            rows.Insert(++at, row);
            at = InsertKids(app, known, kids, rows, row, at, seen);
            seen.Remove(child);
        }
        return at;
    }

    LiveSceneRow MakeScene(AppLink app, string name, bool nested, LiveLook look) =>
        new(this, name, name == app.Scene, nested, look.Group ?? "", look.Folder ?? "", look.Color,
            ListLooks.Image(look.Icon, Glyphs.Live, _s),
            new AsyncCommand(() => Do(() => app.SwitchSceneAsync(name)), Fail));

    LiveAudioRow MakeAudio(AppLink app, AudioSource input, LiveLook look)
    {
        LiveAudioRow? row = null;
        row = new LiveAudioRow(this, input, app.HasMixer, look.Group ?? "", look.Folder ?? "", look.Color,
            ListLooks.Image(look.Icon, Glyphs.Speaker, _s),
            new AsyncCommand(() => Do(() => app.ToggleMuteAsync(row!.Source)), Fail),
            new AsyncCommand(p => Do(() => app.SetMonitorAsync(row!.Source, MonitorOf(p))), Fail));
        return row;
    }

    static AudioMonitor MonitorOf(object? choice) => choice switch
    {
        AudioMonitor m => m,
        "off" => AudioMonitor.Off,
        "monitor" => AudioMonitor.MonitorOnly,
        "both" => AudioMonitor.MonitorAndOutput,
        _ => throw new StepException($"Audio monitoring: \"{choice}\" is not a choice. Use off, monitor or both."),
    };

    /// <summary>
    /// The volume slider moved. Only the newest volume matters: while one is on its way to the app,
    /// later moves wait and only the last one is sent, so dragging never piles up requests.
    /// </summary>
    internal void QueueVolume(LiveAudioRow row, double db)
    {
        row.PendingDb = db;
        if (!row.Sending) _ = SendVolumeAsync(row);
    }

    async Task SendVolumeAsync(LiveAudioRow row)
    {
        var app = _app;
        if (app is null) { row.PendingDb = null; return; }
        row.Sending = true;
        try
        {
            while (row.PendingDb is double db)
            {
                row.PendingDb = null;
                VolumeSends++;
                Problem = null;
                await app.SetVolumeAsync(row.Source, db);
            }
        }
        catch (Exception ex)
        {
            row.PendingDb = null;
            Fail(ex);
        }
        finally
        {
            row.Sending = false;
            if (app.Audio.FirstOrDefault(a => a.Name == row.Name) is { } latest) row.Source = latest;
            row.RaiseVolume();
        }
    }

    // ---- Level meters ----

    /// <summary>Turns meters on or off to match: Live on screen, the switch on, and an app that sends levels.</summary>
    void WatchMeters()
    {
        var want = _shown && _metersOn && _app?.HasMixer == true ? _app : null;
        if (ReferenceEquals(want, _metering)) return;
        if (_metering is { } old) _ = TurnMeters(old, false);
        _metering = want;
        if (want is not null)
        {
            _ = TurnMeters(want, true);
            _ticker ??= _ui.Every(MeterTick, TickMeters);
        }
        else
        {
            _ticker?.Dispose();
            _ticker = null;
            foreach (var row in _audioItems) row.Silence();
        }
    }

    async Task TurnMeters(AppLink link, bool on)
    {
        try { await link.WatchMeters(on); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _s.Host.Activity.Warn("live", $"Live: could not turn level meters {(on ? "on" : "off")} for {link.Name} ({ex.Message}). They come back when it reconnects.");
        }
    }

    /// <summary>One meter frame: only rows on screen read their levels and redraw.</summary>
    internal void TickMeters()
    {
        if (_metering is not { } app) return;
        foreach (var row in _audioItems)
        {
            if (!row.OnScreen) continue;
            var (left, right) = app.Meters.Read(row.Name);
            if (row.ShowLevels(left, right)) MeterUpdates++;
        }
    }

    LiveLook LookOfScene(string name) => _looks?.Scene(name) ?? new LiveLook();
    LiveLook LookOfAudio(string name) => _looks?.Audio(name) ?? new LiveLook();

    void SaveScene(string name, string? group, string? folder, string? icon, string? color)
    {
        if (_looks is null) throw new InvalidOperationException("Connect a stream app first.");
        _looks.SetScene(name, group, folder, icon, color);
    }

    void SaveAudio(string name, string? group, string? folder, string? icon, string? color)
    {
        if (_looks is null) throw new InvalidOperationException("Connect a stream app first.");
        _looks.SetAudio(name, group, folder, icon, color);
    }

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row switch
    {
        LiveSceneRow scene when _scenes is not null => SceneMenu(scene),
        LiveAudioRow audio when _audio is not null => AudioMenu(audio),
        _ => null,
    };

    IReadOnlyList<MenuEntry> SceneMenu(LiveSceneRow scene) =>
        new[] { MenuEntry.Do("Switch to this scene", () => scene.Show.Execute(null), Glyphs.Live) }
            .Concat(_scenes!.ItemEntries(scene))
            .Concat(ListLooks.Entries(scene.Name, scene.Look, _sceneItems.Select(i => i.Look.Group), Glyphs.Live, _s, _ui,
                look => { SaveScene(scene.Name, look.Group, look.Folder, look.Icon, look.Color); Rebuild(); }, m => Problem = m, groupMenus: false).Skip(1))
            .ToArray();

    IReadOnlyList<MenuEntry> AudioMenu(LiveAudioRow audio)
    {
        var top = new List<MenuEntry> { MenuEntry.Do(audio.MuteText, () => audio.Toggle.Execute(null), audio.Muted ? Glyphs.Speaker : Glyphs.Mute) };
        if (audio.HasMixer)
            top.Add(MenuEntry.Sub("Monitor", Glyphs.Headphones,
                MenuEntry.Check("Off (only your stream hears it)", audio.MonitorOff, () => audio.SetMonitor.Execute("off")),
                MenuEntry.Check("Monitor only (only you hear it)", audio.MonitorOnly, () => audio.SetMonitor.Execute("monitor")),
                MenuEntry.Check("Monitor and output (both)", audio.MonitorAndOutput, () => audio.SetMonitor.Execute("both"))));
        return top
            .Concat(_audio!.ItemEntries(audio))
            .Concat(ListLooks.Entries(audio.Name, audio.Look, _audioItems.Select(i => i.Look.Group), Glyphs.Speaker, _s, _ui,
                look => { SaveAudio(audio.Name, look.Group, look.Folder, look.Icon, look.Color); Rebuild(); }, m => Problem = m, groupMenus: false).Skip(1))
            .ToArray();
    }

    public IReadOnlyList<MenuEntry>? ListMenu(string key) => key switch
    {
        "scenes" when _scenes is not null => _scenes.ListEntries().ToArray(),
        "audio" when _audio is not null => _audio.ListEntries()
            .Append(MenuEntry.Separator)
            .Append(MenuEntry.Check("Level meters", MetersOn, () => MetersOn = !MetersOn)).ToArray(),
        _ => null,
    };

    public bool CanDrag(object row) => row switch
    {
        LiveSceneRow { Nested: true } => false,
        LiveSceneRow => _scenes?.CanDrag(row) == true,
        LiveAudioRow => _audio?.CanDrag(row) == true,
        ListHeaderRow or ListFolderRow => _scenes?.CanDrag(row) == true || _audio?.CanDrag(row) == true,
        _ => false,
    };

    public DropPlace? DropAt(object dragged, object target, DropPlace wanted) => target is LiveSceneRow { Nested: true } ? null : dragged switch
    {
        LiveSceneRow => _scenes?.DropAt(dragged, target, wanted),
        LiveAudioRow => _audio?.DropAt(dragged, target, wanted),
        ListHeaderRow or ListFolderRow when SceneListHas(dragged) => _scenes?.DropAt(dragged, target, wanted),
        ListHeaderRow or ListFolderRow => _audio?.DropAt(dragged, target, wanted),
        _ => null,
    };

    public void Drop(object dragged, object target, DropPlace place)
    {
        if (dragged is LiveSceneRow || dragged is ListHeaderRow or ListFolderRow && SceneListHas(dragged))
            _scenes?.Drop(dragged, target, place);
        else _audio?.Drop(dragged, target, place);
    }

    bool SceneListHas(object row) => _scenes?.Rows.Contains(row) == true;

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
