using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>A copied category: its look, its folders and every recipe in it.</summary>
public sealed class CategoryClip
{
    public RecipeGroup Group { get; set; } = new();
    public List<Recipe> Recipes { get; set; } = new();
}

/// <summary>A copied folder: its look and every recipe in it.</summary>
public sealed class FolderClip
{
    public RecipeFolder Folder { get; set; } = new();
    public List<Recipe> Recipes { get; set; } = new();
}

/// <summary>
/// Copy, cut, paste, duplicate, delete, undo and redo on the Recipes page: recipes, categories and
/// folders in the list, triggers, and steps. Everything goes through one history of the Recipes
/// folder, shared with the Commands page, so Ctrl+Z takes back any change to a recipe.
/// </summary>
public sealed partial class RecipesViewModel : IEditKeys
{
    EditList? _recipeEdits, _triggerEdits, _stepEdits;

    /// <summary>Undo and redo for everything in UserData/Recipes.</summary>
    public EditHistory History => RecipeHistory(_s);

    internal static EditHistory RecipeHistory(AppSession s) =>
        EditHistory.For(s.Host, "recipes", () => EditHistory.ForFolder(s.Host.Paths.Recipes, () => s.Host.ReloadRecipes()));

    public EditList? EditsFor(string list) => list switch
    {
        "recipes" or "" => _recipeEdits ??= RecipeEdits(),
        "triggers" => _triggerEdits ??= TriggerEdits(),
        "steps" => _stepEdits ??= StepEdits(),
        _ => null,
    };

    void Say(string message) => LastResult = message;

    // ------------------------------------------------------------------ recipes, categories, folders

    EditList RecipeEdits() => new("recipe", "recipes")
    {
        History = History,
        Say = Say,
        Accepts = new[] { "recipe", "category", "folder", "step", "trigger" },
        CopyOf = row => row switch
        {
            RecipeRow r => ("recipe", r.Recipe),
            RecipeGroupRow h when h.Key.Length > 0 => ("category", new CategoryClip
            {
                Group = _groups.FirstOrDefault(g => Same(g.Name, h.Key)) ?? new RecipeGroup { Name = h.Key },
                Recipes = _all.Where(r => Same(r.Group, h.Key)).Select(r => r.Recipe).ToList(),
            }),
            RecipeFolderRow f => ("folder", new FolderClip
            {
                Folder = _groups.FirstOrDefault(g => Same(g.Name, f.Group))?.Folders?.FirstOrDefault(x => Same(x.Name, f.Name)) ?? new RecipeFolder { Name = f.Name },
                Recipes = InFolder(f.Group, f.Name).Select(r => r.Recipe).ToList(),
            }),
            _ => null,
        },
        PasteAt = PasteRecipes,
        Delete = DeleteRecipeRows,
        Rename = row =>
        {
            switch (row)
            {
                case RecipeRow r: RenameRecipe(r); break;
                case RecipeGroupRow h: RenameGroup(h.Key); break;
                case RecipeFolderRow f: RenameFolder(f); break;
            }
        },
        CanRename = row => row is RecipeRow or RecipeFolderRow || row is RecipeGroupRow { Key.Length: > 0 },
        Open = row =>
        {
            switch (row)
            {
                case RecipeRow r: EditRecipe(r); break;
                case RecipeGroupRow h: h.Toggle.Execute(null); break;
                case RecipeFolderRow f: f.Toggle.Execute(null); break;
            }
        },
        New = () => AddRecipe(Selected?.Recipe.Group, Selected?.Recipe.Folder),
    };

    void RenameRecipe(RecipeRow row)
    {
        var prompt = new PromptDialog("Rename recipe", "Name", row.Name, "Rename", t => t.Length == 0 ? "Give the recipe a name." : null);
        _ui.ShowDialog(prompt);
        if (!prompt.Accepted || prompt.Text.Trim() == row.Name) return;
        var name = prompt.Text.Trim();
        Act(() => { row.Recipe.Name = name; _s.Host.Store.Save(row.Recipe); LastResult = $"Renamed it {name}."; }, reload: true, what: "rename " + row.Name);
    }

    /// <summary>Where a paste on this row lands: its category and folder.</summary>
    (string Group, string Folder, string? After) PlaceOf(object? row) => row switch
    {
        RecipeRow r => (r.Group, r.Folder, r.Id),
        RecipeGroupRow h => (h.Key, "", null),
        RecipeFolderRow f => (f.Group, f.Name, null),
        _ => (Selected?.Group ?? "", Selected?.Folder ?? "", Selected?.Id),
    };

    string PasteRecipes(Clip clip, object? at)
    {
        switch (clip.Kind)
        {
            case "step":
            case "trigger":
                var target = at as RecipeRow ?? Selected ?? throw new InvalidOperationException($"Pick the recipe to paste the {clip.Kind} into first.");
                var into = target.Recipe;
                if (clip.Kind == "step") into.Steps.AddRange(Placed(clip.As<Step>())); else into.Triggers.AddRange(Placed(clip.As<Trigger>()));
                _s.Host.Store.Save(into);
                ReloadAll();
                return $"Pasted {Clip.Count(clip.Items.Count, clip.Kind, clip.Kind + "s")} into {into.Name}.";
        }

        var (group, folder, after) = PlaceOf(at);
        List<Recipe> recipes;
        string where;
        if (clip.Kind == "category")
        {
            var c = clip.As<CategoryClip>();
            recipes = new();
            var names = new List<string>();
            foreach (var cat in c)
            {
                var name = Edits.CopyName(cat.Group.Name, n => _groups.Any(g => Same(g.Name, n)));
                var made = Copy(cat.Group);
                made.Name = name;
                made.Collapsed = false;
                var index = _groups.FindIndex(g => Same(g.Name, group));
                _groups.Insert(index < 0 ? _groups.Count : index + 1, made);
                foreach (var r in cat.Recipes) r.Group = name;
                recipes.AddRange(cat.Recipes);
                names.Add(name);
            }
            TrySaveGroups();
            where = "as " + string.Join(", ", names);
            group = names[0];
            after = null;
        }
        else if (clip.Kind == "folder")
        {
            var f = clip.As<FolderClip>();
            recipes = new();
            var names = new List<string>();
            var g = EnsureGroup(group);
            g.Folders ??= new();
            foreach (var one in f)
            {
                var name = Edits.CopyName(one.Folder.Name, n => g.Folders.Any(x => Same(x.Name, n)) || _all.Any(r => Same(r.Group, group) && Same(r.Folder, n)));
                var made = Copy(one.Folder);
                made.Name = name;
                made.Collapsed = false;
                var index = g.Folders.FindIndex(x => Same(x.Name, folder));
                g.Folders.Insert(index < 0 ? g.Folders.Count : index + 1, made);
                foreach (var r in one.Recipes) { r.Group = group.Length == 0 ? null : group; r.Folder = name; }
                recipes.AddRange(one.Recipes);
                names.Add(name);
            }
            TrySaveGroups();
            where = "as the folder " + string.Join(", ", names);
            after = null;
        }
        else
        {
            recipes = clip.As<Recipe>();
            foreach (var r in recipes) { r.Group = group.Length == 0 ? null : group; r.Folder = folder.Length == 0 ? null : folder; }
            where = group.Length == 0 ? "" : "in " + group;
        }

        var made2 = SaveCopies(recipes);
        // Recipes go right after the one they were pasted on.
        if (after is not null && clip.Kind == "recipe")
        {
            var order = _all.Where(r => Same(r.Group, group)).Select(r => r.Id).ToList();
            var at2 = order.IndexOf(after);
            order.InsertRange(at2 < 0 ? order.Count : at2 + 1, made2.Select(m => m.Id));
            _s.Host.Store.Reorder(group.Length == 0 ? null : group, order);
        }
        ReloadAll();
        if (made2.Count > 0) Selected = Items.FirstOrDefault(i => i.Id == made2[0].Id) ?? Selected;
        var count = Clip.Count(made2.Count, "recipe", "recipes");
        return $"Pasted {count}{(where.Length > 0 ? " " + where : "")}. Pasted recipes start turned off, so nothing fires twice.";
    }

    /// <summary>Saves copies with ids and names of their own, turned off.</summary>
    List<Recipe> SaveCopies(List<Recipe> recipes)
    {
        var taken = _all.Select(r => r.Id).ToList();
        var names = _all.Select(r => r.Name).ToList();
        var made = new List<Recipe>();
        foreach (var r in recipes)
        {
            var name = Edits.CopyName(r.Name, n => names.Contains(n, StringComparer.OrdinalIgnoreCase));
            var copy = _s.Host.Store.Duplicate(r, taken);
            copy.Name = name;
            copy.Group = r.Group;
            copy.Folder = r.Folder;
            _s.Host.Store.Save(copy);
            taken.Add(copy.Id);
            names.Add(name);
            made.Add(copy);
        }
        return made;
    }

    string? DeleteRecipeRows(IReadOnlyList<object> rows)
    {
        var recipes = rows.OfType<RecipeRow>().ToList();
        var categories = rows.OfType<RecipeGroupRow>().Where(h => h.Key.Length > 0).ToList();
        var folders = rows.OfType<RecipeFolderRow>().ToList();
        if (recipes.Count > 0)
        {
            var what = recipes.Count == 1 ? $"\"{recipes[0].Name}\"" : $"{recipes.Count} recipes";
            var confirm = new ConfirmDialog("Delete recipe", $"Delete {what}? Ctrl+Z puts it back, and a copy goes to Deleted in the Backups folder.", "Delete");
            _ui.ShowDialog(confirm);
            if (!confirm.Accepted) return null;
            foreach (var r in recipes) _s.Host.Store.Delete(r.Recipe);
        }
        foreach (var f in folders) DeleteFolder(f);
        foreach (var h in categories) DeleteGroup(h.Key);
        ReloadAll();
        return recipes.Count > 0 ? $"Deleted {(recipes.Count == 1 ? recipes[0].Name : Clip.Count(recipes.Count, "recipe", "recipes"))}."
            : folders.Count > 0 ? $"Deleted the folder {folders[0].Name}. Its recipes stay in {(folders[0].Group.Length == 0 ? "No category" : folders[0].Group)}."
            : $"Deleted the category {categories[0].Key}. Its recipes are now under No category.";
    }

    void ReloadAll() => _s.Host.ReloadRecipes();

    /// <summary>Pasted steps and triggers find their own place in the node view.</summary>
    static List<Step> Placed(List<Step> steps)
    {
        Walk(steps, s => { s.Node = null; s.Id = null; });
        return steps;
    }

    static List<Trigger> Placed(List<Trigger> triggers)
    {
        foreach (var t in triggers) t.Node = null;
        return triggers;
    }

    // ------------------------------------------------------------------ triggers

    EditList TriggerEdits() => new("trigger", "triggers")
    {
        History = History,
        Say = Say,
        Accepts = new[] { "trigger" },
        CopyOf = row => row is TriggerItem t ? ("trigger", t.Trigger) : null,
        PasteAt = (clip, at) =>
        {
            if (Selected is not { } row) throw new InvalidOperationException("Pick a recipe first, then paste its triggers.");
            var pasted = Placed(clip.As<Trigger>());
            Change(row, r =>
            {
                var i = at is TriggerItem t ? r.Triggers.IndexOf(t.Trigger) : -1;
                r.Triggers.InsertRange(i < 0 ? r.Triggers.Count : i + 1, pasted);
            });
            return $"Pasted {Clip.Count(pasted.Count, "trigger", "triggers")} into {row.Name}.";
        },
        Delete = rows =>
        {
            var doomed = rows.OfType<TriggerItem>().Select(t => t.Trigger).ToList();
            if (doomed.Count == 0) return null;
            ChangeSelected(r => r.Triggers.RemoveAll(t => doomed.Any(d => ReferenceEquals(d, t))));
            return $"Deleted {Clip.Count(doomed.Count, "trigger", "triggers")}.";
        },
        Open = row => { if (row is TriggerItem t) EditTrigger(t); },
    };

    // ------------------------------------------------------------------ steps

    EditList StepEdits() => new("step", "steps")
    {
        History = History,
        Say = Say,
        Accepts = new[] { "step" },
        CopyOf = row => row is StepItem { Step: { } s } ? ("step", s) : null,
        Narrow = OutermostSteps,
        Duplicate = DuplicateSteps,
        PasteAt = (clip, at) =>
        {
            if (Selected is not { } row) throw new InvalidOperationException("Pick a recipe first, then paste its steps.");
            var pasted = Placed(clip.As<Step>());
            ChangeSelected(r =>
            {
                var (list, index) = at switch
                {
                    StepItem { Step: { } s } item => (item.Parent, item.Parent.IndexOf(s) + 1),
                    StepItem item => (item.Parent, item.Parent.Count), // a True or False line, or an empty group
                    _ => (Root(r), Root(r).Count),
                };
                list.InsertRange(Math.Clamp(index, 0, list.Count), pasted);
            });
            return $"Pasted {Clip.Count(pasted.Count, "step", "steps")} into {row.Name}.";
        },
        Delete = rows =>
        {
            var doomed = OutermostSteps(rows).OfType<StepItem>().Where(i => i.Step is not null).ToList();
            if (doomed.Count == 0) return null;
            var inside = doomed.Sum(i => (i.Step!.Then?.Count ?? 0) + (i.Step.Else?.Count ?? 0) + (i.Step.Steps?.Count ?? 0));
            if (inside > 0)
            {
                var confirm = new ConfirmDialog("Delete step", $"This has {inside} step(s) inside. Delete it and everything in it? Ctrl+Z puts it back.", "Delete");
                _ui.ShowDialog(confirm);
                if (!confirm.Accepted) return null;
            }
            ChangeSelected(_ => { foreach (var i in doomed) i.Parent.Remove(i.Step!); });
            return $"Deleted {(doomed.Count == 1 ? doomed[0].Title : Clip.Count(doomed.Count, "step", "steps"))}.";
        },
        Open = row => { if (row is StepItem i) i.EditCommand.Execute(null); },
    };

    /// <summary>
    /// Steps picked with Shift or Ctrl, in the order the list shows them, leaving out any step that is
    /// inside another picked one (it travels with it). Rows that are not steps are kept, last.
    /// </summary>
    internal IReadOnlyList<object> OutermostSteps(IReadOnlyList<object> rows)
    {
        var picked = rows.OfType<StepItem>().Where(i => i.Step is not null).ToList();
        var inside = new HashSet<Step>(ReferenceEqualityComparer.Instance);
        foreach (var item in picked) Walk(Children(item.Step!), s => inside.Add(s));
        return picked.Where(i => !inside.Contains(i.Step!))
            .OrderBy(i => Steps.IndexOf(i) is var at && at < 0 ? int.MaxValue : at)
            .Cast<object>()
            .Concat(rows.Where(r => r is not StepItem { Step: not null }))
            .ToList();

        static List<Step> Children(Step s) => (s.Then ?? new()).Concat(s.Else ?? new()).Concat(s.Steps ?? new()).ToList();
    }

    /// <summary>Right-click on several selected steps: copy, cut, duplicate or delete them all, or turn them all on or off.</summary>
    IReadOnlyList<MenuEntry>? StepMenuForMany(IReadOnlyList<object> rows)
    {
        var steps = OutermostSteps(rows).OfType<StepItem>().Where(i => i.Step is not null).ToList();
        if (steps.Count < 2 || EditsFor("steps") is not { } edits) return null;
        var allOn = steps.All(i => i.Step!.Enabled);
        var lines = new List<MenuEntry>(Edits.Lines(edits, steps.Cast<object>().ToList(), _ui))
        {
            MenuEntry.Separator,
            MenuEntry.Check($"{steps.Count} steps on", allOn, () =>
            {
                ChangeSelected(_ => { foreach (var i in steps) i.Step!.Enabled = !allOn; });
                Say(allOn ? $"Turned off {steps.Count} steps." : $"Turned on {steps.Count} steps.");
            }),
        };
        return lines;
    }
}
