namespace Cuetra.Core.Recipes;

/// <summary>
/// A list of recipes written as names, like "Combat, Voice AI, Airhorn": each name is a recipe's name or
/// id, a category (group) or a tag. AI: do what I said and the Used by panel read lists the same way.
/// </summary>
public static class RecipeLists
{
    public static IReadOnlyList<string> Names(string? list) =>
        (list ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The name fits the recipe by its name, id, category or one of its tags, whatever the case.</summary>
    public static bool Matches(string name, Recipe r) =>
        Same(name, r.Name) || Same(name, r.Id) || (r.Group is { } g && Same(name, g)) || r.Tags?.Any(t => Same(name, t)) == true;

    /// <summary>The first name in the list that fits the recipe, or null.</summary>
    public static string? Why(string? list, Recipe r) => Names(list).FirstOrDefault(n => Matches(n, r));

    static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
