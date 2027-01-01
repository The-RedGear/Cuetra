using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>
/// Run another recipe's Switch to, Set state's To and If state's State: a dropdown of what the picked
/// recipe can do (on, off, flip; next, previous and its states), following the Recipe box. A normal
/// recipe hides Switch to, since there is nothing to switch.
/// </summary>
public sealed class StatePickers(Func<string, Recipe?> find)
{
    public static bool IsStateStep(string kind) => kind is "run" or "state.set" or "state.if";

    public void Bind(StepEditorDialog dialog, string kind)
    {
        if (!IsStateStep(kind)) return;
        var recipe = dialog.Fields.FirstOrDefault(f => f.Spec.Name == "recipe");
        var target = dialog.Fields.FirstOrDefault(f => f.Spec.Name == (kind == "state.if" ? "state" : "to"));
        if (recipe is null || target is null) return;
        if (kind == "run")
            target.ShowOnlyWhen(() => target.Value.Trim().Length > 0 || Picked(recipe) is not { } r || RecipeStates.HasStates(r));
        void Refresh()
        {
            target.Recheck();
            target.OfferNames(Named(kind, Picked(recipe)));
        }
        Refresh();
        recipe.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ArgField.Value)) Refresh(); };
    }

    Recipe? Picked(ArgField recipe) => recipe.Stored is { Length: > 0 } id && !id.Contains('%') ? find(id) : null;

    /// <summary>The choices in words: Turn on, Turn off, Flip, Go to Intro. Each saves its short value. Exposed for tests.</summary>
    internal static IReadOnlyList<KeyValuePair<string, string>> Named(string kind, Recipe? r)
    {
        var words = r is null ? new List<(string Value, string Label)>() : RecipeStates.DoesChoices(r).ToList();
        if (r is not null && RecipeStates.PicksByValue(r.Type)) words.Add((RecipeStates.Route, "Pick by its rules"));
        return Choices(kind, r, null).Select(v => KeyValuePair.Create(v,
            kind == "state.if" ? Word(v) : words.FirstOrDefault(w => w.Value.Equals(v, StringComparison.OrdinalIgnoreCase)).Label ?? Word(v))).ToList();
    }

    /// <summary>On and Off read as words; a state's own name shows as you wrote it.</summary>
    static string Word(string v) => v.Equals(RecipeStates.On, StringComparison.OrdinalIgnoreCase) ? "On" : v.Equals(RecipeStates.Off, StringComparison.OrdinalIgnoreCase) ? "Off" : v;

    /// <summary>What a step can ask the recipe for. Exposed for tests.</summary>
    internal static IReadOnlyList<string> Choices(string kind, Recipe? r, string? current)
    {
        List<string> list = r is null || !RecipeStates.HasStates(r) ? new()
            : kind == "state.if" ? (RecipeStates.IsOnOff(r.Type) ? new() { RecipeStates.On, RecipeStates.Off } : (r.States ?? new()).Select(s => s.Name).ToList())
            : RecipeStates.PicksByValue(r.Type) ? (r.States ?? new()).Select(s => s.Name).Prepend(RecipeStates.Route).ToList()
            : RecipeStates.DoesChoices(r).Select(c => c.Value).ToList();
        if (current?.Trim() is { Length: > 0 } c && !c.Contains('%') && !list.Contains(c, StringComparer.OrdinalIgnoreCase)) list.Add(c);
        return list;
    }
}
