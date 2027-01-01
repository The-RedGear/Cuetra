using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>How the Recipes list is sorted. Your order is the order you drag things into, and the default.</summary>
public enum RecipeSort { Manual, Name, TriggerCount, TriggerType, Queue, Enabled }

/// <summary>
/// Ordering on the Recipes page: sorting, dragging recipes, folders and groups into place (and
/// between groups), dragging triggers and steps, and making folders.
/// </summary>
public sealed partial class RecipesViewModel : IDragRows
{
    public static readonly IReadOnlyList<string> SortNames = new[] { "Your order", "Name", "Number of triggers", "Trigger type", "Queue", "On / off" };

    RecipeSort _sort;
    bool _sortDescending;

    public RelayCommand NewFolderCommand { get; private set; } = null!;
    public RelayCommand ToggleSortDirection { get; private set; } = null!;

    void InitOrdering()
    {
        _sort = (RecipeSort)(int)(_layout?.Get("recipes.sort", 0, 0, SortNames.Count - 1) ?? 0);
        _sortDescending = (_layout?.Get("recipes.sortDesc", 0, 0, 1) ?? 0) > 0;
        NewFolderCommand = new RelayCommand(() => NewFolderWithDialog(Selected?.Group, null));
        ToggleSortDirection = new RelayCommand(() => SortDescending = !SortDescending);
    }

    public int SortIndex
    {
        get => (int)_sort;
        set
        {
            if (value < 0 || value >= SortNames.Count || value == (int)_sort) return;
            _sort = (RecipeSort)value;
            _layout?.Set("recipes.sort", value);
            _layout?.Save();
            Raise();
            Raise(nameof(CanReorder));
            Raise(nameof(SortHint));
            Raise(nameof(HasSortDirection));
            Raise(nameof(SortLabel));
            Rebuild();
        }
    }

    public RecipeSort Sort { get => _sort; set => SortIndex = (int)value; }

    public bool SortDescending
    {
        get => _sortDescending;
        set
        {
            if (!Set(ref _sortDescending, value)) return;
            _layout?.Set("recipes.sortDesc", value ? 1 : 0);
            _layout?.Save();
            Raise(nameof(SortDirectionGlyph));
            Raise(nameof(SortLabel));
            Rebuild();
        }
    }

    /// <summary>Your order has no direction; the arrow only shows for the other sorts.</summary>
    public bool HasSortDirection => _sort != RecipeSort.Manual;

    public string SortDirectionGlyph => _sortDescending ? "" : ""; // down / up arrow

    /// <summary>Recipes can be dragged only in your own order and with no filter, so what you see is what is saved.</summary>
    public bool CanReorder => _sort == RecipeSort.Manual && _filter.Trim().Length == 0;

    public string SortHint => _sort == RecipeSort.Manual
        ? "Your order: drag the dots at the left of a row to move it."
        : $"Sorted by {SortNames[(int)_sort].ToLowerInvariant()}. Pick Your order to drag recipes into place.";

    IEnumerable<RecipeRow> Sorted(IEnumerable<RecipeRow> rows)
    {
        if (_sort == RecipeSort.Manual) return rows;
        Func<RecipeRow, IComparable> key = _sort switch
        {
            RecipeSort.TriggerCount => r => r.TriggerCount,
            RecipeSort.TriggerType => r => r.Recipe.Triggers.Count == 0 ? "~" : Catalog.TriggerFor(r.Recipe.Triggers[0])?.Title ?? r.TriggerSummary,
            RecipeSort.Queue => r => r.Queue.ToLowerInvariant(),
            RecipeSort.Enabled => r => r.Enabled ? 0 : 1,
            _ => r => r.Name.ToLowerInvariant(),
        };
        var ordered = _sortDescending ? rows.OrderByDescending(key) : rows.OrderBy(key);
        return ordered.ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Groups and folders follow your order, except when sorting by name.</summary>
    IEnumerable<string> SortedNames(IEnumerable<string> names)
    {
        if (_sort != RecipeSort.Name) return names;
        return _sortDescending ? names.OrderByDescending(n => n, StringComparer.OrdinalIgnoreCase) : names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase);
    }

    // ------------------------------------------------------------------ dragging

    public bool CanDrag(object row) => row switch
    {
        RecipeRow or RecipeFolderRow => CanReorder,
        RecipeGroupRow g => CanReorder && g.Key.Length > 0,
        TriggerItem => true,
        StepItem s => s.IsStep,
        _ => false,
    };

    public DropPlace? DropAt(object dragged, object target, DropPlace wanted)
    {
        if (ReferenceEquals(dragged, target)) return null;
        switch (dragged)
        {
            case RecipeRow when !CanReorder:
                return null;
            case RecipeRow:
                return target switch
                {
                    RecipeRow => wanted == DropPlace.Into ? DropPlace.After : wanted,
                    RecipeFolderRow or RecipeGroupRow => DropPlace.Into,
                    _ => null,
                };
            case RecipeFolderRow f when CanReorder:
                return target switch
                {
                    RecipeFolderRow t when Same(t.Group, f.Group) => wanted == DropPlace.Into ? DropPlace.After : wanted,
                    RecipeGroupRow g when g.Key.Length > 0 && !Same(g.Key, f.Group) => DropPlace.Into,
                    _ => null,
                };
            case RecipeGroupRow g when CanReorder && g.Key.Length > 0:
                if (target is not RecipeGroupRow tg || tg.Key.Length == 0) return null;
                return wanted == DropPlace.Into ? DropPlace.After : wanted;
            case TriggerItem:
                return target is TriggerItem ? (wanted == DropPlace.Into ? DropPlace.After : wanted) : null;
            case StepItem { Step: { } step }:
                if (target is not StepItem t2) return null;
                if (t2.Step is not null && Contains(step, t2.Step)) return null;  // not into itself
                if (Owns(step, t2.Parent)) return null;
                if (t2.Step is null) return DropPlace.Into;   // a True/False line or an empty group: into it
                if (wanted == DropPlace.Into)
                    return Catalog.Step(t2.Step.Kind)?.Children == StepChildren.Inside ? DropPlace.Into : DropPlace.After;
                return wanted;
        }
        return null;
    }

    public void Drop(object dragged, object target, DropPlace place)
    {
        if (DropAt(dragged, target, place) is not { } at) return;
        switch (dragged)
        {
            case RecipeRow r: DropRecipe(r, target, at); break;
            case RecipeFolderRow f: DropFolder(f, target, at); break;
            case RecipeGroupRow g: DropGroup(g, (RecipeGroupRow)target, at); break;
            case TriggerItem t: DropTrigger(t, (TriggerItem)target, at); break;
            case StepItem s: DropStep(s, (StepItem)target, at); break;
        }
    }

    void DropRecipe(RecipeRow row, object target, DropPlace at)
    {
        string group, folder;
        string? anchor = null;
        switch (target)
        {
            case RecipeRow t: group = t.Group; folder = t.Folder; anchor = t.Id; break;
            case RecipeFolderRow f: group = f.Group; folder = f.Name; break;
            case RecipeGroupRow g: group = g.Key; folder = ""; break;
            default: return;
        }

        var order = _all.Where(r => Same(r.Group, group) && r.Id != row.Id).Select(r => r.Id).ToList();
        int index;
        if (anchor is not null)
            index = order.IndexOf(anchor) + (at == DropPlace.After ? 1 : 0);
        else if (target is RecipeFolderRow)
        {
            // At the end of the folder.
            var last = _all.LastOrDefault(r => Same(r.Group, group) && Same(r.Folder, folder) && r.Id != row.Id);
            index = last is null ? order.Count : order.IndexOf(last.Id) + 1;
        }
        else index = 0; // top of the group, out of any folder
        order.Insert(Math.Clamp(index, 0, order.Count), row.Id);

        var moved = !Same(row.Group, group) || !Same(row.Folder, folder);
        Act(() =>
        {
            if (moved)
            {
                if (group.Length > 0) { EnsureGroup(group); TrySaveGroups(); }
                row.Recipe.Group = group.Length == 0 ? null : group;
                row.Recipe.Folder = folder.Length == 0 ? null : folder;
                _s.Host.Store.Save(row.Recipe);
            }
            _s.Host.Store.Reorder(group.Length == 0 ? null : group, order);
            if (moved) LastResult = $"Moved {row.Name} to {(group.Length == 0 ? "No category" : group)}{(folder.Length > 0 ? " > " + folder : "")}.";
        }, reload: true);
    }

    void DropFolder(RecipeFolderRow folder, object target, DropPlace at)
    {
        if (target is RecipeFolderRow t)
        {
            var g = EnsureGroup(folder.Group);
            // Folders that only exist in recipes join the saved list in the order they are shown.
            foreach (var shown in Rows.OfType<RecipeFolderRow>().Where(x => Same(x.Group, folder.Group))) EnsureFolder(shown.Group, shown.Name);
            var moving = EnsureFolder(folder.Group, folder.Name);
            EnsureFolder(t.Group, t.Name);
            g.Folders!.Remove(moving);
            var i = g.Folders.FindIndex(x => Same(x.Name, t.Name));
            g.Folders.Insert(at == DropPlace.After ? i + 1 : i, moving);
            TrySaveGroups();
            Rebuild();
            return;
        }
        if (target is not RecipeGroupRow to) return;
        Act(() =>
        {
            var state = EnsureFolder(folder.Group, folder.Name);
            var moved = EnsureFolder(to.Key, folder.Name);
            (moved.Collapsed, moved.Icon, moved.Color) = (state.Collapsed, state.Icon, state.Color);
            EnsureGroup(folder.Group).Folders!.Remove(state);
            TrySaveGroups();
            foreach (var r in InFolder(folder.Group, folder.Name).ToList())
            {
                r.Recipe.Group = to.Key;
                _s.Host.Store.Save(r.Recipe);
            }
            LastResult = $"Moved the folder {folder.Name} to {to.Key}.";
        }, reload: true);
    }

    void DropGroup(RecipeGroupRow group, RecipeGroupRow target, DropPlace at)
    {
        var moving = EnsureGroup(group.Key);
        EnsureGroup(target.Key);
        _groups.Remove(moving);
        var i = _groups.FindIndex(x => Same(x.Name, target.Key));
        _groups.Insert(at == DropPlace.After ? i + 1 : i, moving);
        TrySaveGroups();
        Rebuild();
    }

    void DropTrigger(TriggerItem item, TriggerItem target, DropPlace at) => ChangeSelected(r =>
    {
        r.Triggers.Remove(item.Trigger);
        var i = r.Triggers.IndexOf(target.Trigger);
        r.Triggers.Insert(at == DropPlace.After ? i + 1 : i, item.Trigger);
    });

    void DropStep(StepItem item, StepItem target, DropPlace at) => ChangeSelected(_ =>
    {
        var step = item.Step!;
        item.Parent.Remove(step);
        if (target.Step is null) { target.Parent.Add(step); return; }
        if (at == DropPlace.Into) { (target.Step.Steps ??= new()).Add(step); return; }
        var i = target.Parent.IndexOf(target.Step!);
        target.Parent.Insert(at == DropPlace.After ? i + 1 : i, step);
    });

    /// <summary>True when inner is step itself or anywhere inside it.</summary>
    static bool Contains(Step step, Step inner)
    {
        if (ReferenceEquals(step, inner)) return true;
        foreach (var kids in new[] { step.Then, step.Else, step.Steps })
            if (kids is not null && kids.Any(k => Contains(k, inner))) return true;
        return false;
    }

    /// <summary>True when the list is one of the step's own lists, or inside one.</summary>
    static bool Owns(Step step, List<Step> list)
    {
        foreach (var kids in new[] { step.Then, step.Else, step.Steps })
        {
            if (kids is null) continue;
            if (ReferenceEquals(kids, list) || kids.Any(k => Owns(k, list))) return true;
        }
        return false;
    }

    static bool Same(string? a, string? b) => string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ toolbar menus

    /// <summary>Each kind of recipe's icon, for the New menu.</summary>
    public static string TypeGlyph(RecipeType t) => t switch
    {
        RecipeType.Switch => "\uE7E8",     // power
        RecipeType.Cycle => "\uE8EE",      // repeat
        RecipeType.Hold => "\uE916",       // stopwatch
        RecipeType.Momentary => "\uE768",  // play, while it lasts
        RecipeType.Stages => "\uE8FD",     // a list of stages
        RecipeType.Router => "\uE8AB",     // arrows that split
        RecipeType.Timeline => "\uE823",   // clock
        RecipeType.Deck => "\uE8B1",       // shuffle
        RecipeType.Counter => "\uE8EF",    // calculator
        RecipeType.Variants => "\uE9E9",   // sliders: the same steps, other settings
        _ => Glyphs.Recipes,
    };

    /// <summary>The New button itself: a normal recipe where the selected one is.</summary>
    public RelayCommand NewRecipe => _newRecipe ??= new RelayCommand(() => AddRecipe(Selected?.Group, Selected?.Folder is { Length: > 0 } f ? f : null));
    RelayCommand? _newRecipe;

    /// <summary>
    /// The arrow beside New: every kind of recipe in one list, each with a ? that says what it does,
    /// then a category and a folder.
    /// </summary>
    public IReadOnlyList<MenuEntry> NewMenu()
    {
        string? Folder() => Selected?.Folder is { Length: > 0 } f ? f : null;
        var list = Enum.GetValues<RecipeType>()
            .Select(t => MenuEntry.Explained(t == RecipeType.Normal ? "Recipe" : RecipeStates.Title(t), () => AddRecipe(Selected?.Group, Folder(), t),
                TypeGlyph(t), RecipeStates.Describe(t)))
            .ToList();
        list.Add(MenuEntry.Separator);
        list.Add(MenuEntry.Do("Category", () => NewGroup(), Glyphs.Category));
        list.Add(MenuEntry.Do("Folder", () => NewFolderWithDialog(Selected?.Group, null), Glyphs.NewFolder));
        return list;
    }

    /// <summary>The Tools drop-down: sorting, folding, and the files underneath.</summary>
    public IReadOnlyList<MenuEntry> ToolsMenu()
    {
        var sort = SortNames.Select((n, i) => MenuEntry.Check(n, SortIndex == i, () => SortIndex = i)).ToList();
        sort.Add(MenuEntry.Separator);
        sort.Add(new MenuEntry("Reverse", new RelayCommand(() => SortDescending = !SortDescending, () => HasSortDirection), null, SortDescending));
        return new[]
        {
            MenuEntry.Sub("Sort by", Glyphs.Sort, sort.ToArray()),
            MenuEntry.Separator,
            MenuEntry.Do("Collapse all", () => SetAllCollapsed(true)),
            MenuEntry.Do("Expand all", () => SetAllCollapsed(false)),
            MenuEntry.Separator,
            MenuEntry.Do("Reload recipes from disk", () => _s.Host.ReloadRecipes(), Glyphs.Reload),
            MenuEntry.Do("Open Recipes folder", () => _ui.OpenFolder(_s.Host.Paths.Recipes), Glyphs.Folder),
            MenuEntry.Do("Open this recipe's file", () => { if (Selected?.Recipe.SourceFile is { } f) _ui.OpenFile(f); }, Glyphs.Document, Selected?.Recipe.SourceFile is not null),
        };
    }

    /// <summary>What the list is sorted by, for the Tools button tooltip and label.</summary>
    public string SortLabel => SortNames[(int)_sort] + (_sort != RecipeSort.Manual && _sortDescending ? ", reversed" : "");

    // ------------------------------------------------------------------ folders

    /// <summary>Moves a folder, and every recipe in it, to another category.</summary>
    internal void MoveFolderToGroup(RecipeFolderRow folder, string group)
    {
        if (Same(folder.Group, group)) return;
        var to = Rows.OfType<RecipeGroupRow>().FirstOrDefault(g => Same(g.Key, group));
        if (to is not null) { DropFolder(folder, to, DropPlace.Into); return; }
        EnsureGroup(group);
        TrySaveGroups();
        Rebuild();
        if (Rows.OfType<RecipeGroupRow>().FirstOrDefault(g => Same(g.Key, group)) is { } made) DropFolder(folder, made, DropPlace.Into);
    }

    /// <summary>Asks for a folder name and the group it goes in. With a recipe, moves it into the new folder.</summary>
    internal void NewFolderWithDialog(string? group, RecipeRow? move)
    {
        var dialog = new NewFolderDialog(GroupNames, string.IsNullOrEmpty(group) ? GroupNames.FirstOrDefault() ?? "" : group,
            (g, n) => _groups.FirstOrDefault(x => Same(x.Name, g))?.Folders?.Any(f => Same(f.Name, n)) == true
                      || _all.Any(r => Same(r.Group, g) && Same(r.Folder, n)));
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        var groupName = dialog.Group.Trim();
        var name = dialog.Name.Trim();
        EnsureFolder(groupName, name);
        TrySaveGroups();
        if (move is not null)
            Change(move, r => { r.Group = groupName; r.Folder = name; });
        else
        {
            LastResult = $"Made the folder {name} in {groupName}. Drag recipes onto it, or right-click a recipe > Folder.";
            _s.Host.ReloadRecipes();
        }
    }
}

/// <summary>New folder: a name, and the group it lives in (a new group is fine).</summary>
public sealed class NewFolderDialog : DialogViewModel
{
    readonly Func<string, string, bool> _exists;
    string _name = "", _group;

    public NewFolderDialog(IReadOnlyList<string> groups, string group, Func<string, string, bool> exists)
    {
        Groups = groups;
        _group = group;
        _exists = exists;
    }

    public override string Title => "New folder";
    public override string OkText => "Add folder";
    public IReadOnlyList<string> Groups { get; }
    public string Name { get => _name; set => Set(ref _name, value); }

    /// <summary>Pick a group, or type a new name to make one.</summary>
    public string Group { get => _group; set => Set(ref _group, value ?? ""); }

    protected override bool TryAccept()
    {
        Error = Name.Trim().Length == 0 ? "Type a folder name, like Old alerts."
            : Group.Trim().Length == 0 ? "Pick the category the folder goes in, or type a new category name. Folders live inside categories."
            : _exists(Group.Trim(), Name.Trim()) ? $"{Group.Trim()} already has a folder called {Name.Trim()}."
            : null;
        return Error is null;
    }
}
