using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;

namespace Cuetra.Presentation;

/// <summary>A chip at the top of the Event Feed: one kind of event, or one platform. Off hides those lines.</summary>
public sealed class FeedFilter : ObservableObject
{
    readonly Action _changed;
    bool _on = true;

    public FeedFilter(string key, string title, Action changed)
    {
        Key = key;
        Title = title;
        _changed = changed;
    }

    /// <summary>"kind:raid" or "platform:twitch": what is saved when the chip is off.</summary>
    public string Key { get; }
    public string Title { get; }

    public bool IsOn
    {
        get => _on;
        set { if (Set(ref _on, value)) _changed(); }
    }

    /// <summary>Sets the chip from the saved preferences without saving it again.</summary>
    internal void Load(bool on) => Set(ref _on, on, nameof(IsOn));
}

/// <summary>One line in the Event Feed: what happened, who, when, and the buttons for it.</summary>
public sealed class FeedLine : ObservableObject, IHasMenu
{
    readonly Func<FeedLine, IReadOnlyList<MenuEntry>> _menu;
    IReadOnlyList<QuickButton> _actions = Array.Empty<QuickButton>();

    internal FeedLine(ShowEvent ev, Func<FeedLine, IReadOnlyList<MenuEntry>> menu)
    {
        Event = ev;
        _menu = menu;
        Kind = ChatEvents.Kind(ev.Type);
        Headline = ChatEvents.Headline(ev);
        Platform = Kind == "reward" ? Data(ev, "platform") : ev.Source;
        Detail = Kind == "reward" ? Data(ev, "rewardInput") : ev.Text ?? "";
        Glyph = Kind switch { "raid" => Glyphs.People, "follow" => "\uEB51", "money" => Glyphs.Coin, "membership" => "\uE716", "reward" => "\uE8B9", _ => Glyphs.Star };
    }

    public ShowEvent Event { get; }
    public string Id => Event.Id;
    public DateTimeOffset At => Event.At;
    public string Author => Event.Actor?.DisplayName ?? "Someone";

    /// <summary>sub, raid, money, membership, follow, reward or other: picks the color and the filter chip.</summary>
    public string Kind { get; }
    public string Glyph { get; }
    public string Headline { get; }
    public string Detail { get; }
    public bool HasDetail => Detail.Length > 0;
    public string Platform { get; }
    public string PlatformLetter => Platform.ToLowerInvariant() switch { "twitch" => "T", "youtube" => "Y", "kick" => "K", "" => "", _ => Platform[..1].ToUpperInvariant() };
    public bool IsSimulated => Event.Simulated;

    string _time = "";
    /// <summary>"21:04" today, "Dec 26 21:04" before today.</summary>
    public string Time { get => _time; internal set => Set(ref _time, value); }

    /// <summary>The hover buttons: your On an event quick actions, then Shout out on a Twitch raid.</summary>
    public IReadOnlyList<QuickButton> Actions { get => _actions; internal set => Set(ref _actions, value); }

    public IReadOnlyList<MenuEntry> BuildMenu() => _menu(this);

    static string Data(ShowEvent ev, string key) =>
        ev.Data.TryGetValue(key, out var v) && v is not null ? Convert.ToString(v, CultureInfo.InvariantCulture) ?? "" : "";
}

/// <summary>
/// The Event Feed window, like Streamer.bot's: every sub, raid, cheer, follow and redemption the
/// Chat window's Events tab shows, newest first, with chips to hide kinds and platforms. It starts
/// with the saved chat history, so it is not empty after a restart.
/// </summary>
public sealed class EventFeedViewModel : PageViewModel, IPageMenu
{
    public const string WindowTitle = "Cuetra Event Feed";

    /// <summary>The kinds, in the order the chips show.</summary>
    public static readonly IReadOnlyList<(string Kind, string Title)> Kinds = new[]
    {
        ("sub", "Subs"), ("raid", "Raids"), ("money", "Cheers and tips"), ("membership", "Members"),
        ("follow", "Follows"), ("reward", "Redemptions"), ("other", "Other"),
    };

    readonly AppSession _s;
    readonly IShellServices _ui;
    readonly List<FeedLine> _all = new();
    Action<IReadOnlyCollection<string>>? _saveHidden;
    string _search = "";
    string? _error, _notice;
    bool _loading;

    public EventFeedViewModel(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        foreach (var (kind, title) in Kinds) KindFilters.Add(new FeedFilter("kind:" + kind, title, FiltersChanged));
        foreach (var p in VisiblePlatforms.All) PlatformFilters.Add(new FeedFilter("platform:" + p.Id, p.Label, FiltersChanged));
        RefreshPlatformChips();
        s.Platforms.Changed += () => ui.Post(() => { RefreshPlatformChips(); Rebuild(); });

        // The saved history first: events from before a restart are back.
        foreach (var e in s.Host.Chat.Lines)
            if (e.Event is { } ev && ChatEvents.Eligible(ev.Source, ev.Type)) _all.Add(ToLine(ev));
        Rebuild();

        s.Host.Bus.Subscribe("event-feed", (ev, _) =>
        {
            if (ChatEvents.Eligible(ev.Source, ev.Type)) ui.Post(() => Add(ToLine(ev)));
            return Task.CompletedTask;
        });
        s.Host.Chat.HistoryCleared += () => ui.Post(() => { _all.Clear(); Rebuild(); });
        // Simulate chat plays events too, and takes them away when it goes off, as in the Chat window.
        s.Host.Chat.SimulatedEvent += ev => { if (ChatEvents.Eligible(ev.Source, ev.Type)) ui.Post(() => Add(ToLine(ev))); };
        // A long simulation pushes real events out of this list, so when it ends the list is read again from chat history.
        s.Host.Chat.SimulatedRemoved += gone => ui.Post(() =>
        {
            if (gone.All)
            {
                _all.Clear();
                foreach (var e in s.Host.Chat.Lines)
                    if (e.Event is { Simulated: false } ev && ChatEvents.Eligible(ev.Source, ev.Type)) _all.Add(ToLine(ev));
                Rebuild();
            }
            else if (_all.RemoveAll(l => gone.Covers(l.Event.Id, l.IsSimulated)) > 0) Rebuild();
        });
        // Chat settings decide which events go to the Events tab, and so here too.
        s.Host.Look.Changed += () => ui.Post(Redraw);
        s.Host.RecipesReloaded += _ => ui.Post(RefreshActions);
        s.Host.Runtime.RecipesLoaded += () => ui.Post(RefreshActions);

        Clear = new RelayCommand(() => { _all.Clear(); Rebuild(); });
        ShowAll = new RelayCommand(() =>
        {
            _loading = true;
            foreach (var f in KindFilters.Concat(PlatformFilters)) f.IsOn = true;
            _search = "";
            Raise(nameof(Search));
            _loading = false;
            FiltersChanged();
        });
        ClearSearch = new RelayCommand(() => Search = "");
    }

    public override string Title => "Event Feed";

    /// <summary>Newest first.</summary>
    public ResettableCollection<FeedLine> Lines { get; } = new();
    public ObservableCollection<FeedFilter> KindFilters { get; } = new();
    /// <summary>Only the platforms turned on in Settings > Platforms.</summary>
    public ObservableCollection<FeedFilter> PlatformFilters { get; } = new();
    public IEnumerable<FeedFilter> ShownPlatformFilters => PlatformFilters.Where(f => _s.Platforms.IsOn(f.Key["platform:".Length..]));
    public bool HasPlatformChips => _s.Platforms.Several;

    public RelayCommand Clear { get; }
    public RelayCommand ShowAll { get; }
    public RelayCommand ClearSearch { get; }

    public string? Error { get => _error; private set => Set(ref _error, value); }
    public string? Notice { get => _notice; private set => Set(ref _notice, value); }

    /// <summary>Finds a name, a reward or what they said.</summary>
    public string Search
    {
        get => _search;
        set { if (Set(ref _search, value ?? "")) Rebuild(); }
    }

    /// <summary>"12 events", or "3 of 12 events" while chips or the search hide some.</summary>
    public string CountText
    {
        get
        {
            var total = _all.Count(InFeed);
            var noun = total == 1 ? "event" : "events";
            return Lines.Count == total ? $"{total} {noun}" : $"{Lines.Count} of {total} {noun}";
        }
    }

    public bool IsEmpty => Lines.Count == 0;
    public string EmptyText => _all.Any(InFeed)
        ? "Nothing matches. Turn a chip back on or clear the search."
        : "No events yet. Subs, raids, cheers, follows and redemptions show here as they happen.";
    public bool AnyHidden => KindFilters.Concat(ShownPlatformFilters).Any(f => !f.IsOn) || _search.Length > 0;

    /// <summary>Called once the preferences are read: which chips are off, and where to save that.</summary>
    public void LoadHidden(IEnumerable<string>? hidden, Action<IReadOnlyCollection<string>> save)
    {
        var off = (hidden ?? Array.Empty<string>()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var f in KindFilters.Concat(PlatformFilters)) f.Load(!off.Contains(f.Key));
        _saveHidden = save;
        Rebuild();
    }

    void FiltersChanged()
    {
        if (_loading) return;
        _saveHidden?.Invoke(KindFilters.Concat(PlatformFilters).Where(f => !f.IsOn).Select(f => f.Key).ToList());
        Rebuild();
    }

    void RefreshPlatformChips()
    {
        Raise(nameof(ShownPlatformFilters));
        Raise(nameof(HasPlatformChips));
    }

    FeedLine ToLine(ShowEvent ev)
    {
        var line = new FeedLine(ev, MenuFor);
        line.Time = TimeText(ev.At, _s.Host.Look.Settings, DateTimeOffset.Now);
        line.Actions = ActionsFor(line);
        return line;
    }

    /// <summary>The time on a line: the clock as Chat settings show it (24 hours when chat shows none), with the date before today.</summary>
    public static string TimeText(DateTimeOffset at, ChatLookSettings s, DateTimeOffset now)
    {
        var local = at.ToLocalTime();
        var clock = local.ToString(s.TimeStamps == "12h" ? "h:mm tt" : "HH:mm", CultureInfo.InvariantCulture);
        return local.Date == now.ToLocalTime().Date ? clock : local.ToString("MMM d", CultureInfo.InvariantCulture) + " " + clock;
    }

    bool InFeed(FeedLine l) => ChatEvents.InFeed(_s.Host.Look.Settings, l.Event.Source, l.Event.Type);

    bool Visible(FeedLine l)
    {
        if (!InFeed(l)) return false;
        if (KindFilters.FirstOrDefault(f => f.Key == "kind:" + l.Kind) is { IsOn: false }) return false;
        var platform = l.Platform.ToLowerInvariant();
        // A platform hidden in Settings > Platforms has no chip, and its chip state does not hide anything.
        if (_s.Platforms.IsOn(platform) && PlatformFilters.FirstOrDefault(f => f.Key == "platform:" + platform) is { IsOn: false }) return false;
        if (_search.Length == 0) return true;
        return l.Headline.Contains(_search, StringComparison.OrdinalIgnoreCase)
            || l.Author.Contains(_search, StringComparison.OrdinalIgnoreCase)
            || l.Detail.Contains(_search, StringComparison.OrdinalIgnoreCase);
    }

    void Add(FeedLine line)
    {
        _all.Add(line);
        while (_all.Count > ChatHub.KeptLines) _all.RemoveAt(0);
        if (Visible(line))
        {
            Lines.Insert(0, line);
            while (Lines.Count > ChatHub.KeptLines) Lines.RemoveAt(Lines.Count - 1);
        }
        RaiseCounts();
    }

    void Rebuild()
    {
        Lines.Reset(_all.Where(Visible).Reverse());
        RaiseCounts();
    }

    void RaiseCounts()
    {
        Raise(nameof(CountText));
        Raise(nameof(IsEmpty));
        Raise(nameof(EmptyText));
        Raise(nameof(AnyHidden));
    }

    void Redraw()
    {
        var settings = _s.Host.Look.Settings;
        var now = DateTimeOffset.Now;
        foreach (var l in _all) l.Time = TimeText(l.At, settings, now);
        Rebuild();
    }

    void RefreshActions()
    {
        foreach (var l in _all) l.Actions = ActionsFor(l);
    }

    // ---- Buttons and menus, like an event line in the Chat window ----

    QuickButton Button(QuickAction q, ShowEvent ev) =>
        new(q.Label, IconImage.Resolve(q.Icon, _s.Host.Icons), q.Color, QuickButton.QuickCommand(() => RunQuick(q, ev, null), ex => _ui.Post(() => Error = ex.Message))) { IsQuick = true };

    async Task RunQuick(QuickAction q, ShowEvent ev, Actor? viewer)
    {
        Error = null;
        Notice = null;
        var r = await QuickActions.RunAsync(_s.Host.Runtime, q, viewer: viewer, clicked: viewer is null ? ev : null, onSimulated: ev.Simulated);
        _ui.Post(() => { if (r.Success) Notice = null; else Error = $"{q.Label} failed: {r.Error}"; });
    }

    async Task RunSlash(string line, string platform, bool simulated)
    {
        Error = null;
        Notice = null;
        try
        {
            var r = await _s.Host.Slash.RunAsync(line, new[] { platform }, simulated ? SlashFrom.SimulatedLine : SlashFrom.RealLine);
            _ui.Post(() => { if (r.Ok) Notice = r.Quiet ? null : r.Message; else Error = r.Message; });
        }
        catch (Exception ex) { _ui.Post(() => Error = ex.Message); }
    }

    bool IsTwitchRaid(ShowEvent ev) => ev.Source == "twitch" && ev.Actor is not null && ev.Type.Contains("raid");

    IReadOnlyList<QuickButton> ActionsFor(FeedLine line)
    {
        var ev = line.Event;
        var list = QuickActions.For(_s.Host.Runtime, QuickActions.Event).Where(q => q.On(ev.Source) && !q.Collapsed).Select(q => Button(q, ev)).ToList();
        if (IsTwitchRaid(ev))
        {
            var who = ev.Actor!;
            list.Add(new QuickButton($"Shout out {who.DisplayName}", new IconImage("shoutout", "\uE789", null), null,
                new AsyncCommand(() => RunSlash($"/shoutout {who.Login}", "twitch", ev.Simulated), ex => _ui.Post(() => Error = ex.Message))));
        }
        return list;
    }

    /// <summary>Right-click on a line: your On an event quick actions (collapsed ones first), your On a viewer ones for who did it, then copy.</summary>
    IReadOnlyList<MenuEntry> MenuFor(FeedLine line)
    {
        var ev = line.Event;
        var list = new List<MenuEntry>();
        var quick = QuickActions.For(_s.Host.Runtime, QuickActions.Event).Where(q => q.On(ev.Source)).OrderBy(q => !q.Collapsed).ToList();
        foreach (var q in quick)
            list.Add(MenuEntry.Quick(q.Label, () => _ = RunQuick(q, ev, null), IconImage.Resolve(q.Icon, _s.Host.Icons), q.Color));
        if (ev.Actor is { } who)
        {
            var viewer = QuickActions.For(_s.Host.Runtime, QuickActions.Viewer).Where(q => q.On(ev.Source)).OrderBy(q => !q.Collapsed).ToList();
            if (viewer.Count > 0 && quick.Count > 0) list.Add(MenuEntry.Separator);
            foreach (var q in viewer)
                list.Add(MenuEntry.Quick(q.Label, () => _ = RunQuick(q, ev, who), IconImage.Resolve(q.Icon, _s.Host.Icons), q.Color));
            if (viewer.Count > 0 || quick.Count > 0) list.Add(MenuEntry.Separator);
            if (IsTwitchRaid(ev))
                list.Add(MenuEntry.Do($"Shout out {who.DisplayName}", () => _ = RunSlash($"/shoutout {who.Login}", "twitch", ev.Simulated), "\uE789"));
        }
        else if (quick.Count > 0) list.Add(MenuEntry.Separator);
        list.Add(MenuEntry.Do("Copy line", () => _ui.CopyText(line.HasDetail ? $"{line.Headline}: {line.Detail}" : line.Headline), Glyphs.Copy));
        list.Add(MenuEntry.Do("Copy name", () => _ui.CopyText(line.Author), Glyphs.Copy, ev.Actor is not null));
        list.Add(MenuEntry.Separator);
        list.Add(MenuEntry.Do($"Hide {KindTitle(line.Kind).ToLowerInvariant()}", () => HideKind(line.Kind), Glyphs.Filter));
        list.Add(MenuEntry.Do("Clear the view", () => Clear.Execute(null), Glyphs.Clear));
        return list;
    }

    static string KindTitle(string kind) => Kinds.FirstOrDefault(k => k.Kind == kind).Title ?? "Other";

    void HideKind(string kind)
    {
        if (KindFilters.FirstOrDefault(f => f.Key == "kind:" + kind) is { } f) f.IsOn = false;
    }

    /// <summary>Right-click on the feed itself.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Show every kind and platform", () => ShowAll.Execute(null), Glyphs.Filter, AnyHidden),
        MenuEntry.Do("Clear the view", () => Clear.Execute(null), Glyphs.Clear),
    };
}
