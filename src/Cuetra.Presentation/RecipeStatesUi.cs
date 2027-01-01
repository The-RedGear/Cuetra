using System.Collections.ObjectModel;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>
/// A row in the list of states beside the Steps list (or one side of the On and Off toggle): its name,
/// a line saying what it does for this type of recipe, and how many steps or changes it has.
/// </summary>
public sealed class StateTab : IHasMenu
{
    readonly RecipesViewModel _page;

    public StateTab(RecipesViewModel page, Recipe recipe, int index, IReadOnlyCollection<string>? drawn = null)
    {
        _page = page;
        Index = index;
        var states = recipe.States!;
        var state = states[index];
        Name = state.Name;
        Title = RecipeStates.IsOnOff(recipe.Type) ? (index == 0 ? "Turning on" : "Turning off") : state.Name;
        var variant = recipe.Type == RecipeType.Variants && index > 0;
        var count = variant ? RecipeVariants.Count(state) : state.Steps.Count;
        Count = count == 0 ? "" : variant ? (count == 1 ? "1 change" : $"{count} changes") : (count == 1 ? "1 step" : $"{count} steps");
        CanTurnOff = RecipeStates.CanTurnOff(recipe.Type, index);
        var editable = RecipeStates.CanAddStates(recipe.Type);
        var isBase = recipe.Type == RecipeType.Variants && index == 0;
        HasSettings = editable && !isBase;
        CanMoveUp = editable && !isBase && index > (recipe.Type == RecipeType.Variants ? 1 : 0);
        CanMoveDown = editable && !isBase && index < states.Count - 1;
        CanDelete = editable && !isBase && states.Count > RecipeStates.MinStates(recipe.Type);
        IsOff = CanTurnOff && RecipeStates.IsOff(state);
        Detail = IsOff ? "Off, skipped" : DetailOf(recipe, states, state, index, drawn);
        if (recipe.Type == RecipeType.Deck)
        {
            Share = IsOff ? 0 : (double)(state.Weight ?? 1) / Math.Max(1, OnWeight(states));
            Drawn = drawn?.Contains(state.Name, StringComparer.OrdinalIgnoreCase) == true;
        }
    }

    /// <summary>Deck: the weights of the cards that are on, the ones a draw picks from.</summary>
    internal static int OnWeight(IEnumerable<RecipeState> cards) => cards.Where(c => !RecipeStates.IsOff(c)).Sum(c => c.Weight ?? 1);

    static string DetailOf(Recipe r, List<RecipeState> states, RecipeState st, int index, IReadOnlyCollection<string>? drawn) => r.Type switch
    {
        RecipeType.Stages when st.AfterSeconds is { } after =>
            $"Moves on to {(string.IsNullOrWhiteSpace(st.Then) ? states[(index + 1) % states.Count].Name : st.Then.Trim())} after {RecipesViewModel.ShortSeconds(after)}",
        RecipeType.Stages => "Waits for a trigger",
        RecipeType.Timeline => (st.At ?? 0) == 0 ? "At the start" : $"At {RecipesViewModel.CueTime(st.At ?? 0)}",
        RecipeType.Counter => st.At is { } goal ? $"At {RecipeStates.Number(goal)}" : "Every change",
        RecipeType.Deck => $"{100.0 * (st.Weight ?? 1) / Math.Max(1, OnWeight(states)):0}%"
            + (r.Draw != DeckDraw.Shuffle ? "" : drawn?.Contains(st.Name, StringComparer.OrdinalIgnoreCase) == true ? ", drawn" : ", in the deck"),
        RecipeType.Router when (st.Match ?? "").Split(',').Any(x => x.Trim() == "*") => "Anything else",
        RecipeType.Router => string.Join(", ", (string.IsNullOrWhiteSpace(st.Match) ? st.Name : st.Match).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)),
        RecipeType.Variants when index == 0 => "The steps every run uses",
        RecipeType.Variants => "When " + RecipeVariants.Rule(r, st),
        _ => "",
    };

    public int Index { get; }
    public string Name { get; }
    /// <summary>The row's name: the state, or Turning on and Turning off for the on and off kinds.</summary>
    public string Title { get; }
    /// <summary>What this state does, in a few words: a card's chance, a case's values, a variant's rule. Empty for none.</summary>
    public string Detail { get; }
    public bool HasDetail => Detail.Length > 0;
    /// <summary>Its steps, or for a variant the settings it changes, like "3 steps". Empty when none.</summary>
    public string Count { get; }
    /// <summary>Decks: this card's share of the draws, 0 to 1, for the little bar. Negative for the other types.</summary>
    public double Share { get; } = -1;
    public bool HasShare => Share >= 0;
    /// <summary>Shuffle decks: the card was drawn already and waits for the deck to shuffle.</summary>
    public bool Drawn { get; }
    /// <summary>Cases, variants (not Base), cards, cues and goals have an on/off switch.</summary>
    public bool CanTurnOff { get; }
    /// <summary>Switched off: the recipe skips it when it picks by itself. Setting it saves the recipe.</summary>
    public bool IsOff { get; }
    /// <summary>The row's switch shows on as true. Its command flips it and saves the recipe, which rebuilds the rows.</summary>
    public bool IsOn => !IsOff;
    public RelayCommand ToggleCommand => new(() => _page.SetStateOff(this, !IsOff), () => CanTurnOff);
    /// <summary>Double-click: the row's settings, where it has any.</summary>
    public RelayCommand EditCommand => new(() => _page.OpenStateSettings(this));
    /// <summary>The States window's row buttons. Base, and the states of the on/off kinds, have none.</summary>
    public bool HasSettings { get; }
    public bool CanMoveUp { get; }
    public bool CanMoveDown { get; }
    public bool CanDelete { get; }
    public RelayCommand MoveUpCommand => new(() => _page.MoveStateBy(this, -1), () => CanMoveUp);
    public RelayCommand MoveDownCommand => new(() => _page.MoveStateBy(this, +1), () => CanMoveDown);
    public RelayCommand DeleteCommand => new(() => _page.DeleteStateRow(this), () => CanDelete);
    public override string ToString() => Detail.Length > 0 ? $"{Title}, {Detail}" : Title;
    public IReadOnlyList<MenuEntry> BuildMenu() => _page.StateTabMenu(this);
}

public sealed partial class RecipesViewModel
{
    int _stateTab;
    string? _stateTabFor;

    public ObservableCollection<StateTab> StateTabs { get; } = new();

    /// <summary>True when the selected recipe has states: the Steps panel shows a tab per state.</summary>
    public bool HasStates => Selected is { } r && RecipeStates.HasStates(r.Recipe);

    /// <summary>Cycle and Stages recipes can add, rename, move and delete states; the on/off kinds always have On and Off.</summary>
    public bool CanAddState => Selected is { } r && RecipeStates.CanAddStates(r.Recipe.Type);

    /// <summary>True when triggers of the selected recipe can be set to do different things: the Does column shows.</summary>
    public bool HasDoes => Selected is { } r && (RecipeStates.DoesChoices(r.Recipe).Count > 0 || RecipeStates.RemembersState(r.Recipe.Type));

    /// <summary>What a state is called for this type: a stage, or a state.</summary>
    public static string StateWord(RecipeType t) => RecipeStates.Noun(t);

    /// <summary>A line under the tabs about the shown state's settings, like when a stage moves on. Empty hides it.</summary>
    public string StateNote
    {
        get
        {
            if (Selected is not { } row || !RecipeStates.HasStates(row.Recipe) || row.Recipe.States is not { } s || _stateTab >= s.Count) return "";
            var st = s[_stateTab];
            return row.Recipe.Type switch
            {
                RecipeType.Stages when st.AfterSeconds is { } after =>
                    $"Moves on to {(string.IsNullOrWhiteSpace(st.Then) ? s[(_stateTab + 1) % s.Count].Name : st.Then.Trim())} by itself after {Seconds(after)}. Right-click it in the list to change it.",
                RecipeType.Stages => "Waits here for a trigger. Right-click it in the list > Settings to make it move on by itself.",
                RecipeType.Counter when st.At is { } goal => $"Runs when the count reaches {RecipeStates.Number(goal)}, going up. Right-click it in the list > Settings to change the goal.",
                RecipeType.Counter => "Runs every time the count changes, before any goal it reaches. Right-click it in the list > Settings to give it a goal.",
                _ when RecipeStates.CanTurnOff(row.Recipe.Type, _stateTab) && RecipeStates.IsOff(st) =>
                    $"{st.Name} is off: the recipe skips it when it picks by itself. Test still runs it. Turn it on with its switch or right-click it in the list.",
                RecipeType.Deck => $"Weight {st.Weight ?? 1}: comes up about {100.0 * (st.Weight ?? 1) / Math.Max(1, StateTab.OnWeight(s)):0}% of the time{(row.Recipe.Draw == DeckDraw.Shuffle ? " while every card is still in the deck" : "")}. Right-click it in the list > Settings to change it.",
                RecipeType.Timeline => $"Runs {CueTime(st.At ?? 0)} after the start, cue {RecipeStates.CueOrder(row.Recipe).ToList().FindIndex(c => c.Index == _stateTab) + 1} of {s.Count}. Right-click it in the list > Settings to change the time.",
                RecipeType.Variants when _stateTab == 0 =>
                    "The steps every run uses. A variant changes some of their settings when its rule matches. Add one with +.",
                RecipeType.Variants =>
                    $"Used when {RecipeVariants.Rule(row.Recipe, st)}. Open a step here to change its settings for this variant only ({Plural(RecipeVariants.Count(st), "setting")} changed so far). " +
                    "The gear or a double-click on it in the list changes the rule or deletes the variant. Adding, moving or deleting steps changes Base, for every variant.",
                RecipeType.Router when (st.Match ?? "").Split(',').Any(x => x.Trim() == "*") =>
                    $"Runs for anything no case before it takes. Route on: {row.Recipe.RouteOn}. Edit recipe to change it.",
                RecipeType.Router =>
                    $"Runs when {row.Recipe.RouteOn} is {string.Join(" or ", (string.IsNullOrWhiteSpace(st.Match) ? st.Name : st.Match).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))}. The first case that matches wins. Right-click it in the list > Settings to change it.",
                _ => "",
            };
        }
    }
    public bool HasStateNote => StateNote.Length > 0;

    internal static string CueTime(double seconds) => seconds switch
    {
        0 => "right",
        < 60 => $"{seconds:0.#} s",
        _ => $"{(int)seconds / 60}:{seconds % 60:00.#}",
    };

    /// <summary>
    /// Shuffle decks: the cards drawn since the last shuffle. Once every card is drawn the next draw
    /// shuffles them all back in first, so the deck counts as full again rather than "0 of 3".
    /// </summary>
    internal IReadOnlyCollection<string> DrawnCards(Recipe r)
    {
        if (r.Type != RecipeType.Deck || r.Draw != DeckDraw.Shuffle || r.States is not { Count: > 0 } cards) return Array.Empty<string>();
        var on = cards.Where(c => !RecipeStates.IsOff(c)).ToList();
        var drawn = _s.Host.Runtime.StateBook.Drawn(r.Id).Where(n => on.Any(c => c.Name.Equals(n, StringComparison.OrdinalIgnoreCase)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return drawn.Count >= on.Count ? Array.Empty<string>() : drawn;
    }

    internal static string ShortSeconds(int s) => s % 60 == 0 && s >= 60 ? $"{s / 60} min" : $"{s} s";

    static string Plural(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";

    /// <summary>Variants: the variant tab that is shown, or null on Base and for every other type.</summary>
    internal RecipeState? ShownVariant => Selected is { Recipe: { Type: RecipeType.Variants, States: { } s } } && _stateTab > 0 && _stateTab < s.Count ? s[_stateTab] : null;

    /// <summary>The step as the shown variant runs it, with its changes put in. The step itself on any other tab.</summary>
    internal Step AsShown(Step step)
    {
        if (ShownVariant is not { } v || RecipeVariants.ChangesFor(v, step) is not { Count: > 0 } changes) return step;
        var copy = new Step { Kind = step.Kind, Enabled = step.Enabled, Weight = step.Weight, Then = step.Then, Else = step.Else, Steps = step.Steps };
        foreach (var (k, val) in step.Args) copy.Args[k] = val;
        foreach (var (k, val) in changes) copy.Args[k] = val;
        return copy;
    }

    /// <summary>The settings the shown variant changes on this step, by their names in the step editor.</summary>
    internal string ChangedHere(Step step)
    {
        if (ShownVariant is not { } v || RecipeVariants.ChangesFor(v, step) is not { Count: > 0 } changes) return "";
        var args = Catalog.Step(step.Kind)?.Args;
        return string.Join(", ", changes.Keys.Select(k => args?.FirstOrDefault(a => a.Name.Equals(k, StringComparison.OrdinalIgnoreCase))?.Label is { Length: > 0 } label ? label.ToLowerInvariant() : k));
    }

    /// <summary>
    /// Variants: the step editor opens on the step as this variant runs it. What Save changed is kept
    /// as this variant's changes; Base keeps its own settings.
    /// </summary>
    internal void EditStepForVariant(StepItem item)
    {
        if (item.Step is not { } step || Selected is not { } row || ShownVariant is not { } variant) return;
        var name = variant.Name;
        if (Cuetra.Core.Recipes.Scripting.CodeSteps.UsesCodeEditor(step.Kind))
        {
            LastResult = $"Code is the same in every variant. Pick Base in the list to change it, or put a %variable% in the code and set it per variant.";
            return;
        }
        var shown = AsShown(step);
        var dialog = NewStepEditor(Catalog.Step(step.Kind), ReferenceEquals(shown, step) ? Copy(step) : shown, isNew: false, InRandomList(row.Recipe, item.Parent), name);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        var index = _stateTab;
        var count = 0;
        ChangeSelected(r =>
        {
            if (r.States is not { } tabs || index >= tabs.Count) return;
            count = RecipeVariants.Record(tabs[index], step, dialog.Result!);
        });
        LastResult = count == 0
            ? $"{name} now uses the Base settings for {RecipesViewModel.StepTitle(step)}."
            : $"{name} changes {Plural(count, "setting")} of {RecipesViewModel.StepTitle(step)}. Base and the other variants did not change.";
    }

    /// <summary>Right-click > Back to Base: the shown variant stops changing this step.</summary>
    internal void BackToBase(StepItem item)
    {
        if (item.Step is not { } step || ShownVariant is not { } variant) return;
        var name = variant.Name;
        var index = _stateTab;
        ChangeSelected(r => { if (r.States is { } tabs && index < tabs.Count) RecipeVariants.Forget(tabs[index], step); });
        LastResult = $"{name} uses the Base settings for {RecipesViewModel.StepTitle(step)} again.";
    }

    static string Seconds(int s) => s % 60 == 0 && s >= 60 ? $"{s / 60} min" : s == 1 ? "1 second" : $"{s} seconds";

    /// <summary>The state whose steps the Steps list shows.</summary>
    public int StateTabIndex
    {
        get => _stateTab;
        set
        {
            if (value < 0 || value == _stateTab) return;
            _stateTab = value;
            Raise(nameof(StateTabIndex));
            Raise(nameof(ShownStateTab));
            Raise(nameof(TestStateText));
            Raise(nameof(StateNote));
            Raise(nameof(HasStateNote));
            Raise(nameof(IsVariantTab));
            RefreshSteps();
        }
    }

    /// <summary>The shown state's row. The list, the toggle and the dropdown pick by row: a picked position is lost when the rows are rebuilt.</summary>
    public StateTab? ShownStateTab
    {
        get => StateTabs.ElementAtOrDefault(_stateTab);
        set { if (value is not null && StateTabs.IndexOf(value) is var i and >= 0) StateTabIndex = i; }
    }

    public string TestStateText => Selected is { } r && RecipeStates.HasStates(r.Recipe) && r.Recipe.States is { } s && _stateTab < s.Count
        ? (RecipeStates.IsOnOff(r.Recipe.Type) ? (_stateTab == 0 ? "Test on" : "Test off") : "Test " + s[_stateTab].Name)
        : "Test";

    public RelayCommand? AddState { get; private set; }
    public AsyncCommand? TestState { get; private set; }

    void InitStates()
    {
        AddState = new RelayCommand(AddOrderedState);
        VariantSettings = new RelayCommand(() => { if (StateTabs.ElementAtOrDefault(_stateTab) is { } tab) OpenStateSettings(tab); });
        TestState = new AsyncCommand(TestStateAsync, ex => _ui.Post(() => LastResult = ex.Message));
        _s.Host.Runtime.StateBook.Changed += id => _ui.Post(() =>
        {
            foreach (var row in Items.Where(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase))) row.RaiseState();
            // A deck's rows say which cards are drawn, so they follow a draw.
            if (_selected is { Recipe.Type: RecipeType.Deck } shown && string.Equals(shown.Id, id, StringComparison.OrdinalIgnoreCase)) ShowStates();
        });
    }

    /// <summary>The steps the Steps list edits: the shown state's, or a normal recipe's own.</summary>
    internal List<Step> Root(Recipe r) => Root(r, _stateTab);

    internal static List<Step> Root(Recipe r, int state) =>
        RecipeStates.HasStates(r) && r.States is { Count: > 0 } s
            ? s[r.Type == RecipeType.Variants ? 0 : Math.Clamp(state, 0, s.Count - 1)].Steps // a variant shows the Base steps
            : r.Steps;

    /// <summary>Called from ShowDetails: rebuilds the tabs, keeping the shown state while the same recipe stays selected.</summary>
    void ShowStates()
    {
        StateTabs.Clear();
        if (_selected is { } row && RecipeStates.HasStates(row.Recipe))
        {
            RecipeStates.Normalize(row.Recipe);
            if (!string.Equals(_stateTabFor, row.Id, StringComparison.OrdinalIgnoreCase)) _stateTab = 0;
            _stateTab = Math.Clamp(_stateTab, 0, row.Recipe.States!.Count - 1);
            var drawn = DrawnCards(row.Recipe);
            for (var i = 0; i < row.Recipe.States!.Count; i++) StateTabs.Add(new StateTab(this, row.Recipe, i, drawn));
        }
        else _stateTab = 0;
        _stateTabFor = _selected?.Id;
        Raise(nameof(HasStates));
        Raise(nameof(HasStateList));
        Raise(nameof(HasOnOffToggle));
        Raise(nameof(ShowStateList));
        Raise(nameof(ShowStatePicker));
        Raise(nameof(ShowAddBesidePicker));
        Raise(nameof(StateListTitle));
        Raise(nameof(HasDoes));
        Raise(nameof(CanAddState));
        Raise(nameof(StateTabIndex));
        Raise(nameof(ShownStateTab));
        Raise(nameof(TestStateText));
        Raise(nameof(StateNote));
        Raise(nameof(HasStateNote));
        Raise(nameof(IsVariantTab));
    }

    /// <summary>Every type but the on and off kinds lists its states beside the Steps list.</summary>
    public bool HasStateList => Selected is { } r && RecipeStates.HasStates(r.Recipe) && !RecipeStates.IsOnOff(r.Recipe.Type);

    /// <summary>Switch, hold and momentary: two sides only, so a toggle above the steps instead of a list.</summary>
    public bool HasOnOffToggle => Selected is { } r && RecipeStates.HasStates(r.Recipe) && RecipeStates.IsOnOff(r.Recipe.Type);

    /// <summary>Below this width the list of states folds into a dropdown above the steps.</summary>
    public const double StateListMinWidth = 620;
    double _stepsWidth;

    /// <summary>How wide the Steps panel is now. The view sets it as the window changes size.</summary>
    public double StepsWidth
    {
        get => _stepsWidth;
        set
        {
            if (Math.Abs(value - _stepsWidth) < 0.5) return;
            var was = StateListNarrow;
            _stepsWidth = value;
            if (was == StateListNarrow) return;
            Raise(nameof(ShowStateList));
            Raise(nameof(ShowStatePicker));
            Raise(nameof(ShowAddBesidePicker));
        }
    }

    /// <summary>A narrow window: + sits beside the dropdown, since the list and its own + are folded away.</summary>
    public bool ShowAddBesidePicker => CanAddState && ShowStatePicker;

    bool StateListNarrow => _stepsWidth > 0 && _stepsWidth < StateListMinWidth;
    /// <summary>The list of states shows beside the steps.</summary>
    public bool ShowStateList => HasStateList && !StateListNarrow;
    /// <summary>A narrow window: the states are a dropdown above the steps instead.</summary>
    public bool ShowStatePicker => HasStateList && StateListNarrow;

    /// <summary>The line over the list of states: what they are for this type.</summary>
    public string StateListTitle => Selected?.Recipe is not { } r || !RecipeStates.HasStates(r) ? "" : r.Type switch
    {
        RecipeType.Deck => "Cards",
        RecipeType.Router => string.IsNullOrWhiteSpace(r.RouteOn) ? "Cases" : $"Cases on {r.RouteOn.Trim()}",
        RecipeType.Variants => "Variants",
        RecipeType.Timeline => "Cues",
        RecipeType.Counter => "Goals",
        RecipeType.Stages => "Stages",
        _ => "States",
    };

    /// <summary>Variants: a variant tab is shown, so the gear for its settings shows.</summary>
    public bool IsVariantTab => ShownVariant is not null;
    public RelayCommand? VariantSettings { get; private set; }

    /// <summary>Double-click on a tab: its settings, where the right-click menu has Settings.</summary>
    internal void OpenStateSettings(StateTab tab)
    {
        if (Selected is not { } row || !RecipeStates.CanAddStates(row.Recipe.Type)) return;
        if (row.Recipe.Type == RecipeType.Variants && tab.Index == 0) return; // Base has no settings
        if (row.Recipe.Type == RecipeType.Cycle) RenameState(tab); else EditState(tab);
    }

    /// <summary>What a variant can look at: this recipe's trigger variables, the usual run variables, then yours.</summary>
    IReadOnlyList<string> WatchChoices(Recipe r)
    {
        var names = r.Triggers.Select(Catalog.TriggerFor).OfType<TriggerInfo>().SelectMany(t => t.AllVariables).Select(v => $"%{v}%")
            .Concat(VariablesViewModel.BuiltIns.Select(b => $"%{b.Name}%"))
            .Concat(_s.Host.Variables.Globals.Select(g => $"%global.{g.Name}%"))
            .Concat(_s.Host.Variables.ViewerVariables.Select(v => $"%viewer.{v.Name}%"));
        return names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    void RefreshSteps()
    {
        Steps.Clear();
        if (_selected is not null) AddStepRows(Root(_selected.Recipe), 0);
        BuildNodes();
    }

    internal IReadOnlyList<MenuEntry> StateTabMenu(StateTab tab)
    {
        if (Selected is not { } row) return Array.Empty<MenuEntry>();
        var list = new List<MenuEntry>
        {
            MenuEntry.Do(TestLabel(row.Recipe, tab.Index), () => { StateTabIndex = tab.Index; TestState!.Execute(null); }, Glyphs.Play),
        };
        if (tab.CanTurnOff)
            list.Add(tab.IsOff ? MenuEntry.Do("Turn on", () => SetStateOff(tab, false), Glyphs.Play) : MenuEntry.Do("Turn off", () => SetStateOff(tab, true), ""));
        if (!RecipeStates.CanAddStates(row.Recipe.Type)) return list;
        var count = row.Recipe.States!.Count;
        var word = StateWord(row.Recipe.Type);
        if (row.Recipe.Type == RecipeType.Variants)
        {
            // Base holds the steps: it stays first, keeps its name and cannot go.
            list.AddRange(new[] { MenuEntry.Separator, MenuEntry.Do("Add variant", AddOrderedState, Glyphs.Add) });
            if (tab.Index == 0) return list;
            list.AddRange(new[]
            {
                MenuEntry.Do("Settings...", () => EditState(tab), Glyphs.Edit),
                MenuEntry.Do("Move up", () => MoveState(tab, -1), "", tab.Index > 1),
                MenuEntry.Do("Move down", () => MoveState(tab, +1), "", tab.Index < count - 1),
                MenuEntry.Do("Delete", () => DeleteState(tab), Glyphs.Delete),
            });
            return list;
        }
        list.AddRange(new[]
        {
            MenuEntry.Separator,
            MenuEntry.Do("Add " + word, AddOrderedState, Glyphs.Add),
            row.Recipe.Type == RecipeType.Cycle ? MenuEntry.Do("Rename...", () => RenameState(tab), Glyphs.Edit) : MenuEntry.Do("Settings...", () => EditState(tab), Glyphs.Edit),
            MenuEntry.Do("Move up", () => MoveState(tab, -1), "", tab.Index > 0),
            MenuEntry.Do("Move down", () => MoveState(tab, +1), "", tab.Index < count - 1),
            MenuEntry.Do("Delete", () => DeleteState(tab), Glyphs.Delete, count > RecipeStates.MinStates(row.Recipe.Type)),
        });
        return list;
    }

    static string TestLabel(Recipe r, int index) =>
        RecipeStates.IsOnOff(r.Type) ? (index == 0 ? "Test on" : "Test off") : "Test " + r.States![index].Name;

    /// <summary>Switches a case, variant, card, cue or goal on or off, and saves the recipe.</summary>
    internal void SetStateOff(StateTab tab, bool off)
    {
        if (Selected is not { } row || row.Recipe.States is not { } states || tab.Index >= states.Count || !RecipeStates.CanTurnOff(row.Recipe.Type, tab.Index)) return;
        if (RecipeStates.IsOff(states[tab.Index]) == off) return;
        var keep = _stateTab;
        ChangeSelected(r => r.States![tab.Index].Off = off ? true : null);
        _stateTab = keep;
        ShowStates();
        var word = StateWord(row.Recipe.Type);
        LastResult = off
            ? $"Turned off the {word} {tab.Name}. {row.Recipe.Name} skips it when it picks by itself; Test still runs it."
            : $"Turned on the {word} {tab.Name}.";
    }

    void AddOrderedState()
    {
        if (Selected is not { } row || !RecipeStates.CanAddStates(row.Recipe.Type)) return;
        if (row.Recipe.Type == RecipeType.Variants) { AddVariant(row); return; }
        var word = StateWord(row.Recipe.Type);
        var names = row.Recipe.States!.Select(s => s.Name).ToList();
        var dialog = new PromptDialog("Add " + word, "Name", $"{char.ToUpperInvariant(word[0])}{word[1..]} {names.Count + 1}", "Add", t => StateNameProblem(t, names));
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        var at = row.Recipe.States!.Count;
        // A new cue goes 5 seconds after the last one.
        double? cueAt = row.Recipe.Type switch
        {
            RecipeType.Timeline => Math.Min(RecipeStates.MaxCueSeconds, row.Recipe.States.Max(s => s.At ?? 0) + 5),
            // A new goal goes past the highest one by the same step as the last two, or by 10.
            RecipeType.Counter => RecipeStates.Goals(row.Recipe) is { Count: > 0 } g
                ? g[^1].Goal.At!.Value + (g.Count > 1 ? g[^1].Goal.At!.Value - g[^2].Goal.At!.Value : 10)
                : 10,
            _ => null,
        };
        ChangeSelected(r => r.States!.Add(new RecipeState { Name = dialog.Text.Trim(), At = cueAt }));
        _stateTab = at;
        LastResult = row.Recipe.Type == RecipeType.Counter
            ? $"Added the goal {dialog.Text.Trim()} at {RecipeStates.Number(cueAt ?? 0)}. Give it steps; right-click it in the list > Settings to change the number."
            : row.Recipe.Type == RecipeType.Deck
            ? $"Added the card {dialog.Text.Trim()}. Give it steps; right-click it in the list > Settings to make it come up more often."
            : row.Recipe.Type == RecipeType.Timeline
            ? $"Added the cue {dialog.Text.Trim()} at {cueAt:0.#} seconds. Give it steps; right-click it in the list > Settings to change its time."
            : row.Recipe.Type == RecipeType.Variants
            ? $"Added the variant {dialog.Text.Trim()}. It is used when {row.Recipe.RouteOn} is {dialog.Text.Trim()} (right-click it in the list > Settings for other values). Open a step while it is picked and change a setting: only this variant uses it."
            : row.Recipe.Type == RecipeType.Router
            ? $"Added the case {dialog.Text.Trim()}. Give it steps. It runs when {row.Recipe.RouteOn} is {dialog.Text.Trim()}: right-click it in the list > Settings for other values."
            : $"Added the {word} {dialog.Text.Trim()}. Give it steps, and a trigger set to Go to {dialog.Text.Trim()} if you want one.";
    }

    internal static string? StateNameProblem(string name, IEnumerable<string> others) =>
        string.IsNullOrWhiteSpace(name) ? "Type a name first."
        : others.Any(o => o.Equals(name, StringComparison.OrdinalIgnoreCase)) ? "Another state already has that name."
        : name.Equals(RecipeStates.Next, StringComparison.OrdinalIgnoreCase) || name.Equals(RecipeStates.Previous, StringComparison.OrdinalIgnoreCase)
          ? "Next and previous are what triggers use to move along, so pick another name."
        : null;

    void RenameState(StateTab tab)
    {
        if (Selected is not { } row) return;
        var others = row.Recipe.States!.Where((_, i) => i != tab.Index).Select(s => s.Name).ToList();
        var dialog = new PromptDialog("Rename state", "Name", tab.Name, "Rename", t => StateNameProblem(t, others));
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        var name = dialog.Text.Trim();
        ChangeSelected(r => RenameIn(r, tab.Name, name));
    }

    /// <summary>Triggers, Only works in and Moves on to follow a state's new name.</summary>
    static void RenameIn(Recipe r, string old, string name)
    {
        foreach (var t in r.Triggers)
        {
            if (string.Equals(t.Does?.Trim(), old, StringComparison.OrdinalIgnoreCase)) t.Does = name;
            if (RecipeStates.OnlyIn(t) is { Count: > 0 } only)
                t.OnlyIn = string.Join(", ", only.Select(n => n.Equals(old, StringComparison.OrdinalIgnoreCase) ? name : n));
        }
        foreach (var s in r.States!)
            if (string.Equals(s.Then?.Trim(), old, StringComparison.OrdinalIgnoreCase)) s.Then = name;
        r.States.First(s => s.Name.Equals(old, StringComparison.OrdinalIgnoreCase)).Name = name;
    }

    /// <summary>Variants: + opens the variant's settings straight away: its name, what it looks at, how it compares and its values.</summary>
    void AddVariant(RecipeRow row)
    {
        var states = row.Recipe.States!;
        var fresh = new RecipeState { Name = StateNameFree(states, "Variant"), Watch = states.Count > 1 ? RecipeVariants.WatchOf(row.Recipe, states[^1]) : "%input0%" };
        var dialog = new StateSettingsDialog(row.Recipe, -1, fresh, WatchChoices(row.Recipe)) { Variables = Panel() };
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        var at = states.Count;
        ChangeSelected(r => r.States!.Add(new RecipeState { Name = dialog.Name, Watch = dialog.WatchValue, How = dialog.HowValue, Match = dialog.MatchValue }));
        _stateTab = at;
        var added = _s.Host.Runtime.Find(row.Id)?.States is { } now && at < now.Count ? now[at] : null;
        LastResult = $"Added the variant {dialog.Name}. It is used when {(added is null ? "its rule matches" : RecipeVariants.Rule(row.Recipe, added))}. Open a step while it is picked and change a setting: only this variant uses it.";
    }

    static string StateNameFree(List<RecipeState> states, string word)
    {
        for (var n = states.Count; ; n++)
            if (!states.Any(s => s.Name.Equals($"{word} {n}", StringComparison.OrdinalIgnoreCase))) return $"{word} {n}";
    }

    void EditState(StateTab tab)
    {
        if (Selected is not { } row) return;
        var dialog = new StateSettingsDialog(row.Recipe, tab.Index, watchChoices: row.Recipe.Type == RecipeType.Variants ? WatchChoices(row.Recipe) : null)
        {
            Variables = row.Recipe.Type == RecipeType.Variants ? Panel() : null,
        };
        _ui.ShowDialog(dialog);
        if (dialog.OtherPicked) { DeleteState(tab); return; }
        if (!dialog.Accepted) return;
        ChangeSelected(r =>
        {
            if (!dialog.Name.Equals(tab.Name, StringComparison.Ordinal)) RenameIn(r, tab.Name, dialog.Name);
            var st = r.States![tab.Index];
            if (r.Type == RecipeType.Stages) { st.AfterSeconds = dialog.After; st.Then = dialog.Then; }
            if (RecipeStates.PicksByValue(r.Type)) st.Match = dialog.MatchValue;
            if (r.Type == RecipeType.Variants) { st.Watch = dialog.WatchValue; st.How = dialog.HowValue; }
            if (r.Type == RecipeType.Deck) st.Weight = dialog.WeightValue;
            if (r.Type == RecipeType.Counter) st.At = dialog.GoalValue;
            if (r.Type == RecipeType.Timeline)
            {
                st.At = dialog.CueAt;
                // Cue tabs stay in time order.
                r.States = RecipeStates.CueOrder(r).Select(c => c.Cue).ToList();
            }
        });
        _stateTab = row.Recipe.Type == RecipeType.Timeline ? Math.Max(0, _s.Host.Runtime.Find(row.Id)?.States?.FindIndex(s => s.Name == dialog.Name) ?? tab.Index) : tab.Index;
    }

    internal void MoveStateBy(StateTab tab, int by) => MoveState(tab, by);
    internal void DeleteStateRow(StateTab tab) => DeleteState(tab);

    RecipeStatesWindow? _statesWindow;

    /// <summary>Opens the States window for the selected recipe, or brings it to the front.</summary>
    public RelayCommand OpenStatesWindow => new(() =>
    {
        _statesWindow ??= new RecipeStatesWindow(this);
        _ui.ShowWindow(_statesWindow, RecipeStatesWindow.WindowTitle, 980, 680, () => _statesWindow = null);
    });

    void MoveState(StateTab tab, int by)
    {
        var to = tab.Index + by;
        ChangeSelected(r =>
        {
            if (to < 0 || to >= r.States!.Count) return;
            var s = r.States[tab.Index];
            r.States.RemoveAt(tab.Index);
            r.States.Insert(to, s);
        });
        _stateTab = Math.Max(0, to);
    }

    void DeleteState(StateTab tab)
    {
        if (Selected is not { } row || row.Recipe.States!.Count <= RecipeStates.MinStates(row.Recipe.Type)) return;
        var steps = row.Recipe.States[tab.Index].Steps.Count;
        var used = row.Recipe.Triggers.Count(t => string.Equals(t.Does?.Trim(), tab.Name, StringComparison.OrdinalIgnoreCase));
        var why = (steps > 0 ? $" and its {steps} step(s)" : "") + (used > 0 ? $". {used} trigger(s) set to go to it will go to the next state instead" : "");
        var word = StateWord(row.Recipe.Type);
        ConfirmThen("Delete " + word, $"Delete the {word} {tab.Name}{why}?", () =>
        {
            ChangeSelected(r =>
            {
                foreach (var t in r.Triggers)
                {
                    if (string.Equals(t.Does?.Trim(), tab.Name, StringComparison.OrdinalIgnoreCase)) t.Does = null;
                    if (RecipeStates.OnlyIn(t) is { Count: > 0 } only)
                    {
                        var left = only.Where(n => !n.Equals(tab.Name, StringComparison.OrdinalIgnoreCase)).ToList();
                        t.OnlyIn = left.Count == 0 ? null : string.Join(", ", left);
                    }
                }
                foreach (var s in r.States!)
                    if (string.Equals(s.Then?.Trim(), tab.Name, StringComparison.OrdinalIgnoreCase)) s.Then = null;
                r.States!.RemoveAt(tab.Index);
            });
            _stateTab = Math.Max(0, tab.Index - 1);
        });
    }

    async Task TestStateAsync()
    {
        if (Selected is not { } row || !RecipeStates.HasStates(row.Recipe)) return;
        var name = row.Recipe.States![Math.Clamp(_stateTab, 0, row.Recipe.States.Count - 1)].Name;
        var result = await _s.Host.Runtime.SetStateAsync(row.Id, name, simulated: true,
            new Dictionary<string, object?> { [RecipeStates.TestVariable] = true });
        _ui.Post(() => LastResult = result.Success
            ? $"Tested {name}: {result.StepsRun} step(s) ran, simulated. Nothing reached chat or OBS, and the real state did not change."
            : $"Testing {row.Name} going to {name} failed: {result.Error}");
    }

    /// <summary>The pill in the Recipes list: flips a switch, moves a cycle on. This runs the steps for real.</summary>
    internal void FlipState(RecipeRow row)
    {
        if (!RecipeStates.HasStates(row.Recipe)) return;
        var does = row.Recipe.Type == RecipeType.Counter ? RecipeStates.Add
            : row.Recipe.Type == RecipeType.Deck ? RecipeStates.DrawCard
            : row.Recipe.Type == RecipeType.Timeline ? (_s.Host.Runtime.IsTimelineRunning(row.Id) ? RecipeStates.Stop : RecipeStates.Start)
            : RecipeStates.IsOnOff(row.Recipe.Type) ? RecipeStates.Flip : RecipeStates.Next;
        _ = _s.Host.Runtime.SetStateAsync(row.Id, does).ContinueWith(t => _ui.Post(() =>
        {
            if (t.Result is { Success: false } r) LastResult = $"{row.Name}: {r.Error}";
        }), TaskScheduler.Default);
    }

    internal string DoesText(Trigger t)
    {
        if (Selected is not { } row || !HasDoes) return "";
        var does = string.IsNullOrWhiteSpace(t.Does) ? RecipeStates.DefaultDoes(row.Recipe.Type) : t.Does.Trim();
        var label = RecipeStates.DoesChoices(row.Recipe).FirstOrDefault(c => c.Value.Equals(does, StringComparison.OrdinalIgnoreCase)).Label ?? does;
        return RecipeStates.OnlyIn(t) is { Count: > 0 } only ? $"{label}, only in {string.Join(" or ", only)}" : label;
    }

    internal string? StateOf(Recipe r) => r.Type switch
    {
        RecipeType.Timeline => _s.Host.Runtime.IsTimelineRunning(r.Id) ? "Running" : null,
        RecipeType.Counter => RecipeStates.Goals(r).FirstOrDefault(g => g.Goal.At > _s.Host.Runtime.StateBook.Count(r.Id)).Goal is { } next
            ? $"{RecipeStates.Number(_s.Host.Runtime.StateBook.Count(r.Id))} of {RecipeStates.Number(next.At!.Value)}"
            : RecipeStates.Number(_s.Host.Runtime.StateBook.Count(r.Id)),
        RecipeType.Deck when r.Draw == DeckDraw.Shuffle && r.States is { Count: > 0 } cards =>
            cards.Count(c => !RecipeStates.IsOff(c)) is var on and > 0 ? $"{on - DrawnCards(r).Count} of {on}" : "All off",
        RecipeType.Deck => _s.Host.Runtime.StateBook.Saved(r.Id) is { } last ? "Drew " + last : "Not drawn yet",
        _ when RecipeStates.RemembersState(r.Type) => _s.Host.Runtime.StateBook.NameOf(r) ?? "Not started",
        _ => null,
    };

    /// <summary>The Does choices for a trigger of the selected recipe, as menu entries.</summary>
    internal IEnumerable<MenuEntry> DoesMenu(TriggerItem item)
    {
        if (Selected is not { } row || !HasDoes) return Array.Empty<MenuEntry>();
        var current = string.IsNullOrWhiteSpace(item.Trigger.Does) ? RecipeStates.DefaultDoes(row.Recipe.Type) : item.Trigger.Does.Trim();
        var entries = RecipeStates.DoesChoices(row.Recipe)
            .Select(c => MenuEntry.Check(c.Label, c.Value.Equals(current, StringComparison.OrdinalIgnoreCase),
                () => ChangeSelected(_ => item.Trigger.Does = c.Value.Equals(RecipeStates.DefaultDoes(row.Recipe.Type), StringComparison.OrdinalIgnoreCase) ? null : c.Value)))
            .ToArray();
        var list = new List<MenuEntry>();
        if (entries.Length > 0) list.Add(MenuEntry.Sub("Does", null, entries));
        if (RecipeStates.RemembersState(row.Recipe.Type))
        {
            var only = RecipeStates.OnlyIn(item.Trigger);
            var word = StateWord(row.Recipe.Type);
            var choices = new List<MenuEntry> { MenuEntry.Check("Any " + word, only.Count == 0, () => ChangeSelected(_ => item.Trigger.OnlyIn = null)), MenuEntry.Separator };
            choices.AddRange(row.Recipe.States!.Select(s => MenuEntry.Check(s.Name, only.Contains(s.Name, StringComparer.OrdinalIgnoreCase), () => ChangeSelected(_ =>
            {
                // Each name toggles in or out of the list, kept in the order of the states.
                var now = RecipeStates.OnlyIn(item.Trigger).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (!now.Remove(s.Name)) now.Add(s.Name);
                var ordered = row.Recipe.States!.Select(x => x.Name).Where(now.Contains).ToList();
                item.Trigger.OnlyIn = ordered.Count == 0 ? null : string.Join(", ", ordered);
            }))));
            list.Add(MenuEntry.Sub("Only works in", null, choices.ToArray()));
        }
        list.Add(MenuEntry.Separator);
        return list;
    }

    /// <summary>
    /// Momentary: a start trigger brings its end trigger along, set to turn it off, so the pair is
    /// ready without a second trip to the Add menu.
    /// </summary>
    IEnumerable<Trigger> MomentaryPair(TriggerInfo info, Trigger trigger)
    {
        yield return trigger;
        if (Selected is not { Recipe.Type: RecipeType.Momentary } row || RecipeStates.PartnerOf(info) is not { } end) yield break;
        if (row.Recipe.Triggers.Any(t => string.Equals(t.Type, end.Type, StringComparison.OrdinalIgnoreCase) && string.Equals(t.Source, end.Source, StringComparison.OrdinalIgnoreCase))) yield break;
        trigger.Does = RecipeStates.TurnOn;
        var partner = end.Create();
        partner.Does = RecipeStates.TurnOff;
        yield return partner;
    }
}
