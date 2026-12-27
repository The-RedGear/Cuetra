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

