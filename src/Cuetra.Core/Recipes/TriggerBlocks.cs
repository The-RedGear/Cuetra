namespace Cuetra.Core.Recipes;

/// <summary>A run that is going right now, or waiting its turn on a queue. What the block list looks at.</summary>
public sealed record LiveRun(string RunId, Recipe Recipe, bool Simulated);

/// <summary>
/// The block list a trigger can have: "not while" a recipe runs, a recipe in a category runs, any other
/// recipe runs, or the built-in alert overlay is showing. A blocked trigger is skipped, or waits until
/// the activity ends (<see cref="Trigger.NotWhileWait"/>).
/// </summary>
public static class TriggerBlocks
{
    public const string Any = "any";
    public const string Alert = "alert";
    public const string RecipePrefix = "recipe:";
    public const string CategoryPrefix = "category:";

    /// <summary>How long a held run waits at most before it is dropped.</summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(10);

    /// <summary>How many runs of one recipe can wait at once. More are skipped.</summary>
    public const int MaxWaitingPerRecipe = 20;

    public static string ForRecipe(string id) => RecipePrefix + id.Trim();
    public static string ForCategory(string name) => CategoryPrefix + name.Trim();

    /// <summary>
    /// Why the block list holds this trigger back right now, like "Big alert is still running". Null when
    /// nothing blocks it. Only runs of the same kind count: a simulated run never blocks a real one, or the
    /// other way round. The recipe's own runs count only when it is picked by name or by its category.
    /// </summary>
    public static string? Reason(Trigger trigger, Recipe self, IEnumerable<LiveRun> live, bool simulated, bool alertShowing)
    {
        if (trigger.NotWhile is not { Count: > 0 } list) return null;
        var runs = live.Where(r => r.Simulated == simulated).ToList();
        foreach (var raw in list)
        {
            var entry = raw?.Trim() ?? "";
            if (entry.Equals(Alert, StringComparison.OrdinalIgnoreCase))
            {
                if (alertShowing) return "the alert overlay is showing";
            }
            else if (entry.Equals(Any, StringComparison.OrdinalIgnoreCase))
            {
                if (runs.FirstOrDefault(r => r.Recipe.Id != self.Id) is { } other) return $"{Name(other.Recipe)} is still running";
            }
            else if (entry.StartsWith(RecipePrefix, StringComparison.OrdinalIgnoreCase))
            {
                var id = entry[RecipePrefix.Length..].Trim();
                if (runs.FirstOrDefault(r => r.Recipe.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) is { } hit) return $"{Name(hit.Recipe)} is still running";
            }
            else if (entry.StartsWith(CategoryPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var name = entry[CategoryPrefix.Length..].Trim();
                if (runs.FirstOrDefault(r => string.Equals((r.Recipe.Group ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase)) is { } hit)
                    return $"{Name(hit.Recipe)} in {(name.Length == 0 ? "No category" : name)} is still running";
            }
        }
        return null;
    }

    /// <summary>What is wrong with a block list, for saving. Empty when it is fine.</summary>
    public static IEnumerable<string> Problems(Trigger trigger, Func<string, bool>? recipeExists = null)
    {
        foreach (var raw in trigger.NotWhile ?? new())
        {
            var entry = raw?.Trim() ?? "";
            if (entry.Equals(Any, StringComparison.OrdinalIgnoreCase) || entry.Equals(Alert, StringComparison.OrdinalIgnoreCase)
                || entry.StartsWith(CategoryPrefix, StringComparison.OrdinalIgnoreCase)) continue;
            if (entry.StartsWith(RecipePrefix, StringComparison.OrdinalIgnoreCase))
            {
                var id = entry[RecipePrefix.Length..].Trim();
                if (id.Length == 0) yield return "Not while: a recipe in the list has no id.";
                else if (recipeExists is not null && !recipeExists(id)) yield return $"Not while: there is no recipe '{id}' any more. Take it off the list.";
                continue;
            }
            yield return $"Not while: '{entry}' is not something Cuetra knows. Use recipe:<id>, category:<name>, any or alert.";
        }
    }

    static string Name(Recipe r) => string.IsNullOrWhiteSpace(r.Name) ? r.Id : r.Name.Trim();
}
