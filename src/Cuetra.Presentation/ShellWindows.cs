namespace Cuetra.Presentation;

/// <summary>
/// Open in new window: right-click a place or page in the left menu to give its whole place a window of its own,
/// with the place's pages as tabs along the top, to keep beside the main window or on another screen. The page
/// on screen there stays live while the main window shows others.
/// </summary>
public sealed partial class ShellViewModel : IRowMenus
{
    public const double PageWindowWidth = 1100, PageWindowHeight = 760;

    /// <summary>Pages on screen in a window of their own right now.</summary>
    readonly HashSet<PageViewModel> _inWindows = new();

    /// <summary>The place windows open right now, by place, so asking again brings the same one forward.</summary>
    readonly Dictionary<NavNode, PlaceWindowPage> _placeWindows = new();

    /// <summary>The right-click menu of a place or page in the left menu.</summary>
    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row is NavNode node
        ? [MenuEntry.Do("Open in new window", () => OpenInWindow(node), Glyphs.Window)]
        : null;

    /// <summary>The page a menu entry opens: a page itself, or a place's last opened page.</summary>
    static NavNode PageOf(NavNode node) =>
        node.HasChildren && !node.IsHub ? node.LastOpened is { IsShown: true } last ? last : node.Tabs.FirstOrDefault() ?? node.Children[0] : node;

    /// <summary>The place a page sits in, when that place shows its pages as tabs. Null for a page on its own.</summary>
    static NavNode? PlaceOf(NavNode node)
    {
        var place = node.HasChildren && !node.IsHub ? node : node.Parent;
        return place is { IsHub: false } && place.Tabs.Count > 1 ? place : null;
    }

    /// <summary>"Cuetra: Commands" or "Cuetra: Overlays".</summary>
    internal static string WindowTitleOf(NavNode page) => $"Cuetra: {(PlaceOf(page) ?? page).Title}";

    /// <summary>Gives a page's place a window of its own on that page, or brings that window forward on it.</summary>
    internal void OpenInWindow(NavNode node)
    {
        var page = PageOf(node);
        if (PlaceOf(page) is not { } place)
        {
            var vm = page.Page;
            if (!_ui.ShowWindow(vm, WindowTitleOf(page), PageWindowWidth, PageWindowHeight, () => WindowClosed(vm))) return;
            if (_inWindows.Add(vm) && !ReferenceEquals(vm, Current)) vm.OnShown();
            return;
        }

        if (_placeWindows.TryGetValue(place, out var open))
        {
            open.ShowPage(page);
            _ui.ShowWindow(open, WindowTitleOf(place), PageWindowWidth, PageWindowHeight, () => { });   // brings it forward
            return;
        }
        var window = new PlaceWindowPage(place, page, WindowPageChanged);
        if (!_ui.ShowWindow(window, WindowTitleOf(place), PageWindowWidth, PageWindowHeight, () => PlaceWindowClosed(window))) return;
        _placeWindows[place] = window;
        WindowPageChanged(null, window.Current);
    }

    /// <summary>A place window moved to another of its tabs: the page it left keeps going only if the main window shows it.</summary>
    void WindowPageChanged(PageViewModel? before, PageViewModel after)
    {
        if (before is not null) WindowClosed(before);
        if (_inWindows.Add(after) && !ReferenceEquals(after, Current)) after.OnShown();
    }

    void PlaceWindowClosed(PlaceWindowPage window)
    {
        _placeWindows.Remove(window.Place);
        WindowClosed(window.Current);
    }

    /// <summary>A page left its own window: it keeps going only if the main window shows it.</summary>
    internal void WindowClosed(PageViewModel page)
    {
        if (!_inWindows.Remove(page)) return;
        if (!ReferenceEquals(page, Current)) page.OnHidden();
    }

    /// <summary>True while a page is on screen in a window of its own.</summary>
    public bool IsInWindow(PageViewModel page) => _inWindows.Contains(page);
}

/// <summary>A place in a window of its own: its pages as tabs along the top, and the picked page under them.</summary>
public sealed class PlaceWindowPage : PageViewModel
{
    readonly Action<PageViewModel?, PageViewModel> _changed;
    PlaceWindowTab _picked;

    internal PlaceWindowPage(NavNode place, NavNode page, Action<PageViewModel?, PageViewModel> changed)
    {
        Place = place;
        _changed = changed;
        Tabs = place.Tabs.Select(t => new PlaceWindowTab(t, this)).ToList();
        _picked = Tabs.FirstOrDefault(t => ReferenceEquals(t.Node, page)) ?? Tabs[0];
        _picked.IsSelected = true;
    }

    public NavNode Place { get; }
    public override string Title => Place.Title;
    public IReadOnlyList<PlaceWindowTab> Tabs { get; }
    public PageViewModel Current => _picked.Node.Page;

    /// <summary>Shows one of the place's pages here. A page not in this place is left alone.</summary>
    public void ShowPage(NavNode page)
    {
        if (Tabs.FirstOrDefault(t => ReferenceEquals(t.Node, page)) is { } tab) Pick(tab);
    }

    internal void Pick(PlaceWindowTab tab)
    {
        if (ReferenceEquals(tab, _picked)) return;
        var before = Current;
        _picked.IsSelected = false;
        _picked = tab;
        tab.IsSelected = true;
        // Canvas and Widgets are one page: the tab picks which side it shows.
        if (Current is CanvasesPage canvases) canvases.ShowArea(widgets: tab.Node.Title == "Widgets");
        Raise(nameof(Current));
        _changed(before, Current);
    }
}

/// <summary>One page's tab along the top of a place window.</summary>
public sealed class PlaceWindowTab : ObservableObject
{
    bool _selected;

    internal PlaceWindowTab(NavNode node, PlaceWindowPage window)
    {
        Node = node;
        Show = new RelayCommand(() => window.Pick(this));
    }

    public NavNode Node { get; }
    public string Title => Node.Title;
    public RelayCommand Show { get; }
    public bool IsSelected { get => _selected; internal set => Set(ref _selected, value); }
}
