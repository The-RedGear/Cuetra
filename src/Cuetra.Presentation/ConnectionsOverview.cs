using System.Collections.ObjectModel;

namespace Cuetra.Presentation;

/// <summary>
/// A card on Connections: what it is, where it stands in one line, and the page it opens.
/// It shows while its page does in Settings > Navigation; hiding one hides the other.
/// </summary>
public sealed class ConnectionCard : ObservableObject
{
    readonly NavigationLayout _layout;

    public ConnectionCard(string glyph, string line, NavNode target, PlatformStatus status, NavigationLayout layout, bool canHide = false)
    {
        Glyph = glyph; Line = line; Target = target; Status = status; CanHide = canHide;
        _layout = layout;
        Hide = new RelayCommand(() => SetShown(false));
        status.StatusChanged += () =>
        {
            Raise(nameof(StatusText)); Raise(nameof(Level)); Raise(nameof(NeedsYou)); Raise(nameof(Tip)); Raise(nameof(Spoken));
        };
    }

    public string Glyph { get; }
    public string Title => Target.Title;
    /// <summary>What it is for, like "Post to your Discord server from recipes."</summary>
    public string Line { get; }
    public NavNode Target { get; }
    public PlatformStatus Status { get; }

    /// <summary>ok, warn, error or idle.</summary>
    public string Level => Status.Level;
    public bool IsConnected => Status.Phase == ConnectionPhase.Connected;
    bool AsksToSignIn => Status.Problem?.Contains("sign in", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Something here waits for the streamer. YouTube waiting for the stream to go live does not.</summary>
    public bool NeedsYou => Status.Phase == ConnectionPhase.Problem || Status.Phase == ConnectionPhase.Limited && AsksToSignIn;

    /// <summary>The one line under the name: where it is connected, or what is wrong.</summary>
    public string StatusText => Status.Phase switch
    {
        ConnectionPhase.Off => "Not connected",
        ConnectionPhase.Connected => Status.Detail.Length > 0 ? Status.Detail : "Connected",
        ConnectionPhase.Limited when AsksToSignIn && !Status.Headline.Contains("sign in", StringComparison.OrdinalIgnoreCase) => $"{Status.Headline}. Sign in to send.",
        ConnectionPhase.Problem => Status.Problem ?? Status.Headline,
        _ => Status.Headline,
    };

    /// <summary>What the link beside "needs you" does: "Sign in to Kick", or "Open Discord".</summary>
    public string FixText => (AsksToSignIn ? "Sign in to " : "Open ") + Title;

    /// <summary>What it is for, and the whole problem when the card has no room for it.</summary>
    public string Tip => Status.Problem is { Length: > 0 } p ? $"{Line}\n{p}" : Line;
    /// <summary>For screen readers: the name and how it stands.</summary>
    public string Spoken => $"{Title}: {StatusText}";

    /// <summary>Tips and services carry an X that hides the card (Settings > Navigation brings it back).</summary>
    public bool CanHide { get; }
    public RelayCommand Hide { get; }

    public bool IsShown => _layout.IsOn(Target);

    /// <summary>Returns what to tell the streamer when it was refused (the last platform).</summary>
    public string? SetShown(bool on) => _layout.SetOn(Target, on);

    public override string ToString() => Title;
}

/// <summary>A group of cards with a heading: Platforms, Stream apps, Tips, Services.</summary>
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

/// <summary>The Connections page: every account and app as a card with its live status, and a line that sums them up.</summary>
public sealed class ConnectionsOverviewPage : PageViewModel, IPageMenu
{
    /// <summary>Set by the shell: opens a connection's own page.</summary>
    public Action<NavNode>? OpenPage { get; set; }
    /// <summary>Set by the shell: Settings, for Platforms and for Navigation, which picks what shows.</summary>
    public RelayCommand? OpenSettings { get; set; }
    /// <summary>Set by the shell, for the line under the cards: Stream Deck in Controls, and Webhooks in Dev tools.</summary>
    public RelayCommand? OpenControls { get; set; }
    public RelayCommand? OpenDevTools { get; set; }
    /// <summary>The link beside "1 needs you": the page of the first one that does.</summary>
    public RelayCommand Fix { get; }

    public IReadOnlyList<MenuEntry> PageMenu()
    {
        var hidden = Groups.Where(g => g.HasHidden).ToList();
        var menu = new List<MenuEntry>();
        if (hidden.Count > 0)
            menu.Add(MenuEntry.Do($"Show the hidden ones ({hidden.Sum(g => g.HiddenCount)})", () => { foreach (var g in hidden) g.ShowHidden.Execute(null); }, Glyphs.Reload));
        menu.Add(MenuEntry.Do("Pick what shows in the menu", () => OpenSettings?.Execute(null), Glyphs.Settings));
        return menu;
    }

    public ConnectionsOverviewPage(NavigationLayout layout)
    {
        Fix = new RelayCommand(() => { if (Needing.FirstOrDefault() is { } card) OpenPage?.Invoke(card.Target); });
        layout.Changed += () => { foreach (var g in Groups) g.Refresh(); RaiseSummary(); };
    }

    /// <summary>Called once the cards' pages exist.</summary>
    public void Fill(IEnumerable<ConnectionGroup> groups)
    {
        Groups = groups.ToList();
        foreach (var card in Cards) card.Status.StatusChanged += RaiseSummary;
        Raise(nameof(Groups));
        RaiseSummary();
    }

    void RaiseSummary()
    {
        Raise(nameof(ConnectedText)); Raise(nameof(ConnectedLevel)); Raise(nameof(NeedsText)); Raise(nameof(FixText)); Raise(nameof(NeedsLevel));
    }

    public override string Title => "Connections";
    public override string? Subtitle => "Every account and app Cuetra uses, and whether it is connected.";
    public IReadOnlyList<ConnectionGroup> Groups { get; private set; } = Array.Empty<ConnectionGroup>();

    IEnumerable<ConnectionCard> Shown => Cards.Where(c => c.IsShown);
    List<ConnectionCard> Needing => Shown.Where(c => c.NeedsYou).ToList();
    int Connected => Shown.Count(c => c.IsConnected);

    /// <summary>"6 connected".</summary>
    public string ConnectedText => Connected == 0 ? "Nothing connected yet" : $"{Connected} connected";
    public string ConnectedLevel => Connected == 0 ? "idle" : "ok";
    /// <summary>"1 needs you: Kick", or null when all is well.</summary>
    public string? NeedsText => Needing is { Count: > 0 } n ? $"{n.Count} {(n.Count == 1 ? "needs" : "need")} you: {string.Join(", ", n.Select(c => c.Title))}" : null;
    /// <summary>The worst of the ones that need you: error or warn.</summary>
    public string NeedsLevel => Needing.Any(c => c.Level == "error") ? "error" : "warn";
    public string? FixText => Needing.FirstOrDefault()?.FixText;

    public IEnumerable<ConnectionCard> Cards => Groups.SelectMany(g => g.All);
    public ConnectionCard Card(string title) => Cards.Single(c => c.Title == title);
}
