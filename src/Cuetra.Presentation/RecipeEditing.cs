using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Voice;

namespace Cuetra.Presentation;

/// <summary>A trigger line on the Recipes page. Double-click to edit, right-click for more.</summary>
public sealed class TriggerItem : IHasMenu
{
    readonly RecipesViewModel _page;

    public TriggerItem(Trigger trigger, RecipesViewModel page)
    {
        Trigger = trigger;
        _page = page;
        var d = RecipesViewModel.Describe(trigger, page.RewardName, page.GoalName);
        Kind = d.Kind;
        What = d.What;
        Source = d.Source;
        Criteria = trigger.Gesture ?? d.Criteria;
        // A test trigger's criteria are its arguments, like Streamer.bot's list.
        if (trigger.TestArgs is { Count: > 0 } args) Criteria = string.Join(", ", args.Select(a => $"{a.Key} = {a.Value}"));
        var info = Catalog.TriggerFor(trigger);
        Category = info?.Group is { } g ? $"{info.Category} > {g}" : info?.Category ?? "Core";
        Type = info?.Title ?? trigger.Type ?? d.Kind;
        Live = info?.Live ?? true;
        if (!Live) Criteria = Criteria.Length == 0 ? "does not work live yet" : "does not work live yet, " + Criteria;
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

    /// <summary>For recipes with states: what this trigger does, like Flip or Go to BRB. Empty for a normal recipe.</summary>
    public string Does => _page.DoesText(Trigger);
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
    public string Title => IsBranch ? (Branch == "then" ? "True result" : "False result") : Step is null ? "" : RecipesViewModel.StepTitle(Step);
    public string CountText => IsBranch ? $"({Parent.Count})" : "";
    public string Category => Step is null ? "" : Catalog.Step(Step.Kind)?.Category ?? "Other";
    public string Summary => Step is null ? (IsBranch ? "" : "Empty. Right-click to add a step inside, or drop one here.") : RecipesViewModel.Summarize(_page.AsShown(Step), _page.RecipeName);

    /// <summary>Variants: the settings the shown variant changes on this step, like "animation, bounce". Empty on Base and for unchanged steps.</summary>
    public string ChangedHere => Step is null ? "" : _page.ChangedHere(Step);
    public bool IsChangedHere => ChangedHere.Length > 0;
    public string ChangedHereText => IsChangedHere ? "Changed here: " + ChangedHere : "";
    public bool Enabled => Step?.Enabled ?? Owner?.Enabled ?? true;

    /// <summary>Settings > Recipes colors: a Comment's color, or the turned-off color. Null: the usual text color.</summary>
    public string? TextColor => IsPlaceholder ? null : _page.StepLook.TextColor(Step, Enabled);
    public bool HasTextColor => TextColor is not null;
    /// <summary>Off, with no turned-off color set: the line fades.</summary>
    public bool Faded => _page.StepLook.Fades(Enabled);

    /// <summary>Run another recipe or Set state on a recipe that is turned off: it is skipped when the run gets here. Its name tile fades and "toggled off" shows.</summary>
    public bool TargetOff => Step is { Kind: "run" or "state.set" } s && s.Arg("recipe") is { } id && !id.Contains('%') && _page.RecipeIsOff(id.Trim());
    /// <summary>Off, with a turned-off color set: the step's name takes the color too.</summary>
    public bool TitleColored => !IsPlaceholder && _page.StepLook.ColorsTitle(Enabled);

    /// <summary>This is the step the recipe's last failed run stopped at: the outline draws it in red.</summary>
    public bool IsFailed => Step is not null && _page.IsFailedStep(Step);
    public string FailureText => IsFailed && _page.SelectedFailure is { } f ? RecipesViewModel.FailureLine(f) : "";
    public RelayCommand EditCommand => new(() => { if (Step is not null) _page.EditStep(this); else if (CanFold) _page.ToggleStep(this); });
    public RelayCommand Toggle => new(() => _page.ToggleStep(this));
    public IReadOnlyList<MenuEntry> BuildMenu() => _page.StepMenu(this);
}

/// <summary>Lists the editors offer in drop-downs.</summary>
public sealed record EditorChoices(IReadOnlyList<string> Recipes, IReadOnlyList<string> Currencies, IReadOnlyList<string> Timers, IReadOnlyList<string>? Groups = null, IReadOnlyList<string>? Subathons = null, IReadOnlyList<string>? Personalities = null, IReadOnlyList<string>? Webhooks = null,
    IReadOnlyList<KeyValuePair<string, string>>? Rewards = null, IReadOnlyList<string>? Voices = null, IReadOnlyList<string>? Devices = null, IReadOnlyList<string>? MyVoices = null, IReadOnlyList<string>? Sounds = null,
    IReadOnlyList<string>? RewardModes = null, IReadOnlyList<string>? RewardScenes = null, IReadOnlyList<string>? RewardTags = null,
    IReadOnlyList<KeyValuePair<string, string>>? Goals = null, IReadOnlyList<KeyValuePair<string, string>>? RecipeNames = null,
    IReadOnlyList<string>? Categories = null)
{
    /// <summary>Goals by name; ones that share a name also show their id. A goal that is gone keeps its id, so nothing is lost on Save.</summary>
    internal string GoalName(string? id) => id is null ? "" : (Goals ?? []).FirstOrDefault(g => g.Key.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase)).Value ?? id;
    internal string GoalId(string name) => (Goals ?? []).FirstOrDefault(g => g.Value.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)).Key ?? name.Trim();
}

/// <summary>One row in the Recipes step search: the action name, plus its area when two actions share a name.</summary>
public sealed class StepSearchHit
{
    public StepSearchHit(StepInfo info, string label) { Info = info; Label = label; }
    public StepInfo Info { get; }
    public string Kind => Info.Kind;
    public string Title => Info.Title;
    public string Description => Info.Description;
    public string Path => Info.Path;
    public string Label { get; }

    public static IReadOnlyList<StepSearchHit> For(IReadOnlyList<StepInfo> steps)
    {
        return steps.Select(s => new StepSearchHit(s, DistinctLabel(s.Title, s.Group, s.Category, steps.Where(o => o.Title.Equals(s.Title, StringComparison.OrdinalIgnoreCase)).Select(o => (o.Group, o.Category))))).ToList();
    }

    /// <summary>The name alone, unless another row shares it. Then the group, or the area when the group is shared too.</summary>
    internal static string DistinctLabel(string title, string? group, string category, IEnumerable<(string? Group, string Category)> same)
    {
        var rows = same.ToList();
        if (rows.Count <= 1) return title;
        var area = group ?? category;
        if (rows.Count(o => string.Equals(o.Group ?? o.Category, area, StringComparison.OrdinalIgnoreCase)) == 1)
            return $"{title} ({area})";
        return $"{title} ({category})";
    }
}

/// <summary>One row in the Recipes trigger search: the trigger name, plus its area when two share a name.</summary>
public sealed class TriggerSearchHit
{
    public TriggerSearchHit(TriggerInfo info, string label) { Info = info; Label = label; }
    public TriggerInfo Info { get; }
    public string Title => Info.Title;
    public string Description => Info.Description;
    public string Path => Info.Path;
    public string Label { get; }

    public static IReadOnlyList<TriggerSearchHit> For(IReadOnlyList<TriggerInfo> triggers, Func<TriggerInfo, string>? title = null)
    {
        title ??= t => t.Title;
        return triggers.Select(t =>
        {
            var name = title(t);
            var same = triggers.Where(o => title(o).Equals(name, StringComparison.OrdinalIgnoreCase)).Select(o => (o.Group, o.Category));
            return new TriggerSearchHit(t, StepSearchHit.DistinctLabel(name, t.Group, t.Category, same));
        }).ToList();
    }
}

public sealed partial class RecipesViewModel : IRowMenus, IListMenus, IPageMenu
{
    string _stepSearch = "", _triggerSearch = "";
    bool _stepSearchOpen, _triggerSearchOpen;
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
    const double DetailsMin = 360, Splitter = 12, NameMin = 130, OnColumn = 66, RowChrome = 30;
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

    // The same for height. In a short window (the smallest one with Activity open leaves about 200 pixels)
    // the problem panel folds to one line, then the page title goes, since the tab above already says
    // Recipes. The list never gets less than ListMin: past that the page scrolls instead.
    const double PageMargins = 36, HeaderRoom = 72, ProblemsLine = 48, ProblemsOpen = 120, ListMin = 240;
    double _availableHeight = 640;
    bool _problemsAsked;

    /// <summary>The height the page can show at once, reported by the view.</summary>
    public double AvailableHeight
    {
        get => _availableHeight;
        set { if (value <= 0 || Math.Abs(value - _availableHeight) < 1) return; _availableHeight = value; RaiseHeights(); }
    }

    public bool ShowsHeader => _availableHeight >= 340;

    /// <summary>Too short for the whole problem panel: it is one line with a Show button.</summary>
    public bool ProblemsFold => _availableHeight < 540;
    public bool ShowsProblemDetails => !ProblemsFold || _problemsAsked;
    public string ProblemsToggleText => _problemsAsked ? "Hide" : "Show";
    public RelayCommand ToggleProblems => new(() => { _problemsAsked = !_problemsAsked; RaiseHeights(); });

    /// <summary>What the page is laid out in. Taller than what fits means the page scrolls.</summary>
    public double PageHeight => Math.Max(_availableHeight - PageMargins, ListMin + (ShowsHeader ? HeaderRoom : 0)
        + (HasProblems ? ProblemsLine + (ShowsProblemDetails ? ProblemsOpen : 0) : 0));

    void RaiseHeights()
    {
        Raise(nameof(ShowsHeader));
        Raise(nameof(ProblemsFold));
        Raise(nameof(ShowsProblemDetails));
        Raise(nameof(ProblemsToggleText));
        Raise(nameof(PageHeight));
    }

    /// <summary>Called when a drag ends, so the file is written once per drag instead of on every pixel.</summary>
    public RelayCommand SaveLayout { get; private set; } = null!;
    public RelayCommand ClearStepSearch { get; private set; } = null!;
    public RelayCommand ClearTriggerSearch { get; private set; } = null!;
    public RelayCommand OpenStepSearch { get; private set; } = null!;
    public RelayCommand DismissStepSearch { get; private set; } = null!;
    public RelayCommand OpenTriggerSearch { get; private set; } = null!;
    public RelayCommand DismissTriggerSearch { get; private set; } = null!;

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
        "recipes.simulate" => SimulateMenu(),
        "recipes.tools" => ToolsMenu(),
        "triggers" => TriggerListMenu(),
        "steps" => StepListMenu(),
        "nodes" => NodesMenu(),
        "states" => CanAddState ? new[] { MenuEntry.Do("Add state", () => AddState!.Execute(null), Glyphs.Add) } : null,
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
        set
        {
            if (!Set(ref _stepSearch, value)) return;
            _stepSearchOpen = _stepSearch.Trim().Length > 0;
            Raise(nameof(StepMatches));
            Raise(nameof(HasStepMatches));
        }
    }

    public IReadOnlyList<StepSearchHit> StepMatches => _stepSearch.Trim().Length == 0 ? Array.Empty<StepSearchHit>() : StepSearchHit.For(Catalog.SearchSteps(_stepSearch).Where(s => !_s.Apps.HidesStep(s.Kind)).Take(12).ToList());
    /// <summary>The results list is showing. Clicking away hides it and leaves the typed words in the box.</summary>
    public bool HasStepMatches => _stepSearchOpen && StepMatches.Count > 0;

    public string TriggerSearch
    {
        get => _triggerSearch;
        set
        {
            if (!Set(ref _triggerSearch, value)) return;
            _triggerSearchOpen = _triggerSearch.Trim().Length > 0;
            Raise(nameof(TriggerMatches));
            Raise(nameof(HasTriggerMatches));
        }
    }

    public IReadOnlyList<TriggerSearchHit> TriggerMatches => _triggerSearch.Trim().Length == 0 ? Array.Empty<TriggerSearchHit>() : TriggerSearchHit.For(Catalog.SearchTriggers(_triggerSearch).Where(t => t.Live).Take(12).ToList());
    /// <summary>The results list is showing. Clicking away hides it and leaves the typed words in the box.</summary>
    public bool HasTriggerMatches => _triggerSearchOpen && TriggerMatches.Count > 0;

    void SetStepSearchOpen(bool open)
    {
        if (_stepSearchOpen == open) return;
        _stepSearchOpen = open;
        Raise(nameof(HasStepMatches));
    }

    void SetTriggerSearchOpen(bool open)
    {
        if (_triggerSearchOpen == open) return;
        _triggerSearchOpen = open;
        Raise(nameof(HasTriggerMatches));
    }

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
        OpenStepSearch = new RelayCommand(() => SetStepSearchOpen(true));
        DismissStepSearch = new RelayCommand(() => SetStepSearchOpen(false));
        OpenTriggerSearch = new RelayCommand(() => SetTriggerSearchOpen(true));
        DismissTriggerSearch = new RelayCommand(() => SetTriggerSearchOpen(false));
        PickStep = new RelayCommand(p =>
        {
            var info = p as StepInfo ?? (p as StepSearchHit)?.Info ?? StepMatches.FirstOrDefault()?.Info;
            if (info is null || Selected is null) return;
            StepSearch = "";
            if (NodeAddPlace() is { } place) { AddStep(info, place.List, place.Index); return; }
            var root = Root(Selected.Recipe);
            AddStep(info, root, root.Count);
        });
        PickTrigger = new RelayCommand(p =>
        {
            var info = p as TriggerInfo ?? (p as TriggerSearchHit)?.Info ?? TriggerMatches.FirstOrDefault()?.Info;
            if (info is null || Selected is null) return;
            TriggerSearch = "";
            AddTrigger(info);
        });
        Simulate = new AsyncCommand(SimulateSelectedAsync, ex => _ui.Post(() => LastResult = ex.Message));
        EditScenarios = new RelayCommand(OpenScenarios, () => Selected is not null);
        InitStates();
    }

    // ------------------------------------------------------------------ details

    void ShowDetails()
    {
        _shownFailure = SelectedFailure;
        Triggers.Clear();
        Steps.Clear();
        var keep = _selectedScenario?.Name;
        Scenarios.Clear();
        EditScenarios?.NotifyCanExecuteChanged();
        ShowStates();
        UsedBy.Show(_selected?.Recipe);
        if (_selected is null) { Nodes = null; SelectedScenario = null; Raise(nameof(SimulateSummary)); Raise(nameof(HasScenarios)); return; }
        foreach (var t in _selected.Recipe.Triggers) Triggers.Add(new TriggerItem(t, this));
        AddStepRows(Root(_selected.Recipe), 0);
        BuildNodes();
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

    internal bool IsStepCollapsed(StepItem item) => item.Step is { Kind: "group" } g ? g.Collapsed
        : (item.Step ?? item.Owner) is not null && _foldedSteps.Contains(FoldKey(item));

    internal void ToggleStep(StepItem item)
    {
        if (!item.CanFold) return;
        // A group's fold is saved with the recipe, so it stays folded after a save or a restart.
        if (item.Step is { Kind: "group" } group)
        {
            FoldGroup(group, !group.Collapsed);
            return;
        }
        var key = FoldKey(item);
        if (!_foldedSteps.Remove(key)) _foldedSteps.Add(key);
        RefreshSteps();
    }

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => null;

    // ------------------------------------------------------------------ menus

    RecentSteps? _recent;
    RecentSteps Recent => _recent ??= new RecentSteps(Path.Combine(_s.Host.Paths.Root, "recent-steps.json"));

    /// <summary>
    /// Add > Twitch > Moderation > Timeout viewer: a search box, the last steps added, then one submenu
    /// per area and, in the bigger areas, one per group. Catalog.Places decides the layout.
    /// </summary>
    internal MenuEntry[] StepAddMenu(Action<StepInfo> pick)
    {
        void Pick(StepInfo s) => pick(s);
        MenuEntry Item(StepInfo s) => Starred(s, null);
        MenuEntry Starred(StepInfo s, string? glyph) =>
            MenuEntry.Starrable(s.Title, () => Pick(s), () => Star(FavoriteSteps, s.Kind, s.Title), FavoriteSteps.Contains(s.Kind), glyph);
        bool Offered(StepInfo s) => !_s.Apps.HidesStep(s.Kind) && s.Category switch { "YouTube" => _s.Platforms.IsOn("youtube"), "Kick" => _s.Platforms.IsOn("kick"), _ => true };

        var menu = new List<MenuEntry>
        {
            MenuEntry.Search("Search steps", text =>
            {
                var hits = StepSearchHit.For(Catalog.SearchSteps(text).Where(s => !_s.Apps.HidesStep(s.Kind)).Take(12).ToList()).Select(s => MenuEntry.Do(s.Label, () => Pick(s.Info))).ToArray();
                return hits.Length > 0 ? hits : new[] { MenuEntry.Label("No steps match. Try fewer words.") };
            }),
        };
        // Favorites (Ctrl+click any step), then the steps most recipes use, then the last ones added.
        menu.Add(MenuEntry.Separator);
        var favorites = FavoriteSteps.Ids.Select(Catalog.Step).OfType<StepInfo>().Where(Offered).ToList();
        if (favorites.Count > 0)
        {
            menu.Add(MenuEntry.Label("Favorites"));
            menu.AddRange(favorites.Select(s => Starred(s, AreaGlyph(s.Category))));
        }
        else menu.Add(MenuEntry.Label("Ctrl+click a step to add it to Favorites"));
        menu.Add(MenuEntry.Separator);
        menu.Add(MenuEntry.Label("Building blocks"));
        menu.AddRange(BuildingBlocks.Select(Catalog.Step).OfType<StepInfo>().Where(Offered).Select(s => Starred(s, BlockGlyph(s.Kind))));
        var recent = Recent.Kinds.Select(Catalog.Step).OfType<StepInfo>().Where(Offered).ToList();
        if (recent.Count > 0)
        {
            menu.Add(MenuEntry.Separator);
            menu.Add(MenuEntry.Label("Recent"));
            menu.AddRange(recent.Select(Item));
        }
        // YouTube and Kick steps show once that platform is turned on (Settings > Platforms), like everywhere
        // else, and Streamlabs Desktop and Meld Studio steps once you use that app.
        var areas = new List<MenuEntry>();
        foreach (var area in Catalog.AllSteps.Where(s => !_s.Apps.HidesStep(s.Kind)).GroupBy(s => s.Category).Where(a => a.Key switch { "YouTube" => _s.Platforms.IsOn("youtube"), "Kick" => _s.Platforms.IsOn("kick"), _ => true }))
        {
            var loose = area.Where(s => s.Group is null).Select(Item);
            var groups = area.Where(s => s.Group is not null).GroupBy(s => s.Group!).Select(g => ModGroup(area.Key, g.Key, null, g.Select(Item).ToArray()) ?? MenuEntry.Sub(g.Key, null, g.Select(Item).ToArray()));
            areas.Add(MenuEntry.Area(area.Key, AreaGlyph(area.Key), area.Key, loose.Concat(groups).ToArray()));
        }
        AddInGroups(menu, areas, _s.StepMenu);
        return menu.ToArray();
    }

    /// <summary>The steps most recipes are built from, at the top of the Add step menu.</summary>
    public static readonly IReadOnlyList<string> BuildingBlocks = ["group", "if", "wait", "set", "global.set", "run", "chat.send"];

    static string BlockGlyph(string kind) => kind switch
    {
        "group" => Glyphs.Folder,
        "if" => Glyphs.Command,
        "wait" => Glyphs.Timer,
        "set" or "global.set" => Glyphs.Variables,
        "run" => Glyphs.Recipes,
        _ => Glyphs.Chat,
    };

    /// <summary>The triggers most shows start from, at the top of the Add trigger menu.</summary>
    public static readonly IReadOnlyList<string> CommonTriggers = ["command", "chat.message", "chat.first", "twitch:channel.follow", "sub", "twitch:chat.cheer", "raid"];

    FavoriteList FavoriteSteps => _favoriteSteps ??= new FavoriteList(Path.Combine(_s.Host.Paths.Root, "favorite-steps.json"), p => _s.Host.Activity.Error("ui", p));
    FavoriteList? _favoriteSteps;
    FavoriteList FavoriteTriggers => _favoriteTriggers ??= new FavoriteList(Path.Combine(_s.Host.Paths.Root, "favorite-triggers.json"), p => _s.Host.Activity.Error("ui", p));
    FavoriteList? _favoriteTriggers;

    void Star(FavoriteList list, string id, string title) =>
        LastResult = list.Toggle(id) ? $"Added {title} to Favorites." : $"Took {title} off Favorites.";

    /// <summary>The areas in the groups and order from Add menus in Settings, with a line before each group.</summary>
    static void AddInGroups(List<MenuEntry> menu, List<MenuEntry> areas, MenuLayout layout)
    {
        foreach (var group in layout.Arrange(areas, a => a.Header))
        {
            menu.Add(MenuEntry.Separator);
            menu.AddRange(group);
        }
    }

    public static string? AreaGlyph(string area) => area switch
    {
        "Flow" => Glyphs.Command,
        "Chat" => Glyphs.Chat,
        "AI" => Glyphs.Ai,
        "Variables" => Glyphs.Variables,
        "Text and math" => Glyphs.Data,
        "Points and timers" => Glyphs.Coin,
        "Viewers" => Glyphs.People,
        "Twitch" => Glyphs.Twitch,
        "Streaming apps" => Glyphs.Services,
        "Voice" => Glyphs.Voice,
        "Sound" => Glyphs.Sound,
        "Overlays" => Glyphs.Window,
        "PNG Tuber" => Glyphs.Smile,
        "Code" => Glyphs.Console,
        "On and off" => Glyphs.Sliders,
        "Giveaways and lists" => Glyphs.List,
        "YouTube" => Glyphs.Live,
        "Kick" => Glyphs.Chat,
        "Files and web" => Glyphs.Folder,
        "This PC" => Glyphs.Platforms,
        "Stream Deck" => Glyphs.Sliders,
        "Lumia Stream" => Glyphs.Lightbulb,
        "VTube Studio" => Glyphs.Person,
        "OBS Studio" or "Streamlabs Desktop" or "Meld Studio" => Glyphs.Live,
        Core.Mods.ModHost.Area => Glyphs.Puzzle,
        _ => null,
    };

    RecentSteps RecentTriggers => _recentTriggers ??= new RecentSteps(Path.Combine(_s.Host.Paths.Root, "recent-triggers.json"));
    RecentSteps? _recentTriggers;

    /// <summary>
    /// Laid out like the step Add menu: a search box, the last triggers added, then one submenu per area
    /// (Twitch > Raid > Raid Start). Triggers Cuetra does not receive live yet are left out.
    /// </summary>
    internal MenuEntry[] TriggerAddMenu(Action<TriggerInfo> pick)
    {
        void Pick(TriggerInfo t) { RecentTriggers.Used(t.Id); pick(t); }
        string Title(TriggerInfo t) => t.Title;
        MenuEntry Item(TriggerInfo t) => Starred(t, Title(t), null);
        MenuEntry Starred(TriggerInfo t, string header, string? glyph) =>
            MenuEntry.Starrable(header, () => Pick(t), () => Star(FavoriteTriggers, t.Id, t.Title), FavoriteTriggers.Contains(t.Id), glyph);
        bool Offered(TriggerInfo t) => t.Live && !_s.Platforms.Hides(t.Category) && !_s.Apps.Hides(t.Category);
        TriggerInfo? ById(string id) => Catalog.AllTriggers.FirstOrDefault(t => t.Id == id);

        var menu = new List<MenuEntry>
        {
            MenuEntry.Search("Search triggers", text =>
            {
                var hits = TriggerSearchHit.For(Catalog.SearchTriggers(text).Where(t => t.Live && !_s.Platforms.Hides(t.Category) && !_s.Apps.Hides(t.Category)).Take(12).ToList(), Title).Select(t => MenuEntry.Do(t.Label, () => Pick(t.Info))).ToArray();
                return hits.Length > 0 ? hits : new[] { MenuEntry.Label("No triggers match. Try fewer words.") };
            }),
        };
        menu.Add(MenuEntry.Separator);
        var favorites = FavoriteTriggers.Ids.Select(ById).OfType<TriggerInfo>().Where(Offered).ToList();
        if (favorites.Count > 0)
        {
            menu.Add(MenuEntry.Label("Favorites"));
            menu.AddRange(favorites.Select(t => Starred(t, $"{Title(t)}   {t.Category}", TriggerAreaGlyph(t.Category))));
        }
        else menu.Add(MenuEntry.Label("Ctrl+click a trigger to add it to Favorites"));
        menu.Add(MenuEntry.Separator);
        menu.Add(MenuEntry.Label("Most used"));
        menu.AddRange(CommonTriggers.Select(ById).OfType<TriggerInfo>().Where(Offered).Select(t => Starred(t, t.Id == "command" ? Title(t) : $"{Title(t)}   {t.Category}", TriggerAreaGlyph(t.Category))));
        var recent = RecentTriggers.Kinds.Select(ById).OfType<TriggerInfo>().Where(Offered).ToList();
        if (recent.Count > 0)
        {
            menu.Add(MenuEntry.Separator);
            menu.Add(MenuEntry.Label("Recent"));
            menu.AddRange(recent.Select(t => Starred(t, $"{Title(t)}   {t.Category}", null)));
        }
        var areas = new List<MenuEntry>();
        // Triggers Cuetra does not receive live yet are not offered: they come back here once they work.
        foreach (var area in Catalog.AllTriggers.Where(t => t.Live && !_s.Platforms.Hides(t.Category) && !_s.Apps.Hides(t.Category)).GroupBy(t => t.Category))
        {
            var loose = area.Where(t => t.Group is null).Select(Item);
            // Groups that are services (Ko-fi, Streamlabs, Wave Link) carry their name as a logo too.
            var groups = area.Where(t => t.Group is not null).GroupBy(t => t.Group!)
                .Select(g => ModGroup(area.Key, g.Key, null, g.OrderBy(t => !t.Live).Select(Item).ToArray()) ?? MenuEntry.Area(g.Key, null, g.Key, g.OrderBy(t => !t.Live).Select(Item).ToArray()));
            areas.Add(MenuEntry.Area(area.Key, TriggerAreaGlyph(area.Key), area.Key, loose.Concat(groups).ToArray()));
        }
        AddInGroups(menu, areas, _s.TriggerMenu);
        return menu.ToArray();
    }

    /// <summary>Under Modded, a mod's steps and triggers sit under its own logo, as on its page in the left bar. Null for anything else, or a mod without an icon.</summary>
    MenuEntry? ModGroup(string area, string group, string? glyph, MenuEntry[] items)
    {
        if (area != Core.Mods.ModHost.Area) return null;
        var mod = _s.Host.Mods.Mods.FirstOrDefault(m => m.Manifest is { } man && string.Equals(man.Name, group, StringComparison.OrdinalIgnoreCase));
        return mod?.Manifest?.Icon is { } icon ? MenuEntry.Pictured(group, new IconImage("mod:" + mod.Id, glyph, icon.Shapes), icon.Color, items) : null;
    }

    public static string? TriggerAreaGlyph(string area) => area switch
    {
        "Core" => Glyphs.Command,
        "Chat" => Glyphs.Chat,
        "AI" => Glyphs.Ai,
        "Twitch" or "YouTube" or "Kick" => Glyphs.Twitch,
        "Cuetra" => Glyphs.Recipes,
        Core.Mods.ModHost.Area => Glyphs.Puzzle,
        "OBS Studio" or "Meld Studio" or "Streamlabs Desktop" => Glyphs.Live,
        "Integrations" => Glyphs.Plug,
        "Elgato" => Glyphs.Platforms,
        "Custom" => Glyphs.Edit,
        _ => null,
    };

    internal IReadOnlyList<MenuEntry> TriggerMenu(TriggerItem item)
    {
        return new[]
        {
            MenuEntry.Sub("Add", Glyphs.Add, TriggerAddMenu(AddTrigger)),
            MenuEntry.Separator,
        }.Concat(DoesMenu(item)).Concat(new[]
        {
            MenuEntry.Do("Simulate this trigger", () => _ = SimulateTriggerAsync(item.Trigger), Glyphs.Play),
        }).Concat(IsTestTrigger(item.Trigger)
            ? new[] { MenuEntry.Explained("Run this test for real", () => _ = SimulateTriggerAsync(item.Trigger, forReal: true), Glyphs.Live,
                "Runs this recipe with this trigger's arguments, for real: chat messages post, OBS and Twitch change, and overlays show it.") }
            : new[] { MenuEntry.Do("Simulate everything on this trigger", () => _ = SimulateEveryoneAsync(item.Trigger), Glyphs.Play) }
        ).Concat(new[]
        {
            MenuEntry.Separator,
            MenuEntry.Keyed("Edit...", () => EditTrigger(item), Glyphs.Edit, true, Shortcuts.Keys(EditKey.Open)),
            MenuEntry.Check("Enabled", item.Enabled, () => ChangeSelected(_ => item.Trigger.Enabled = !item.Trigger.Enabled)),
            MenuEntry.Separator,
        }).Concat(Edits.Lines(EditsFor("triggers")!, item, _ui))
          .Concat(HelpFor(Catalog.TriggerFor(item.Trigger)) is { } help ? [MenuEntry.Separator, help] : []).ToList();
    }

    static bool IsTestTrigger(Trigger t) => t.Kind == TriggerKind.Event && string.Equals(t.Type, Simulation.TestType, StringComparison.OrdinalIgnoreCase);

    /// <summary>Right-click on empty space in the Triggers list.</summary>
    public IReadOnlyList<MenuEntry> TriggerListMenu() => Selected is null ? Array.Empty<MenuEntry>() : new[]
    {
        MenuEntry.Sub("Add", Glyphs.Add, TriggerAddMenu(AddTrigger)),
    }.Concat(Edits.ListLines(EditsFor("triggers")!, _ui)).Concat(new[]
    {
        MenuEntry.Separator,
        MenuEntry.Do("Delete all", () => ConfirmThen("Delete all triggers", "Remove every trigger from this recipe? It will only run from Simulate or another recipe.", () => ChangeSelected(r => r.Triggers.Clear())), Glyphs.Delete, Selected.Recipe.Triggers.Count > 0),
    }).ToList();

    internal IReadOnlyList<MenuEntry> StepMenu(StepItem item)
    {
        if (item.IsPlaceholder)
            return new[] { MenuEntry.Sub("Add", Glyphs.Add, StepAddMenu(info => AddStep(info, item.Parent, 0))) }.Concat(Edits.ListLines(EditsFor("steps")!, _ui).Take(1)).ToList();
        if (item.IsBranch)
            return new[]
            {
                MenuEntry.Sub("Add", Glyphs.Add, StepAddMenu(info => AddStep(info, item.Parent, item.Parent.Count))),
            }.Concat(Edits.Lines(EditsFor("steps")!, item, _ui).Where(l => l.Header == "Paste")).Concat(new[]
            {
                MenuEntry.Separator,
                MenuEntry.Do(item.IsCollapsed ? "Expand" : "Collapse", () => ToggleStep(item)),
            }).ToList();

        var step = item.Step!;
        var list = new List<MenuEntry>
        {
            MenuEntry.Keyed(ShownVariant is { } v ? $"Edit for {v.Name}..." : "Edit...", () => EditStep(item), Glyphs.Edit, true, Shortcuts.Keys(EditKey.Open)),
            MenuEntry.Check("Enabled", step.Enabled, () => ChangeSelected(_ => step.Enabled = !step.Enabled)),
        };
        if (ShownVariant is { } variant && item.IsChangedHere)
            list.Add(MenuEntry.Do("Back to Base", () => BackToBase(item), EditGlyphs.Undo));
        // A Play sound step with its own file or folder can become one of your sounds on Voice > Sounds.
        if (PlaySound.CanBecomeSound(step)) list.Add(MenuEntry.Do(SoundFromStep.MenuText, () => MakeSound(step), Glyphs.Sound));
        // A group can pick one of its steps at random; a step in a random group or recipe gets a weight.
        if (step.Kind == "group")
        {
            list.Add(MenuEntry.Do("Rename...", () => RenameGroup(step), Glyphs.Edit));
            list.Add(MenuEntry.Check("Random", GroupStep.IsRandom(step), () => ChangeSelected(_ =>
            {
                if (GroupStep.IsRandom(step)) step.Args.Remove(GroupStep.RandomArg); else step.Args[GroupStep.RandomArg] = "true";
            })));
        }
        if (Selected is { } open && InRandomList(open.Recipe, item.Parent))
            list.Add(MenuEntry.Do($"Weight ({step.Weight})...", () => AskWeight(step)));
        list.AddRange(new[]
        {
            MenuEntry.Separator,
            MenuEntry.Sub("Add after", Glyphs.Add, StepAddMenu(info => AddStep(info, item.Parent, item.Parent.IndexOf(step) + 1))),
        });
        var kids = Catalog.Step(step.Kind)?.Children;
        if (kids == StepChildren.ThenElse)
        {
            list.Add(MenuEntry.Sub("Add to True result", null, StepAddMenu(info => AddStep(info, step.Then ??= new(), (step.Then ??= new()).Count))));
            list.Add(MenuEntry.Sub("Add to False result", null, StepAddMenu(info => AddStep(info, step.Else ??= new(), (step.Else ??= new()).Count))));
        }
        else if (kids == StepChildren.Inside)
            list.Add(MenuEntry.Sub("Add inside", null, StepAddMenu(info => AddStep(info, step.Steps ??= new(), (step.Steps ??= new()).Count))));
        if (item.CanFold) list.Add(MenuEntry.Do(item.IsCollapsed ? "Expand" : "Collapse", () => ToggleStep(item)));
        list.Add(MenuEntry.Sub("Group", Glyphs.Group, GroupMenu(item).ToArray()));
        var at = item.Parent.IndexOf(step);
        list.AddRange(new[]
        {
            MenuEntry.Separator,
            MenuEntry.Do("Move up", () => ChangeSelected(_ => Move(item.Parent, step, -1)), "", at > 0),
            MenuEntry.Do("Move down", () => ChangeSelected(_ => Move(item.Parent, step, +1)), "", at < item.Parent.Count - 1),
            MenuEntry.Separator,
        });
        list.AddRange(Edits.Lines(EditsFor("steps")!, item, _ui));
        if (HelpFor(Catalog.Step(step.Kind)) is { } help) list.AddRange([MenuEntry.Separator, help]);
        return list;
    }

    /// <summary>Right-click > Open in Help on a trigger or a step: its article on the Help page.</summary>
    MenuEntry? HelpFor(object? info) => (OpenHelp, info) switch
    {
        ({ } open, TriggerInfo t) => MenuEntry.Do("Open in Help", () => open(HelpLibrary.TriggerId(t)), Glyphs.Help),
        ({ } open, StepInfo s) => MenuEntry.Do("Open in Help", () => open(HelpLibrary.StepId(s)), Glyphs.Help),
        _ => null,
    };

    /// <summary>Right-click > Group on a step: put it in a group, move it into the group next to it, take it out, or undo a group.</summary>
    IEnumerable<MenuEntry> GroupMenu(StepItem item)
    {
        var step = item.Step!;
        var parent = item.Parent;
        var at = parent.IndexOf(step);
        yield return MenuEntry.Do("Put in a new group", () => ChangeSelected(_ => StepGroups.Wrap(parent, step)), Glyphs.Add);
        if (at > 0 && parent[at - 1] is { Kind: "group" } above)
            yield return MenuEntry.Do($"Move into {GroupWord(above)} above", () => ChangeSelected(_ => StepGroups.MoveInto(parent, step, above, atEnd: true)));
        if (at < parent.Count - 1 && parent[at + 1] is { Kind: "group" } below)
            yield return MenuEntry.Do($"Move into {GroupWord(below)} below", () => ChangeSelected(_ => StepGroups.MoveInto(parent, step, below, atEnd: false)));
        if (Selected is { } open && StepGroups.Holder(Root(open.Recipe), parent) is { } holder)
            yield return MenuEntry.Do($"Take out of {GroupWord(holder.Group)}", () => ChangeSelected(r => StepGroups.TakeOut(Root(r), step)));
        if (step.Kind == "group")
            yield return MenuEntry.Do("Ungroup", () => ChangeSelected(_ => StepGroups.Ungroup(parent, step)), "", true);
    }

    static string GroupWord(Step group) => GroupStep.NameOf(group) is { } n ? n : "the group";

    /// <summary>The name a step shows on its line: a group's own name, or the step's title.</summary>
    internal static string StepTitle(Step step) => GroupStep.NameOf(step) ?? Catalog.Step(step.Kind)?.Title ?? step.Kind;

    void RenameGroup(Step group)
    {
        var ask = new PromptDialog("Rename group", "A short name for these steps, like Sounds. Empty shows Group.", GroupStep.NameOf(group) ?? "", "Save");
        _ui.ShowDialog(ask);
        if (!ask.Accepted) return;
        ChangeSelected(_ =>
        {
            if (ask.Text.Trim() is { Length: > 0 } name) group.Args[GroupStep.NameArg] = name; else group.Args.Remove(GroupStep.NameArg);
        });
    }

    /// <summary>Folds or opens a group and saves that, without an Undo line: a fold changes nothing about the run.</summary>
    void FoldGroup(Step group, bool fold)
    {
        group.Collapsed = fold;
        if (Selected is not { } row) { RefreshSteps(); return; }
        try { _s.Host.Store.Save(row.Recipe); }
        catch (Exception ex) { LastResult = $"Could not save the fold for {row.Name}: {ex.Message}"; }
        RefreshSteps();
    }

    /// <summary>True when this list runs one step at random: the recipe's own steps with Random on, or a group with Random on.</summary>
    internal static bool InRandomList(Recipe recipe, List<Step> parent)
    {
        if (recipe.Random && (ReferenceEquals(parent, recipe.Steps) || (recipe.States?.Any(s => ReferenceEquals(s.Steps, parent)) ?? false))) return true;
        var roots = new[] { recipe.Steps }.Concat(recipe.States?.Select(s => s.Steps) ?? Enumerable.Empty<List<Step>>());
        return roots.Select(Owner).FirstOrDefault(g => g is not null) is { } group && GroupStep.IsRandom(group);

        Step? Owner(List<Step>? steps)
        {
            foreach (var s in steps ?? new List<Step>())
            {
                if (ReferenceEquals(s.Steps, parent)) return s;
                if ((Owner(s.Steps) ?? Owner(s.Then) ?? Owner(s.Else)) is { } found) return found;
            }
            return null;
        }
    }

    /// <summary>The Variables panel for a window about the open recipe.</summary>
    VariablesPanel Panel() => new(_s.Host, Selected?.Recipe, _ui);

    void AskWeight(Step step)
    {
        static bool Read(string text, out int w) => int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out w) && w >= 1;
        var ask = new PromptDialog("Weight", "How likely this step is picked. Weight 2 is twice as likely as weight 1.", step.Weight.ToString(CultureInfo.InvariantCulture), "Save",
            t => Read(t, out _) ? null : "Use a whole number from 1 up.");
        _ui.ShowDialog(ask);
        if (ask.Accepted && Read(ask.Text, out var weight)) ChangeSelected(_ => step.Weight = weight);
    }

    /// <summary>Right-click on empty space in the Steps list.</summary>
    public IReadOnlyList<MenuEntry> StepListMenu() => Selected is null ? Array.Empty<MenuEntry>() : new[]
    {
        MenuEntry.Sub("Add", Glyphs.Add, StepAddMenu(info => AddStep(info, Root(Selected.Recipe), Root(Selected.Recipe).Count))),
    }.Concat(Edits.ListLines(EditsFor("steps")!, _ui)).Concat(new[]
    {
        MenuEntry.Separator,
        MenuEntry.Do("Turn all on", () => ChangeSelected(r => Walk(Root(r), s => s.Enabled = true))),
        MenuEntry.Do("Turn all off", () => ChangeSelected(r => Walk(Root(r), s => s.Enabled = false))),
    }).ToList();

    // ------------------------------------------------------------------ actions

    EditorChoices Choices() => new(
        _all.Select(r => r.Id).ToList(),
        _s.Host.Points.Currencies.Select(c => c.Id).ToList(),
        _s.Host.Timers.All().Select(t => t.Id).ToList(),
        _s.Host.Groups.All.Select(g => g.Name).ToList(),
        _s.Host.Subathon.Subathons.Select(t => t.Id).ToList(),
        _s.Host.Replies.Settings.Personalities.Select(p => p.Name).ToList(),
        _s.Host.Discord.All.Select(h => h.Name).ToList(),
        RewardChoices(),
        _s.Host.Speech.VoiceNames(),
        new[] { Cuetra.Core.Voice.SpeechFrom.StreamOutput, Cuetra.Core.Voice.SpeechFrom.PreviewOutput }
            .Concat(DevicesOrNone()).ToList(),
        _s.Host.Voices.All.Select(v => v.Name).ToList(),
        _s.Host.Voices.Sounds.Select(s => s.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList(),
        _s.Host.Modes.Names,
        _s.Host.Rewards.ScenesInUse(),
        _s.Host.Rewards.TagsInUse(),
        GoalChoices(),
        RecipeNameChoices(),
        _s.Host.Runtime.Recipes.Select(r => r.Group?.Trim() ?? "").Where(g => g.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(g => g, StringComparer.OrdinalIgnoreCase).ToList());

    /// <summary>Recipes by name, saved by id. Two recipes with one name also show their id, so each can be picked.</summary>
    IReadOnlyList<KeyValuePair<string, string>> RecipeNameChoices()
    {
        var recipes = _s.Host.Runtime.Recipes;
        return recipes.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Select(r => KeyValuePair.Create(r.Id, string.IsNullOrWhiteSpace(r.Name) ? r.Id
                : recipes.Count(o => string.Equals(o.Name, r.Name, StringComparison.OrdinalIgnoreCase)) > 1 ? $"{r.Name} ({r.Id})" : r.Name.Trim()))
            .ToList();
    }

    /// <summary>The names a text setting can pick from: what the show has, plus what other steps already use.</summary>
    IReadOnlyList<string> NamesFor(NameList list)
    {
        var h = _s.Host;
        var all = h.Runtime.Recipes;
        var commands = all.SelectMany(r => r.Triggers).Where(t => t.Kind == TriggerKind.Command).ToList();
        IEnumerable<string?> made;
        try
        {
            made = list switch
            {
                NameList.RecipeGroup => all.Select(r => r.Group),
                NameList.CommandGroup => commands.Select(t => t.Group),
                NameList.Command => commands.Select(t => t.Command),
                NameList.Queue => h.Runtime.QueueDefinitions.Select(q => q.Name).Concat(all.Select(r => r.Queue)),
                NameList.Global => h.Variables.Globals.Select(g => g.Name),
                NameList.ViewerVariable => h.Variables.ViewerVariables.Select(v => v.Name),
                NameList.CustomEvent => all.SelectMany(r => r.Triggers).Where(t => t.Kind == TriggerKind.Event && string.Equals(t.Type, Cuetra.Core.Recipes.Steps.CustomEventStep.Type, StringComparison.OrdinalIgnoreCase)).Select(t => t.EventName).Where(n => n != "*"),
                NameList.Giveaway => h.Tools.Giveaways.Select(g => g.Name),
                NameList.RequestList => h.Tools.Lists.Select(l => l.Name),
                NameList.Vote => h.Kit.OpenVotes().Select(v => v.Name),
                NameList.CreditsSection => Cuetra.Core.Tools.CreditsService.BuiltIn.Select(b => b.Title).Concat(h.Credits.Sections().Select(s => s.Title)),
                NameList.Reward => h.Rewards.Rewards.Select(r => r.Name),
                NameList.RewardGroup => h.Rewards.Rewards.Select(r => r.Group),
                NameList.FileWatcher => h.Files.Watchers.Select(w => w.Name),
                NameList.FileTail => h.Files.Tails.Select(t => t.Name),
                NameList.ProcessWatcher => h.Processes.Processes.Select(p => p.Name),
                NameList.SocketClient => h.Sockets.Clients.Select(c => c.Name),
                NameList.SocketServer => h.Sockets.Servers.Select(s => s.Name),
                NameList.MidiOutput => h.Midi.OutputSetups.Select(d => d.Name),
                NameList.VoiceCommand => h.VoiceControl.Settings.Commands.Select(c => c.Name),
                NameList.Voice => h.Speech.VoiceNames(),
                NameList.IncomingWebhook => h.Webhooks.All.Select(w => w.Name),
                NameList.PngExpression => h.PngTuber.Avatar.Expressions.Select(e => e.Name),
                NameList.PngPart => h.PngTuber.Avatar.AllParts().Select(x => x.Part.Name),
                NameList.PngMove => h.PngTuber.Avatar.Moves.Select(m => m.Name),
                NameList.PngAvatar => h.PngTubers.All.Select(a => a.Avatar.Name),
                NameList.Widget => h.Widgets.All.Select(w => w.Name),
                NameList.LumiaCommand => h.LightsAndApps.LumiaCommands,
                NameList.LumiaLight => h.LightsAndApps.LumiaLights.Select(l => l.Label).ToList(),
                NameList.VTubeHotkey => h.VTubeStudio.Hotkeys,
                NameList.VTubeExpression => h.VTubeStudio.Expressions,
                NameList.VTubeModel => h.VTubeStudio.Models,
                NameList.WindowProgram => h.Window.Seen().Concat(h.Processes.Processes.Select(p => p.Name)),
                NameList.Scene => _s.Obs.Links.SelectMany(l => l.Scenes).Concat(_s.Streamlabs.Links.SelectMany(l => l.Scenes)).Concat(_s.Meld.Links.SelectMany(l => l.Scenes)),
                NameList.AudioInput => _s.Obs.Links.SelectMany(l => l.Audio.Select(a => a.Name)).Concat(h.AudioLevels.Inputs()),
                _ => [],
            };
        }
        catch (InvalidOperationException) { made = []; }
        return NameLists.Tidy(made.Concat(NameLists.UsedIn(all, list)));
    }

    IReadOnlyList<KeyValuePair<string, string>> GoalChoices()
    {
        var goals = _s.Host.Goals.All();
        return goals.Select(g => KeyValuePair.Create(g.Id, goals.Count(o => o.Name.Equals(g.Name, StringComparison.OrdinalIgnoreCase)) > 1 ? $"{g.Name} ({g.Id})" : g.Name)).ToList();
    }

    IReadOnlyList<string> DevicesOrNone()
    {
        try { return _s.Host.Speech.Output?.Devices() ?? Array.Empty<string>(); }
        catch (InvalidOperationException) { return Array.Empty<string>(); }
    }

    /// <summary>The step editor as Edit opens it, with every list filled in. For checks and audits.</summary>
    public StepEditorDialog EditorFor(Step step) => NewStepEditor(Catalog.Step(step.Kind), step, isNew: false, showWeight: false);

    /// <summary>The trigger editor as Add opens it for a new trigger of this kind, with every list filled in. For audits.</summary>
    public TriggerEditorDialog TriggerEditorFor(TriggerInfo info) => TriggerDialog(info.Create(), info, isNew: true);

    /// <summary>The trigger window with every list filled in, the mod's logo for a mod's trigger, and copying for its variables.</summary>
    TriggerEditorDialog TriggerDialog(Trigger trigger, TriggerInfo? info, bool isNew, Action<bool>? reset = null) => new(trigger, info, Choices(), isNew)
    {
        Variables = Panel(),
        Names = NamesFor,
        Reset = reset,
        CopyText = text => { _ui.CopyText(text); LastResult = $"Copied {text}."; },
        ModBadge = info is { Via: "mod" } ? ModBadgeFor(info.Group) : null,
        MadeCommands = trigger.Kind == TriggerKind.Command ? MadeCommands() : [],
        EditCommandOf = c => { if (c.RecipeId is { } id && c.Command is { } t) OpenCommandEditor?.Invoke(id, t); },
        KeepCommandId = KeepCommandId,
        MakeSharedEditor = c => c.Command is { } shared ? TriggerDialog(shared, Catalog.TriggerFor(shared), isNew: false) is var d ? Nest(d) : null : null,
        SaveSharedCommand = SaveSharedCommand,
    };

    static TriggerEditorDialog Nest(TriggerEditorDialog d) { d.Nested = true; return d; }

    /// <summary>
    /// Saves a shared command's new words and rules in the recipe that made it, keeping its id so every
    /// recipe that shares it still finds it. Returns a problem to show, or null.
    /// </summary>
    string? SaveSharedCommand(CommandChoice c, Trigger updated)
    {
        if (c.RecipeId is not { } recipeId || c.Command is not { } command || c.Id is not { } id) return "That command is not there any more.";
        try
        {
            var recipe = _s.Host.Store.LoadAll().Recipes.FirstOrDefault(r => r.Id == recipeId)
                ?? throw new InvalidOperationException($"its recipe {c.Detail} is not there any more.");
            var at = recipe.Triggers.FindIndex(x => x.Kind == TriggerKind.Command && !x.SharesCommand
                && (x.Options?.Id == id || string.Equals(x.Command, command.Command, StringComparison.Ordinal)));
            if (at < 0) throw new InvalidOperationException($"{c.Label} is no longer in {c.Detail}.");
            updated.Options ??= new CommandOptions();
            updated.Options.Id = id;
            recipe.Triggers[at] = updated;
            var issues = _s.Host.Store.Validate(recipe);
            if (issues.Count > 0) throw new InvalidOperationException(string.Join(" ", issues));
            _s.Host.Store.Save(recipe);
            _s.Host.Activity.Info("recipes", $"Changed {updated.Command} in {recipe.Name}, for every recipe that shares it.");
            return null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            _s.Host.Activity.Error("ui", $"Could not save {c.Label}: {ex.Message}");
            return $"Could not save {c.Label}: {ex.Message}";
        }
    }

    /// <summary>Opens the Commands page's editor for one command. Set by the shell.</summary>
    internal Action<string, Trigger>? OpenCommandEditor { get; set; }

    /// <summary>Commands made in other recipes, to share in this one: by their words, with the recipe that made them.</summary>
    IReadOnlyList<CommandChoice> MadeCommands() => _s.Host.Runtime.Recipes
        .Where(r => r.Id != Selected?.Id)
        .SelectMany(r => r.Triggers.Where(t => t.Kind == TriggerKind.Command && !t.SharesCommand && !string.IsNullOrWhiteSpace(t.Command))
            .Select(t => new CommandChoice(t.Options?.Id is { Length: > 0 } id ? id : Guid.NewGuid().ToString("N"), t.Command!, r.Name, r.Id, t)))
        .OrderBy(c => c.Label, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// Writes the shared command's id into its own recipe, so the link survives a restart (older commands
    /// have none saved). Returns a problem to show, or null.
    /// </summary>
    string? KeepCommandId(CommandChoice c)
    {
        if (c.RecipeId is not { } recipeId || c.Command is not { } command || c.Id is not { } id) return "That command is not there any more.";
        try
        {
            var recipe = _s.Host.Store.LoadAll().Recipes.FirstOrDefault(r => r.Id == recipeId)
                ?? throw new InvalidOperationException($"its recipe {c.Detail} is not there any more.");
            var t = recipe.Triggers.FirstOrDefault(x => x.Kind == TriggerKind.Command && string.Equals(x.Command, command.Command, StringComparison.Ordinal))
                ?? throw new InvalidOperationException($"{c.Label} is no longer in {c.Detail}.");
            t.Options ??= new CommandOptions();
            t.Options.Id = id;
            _s.Host.Store.Save(recipe);
            return null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            _s.Host.Activity.Error("ui", $"Could not share {c.Label}: {ex.Message}");
            return $"Could not share {c.Label}: {ex.Message}";
        }
    }

    DialogBadge? ModBadgeFor(string? modName)
    {
        var mod = _s.Host.Mods.Mods.FirstOrDefault(m => m.Manifest is { } man && string.Equals(man.Name, modName, StringComparison.OrdinalIgnoreCase));
        return mod?.Manifest?.Icon is { } icon ? new DialogBadge(Glyphs.Puzzle, null, new IconImage("mod:" + mod.Id, null, icon.Shapes), icon.Color, icon.Tile) : null;
    }

    StepEditorDialog NewStepEditor(StepInfo? info, Step step, bool isNew, bool showWeight, string? variant = null)
    {
        var dialog = new StepEditorDialog(info, step, Choices(), _s.Host.Steps, isNew, _ui, EditSound, MakeSoundFrom, PreviewSound, _s.Host.Voices,
            _s.Host.FilterPresets, (sound, ct) => _s.Host.Speech.PreviewSoundAsync(sound, ct))
        {
            VariantName = variant,
            ShowWeight = showWeight,
            Variables = Panel(),
            Header = _s.Host.Header,
            Icons = _s.Host.Icons,
            Iconify = _s.Host.Iconify,
            CopyText = text => { _ui.CopyText(text); LastResult = $"Copied {text}."; },
            ModBadge = info is { Category: Core.Mods.ModHost.Area } ? ModBadgeFor(info.Group) : null,
        };
        new ObsPickers(_s, _ui).Bind(dialog, step.Kind);
        new StatePickers(id => _s.Host.Runtime.Find(id)).Bind(dialog, step.Kind);
        new NamePickers(NamesFor).Bind(dialog, step.Kind);
        return dialog;
    }

    Task PreviewSound(VoiceSound sound) => _s.Host.Speech.PreviewSoundAsync(sound);

    /// <summary>Rewards a trigger can pick: Cuetra's by id, then the ones made on Twitch by title.</summary>
    internal List<KeyValuePair<string, string>> RewardChoices() =>
        _s.Host.Rewards.Rewards.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).Select(r => KeyValuePair.Create(r.Id, r.Name))
            .Concat(_s.Host.Rewards.TwitchOwn.Select(t => KeyValuePair.Create(t.Title, t.Title + " (made on Twitch)"))).ToList();

    void AddStep(StepInfo info, List<Step> into, int index)
    {
        if (Selected is null) return;
        var step = new Step { Kind = info.Kind };
        foreach (var a in info.Args.Where(a => a.Default is not null)) step.Args[a.Name] = a.Default!;
        if (info.Children == StepChildren.ThenElse) { step.Then = new(); step.Else = new(); }
        if (info.Children == StepChildren.Inside) step.Steps = new();

        // Steps with nothing to fill in go straight in; the rest open their editor first.
        if (Cuetra.Core.Recipes.Scripting.CodeSteps.UsesCodeEditor(info.Kind))
        {
            if (OpenCodeEditor(info, step, into, index, isNew: true))
            {
                Recent.Used(info.Kind);
                LastResult = $"Added {info.Title}.";
            }
            return;
        }
        // A group goes straight in too: its only setting, Random, is a right-click away.
        if (info.Args.Count > 0 && info.Kind != "group")
        {
            var dialog = NewStepEditor(info, step, isNew: true, Selected is { } r && InRandomList(r.Recipe, into));
            _ui.ShowDialog(dialog);
            if (!dialog.Accepted) return;
            step = dialog.Result!;
        }
        ChangeSelected(_ => into.Insert(Math.Clamp(index, 0, into.Count), step));
        Recent.Used(info.Kind);
        LastResult = $"Added {info.Title}.";
    }

    /// <summary>Right-click, Make it a sound: saves the sound and points the step at it.</summary>
    void MakeSound(Step step)
    {
        var copy = new Step { Kind = step.Kind, Args = new(step.Args, StringComparer.OrdinalIgnoreCase) };
        try
        {
            if (SoundFromStep.Make(_s.Host, _ui, copy) is not { } name) return;
            ChangeSelected(_ => { step.Kind = copy.Kind; step.Args = copy.Args; });
            LastResult = $"Made the sound {name}. It is on Voice > Sounds, and this step plays it now.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException) { LastResult = "Could not make the sound: " + ex.Message; }
    }

    /// <summary>The step editor's "Make it a sound": saves the sound from the editor's settings. Returns its name.</summary>
    string? MakeSoundFrom(Step step)
    {
        try { return SoundFromStep.Make(_s.Host, _ui, step); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException) { LastResult = "Could not make the sound: " + ex.Message; return null; }
    }

    /// <summary>"Edit airhorn" under a sound in a step: the same editor as Voice > Sounds.</summary>
    void EditSound(string name)
    {
        if (_s.Host.Voices.FindSound(name) is { } sound) _ui.ShowDialog(new SoundEditorDialog(_s.Host, sound, _ui));
    }

    internal void EditStep(StepItem item)
    {
        if (item.Step is not { } step || Selected is null) return;
        if (ShownVariant is not null) { EditStepForVariant(item); return; }
        if (Cuetra.Core.Recipes.Scripting.CodeSteps.UsesCodeEditor(step.Kind) && Catalog.Step(step.Kind) is { } codeInfo)
        {
            OpenCodeEditor(codeInfo, step, item.Parent, item.Parent.IndexOf(step), isNew: false);
            return;
        }
        var dialog = NewStepEditor(Catalog.Step(step.Kind), step, isNew: false, InRandomList(Selected.Recipe, item.Parent));
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        if (item.IsFailed) _s.Host.Runtime.ClearFailure(Selected.Id);
        ChangeSelected(_ =>
        {
            var at = item.Parent.IndexOf(step);
            if (at >= 0) item.Parent[at] = dialog.Result!;
        });
    }

    /// <summary>Lets tests check code without Python on the machine.</summary>
    internal Func<string, CancellationToken, Task<Cuetra.Core.Recipes.Scripting.CodeProblem?>>? CodeChecker { get; set; }

    /// <summary>
    /// Opens the code editor. Its Save puts the step in the recipe at once and keeps the editor open,
    /// like Streamer.bot; saving reloads the recipe, so the step is found again by its place in it.
    /// Returns true when the step was saved at least once.
    /// </summary>
    bool OpenCodeEditor(StepInfo info, Step step, List<Step> into, int index, bool isNew)
    {
        var recipe = Selected!.Recipe;
        var recipeId = recipe.Id;
        var state = _stateTab;
        var path = PathTo(Root(recipe, state), into);
        var at = isNew ? Math.Clamp(index, 0, into.Count) : index;
        var placed = !isNew;
        var saved = false;
        var wasFailed = !isNew && IsFailedStep(step);

        bool Put(Step s)
        {
            if (Items.FirstOrDefault(r => r.Id == recipeId) is not { } row || path is null) return false;
            var ok = false;
            Change(row, r =>
            {
                if (Resolve(Root(r, state), path) is not { } list) return;
                if (placed)
                {
                    if (at < 0 || at >= list.Count) return;
                    list[at] = s;
                }
                else
                {
                    at = Math.Clamp(at, 0, list.Count);
                    list.Insert(at, s);
                    placed = true;
                }
                ok = true;
            });
            if (!ok) LastResult = "Could not save the code step: the recipe changed while the editor was open. Copy your code, close the editor and open the step again.";
            saved |= ok;
            if (ok && wasFailed) _s.Host.Runtime.ClearFailure(recipeId);
            return ok;
        }

        var dialog = new CodeEditorDialog(info, step, recipe, _s.Host.Steps, _s.Host.Runtime, _s.Host.Paths.Root, isNew, CodeChecker)
        {
            SaveNow = Put,
            FileFor = s => _s.Host.Store.Scripts?.PathOf(s.Arg("file")) is { } p && File.Exists(p) ? p : null,
            OpenCodeFile = _ui.OpenCodeFile,
        };
        _ui.ShowDialog(dialog);
        if (dialog.Accepted) Put(dialog.Result!);
        return saved;
    }

    /// <summary>Where a step list sits in a recipe: the steps and branches to follow from the top.</summary>
    static List<(int Index, string Slot)>? PathTo(List<Step> root, List<Step> target)
    {
        if (ReferenceEquals(root, target)) return new();
        for (var i = 0; i < root.Count; i++)
            foreach (var (slot, list) in new[] { ("then", root[i].Then), ("else", root[i].Else), ("steps", root[i].Steps) })
                if (list is not null && PathTo(list, target) is { } found)
                {
                    found.Insert(0, (i, slot));
                    return found;
                }
        return null;
    }

    static List<Step>? Resolve(List<Step> root, List<(int Index, string Slot)> path)
    {
        List<Step>? list = root;
        foreach (var (i, slot) in path)
        {
            if (list is null || i >= list.Count) return null;
            list = slot switch { "then" => list[i].Then, "else" => list[i].Else, _ => list[i].Steps };
        }
        return list;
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
            var dialog = TriggerDialog(trigger, info, isNew: true);
            _ui.ShowDialog(dialog);
            if (!dialog.Accepted) return;
            trigger = dialog.Result!;
        }
        var added = MomentaryPair(info, trigger).ToList();
        ChangeSelected(r => r.Triggers.AddRange(added));
        LastResult = added.Count > 1
            ? $"Added {info.Title}, set to turn it on, and {Catalog.TriggerFor(added[1])?.Title ?? "its end"}, set to turn it off."
            : $"Added a {info.Title} trigger.";
    }

    internal void EditTrigger(TriggerItem item)
    {
        if (Selected is null) return;
        var key = RecipeRuntime.CounterKey(Selected.Id, item.Trigger);
        var dialog = TriggerDialog(item.Trigger, Catalog.TriggerFor(item.Trigger), isNew: false,
            users => _s.Host.Runtime.Counters.Update(key + (users ? ":users" : ":total"), null, false));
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

    Task SimulateSelectedAsync() => SimulateSelectedAsync(forReal: false);

    /// <summary>The arrow beside Simulate: the same run, for real.</summary>
    public IReadOnlyList<MenuEntry> SimulateMenu() => new[]
    {
        MenuEntry.Explained("Run for real", () => _ = RunForReal.ExecuteAsync(), Glyphs.Live,
            "Runs this recipe with a made-up event, for real: chat messages post, pins pin, OBS and Twitch change, and a switch really flips."),
    };

    /// <summary>Simulate's run, for real: what the arrow beside Simulate does.</summary>
    public AsyncCommand RunForReal => _runForReal ??= new AsyncCommand(() => SimulateSelectedAsync(forReal: true), ex => _ui.Post(() => LastResult = ex.Message));
    AsyncCommand? _runForReal;

    async Task SimulateSelectedAsync(bool forReal)
    {
        if (Selected is not { } row) return;
        if (NextScenario() is { } scenario)
        {
            SelectedScenario = scenario;
            await RunScenarioAsync(row, scenario, forReal);
        }
        else if (SimulateTriggerFor(row.Recipe) is { } first)
            await SimulateTriggerAsync(first, forReal);
        else
            await RunScenarioAsync(row, new SimScenario { Name = "Quick run" }, forReal);
    }

    internal async Task RunScenarioAsync(RecipeRow row, SimScenario scenario, bool forReal = false)
    {
        LastResult = forReal ? $"Running {row.Name} for real ({scenario.Name})..." : $"Simulating {row.Name} ({scenario.Name})...";
        var result = await _s.Host.Runtime.SimulateAsync(row.Id, scenario, forReal);
        LastResult = Describe(row.Name, scenario.Name, result, forReal) + (forReal ? "" : PracticeNote(row.Recipe));
    }

    /// <summary>
    /// The trigger Simulate fires. A switch, hold or other on/off recipe with a Turn on and a Turn off
    /// trigger gets the one that moves it from where it is in practice, so Simulate plays On, then Off.
    /// </summary>
    internal Trigger? SimulateTriggerFor(Recipe recipe)
    {
        var on = recipe.Triggers.Where(t => t.Enabled).ToList();
        if (on.Count == 0) return null;
        if (!RecipeStates.IsOnOff(recipe.Type) || recipe.States is not { Count: >= 2 }) return on[0];
        var now = _s.Host.Runtime.PracticeIndex(recipe);
        return on.FirstOrDefault(t => Moves(t)) ?? on[0];
        bool Moves(Trigger t)
        {
            try { return RecipeStates.Target(recipe, now, string.IsNullOrWhiteSpace(t.Does) ? null : t.Does) != now; }
            catch (Exception) { return false; }
        }
    }

    /// <summary>After a simulated run of a recipe with states: where it is now in practice, and what the next Simulate plays.</summary>
    string PracticeNote(Recipe recipe)
    {
        if (!RecipeStates.HasStates(recipe) || recipe.States is not { Count: >= 2 } s || !RecipeStates.IsOnOff(recipe.Type) && recipe.Type is not (RecipeType.Cycle or RecipeType.Stages)) return "";
        var i = _s.Host.Runtime.PracticeIndex(recipe);
        if (i < 0 || i >= s.Count) return "";
        return RecipeStates.IsOnOff(recipe.Type)
            ? $" In practice it is now {s[i].Name.ToLowerInvariant()}: Simulate again for {s[i == 0 ? 1 : 0].Name.ToLowerInvariant()}."
            : $" In practice it is now at {s[i].Name}.";
    }

    async Task SimulateTriggerAsync(Trigger trigger, bool forReal = false)
    {
        if (Selected is not { } row) return;
        var label = Catalog.TriggerFor(trigger)?.Title ?? "trigger";
        var result = await _s.Host.Runtime.SimulateTriggerAsync(row.Id, trigger, forReal);
        LastResult = Describe(row.Name, label, result, forReal) + (forReal ? "" : PracticeNote(row.Recipe));
    }

    async Task SimulateEveryoneAsync(Trigger trigger)
    {
        var label = Catalog.TriggerFor(trigger)?.Title ?? "trigger";
        var runs = await _s.Host.SimulateEveryoneAsync(trigger);
        LastResult = runs.Count == 0
            ? $"Simulated a {label}: no recipe reacted (check that they are turned on)."
            : $"Simulated a {label}: {runs.Count} recipe(s) ran: {string.Join(", ", runs.Select(r => r.RecipeName + (r.State == RunState.Failed ? " (failed)" : "")))}.";
    }

    string Describe(string recipe, string what, RunResult result, bool forReal = false)
    {
        var stats = _s.Host.Runtime.SimulationsAffectStats ? "Points and variables did change." : "Points and variables stayed as they are.";
        if (result.Success && forReal)
            return $"{recipe} ({what}): ran {result.StepsRun} step(s) for real in {result.Duration.TotalMilliseconds:0} ms. Chat, OBS and Twitch got what it did.";
        return result.Success
            ? $"{recipe} ({what}): ran {result.StepsRun} step(s) in {result.Duration.TotalMilliseconds:0} ms. Chat was not sent. {stats}"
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
    internal void ChangeSelected(Action<Recipe> change)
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

    /// <summary>A copy lands next to the original in the node view, not on top of it.</summary>
    static Step Unplaced(Step s) { s.Node = null; return s; }
    static Trigger Unplaced(Trigger t) { t.Node = null; return t; }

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
        _useVariable = CanUseVariable && _value.Contains('%');
        ToggleVariable = new RelayCommand(() => UseVariable = !UseVariable);
    }

    // ---- icon and color settings: shown as what is picked, changed in the same Icon and color window as recipes

    public bool IsColor => Spec.Kind == ArgKind.Color && !_useVariable;
    public bool IsIcon => Spec.Kind == ArgKind.Icon && !_useVariable;
    public bool IsLook => IsColor || IsIcon;
    /// <summary>Draws an icon id. Set by the step editor, which knows your added icons.</summary>
    internal Func<string?, IconImage>? ResolveIcon { get; set; }
    /// <summary>Opens Icon and color. Set by the step editor.</summary>
    public RelayCommand? ChangeLook { get; internal set; }
    public IconImage LookIcon => IsIcon ? ResolveIcon?.Invoke(_value) ?? IconImage.ResolveOrNone(_value, null) : IconImage.None;
    /// <summary>The picked color as #RRGGBB, or null for your accent color.</summary>
    public string? LookColor => IsColor && _value.Trim() is { Length: > 0 } hex ? hex : null;
    public string LookSummary => Spec.Kind == ArgKind.Icon
        ? (LookIcon.IsNone ? "No icon" : LookIcon.Custom?.Name ?? LookIcon.Id)
        : LookColor is null ? "Accent color" : NamedColor.Presets.FirstOrDefault(c => c.Hex.Equals(LookColor, StringComparison.OrdinalIgnoreCase))?.Name ?? LookColor.ToUpperInvariant();
    internal void RefreshLook() { Raise(nameof(LookIcon)); Raise(nameof(LookColor)); Raise(nameof(LookSummary)); }

    bool _useVariable;

    /// <summary>Switches and lists have a {x} button: pressed, the setting is a text box that takes %variables%.</summary>
    public bool CanUseVariable => Spec.Kind is ArgKind.Bool or ArgKind.Choice or ArgKind.Recipe or ArgKind.Currency or ArgKind.Timer or ArgKind.Group or ArgKind.Subathon or ArgKind.Personality or ArgKind.Webhook or ArgKind.Voice or ArgKind.AudioDevice or ArgKind.Sound or ArgKind.RewardMode or ArgKind.RewardScene or ArgKind.RewardTag or ArgKind.Goal or ArgKind.Color or ArgKind.Icon || HasSlider;

    // ---- sliders: numbers with a range, like Pin for (30 seconds to 30 minutes)

    // The slider covers the usual range (Min to SliderTo, or Max); the box beside it takes any
    // allowed value, so a number past the slider's end can still be typed.
    bool HasSlider => Spec.Kind == ArgKind.Number && Spec.Min is not null && (Spec.Max is not null || Spec.SliderTo is not null);
    public bool IsSlider => HasSlider && !_useVariable;
    public double SliderMin => Spec.Min ?? 0;
    public double SliderMax => Spec.SliderTo ?? Spec.Max ?? 100;

    /// <summary>Why the typed number can't be used, like "Use 0 to 100". Null when it is fine.</summary>
    public string? RangeProblem
    {
        get
        {
            if (!HasSlider || _useVariable || _value.Trim().Length == 0) return null;
            var range = Spec.Max is { } max ? $"Use {Spec.Min} to {max}." : $"Use {Spec.Min} or more.";
            if (!double.TryParse(_value.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var n)) return $"\"{_value.Trim()}\" is not a number. {range}";
            return n < Spec.Min || (Spec.Max is { } top && n > top) ? range : null;
        }
    }

    /// <summary>The typed number in words when it is seconds, like "= 5 min". Empty otherwise.</summary>
    public string SliderUnitText => Spec.Unit == "seconds" && RangeProblem is null && _value.Trim().Length > 0 ? "= " + SliderText : "";
    public double SliderStep => Spec.Step;

    public double SliderValue
    {
        get => double.TryParse(_value, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? Math.Clamp(n, SliderMin, SliderMax)
            : double.TryParse(Spec.Default, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : SliderMin;
        set => Value = (Math.Round(value / SliderStep) * SliderStep).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>What the slider is at, in words: "5 min", "1 min 30 s", "45 s".</summary>
    public string SliderText
    {
        get
        {
            var n = double.TryParse(_value, NumberStyles.Number, CultureInfo.InvariantCulture, out var typed) ? (int)typed : (int)SliderValue;
            if (Spec.Unit != "seconds") return n.ToString(CultureInfo.InvariantCulture);
            var (m, s) = (n / 60, n % 60);
            return m == 0 ? $"{s} s" : s == 0 ? $"{m} min" : $"{m} min {s} s";
        }
    }

    // ---- text with a length limit, like 500 characters for a chat message

    public bool HasCounter => Spec.Max is not null && Spec.Kind is ArgKind.Text or ArgKind.LongText;
    public string CounterText => $"{_value.Length} / {Spec.Max}";
    public bool OverLimit => HasCounter && _value.Length > Spec.Max;

    // ---- settings that only make sense while another switch is on (Pin for under Pin it)

    Func<bool>? _shownWhen;
    internal void ShowOnlyWhen(Func<bool> rule) { _shownWhen = rule; Raise(nameof(IsShown)); }
    public bool IsShown => _shownWhen?.Invoke() ?? true;
    internal void Recheck() => Raise(nameof(IsShown));
    public RelayCommand ToggleVariable { get; }

    public bool UseVariable
    {
        get => _useVariable;
        set
        {
            if (!CanUseVariable || !Set(ref _useVariable, value)) return;
            // Back to the switch or list: a variable it cannot show goes back to the default.
            if (!value && _value.Contains('%')) Value = IsBool ? (Spec.Default ?? "false") : Spec.Default ?? "";
            foreach (var n in new[] { nameof(IsBool), nameof(IsChoice), nameof(IsPlain), nameof(IsSlider), nameof(ShowsSwitch), nameof(IsPickList), nameof(PickedChoice), nameof(IsSegmented), nameof(SegmentIndex), nameof(IsColor), nameof(IsIcon), nameof(IsLook), nameof(LookIcon), nameof(LookColor), nameof(LookSummary) }) Raise(n);
        }
    }

    /// <summary>The switch shows on the label line, unless the setting is a variable now.</summary>
    public bool ShowsSwitch => IsBool;
    public string VariableTip => UseVariable ? "Back to the switch or list" : "Use a %variable% instead";

    public ArgSpec Spec { get; }
    public string Label => Spec.Required ? Spec.Label + " *" : Spec.Label;
    public string? Help => Spec.Help;
    public IReadOnlyList<string> Choices { get; private set; }

    /// <summary>Adds a choice the list did not have yet, like a sound made from the editor.</summary>
    internal void AddChoice(string choice)
    {
        if (Choices.Contains(choice, StringComparer.OrdinalIgnoreCase)) return;
        Choices = Choices.Append(choice).ToList();
        Raise(nameof(Choices));
        Raise(nameof(ManyChoices));
        Raise(nameof(SegmentLabels));
    }
    public bool IsBool => Spec.Kind == ArgKind.Bool && !_useVariable;
    public bool IsLong => Spec.Kind == ArgKind.LongText;
    public bool IsChoice => (_offerList || Spec.Kind is ArgKind.Choice or ArgKind.Recipe or ArgKind.Currency or ArgKind.Timer or ArgKind.Group or ArgKind.Subathon or ArgKind.Personality or ArgKind.Webhook or ArgKind.Sound or ArgKind.RewardMode or ArgKind.RewardScene or ArgKind.RewardTag or ArgKind.Goal) && !_useVariable && !Spec.Segmented;
    bool _offerList;
    /// <summary>A name list from OBS or another app: an editable dropdown. Off when the app is not connected, so the box stays a text field.</summary>
    internal void SetOffer(bool offer, IReadOnlyList<string> choices, Func<string?>? liveHelp)
    {
        // The same list again redraws nothing, so a box you are typing in is left alone.
        if (offer == _offerList && choices.SequenceEqual(Choices) && liveHelp is null && LiveHelp is null) return;
        _offerList = offer;
        Choices = choices;
        LiveHelp = liveHelp;
        foreach (var n in new[] { nameof(IsChoice), nameof(IsPlain), nameof(Choices), nameof(ManyChoices), nameof(HelpText), nameof(HelpInline), nameof(HasHelpTip) }) Raise(n);
    }
    IReadOnlyList<KeyValuePair<string, string>>? _names;

    /// <summary>
    /// A list that shows names but saves something else: recipes by name (saved as their id), Switch to
    /// as Turn on (saved as on). Each pair is what is saved, then what is shown. What you type that is no
    /// name on the list is saved as typed.
    /// </summary>
    internal void OfferNames(IReadOnlyList<KeyValuePair<string, string>> names, Func<string?>? liveHelp = null)
    {
        _names = names;
        var shown = Shown(_value);
        if (!string.Equals(shown, _value, StringComparison.Ordinal)) { _value = shown; Raise(nameof(Value)); Raise(nameof(PickedChoice)); }
        var list = names.Select(n => n.Value).ToList();
        if (_value.Trim() is { Length: > 0 } c && !c.Contains('%') && !list.Contains(c, StringComparer.OrdinalIgnoreCase)) list.Add(c);
        SetOffer(true, list, liveHelp);
    }

    string Shown(string stored) => _names is null || stored.Contains('%') ? stored
        : _names.FirstOrDefault(n => n.Key.Equals(stored.Trim(), StringComparison.OrdinalIgnoreCase)) is { Value: { } name } ? name : stored;

    /// <summary>What Save writes: the id or value behind the picked name.</summary>
    public string Stored => _names is null || _value.Contains('%') ? _value.Trim()
        : _names.FirstOrDefault(n => n.Value.Equals(_value.Trim(), StringComparison.OrdinalIgnoreCase)) is { Key: { } key } ? key : _value.Trim();

    /// <summary>Voices and sound devices: a list to pick from, with a search box once it is long.</summary>
    public bool IsPickList => Spec.Kind is ArgKind.Voice or ArgKind.AudioDevice && !_useVariable;
    public bool ManyChoices => Choices.Count > 8;
    /// <summary>The picked item in a pick list. Empty shows the first item (Default voice, Stream output).</summary>
    public string? PickedChoice
    {
        get => _value.Trim().Length == 0 ? Choices.FirstOrDefault() : Choices.FirstOrDefault(c => string.Equals(c, _value.Trim(), StringComparison.OrdinalIgnoreCase)) ?? _value;
        set { if (value is not null) Value = value == Choices.FirstOrDefault() ? "" : value; }
    }
    public bool IsPlain => !IsBool && !IsLong && !IsChoice && !IsSlider && !IsPickList && !IsSegmented && !IsEditor && !IsLook;

    // ---- a Filters section or a folder's list of sounds, with editors of their own

    public bool IsEditor => Spec.Kind is ArgKind.Filters or ArgKind.FolderSounds;
    /// <summary>The Filters section, for a Filters setting.</summary>
    public FiltersEditor? Filters { get; internal set; }
    /// <summary>The sounds in the folder, for Play sound's folder list.</summary>
    public FolderSoundsEditor? FolderList { get; internal set; }

    // ---- short choices as side-by-side buttons (Your sound | A file | A folder)

    public bool IsSegmented => Spec.Segmented && Spec.Kind == ArgKind.Choice && !_useVariable;
    public IReadOnlyList<string> SegmentLabels => Choices.Select(c => c.Length == 0 ? c : char.ToUpperInvariant(c[0]) + c[1..]).ToList();
    public int SegmentIndex
    {
        get
        {
            var at = Choices.ToList().FindIndex(c => string.Equals(c, _value.Trim(), StringComparison.OrdinalIgnoreCase));
            return at >= 0 ? at : _value.Trim().Length == 0 ? Math.Max(0, Choices.ToList().IndexOf(Spec.Default ?? "")) : -1;
        }
        set { if (value >= 0 && value < Choices.Count) Value = Choices[value]; }
    }

    // ---- a Browse button beside a file or folder box, and live help like "12 sounds"

    internal Func<string?>? Picker { get; set; }
    public bool HasBrowse => Spec.Browse is not null && Picker is not null;
    public RelayCommand Browse => _browse ??= new RelayCommand(() => { if (Picker?.Invoke() is { } picked) Value = picked; });
    RelayCommand? _browse;
    internal Func<string?>? LiveHelp { get; set; }
    public string? HelpText => LiveHelp?.Invoke() ?? Help;
    /// <summary>Live help, like "12 sounds", stays under the box; written help sits behind the field's ?.</summary>
    public bool HelpInline => LiveHelp is not null;
    public bool HasHelpTip => !HelpInline && !string.IsNullOrWhiteSpace(HelpText);
    internal void RecheckHelp() { Raise(nameof(HelpText)); Raise(nameof(EditText)); }

    /// <summary>A link under the setting, like "Edit airhorn" under a sound. Hidden when there is nothing to open.</summary>
    internal Func<string?>? EditFor { get; set; }
    internal Action? EditAction { get; set; }
    public string? EditText => EditFor?.Invoke();
    public RelayCommand Edit => _edit ??= new RelayCommand(() => { EditAction?.Invoke(); RecheckHelp(); });
    RelayCommand? _edit;

    public string Value
    {
        get => _value;
        set
        {
            if (!Set(ref _value, value)) return;
            foreach (var n in new[] { nameof(BoolValue), nameof(SliderValue), nameof(SliderText), nameof(SliderUnitText), nameof(RangeProblem), nameof(CounterText), nameof(OverLimit), nameof(PickedChoice), nameof(SegmentIndex), nameof(HelpText), nameof(EditText) }) Raise(n);
            RefreshLook();
        }
    }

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

/// <summary>What the step editor puts in its title bar: the random weight and the On switch.</summary>
public sealed class StepHeader(StepEditorDialog dialog)
{
    public StepEditorDialog Dialog { get; } = dialog;
}

public sealed class StepEditorDialog : DialogViewModel, IRowMenus
{
    readonly StepInfo? _info;
    readonly Step _original;
    readonly EditorChoices _choices;
    readonly StepRegistry _registry;
    readonly bool _isNew;
    bool _enabled;

    public StepEditorDialog(StepInfo? info, Step step, EditorChoices choices, StepRegistry registry, bool isNew, IShellServices? ui = null, Action<string>? editSound = null,
        Func<Step, string?>? makeSound = null, Func<VoiceSound, Task>? previewSound = null, VoiceStore? voices = null,
        AudioFilterPresets? presets = null, Func<VoiceSound, CancellationToken, Task>? previewFile = null)
    {
        step = PlaySound.Upgraded(step);
        _info = info;
        _original = step;
        _registry = registry;
        _isNew = isNew;
        _previewSound = previewSound;
        _voices = voices;
        _ui = ui;
        _enabled = step.Enabled;
        Weight = step.Weight.ToString(CultureInfo.InvariantCulture);
        var specs = info?.Args ?? Array.Empty<ArgSpec>();
        _choices = choices;
        Fields = specs.Select(a => new ArgField(a, (a.Kind == ArgKind.Goal ? choices.GoalName(step.Arg(a.Name)) : step.Arg(a.Name)) ?? (a.Kind == ArgKind.Bool ? a.Default ?? "false" : a.Kind == ArgKind.Choice ? a.Default : null), a.Kind switch
        {
            ArgKind.Choice => a.Choices ?? Array.Empty<string>(),
            ArgKind.Recipe => choices.Recipes,
            ArgKind.Currency => choices.Currencies,
            ArgKind.Timer => choices.Timers,
            ArgKind.Group => choices.Groups ?? Array.Empty<string>(),
            ArgKind.Subathon => choices.Subathons ?? Array.Empty<string>(),
            ArgKind.Personality => choices.Personalities ?? Array.Empty<string>(),
            ArgKind.Webhook => choices.Webhooks ?? Array.Empty<string>(),
            ArgKind.Voice => WithCurrent(choices.Voices ?? new[] { Cuetra.Core.Voice.SpeechQueue.DefaultVoiceName }, step.Arg(a.Name)),
            ArgKind.Sound => WithCurrent(choices.Sounds ?? Array.Empty<string>(), step.Arg(a.Name)),
            ArgKind.Goal => (choices.Goals ?? []).Select(g => g.Value).ToList(),
            ArgKind.RewardMode => WithCurrent(choices.RewardModes ?? Array.Empty<string>(), step.Arg(a.Name)),
            ArgKind.RewardScene => WithCurrent(choices.RewardScenes ?? Array.Empty<string>(), step.Arg(a.Name)),
            ArgKind.RewardTag => WithCurrent(choices.RewardTags ?? Array.Empty<string>(), step.Arg(a.Name)),
            ArgKind.AudioDevice => WithCurrent(choices.Devices ?? new[] { Cuetra.Core.Voice.SpeechFrom.StreamOutput, Cuetra.Core.Voice.SpeechFrom.PreviewOutput }, step.Arg(a.Name)),
            _ => Array.Empty<string>(),
        })).ToList();
        if (choices.RecipeNames is { } recipeNames)
            foreach (var f in Fields.Where(f => f.Spec.Kind == ArgKind.Recipe)) f.OfferNames(recipeNames);
        foreach (var f in Fields.Where(f => f.Spec.Kind is ArgKind.Icon or ArgKind.Color))
        {
            f.ResolveIcon = id => IconImage.ResolveOrNone(id, Icons);
            f.ChangeLook = new RelayCommand(OpenLook);
        }
        foreach (var (k, v) in step.Args.Where(kv => !specs.Any(a => a.Name.Equals(kv.Key, StringComparison.OrdinalIgnoreCase))))
            Others.Add(new ArgRow(k, v));
        // Pin for shows under Pin it, and hides again while Until the stream ends is on.
        // A rule is a switch's name ("pin"), or a choice and the value it must have ("read=line number"),
        // or one of several values ("change=Twitch price|points price"). Hidden when may list several rules
        // split by ; and hides it when any holds. A setting that is hidden itself never holds, so Ends under
        // scroll across hides For (seconds) only while scroll across is picked.
        ArgField? Named(string? rule) => rule is null ? null : Fields.FirstOrDefault(f => f.Spec.Name == rule.Split('=')[0]);
        static bool Holds(ArgField field, string rule) => field.IsShown && (field.UseVariable ||
            (rule.Contains('=') ? rule[(rule.IndexOf('=') + 1)..].Split('|').Any(v => string.Equals(field.Value.Trim() is { Length: > 0 } picked ? picked : field.Spec.Default, v, StringComparison.OrdinalIgnoreCase)) : field.BoolValue));
        foreach (var f in Fields.Where(f => f.Spec.ShownWhen is not null || f.Spec.HiddenWhen is not null))
        {
            var on = Named(f.Spec.ShownWhen);
            var onRule = f.Spec.ShownWhen;
            var offs = (f.Spec.HiddenWhen ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(r => (Field: Named(r), Rule: r)).Where(o => o.Field is not null).Select(o => (Field: o.Field!, o.Rule)).ToList();
            f.ShowOnlyWhen(() => (on is null || Holds(on, onRule!)) && offs.All(o => o.Field.UseVariable || !Holds(o.Field, o.Rule)));
            foreach (var c in offs.Select(o => o.Field).Prepend(on).OfType<ArgField>()) c.PropertyChanged += (_, _) => f.Recheck();
        }
        AddOther = new RelayCommand(() => Others.Add(new ArgRow("", "")));
        foreach (var f in Fields.Where(f => f.Spec.Browse is not null && ui is not null))
            f.Picker = f.Spec.Browse == "folder" ? () => ui!.PickFolder("Pick a folder of sounds")
                : () => ui!.PickOpenFile("Pick a sound", "Sounds|*.wav;*.mp3;*.flac;*.ogg;*.m4a;*.wma|All files|*.*");
        if (Fields.FirstOrDefault(f => f.Spec.Browse == "folder") is { } folder)
        {
            var sub = Fields.FirstOrDefault(f => f.Spec.Name == "subfolders");
            folder.LiveHelp = () => FolderCount(folder.Value.Trim(), sub?.BoolValue == true) ?? folder.Help;
            if (sub is not null) sub.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ArgField.Value)) folder.RecheckHelp(); };
        }
        if (editSound is not null && Fields.FirstOrDefault(f => f.Spec.Kind == ArgKind.Sound) is { } pick)
        {
            string? Known() => pick.UseVariable ? null : choices.Sounds?.FirstOrDefault(n => string.Equals(n, pick.Value.Trim().Trim('[', ']'), StringComparison.OrdinalIgnoreCase));
            pick.EditFor = () => Known() is { } n ? "Edit " + n : null;
            pick.EditAction = () => { if (Known() is { } n) editSound(n); };
        }
        if (_original.Kind == "sound.play" && makeSound is not null && Fields.FirstOrDefault(f => f.Spec.Kind == ArgKind.Sound) is { } soundPick)
        {
            // "Make it a sound" under a file or folder written out in full: it becomes one of your sounds and the step plays it.
            var src = Fields.First(f => f.Spec.Name == "source");
            Step Current() => new() { Kind = "sound.play", Args = Fields.Where(f => !f.UseVariable || f.Value.Length > 0)
                .ToDictionary(f => f.Spec.Name, f => f.Value.Trim().Length > 0 ? f.Value.Trim() : f.Spec.Default ?? "", StringComparer.OrdinalIgnoreCase) };
            foreach (var box in Fields.Where(f => f.Spec.Name is "path" or "folder"))
            {
                box.EditFor = () => PlaySound.CanBecomeSound(Current()) ? SoundFromStep.MenuText : null;
                box.EditAction = () =>
                {
                    if (makeSound(Current()) is not { } name) return;
                    soundPick.AddChoice(name);
                    soundPick.Value = name;
                    src.Value = PlaySound.YourSound;
                    foreach (var f in Fields.Where(f => f.Spec.Name is "path" or "folder")) f.Value = "";
                };
            }
        }
        if (_original.Kind is "sound.play" && Fields.FirstOrDefault(f => f.Spec.Name == "source") is { } source && Fields.FirstOrDefault(f => f.Spec.Name == "when") is { } when)
        {
            Sets = () => PlaySound.Sets(source.Value, when.Value);
            foreach (var f in new[] { source, when }) f.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ArgField.Value)) { Raise(nameof(SetsText)); RaiseGives(); } };
        }
        foreach (var f in Fields.Where(f => f.Spec.Kind == ArgKind.Filters))
        {
            List<AudioFilter> start;
            try { start = AudioFilter.Parse(f.Value, f.Spec.Label); }
            catch (InvalidOperationException ex) { start = new(); Error = ex.Message; }
            var editor = new FiltersEditor(start, presets, variables: true);
            editor.Changed += () => f.Value = editor.ToJson();
            f.Filters = editor;
        }
        if (Fields.FirstOrDefault(f => f.Spec.Kind == ArgKind.FolderSounds) is { } listField && Fields.FirstOrDefault(f => f.Spec.Browse == "folder") is { } folderBox)
        {
            List<FolderSound> saved;
            try { saved = FolderSounds.Parse(listField.Value, "Play sound"); }
            catch (InvalidOperationException ex) { saved = new(); Error = ex.Message; }
            var sub = Fields.FirstOrDefault(f => f.Spec.Name == "subfolders");
            var list = new FolderSoundsEditor(saved, variables: true,
                previewFile is null ? null : (path, volume, ct) => previewFile(new VoiceSound { Name = Path.GetFileNameWithoutExtension(path), Files = [path], Volume = volume }, ct),
                message => { if (_ui is not null) _ui.Post(() => Error = message); else Error = message; });
            list.Load(folderBox.Value, sub?.BoolValue == true);
            list.Changed += () => listField.Value = list.ToJson();
            void Reload(object? _, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName == nameof(ArgField.Value)) list.Load(folderBox.Value, sub?.BoolValue == true); }
            folderBox.PropertyChanged += Reload;
            if (sub is not null) sub.PropertyChanged += Reload;
            listField.FolderList = list;
        }
        if (CanTestSound)
            TestSound = new AsyncCommand(TestSoundAsync, ex => { if (_ui is not null) _ui.Post(() => Error = ex.Message); else Error = ex.Message; }) { Restartable = true };
    }

    readonly Func<VoiceSound, Task>? _previewSound;
    readonly VoiceStore? _voices;
    readonly IShellServices? _ui;

    /// <summary>Your added icons and icon search, for icon and color settings. Without them the Icon and color window does not open.</summary>
    public Cuetra.Core.Icons.IconLibrary? Icons { get; init; }
    public Cuetra.Core.Icons.IconifyClient? Iconify { get; init; }

    /// <summary>
    /// Icon and color settings open the same Icon and color window as recipes, rewards and folders.
    /// It sets the step's icon and its color together; one that is a %variable% stays as typed.
    /// </summary>
    void OpenLook()
    {
        if (_ui is null || Icons is null || Iconify is null) return;
        var icon = Fields.FirstOrDefault(f => f.Spec.Kind == ArgKind.Icon && !f.UseVariable);
        var color = Fields.FirstOrDefault(f => f.Spec.Kind == ArgKind.Color && !f.UseVariable);
        var text = Fields.FirstOrDefault(f => f.Spec.Name == "text")?.Value.Trim();
        var d = new LookDialog("Icon and color", text is { Length: > 0 } ? text : _info?.Title ?? "Step", icon?.Value, color?.Value, "", Icons, Iconify, _ui);
        _ui.ShowDialog(d);
        if (!d.Accepted) return;
        if (icon is not null) icon.Value = d.Result.Icon ?? "";
        if (color is not null) color.Value = d.Result.Color ?? "";
    }

    /// <summary>The Chat window header strip, for Show in chat header's Preview button.</summary>
    public Cuetra.Core.Chat.ChatHeader? Header { get; init; }

    /// <summary>Show in chat header has a Preview button: it shows the text in your Chat window now.</summary>
    public bool CanPreviewHeader => Header is not null && _original.Kind == "chat.header.show";
    public RelayCommand PreviewHeader => _previewHeader ??= new RelayCommand(DoPreviewHeader);
    RelayCommand? _previewHeader;
    public const int HeaderPreviewSeconds = 8;

    /// <summary>
    /// Shows the step's text in the header strip right away, with its icon, color and animation. A
    /// reminder previews for a few seconds instead of staying, so trying it leaves nothing behind.
    /// %variables% show as typed.
    /// </summary>
    void DoPreviewHeader()
    {
        if (Header is null) return;
        string? Field(string name)
        {
            var f = Fields.FirstOrDefault(x => x.Spec.Name == name);
            var v = f?.Value.Trim() is { Length: > 0 } typed ? typed : f?.Spec.Default;
            return name switch
            {
                "when" => "show right away",
                "untilDone" => "false",
                "seconds" when Fields.FirstOrDefault(x => x.Spec.Name == "untilDone")?.BoolValue == true => HeaderPreviewSeconds.ToString(CultureInfo.InvariantCulture),
                "name" => null,
                _ => v,
            };
        }
        try
        {
            Cuetra.Core.Recipes.Steps.ChatHeaderSteps.Show(Header, "Preview", Field);
            Error = null;
        }
        catch (Cuetra.Core.Recipes.StepException ex) { Error = ex.Message; }
    }

    /// <summary>Play sound steps get a Test sound button, like Voice > Sounds.</summary>
    public bool CanTestSound => _previewSound is not null && Fields.Any(f => f.Spec.Name == "source") && _original.Kind is "sound.play" or "sound.folder" or "tts.sound";
    public AsyncCommand? TestSound { get; }

    Step CurrentFields() => new()
    {
        Kind = "sound.play",
        Args = Fields.Where(f => !f.UseVariable || f.Value.Length > 0)
            .ToDictionary(f => f.Spec.Name, f => f.Value.Trim().Length > 0 ? f.Value.Trim() : f.Spec.Default ?? "", StringComparer.OrdinalIgnoreCase),
    };

    async Task TestSoundAsync()
    {
        Error = null;
        try
        {
            var sound = PlaySound.ForPreview(CurrentFields(), _voices);
            await _previewSound!(sound);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            Error = ex.Message;
        }
    }

    /// <summary>"12 sounds · read again each time it plays", or null when the folder can't be read yet.</summary>
    static string? FolderCount(string folder, bool subfolders)
    {
        if (folder.Length == 0 || folder.Contains('%') || !Core.Voice.SoundFolders.IsLocalPath(folder.TrimEnd('\\') + "\\")) return null;
        try
        {
            if (!Directory.Exists(folder)) return "Cannot find this folder.";
            var n = Core.Voice.SoundFolders.Files(folder, subfolders).Count;
            return (n == 1 ? "1 sound" : $"{n} sounds") + " · read again each time it plays";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "Cannot read this folder."; }
    }

    Func<string>? Sets;
    /// <summary>The variables the step gives the steps after it, like "Sets %soundName% %soundFile%".</summary>
    public string? SetsText => Sets?.Invoke();

    /// <summary>The step's area as a tile: a brand logo where Cuetra has one, a mod's own icon, or the area's icon.</summary>
    public override DialogBadge? Badge => ModBadge ?? (_info is { } i ? new DialogBadge(RecipesViewModel.AreaGlyph(i.Category) ?? Glyphs.Command, i.Category) : new DialogBadge(Glyphs.Command));

    /// <summary>A mod's logo for its own steps. Set by the Recipes page, which knows the mods.</summary>
    public DialogBadge? ModBadge { get; init; }

    /// <summary>Where the step lives, in a word: "Chat", "OBS Studio", or the mod's name.</summary>
    public override string? Subtitle => VariantName is { } v ? $"Changes for the variant {v} only. Base keeps its settings."
        : _info is { } i ? (i.Category == Core.Mods.ModHost.Area ? i.Group : i.Category) : null;

    /// <summary>Variants: set when the editor changes one variant's settings, not the step on Base.</summary>
    public string? VariantName { get; init; }

    /// <summary>Copies text for the variable chips. Set by the Recipes page.</summary>
    public Action<string>? CopyText { get; init; }

    static readonly System.Text.RegularExpressions.Regex SetsPart = new(@"Sets\s+([^.]*)");
    static readonly System.Text.RegularExpressions.Regex VarName = new(@"%([A-Za-z][\w]*)%");

    /// <summary>
    /// The run variables this step gives the steps after it, each with what it holds: from the step's own
    /// list where it changes with the settings (Play sound), else from its description.
    /// </summary>
    public IReadOnlyList<GivenVariable> Gives
    {
        get
        {
            var text = SetsText ?? string.Join(" ", SetsPart.Matches(_info?.Description ?? "").Select(m => m.Groups[1].Value));
            return VarName.Matches(text).Select(m => m.Groups[1].Value)
                .Where(v => !v.Equals("name", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(v => new GivenVariable($"%{v}%", VariableWiki.Explained(_info?.Description ?? "", v) ?? VariableHelp.Describe(v) ?? "",
                    new RelayCommand(() => { CopyText?.Invoke($"%{v}%"); Error = null; })))
                .ToList();
        }
    }
    public bool HasGives => Gives.Count > 0;
    public string GivesSummary => Gives.Count == 1 ? "1 variable" : $"{Gives.Count} variables";
    void RaiseGives() { Raise(nameof(Gives)); Raise(nameof(HasGives)); Raise(nameof(GivesSummary)); }

    /// <summary>A saved value the list no longer has (a voice since removed) stays in it, so it still shows and saves.</summary>
    static IReadOnlyList<string> WithCurrent(IReadOnlyList<string> list, string? current) =>
        current is { Length: > 0 } c && !c.Contains('%') && !list.Contains(c.Trim(), StringComparer.OrdinalIgnoreCase) ? list.Append(c.Trim()).ToList() : list;

    /// <summary>Only the action's name, so it never gets cut off. Add or Save on the button says which.</summary>
    public override string Title => _info?.Title ?? _original.Kind;
    public override string OkText => _isNew ? "Add" : "Save";
    public override double Width => 560;
    /// <summary>A step with filters opens roomy, so a filter's settings open without the dialog feeling cramped.</summary>
    public override double MinHeight => Fields.Any(f => f.Filters is not null) ? DialogFrame.RoomyHeight : 0;
    public string Description => _info?.Description ?? $"{_original.Kind} is not a built-in step. Its settings are listed as they are in the file.";
    public override string? HelpTip => Description;
    /// <summary>Only for a step in a random group or recipe; elsewhere the weight does nothing, so it stays out of sight.</summary>
    public bool ShowWeight { get; init; }
    public IReadOnlyList<ArgField> Fields { get; }
    /// <summary>The settings as the editor lays them out: pairs, sliders, chips and headings.</summary>
    public IReadOnlyList<object> Rows => _rows ??= StepLayout.Rows(Fields);
    IReadOnlyList<object>? _rows;
    /// <summary>Weight and On sit in the title bar, beside the step's name.</summary>
    public override object? HeaderExtra => _header ??= new StepHeader(this);
    StepHeader? _header;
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
        var step = new Step { Kind = _original.Kind, Weight = weight, Enabled = Enabled, Then = _original.Then, Else = _original.Else, Steps = _original.Steps, Node = _original.Node };
        foreach (var f in Fields)
        {
            var v = f.Value.Trim();
            if (f.Spec.Required && v.Length == 0) { Error = $"Fill in {f.Spec.Label}."; return false; }
            if (f.Spec.Kind == ArgKind.Number && v.Length > 0 && !v.Contains('%') && !decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out _))
            { Error = $"{f.Spec.Label} must be a number (or a %variable%)."; return false; }
            if (f.UseVariable && v.Length == 0) { Error = $"Type a %variable% for {f.Spec.Label}, or press {{x}} to go back."; return false; }
            if (f.OverLimit && !f.Value.Contains('%')) { Error = $"{f.Spec.Label} is {f.Value.Length} characters. Twitch takes up to {f.Spec.Max}."; return false; }
            if (f.IsBool)
            {
                var isDefaultTrue = f.Spec.Default == "true";
                if (f.BoolValue != isDefaultTrue || step.Kind is "global.set" or "global.add") step.Args[f.Spec.Name] = f.BoolValue ? "true" : "false";
                continue;
            }
            if (f.Spec.Kind == ArgKind.Goal && v.Length > 0 && !f.UseVariable) v = _choices.GoalId(v);
            else if (!f.IsLong) v = f.Stored;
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

/// <summary>One event in the trigger editor's list: its plain name and where it comes from, never its code.</summary>
public sealed record EventChoice(string Type, string Label, string Where)
{
    public override string ToString() => Label;
}

/// <summary>
/// A command made in another recipe, offered in a Command trigger so this recipe can share it. Id is the
/// command's id (Options.Id); Command is null for New command, or for a shared command that was deleted.
/// </summary>
public sealed record CommandChoice(string? Id, string Label, string Detail, string? RecipeId, Trigger? Command)
{
    public bool IsNew => Id is null;
    public bool HasDetail => Detail.Length > 0;
}

/// <summary>The trigger window's title bar: its Enabled switch.</summary>
public sealed class TriggerHeader(TriggerEditorDialog dialog)
{
    public TriggerEditorDialog Dialog { get; } = dialog;
}

public sealed class TriggerEditorDialog : DialogViewModel, IRowMenus
{
    static readonly string[] EventTypeChoices = Catalog.Triggers.Where(t => t.Kind == TriggerKind.Event && t.Type is not null)
        .Select(t => t.Type!).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(t => t == "*" ? "~" : t, StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>
    /// Every event, named as the catalogue names it ("Raid Cancelled"), with the areas that send it
    /// ("OBS Studio, Meld Studio"). Sorted by area, then name, with the catch-all Any event last.
    /// </summary>
    static readonly EventChoice[] BuiltInChoices = Choose(Catalog.Triggers.Where(t => t.Live));

    /// <summary>Cuetra's own events, then the ones mods add, under the mod's name ("Song changed", Spotify).</summary>
    static EventChoice[] EventChoiceList => Catalog.ModTriggers.Count == 0 ? BuiltInChoices : Choose(Catalog.AllTriggers.Where(t => t.Live));

    static EventChoice[] Choose(IEnumerable<TriggerInfo> triggers) => triggers
        .Where(t => t.Kind == TriggerKind.Event && t.Type is not null)
        .GroupBy(t => t.Type!, StringComparer.OrdinalIgnoreCase)
        .Select(g =>
        {
            var areas = g.Select(t => t.Via == "mod" && t.Group is { Length: > 0 } mod ? mod : Area(t.Category)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var label = g.Select(t => Plain(t.Title, Area(t.Category))).OrderBy(l => l.Length).First();
            return new EventChoice(g.Key, label, string.Join(", ", areas));
        })
        .OrderBy(c => c.Type == "*" ? 1 : 0)
        .ThenBy(c => c.Where, StringComparer.OrdinalIgnoreCase)
        .ThenBy(c => c.Label, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    static string Area(string category) => category.Split('>', 2)[0].Trim();

    /// <summary>"OBS Recording Started" under OBS Studio reads as "Recording Started": the area already says OBS.</summary>
    static string Plain(string title, string area)
    {
        foreach (var prefix in new[] { area + " ", area.Split(' ')[0] + " " })
            if (title.Length > prefix.Length + 2 && title.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return title[prefix.Length..];
        return title;
    }

    /// <summary>The events to pick from. A type Cuetra does not list (written by hand) is kept, named by its code.</summary>
    public IReadOnlyList<EventChoice> EventChoices =>
        _type.Trim().Length == 0 || EventChoiceList.Any(c => string.Equals(c.Type, _type.Trim(), StringComparison.OrdinalIgnoreCase))
            ? EventChoiceList
            : EventChoiceList.Prepend(Catalog.AllTriggers.FirstOrDefault(t => string.Equals(t.Type, _type.Trim(), StringComparison.OrdinalIgnoreCase)) is { Live: false } later
                ? new EventChoice(_type.Trim(), later.Title, "Does not work live yet")
                : new EventChoice(_type.Trim(), _type.Trim(), "Not in Cuetra's list")).ToArray();

    public EventChoice? SelectedEvent
    {
        get => EventChoices.FirstOrDefault(c => string.Equals(c.Type, _type.Trim(), StringComparison.OrdinalIgnoreCase));
        set { if (value is not null) Type = value.Type; }
    }
    static readonly string[] SourceChoices = new[] { "Any" }.Concat(Catalog.Triggers.Select(t => t.Source).OfType<string>()
        .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase)).ToArray();
    readonly Trigger _original;
    readonly TriggerInfo? _info;
    readonly bool _isNew;
    string _command, _aliases, _timer, _type, _source, _textContains;
    public bool Deny { get => _deny; set { if (Set(ref _deny, value)) Raise(nameof(ViewersSummary)); } }
    public bool PersistTotal { get; set; }
    public bool PersistUsers { get; set; }
    public string UserList { get => _userList; set { if (Set(ref _userList, value)) Raise(nameof(ViewersSummary)); } }
    public string GroupList { get => _groupList; set { if (Set(ref _groupList, value)) Raise(nameof(ViewersSummary)); } }
    bool _deny;
    string _userList = "", _groupList = "";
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
        // One per line when any alias is a phrase or a pattern; otherwise on one line, separated by spaces.
        _aliases = string.Join(Mode == CommandMode.Regex || (trigger.Aliases ?? new()).Any(a => a.Contains(' ')) ? Environment.NewLine : " ", trigger.Aliases ?? new());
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
        _at = trigger.At ?? "";
        _eventName = trigger.EventName ?? "";
        foreach (var (k, v) in trigger.TestArgs ?? new()) TestArgs.Add(new ArgRow(k, v));
        if (_isNew && TestArgs.Count == 0) TestArgs.Add(new ArgRow("rawInput", ""));
        AddTestArg = new RelayCommand(() => TestArgs.Add(new ArgRow("", "")));
        if (trigger.Level is { } level) _audioLevel = _count = level.ToString(CultureInfo.InvariantCulture);
        if (trigger.HoldMs is { } hold) _audioHold = hold.ToString(CultureInfo.InvariantCulture);
        _audioDirection = AudioDirections[trigger.LevelBelow ? 1 : 0];
        _source = string.IsNullOrEmpty(trigger.Source) || trigger.Source == "*" ? "Any" : trigger.Source;
        _textContains = trigger.TextContains ?? "";
        _gif = trigger.Gif switch { "with" => GifChoices[1], "without" => GifChoices[2], _ => GifChoices[0] };
        _enabled = trigger.Enabled;
        _ignoreBots = trigger.IgnoreBots;
        _onlyLive = trigger.OnlyLive;
        if (trigger.Cooldown is { } cd)
        {
            _globalCooldown = cd.GlobalSeconds > 0 ? cd.GlobalSeconds.ToString(CultureInfo.InvariantCulture) : "";
            _userCooldown = cd.UserSeconds > 0 ? cd.UserSeconds.ToString(CultureInfo.InvariantCulture) : "";
            _modsSkip = cd.ModsBypass;
        }
        var roles = trigger.Roles ?? new();
        _mod = roles.Contains(Roles.Moderator, StringComparer.OrdinalIgnoreCase);
        _vip = roles.Contains(Roles.Vip, StringComparer.OrdinalIgnoreCase);
        _sub = roles.Contains(Roles.Subscriber, StringComparer.OrdinalIgnoreCase);
        Timers = new[] { "*" }.Concat(choices.Timers).ToList();
        Subathons = new[] { "*" }.Concat(choices.Subathons ?? Array.Empty<string>()).ToList();
        _rewards = choices.Rewards ?? Array.Empty<KeyValuePair<string, string>>();
        RewardNames = new[] { AnyReward }.Concat(_rewards.Select(r => r.Value)).ToList();
        _reward = trigger.Reward is { Length: > 0 } rw && rw != "*"
            ? _rewards.FirstOrDefault(r => r.Key.Equals(rw, StringComparison.OrdinalIgnoreCase) || r.Value.Equals(rw, StringComparison.OrdinalIgnoreCase)).Value ?? rw
            : AnyReward;
        if (!RewardNames.Contains(_reward)) RewardNames = RewardNames.Append(_reward).ToList();
        _subathon = trigger.Kind == TriggerKind.Event && (trigger.Type ?? "").StartsWith("subathon.", StringComparison.OrdinalIgnoreCase) && trigger.Timer is { Length: > 0 } which ? which : "*";
        _choices = choices;
        GoalNames = new[] { AnyGoal }.Concat((choices.Goals ?? []).Select(g => g.Value)).ToList();
        _goal = IsGoal && trigger.Timer is { Length: > 0 } goal && goal != "*" ? choices.GoalName(goal) : AnyGoal;
        if (!GoalNames.Contains(_goal)) GoalNames = GoalNames.Append(_goal).ToList();
        _myVoices = choices.MyVoices ?? Array.Empty<string>();
        _sounds = choices.Sounds ?? Array.Empty<string>();
        SpeechVoices = VoiceList(trigger.Type);
        _speechVoice = trigger.Voice is { Length: > 0 } sv && sv != "*" ? sv : SpeechVoices[0];
        if (!SpeechVoices.Contains(_speechVoice)) SpeechVoices = SpeechVoices.Append(_speechVoice).ToList();
        _speechFrom = FromChoices.FirstOrDefault(f => string.Equals(f.Value, trigger.SpeechFrom?.Trim(), StringComparison.OrdinalIgnoreCase)).Key ?? AnyFrom;
        _viewer = trigger.Viewer ?? "";
    }

    // ---- Voice triggers: which voice, where the message came from, which viewer

    const string AnyVoice = "Any voice", AnySound = "Any sound", AnyFrom = "Anywhere";
    readonly IReadOnlyList<string> _myVoices, _sounds;
    /// <summary>Sound triggers pick a sound where the others pick a voice.</summary>
    IReadOnlyList<string> VoiceList(string? type) => IsSoundType(type)
        ? new[] { AnySound }.Concat(_sounds).ToList()
        : new[] { AnyVoice }.Concat(_myVoices).ToList();
    static bool IsSoundType(string? type) => (type ?? "").Trim().StartsWith("voice.sound", StringComparison.OrdinalIgnoreCase);
    public bool IsSound => IsEvent && IsSoundType(Type);
    public string SpeechVoiceLabel => IsSound ? "Sound" : "Voice";
    static readonly KeyValuePair<string, string>[] FromChoices =
    [
        new(AnyFrom, ""), new("The Speak tab", Cuetra.Core.Voice.SpeechFrom.SpeakPage), new("Chat", Cuetra.Core.Voice.SpeechFrom.Chat), new("Recipes", Cuetra.Core.Voice.SpeechFrom.Recipe),
        new("AI replies", Cuetra.Core.Voice.SpeechFrom.Ai), new("Scripts", Cuetra.Core.Voice.SpeechFrom.Script), new("Replays", Cuetra.Core.Voice.SpeechFrom.Replay),
    ];
    string _speechVoice, _speechFrom, _viewer;
    /// <summary>Speech queued, started, finished, failed and skipped are about one message, so they can be narrowed down.</summary>
    public bool IsSpeechMessage => IsEvent && (Type.Trim() is Cuetra.Core.Voice.SpeechQueue.QueuedType or Cuetra.Core.Voice.SpeechQueue.StartedType
        or Cuetra.Core.Voice.SpeechQueue.FinishedType or Cuetra.Core.Voice.SpeechQueue.FailedType or Cuetra.Core.Voice.SpeechQueue.SkippedType || IsSoundType(Type));
    public bool IsVoice => IsEvent && Type.Trim().StartsWith("voice.", StringComparison.OrdinalIgnoreCase);
    public IReadOnlyList<string> SpeechVoices { get; private set; }

    void RefreshVoiceList()
    {
        if (_myVoices is null) return;   // still being built
        SpeechVoices = VoiceList(_type);
        Raise(nameof(SpeechVoices));
        Raise(nameof(IsSound));
        Raise(nameof(SpeechVoiceLabel));
        SpeechVoice = SpeechVoices[0];
    }
    public string SpeechVoice { get => _speechVoice; set => Set(ref _speechVoice, value); }
    public IReadOnlyList<string> SpeechFromNames => FromChoices.Select(f => f.Key).ToList();
    public string SpeechFromName { get => _speechFrom; set => Set(ref _speechFrom, value); }
    public string Viewer { get => _viewer; set => Set(ref _viewer, value); }

    const string AnyReward = "Any reward";
    readonly IReadOnlyList<KeyValuePair<string, string>> _rewards;
    string _reward;

    /// <summary>Reward redeemed triggers: which reward, or any.</summary>
    public string Reward { get => _reward; set => Set(ref _reward, value); }
    public IReadOnlyList<string> RewardNames { get; private set; }
    public bool IsReward => IsEvent && Type.Trim().Equals(Cuetra.Core.Rewards.RewardService.RedeemedType, StringComparison.OrdinalIgnoreCase);

    const string AnyGoal = "Any goal";
    readonly EditorChoices _choices;
    string _goal;
    /// <summary>Goal triggers: which goal, or any.</summary>
    public string Goal { get => _goal; set => Set(ref _goal, value); }
    public IReadOnlyList<string> GoalNames { get; }
    public bool IsGoal => IsEvent && Type.Trim().StartsWith("goals.", StringComparison.OrdinalIgnoreCase);

    /// <summary>Subathon triggers: which subathon, or * for any.</summary>
    public string Subathon { get => _subathon; set => Set(ref _subathon, value); }
    string _subathon;
    public IReadOnlyList<string> Subathons { get; }

    /// <summary>Only the trigger's name, like the step editor.</summary>
    public override string Title => _info?.Title ?? _original.Kind.ToString();
    public override string OkText => _isNew ? "Add" : "Save";
    public string Description => _info?.Description ?? "";
    public override string? HelpTip => Description.Length > 0 ? Description : null;

    /// <summary>The trigger's area as a tile: a brand logo where Cuetra has one, a mod's own icon (set by the Recipes page), or the area's icon.</summary>
    public override DialogBadge? Badge => ModBadge ?? (_info is { } i
        ? new DialogBadge(RecipesViewModel.TriggerAreaGlyph(Area(i.Category)) ?? Glyphs.Command,
            i.Source is { Length: > 0 } src && src is not "*" and not "cuetra" ? src : Area(i.Category) is "Integrations" ? i.Group : Area(i.Category))
        : new DialogBadge(IsCommand ? Glyphs.Command : Glyphs.Recipes));

    /// <summary>A mod's logo for its own triggers. Set by the Recipes page, which knows the mods.</summary>
    public DialogBadge? ModBadge { get; init; }

    /// <summary>Where it comes from, in a word: "Twitch", "OBS Studio", "Spotify".</summary>
    public override string? Subtitle => IsCommand ? "Chat command" : _info is { } i ? (i.Via == "mod" ? i.Group : Area(i.Category) is "Integrations" or "Core" ? i.Group : Area(i.Category)) : null;

    /// <summary>The run variables this trigger gives, ready to paste into a step.</summary>
    public string VariablesText => _info is { AllVariables.Count: > 0 } i ? string.Join("  ", i.AllVariables.Select(v => $"%{v}%")) : "";
    public bool HasVariables => !Nested && VariablesText.Length > 0;

    /// <summary>Copies text for the variable chips. Set by the Recipes page.</summary>
    public Action<string>? CopyText { get; init; }

    /// <summary>What it gives your steps, each with what it holds, folded at the bottom of the window.</summary>
    public IReadOnlyList<GivenVariable> Gives => _gives ??= (_info?.AllVariables ?? []).Select(v => new GivenVariable($"%{v}%", VariableHelp.Describe(v) ?? "",
        new RelayCommand(() => { CopyText?.Invoke($"%{v}%"); Error = null; }))).ToList();
    IReadOnlyList<GivenVariable>? _gives;
    public string GivesSummary => Gives.Count == 1 ? "1 variable" : $"{Gives.Count} variables";

    /// <summary>Shown for triggers Cuetra does not receive live yet.</summary>
    public string? LiveNote => Nested ? null : _info switch
    {
        { Via: "meld-webchannel" } => "Connect Meld Studio under Platforms on this computer.",
        { Via: "obs-websocket" } => "Connect OBS Studio in Settings to receive this live.",
        { Live: false } i => $"Cuetra does not receive this from {SourceName(i.Source)} yet. You can set it up now and test it with Simulate; it fires for real once that connection is built.",
        { Via: "streamelements-astro" } => "Arrives while Cuetra is connected on Connections > StreamElements.",
        { Via: "streamlabs-socket" } => "Arrives while Cuetra is connected on Connections > Streamlabs tips.",
        { Via: "kick-chat" } => "Arrives while Cuetra reads your Kick chat on Connections > Kick. No sign-in needed to read.",
        { Via: "youtube-api" } => "Arrives while Cuetra is signed in to YouTube on Connections > YouTube and you are live. Cuetra reads YouTube chat every few seconds, so it can arrive a little after it shows on YouTube.",
        { Via: "twitch-eventsub" } => "Arrives while you are signed in to Twitch as the streamer. Not arriving? Sign in again on Connections > Twitch.",
        { Via: "twitch-raid" } => HelpLibrary.RaidNote,
        _ => null,
    };

    static string SourceName(string? source) => source switch
    {
        "twitch" => "Twitch", "youtube" => "YouTube", "kick" => "Kick", "obs" => "OBS", "cuetra" => "Cuetra itself", "streamelements" => "StreamElements", "streamlabs" => "Streamlabs", null => "this platform", _ => source,
    };
    public bool IsCommand => _original.Kind == TriggerKind.Command;
    public bool IsTimer => _original.Kind == TriggerKind.Timer;
    public bool IsEvent => _original.Kind == TriggerKind.Event;

    /// <summary>Core > Test: the trigger is only its arguments, like Streamer.bot's test trigger.</summary>
    public bool IsTest => IsEvent && string.Equals(Type.Trim(), Simulation.TestType, StringComparison.OrdinalIgnoreCase);
    /// <summary>Core > Test: each argument a test run gets, as Name and Value.</summary>
    public ObservableCollection<ArgRow> TestArgs { get; } = new();
    public RelayCommand AddTestArg { get; }

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row is not ArgRow arg ? null : new[]
    {
        MenuEntry.Do("Add argument", () => TestArgs.Add(new ArgRow("", "")), Glyphs.Add),
        MenuEntry.Do("Delete", () => TestArgs.Remove(arg), Glyphs.Delete),
    };
    public bool HasText => IsCommand || _type is "chat.message" or "chat.first" || IsSpeechMessage || IsTip;
    /// <summary>A tip comes with a message, from a name typed on a tip page instead of a viewer in chat.</summary>
    bool IsTip => IsEvent && Cuetra.Core.Events.TipEvents.Is(_original.Source, Type.Trim());
    /// <summary>Chat message and First Words triggers can take only messages with a GIF, or only ones without.</summary>
    public bool HasGif => IsEvent && _type is "chat.message" or "chat.first";
    public static IReadOnlyList<string> GifChoices { get; } = new[] { "Any message", "Only with a GIF", "Only without a GIF" };
    public string Gif { get => _gif; set => Set(ref _gif, value); }
    string _gif = "Any message";
    public string TextContainsLabel => IsSpeechMessage ? "Only when what is read contains" : "Only when the message contains";
    // Subathon and Voice triggers have no viewer in chat, so bots and roles do not apply to them.
    bool FromChat => !IsTimer && !IsHotkey && !IsSubathon && !IsVoice && !IsWatcher && !IsGoal && !IsAudioLevel && !Cuetra.Core.Hosting.ShowWatch.IsType(Type.Trim()) && !IsWindow && _info is not { Via: "streamelements-astro" or "streamlabs-socket" };

    /// <summary>Who can set it off, and Ignore bots: only for triggers a viewer sets off (a command, a chat message, a sub, a redeem).</summary>
    public bool HasViewer => FromChat && !SharesCommand
        && (IsCommand || _info is null || _info.Type == "*" || _info.Shared.Any(s => s.EndsWith("User", StringComparison.Ordinal)) || _type is "chat.message" or "chat.first");

    /// <summary>The Event list, only for a type typed by hand or imported. One picked from the Add menu already says what it is.</summary>
    public bool ShowsEventPicker => IsEvent && (_info is null || _info.Type == "*" && _type.Trim() != "*");

    /// <summary>The message filter, for chat messages and commands. Speech has its own beside the voice.</summary>
    public bool HasMessageFilter => HasText && !IsSpeechMessage && !SharesCommand;

    // ---- Command triggers: share a command made in another recipe, or make a new one here

    static readonly CommandChoice NewCommandChoice = new(null, "New command", "", null, null);

    /// <summary>Commands made in other recipes. Set by the Recipes page.</summary>
    public IReadOnlyList<CommandChoice> MadeCommands { get; init; } = [];

    /// <summary>Opens the Commands page's editor for a shared command. Set by the Recipes page.</summary>
    public Action<CommandChoice>? EditCommandOf { get; init; }

    /// <summary>Makes sure the shared command keeps its id on disk. Set by the Recipes page; a problem comes back as text.</summary>
    public Func<CommandChoice, string?>? KeepCommandId { get; init; }

    public IReadOnlyList<CommandChoice> CommandChoices => _commandChoices ??= MadeCommands
        .Concat(_original.SharesCommand && !MadeCommands.Any(c => string.Equals(c.Id, _original.UsesCommand, StringComparison.OrdinalIgnoreCase))
            ? [new CommandChoice(_original.UsesCommand, "A deleted command", "The command this shared is gone", null, null)] : [])
        .Prepend(NewCommandChoice).ToList();
    IReadOnlyList<CommandChoice>? _commandChoices;

    /// <summary>The command picker shows when there is something to pick.</summary>
    public bool ShowsCommandPicker => !Nested && IsCommand && CommandChoices.Count > 1;

    /// <summary>Shown inside another trigger window, for a command that window shares: no picker, no variables.</summary>
    public bool Nested { get; set; }

    /// <summary>Makes the editor for a shared command's own settings. Set by the Recipes page.</summary>
    public Func<CommandChoice, TriggerEditorDialog?>? MakeSharedEditor { get; init; }
    /// <summary>Saves a shared command's settings in the recipe that made it. Returns a problem, or null.</summary>
    public Func<CommandChoice, Trigger, string?>? SaveSharedCommand { get; init; }

    /// <summary>The shared command's own words and rules, editable here. Saving changes it for every recipe that shares it.</summary>
    public TriggerEditorDialog? SharedEditor => SharesCommand && PickedCommand.Command is not null ? _sharedEditor ??= MakeSharedEditor?.Invoke(PickedCommand) : null;
    TriggerEditorDialog? _sharedEditor;

    public string SharedNote => PickedCommand.Command is null ? PickedCommand.Detail
        : $"Made in {PickedCommand.Detail}. Changes here change it there too, and for every recipe that shares it.";

    /// <summary>Checks a nested editor and makes its Result, without closing anything.</summary>
    internal bool AcceptNested() { Error = null; return TryAccept(); }

    public CommandChoice PickedCommand
    {
        get => _pickedCommand ??= _original.SharesCommand
            ? CommandChoices.First(c => string.Equals(c.Id, _original.UsesCommand, StringComparison.OrdinalIgnoreCase))
            : NewCommandChoice;
        set
        {
            if (value is null || ReferenceEquals(value, _pickedCommand)) return;
            _pickedCommand = value;
            Raise();
            foreach (var n in new[] { nameof(SharesCommand), nameof(MakesCommand), nameof(SharedWords), nameof(SharedWho), nameof(SharedCooldown), nameof(SharedRuns),
                nameof(HasViewer), nameof(ShowsPlatform), nameof(HasMessageFilter), nameof(HasOnlyWhen), nameof(ShowsOnlyLive), nameof(HasFilters), nameof(ShowsRules) }) Raise(n);
            // New or shared changes which rules apply, and which command this edits.
            _rules = null;
            _sharedEditor = null;
            Raise(nameof(Rules));
            Raise(nameof(SharedEditor));
            Raise(nameof(SharedNote));
        }
    }
    CommandChoice? _pickedCommand;

    /// <summary>This recipe shares a command made elsewhere: its settings live with that command.</summary>
    public bool SharesCommand => IsCommand && !PickedCommand.IsNew;
    public bool MakesCommand => IsCommand && PickedCommand.IsNew;

    Trigger? Shared => PickedCommand.Command;
    public string SharedWords => Shared is { } c ? string.Join("   ", (c.Aliases ?? new()).Prepend(c.Command ?? "")) : "";
    public string SharedWho => Shared is not { } c ? "" : WhoText(c);
    public string SharedCooldown => Shared?.Cooldown is { } cd && (cd.GlobalSeconds > 0 || cd.UserSeconds > 0)
        ? string.Join(", ", new[] { cd.GlobalSeconds > 0 ? $"{cd.GlobalSeconds} s for everyone" : null, cd.UserSeconds > 0 ? $"{cd.UserSeconds} s for each viewer" : null }.OfType<string>())
        : "No cooldown";
    public string SharedRuns => PickedCommand.Command is null ? PickedCommand.Detail : $"Made in {PickedCommand.Detail}. Both recipes run when someone uses it.";

    static string WhoText(Trigger c)
    {
        var who = (c.Options?.Groups ?? new()).Concat((c.Roles ?? new()).Select(r => r switch { Roles.Moderator => "Moderators", Roles.Vip => "VIPs", Roles.Subscriber => "Subscribers", _ => r }))
            .Concat((c.Options?.Users ?? new()).Select(u => "@" + u.TrimStart('@'))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (who.Count == 0) return c.Options?.Deny == true ? "Everyone" : "Everyone";
        return (c.Options?.Deny == true ? "Everyone except " : "") + string.Join(", ", who);
    }

    public RelayCommand EditSharedCommand => new(() => { if (!PickedCommand.IsNew && PickedCommand.Command is not null) EditCommandOf?.Invoke(PickedCommand); },
        () => EditCommandOf is not null && PickedCommand.Command is not null);

    // ---- Cooldown for a new command

    public string GlobalCooldown { get => _globalCooldown; set { if (Set(ref _globalCooldown, value)) Raise(nameof(CooldownSummary)); } }
    public string UserCooldown { get => _userCooldown; set { if (Set(ref _userCooldown, value)) Raise(nameof(CooldownSummary)); } }
    public bool ModsSkipCooldown { get => _modsSkip; set => Set(ref _modsSkip, value); }
    string _globalCooldown = "", _userCooldown = "";
    bool _modsSkip = true;
    public string CooldownSummary => (GlobalCooldown.Trim(), UserCooldown.Trim()) switch
    {
        ("" or "0", "" or "0") => "None",
        (var g, "" or "0") => $"{g} s",
        ("" or "0", var u) => $"{u} s each",
        var (g, u) => $"{g} s, {u} s each",
    };
    public string MatchingSummary => $"{ModeNames[(int)Mode]}, {LocationNames[(int)Location].ToLowerInvariant()}";

    static bool Seconds(string text, string what, out int value, out string? error)
    {
        error = null;
        value = 0;
        if (text.Trim().Length == 0) return true;
        if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value is >= 0 and <= 86400) return true;
        error = $"{what}: type a whole number of seconds, 0 to 86400 (a day).";
        return false;
    }

    /// <summary>The Only when section shows when it has anything in it.</summary>
    public bool HasOnlyWhen => HasFilters || ShowsOnlyLive;
    public bool HasFilters => ShowsPlatform || HasMessageFilter || HasGif;

    /// <summary>Only fires while a platform says you are live. Not offered where it makes no sense: going live and going offline.</summary>
    public bool OnlyLive { get => _onlyLive; set => Set(ref _onlyLive, value); }
    bool _onlyLive;
    public bool ShowsOnlyLive => !SharesCommand && !IsTest && _type.Trim() is not ("channel.stream-online" or "channel.stream-offline");

    /// <summary>More rules: an amount, first time only, chance, every Nth time, hours, days and groups.</summary>
    public RuleList Rules => _rules ??= new(this, _original, TriggerFilters.NumbersFor(_type, _info?.AllVariables ?? []), ViewerGroups,
        TriggerFilters.HasTier(_info?.AllVariables ?? []));
    RuleList? _rules;

    /// <summary>What the read-back sentence calls this trigger: the command, or the trigger's name.</summary>
    public string SentenceSubject => IsCommand ? (Command.Trim() is { Length: > 1 } c ? c : "the command") : _info?.Title ?? Type.Trim();
    public bool ShowsRules => !SharesCommand;

    /// <summary>Any trigger but a command (which has its own, under Cooldown and counting) can wait between runs.</summary>
    public bool ShowsTriggerCooldown => !IsCommand;

    /// <summary>Enabled sits in the title bar.</summary>
    public override object? HeaderExtra => _header ??= new TriggerHeader(this);
    TriggerHeader? _header;

    /// <summary>
    /// Platform shows only when more than one platform can send this trigger (Command, Chat message, Any event).
    /// A Twitch-only trigger keeps its platform without asking.
    /// </summary>
    public bool ShowsPlatform => FromChat && !SharesCommand && (IsCommand || _info is null || string.IsNullOrEmpty(_info.Source) || _info.Source == "*");

    /// <summary>The platforms by name, Any first. Picking one sets Source to its code.</summary>
    public IReadOnlyList<string> PlatformChoices => PlatformCodes.Select(PlatformName).Distinct().ToList();
    public string PlatformChoice
    {
        get => PlatformName(_source);
        set { if (PlatformCodes.FirstOrDefault(c => PlatformName(c) == value) is { } code) Source = code; Raise(); }
    }

    /// <summary>
    /// Only the platforms that can send this trigger: Twitch, YouTube and Kick for chat and commands, the
    /// sources that list this event otherwise. The one already saved stays, even if it is unusual.
    /// </summary>
    IReadOnlyList<string> PlatformCodes
    {
        get
        {
            var chat = IsCommand || _type.Trim() is "chat.message" or "chat.first" ? new[] { "twitch", "youtube", "kick" } : [];
            var sending = _type.Trim() is { Length: > 0 } type && type != "*"
                ? Catalog.AllTriggers.Where(t => t.Live && string.Equals(t.Type, type, StringComparison.OrdinalIgnoreCase)).Select(t => t.Source).OfType<string>()
                : SourceChoices.Skip(1);
            var codes = chat.Concat(sending).Where(c => c is not "*" and not "").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (_source is { Length: > 0 } now && now != "Any" && !codes.Contains(now, StringComparer.OrdinalIgnoreCase)) codes.Add(now);
            return codes.Prepend("Any").ToList();
        }
    }

    static string PlatformName(string code) => code is "" or "Any" or "*" ? "Any platform"
        : SourceName(code) is var name && name != code ? name : char.ToUpperInvariant(code[0]) + code[1..];
    public bool IsSubathon => IsEvent && Type.Trim().StartsWith("subathon.", StringComparison.OrdinalIgnoreCase);

    /// <summary>Triggers that fire at a time, like Subathon time left reached, ask for it.</summary>
    public bool HasAt => IsEvent && (Catalog.NeedsAt(Type.Trim()) || IsPercent || Cuetra.Core.Hosting.ShowWatch.NeedsTime(Type.Trim()));

    /// <summary>Chat is busy and the viewer count triggers take a number.</summary>
    public bool HasCount => IsEvent && Cuetra.Core.Hosting.ShowWatch.NeedsCount(Type.Trim());
    public string CountLabel => Type.Trim() == Cuetra.Core.Hosting.ShowWatch.ChatBusyType ? "Messages a minute" : "Viewers";
    public string Count { get => _count; set => Set(ref _count, value); }
    string _count = "";
    bool IsSceneOnFor => IsEvent && string.Equals(Type.Trim(), Cuetra.Core.Hosting.ShowWatch.SceneOnForType, StringComparison.OrdinalIgnoreCase);
    bool IsPercent => IsEvent && Catalog.NeedsPercent(Type.Trim());
    public string AtHint => IsPercent ? "50" : "1:00:00, 30m or 1h30m";
    public string AtLabel => Type.Trim() switch
    {
        Cuetra.Core.Goals.GoalService.MilestoneType => "When the goal gets to this percentage",
        Cuetra.Core.Timers.Subathon.RunningForType => "When the subathon has run for",
        Cuetra.Core.Viewers.WatchTimeService.ReachedType => "When a viewer has watched, all time, for",
        Cuetra.Core.Viewers.WatchTimeService.StreamReachedType => "When a viewer has watched this stream for",
        Cuetra.Core.Hosting.ShowWatch.ChatQuietType => "When nobody has chatted for",
        Cuetra.Core.Hosting.ShowWatch.SceneOnForType => "When the scene has been on for",
        _ => "When the time left reaches",
    };
    public string At { get => _at; set => Set(ref _at, value); }
    string _at = "";

    /// <summary>Custom event triggers listen for one name from Fire custom event.</summary>
    public bool IsCustomEvent => IsEvent && (string.Equals(Type.Trim(), Cuetra.Core.Recipes.Steps.CustomEventStep.Type, StringComparison.OrdinalIgnoreCase) || IsWebhook || IsWatcher || IsAudioLevel || IsSceneOnFor || IsWindow || IsGlobalVariable || IsWidgetTurned);
    /// <summary>Global variable triggers pick one variable by name, in the same box.</summary>
    bool IsGlobalVariable => IsEvent && Type.Trim().StartsWith("global-variables.", StringComparison.OrdinalIgnoreCase);
    bool IsUserGlobal => Type.Trim().Contains("user-global-variable", StringComparison.OrdinalIgnoreCase);
    bool IsWindow => IsEvent && string.Equals(Type.Trim(), Cuetra.Core.Hosting.ActiveWindow.ChangedType, StringComparison.OrdinalIgnoreCase);
    bool IsWidgetTurned => IsEvent && string.Equals(Type.Trim(), Cuetra.Core.Overlays.WidgetTypes.TurnedType, StringComparison.OrdinalIgnoreCase);

    /// <summary>Audio level: which OBS input, louder or quieter than a level, for how long.</summary>
    public bool IsAudioLevel => IsEvent && string.Equals(Type.Trim(), Cuetra.Core.Hosting.AudioLevels.Type, StringComparison.OrdinalIgnoreCase);
    public static IReadOnlyList<string> AudioDirections { get; } = new[] { "Goes above", "Goes below" };
    public string AudioDirection { get => _audioDirection; set => Set(ref _audioDirection, value); }
    string _audioDirection = AudioDirections[0];
    public string AudioLevel { get => _audioLevel; set => Set(ref _audioLevel, value); }
    string _audioLevel = Cuetra.Core.Hosting.AudioLevels.DefaultLevel.ToString(CultureInfo.InvariantCulture);
    public string AudioHold { get => _audioHold; set => Set(ref _audioHold, value); }
    string _audioHold = Cuetra.Core.Hosting.AudioLevels.DefaultHoldMs.ToString(CultureInfo.InvariantCulture);
    /// <summary>File watcher, file tail and process triggers pick one watcher or program by name, in the same box.</summary>
    public bool IsWatcher => IsEvent && (Type.Trim().StartsWith("file-folder-watcher.", StringComparison.OrdinalIgnoreCase) || string.Equals(Type.Trim(), Cuetra.Core.Tools.FileWatchService.TailType, StringComparison.OrdinalIgnoreCase) || IsProcess || IsSocket);
    bool IsProcess => Type.Trim().StartsWith("processes.", StringComparison.OrdinalIgnoreCase);
    bool IsSocket => Type.Trim().StartsWith("websocket.client.", StringComparison.OrdinalIgnoreCase) || Type.Trim().StartsWith("websocket.custom-server.", StringComparison.OrdinalIgnoreCase);
    /// <summary>Webhook received triggers pick one webhook by name, in the same box.</summary>
    public bool IsWebhook => IsEvent && string.Equals(Type.Trim(), Cuetra.Core.Tools.WebhookInbox.ReceivedType, StringComparison.OrdinalIgnoreCase);
    public string EventNameLabel => IsGlobalVariable ? (IsUserGlobal ? "Which viewer variable (empty for any)" : "Which variable (empty for any)")
        : IsWindow ? "Which program, like obs64.exe (empty for any)"
        : IsWidgetTurned ? "Which widget, by its name on Overlays > Widgets (empty for any)"
        : IsSceneOnFor ? "Which scene (empty for any)"
        : IsAudioLevel ? "Which audio input, by its name in OBS's audio mixer (empty for any)"
        : IsWebhook ? "Which webhook, by its name on Dev tools > Webhooks (empty for any)"
        : IsSocket && IsEvent ? (Type.Trim().StartsWith("websocket.client.", StringComparison.OrdinalIgnoreCase) ? "Which client, by its name on Dev tools > Custom WebSockets (empty for any)" : "Which server, by its name on Dev tools > Custom WebSockets (empty for any)")
        : IsProcess && IsEvent ? "Which program, like obs64.exe (empty for any on Recipes > Watchers)"
        : IsWatcher ? (Type.Trim().StartsWith("file-io.", StringComparison.OrdinalIgnoreCase) ? "Which file tail, by its name on Recipes > Watchers (empty for any)" : "Which watcher, by its name on Recipes > Watchers (empty for any)")
        : "Event name, from Fire custom event (empty for any)";
    public string EventName { get => _eventName; set => Set(ref _eventName, value); }
    string _eventName = "";

    /// <summary>Where the name lists come from. Set by the Recipes page.</summary>
    public Func<NameList, IReadOnlyList<string>>? Names { get; init; }

    /// <summary>Which list the Which box offers: webhooks, clients, servers, programs, tails, watchers or custom events.</summary>
    internal NameList EventNameList => IsGlobalVariable ? (IsUserGlobal ? NameList.ViewerVariable : NameList.Global)
        : IsWindow ? NameList.WindowProgram
        : IsWidgetTurned ? NameList.Widget
        : IsSceneOnFor ? NameList.Scene
        : IsAudioLevel ? NameList.AudioInput
        : IsWebhook ? NameList.IncomingWebhook
        : IsSocket ? (Type.Trim().StartsWith("websocket.client.", StringComparison.OrdinalIgnoreCase) ? NameList.SocketClient : NameList.SocketServer)
        : IsProcess ? NameList.ProcessWatcher
        : IsWatcher ? (Type.Trim().StartsWith("file-io.", StringComparison.OrdinalIgnoreCase) ? NameList.FileTail : NameList.FileWatcher)
        : NameList.CustomEvent;

    /// <summary>The names to pick from for the Which box. It still takes a name typed by hand.</summary>
    public IReadOnlyList<string> EventNameChoices => IsCustomEvent && Names is not null ? Names(EventNameList) : Array.Empty<string>();

    /// <summary>Your viewer groups, for the allowed groups list.</summary>
    public IReadOnlyList<string> ViewerGroups => _choices.Groups ?? Array.Empty<string>();
    /// <summary>Your currencies, for the Points rule.</summary>
    public IReadOnlyList<string> CurrencyChoices => _choices.Currencies;

    /// <summary>Recipes by id and name, and your categories, for the Not while rule.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> RecipeNames => _choices.RecipeNames ?? [];
    public IReadOnlyList<string> RecipeCategories => _choices.Categories ?? [];

    /// <summary>Picking a group from the list adds it to Viewer groups, once.</summary>
    public string? AddGroup
    {
        get => null;
        set
        {
            if (value?.Trim() is not { Length: > 0 } g) return;
            var have = GroupList.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            if (!have.Contains(g, StringComparer.OrdinalIgnoreCase)) have.Add(g);
            GroupList = string.Join(", ", have);
            Raise(nameof(GroupList));
            Raise(nameof(AddGroup));
        }
    }

    public IReadOnlyList<string> Timers { get; }
    public IReadOnlyList<string> EventTypes => EventTypeChoices;
    public IReadOnlyList<string> Sources => SourceChoices;

    public string Command { get => _command; set => Set(ref _command, value); }
    public string Aliases { get => _aliases; set => Set(ref _aliases, value); }
    public CommandMode[] Modes => Enum.GetValues<CommandMode>();
    public CommandLocation[] Locations => Enum.GetValues<CommandLocation>();

    /// <summary>The same names the Commands page uses: Words, Pattern (regex); At the start, The whole message, Anywhere.</summary>
    public IReadOnlyList<string> ModeNames => CommandEditorDialog.ModeNames;
    public IReadOnlyList<string> LocationNames => CommandEditorDialog.LocationNames;
    public int ModeIndex { get => (int)Mode; set { Mode = (CommandMode)Math.Clamp(value, 0, 1); Raise(); } }
    public int LocationIndex { get => (int)Location; set { Location = (CommandLocation)Math.Clamp(value, 0, 2); Raise(); } }
    public string ViewersSummary => (Deny, UserList.Trim().Length + GroupList.Trim().Length > 0) switch
    {
        (_, false) => "Anyone",
        (false, true) => "Only these",
        (true, true) => "Everyone except these",
    };
    public CommandMode Mode { get => _mode; set { if (Set(ref _mode, value)) Raise(nameof(MatchingSummary)); } }
    public CommandLocation Location { get => _location; set { if (Set(ref _location, value)) Raise(nameof(MatchingSummary)); } }
    CommandMode _mode;
    CommandLocation _location;
    public bool CaseSensitive { get; set; }
    public string Timer { get => _timer; set => Set(ref _timer, value); }
    public bool IsHotkey => IsEvent && string.Equals(Type.Trim(), Hotkey.Type, StringComparison.OrdinalIgnoreCase);
    public string Gesture { get; set; } = "";
    public string Type { get => _type; set { if (Set(ref _type, value)) { Raise(nameof(HasText)); Raise(nameof(IsHotkey)); Raise(nameof(HasViewer)); Raise(nameof(HasAt)); Raise(nameof(AtLabel)); Raise(nameof(IsSubathon)); Raise(nameof(IsGoal)); Raise(nameof(AtHint)); Raise(nameof(IsReward)); Raise(nameof(IsCustomEvent)); Raise(nameof(IsTest)); Raise(nameof(IsWebhook)); Raise(nameof(IsWatcher)); Raise(nameof(EventNameLabel)); Raise(nameof(EventNameChoices)); Raise(nameof(IsAudioLevel)); Raise(nameof(HasCount)); Raise(nameof(CountLabel)); Raise(nameof(SelectedEvent)); Raise(nameof(IsSpeechMessage)); Raise(nameof(IsVoice)); Raise(nameof(TextContainsLabel)); Raise(nameof(HasGif)); Raise(nameof(ShowsPlatform)); Raise(nameof(HasMessageFilter)); Raise(nameof(HasOnlyWhen)); Raise(nameof(ShowsOnlyLive)); Raise(nameof(HasFilters));
                    RefreshVoiceList(); } } }
    public string Source { get => _source; set { if (Set(ref _source, value)) Raise(nameof(PlatformChoice)); } }
    public string TextContains { get => _textContains; set => Set(ref _textContains, value); }
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    public bool IgnoreBots { get => _ignoreBots; set => Set(ref _ignoreBots, value); }
    public bool ModOnly { get => _mod; set => Set(ref _mod, value); }
    public bool VipOnly { get => _vip; set => Set(ref _vip, value); }
    public bool SubOnly { get => _sub; set => Set(ref _sub, value); }

    public Trigger? Result { get; private set; }

    static bool SameCommand(Trigger a, Trigger? b)
    {
        if (b is null) return false;
        var x = System.Text.Json.JsonSerializer.Serialize(a);
        return x == System.Text.Json.JsonSerializer.Serialize(b);
    }

    protected override bool TryAccept()
    {
        // What this dialog does not edit (the Commands page's name, cooldown, group, icon and color) is kept.
        var t = new Trigger
        {
            Kind = _original.Kind, Enabled = Enabled, IgnoreBots = IgnoreBots,
            Name = _original.Name, Cooldown = _original.Cooldown, Group = _original.Group, Icon = _original.Icon, Color = _original.Color, Node = _original.Node,
        };
        if (SharesCommand)
        {
            if (PickedCommand.Command is null) { Error = "The command this shared was deleted. Pick another one, or New command."; return false; }
            if (KeepCommandId?.Invoke(PickedCommand) is { } problem) { Error = problem; return false; }
            t.UsesCommand = PickedCommand.Id;
            t.Cooldown = null;
            if (SharedEditor is { } shared)
            {
                if (!shared.AcceptNested()) { Error = shared.Error; return false; }
                if (!SameCommand(shared.Result!, PickedCommand.Command) && SaveSharedCommand?.Invoke(PickedCommand, shared.Result!) is { } saveProblem)
                { Error = saveProblem; return false; }
            }
            Result = t;
            return true;
        }
        t.OnlyLive = ShowsOnlyLive && OnlyLive;
        if (!Rules.TryApply(t, out var ruleError)) { Error = ruleError; return false; }
        if (ShowsTriggerCooldown)
        {
            if (!Seconds(GlobalCooldown, "Cooldown for everyone", out var wait, out var waitError) || !Seconds(HasViewer ? UserCooldown : "", "Cooldown for each viewer", out var each, out waitError))
            { Error = waitError; return false; }
            t.Cooldown = wait > 0 || each > 0 ? new Cooldown { GlobalSeconds = wait, UserSeconds = each, ModsBypass = HasViewer && ModsSkipCooldown } : null;
        }
        if (IsCommand)
        {
            if (!Seconds(GlobalCooldown, "Cooldown for everyone", out var global, out var cdError) || !Seconds(UserCooldown, "Cooldown for each viewer", out var user, out cdError))
            { Error = cdError; return false; }
            t.Cooldown = global > 0 || user > 0 ? new Cooldown { GlobalSeconds = global, UserSeconds = user, ModsBypass = ModsSkipCooldown } : null;
            var cmd = Command.Trim();
            if (cmd.Length == 0 || cmd == "!") { Error = "Type the command, like !hello."; return false; }
            t.Mode = Mode;
            t.Location = Location;
            t.CaseSensitive = CaseSensitive;
            t.Command = cmd;
            // Lines (or commas) separate aliases when there are any, so an alias can be a phrase; else spaces do.
            var separators = Mode == CommandMode.Regex ? "\r\n" : Aliases.Contains('\n') || Aliases.Contains(',') ? ",\r\n" : " ,\r\n\t";
            var aliases = Aliases.Split(separators.ToCharArray(), StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
            t.Aliases = aliases.Count > 0 ? aliases : null;
            const StringSplitOptions split = StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries;
            t.Options = new CommandOptions
            {
                // A new command gets an id of its own, so recipes can share it (it used to be "!" for every new one).
                Id = _original.Options?.Id ?? (_isNew || _original.Command is null or "!" ? Guid.NewGuid().ToString("N") : _original.Command),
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
            if (IsSubathon) t.Timer = string.IsNullOrWhiteSpace(Subathon) || Subathon.Trim() == "*" ? null : Subathon.Trim();
            if (IsGoal) t.Timer = string.IsNullOrWhiteSpace(Goal) || Goal == AnyGoal ? null : _choices.GoalId(Goal);
            t.Reward = !IsReward || string.IsNullOrWhiteSpace(Reward) || Reward == AnyReward ? null
                : _rewards.FirstOrDefault(r => r.Value == Reward).Key ?? Reward.Trim();
            if (IsSpeechMessage)
            {
                t.Voice = string.IsNullOrWhiteSpace(SpeechVoice) || SpeechVoice == AnyVoice || SpeechVoice == AnySound ? null : SpeechVoice.Trim();
                t.SpeechFrom = FromChoices.FirstOrDefault(f => f.Key == SpeechFromName).Value is { Length: > 0 } from ? from : null;
                t.Viewer = Viewer.Trim().TrimStart('@') is { Length: > 0 } who ? who : null;
                if (TextContains.Trim().Length > 0) t.TextContains = TextContains.Trim();
            }
        }
        if (IsPercent)
        {
            if (Cuetra.Core.Goals.GoalMath.Mark(At) is not { } percent) { Error = $"{AtLabel}: type a number above 0, like 50."; return false; }
            t.At = Cuetra.Core.Goals.GoalMath.Plain(percent);
        }
        else if (HasAt)
        {
            if (Cuetra.Core.Timers.TimerSnapshot.ParseDuration(At) is null or 0) { Error = $"{AtLabel}: type a time like 1:00:00, 30m or 1h30m."; return false; }
            t.At = At.Trim();
        }
        if (IsCustomEvent) t.EventName = EventName.Trim() is { Length: > 0 } en && en != "*" ? en : null;
        if (HasCount)
        {
            if (!int.TryParse(Count.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) || count < 1)
            { Error = $"{CountLabel}: type a whole number of 1 or more, like 50."; return false; }
            t.Level = count;
        }
        if (IsAudioLevel)
        {
            if (!double.TryParse(AudioLevel.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var db) || db > 0 || db < Cuetra.Core.Hosting.AudioLevels.Silence)
            { Error = "Level: type a number of dB from -100 to 0, like -20. 0 is the loudest."; return false; }
            if (!int.TryParse(AudioHold.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms) || ms < 0 || ms > 600_000)
            { Error = "For at least: type milliseconds, like 300 (0 fires right away)."; return false; }
            t.Level = db;
            t.HoldMs = ms;
            t.LevelBelow = AudioDirection == AudioDirections[1];
        }
        if (IsTest)
        {
            var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in TestArgs)
            {
                var key = a.Name.Trim().Trim('%');
                if (key.Length == 0) continue;
                if (!args.TryAdd(key, a.Value)) { Error = $"The argument {key} is listed twice."; return false; }
            }
            t.Source = Simulation.TestSource;
            t.Type = Simulation.TestType;
            t.TestArgs = args.Count > 0 ? args : null;
            Result = t;
            return true;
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
        t.Gif = !HasGif ? null : Gif == GifChoices[1] ? "with" : Gif == GifChoices[2] ? "without" : null;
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
    public IReadOnlyList<TriggerInfo> TriggerChoices => Catalog.AllTriggers.Where(t => t.Live || t.Id == _trigger).ToList();
    public TriggerInfo? TriggerChoice
    {
        get => Catalog.AllTriggers.FirstOrDefault(t => t.Id == _trigger);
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
