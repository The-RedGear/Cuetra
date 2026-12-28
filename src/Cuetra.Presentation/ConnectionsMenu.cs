using System.Collections.ObjectModel;

namespace Cuetra.Presentation;

/// <summary>One row in the top bar's Connections menu: what it is, where it stands, and the page that fixes it.</summary>
public sealed class ConnectionItem : ObservableObject
{
    readonly Func<bool> _inUse;
    bool _showGroup;

    /// <param name="inUse">True once the streamer has set this up (signed in, added a connection, turned it on). Only those show in the menu.</param>
    public ConnectionItem(string group, string glyph, string? letter, string tile, PlatformStatus status, NavNode target, Func<bool> inUse)
    {
        Group = group; Glyph = glyph; Letter = letter; Tile = tile; Status = status; Target = target;
        _inUse = inUse;
        status.StatusChanged += () =>
        {
            Raise(nameof(Line)); Raise(nameof(Headline)); Raise(nameof(Level)); Raise(nameof(Title));
        };
    }

    /// <summary>Platforms, Stream apps or Services. The first row shown of each group carries it as a heading.</summary>
    public string Group { get; }
    public bool ShowGroup { get => _showGroup; internal set => Set(ref _showGroup, value); }
    public string Glyph { get; }
    /// <summary>A letter on the platform's color (T, Y, K, D), or null for an icon on a gray tile.</summary>
    public string? Letter { get; }
    public bool HasLetter => Letter is not null;
    public string Tile { get; }
    public PlatformStatus Status { get; }
    public NavNode Target { get; }
    public bool InUse => _inUse();

    public string Title => Status.Name;
    public string Headline => Status.Headline;
    public string Level => Status.Level;
    /// <summary>What is wrong and what to do, else where it is connected, else "Not connected right now".</summary>
    public string Line => Status.Problem is { Length: > 0 } p ? p : Status.Detail.Length > 0 ? Status.Detail : "Not connected right now";
}

/// <summary>
/// The top bar's Connections button and its menu: every platform, stream app and service the streamer uses,
/// with its status, a count of what is connected, and Refresh, which reconnects everything that is switched on.
/// Anything never set up stays out of the menu; the Connections page lists it.
/// </summary>
public sealed class ConnectionsMenu : ObservableObject
{
    readonly IReadOnlyList<ConnectionItem> _all;
    readonly Func<Task<IReadOnlyList<string>>> _refresh;
    readonly Action _check;
    string _count = "", _level = "idle", _note = "", _summary = "";
    bool _open, _refreshing;

    public ConnectionsMenu(IEnumerable<ConnectionItem> items, Func<Task<IReadOnlyList<string>>> refresh, Action check, Action<NavNode> go, Action openAll)
    {
        _all = items.ToList();
        _refresh = refresh;
        _check = check;
        Open = new RelayCommand(p => { if (p is ConnectionItem c) { IsOpen = false; go(c.Target); } });
        OpenAll = new RelayCommand(() => { IsOpen = false; openAll(); });
        Toggle = new RelayCommand(() => IsOpen = !IsOpen);
        Refresh = new AsyncCommand(_ => RefreshAsync(), ex => { IsRefreshing = false; Note = "Refresh failed: " + ex.Message; });
        Update();
    }

    /// <summary>What the menu shows: only connections in use, in a fixed order.</summary>
    public ObservableCollection<ConnectionItem> Items { get; } = new();
    public bool IsEmpty => Items.Count == 0;

    /// <summary>"3 of 4": connected out of in use. "None" when nothing is set up.</summary>
    public string Count { get => _count; private set => Set(ref _count, value); }
    /// <summary>The worst status of what is in use: error, warn, ok, or idle with nothing.</summary>
    public string Level { get => _level; private set => Set(ref _level, value); }
    /// <summary>For the button's tooltip and screen readers.</summary>
    public string Summary { get => _summary; private set => Set(ref _summary, value); }
    /// <summary>"Refreshed at 14:02", or what refresh is doing.</summary>
    public string Note { get => _note; private set => Set(ref _note, value); }

    public bool IsOpen
    {
        get => _open;
        set { if (Set(ref _open, value) && value) { _check(); Update(); } }
    }

    public bool IsRefreshing { get => _refreshing; private set { if (Set(ref _refreshing, value)) Raise(nameof(RefreshTip)); } }
    public string RefreshTip => IsRefreshing ? "Refreshing connections..." : "Refresh connections: reconnects everything you use";

    public RelayCommand Open { get; }
    public RelayCommand OpenAll { get; }
    public RelayCommand Toggle { get; }
    public AsyncCommand Refresh { get; }

    /// <summary>Picks the rows in use and sums them up. Call on the UI thread after any status change.</summary>
    public void Update()
    {
        var shown = _all.Where(i => i.InUse).ToList();
        if (!Items.SequenceEqual(shown))
        {
            Items.Clear();
            foreach (var i in shown) Items.Add(i);
            Raise(nameof(IsEmpty));
        }
        string? last = null;
        foreach (var i in shown) { i.ShowGroup = i.Group != last; last = i.Group; }

        var connected = shown.Count(i => i.Status.Phase == ConnectionPhase.Connected);
        Count = shown.Count == 0 ? "None" : $"{connected} of {shown.Count}";
        Level = shown.Count == 0 ? "idle"
            : shown.Any(i => i.Status.Phase == ConnectionPhase.Problem) ? "error"
            : connected < shown.Count ? "warn"
            : "ok";
        var problems = shown.Where(i => i.Status.Phase == ConnectionPhase.Problem).ToList();
        Summary = shown.Count == 0 ? "Nothing connected yet"
            : problems.Count == 1 ? $"{problems[0].Title}: problem"
            : problems.Count > 1 ? $"{problems.Count} connection problems"
            : connected == shown.Count ? (shown.Count == 1 ? $"{shown[0].Title} connected" : $"All {shown.Count} connected")
            : $"{connected} of {shown.Count} connected";
    }

    async Task RefreshAsync()
    {
        if (IsRefreshing) return;
        IsRefreshing = true;
        Note = "Refreshing...";
        var done = await _refresh();
        _check();
        IsRefreshing = false;
        Note = done.Count == 0 ? "Nothing to refresh yet" : $"Refreshed at {DateTime.Now:HH:mm}";
        Update();
    }
}
