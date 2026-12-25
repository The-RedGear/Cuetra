using System.Collections.ObjectModel;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>A tab over the Steps list of a switch, cycle, hold or momentary recipe: one per state.</summary>
public sealed class StateTab : IHasMenu
{
    readonly RecipesViewModel _page;

    public StateTab(RecipesViewModel page, Recipe recipe, int index)
    {
        _page = page;
        Index = index;
        var state = recipe.States![index];
        Name = state.Name;
        var count = state.Steps.Count;
        var label = RecipeStates.IsOnOff(recipe.Type) ? (index == 0 ? "Turning on" : "Turning off") : state.Name;
        Title = count == 0 ? label : $"{label}  {count}";
    }

    public int Index { get; }
    public string Name { get; }
    public string Title { get; }
    public override string ToString() => Title;
    public IReadOnlyList<MenuEntry> BuildMenu() => _page.StateTabMenu(this);
}

public sealed partial class RecipesViewModel
{
    int _stateTab;
    string? _stateTabFor;

    public ObservableCollection<StateTab> StateTabs { get; } = new();

    /// <summary>True when the selected recipe has states: the Steps panel shows a tab per state.</summary>
    public bool HasStates => Selected is { } r && RecipeStates.HasStates(r.Recipe);

    /// <summary>Cycle recipes can add, rename, move and delete states; the on/off kinds always have On and Off.</summary>
    public bool CanAddState => Selected is { } r && r.Recipe.Type == RecipeType.Cycle;

    /// <summary>The state whose steps the Steps list shows.</summary>
    public int StateTabIndex
    {
        get => _stateTab;
        set
        {
            if (value < 0 || value == _stateTab) return;
            _stateTab = value;
            Raise(nameof(StateTabIndex));
            Raise(nameof(TestStateText));
            RefreshSteps();
        }
    }

    public string TestStateText => Selected is { } r && RecipeStates.HasStates(r.Recipe) && r.Recipe.States is { } s && _stateTab < s.Count
        ? (RecipeStates.IsOnOff(r.Recipe.Type) ? (_stateTab == 0 ? "Test on" : "Test off") : "Test " + s[_stateTab].Name)
        : "Test";

    public RelayCommand? AddState { get; private set; }
    public AsyncCommand? TestState { get; private set; }

    void InitStates()
    {
        AddState = new RelayCommand(AddCycleState);
        TestState = new AsyncCommand(TestStateAsync, ex => _ui.Post(() => LastResult = ex.Message));
        _s.Host.Runtime.StateBook.Changed += id => _ui.Post(() =>
        {
            foreach (var row in Items.Where(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase))) row.RaiseState();
        });
    }

    /// <summary>The steps the Steps list edits: the shown state's, or a normal recipe's own.</summary>
    internal List<Step> Root(Recipe r) => Root(r, _stateTab);

    internal static List<Step> Root(Recipe r, int state) =>
        RecipeStates.HasStates(r) && r.States is { Count: > 0 } s ? s[Math.Clamp(state, 0, s.Count - 1)].Steps : r.Steps;

    /// <summary>Called from ShowDetails: rebuilds the tabs, keeping the shown state while the same recipe stays selected.</summary>
    void ShowStates()
    {
        StateTabs.Clear();
        if (_selected is { } row && RecipeStates.HasStates(row.Recipe))
        {
            RecipeStates.Normalize(row.Recipe);
            if (!string.Equals(_stateTabFor, row.Id, StringComparison.OrdinalIgnoreCase)) _stateTab = 0;
            _stateTab = Math.Clamp(_stateTab, 0, row.Recipe.States!.Count - 1);
            for (var i = 0; i < row.Recipe.States!.Count; i++) StateTabs.Add(new StateTab(this, row.Recipe, i));
        }
        else _stateTab = 0;
        _stateTabFor = _selected?.Id;
        Raise(nameof(HasStates));
        Raise(nameof(CanAddState));
        Raise(nameof(StateTabIndex));
        Raise(nameof(TestStateText));
    }

    void RefreshSteps()
    {
        Steps.Clear();
        if (_selected is not null) AddStepRows(Root(_selected.Recipe), 0);
    }

    internal IReadOnlyList<MenuEntry> StateTabMenu(StateTab tab)
    {
        if (Selected is not { } row) return Array.Empty<MenuEntry>();
        var list = new List<MenuEntry>
        {
            MenuEntry.Do(TestLabel(row.Recipe, tab.Index), () => { StateTabIndex = tab.Index; TestState!.Execute(null); }, Glyphs.Play),
        };
        if (row.Recipe.Type != RecipeType.Cycle) return list;
        var count = row.Recipe.States!.Count;
        list.AddRange(new[]
        {
            MenuEntry.Separator,
            MenuEntry.Do("Add state", AddCycleState, Glyphs.Add),
            MenuEntry.Do("Rename...", () => RenameState(tab), Glyphs.Edit),
            MenuEntry.Do("Move left", () => MoveState(tab, -1), "", tab.Index > 0),
            MenuEntry.Do("Move right", () => MoveState(tab, +1), "", tab.Index < count - 1),
            MenuEntry.Do("Delete", () => DeleteState(tab), Glyphs.Delete, count > 2),
        });
        return list;
    }

    static string TestLabel(Recipe r, int index) =>
        RecipeStates.IsOnOff(r.Type) ? (index == 0 ? "Test on" : "Test off") : "Test " + r.States![index].Name;

    void AddCycleState()
    {
        if (Selected is not { Recipe.Type: RecipeType.Cycle } row) return;
        var names = row.Recipe.States!.Select(s => s.Name).ToList();
        var dialog = new PromptDialog("Add state", "Name", $"State {names.Count + 1}", "Add", t => StateNameProblem(t, names));
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        var at = row.Recipe.States!.Count;
        ChangeSelected(r => r.States!.Add(new RecipeState { Name = dialog.Text.Trim() }));
        _stateTab = at;
        LastResult = $"Added the state {dialog.Text.Trim()}. Give it steps, and a trigger set to Go to {dialog.Text.Trim()} if you want one.";
    }

    static string? StateNameProblem(string name, IEnumerable<string> others) =>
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
        ChangeSelected(r =>
        {
            // Triggers set to go to it follow the new name.
            foreach (var t in r.Triggers.Where(t => string.Equals(t.Does?.Trim(), tab.Name, StringComparison.OrdinalIgnoreCase))) t.Does = name;
            r.States![tab.Index].Name = name;
        });
    }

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
        if (Selected is not { } row || row.Recipe.States!.Count <= 2) return;
        var steps = row.Recipe.States[tab.Index].Steps.Count;
        var used = row.Recipe.Triggers.Count(t => string.Equals(t.Does?.Trim(), tab.Name, StringComparison.OrdinalIgnoreCase));
        var why = (steps > 0 ? $" and its {steps} step(s)" : "") + (used > 0 ? $". {used} trigger(s) set to go to it will go to the next state instead" : "");
        ConfirmThen("Delete state", $"Delete the state {tab.Name}{why}?", () =>
        {
            ChangeSelected(r =>
            {
                foreach (var t in r.Triggers.Where(t => string.Equals(t.Does?.Trim(), tab.Name, StringComparison.OrdinalIgnoreCase))) t.Does = null;
                r.States!.RemoveAt(tab.Index);
            });
            _stateTab = Math.Max(0, tab.Index - 1);
        });
    }

    async Task TestStateAsync()
    {
        if (Selected is not { } row || !RecipeStates.HasStates(row.Recipe)) return;
        var name = row.Recipe.States![Math.Clamp(_stateTab, 0, row.Recipe.States.Count - 1)].Name;
        var result = await _s.Host.Runtime.SetStateAsync(row.Id, name, simulated: true);
        _ui.Post(() => LastResult = result.Success
            ? $"Tested {row.Name} going to {name}: {result.StepsRun} step(s), simulated, so nothing reached chat or OBS and the saved state did not change."
            : $"Testing {row.Name} going to {name} failed: {result.Error}");
    }

    /// <summary>The pill in the Recipes list: flips a switch, moves a cycle on. This runs the steps for real.</summary>
    internal void FlipState(RecipeRow row)
    {
        if (!RecipeStates.HasStates(row.Recipe)) return;
        var does = RecipeStates.IsOnOff(row.Recipe.Type) ? RecipeStates.Flip : RecipeStates.Next;
        _ = _s.Host.Runtime.SetStateAsync(row.Id, does).ContinueWith(t => _ui.Post(() =>
        {
            if (t.Result is { Success: false } r) LastResult = $"{row.Name}: {r.Error}";
        }), TaskScheduler.Default);
    }

    internal string DoesText(Trigger t)
    {
        if (Selected is not { } row || !RecipeStates.HasStates(row.Recipe)) return "";
        var does = string.IsNullOrWhiteSpace(t.Does) ? RecipeStates.DefaultDoes(row.Recipe.Type) : t.Does.Trim();
        return RecipeStates.DoesChoices(row.Recipe).FirstOrDefault(c => c.Value.Equals(does, StringComparison.OrdinalIgnoreCase)).Label ?? does;
    }

    internal string? StateOf(Recipe r) => RecipeStates.HasStates(r)
        ? _s.Host.Runtime.StateBook.NameOf(r) ?? "Not started"
        : null;

    /// <summary>The Does choices for a trigger of the selected recipe, as menu entries.</summary>
    internal IEnumerable<MenuEntry> DoesMenu(TriggerItem item)
    {
        if (Selected is not { } row || !RecipeStates.HasStates(row.Recipe)) return Array.Empty<MenuEntry>();
        var current = string.IsNullOrWhiteSpace(item.Trigger.Does) ? RecipeStates.DefaultDoes(row.Recipe.Type) : item.Trigger.Does.Trim();
        var entries = RecipeStates.DoesChoices(row.Recipe)
            .Select(c => MenuEntry.Check(c.Label, c.Value.Equals(current, StringComparison.OrdinalIgnoreCase),
                () => ChangeSelected(_ => item.Trigger.Does = c.Value.Equals(RecipeStates.DefaultDoes(row.Recipe.Type), StringComparison.OrdinalIgnoreCase) ? null : c.Value)))
            .ToArray();
        return new[] { MenuEntry.Sub("Does", null, entries), MenuEntry.Separator };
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
