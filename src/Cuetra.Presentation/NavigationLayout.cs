namespace Cuetra.Presentation;

/// <summary>
/// Settings > Navigation: which places and pages the menu shows. A hidden place or page leaves the rail,
/// the tabs and the menus, but still opens from Ctrl+K and from links, so nothing is lost. Platform pages
/// follow Settings > Platforms, so there is one switch for each platform, not two. Saved in preferences.json
/// as keys: a place's title ("Rewards"), or place and page ("Connections/Discord"). NavigationMoves carries
/// the keys over when a page moves.
/// </summary>
public sealed class NavigationLayout
{
    readonly HashSet<string> _hidden = new(StringComparer.OrdinalIgnoreCase);
    readonly VisiblePlatforms _platforms;
    Action<IReadOnlyCollection<string>>? _save;

    public NavigationLayout(VisiblePlatforms platforms)
    {
        _platforms = platforms;
        platforms.Changed += () => Changed?.Invoke();
    }

    /// <summary>Called once the preferences are read.</summary>
    public void Load(IEnumerable<string>? hidden, Action<IReadOnlyCollection<string>> save)
    {
        _save = save;
        _hidden.Clear();
        foreach (var key in hidden ?? Array.Empty<string>()) if (!string.IsNullOrWhiteSpace(key)) _hidden.Add(key.Trim());
    }

    public event Action? Changed;

    public static string KeyOf(NavNode node) => node.Parent is { } p ? $"{p.Title}/{node.Title}" : node.Title;

    public bool IsHidden(string key) => _hidden.Contains(key);

    void SetHidden(string key, bool hidden)
    {
        if (hidden ? !_hidden.Add(key) : !_hidden.Remove(key)) return;
        _save?.Invoke(_hidden.ToList());
        Changed?.Invoke();
    }

    /// <summary>What the streamer chose for this entry, before looking at its place.</summary>
    public bool IsOn(NavNode node) => node.Pinned || (node.PlatformId is { } id ? _platforms.IsOn(id)
        : !_hidden.Contains(KeyOf(node)) && (node.NeedsPlatform is not { } needs || _platforms.IsOn(needs)));

    /// <summary>
    /// Shows or hides a place or page. Pinned entries cannot be hidden. A platform page turns its
    /// platform on or off; the last platform stays on. Returns what to tell the streamer when it was refused.
    /// </summary>
    public string? SetOn(NavNode node, bool on)
    {
        if (node.Pinned) return on ? null : $"{node.Title} always shows.";
        if (node.PlatformId is { } id)
            return _platforms.Set(id, on) || _platforms.IsOn(id) == on ? null : "Keep at least one platform on.";
        SetHidden(KeyOf(node), !on);
        return null;
    }

    /// <summary>Shows every place and page again. Platforms stay as Settings > Platforms has them.</summary>
    public void Reset()
    {
        if (_hidden.Count == 0) return;
        _hidden.Clear();
        _save?.Invoke(_hidden.ToList());
        Changed?.Invoke();
    }

    public int HiddenCount => _hidden.Count;

    /// <summary>
    /// Brings the menu in line with the choices: sets IsShown on every place and page, rebuilds each place's
    /// tabs, and puts each group's caption on its first place that shows. A place with no shown page is hidden,
    /// except Connections, which has a page of its own.
    /// </summary>
    public void Apply(IEnumerable<NavNode> places)
    {
        NavGroup? group = null;
        foreach (var place in places)
        {
            foreach (var page in place.Children) page.IsShown = IsOn(page);
            var tabs = place.Children.Where(p => p.IsShown).ToList();
            if (!place.Tabs.SequenceEqual(tabs))
            {
                place.Tabs.Clear();
                foreach (var t in tabs) place.Tabs.Add(t);
            }
            place.IsShown = IsOn(place) && (!place.HasChildren || place.IsHub || tabs.Count > 0);
            place.Caption = place.IsShown && place.Group != group ? place.Group : null;
            place.HasDivider = place.HasCaption && group is not null;
            if (place.IsShown) group = place.Group;
        }
    }
}

/// <summary>One page row inside a place in Settings > Navigation.</summary>
public sealed class NavPageSwitch(NavNode node, NavigationLayout layout, Action<string?> say) : ObservableObject
{
    public NavNode Node => node;
    public string Title => node.Title;
    public string Glyph => node.Glyph;
    public bool CanHide => !node.Pinned;
    public string? Note => node.Pinned ? "Always shows" : node.PlatformId is not null ? "Same as Settings > Platforms"
        : node.NeedsPlatform is { } needs ? $"Needs {VisiblePlatforms.All.First(p => p.Id == needs).Label} on in Settings > Platforms" : null;

    public bool On
    {
        get => layout.IsOn(node);
        set
        {
            if (value == layout.IsOn(node)) return;
            var refused = layout.SetOn(node, value);
            say(refused ?? (value ? $"{node.Title} shows again." : $"{node.Title} is hidden. It still opens from Ctrl+K."));
            Raise();
        }
    }

    internal void Refresh() => Raise(nameof(On));
}

/// <summary>One place row in Settings > Navigation: a switch, and a chevron that lists its pages.</summary>
public sealed class NavPlaceSwitch : ObservableObject
{
    readonly NavNode _node;
    readonly NavigationLayout _layout;
    readonly Action<string?> _say;
    bool _expanded;

    public NavPlaceSwitch(NavNode node, NavigationLayout layout, Action<string?> say)
    {
        _node = node; _layout = layout; _say = say;
        Pages = node.Children.Select(c => new NavPageSwitch(c, layout, say)).ToList();
        ToggleExpanded = new RelayCommand(() => IsExpanded = !IsExpanded);
    }

    public NavNode Node => _node;
    public string Title => _node.Title;
    public string Glyph => _node.Glyph;
    public string? Drawing => _node.Drawing;
    public bool CanHide => !_node.Pinned;
    /// <summary>A place with one page has one switch, not two that do the same.</summary>
    public bool HasPages => Pages.Count > 1;
    public IReadOnlyList<NavPageSwitch> Pages { get; }

    /// <summary>"4 pages", or "2 of 4 pages" with some hidden. A place with one page names it, unless they share a name.</summary>
    public string Line
    {
        get
        {
            if (_node.Pinned) return "Always shows";
            if (Pages.Count == 0) return "One page";
            if (Pages.Count == 1) return Pages[0].Title;
            var on = Pages.Count(p => p.On);
            return on == Pages.Count ? $"{Pages.Count} pages" : $"{on} of {Pages.Count} pages";
        }
    }

    public bool On
    {
        get => _layout.IsOn(_node);
        set
        {
            if (value == _layout.IsOn(_node)) return;
            var refused = _layout.SetOn(_node, value);
            _say(refused ?? (value ? $"{_node.Title} shows again." : $"{_node.Title} is hidden. It still opens from Ctrl+K."));
            Raise();
        }
    }

    public bool IsExpanded { get => _expanded; set => Set(ref _expanded, value); }
    public RelayCommand ToggleExpanded { get; }

    internal void Refresh()
    {
        Raise(nameof(On));
        Raise(nameof(Line));
        foreach (var p in Pages) p.Refresh();
    }
}
