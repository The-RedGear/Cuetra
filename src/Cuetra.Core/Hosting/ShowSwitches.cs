using Cuetra.Core.Recipes;

namespace Cuetra.Core.Hosting;

/// <summary>
/// Turns recipes, their triggers and commands on and off from steps, the same way the Recipes and
/// Commands pages do: the change is saved, so it lasts after a restart, and the pages update.
/// </summary>
public sealed class ShowSwitches(ShowHost host)
{
    readonly object _gate = new();

    /// <summary>on, off or toggle, from a step setting.</summary>
    public static bool? Wanted(string? text, string title) => (text ?? "").Trim().ToLowerInvariant() switch
    {
        "on" or "true" or "enable" => true,
        "off" or "false" or "disable" => false,
        "toggle" or "" => null,
        var other => throw new StepException($"{title}: turn must be on, off or toggle, not \"{other}\"."),
    };

    public Recipe FindRecipe(string idOrName, string title)
    {
        var key = idOrName.Trim();
        return host.Runtime.Find(key)
            ?? host.Runtime.Recipes.FirstOrDefault(r => string.Equals(r.Name, key, StringComparison.OrdinalIgnoreCase))
            ?? throw new StepException($"{title}: there is no recipe \"{key}\". Pick it from the list, or check the name.");
    }

    /// <summary>Changes and saves. Returns each recipe's state after, in the order found.</summary>
    IReadOnlyList<bool> Change(IReadOnlyList<Recipe> recipes, Func<Recipe, bool> apply, bool simulated)
    {
        lock (_gate)
        {
            var states = recipes.Select(apply).ToList();
            if (!simulated && recipes.Count > 0)
            {
                foreach (var r in recipes) host.Store.Save(r);
                host.ReloadRecipes();
            }
            return states;
        }
    }

    /// <summary>Changes go on a copy, so a save that fails leaves the running recipes as they were.</summary>
    static Recipe Copy(Recipe r)
    {
        var copy = System.Text.Json.JsonSerializer.Deserialize<Recipe>(System.Text.Json.JsonSerializer.Serialize(r))!;
        copy.SourceFile = r.SourceFile;
        return copy;
    }

    public bool SetRecipe(Recipe recipe, bool? on, bool simulated) =>
        Change(new[] { Copy(recipe) }, r => r.Enabled = on ?? !r.Enabled, simulated)[0];

    public (int Count, int On) SetRecipeGroup(string group, bool? on, bool simulated, string title)
    {
        var name = group.Trim();
        var recipes = host.Runtime.Recipes.Where(r => string.Equals((r.Group ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase)).Select(Copy).ToList();
        if (recipes.Count == 0) throw new StepException($"{title}: no recipes are in the group \"{name}\".");
        // Toggle follows the group as a whole: if any is on, all go off.
        var target = on ?? !recipes.Any(r => r.Enabled);
        var states = Change(recipes, r => r.Enabled = target, simulated);
        return (states.Count, states.Count(s => s));
    }

    /// <summary>A trigger of a recipe by number (1 is the first), command or name.</summary>
    public (Trigger Trigger, bool On) SetTrigger(Recipe recipe, string which, bool? on, bool simulated, string title)
    {
        var copy = Copy(recipe);
        var key = which.Trim();
        var index = int.TryParse(key, out var n) && n >= 1 && n <= copy.Triggers.Count ? n - 1
            : copy.Triggers.FindIndex(t => Matches(t, key) || string.Equals(t.Name, key, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
            throw new StepException($"{title}: {recipe.Name} has no trigger \"{key}\". Use its number (1 is the first) or its command, like !hello.");
        var trigger = copy.Triggers[index];
        var state = Change(new[] { copy }, _ => trigger.Enabled = on ?? !trigger.Enabled, simulated)[0];
        return (trigger, state);
    }

    static bool Matches(Trigger t, string command) => t.Kind == TriggerKind.Command &&
        (string.Equals(t.Command, command, StringComparison.OrdinalIgnoreCase) || t.Aliases?.Any(a => string.Equals(a, command, StringComparison.OrdinalIgnoreCase)) == true);

    IEnumerable<Trigger> Commands(Recipe r, Func<Trigger, bool> which) => r.Triggers.Where(t => t.Kind == TriggerKind.Command && which(t));

    /// <summary>Every command trigger with this command or alias, or in this command group.</summary>
    public (int Count, int On) SetCommands(Func<Trigger, bool> which, bool? on, bool simulated, string missing)
    {
        var recipes = host.Runtime.Recipes.Where(r => Commands(r, which).Any()).Select(Copy).ToList();
        if (recipes.Count == 0) throw new StepException(missing);
        var target = on ?? !recipes.SelectMany(r => Commands(r, which)).Any(t => t.Enabled);
        var count = 0;
        Change(recipes, r => { foreach (var t in Commands(r, which)) { t.Enabled = target; count++; } return target; }, simulated);
        return (count, target ? count : 0);
    }

    public static Func<Trigger, bool> Command(string command) => t => Matches(t, command.Trim());
    public static Func<Trigger, bool> CommandGroup(string group) => t => string.Equals((t.Group ?? "").Trim(), group.Trim(), StringComparison.OrdinalIgnoreCase);

    public bool? CommandIsOn(string command)
    {
        var found = host.Runtime.Recipes.SelectMany(r => Commands(r, Command(command)).Select(t => t.Enabled && r.Enabled)).ToList();
        return found.Count == 0 ? null : found.Any(x => x);
    }
}
