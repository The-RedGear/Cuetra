using System.Collections.ObjectModel;
using Cuetra.Core.Points;
using Cuetra.Core.Timers;

namespace Cuetra.Presentation;

public sealed class TimerRow : ObservableObject
{
    TimerSnapshot _snap;

    public TimerRow(TimerSnapshot snap, IconImage image) { _snap = snap; Image = image; }
    public ListLook Look => ListLook.Of(_snap.Group, _snap.Icon, _snap.Color);
    public string Group => Look.Group ?? "";
    public string? Color => Look.Color;
    public IconImage Image { get; }

    public string Id => _snap.Id;
    public string Name => _snap.Name;
    public string Mode => _snap.Mode.ToString();
    public bool IsSchedule => _snap.Mode == TimerMode.Schedule;

    /// <summary>Countdown length, or for schedules when it fires.</summary>
    public string Length => _snap.Mode switch
    {
        TimerMode.Countdown => TimerSnapshot.Format(TimeSpan.FromSeconds(_snap.DurationSeconds)) + (_snap.Repeat ? ", repeats" : ""),
        TimerMode.Schedule => _snap.When,
        _ => "",
    };

    public string State => _snap.Mode == TimerMode.Schedule ? (_snap.State == TimerState.Running ? "On" : "Off") : _snap.State.ToString();
    public string Display => _snap.Mode == TimerMode.Schedule && _snap.State == TimerState.Running ? "in " + _snap.Display : _snap.Display;
    public bool IsRunning => _snap.State == TimerState.Running;
    public string StartTip => IsSchedule ? "Turn on" : "Start";
    public string PauseTip => IsSchedule ? "Turn off" : "Pause";
    public string Level => _snap.State switch { TimerState.Running => "ok", TimerState.Paused => "warn", TimerState.Finished => "info", _ => "idle" };

    public void Update(TimerSnapshot snap)
    {
        var stateChanged = snap.State != _snap.State;
        _snap = snap;
        Raise(nameof(Display));
        if (!stateChanged) return;
        Raise(nameof(State));
        Raise(nameof(IsRunning));
        Raise(nameof(Level));
    }
}

public sealed class DayToggle(DayOfWeek day) : ObservableObject
{
    bool _on;
    public DayOfWeek Day { get; } = day;
    public string Label { get; } = day.ToString()[..2];
    public bool On { get => _on; set => Set(ref _on, value); }
}

/// <summary>Timers page: countdowns, stopwatches and schedules, live, with controls and a form to add one.</summary>
public sealed class TimersViewModel : PageViewModel, IRowMenus, IPageMenu
{
    public static readonly string[] Modes = { "Countdown", "Stopwatch", "Schedule" };

    readonly AppSession _s;
    readonly IShellServices _ui;
    string _newName = "";
    string _newLength = "5:00";
    string _newAt = "6:00 PM";
    string _newMode = "Countdown";
    bool _newRepeat;
    string? _error;

    readonly IShellServices _menuUi;

    public TimersViewModel(AppSession s, IShellServices ui)
    {
        _menuUi = ui;
        _s = s;
        _ui = ui;
        Start = new RelayCommand(p => Do(p, id => _s.Host.Timers.Start(id)));
        Pause = new RelayCommand(p => Do(p, id => _s.Host.Timers.Pause(id)));
        Reset = new RelayCommand(p => Do(p, id => _s.Host.Timers.Reset(id)));
        Delete = new RelayCommand(p => Do(p, id => _s.Host.Timers.Delete(id)));
        Add = new RelayCommand(AddTimer);
        OpenFolder = new RelayCommand(() => ui.OpenFolder(s.Host.Paths.Timers));
        // The subathon and the hype train are cards at the top; the subathon opens in its own window.
        Subathon = new SubathonViewModel(s, ui);
        OpenSubathon = new RelayCommand(() => ui.ShowWindow(Subathon, "Subathon", 1180, 860));
        Days = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday }
            .Select(d => new DayToggle(d)).ToArray();
        s.Host.Timers.Changed += () => ui.Post(Rebuild);
        Rebuild();
        _ = ui.Every(TimeSpan.FromMilliseconds(250), Tick); // lives as long as the app
    }

    public override string Title => "Timers";

    /// <summary>Makes a recipe that starts with this trigger; the shell opens Recipes on it.</summary>
    public Action<Core.Recipes.TriggerInfo, Action<Core.Recipes.Trigger>?>? NewRecipeFor
    {
        get => _newRecipeFor;
        set { _newRecipeFor = value; Subathon.NewRecipeFor = value; }
    }
    Action<Core.Recipes.TriggerInfo, Action<Core.Recipes.Trigger>?>? _newRecipeFor;

    string Base => _s.Host.Overlay.Url.TrimEnd('/');
    string TextPath(string id) => System.IO.Path.Combine(_s.Host.TimerOutputs.TextFolder, id + ".txt");

    /// <summary>The right-click menu for the page: every timer at once, and the subathon.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Pause all running timers", PauseAll, Glyphs.Pause, Items.Any(i => _s.Host.Timers.Get(i.Id)?.State == TimerState.Running)),
        MenuEntry.Do("Reset all timers", ResetAll, Glyphs.Reload, Items.Count > 0),
        MenuEntry.Separator,
        MenuEntry.Do("Open the subathon", () => OpenSubathon.Execute(null), Glyphs.Timer),
        MenuEntry.Sub("Subathon", null, Subathon.PageMenu().ToArray()),
        MenuEntry.Separator,
        MenuEntry.Do("Open the timers folder", () => OpenFolder.Execute(null), Glyphs.Folder),
        MenuEntry.Do("Open the text files folder", () => Subathon.OpenTextFolder.Execute(null), Glyphs.Folder),
    };

    void PauseAll()
    {
        Error = null;
        foreach (var row in Items.ToList())
            if (_s.Host.Timers.Get(row.Id)?.State == TimerState.Running)
                try { _s.Host.Timers.Pause(row.Id); } catch (Exception ex) { Error = ex.Message; }
    }

    void ResetAll()
    {
        var ask = new ConfirmDialog("Reset all timers?", "Every timer in this list goes back to its start, stopped. The subathon and hype train are not changed.", "Reset all");
        _ui.ShowDialog(ask);
        if (!ask.Accepted) return;
        Error = null;
        foreach (var row in Items.ToList())
            try { _s.Host.Timers.Reset(row.Id); } catch (Exception ex) { Error = ex.Message; }
    }
    public override string? Subtitle => "Countdowns, stopwatches and schedules. Recipes start them with timer.start and react with a timer trigger.";

    public ObservableCollection<TimerRow> Items { get; } = new();
    public IReadOnlyList<string> ModeNames => Modes;
    public IReadOnlyList<DayToggle> Days { get; }

    public string NewName { get => _newName; set => Set(ref _newName, value); }
    public string NewLength { get => _newLength; set => Set(ref _newLength, value); }
    public string NewAt { get => _newAt; set => Set(ref _newAt, value); }
    public bool NewRepeat { get => _newRepeat; set => Set(ref _newRepeat, value); }

    public string NewMode
    {
        get => _newMode;
        set
        {
            if (value is null || !Set(ref _newMode, value)) return;
            Raise(nameof(NewIsCountdown));
            Raise(nameof(NewIsSchedule));
        }
    }

    public bool NewIsCountdown => _newMode == "Countdown";
    public bool NewIsSchedule => _newMode == "Schedule";
    public string? Error { get => _error; private set => Set(ref _error, value); }

    public RelayCommand Start { get; }
    public RelayCommand Pause { get; }
    public RelayCommand Reset { get; }
    public RelayCommand Delete { get; }
    public RelayCommand Add { get; }
    public RelayCommand OpenFolder { get; }

    /// <summary>The subathon and hype train cards, and the Subathon window they open.</summary>
    public SubathonViewModel Subathon { get; }
    public RelayCommand OpenSubathon { get; }

    /// <summary>Shown as cards, so not repeated in the list.</summary>
    static bool IsCard(string id) => id.Equals(Cuetra.Core.Timers.Subathon.TimerId, StringComparison.OrdinalIgnoreCase) ||
                                     id.Equals(Cuetra.Core.Timers.Subathon.HypeTimerId, StringComparison.OrdinalIgnoreCase);

    void Do(object? p, Action<string> act)
    {
        if (p is not TimerRow row) return;
        try { Error = null; act(row.Id); }
        catch (Exception ex) { Error = ex.Message; }
    }

    void AddTimer()
    {
        Error = null;
        try
        {
            var def = new TimerDefinition { Name = NewName.Trim() };
            switch (_newMode)
            {
                case "Countdown":
                    def.Mode = TimerMode.Countdown;
                    def.DurationSeconds = TimerSnapshot.ParseDuration(NewLength)
                                          ?? throw new ArgumentException($"\"{NewLength}\" is not a length. Try 5:00, 90, 10m or 1:00:00.");
                    def.Repeat = NewRepeat;
                    break;
                case "Stopwatch":
                    def.Mode = TimerMode.Stopwatch;
                    break;
                default:
                    def.Mode = TimerMode.Schedule;
                    def.At = NewAt;
                    def.Days = Days.Where(d => d.On).Select(d => d.Day).ToList();
                    break;
            }
            _s.Host.Timers.Upsert(def);
            NewName = "";
        }
        catch (ArgumentException ex)
        {
            Error = ex.Message;
        }
    }

    void Rebuild()
    {
        Items.Clear();
        foreach (var t in ListLooks.Sorted(_s.Host.Timers.All().Where(t => !IsCard(t.Id)), t => t.Group)) Items.Add(new TimerRow(t, ListLooks.Image(t.Icon, Glyphs.Timer, _s)));
    }

    void Tick()
    {
        foreach (var row in Items)
            if (_s.Host.Timers.Get(row.Id) is { } snap) row.Update(snap);
    }

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row switch
    {
        TimerRow t => new[]
        {
            MenuEntry.Do(t.StartTip, () => Start.Execute(t), Glyphs.Play),
            MenuEntry.Do(t.PauseTip, () => Pause.Execute(t)),
            MenuEntry.Do("Reset", () => Reset.Execute(t), Glyphs.Reload),
            MenuEntry.Do("Add 1 min", () => Do(t, id => _s.Host.Timers.AddTime(id, TimeSpan.FromMinutes(1))), Glyphs.Add, t.Mode == nameof(TimerMode.Countdown)),
            MenuEntry.Separator,
            MenuEntry.Do("Copy the browser source address", () => _menuUi.CopyText($"{Base}/timer?id={Uri.EscapeDataString(t.Id)}"), Glyphs.Copy),
            MenuEntry.Do("Copy the text file path", () => _menuUi.CopyText(TextPath(t.Id)), Glyphs.Copy),
            MenuEntry.Do("New recipe when it ends", () => NewRecipeFor?.Invoke(Core.Recipes.Catalog.Triggers.Single(x => x.Id == "timer"), tr => tr.Timer = t.Id), Glyphs.Add),
            MenuEntry.Separator,
            MenuEntry.Do("Copy timer id", () => _menuUi.CopyText(t.Id), Glyphs.Copy),
            MenuEntry.Do("Copy start step", () => _menuUi.CopyText($"{{ \"kind\": \"timer.start\", \"args\": {{ \"timer\": \"{t.Id}\" }} }}"), Glyphs.Copy),
            MenuEntry.Separator,
            MenuEntry.Do("Delete", () => Delete.Execute(t), Glyphs.Delete),
        }.Concat(ListLooks.Entries(t.Name, t.Look, Items.Select(i => i.Look.Group), Glyphs.Timer, _s, _menuUi,
            look => _s.Host.Timers.SetLook(t.Id, look.Group, look.Icon, look.Color), m => Error = m)).ToArray(),
        _ => null,
    };
}

public sealed record CurrencyRow(string Id, string Name, string PluralName, int Holders, long Total);

public sealed class CurrenciesViewModel : PageViewModel, IRowMenus, IPageMenu
{
    readonly AppSession _s;
    string _newId = "";
    string _newName = "";
    string _newPlural = "";
    string? _error;

    readonly IShellServices _menuUi;

    public CurrenciesViewModel(AppSession s, IShellServices ui)
    {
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
