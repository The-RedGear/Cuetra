namespace Cuetra.Core.Recipes;

/// <summary>Things recipes point at by name, so a rename has to follow into them.</summary>
public enum NamedThing { Sound, Voice, ViewerGroup, Queue, RecipeCategory, CommandGroup, RewardTag, RewardMode, RewardScene }

/// <summary>
/// Finds and renames every place a recipe names something: step settings of that kind (in plain steps,
/// inside If, groups and loops, and in each state of a switch or cycle), a recipe's queue, a command's tags,
/// allowed viewer groups and a Voice trigger's voice. A setting that is a comma list renames just the
/// matching entry. %variables% are left alone, since they are not the name.
/// </summary>
public static class NameUse
{
    public static string Label(NamedThing thing) => thing switch
    {
        NamedThing.Sound => "sound",
        NamedThing.Voice => "voice",
        NamedThing.ViewerGroup => "viewer group",
        NamedThing.Queue => "queue",
        NamedThing.RecipeCategory => "category",
        NamedThing.CommandGroup => "command group",
        NamedThing.RewardTag => "tag",
        NamedThing.RewardMode => "stream mode",
        _ => "reward scene",
    };

    /// <summary>The kind of thing a step setting names, or null when it names nothing that can be renamed.</summary>
    public static NamedThing? Of(string stepKind, ArgSpec spec) => spec.Kind switch
    {
        ArgKind.Sound => NamedThing.Sound,
        ArgKind.Voice => NamedThing.Voice,
        ArgKind.Group => NamedThing.ViewerGroup,
        ArgKind.RewardTag => NamedThing.RewardTag,
        ArgKind.RewardMode => NamedThing.RewardMode,
        ArgKind.RewardScene => NamedThing.RewardScene,
        ArgKind.Text when spec.Name == "queue" => NamedThing.Queue,
        ArgKind.Text when spec.Name == "group" => stepKind switch
        {
            "recipe.group.state" => NamedThing.RecipeCategory,
            "command.group.state" => NamedThing.CommandGroup,
            _ => null,
        },
        _ => null,
    };

    /// <summary>Renames the thing in every recipe that uses it. Returns the recipes that changed, to be saved.</summary>
    public static IReadOnlyList<Recipe> Rename(IEnumerable<Recipe> recipes, NamedThing thing, string from, string to)
    {
        from = from.Trim();
        to = to.Trim();
        var changed = new List<Recipe>();
        if (from.Length == 0 || to.Length == 0 || from.Equals(to, StringComparison.Ordinal)) return changed;
        foreach (var r in recipes)
            if (Visit(r, thing, from, to) > 0) changed.Add(r);
        return changed;
    }

    /// <summary>How many places in these recipes name the thing.</summary>
    public static int Count(IEnumerable<Recipe> recipes, NamedThing thing, string name) =>
        name.Trim().Length == 0 ? 0 : recipes.Sum(r => Visit(r, thing, name.Trim(), null));

    /// <summary>Counts the uses in one recipe and, with a new name, renames them.</summary>
    static int Visit(Recipe r, NamedThing thing, string from, string? to)
    {
        var hits = 0;
        if (thing == NamedThing.Queue && Same(r.Queue, from)) { hits++; if (to is not null) r.Queue = to; }
        if (thing == NamedThing.RewardTag && r.Tags is { } recipeTags)
            for (var i = 0; i < recipeTags.Count; i++)
                if (Same(recipeTags[i], from)) { hits++; if (to is not null) recipeTags[i] = to; }
        foreach (var t in r.Triggers)
        {
            if (thing == NamedThing.Voice && Same(t.Voice, from)) { hits++; if (to is not null) t.Voice = to; }
            if (thing == NamedThing.ViewerGroup && t.Options?.Groups is { } groups)
                for (var i = 0; i < groups.Count; i++)
                    if (Same(groups[i], from)) { hits++; if (to is not null) groups[i] = to; }
            if (thing == NamedThing.RewardTag && t.Options?.Tags is { } tags)
                for (var i = 0; i < tags.Count; i++)
                    if (Same(tags[i], from)) { hits++; if (to is not null) tags[i] = to; }
        }
        foreach (var s in All(RecipeStates.TopSteps(r)))
        {
            if (Catalog.Step(s.Kind) is not { } info) continue;
            foreach (var spec in info.Args)
            {
                if (TagsIn(thing, s.Kind, spec) && s.Arg(spec.Name) is { } text)
                {
                    var (tags, retagged) = Retag(text, from, to);
                    hits += tags;
                    if (tags > 0 && to is not null) s.Args[spec.Name] = retagged;
                    continue;
                }
                if (Of(s.Kind, spec) != thing || s.Arg(spec.Name) is not { } value) continue;
                var (count, renamed) = Swap(value, from, to);
                if (count == 0) continue;
                hits += count;
                if (to is not null) s.Args[spec.Name] = renamed;
            }
        }
        return hits;
    }

    /// <summary>Text read aloud, where [boom] plays a sound and [Gromit] switches voice.</summary>
    static bool TagsIn(NamedThing thing, string stepKind, ArgSpec spec) =>
        thing is NamedThing.Sound or NamedThing.Voice && spec.Kind is ArgKind.Text or ArgKind.LongText
        && stepKind.StartsWith("tts.", StringComparison.OrdinalIgnoreCase);

    static (int Count, string Value) Retag(string text, string from, string? to)
    {
        var tag = System.Text.RegularExpressions.Regex.Escape("[" + from + "]");
        var count = System.Text.RegularExpressions.Regex.Matches(text, tag, System.Text.RegularExpressions.RegexOptions.IgnoreCase).Count;
        return count == 0 || to is null ? (count, text)
            : (count, System.Text.RegularExpressions.Regex.Replace(text, tag, "[" + to.Replace("$", "$$") + "]", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
    }

    /// <summary>The whole value, or each entry of a comma list, that is the old name.</summary>
    static (int Count, string Value) Swap(string value, string from, string? to)
    {
        if (Same(value, from)) return (1, to ?? value);
        if (!value.Contains(',')) return (0, value);
        var parts = value.Split(',');
        var count = 0;
        for (var i = 0; i < parts.Length; i++)
        {
            if (!Same(parts[i], from)) continue;
            count++;
            if (to is not null) parts[i] = parts[i].Replace(parts[i].Trim(), to);
        }
        return (count, count == 0 ? value : string.Join(",", parts));
    }

    static bool Same(string? a, string b) => a is not null && a.Trim().Equals(b, StringComparison.OrdinalIgnoreCase);

    static IEnumerable<Step> All(IEnumerable<Step> steps)
    {
        foreach (var s in steps)
        {
            yield return s;
            foreach (var kids in new[] { s.Then, s.Else, s.Steps })
                if (kids is not null)
                    foreach (var k in All(kids)) yield return k;
        }
    }
}
