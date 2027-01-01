using System.Collections.ObjectModel;

namespace Cuetra.Presentation;

/// <summary>One thing Ctrl+K can do: open a page, run an action, open a recipe, connect an app.</summary>
/// <param name="Was">Names the page had before, which people still type ("Integrations").</param>
/// <param name="Words">What else it is found by: its place, where it used to be, and what streamers call it.</param>
public sealed record PaletteItem(string Title, string Kind, string Glyph, Action Run, string? Shortcut = null, IReadOnlyList<string>? Was = null, string? Words = null)
{
    public override string ToString() => Title;
}

/// <summary>
/// Ctrl+K: type a few letters, press Enter. Everything in Cuetra is one search away, so menus can
/// stay short. Matches the start of the title first, then the start of any word, then anywhere,
/// then old names and related words ("swear" finds Word filter), then letters in order ("hyd" finds
/// Hydrate, "rh" finds Run History).
/// </summary>
public sealed class CommandPalette : ObservableObject
{
    const int MaxResults = 30;
    // Opened with nothing typed, the list shows every page and action, so none is cut off as pages are added.
    const int MaxEmpty = 100;
    static readonly string[] EmptyKinds = ["Page", "Action", "Test"];
    /// <summary>The start of a Help article's kind, like "Help: Triggers". Help shows only for what you type, never in the empty list.</summary>
    public const string HelpKind = "Help: ";
    readonly Func<IEnumerable<PaletteItem>> _source;
    List<PaletteItem> _all = new();
    bool _isOpen;
    string _query = "";
    int _selectedIndex;

    public CommandPalette(Func<IEnumerable<PaletteItem>> source)
    {
        _source = source;
        Close = new RelayCommand(() => IsOpen = false);
        RunSelected = new RelayCommand(() => Run(Selected));
        RunItem = new RelayCommand(p => Run(p as PaletteItem));
        Next = new RelayCommand(() => Move(1));
        Previous = new RelayCommand(() => Move(-1));
    }

    public bool IsOpen { get => _isOpen; private set => Set(ref _isOpen, value); }

    public string Query { get => _query; set { if (Set(ref _query, value ?? "")) Filter(); } }

    public ObservableCollection<PaletteItem> Results { get; } = new();

    public int SelectedIndex { get => _selectedIndex; set { if (Set(ref _selectedIndex, value)) Raise(nameof(Selected)); } }

    public PaletteItem? Selected => _selectedIndex >= 0 && _selectedIndex < Results.Count ? Results[_selectedIndex] : null;

    /// <summary>Shown when nothing matches.</summary>
    public string? NoResults => Results.Count == 0 ? $"Nothing matches \"{_query}\"." : null;

    public RelayCommand Close { get; }
    public RelayCommand RunSelected { get; }
    public RelayCommand RunItem { get; }
    public RelayCommand Next { get; }
    public RelayCommand Previous { get; }

    public void Open()
    {
        _all = _source().ToList();
        _query = "";
        Raise(nameof(Query));
        Filter();
        IsOpen = true;
    }

    public void Run(PaletteItem? item)
    {
        if (item is null) return;
        IsOpen = false;
        item.Run();
    }

    void Move(int by)
    {
        if (Results.Count == 0) return;
        SelectedIndex = (SelectedIndex + by + Results.Count) % Results.Count;
    }

    void Filter()
    {
        var q = _query.Trim();
        var found = q.Length == 0
            ? _all.Where(i => EmptyKinds.Contains(i.Kind) || i.Kind != "Recipe" && i.Kind != "Connection" && !IsHelp(i)).Take(MaxEmpty)
            // Help topics come after every page, action and recipe that matches: Ctrl+K is first for going places.
            : _all.Select(i => (Item: i, Score: Score(i, q) is var score and >= 0 && IsHelp(i) ? score + 10 : Score(i, q)))
                .Where(x => x.Score >= 0)
                .OrderBy(x => x.Score).ThenBy(x => x.Item.Title.Length)
                .Select(x => x.Item).Take(MaxResults);
        Results.Clear();
        foreach (var i in found) Results.Add(i);
        _selectedIndex = -1;
        SelectedIndex = Results.Count > 0 ? 0 : -1;
        Raise(nameof(NoResults));
    }

    static bool IsHelp(PaletteItem i) => i.Kind.StartsWith(HelpKind, StringComparison.Ordinal);

    static readonly char[] Between = [' ', ':', '!', '-', '.', '>', '/', ','];

    /// <summary>Lower is better. -1 means no match. An old name counts like a title's initials; related words come after every title that fits.</summary>
    internal static int Score(PaletteItem item, string query)
    {
        var title = Score(item.Title, query);
        if (title is >= 0 and <= 3) return title;
        if (item.Was?.Any(w => w.StartsWith(query, StringComparison.OrdinalIgnoreCase)) == true) return 3;
        var words = $"{item.Title} {item.Words}".Split(Between, StringSplitOptions.RemoveEmptyEntries);
        var typed = query.Split(Between, StringSplitOptions.RemoveEmptyEntries);
        if (item.Words is not null && typed.Length > 0 && typed.All(t => words.Any(w => w.StartsWith(t, StringComparison.OrdinalIgnoreCase)))) return 4;
        return title < 0 ? -1 : 5;
    }

    /// <summary>The title alone. Lower is better. -1 means no match.</summary>
    internal static int Score(string title, string query)
    {
        var t = title.ToLowerInvariant();
        var q = query.ToLowerInvariant();
        if (t.StartsWith(q, StringComparison.Ordinal)) return 0;
        var words = t.Split([' ', ':', '!', '-', '.'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(w => w.StartsWith(q, StringComparison.Ordinal))) return 1;
        if (t.Contains(q, StringComparison.Ordinal)) return 2;
        var initials = new string(words.Select(w => w[0]).ToArray());
        if (initials.StartsWith(q, StringComparison.Ordinal)) return 3;
        var at = 0;
        foreach (var c in q)
        {
            at = t.IndexOf(c, at);
            if (at < 0) return -1;
            at++;
        }
        return 4;
    }
}
