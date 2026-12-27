using System.Collections.ObjectModel;
using Cuetra.Core.Points;
using Cuetra.Core.Timers;

namespace Cuetra.Presentation;

public sealed class DayToggle(DayOfWeek day) : ObservableObject
{
    bool _on;
    public DayOfWeek Day { get; } = day;
    public string Label { get; } = day.ToString()[..2];
    public bool On { get => _on; set => Set(ref _on, value); }
}

/// <summary>Timers page: countdowns, stopwatches and schedules, live, with controls and a form to add one.</summary>
public sealed record CurrencyRow(string Id, string Name, string PluralName, int Holders, long Total);

public sealed class CurrenciesViewModel : PageViewModel, IRowMenus, IPageMenu
{
    readonly AppSession _s;
    string _newId = "";
    string _newName = "";
    string _newPlural = "";
    string? _error;

    readonly IShellServices _menuUi;

    /// <summary>Ready-made recipes for this page, one click each. Settings > Show starter recipes hides them.</summary>
    public StarterPanel Starters { get; }

    public CurrenciesViewModel(AppSession s, IShellServices ui)
    {
        Starters = new StarterPanel(s.Host, Core.Hosting.StarterRecipes.Points, s.Starters);
        _menuUi = ui;
        _s = s;
        Add = new RelayCommand(AddCurrency);
        OpenFolder = new RelayCommand(() => ui.OpenFolder(s.Host.Paths.Currencies));
        s.Host.Points.Changed += () => ui.Post(Refresh);
        Refresh();
    }

    public override string Title => "Currencies";

    /// <summary>The right-click menu for this page.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Open the currencies folder", () => OpenFolder.Execute(null), Glyphs.Folder),
    };
    public override string? Subtitle => "Points viewers earn and spend. Every change is kept in Currencies/ledger.jsonl.";
    public ObservableCollection<CurrencyRow> Items { get; } = new();

    public string NewId { get => _newId; set => Set(ref _newId, value); }
    public string NewName { get => _newName; set => Set(ref _newName, value); }
    public string NewPlural { get => _newPlural; set => Set(ref _newPlural, value); }
    public string? Error { get => _error; private set => Set(ref _error, value); }

    public RelayCommand Add { get; }
    public RelayCommand OpenFolder { get; }

    void AddCurrency()
    {
        Error = null;
        var id = NewId.Trim();
        if (id.Length == 0 || !id.All(c => char.IsLetterOrDigit(c) || c is '-' or '_'))
        {
            Error = "The id is what recipes use, like gems. Letters, digits, - and _ only.";
            return;
        }
        if (_s.Host.Points.GetCurrency(id) is not null)
        {
            Error = $"There is already a currency called {id}.";
            return;
        }
        var name = NewName.Trim().Length > 0 ? NewName.Trim() : id;
        _s.Host.Points.UpsertCurrency(new Currency { Id = id, Name = name, PluralName = NewPlural.Trim().Length > 0 ? NewPlural.Trim() : name.EndsWith('s') ? name : name + "s" });
        NewId = NewName = NewPlural = "";
    }

    void Refresh()
    {
        Items.Clear();
        foreach (var c in _s.Host.Points.Currencies.OrderBy(c => c.Id))
        {
            var rows = _s.Host.Points.Leaderboard(c.Id, int.MaxValue);
            Items.Add(new CurrencyRow(c.Id, c.Name, c.PluralName, rows.Count, rows.Sum(r => r.Balance)));
        }
    }

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row switch
    {
        CurrencyRow c => new[]
        {
            MenuEntry.Do("Copy currency id", () => _menuUi.CopyText(c.Id), Glyphs.Copy),
            MenuEntry.Do("Open Currencies folder", () => OpenFolder.Execute(null), Glyphs.Folder),
        },
        _ => null,
    };
}

public sealed record ViewerRow(int Rank, string Name, string Platform, string UserId, long Balance);

public sealed class ViewersViewModel : PageViewModel, IRowMenus, IPageMenu
{
    public RelayCommand OpenProfile => new(p => { if (p is ViewerRow v) ShowProfile(v); });

    void ShowProfile(ViewerRow v) => _menuUi.ShowDialog(new ViewerProfileDialog(_s, v));

    void ToggleMember(string group, ViewerRow v)
    {
        var g = _s.Host.Groups.Find(group);
        if (g is null) return;
        if (g.Members.Any(m => m.Platform == v.Platform && (m.UserId == v.UserId || string.Equals(m.Login, v.Name, StringComparison.OrdinalIgnoreCase))))
            _s.Host.Groups.Remove(group, v.Platform, v.UserId.Length > 0 ? v.UserId : v.Name);
        else _s.Host.Groups.Add(group, v.Platform, v.UserId, v.Name);
    }

    readonly AppSession _s;
    string _currency;
    string _filter = "";

    readonly IShellServices _menuUi;

    public ViewersViewModel(AppSession s, IShellServices ui)
    {
        _menuUi = ui;
        _s = s;
        _currency = s.Host.Points.Currencies.FirstOrDefault()?.Id ?? "cogCoins";
        s.Host.Points.Changed += () => ui.Post(Refresh);
        Refresh();
    }

    public override string Title => "Viewers";

    /// <summary>The right-click menu: which currency to rank by, and clearing the search.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() =>
        new[] { MenuEntry.Sub("Rank by", null, Currencies.Select(c => MenuEntry.Check(c, c == Currency, () => Currency = c)).ToArray()) }
            .Where(m => m.Children is { Count: > 0 })
            .Append(MenuEntry.Do("Clear the search", () => Filter = "", Glyphs.Filter, Filter.Length > 0))
            .Append(MenuEntry.Do("Refresh", Refresh, Glyphs.Reload))
            .ToList();
    public override string? Subtitle => "Everyone who has earned points, by balance.";
    public override void OnShown() => Refresh();

    public ObservableCollection<string> Currencies { get; } = new();
    public ObservableCollection<ViewerRow> Items { get; } = new();

    public string Currency { get => _currency; set { if (value is not null && Set(ref _currency, value)) Refresh(); } }
    public string Filter { get => _filter; set { if (Set(ref _filter, value)) Refresh(); } }
    public string Summary => Items.Count == 1 ? "1 viewer" : $"{Items.Count} viewers";

    void Refresh()
    {
        var ids = _s.Host.Points.Currencies.Select(c => c.Id).OrderBy(x => x).ToList();
        if (!ids.SequenceEqual(Currencies))
        {
            Currencies.Clear();
            foreach (var id in ids) Currencies.Add(id);
        }
        Items.Clear();
        var f = _filter.Trim();
        foreach (var r in _s.Host.Points.Leaderboard(_currency, int.MaxValue))
        {
            var name = r.Login ?? r.Viewer.UserId;
            if (f.Length > 0 && !name.Contains(f, StringComparison.OrdinalIgnoreCase)) continue;
            Items.Add(new ViewerRow(r.Rank, name, r.Viewer.Platform, r.Viewer.UserId, r.Balance));
        }
        Raise(nameof(Summary));
    }

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row switch
    {
        ViewerRow v => new[]
        {
            MenuEntry.Do("Open profile", () => ShowProfile(v), Glyphs.People),
            MenuEntry.Do("Copy name", () => _menuUi.CopyText(v.Name), Glyphs.Copy),
            MenuEntry.Do("Copy user id", () => _menuUi.CopyText(v.UserId), Glyphs.Copy),
            MenuEntry.Do("Open on Twitch", () => _menuUi.OpenUrl($"https://www.twitch.tv/{v.Name.ToLowerInvariant()}"), Glyphs.Link, v.Platform == "twitch"),
            MenuEntry.Separator,
            MenuEntry.Sub("Add to group", Glyphs.People, _s.Host.Groups.Custom.Count == 0
                ? new[] { MenuEntry.Do("Make a group on the Viewer Groups page first", () => { }, null, false) }
                : _s.Host.Groups.Custom.Select(g => MenuEntry.Check(g.Name,
                    g.Members.Any(m => m.Platform == v.Platform && (m.UserId == v.UserId || string.Equals(m.Login, v.Name, StringComparison.OrdinalIgnoreCase))),
                    () => ToggleMember(g.Name, v))).ToArray()),
        },
        _ => null,
    };
}
