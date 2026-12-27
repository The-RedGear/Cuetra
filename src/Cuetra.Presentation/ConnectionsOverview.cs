using System.Collections.ObjectModel;

namespace Cuetra.Presentation;

/// <summary>
/// A card on Connections > Overview or Integrations: what it is, where it stands, and the page it opens.
/// A card for a Connections page shows while that page does; hiding one hides the other.
/// </summary>
public sealed class ConnectionCard : ObservableObject
{
    readonly NavigationLayout _layout;

    /// <param name="key">What Settings > Navigation saves. For a Connections page, its page key.</param>
    /// <param name="page">The Connections page the card stands for, or null when it opens a page elsewhere (Voice services).</param>
    public ConnectionCard(string glyph, string title, string line, NavNode target, PlatformStatus? status, NavigationLayout layout, NavNode? page = null, bool canHide = false)
    {
        Glyph = glyph; Title = title; Line = line; Target = target; Status = status; Page = page; CanHide = canHide;
        _layout = layout;
        Key = page is not null ? NavigationLayout.KeyOf(page) : "Connections/" + title;
        Hide = new RelayCommand(() => SetShown(false));
    }

    public string Key { get; }
    public string Glyph { get; }
    public string Title { get; }
    public string Line { get; }
    public NavNode Target { get; }
    public NavNode? Page { get; }
    public PlatformStatus? Status { get; }

    /// <summary>Integrations carry an X that hides the card (Settings > Navigation brings it back).</summary>
    public bool CanHide { get; }
    public RelayCommand Hide { get; }

    public bool IsShown => Page is not null ? _layout.IsOn(Page) : !_layout.IsHidden(Key);

    /// <summary>Returns what to tell the streamer when it was refused (the last platform).</summary>
    public string? SetShown(bool on) => Page is not null ? _layout.SetOn(Page, on) : Set(on);

    string? Set(bool on) { _layout.SetHidden(Key, !on); return null; }

    public override string ToString() => Title;
}

/// <summary>A group of cards with a heading: Platforms, Stream apps, Integrations, Webhooks and servers.</summary>
public sealed class ConnectionGroup : ObservableObject
{
    readonly IReadOnlyList<ConnectionCard> _all;

    public ConnectionGroup(string title, string text, IEnumerable<ConnectionCard> cards)
    {
        Title = title; Text = text;
        _all = cards.ToList();
        ShowHidden = new RelayCommand(() => { foreach (var c in _all.Where(c => !c.IsShown)) c.SetShown(true); });
        Refresh();
    }

    public string Title { get; }
    public string Text { get; }
    public IReadOnlyList<ConnectionCard> All => _all;
    public ObservableCollection<ConnectionCard> Cards { get; } = new();
    public int HiddenCount => _all.Count(c => !c.IsShown);
    public bool HasHidden => HiddenCount > 0;
    /// <summary>"2 hidden".</summary>
    public string HiddenText => $"{HiddenCount} hidden";
    public RelayCommand ShowHidden { get; }

    internal void Refresh()
    {
        var shown = _all.Where(c => c.IsShown).ToList();
        if (!Cards.SequenceEqual(shown))
        {
            Cards.Clear();
            foreach (var c in shown) Cards.Add(c);
        }
        Raise(nameof(HiddenCount)); Raise(nameof(HasHidden)); Raise(nameof(HiddenText));
    }

    public override string ToString() => Title;
}

/// <summary>Connections > Overview (every group) and Connections > Integrations (one group), as cards with live status.</summary>
public sealed class ConnectionsOverviewPage : PageViewModel, IPageMenu
{
    /// <summary>Opens Settings, where the Navigation section picks what shows.</summary>
    public Action? OpenNavigationSettings { get; set; }

    public IReadOnlyList<MenuEntry> PageMenu()
    {
        var hidden = Groups.Where(g => g.HasHidden).ToList();
        var menu = new List<MenuEntry>();
        if (hidden.Count > 0)
            menu.Add(MenuEntry.Do($"Show the hidden ones ({hidden.Sum(g => g.HiddenCount)})", () => { foreach (var g in hidden) g.ShowHidden.Execute(null); }, Glyphs.Reload));
        menu.Add(MenuEntry.Do("Pick what shows in the menu", () => OpenNavigationSettings?.Invoke(), Glyphs.Settings));
        return menu;
    }

    public ConnectionsOverviewPage(string title, string? subtitle, NavigationLayout layout)
    {
        Title = title;
        Subtitle = subtitle;
        layout.Changed += () => { foreach (var g in Groups) g.Refresh(); Raise(nameof(OneGroupWithHidden)); };
    }

    /// <summary>Called once the cards' pages exist.</summary>
    public void Fill(IEnumerable<ConnectionGroup> groups)
    {
        Groups = groups.ToList();
        Raise(nameof(Groups)); Raise(nameof(ShowGroupTitles)); Raise(nameof(OneGroupWithHidden));
    }

    public override string Title { get; }
    public override string? Subtitle { get; }
    public IReadOnlyList<ConnectionGroup> Groups { get; private set; } = Array.Empty<ConnectionGroup>();
    /// <summary>Headings show when the page has more than one group; the Integrations page is one group under its own title.</summary>
    public bool ShowGroupTitles => Groups.Count > 1;
    public bool OneGroupWithHidden => Groups.Count == 1 && Groups[0].HasHidden;
    public IEnumerable<ConnectionCard> Cards => Groups.SelectMany(g => g.All);
    public ConnectionCard Card(string title) => Cards.Single(c => c.Title == title);
}
