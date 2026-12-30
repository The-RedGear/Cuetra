using System.Collections.ObjectModel;

namespace Cuetra.Presentation;

/// <summary>
/// The order and visibility of the areas in one Add menu (Add step or Add trigger), from the
/// Add menus section in Settings. Areas stay in their group, so the lines between groups keep their meaning; inside a
/// group you pick the order, and any area can be hidden. A hidden area still shows in search. Areas
/// in no group (from mods, or new ones) go last.
/// </summary>
public sealed class MenuLayout(string name, string[][] defaults)
{
    /// <summary>
    /// The Add step menu's areas, in groups split by a line: what viewers see and hear, your platforms
    /// and apps, your community, the logic of a recipe, then files, this PC and code.
    /// </summary>
    public static readonly string[][] StepGroups =
    [
        ["Chat", "Sound", "Voice", "Overlays", "PNG Tuber", "AI"],
        ["Twitch", "YouTube", "Kick", "OBS Studio", "Streamlabs Desktop", "Meld Studio", "Stream Deck", "Lumia Stream", "VTube Studio"],
        ["Viewers", "Points and timers", "Giveaways and lists"],
        ["Flow", "On and off", "Variables", "Text and math"],
        ["Files and web", "This PC", "Code"],
    ];

    /// <summary>The Add trigger menu's areas, grouped the same way.</summary>
    public static readonly string[][] TriggerGroups =
    [
        ["Core", "Chat", "AI"],
        ["Twitch", "YouTube", "Kick", "OBS Studio", "Streamlabs Desktop", "Meld Studio", "Elgato"],
        ["Integrations"],
        ["Cuetra", "Custom"],
    ];

    List<string> _order = [];
    readonly HashSet<string> _hidden = new(StringComparer.OrdinalIgnoreCase);
    Action<List<string>, List<string>>? _save;

    /// <summary>"Add step menu" or "Add trigger menu".</summary>
    public string Name { get; } = name;

    public event Action? Changed;

    /// <summary>Saved order and hidden areas; null or empty is the default layout.</summary>
    public void Load(IEnumerable<string>? order, IEnumerable<string>? hidden, Action<List<string>, List<string>> save)
    {
        _save = save;
        _order = order?.ToList() ?? [];
        _hidden.Clear();
        foreach (var h in hidden ?? []) _hidden.Add(h);
    }

    public bool IsHidden(string area) => _hidden.Contains(area);
    public bool IsDefault => _hidden.Count == 0 && Groups.Select(g => g.ToArray()).SequenceEqual(defaults, new GroupEquality());
    public int HiddenCount => _hidden.Count;

    /// <summary>The groups as Cuetra ships them, for Reset.</summary>
    public IReadOnlyList<IReadOnlyList<string>> DefaultGroups => defaults.Select(g => (IReadOnlyList<string>)g).ToList();

    /// <summary>The groups, each in the order you picked.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Groups =>
        defaults.Select(g => (IReadOnlyList<string>)g.OrderBy(a => Rank(a, g)).ToList()).ToList();

    int Rank(string area, string[] group)
    {
        var i = _order.FindIndex(o => o.Equals(area, StringComparison.OrdinalIgnoreCase));
        return i >= 0 ? i : 10_000 + Array.IndexOf(group, area);
    }

    /// <summary>Saves a new layout: every area in its new order, and the ones to hide.</summary>
    public void Apply(IEnumerable<IEnumerable<string>> groups, IEnumerable<string> hidden)
    {
        _order = groups.SelectMany(g => g).ToList();
        _hidden.Clear();
        foreach (var h in hidden) _hidden.Add(h);
        if (IsDefault) _order.Clear();
        _save?.Invoke(_order.ToList(), _hidden.ToList());
        Changed?.Invoke();
    }

    /// <summary>
    /// Lays out the areas there are: one list per group in your order, hidden areas left out, and the
    /// areas in no group as a last list. Empty groups are dropped.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<T>> Arrange<T>(IReadOnlyList<T> present, Func<T, string> nameOf)
    {
        T? Find(string area) => present.FirstOrDefault(p => nameOf(p).Equals(area, StringComparison.OrdinalIgnoreCase));
        var lists = Groups.Select(g => (IReadOnlyList<T>)g.Where(a => !IsHidden(a)).Select(Find).Where(p => p is not null).Select(p => p!).ToList()).ToList();
        var rest = present.Where(p => !defaults.Any(g => g.Contains(nameOf(p), StringComparer.OrdinalIgnoreCase)) && !IsHidden(nameOf(p))).ToList();
        return lists.Append(rest).Where(l => l.Count > 0).ToList();
    }

    sealed class GroupEquality : IEqualityComparer<string[]>
    {
        public bool Equals(string[]? a, string[]? b) => a is not null && b is not null && a.SequenceEqual(b, StringComparer.OrdinalIgnoreCase);
        public int GetHashCode(string[] g) => g.Length;
    }
}

/// <summary>
/// The Change button of Add menus in Settings: every area of one Add menu, in its group, with buttons to move it up
/// or down inside the group and a switch to show or hide it. Save applies; Cancel leaves it as it was.
/// </summary>
public sealed class MenuLayoutDialog : DialogViewModel
{
    readonly MenuLayout _layout;
    readonly Func<string, string?> _glyph;
    List<List<MenuAreaRow>> _groups;

    public MenuLayoutDialog(MenuLayout layout, Func<string, string?> glyph)
    {
        _layout = layout;
        _glyph = glyph;
        _groups = Build(layout.Groups, layout.IsHidden);
        Reset = new RelayCommand(() =>
        {
            _groups = Build(layout.DefaultGroups, _ => false);
            Refresh();
        });
        Refresh();
    }

    public override string Title => _layout.Name;
    public override double Width => 440;
    public override string? HelpTip => "Move areas up or down inside their group, or switch off the ones you do not use. A hidden area still shows when you search, and recipes that use it still work.";

    public ObservableCollection<MenuAreaRow> Rows { get; } = [];
    public RelayCommand Reset { get; }

    List<List<MenuAreaRow>> Build(IReadOnlyList<IReadOnlyList<string>> groups, Func<string, bool> hidden) =>
        groups.Select(g => g.Select(a => new MenuAreaRow(a, _glyph(a), !hidden(a), Move)).ToList()).ToList();

    void Move(MenuAreaRow row, int by)
    {
        var group = _groups.First(g => g.Contains(row));
        var i = group.IndexOf(row);
        var j = i + by;
        if (j < 0 || j >= group.Count) return;
        (group[i], group[j]) = (group[j], group[i]);
        Refresh();
    }

    void Refresh()
    {
        Rows.Clear();
        foreach (var group in _groups)
            for (var i = 0; i < group.Count; i++)
            {
                group[i].Place(first: i == 0, last: i == group.Count - 1, groupStart: i == 0 && Rows.Count > 0);
                Rows.Add(group[i]);
            }
    }

    protected override bool TryAccept()
    {
        _layout.Apply(_groups.Select(g => g.Select(r => r.Name)), _groups.SelectMany(g => g).Where(r => !r.Shown).Select(r => r.Name));
        return true;
    }
}

/// <summary>One area in the Add menus popup: its icon or logo, its name, a switch, and Up and Down.</summary>
public sealed class MenuAreaRow : ObservableObject
{
    bool _shown, _first, _last, _groupStart;

    public MenuAreaRow(string name, string? glyph, bool shown, Action<MenuAreaRow, int> move)
    {
        Name = name;
        Glyph = glyph;
        _shown = shown;
        Up = new RelayCommand(() => move(this, -1), () => !_first);
        Down = new RelayCommand(() => move(this, 1), () => !_last);
    }

    public string Name { get; }
    public string? Glyph { get; }
    /// <summary>The service whose logo to draw (Twitch, OBS Studio), when the app has it.</summary>
    public string Logo => Name;
    public bool Shown { get => _shown; set => Set(ref _shown, value); }
    /// <summary>True on the first area of every group after the first, for the gap above it.</summary>
    public bool GroupStart { get => _groupStart; private set => Set(ref _groupStart, value); }
    public RelayCommand Up { get; }
    public RelayCommand Down { get; }

    internal void Place(bool first, bool last, bool groupStart)
    {
        (_first, _last) = (first, last);
        GroupStart = groupStart;
        Up.NotifyCanExecuteChanged();
        Down.NotifyCanExecuteChanged();
    }
}

/// <summary>A row of Add menus in Settings: the menu's name, how it is set, and Change.</summary>
public sealed class MenuLayoutRow : ObservableObject
{
    readonly MenuLayout _layout;

    public MenuLayoutRow(MenuLayout layout, Action change)
    {
        _layout = layout;
        Change = new RelayCommand(change);
        layout.Changed += () => Raise(nameof(Summary));
    }

    public string Name => _layout.Name;
    public RelayCommand Change { get; }

    public string Summary => _layout.IsDefault ? "Cuetra's order, every area shown"
        : _layout.HiddenCount switch { 0 => "Your order, every area shown", 1 => "Your order, 1 area hidden", var n => $"Your order, {n} areas hidden" };
}
