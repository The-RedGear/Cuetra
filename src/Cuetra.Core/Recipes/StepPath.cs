namespace Cuetra.Core.Recipes;

/// <summary>
/// Where a step sits in a recipe, written as text so it can ride along in Activity and in a
/// saved failure: "2" is the third top-level step, "0.then.1" is the second step under the
/// True result of the first step. Indexes count from zero; slots are then, else and steps.
/// </summary>
public static class StepPath
{
    /// <summary>The path to this exact step object, or null when it is not in the list.</summary>
    public static string? Find(IReadOnlyList<Step> root, Step target)
    {
        for (var i = 0; i < root.Count; i++)
        {
            if (ReferenceEquals(root[i], target)) return i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            foreach (var (slot, list) in Slots(root[i]))
                if (Find(list, target) is { } inner) return $"{i}.{slot}.{inner}";
        }
        return null;
    }

    /// <summary>The step a path points at, or null when the recipe has changed and it is gone.</summary>
    public static Step? Resolve(IReadOnlyList<Step> root, string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var parts = path.Split('.');
        IReadOnlyList<Step>? list = root;
        Step? step = null;
        for (var p = 0; p < parts.Length; p++)
        {
            if (p % 2 == 1)
            {
                list = parts[p] switch { "then" => step!.Then, "else" => step!.Else, "steps" => step!.Steps, _ => null };
                if (list is null) return null;
                continue;
            }
            if (!int.TryParse(parts[p], out var i) || list is null || i < 0 || i >= list.Count) return null;
            step = list[i];
        }
        return parts.Length % 2 == 1 ? step : null;
    }

    /// <summary>The steps that hold the target, top first, so their folds can be opened.</summary>
    public static IReadOnlyList<(Step Step, string Slot)> Parents(IReadOnlyList<Step> root, string? path)
    {
        var found = new List<(Step, string)>();
        if (string.IsNullOrEmpty(path)) return found;
        var parts = path.Split('.');
        for (var p = 1; p < parts.Length; p += 2)
            if (Resolve(root, string.Join('.', parts[..p])) is { } owner) found.Add((owner, parts[p]));
        return found;
    }

    /// <summary>"step 3", or "step 1, True result, step 2" for a step inside an If / else.</summary>
    public static string Describe(string? path)
    {
        if (string.IsNullOrEmpty(path)) return "";
        var parts = path.Split('.');
        var words = new List<string>();
        for (var p = 0; p < parts.Length; p++)
            words.Add(p % 2 == 0
                ? $"step {(int.TryParse(parts[p], out var i) ? i + 1 : 0)}"
                : parts[p] switch { "then" => "True result", "else" => "False result", _ => "inside" });
        return string.Join(", ", words);
    }

    static IEnumerable<(string, List<Step>)> Slots(Step step)
    {
        if (step.Then is { } t) yield return ("then", t);
        if (step.Else is { } e) yield return ("else", e);
        if (step.Steps is { } s) yield return ("steps", s);
    }
}

/// <summary>The last time a recipe failed, and the step that failed, if Cuetra could tell.</summary>
public sealed record RecipeFailure(string RecipeId, string RecipeName, string? StepPath, string? StepKind, string? StepTitle, string Message, DateTimeOffset At, string RunId, bool Simulated)
{
    /// <summary>
    /// The failed step in the recipe as it is now. Null when the recipe was edited so that the
    /// place now holds a different kind of step, so a stale mark never lands on the wrong step.
    /// </summary>
    public Step? StepIn(Recipe recipe) =>
        !RecipeStates.HasStates(recipe) && global::Cuetra.Core.Recipes.StepPath.Resolve(recipe.Steps, StepPath) is { } step && string.Equals(step.Kind, StepKind, StringComparison.OrdinalIgnoreCase) ? step : null;
}
