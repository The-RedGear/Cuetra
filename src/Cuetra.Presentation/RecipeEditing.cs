using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Presentation;

/// <summary>A trigger line on the Recipes page. Double-click to edit, right-click for more.</summary>
public sealed class TriggerItem : IHasMenu
{
    readonly RecipesViewModel _page;

    public TriggerItem(Trigger trigger, RecipesViewModel page)
    {
        Trigger = trigger;
        _page = page;
        var d = RecipesViewModel.Describe(trigger);
        Kind = d.Kind;
        What = d.What;
        Source = d.Source;
        Criteria = trigger.Gesture ?? d.Criteria;
        var info = Catalog.TriggerFor(trigger);
        Category = info?.Group is { } g ? $"{info.Category} > {g}" : info?.Category ?? "Core";
        Type = info?.Title ?? trigger.Type ?? d.Kind;
        Live = info?.Live ?? true;
        if (!Live) Criteria = Criteria.Length == 0 ? "simulate only for now" : "simulate only for now, " + Criteria;
    }

    public Trigger Trigger { get; }
    public string Kind { get; }
    public string What { get; }
    public string Source { get; }
    public string Criteria { get; }
    public string Category { get; }
    public string Type { get; }

    /// <summary>False when Cuetra does not receive this trigger from a real platform yet (it still simulates).</summary>
    public bool Live { get; }
    public bool Enabled => Trigger.Enabled;
    public string EnabledText => Trigger.Enabled ? "Yes" : "No";
    public RelayCommand EditCommand => new(() => _page.EditTrigger(this));
    public IReadOnlyList<MenuEntry> BuildMenu() => _page.TriggerMenu(this);
}

/// <summary>
/// A line in the steps outline, like Streamer.bot's: a step; a True result or False result line
/// under an If / else, which folds like a folder and holds that branch's steps; or a placeholder
/// that stands for an empty Group, so there is always something to right-click or drop onto.
/// </summary>
public sealed class StepItem : IHasMenu
{
    readonly RecipesViewModel _page;

    public StepItem(Step? step, List<Step> parent, int depth, string branch, RecipesViewModel page, Step? owner = null, string? slot = null, bool isBranch = false)
    {
        Step = step;
        Parent = parent;
        Depth = depth;
        Branch = branch;
        _page = page;
        Owner = owner;
        Slot = slot;
        IsBranch = isBranch;
    }

    public Step? Step { get; }

    /// <summary>The list this line belongs to. For a True/False line or a placeholder: the list it holds.</summary>
    public List<Step> Parent { get; }
    public int Depth { get; }

    /// <summary>"then" or "else" for the True/False lines, empty otherwise.</summary>
    public string Branch { get; }

    /// <summary>For True/False lines and placeholders: the step the list belongs to, and which list.</summary>
    public Step? Owner { get; }
    public string? Slot { get; }

    /// <summary>A True result or False result line.</summary>
    public bool IsBranch { get; }
    public bool IsPlaceholder => Step is null && !IsBranch;
    public bool IsStep => Step is not null;

    /// <summary>If / else and Group steps, and the True/False lines, fold.</summary>
    public bool CanFold => IsBranch || (Step is not null && Catalog.Step(Step.Kind)?.Children is StepChildren.ThenElse or StepChildren.Inside);
    public bool IsCollapsed => CanFold && _page.IsStepCollapsed(this);

    public double Indent => Depth * 20;
    public string Kind => Step?.Kind ?? "";
    public string Title => IsBranch ? (Branch == "then" ? "True result" : "False result") : Step is null ? "" : Catalog.Step(Step.Kind)?.Title ?? Step.Kind;
    public string CountText => IsBranch ? $"({Parent.Count})" : "";
    public string Category => Step is null ? "" : Catalog.Step(Step.Kind)?.Category ?? "Other";
    public string Summary => Step is null ? (IsBranch ? "" : "Empty. Right-click to add a step inside, or drop one here.") : RecipesViewModel.Summarize(Step);
    public bool Enabled => Step?.Enabled ?? Owner?.Enabled ?? true;
    public RelayCommand EditCommand => new(() => { if (Step is not null) _page.EditStep(this); else if (CanFold) _page.ToggleStep(this); });
    public RelayCommand Toggle => new(() => _page.ToggleStep(this));
    public IReadOnlyList<MenuEntry> BuildMenu() => _page.StepMenu(this);
}

/// <summary>Lists the editors offer in drop-downs.</summary>
public sealed record EditorChoices(IReadOnlyList<string> Recipes, IReadOnlyList<string> Currencies, IReadOnlyList<string> Timers);

public sealed partial class RecipesViewModel : IRowMenus, IListMenus
{
    string _stepSearch = "", _triggerSearch = "";
    UiLayout? _layout;
    double _listWidth, _triggersHeight, _triggerColumn, _queueColumn;

    // ------------------------------------------------------------------ sizes you can drag

    public double ListWidth { get => _listWidth; set { SetSize(ref _listWidth, value, "recipes.list", 300, 1400); RaiseShown(); } }
    public double TriggersHeight { get => _triggersHeight; set => SetSize(ref _triggersHeight, value, "recipes.triggers", 110, 900); }
    public double TriggerColumnWidth { get => _triggerColumn; set { SetSize(ref _triggerColumn, value, "recipes.col.trigger", 60, 500); RaiseShown(); } }
    public double QueueColumnWidth { get => _queueColumn; set { SetSize(ref _queueColumn, value, "recipes.col.queue", 50, 400); RaiseShown(); } }

    // What actually fits. In a smaller window the list gives way so the details never get cut off,
    // and the Trigger and Queue columns shrink before the name and the On switch do. Your saved
    // sizes come back when there is room again.
    const double DetailsMin = 340, Splitter = 12, NameMin = 130, OnColumn = 66, RowChrome = 30;
    double _available = double.PositiveInfinity;

    /// <summary>The page's width, reported by the view.</summary>
    public double AvailableWidth
    {
        get => double.IsInfinity(_available) ? 0 : _available;
        set { if (value <= 0 || Math.Abs(value - _available) < 1) return; _available = value; RaiseShown(); }
    }

    public double ListWidthShown
    {
        get => Math.Max(260, Math.Min(_listWidth, _available - Splitter - DetailsMin));
        set => ListWidth = value;
    }

    /// <summary>Room for the Trigger and Queue columns together.</summary>
    double ColumnRoom => Math.Max(0, ListWidthShown - RowChrome - OnColumn - NameMin);

    /// <summary>A column's width on screen: as saved, or both shrunk in proportion when they do not fit.</summary>
    double Shown(double mine, double other)
    {
        var room = ColumnRoom;
        return mine + other <= room || mine + other <= 0 ? mine : Math.Floor(room * mine / (mine + other));
    }

    /// <summary>
    /// The saved width that shows as the given width, the exact inverse of Shown, so a drag lands
    /// where the mouse is even while the columns are squeezed.
    /// </summary>
    double FromShown(double shown, double other)
    {
        var room = ColumnRoom;
        if (shown + other <= room) return shown;
        shown = Math.Min(shown, room - 20);
        return shown <= 0 ? 0 : shown * other / (room - shown);
    }

    public double TriggerColumnShown { get => Shown(_triggerColumn, _queueColumn); set => TriggerColumnWidth = FromShown(value, _queueColumn); }
    public double QueueColumnShown { get => Shown(_queueColumn, _triggerColumn); set => QueueColumnWidth = FromShown(value, _triggerColumn); }

    void RaiseShown()
    {
        Raise(nameof(ListWidthShown));
        Raise(nameof(TriggerColumnShown));
        Raise(nameof(QueueColumnShown));
    }

    /// <summary>Called when a drag ends, so the file is written once per drag instead of on every pixel.</summary>
    public RelayCommand SaveLayout { get; private set; } = null!;
    public RelayCommand ClearStepSearch { get; private set; } = null!;
    public RelayCommand ClearTriggerSearch { get; private set; } = null!;

    void SetSize(ref double field, double value, string key, double min, double max, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        value = Math.Clamp(value, min, max);
        if (Math.Abs(field - value) < 0.5) return;
        field = value;
        _layout?.Set(key, value);
        Raise(name);
    }

    public IReadOnlyList<MenuEntry>? ListMenu(string key) => key switch
    {
        "recipes" => ListMenu(),
        "recipes.new" => NewMenu(),
        "recipes.tools" => ToolsMenu(),
        "triggers" => TriggerListMenu(),
        "steps" => StepListMenu(),
        _ => null,
    };
    SimScenario? _selectedScenario;
    int _nextInOrder;

    public RelayCommand PickStep { get; private set; } = null!;
    public RelayCommand PickTrigger { get; private set; } = null!;

    /// <summary>The Simulate button: fires a scenario (picked by the recipe's Simulate mode), simulated.</summary>
    public AsyncCommand Simulate { get; private set; } = null!;

    /// <summary>Opens the scenario list: add, edit, order, turn on and off, choose how Simulate picks.</summary>
    public RelayCommand EditScenarios { get; private set; } = null!;

    /// <summary>The selected recipe's scenarios, in firing order.</summary>
    public ObservableCollection<SimScenario> Scenarios { get; } = new();

    public SimScenario? SelectedScenario { get => _selectedScenario; set => Set(ref _selectedScenario, value); }

    public bool HasScenarios => Scenarios.Count > 0;

    /// <summary>Shown under the Simulate button, like "In order, 3 scenarios".</summary>
    public string SimulateSummary => Selected is null ? "" : Scenarios.Count == 0
        ? "No scenarios yet: Simulate fires the first trigger as it is."
        : $"{ModeText(Selected.Recipe.SimulateMode)}, {Scenarios.Count(x => x.Enabled)} of {Scenarios.Count} scenarios on";

    internal static string ModeText(SimulateMode m) => m switch
    {
        SimulateMode.InOrder => "In order",
        SimulateMode.Random => "Random",
        _ => "The one picked",
    };

    /// <summary>The shell keeps the "simulations update stats" setting; this page reads and changes it.</summary>
    public Func<bool>? GetAffectStats { get; set; }
    public Action<bool>? SetAffectStats { get; set; }

    public string StepSearch
    {
        get => _stepSearch;
        set { if (Set(ref _stepSearch, value)) { Raise(nameof(StepMatches)); Raise(nameof(HasStepMatches)); } }
    }

    public IReadOnlyList<StepInfo> StepMatches => _stepSearch.Trim().Length == 0 ? Array.Empty<StepInfo>() : Catalog.SearchSteps(_stepSearch).Take(12).ToList();
    public bool HasStepMatches => StepMatches.Count > 0;

    public string TriggerSearch
    {
        get => _triggerSearch;
        set { if (Set(ref _triggerSearch, value)) { Raise(nameof(TriggerMatches)); Raise(nameof(HasTriggerMatches)); } }
    }

    public IReadOnlyList<TriggerInfo> TriggerMatches => _triggerSearch.Trim().Length == 0 ? Array.Empty<TriggerInfo>() : Catalog.SearchTriggers(_triggerSearch).Take(12).ToList();
    public bool HasTriggerMatches => TriggerMatches.Count > 0;

    void InitEditing()
    {
        _layout = new UiLayout(Path.Combine(_s.Host.Paths.Root, "ui-layout.json"));
        _listWidth = _layout.Get("recipes.list", 600, 380, 1400);
        _triggersHeight = _layout.Get("recipes.triggers", 210, 110, 900);
        _triggerColumn = _layout.Get("recipes.col.trigger", 150, 60, 500);
        _queueColumn = _layout.Get("recipes.col.queue", 90, 50, 400);
        SaveLayout = new RelayCommand(() => _layout.Save());
        ClearStepSearch = new RelayCommand(() => StepSearch = "");
        ClearTriggerSearch = new RelayCommand(() => TriggerSearch = "");
        PickStep = new RelayCommand(p =>
        {
            var info = p as StepInfo ?? StepMatches.FirstOrDefault();
            if (info is null || Selected is null) return;
            StepSearch = "";
            AddStep(info, Selected.Recipe.Steps, Selected.Recipe.Steps.Count);
        });
        PickTrigger = new RelayCommand(p =>
        {
            var info = p as TriggerInfo ?? TriggerMatches.FirstOrDefault();
            if (info is null || Selected is null) return;
            TriggerSearch = "";
            AddTrigger(info);
        });
        Simulate = new AsyncCommand(SimulateSelectedAsync, ex => _ui.Post(() => LastResult = ex.Message));
        EditScenarios = new RelayCommand(OpenScenarios, () => Selected is not null);
    }

    // ------------------------------------------------------------------ details

    void ShowDetails()
    {
        Triggers.Clear();
        Steps.Clear();
        var keep = _selectedScenario?.Name;
        Scenarios.Clear();
        EditScenarios?.NotifyCanExecuteChanged();
        if (_selected is null) { SelectedScenario = null; Raise(nameof(SimulateSummary)); Raise(nameof(HasScenarios)); return; }
        foreach (var t in _selected.Recipe.Triggers) Triggers.Add(new TriggerItem(t, this));
        AddStepRows(_selected.Recipe.Steps, 0);
        foreach (var sc in _selected.Recipe.Scenarios ?? new()) Scenarios.Add(sc);
        SelectedScenario = Scenarios.FirstOrDefault(x => x.Name == keep) ?? Scenarios.FirstOrDefault(x => x.Enabled) ?? Scenarios.FirstOrDefault();
        Raise(nameof(SimulateSummary));
        Raise(nameof(HasScenarios));
    }

    void AddStepRows(List<Step> steps, int depth)
    {
        foreach (var step in steps)
        {
            var row = new StepItem(step, steps, depth, "", this);
            Steps.Add(row);
            switch (Catalog.Step(step.Kind)?.Children)
            {
                case StepChildren.ThenElse:
                    step.Then ??= new();
                    step.Else ??= new();
                    if (row.IsCollapsed) break;
                    Branch(step, step.Then, depth + 1, "then");
                    Branch(step, step.Else, depth + 1, "else");
                    break;
                case StepChildren.Inside:
                    step.Steps ??= new();
                    if (row.IsCollapsed) break;
                    if (step.Steps.Count == 0) Steps.Add(new StepItem(null, step.Steps, depth + 1, "", this, step, "steps"));
                    else AddStepRows(step.Steps, depth + 1);
                    break;
                default:
                    foreach (var kids in new[] { step.Then, step.Else, step.Steps })
                        if (kids is { Count: > 0 }) AddStepRows(kids, depth + 1);
                    break;
            }
        }
    }

    /// <summary>A True result or False result line, then its steps unless it is folded.</summary>
    void Branch(Step owner, List<Step> list, int depth, string slot)
    {
        var header = new StepItem(null, list, depth, slot, this, owner, slot, isBranch: true);
        Steps.Add(header);
        if (!header.IsCollapsed) AddStepRows(list, depth + 1);
    }

    // Folded If / else, Group and True/False lines, for this session. Keyed by the step itself.
    readonly HashSet<(Step Step, string Slot)> _foldedSteps = new();

    static (Step, string) FoldKey(StepItem item) => item.Step is { } s ? (s, "") : (item.Owner!, item.Slot ?? "");

    internal bool IsStepCollapsed(StepItem item) => (item.Step ?? item.Owner) is not null && _foldedSteps.Contains(FoldKey(item));

    internal void ToggleStep(StepItem item)
    {
        if (!item.CanFold) return;
        var key = FoldKey(item);
        if (!_foldedSteps.Remove(key)) _foldedSteps.Add(key);
        Steps.Clear();
        if (_selected is not null) AddStepRows(_selected.Recipe.Steps, 0);
    }

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => null;

    // ------------------------------------------------------------------ menus

    /// <summary>Add > Chat > Send message, and so on: one submenu per category.</summary>
    static MenuEntry[] StepAddMenu(Action<StepInfo> pick) =>
        Catalog.Steps.GroupBy(s => s.Category)
            .Select(g => MenuEntry.Sub(g.Key, null, g.Select(s => MenuEntry.Do(s.Title, () => pick(s))).ToArray()))
            .ToArray();

    /// <summary>
    /// Add > area > group > trigger, like Streamer.bot's menu (Twitch > Ads > Ad Run). Triggers Cuetra does
    /// not receive live yet say so, so nobody counts on one firing during a show.
    /// </summary>
    static MenuEntry[] TriggerAddMenu(Action<TriggerInfo> pick)
    {
        MenuEntry Item(TriggerInfo t) => MenuEntry.Do(t.Live ? t.Title : t.Title + "  (simulate only)", () => pick(t));
        return Catalog.Triggers.GroupBy(t => t.Category)
            .Select(area =>
            {
                var loose = area.Where(t => t.Group is null).Select(Item);
                var groups = area.Where(t => t.Group is not null).GroupBy(t => t.Group!)
                    .Select(g => MenuEntry.Sub(g.Key, null, g.OrderBy(t => !t.Live).Select(Item).ToArray()));
                return MenuEntry.Sub(area.Key, null, loose.Concat(groups).ToArray());
            })
            .ToArray();
    }

    internal IReadOnlyList<MenuEntry> TriggerMenu(TriggerItem item)
    {
        var list = Selected!.Recipe.Triggers;
        return new[]
        {
            MenuEntry.Sub("Add", Glyphs.Add, TriggerAddMenu(AddTrigger)),
            MenuEntry.Separator,
            MenuEntry.Do("Simulate this trigger", () => _ = SimulateTriggerAsync(item.Trigger), Glyphs.Play),
            MenuEntry.Do("Simulate everything on this trigger", () => _ = SimulateEveryoneAsync(item.Trigger), Glyphs.Play),
            MenuEntry.Separator,
            MenuEntry.Do("Edit...", () => EditTrigger(item), Glyphs.Edit),
            MenuEntry.Check("Enabled", item.Enabled, () => ChangeSelected(_ => item.Trigger.Enabled = !item.Trigger.Enabled)),
            MenuEntry.Do("Duplicate", () => ChangeSelected(_ => list.Insert(list.IndexOf(item.Trigger) + 1, Copy(item.Trigger))), Glyphs.Copy),
            MenuEntry.Do("Delete", () => ChangeSelected(_ => list.Remove(item.Trigger)), Glyphs.Delete),
        };
    }

    /// <summary>Right-click on empty space in the Triggers list.</summary>
    public IReadOnlyList<MenuEntry> TriggerListMenu() => Selected is null ? Array.Empty<MenuEntry>() : new[]
    {
        MenuEntry.Sub("Add", Glyphs.Add, TriggerAddMenu(AddTrigger)),
        MenuEntry.Separator,
        MenuEntry.Do("Delete all", () => ConfirmThen("Delete all triggers", "Remove every trigger from this recipe? It will only run from Simulate or another recipe.", () => ChangeSelected(r => r.Triggers.Clear())), Glyphs.Delete, Selected.Recipe.Triggers.Count > 0),
    };

    internal IReadOnlyList<MenuEntry> StepMenu(StepItem item)
    {
        if (item.IsPlaceholder)
            return new[] { MenuEntry.Sub("Add", Glyphs.Add, StepAddMenu(info => AddStep(info, item.Parent, 0))) };
        if (item.IsBranch)
            return new[]
            {
                MenuEntry.Sub("Add", Glyphs.Add, StepAddMenu(info => AddStep(info, item.Parent, item.Parent.Count))),
                MenuEntry.Separator,
                MenuEntry.Do(item.IsCollapsed ? "Expand" : "Collapse", () => ToggleStep(item)),
            };

        var step = item.Step!;
        var list = new List<MenuEntry>
        {
            MenuEntry.Do("Edit...", () => EditStep(item), Glyphs.Edit),
            MenuEntry.Check("Enabled", step.Enabled, () => ChangeSelected(_ => step.Enabled = !step.Enabled)),
            MenuEntry.Separator,
            MenuEntry.Sub("Add after", Glyphs.Add, StepAddMenu(info => AddStep(info, item.Parent, item.Parent.IndexOf(step) + 1))),
        };
        var kids = Catalog.Step(step.Kind)?.Children;
        if (kids == StepChildren.ThenElse)
        {
            list.Add(MenuEntry.Sub("Add to True result", null, StepAddMenu(info => AddStep(info, step.Then ??= new(), (step.Then ??= new()).Count))));
            list.Add(MenuEntry.Sub("Add to False result", null, StepAddMenu(info => AddStep(info, step.Else ??= new(), (step.Else ??= new()).Count))));
        }
        else if (kids == StepChildren.Inside)
            list.Add(MenuEntry.Sub("Add inside", null, StepAddMenu(info => AddStep(info, step.Steps ??= new(), (step.Steps ??= new()).Count))));
        if (item.CanFold) list.Add(MenuEntry.Do(item.IsCollapsed ? "Expand" : "Collapse", () => ToggleStep(item)));
        var at = item.Parent.IndexOf(step);
        list.AddRange(new[]
        {
            MenuEntry.Separator,
            MenuEntry.Do("Move up", () => ChangeSelected(_ => Move(item.Parent, step, -1)), "", at > 0),
            MenuEntry.Do("Move down", () => ChangeSelected(_ => Move(item.Parent, step, +1)), "", at < item.Parent.Count - 1),
            MenuEntry.Do("Duplicate", () => ChangeSelected(_ => item.Parent.Insert(item.Parent.IndexOf(step) + 1, Copy(step))), Glyphs.Copy),
            MenuEntry.Do("Delete", () => DeleteStep(item), Glyphs.Delete),
        });
        return list;
    }

    /// <summary>Right-click on empty space in the Steps list.</summary>
    public IReadOnlyList<MenuEntry> StepListMenu() => Selected is null ? Array.Empty<MenuEntry>() : new[]
    {
        MenuEntry.Sub("Add", Glyphs.Add, StepAddMenu(info => AddStep(info, Selected.Recipe.Steps, Selected.Recipe.Steps.Count))),
        MenuEntry.Separator,
        MenuEntry.Do("Turn all on", () => ChangeSelected(r => Walk(r.Steps, s => s.Enabled = true))),
        MenuEntry.Do("Turn all off", () => ChangeSelected(r => Walk(r.Steps, s => s.Enabled = false))),
    };

    // ------------------------------------------------------------------ actions

    EditorChoices Choices() => new(
        _all.Select(r => r.Id).ToList(),
        _s.Host.Points.Currencies.Select(c => c.Id).ToList(),
        _s.Host.Timers.All().Select(t => t.Id).ToList());

    void AddStep(StepInfo info, List<Step> into, int index)
    {
        if (Selected is null) return;
        var step = new Step { Kind = info.Kind };
        foreach (var a in info.Args.Where(a => a.Default is not null)) step.Args[a.Name] = a.Default!;
        if (info.Children == StepChildren.ThenElse) { step.Then = new(); step.Else = new(); }
        if (info.Children == StepChildren.Inside) step.Steps = new();

        // Steps with nothing to fill in go straight in; the rest open their editor first.
        if (info.Args.Count > 0)
        {
            var dialog = new StepEditorDialog(info, step, Choices(), _s.Host.Steps, isNew: true);
            _ui.ShowDialog(dialog);
            if (!dialog.Accepted) return;
            step = dialog.Result!;
        }
        ChangeSelected(_ => into.Insert(Math.Clamp(index, 0, into.Count), step));
        LastResult = $"Added {info.Title}.";
    }

    internal void EditStep(StepItem item)
    {
        if (item.Step is not { } step || Selected is null) return;
        var dialog = new StepEditorDialog(Catalog.Step(step.Kind), step, Choices(), _s.Host.Steps, isNew: false);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        ChangeSelected(_ =>
        {
            var at = item.Parent.IndexOf(step);
            if (at >= 0) item.Parent[at] = dialog.Result!;
        });
    }

    void DeleteStep(StepItem item)
    {
        var step = item.Step!;
        var inside = (step.Then?.Count ?? 0) + (step.Else?.Count ?? 0) + (step.Steps?.Count ?? 0);
        if (inside > 0)
        {
            ConfirmThen("Delete step", $"This {item.Title} has {inside} step(s) inside. Delete it and everything in it?", () => ChangeSelected(_ => item.Parent.Remove(step)));
            return;
        }
        ChangeSelected(_ => item.Parent.Remove(step));
    }

    void AddTrigger(TriggerInfo info)
    {
        if (Selected is null) return;
        var trigger = info.Create();
        // Triggers that need nothing typed in (raid, sub, any event) go straight in.
        if (info.Kind is TriggerKind.Command or TriggerKind.Timer || info.Type is EventTypes.ChatMessage or Hotkey.Type)
        {
            var dialog = new TriggerEditorDialog(trigger, info, Choices(), isNew: true);
            _ui.ShowDialog(dialog);
            if (!dialog.Accepted) return;
            trigger = dialog.Result!;
        }
        ChangeSelected(r => r.Triggers.Add(trigger));
        LastResult = $"Added a {info.Title} trigger.";
    }

    internal void EditTrigger(TriggerItem item)
    {
        if (Selected is null) return;
        var key = RecipeRuntime.CounterKey(Selected.Id, item.Trigger);
        var dialog = new TriggerEditorDialog(item.Trigger, Catalog.TriggerFor(item.Trigger), Choices(), isNew: false)
        {
            Reset = users => _s.Host.Runtime.Counters.Update(key + (users ? ":users" : ":total"), null, false)
        };
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        ChangeSelected(r =>
        {
            var at = r.Triggers.IndexOf(item.Trigger);
            if (at >= 0) r.Triggers[at] = dialog.Result!;
        });
    }

    /// <summary>Picks the scenario Simulate fires now, by the recipe's mode. Null means none is on.</summary>
    internal SimScenario? NextScenario()
    {
        if (Selected is null) return null;
        var on = Scenarios.Where(x => x.Enabled).ToList();
        if (on.Count == 0) return null;
        switch (Selected.Recipe.SimulateMode)
        {
            case SimulateMode.Random:
                lock (_s.Host.Runtime.Rng) return on[_s.Host.Runtime.Rng.Next(on.Count)];
            case SimulateMode.InOrder:
                var pick = on[_nextInOrder % on.Count];
                _nextInOrder = (_nextInOrder + 1) % on.Count;
                return pick;
            default:
                return SelectedScenario is { Enabled: true } chosen ? chosen : on[0];
        }
    }

    async Task SimulateSelectedAsync()
    {
        if (Selected is not { } row) return;
        if (NextScenario() is { } scenario)
        {
            SelectedScenario = scenario;
            await RunScenarioAsync(row, scenario);
        }
        else if (row.Recipe.Triggers.FirstOrDefault(t => t.Enabled) is { } first)
            await SimulateTriggerAsync(first);
        else
            await RunScenarioAsync(row, new SimScenario { Name = "Quick run" });
    }

    internal async Task RunScenarioAsync(RecipeRow row, SimScenario scenario)
    {
        LastResult = $"Simulating {row.Name} ({scenario.Name})...";
        var result = await _s.Host.Runtime.SimulateAsync(row.Id, scenario);
        LastResult = Describe(row.Name, scenario.Name, result);
    }

    async Task SimulateTriggerAsync(Trigger trigger)
    {
        if (Selected is not { } row) return;
        var label = Catalog.TriggerFor(trigger)?.Title ?? "trigger";
        var result = await _s.Host.Runtime.SimulateTriggerAsync(row.Id, trigger);
        LastResult = Describe(row.Name, label, result);
    }

    async Task SimulateEveryoneAsync(Trigger trigger)
    {
        var label = Catalog.TriggerFor(trigger)?.Title ?? "trigger";
        var runs = await _s.Host.SimulateEveryoneAsync(trigger);
        LastResult = runs.Count == 0
            ? $"Simulated a {label}: no recipe reacted (check that they are turned on)."
            : $"Simulated a {label}: {runs.Count} recipe(s) ran: {string.Join(", ", runs.Select(r => r.RecipeName + (r.State == RunState.Failed ? " (failed)" : "")))}.";
    }

    string Describe(string recipe, string what, RunResult result)
    {
        var stats = _s.Host.Runtime.SimulationsAffectStats ? "Points and variables did change." : "Nothing real changed.";
        return result.Success
            ? $"{recipe} ({what}): ran {result.StepsRun} step(s) in {result.Duration.TotalMilliseconds:0} ms. Simulated: {stats}"
            : $"{recipe} ({what}) failed: {result.Error}";
    }

    void OpenScenarios()
    {
        if (Selected is not { } row) return;
        var dialog = new ScenariosDialog(row.Recipe, _ui, GetAffectStats?.Invoke() ?? _s.Host.Runtime.SimulationsAffectStats);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        SetAffectStats?.Invoke(dialog.AffectStats);
        _s.Host.Runtime.SimulationsAffectStats = dialog.AffectStats;
        _nextInOrder = 0;
        ChangeSelected(r =>
        {
            r.Scenarios = dialog.Result.Count > 0 ? dialog.Result.ToList() : null;
            r.SimulateMode = dialog.Mode;
        });
    }

    /// <summary>Changes the selected recipe, saves it and reloads. If saving fails, the file on disk wins.</summary>
    void ChangeSelected(Action<Recipe> change)
    {
        if (Selected is { } row) Change(row, change);
    }

    void ConfirmThen(string title, string message, Action action)
    {
        var confirm = new ConfirmDialog(title, message, "Delete");
        _ui.ShowDialog(confirm);
        if (confirm.Accepted) action();
    }

    static void Move(List<Step> list, Step step, int by)
    {
        var at = list.IndexOf(step);
        var to = at + by;
        if (at < 0 || to < 0 || to >= list.Count) return;
        list.RemoveAt(at);
        list.Insert(to, step);
    }

    static void Walk(IEnumerable<Step> steps, Action<Step> visit)
    {
        foreach (var s in steps)
        {
            visit(s);
            foreach (var kids in new[] { s.Then, s.Else, s.Steps }) if (kids is not null) Walk(kids, visit);
        }
    }

    static T Copy<T>(T value) =>
        System.Text.Json.JsonSerializer.Deserialize<T>(System.Text.Json.JsonSerializer.Serialize(value, Core.Storage.Json.Pretty), Core.Storage.Json.Pretty)!;
}

// ====================================================================== editors

/// <summary>One setting in the step editor.</summary>
public sealed class ArgField : ObservableObject
{
    string _value;

    public ArgField(ArgSpec spec, string? value, IReadOnlyList<string> choices)
    {
        Spec = spec;
        _value = value ?? "";
        Choices = choices;
    }

    public ArgSpec Spec { get; }
    public string Label => Spec.Required ? Spec.Label + " *" : Spec.Label;
    public string? Help => Spec.Help;
    public IReadOnlyList<string> Choices { get; }
    public bool IsBool => Spec.Kind == ArgKind.Bool;
    public bool IsLong => Spec.Kind == ArgKind.LongText;
    public bool IsChoice => Spec.Kind is ArgKind.Choice or ArgKind.Recipe or ArgKind.Currency or ArgKind.Timer;
    public bool IsPlain => !IsBool && !IsLong && !IsChoice;

    public string Value { get => _value; set { if (Set(ref _value, value)) Raise(nameof(BoolValue)); } }

    public bool BoolValue
    {
        get => _value.Equals("true", StringComparison.OrdinalIgnoreCase);
        set => Value = value ? "true" : "false";
    }
}

/// <summary>A free name/value pair: extra step settings, or test variables.</summary>
public sealed class ArgRow : ObservableObject
{
    string _name, _value;
    public ArgRow(string name, string value) { _name = name; _value = value; }
    public string Name { get => _name; set => Set(ref _name, value); }
    public string Value { get => _value; set => Set(ref _value, value); }
}

public sealed class StepEditorDialog : DialogViewModel, IRowMenus
{
    readonly StepInfo? _info;
    readonly Step _original;
    readonly StepRegistry _registry;
    readonly bool _isNew;
    bool _enabled;

    public StepEditorDialog(StepInfo? info, Step step, EditorChoices choices, StepRegistry registry, bool isNew)
    {
        _info = info;
        _original = step;
        _registry = registry;
        _isNew = isNew;
        _enabled = step.Enabled;
        Weight = step.Weight.ToString(CultureInfo.InvariantCulture);
        var specs = info?.Args ?? Array.Empty<ArgSpec>();
        Fields = specs.Select(a => new ArgField(a, step.Arg(a.Name) ?? (a.Kind == ArgKind.Bool ? a.Default ?? "false" : null), a.Kind switch
        {
            ArgKind.Choice => a.Choices ?? Array.Empty<string>(),
            ArgKind.Recipe => choices.Recipes,
            ArgKind.Currency => choices.Currencies,
            ArgKind.Timer => choices.Timers,
            _ => Array.Empty<string>(),
        })).ToList();
        foreach (var (k, v) in step.Args.Where(kv => !specs.Any(a => a.Name.Equals(kv.Key, StringComparison.OrdinalIgnoreCase))))
            Others.Add(new ArgRow(k, v));
        AddOther = new RelayCommand(() => Others.Add(new ArgRow("", "")));
    }

    public override string Title => (_isNew ? "Add step: " : "Edit step: ") + (_info?.Path ?? _original.Kind);
    public override string OkText => _isNew ? "Add" : "Save";
    public override double Width => 560;
    public string Description => _info?.Description ?? $"{_original.Kind} is not a built-in step. Its settings are listed as they are in the file.";
    public IReadOnlyList<ArgField> Fields { get; }
    public ObservableCollection<ArgRow> Others { get; } = new();
    public bool HasOthers => Others.Count > 0 || _info is null;
    public RelayCommand AddOther { get; }
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    public string VariablesHint => "Any text can use %variables%, like %user% or %global.deaths%.";

    public string Weight { get; set; }
    public Step? Result { get; private set; }

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row is ArgRow a
        ? new[] { MenuEntry.Do("Delete", () => Others.Remove(a), Glyphs.Delete) }
        : null;

    protected override bool TryAccept()
    {
        if (!int.TryParse(Weight, NumberStyles.Integer, CultureInfo.InvariantCulture, out var weight) || weight < 1)
        { Error = "Random weight must be a positive whole number."; return false; }
        var step = new Step { Kind = _original.Kind, Weight = weight, Enabled = Enabled, Then = _original.Then, Else = _original.Else, Steps = _original.Steps };
        foreach (var f in Fields)
        {
            var v = f.Value.Trim();
            if (f.Spec.Required && v.Length == 0) { Error = $"Fill in {f.Spec.Label}."; return false; }
            if (f.Spec.Kind == ArgKind.Number && v.Length > 0 && !v.Contains('%') && !decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out _))
            { Error = $"{f.Spec.Label} must be a number (or a %variable%)."; return false; }
            if (f.IsBool)
            {
                var isDefaultTrue = f.Spec.Default == "true";
                if (f.BoolValue != isDefaultTrue || step.Kind is "global.set" or "global.add") step.Args[f.Spec.Name] = f.BoolValue ? "true" : "false";
                continue;
            }
            if (v.Length > 0) step.Args[f.Spec.Name] = f.IsLong ? f.Value : v;
        }
        foreach (var o in Others)
        {
            if (string.IsNullOrWhiteSpace(o.Name)) continue;
            if (step.Args.ContainsKey(o.Name.Trim())) { Error = $"{o.Name} is set twice."; return false; }
            step.Args[o.Name.Trim()] = o.Value;
        }
        var problems = _registry.Find(step.Kind)?.Validate(step).ToList() ?? new List<string>();
        if (problems.Count > 0) { Error = string.Join(" ", problems.Select(p => char.ToUpperInvariant(p[0]) + p[1..])); return false; }
        Result = step;
        return true;
    }
}

public sealed class TriggerEditorDialog : DialogViewModel
{
    static readonly string[] EventTypeChoices = Catalog.Triggers.Where(t => t.Kind == TriggerKind.Event && t.Type is not null)
        .Select(t => t.Type!).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(t => t == "*" ? "~" : t, StringComparer.OrdinalIgnoreCase).ToArray();
    static readonly string[] SourceChoices = new[] { "Any" }.Concat(Catalog.Triggers.Select(t => t.Source).OfType<string>()
        .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase)).ToArray();
    readonly Trigger _original;
    readonly TriggerInfo? _info;
    readonly bool _isNew;
    string _command, _aliases, _timer, _type, _source, _textContains;
    public bool Deny { get; set; }
    public bool PersistTotal { get; set; }
    public bool PersistUsers { get; set; }
    public string UserList { get; set; } = "";
    public string GroupList { get; set; } = "";
    public Action<bool>? Reset { get; init; }
    public RelayCommand ResetTotal => new(() => ClearCounts(false), () => Reset != null);
    public RelayCommand ResetUsers => new(() => ClearCounts(true), () => Reset != null);
    void ClearCounts(bool users)
    {
        try { Reset?.Invoke(users); Error = users ? "User counters reset." : "Command counter reset."; }
        catch (Exception e) { Error = "Could not reset counters: " + e.Message; }
    }
    bool _enabled, _ignoreBots, _mod, _vip, _sub;

    public TriggerEditorDialog(Trigger trigger, TriggerInfo? info, EditorChoices choices, bool isNew)
    {
        _original = trigger;
        _info = info;
        _isNew = isNew;
        _command = trigger.Command == "!" && isNew ? "!" : trigger.Command ?? "";
        Mode = trigger.Mode;
        Location = trigger.Location;
        CaseSensitive = trigger.CaseSensitive;
        _aliases = string.Join(Mode == CommandMode.Regex ? Environment.NewLine : " ", trigger.Aliases ?? new());
        if (trigger.Options is { } options)
        {
            Deny = options.Deny;
            PersistTotal = options.PersistCounter;
            PersistUsers = options.PersistUserCounter;
            UserList = string.Join(", ", options.Users);
            GroupList = string.Join(", ", options.Groups);
        }
        _timer = trigger.Timer ?? "*";
        _type = trigger.Type ?? "";
        Gesture = trigger.Gesture ?? "";
        _source = string.IsNullOrEmpty(trigger.Source) || trigger.Source == "*" ? "Any" : trigger.Source;
        _textContains = trigger.TextContains ?? "";
        _enabled = trigger.Enabled;
        _ignoreBots = trigger.IgnoreBots;
        var roles = trigger.Roles ?? new();
        _mod = roles.Contains(Roles.Moderator, StringComparer.OrdinalIgnoreCase);
        _vip = roles.Contains(Roles.Vip, StringComparer.OrdinalIgnoreCase);
        _sub = roles.Contains(Roles.Subscriber, StringComparer.OrdinalIgnoreCase);
        Timers = new[] { "*" }.Concat(choices.Timers).ToList();
    }

    public override string Title => (_isNew ? "Add trigger: " : "Edit trigger: ") + (_info?.Path ?? _original.Kind.ToString());
    public override string OkText => _isNew ? "Add" : "Save";
    public string Description => _info?.Description ?? "";

    /// <summary>The run variables this trigger gives, ready to paste into a step.</summary>
    public string VariablesText => _info is { AllVariables.Count: > 0 } i ? string.Join("  ", i.AllVariables.Select(v => $"%{v}%")) : "";
    public bool HasVariables => VariablesText.Length > 0;

    /// <summary>Shown for triggers Cuetra does not receive live yet.</summary>
    public string? LiveNote => _info switch
    {
        { Via: "meld-webchannel" } => "Connect Meld Studio under Platforms on this computer.",
        { Via: "obs-websocket" } => "Connect OBS Studio in Settings to receive this live.",
        { Live: false } i => $"Cuetra does not receive this from {SourceName(i.Source)} yet. You can set it up now and test it with Simulate; it fires for real once that connection is built.",
        { Via: "twitch-eventsub" } => "Arrives through Twitch EventSub while you are signed in as the streamer. If you signed in before this was added, sign out and in again on Connections > Twitch so Cuetra can ask Twitch for it.",
        _ => null,
    };

    static string SourceName(string? source) => source switch
    {
        "twitch" => "Twitch", "youtube" => "YouTube", "kick" => "Kick", "obs" => "OBS", "cuetra" => "Cuetra itself", null => "this platform", _ => source,
    };
    public bool IsCommand => _original.Kind == TriggerKind.Command;
    public bool IsTimer => _original.Kind == TriggerKind.Timer;
    public bool IsEvent => _original.Kind == TriggerKind.Event;
    public bool HasText => IsCommand || _type is "chat.message" or "chat.first";
    public bool HasViewer => !IsTimer && !IsHotkey;
    public IReadOnlyList<string> Timers { get; }
    public IReadOnlyList<string> EventTypes => EventTypeChoices;
    public IReadOnlyList<string> Sources => SourceChoices;

    public string Command { get => _command; set => Set(ref _command, value); }
    public string Aliases { get => _aliases; set => Set(ref _aliases, value); }
    public CommandMode[] Modes => Enum.GetValues<CommandMode>();
    public CommandLocation[] Locations => Enum.GetValues<CommandLocation>();
    public CommandMode Mode { get; set; }
    public CommandLocation Location { get; set; }
    public bool CaseSensitive { get; set; }
    public string Timer { get => _timer; set => Set(ref _timer, value); }
    public bool IsHotkey => IsEvent && string.Equals(Type.Trim(), Hotkey.Type, StringComparison.OrdinalIgnoreCase);
    public string Gesture { get; set; } = "";
    public string Type { get => _type; set { if (Set(ref _type, value)) { Raise(nameof(HasText)); Raise(nameof(IsHotkey)); Raise(nameof(HasViewer)); } } }
    public string Source { get => _source; set => Set(ref _source, value); }
    public string TextContains { get => _textContains; set => Set(ref _textContains, value); }
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    public bool IgnoreBots { get => _ignoreBots; set => Set(ref _ignoreBots, value); }
    public bool ModOnly { get => _mod; set => Set(ref _mod, value); }
    public bool VipOnly { get => _vip; set => Set(ref _vip, value); }
    public bool SubOnly { get => _sub; set => Set(ref _sub, value); }

    public Trigger? Result { get; private set; }

    protected override bool TryAccept()
    {
        var t = new Trigger { Kind = _original.Kind, Enabled = Enabled, IgnoreBots = IgnoreBots };
        if (IsCommand)
        {
            var cmd = Command.Trim();
            if (cmd.Length == 0 || cmd == "!") { Error = "Type the command, like !hello."; return false; }
            t.Mode = Mode;
            t.Location = Location;
            t.CaseSensitive = CaseSensitive;
            t.Command = cmd;
            var separators = Mode == CommandMode.Regex ? "\r\n" : " ,\r\n\t";
            var aliases = Aliases.Split(separators.ToCharArray(), StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
            t.Aliases = aliases.Count > 0 ? aliases : null;
            const StringSplitOptions split = StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries;
            t.Options = new CommandOptions
            {
                Id = _original.Options?.Id ?? _original.Command ?? Guid.NewGuid().ToString("N"),
                Deny = Deny, Users = UserList.Split(',', split).ToList(), Groups = GroupList.Split(',', split).ToList(),
                PersistCounter = PersistTotal, PersistUserCounter = PersistUsers
            };
            if (CommandMatching.Validate(t) is { } error) { Error = error; return false; }
        }
        if (IsTimer)
        {
            if (string.IsNullOrWhiteSpace(Timer)) { Error = "Pick a timer, or * for any timer."; return false; }
            t.Timer = Timer.Trim();
        }
        if (IsEvent)
        {
            if (string.IsNullOrWhiteSpace(Type)) { Error = "Pick what kind of event this is."; return false; }
            t.Type = Type.Trim();
        }
        if (IsHotkey)
        {
            if (Hotkey.Parse(Gesture) is not { } chord) { Error = Hotkey.Hint; return false; }
            t.Source = "cuetra";
            t.Type = Hotkey.Type;
            t.Gesture = chord.ToString();
            Result = t;
            return true;
        }
        t.Source = Source is "Any" or "" ? null : Source.Trim();
        if (HasText && TextContains.Trim().Length > 0) t.TextContains = TextContains.Trim();
        var roles = new List<string>();
        if (ModOnly) roles.Add(Roles.Moderator);
        if (VipOnly) roles.Add(Roles.Vip);
        if (SubOnly) roles.Add(Roles.Subscriber);
        t.Roles = roles.Count > 0 ? roles : null;
        Result = t;
        return true;
    }
}

/// <summary>One scenario: what fires, who, their roles, what they type, extra variables.</summary>
public sealed class ScenarioDialog : DialogViewModel, IRowMenus
{
    readonly bool _isNew;
    string _name, _user, _message, _trigger;
    bool _enabled, _mod, _vip, _sub, _broadcaster;

    public ScenarioDialog(SimScenario s, bool isNew)
    {
        _isNew = isNew;
        _name = s.Name;
        _enabled = s.Enabled;
        _trigger = s.Trigger;
        _user = s.User;
        _message = s.Message ?? "";
        bool Has(string r) => s.Roles.Contains(r, StringComparer.OrdinalIgnoreCase);
        _mod = Has(Roles.Moderator);
        _vip = Has(Roles.Vip);
        _sub = Has(Roles.Subscriber);
        _broadcaster = Has(Roles.Broadcaster);
        foreach (var (k, v) in s.Args) Args.Add(new ArgRow(k, v));
        AddArg = new RelayCommand(() => Args.Add(new ArgRow("", "")));
    }

    public override string Title => _isNew ? "New scenario" : "Edit scenario";
    public override string OkText => _isNew ? "Add" : "Save";
    public override double Width => 540;

    /// <summary>Which kind of trigger the scenario fires, shown as "Twitch > Raid".</summary>
    public IReadOnlyList<TriggerInfo> TriggerChoices => Catalog.Triggers;
    public TriggerInfo? TriggerChoice
    {
        get => Catalog.Triggers.FirstOrDefault(t => t.Id == _trigger);
        set { if (value is not null && Set(ref _trigger, value.Id, nameof(Trigger))) { Raise(); Raise(nameof(Hint)); } }
    }
    public string Trigger => _trigger;

    public string Hint => _trigger switch
    {
        "raid" => "Add viewers = 50 below to set the raid size (10 if you leave it out).",
        "sub" or "resub" => "Add months and tier (1000, 2000 or 3000) below, or leave them for the defaults.",
        "subgift" => "Add recipient below for who got the gift.",
        "timer" => "Add timerId below to say which timer finished.",
        _ => "What they type fills %message%, and for commands %input0%, %input1%...",
    };

    public string Name { get => _name; set => Set(ref _name, value); }
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    public string User { get => _user; set => Set(ref _user, value); }
    public string Message { get => _message; set => Set(ref _message, value); }
    public bool IsMod { get => _mod; set => Set(ref _mod, value); }
    public bool IsVip { get => _vip; set => Set(ref _vip, value); }
    public bool IsSub { get => _sub; set => Set(ref _sub, value); }
    public bool IsBroadcaster { get => _broadcaster; set => Set(ref _broadcaster, value); }
    public ObservableCollection<ArgRow> Args { get; } = new();
    public RelayCommand AddArg { get; }

    public SimScenario? Result { get; private set; }

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => new[]
    {
        MenuEntry.Do("Add", () => Args.Add(new ArgRow("", "")), Glyphs.Add),
        MenuEntry.Do("Delete", () => { if (row is ArgRow a) Args.Remove(a); }, Glyphs.Delete, row is ArgRow),
        MenuEntry.Separator,
        MenuEntry.Do("Delete all", () => Args.Clear(), null, Args.Count > 0),
    };

    protected override bool TryAccept()
    {
        if (string.IsNullOrWhiteSpace(Name)) { Error = "Give the scenario a name, like Big raid."; return false; }
        var roles = new List<string>();
        if (IsBroadcaster) roles.Add(Roles.Broadcaster);
        if (IsMod) roles.Add(Roles.Moderator);
        if (IsVip) roles.Add(Roles.Vip);
        if (IsSub) roles.Add(Roles.Subscriber);
        var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in Args)
        {
            var key = a.Name.Trim().Trim('%');
            if (key.Length == 0) continue;
            if (!args.TryAdd(key, a.Value)) { Error = $"{key} is listed twice."; return false; }
        }
        Result = new SimScenario
        {
            Name = Name.Trim(),
            Enabled = Enabled,
            Trigger = _trigger,
            User = string.IsNullOrWhiteSpace(User) ? "Tester" : User.Trim(),
            Message = string.IsNullOrWhiteSpace(Message) ? null : Message.Trim(),
            Roles = roles,
            Args = args,
        };
        return true;
    }
}

/// <summary>A line in the scenario list.</summary>
public sealed class ScenarioRow : ObservableObject, IHasMenu
{
    readonly ScenariosDialog _owner;
    bool _enabled;

    public ScenarioRow(SimScenario s, ScenariosDialog owner)
    {
        Scenario = s;
        _enabled = s.Enabled;
        _owner = owner;
    }

    public SimScenario Scenario { get; private set; }
    public string Name => Scenario.Name;
    public string What
    {
        get
        {
            var t = Catalog.Triggers.FirstOrDefault(x => x.Id == Scenario.Trigger)?.Title ?? Scenario.Trigger;
            var who = Scenario.Roles.Count > 0 ? $"{Scenario.User} ({string.Join(", ", Scenario.Roles)})" : Scenario.User;
            return Scenario.Message is { } m ? $"{t}: {who} says \"{m}\"" : $"{t}: {who}";
        }
    }

    public bool Enabled
    {
        get => _enabled;
        set { if (Set(ref _enabled, value)) Scenario.Enabled = value; }
    }

    internal void Replace(SimScenario s) { Scenario = s; _enabled = s.Enabled; Raise(nameof(Name)); Raise(nameof(What)); Raise(nameof(Enabled)); }

    public RelayCommand EditCommand => new(() => _owner.Edit(this));
    public IReadOnlyList<MenuEntry> BuildMenu() => _owner.RowMenu(this);
}

/// <summary>
/// The Simulate button's scenario list. Add as many as you like, turn them on and off, put them
/// in order, and choose how the button picks: the one picked, in order, or random.
/// </summary>
public sealed class ScenariosDialog : DialogViewModel
{
    readonly IShellServices _ui;
    readonly Recipe _recipe;
    SimulateMode _mode;
    bool _affectStats;
    ScenarioRow? _selected;

    public ScenariosDialog(Recipe recipe, IShellServices ui, bool affectStats)
    {
        _recipe = recipe;
        _ui = ui;
        _mode = recipe.SimulateMode;
        _affectStats = affectStats;
        foreach (var s in recipe.Scenarios ?? new()) Rows.Add(new ScenarioRow(Copy(s), this));
        Add = new RelayCommand(() => AddNew());
        EditSelected = new RelayCommand(() => { if (Selected is { } r) Edit(r); });
        MoveUp = new RelayCommand(() => { if (Selected is { } r) Move(r, -1); });
        MoveDown = new RelayCommand(() => { if (Selected is { } r) Move(r, +1); });
        Delete = new RelayCommand(() => { if (Selected is { } r) Rows.Remove(r); });
    }

    public override string Title => $"Simulate scenarios: {_recipe.Name}";
    public override double Width => 620;

    public ObservableCollection<ScenarioRow> Rows { get; } = new();
    public ScenarioRow? Selected { get => _selected; set => Set(ref _selected, value); }
    public RelayCommand Add { get; }
    public RelayCommand EditSelected { get; }
    public RelayCommand MoveUp { get; }
    public RelayCommand MoveDown { get; }
    public RelayCommand Delete { get; }

    public bool ModeSelected { get => _mode == SimulateMode.Selected; set { if (value) SetMode(SimulateMode.Selected); } }
    public bool ModeInOrder { get => _mode == SimulateMode.InOrder; set { if (value) SetMode(SimulateMode.InOrder); } }
    public bool ModeRandom { get => _mode == SimulateMode.Random; set { if (value) SetMode(SimulateMode.Random); } }
    public SimulateMode Mode => _mode;

    /// <summary>For every simulation, not just this recipe.</summary>
    public bool AffectStats { get => _affectStats; set => Set(ref _affectStats, value); }

    public IReadOnlyList<SimScenario> Result => Rows.Select(r => r.Scenario).ToList();

    void SetMode(SimulateMode m)
    {
        _mode = m;
        Raise(nameof(ModeSelected)); Raise(nameof(ModeInOrder)); Raise(nameof(ModeRandom));
    }

    internal void AddNew(int at = -1)
    {
        var first = _recipe.Triggers.FirstOrDefault();
        var start = new SimScenario
        {
            Name = NextName(),
            Trigger = first is null ? "chat.message" : Catalog.TriggerFor(first)?.Id ?? "chat.message",
            Message = first?.Kind == TriggerKind.Command ? first.Command : null,
        };
        var dialog = new ScenarioDialog(start, isNew: true);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        var row = new ScenarioRow(dialog.Result!, this);
        if (at < 0 || at > Rows.Count) Rows.Add(row); else Rows.Insert(at, row);
        Selected = row;
    }

    internal void Edit(ScenarioRow row)
    {
        var dialog = new ScenarioDialog(Copy(row.Scenario), isNew: false);
        _ui.ShowDialog(dialog);
        if (dialog.Accepted) row.Replace(dialog.Result!);
    }

    internal IReadOnlyList<MenuEntry> RowMenu(ScenarioRow row)
    {
        var at = Rows.IndexOf(row);
        return new[]
        {
            MenuEntry.Do("Edit...", () => Edit(row), Glyphs.Edit),
            MenuEntry.Check("Enabled", row.Enabled, () => row.Enabled = !row.Enabled),
            MenuEntry.Separator,
            MenuEntry.Do("Add after...", () => AddNew(Rows.IndexOf(row) + 1), Glyphs.Add),
            MenuEntry.Do("Duplicate", () => Rows.Insert(Rows.IndexOf(row) + 1, new ScenarioRow(Copy(row.Scenario, row.Name + " (copy)"), this)), Glyphs.Copy),
            MenuEntry.Do("Move up", () => Move(row, -1), "\uE70E", at > 0),
            MenuEntry.Do("Move down", () => Move(row, +1), "\uE70D", at < Rows.Count - 1),
            MenuEntry.Separator,
            MenuEntry.Do("Delete", () => Rows.Remove(row), Glyphs.Delete),
        };
    }

    void Move(ScenarioRow row, int by)
    {
        var at = Rows.IndexOf(row);
        var to = at + by;
        if (at < 0 || to < 0 || to >= Rows.Count) return;
        Rows.Move(at, to);
    }

    string NextName()
    {
        for (var n = 1; ; n++) if (!Rows.Any(r => r.Name == $"Scenario {n}")) return $"Scenario {n}";
    }

    static SimScenario Copy(SimScenario s, string? name = null) => new()
    {
        Name = name ?? s.Name, Enabled = s.Enabled, Trigger = s.Trigger, User = s.User, Message = s.Message,
        Roles = s.Roles.ToList(), Args = new Dictionary<string, string>(s.Args, StringComparer.OrdinalIgnoreCase),
    };

    protected override bool TryAccept() => true;
}
