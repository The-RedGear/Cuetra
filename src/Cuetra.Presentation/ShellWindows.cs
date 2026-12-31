namespace Cuetra.Presentation;

/// <summary>
/// Open in new window: right-click a place or page in the left menu to give it a window of its own, to keep
/// beside the main window or on another screen. The page stays live there while the main window shows others.
/// </summary>
public sealed partial class ShellViewModel : IRowMenus
{
    public const double PageWindowWidth = 1100, PageWindowHeight = 760;

    /// <summary>Pages open in a window of their own right now.</summary>
    readonly HashSet<PageViewModel> _inWindows = new();

    /// <summary>The right-click menu of a place or page in the left menu.</summary>
    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row is NavNode node
        ? [MenuEntry.Do("Open in new window", () => OpenInWindow(node), Glyphs.Window)]
        : null;

    /// <summary>The page a menu entry opens: a page itself, or a place's last opened page.</summary>
    static NavNode PageOf(NavNode node) =>
        node.HasChildren && !node.IsHub ? node.LastOpened is { IsShown: true } last ? last : node.Tabs.FirstOrDefault() ?? node.Children[0] : node;

    /// <summary>"Cuetra: Commands" or "Cuetra: Overlays, PNG Tuber".</summary>
    internal static string WindowTitleOf(NavNode page) =>
        page.Parent is { } place && !ReferenceEquals(place, page) ? $"Cuetra: {place.Title}, {page.Title}" : $"Cuetra: {page.Title}";

    /// <summary>Gives a page a window of its own, or brings its window to the front.</summary>
    internal void OpenInWindow(NavNode node)
    {
        var page = PageOf(node);
        var vm = page.Page;
        if (!_ui.ShowWindow(vm, WindowTitleOf(page), PageWindowWidth, PageWindowHeight, () => WindowClosed(vm))) return;
        if (_inWindows.Add(vm) && !ReferenceEquals(vm, Current)) vm.OnShown();
    }

    /// <summary>A page's own window closed: it keeps going only if the main window shows it.</summary>
    internal void WindowClosed(PageViewModel page)
    {
        if (!_inWindows.Remove(page)) return;
        if (!ReferenceEquals(page, Current)) page.OnHidden();
    }

    /// <summary>True while a page has a window of its own.</summary>
    public bool IsInWindow(PageViewModel page) => _inWindows.Contains(page);
}
