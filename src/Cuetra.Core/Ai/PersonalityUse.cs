using Cuetra.Core.Recipes;

namespace Cuetra.Core.Ai;

/// <summary>
/// Where saved personalities are used: the AI steps that pick one by name. Renaming a personality
/// renames it in those steps too, and steps that still carry a personality of their own (from before
/// saved personalities) get it moved into the list.
/// </summary>
public static class PersonalityUse
{
    /// <summary>The steps that can pick a personality.</summary>
    public static readonly IReadOnlySet<string> Kinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ai.reply", "ai.ask", "ai.summarize" };

    public const string Arg = "personality";

    static IEnumerable<Step> Walk(IEnumerable<Step> steps)
    {
        foreach (var s in steps)
        {
            yield return s;
            foreach (var inner in new[] { s.Then, s.Else, s.Steps }.OfType<List<Step>>())
                foreach (var x in Walk(inner)) yield return x;
        }
    }

    static IEnumerable<Step> AiSteps(Recipe r) => Walk(RecipeStates.TopSteps(r)).Where(s => Kinds.Contains(s.Kind));

    static bool Picks(Step s, string name, bool isDefault)
    {
        var pick = s.Arg(Arg)?.Trim() ?? "";
        if (pick.Equals(name, StringComparison.OrdinalIgnoreCase)) return true;
        // AI reply with nothing picked uses the default.
        return isDefault && s.Kind.Equals("ai.reply", StringComparison.OrdinalIgnoreCase)
               && (pick.Length == 0 || pick.Equals("default", StringComparison.OrdinalIgnoreCase))
               && !UsesOwn(s);
    }

    static bool UsesOwn(Step s) =>
        s.Arg("useOwn") is { } on && on.Equals("true", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(s.Arg("own"));

    /// <summary>How many steps use this personality, counting AI reply steps that use the default.</summary>
    public static int Count(IEnumerable<Recipe> recipes, string name, bool isDefault) =>
        recipes.Sum(r => AiSteps(r).Count(s => Picks(s, name, isDefault)));

    /// <summary>Points every step that picks <paramref name="from"/> at <paramref name="to"/>. Returns the recipes it changed.</summary>
    public static IReadOnlyList<Recipe> Rename(IEnumerable<Recipe> recipes, string from, string to)
    {
        var changed = new List<Recipe>();
        foreach (var r in recipes)
        {
            var hit = false;
            foreach (var s in AiSteps(r).Where(s => (s.Arg(Arg)?.Trim() ?? "").Equals(from, StringComparison.OrdinalIgnoreCase)))
            {
                s.Args[Arg] = to;
                hit = true;
            }
            if (hit) changed.Add(r);
        }
        return changed;
    }

    /// <summary>
    /// AI reply steps that still have Use its own personality on: each one's text becomes a saved
    /// personality named after its recipe (the same text shares one), and the step picks it by name.
    /// Returns the recipes it changed and the personalities it made.
    /// </summary>
    public static (IReadOnlyList<Recipe> Changed, IReadOnlyList<AiPersonality> Made) MoveOwn(IEnumerable<Recipe> recipes, AiReplySettings settings)
    {
        var changed = new List<Recipe>();
        var made = new List<AiPersonality>();
        foreach (var r in recipes)
        {
            var hit = false;
            foreach (var s in AiSteps(r).Where(UsesOwn))
            {
                var text = s.Arg("own")!.Trim();
                var same = settings.Personalities.Concat(made).FirstOrDefault(p => p.Text.Trim() == text);
                if (same is null)
                {
                    var name = Unique(settings, made, string.IsNullOrWhiteSpace(r.Name) ? r.Id : r.Name.Trim());
                    same = new AiPersonality { Name = name, Text = text };
                    made.Add(same);
                }
                s.Args[Arg] = same.Name;
                s.Args.Remove("useOwn");
                s.Args.Remove("own");
                hit = true;
            }
            if (hit) changed.Add(r);
        }
        return (changed, made);
    }

    static string Unique(AiReplySettings settings, List<AiPersonality> made, string wanted)
    {
        wanted = wanted.Replace("%", "");
        if (wanted.Length > AiReplies.MaxName - 3) wanted = wanted[..(AiReplies.MaxName - 3)].Trim();
        if (wanted.Length == 0 || wanted.Equals("default", StringComparison.OrdinalIgnoreCase)) wanted = "Personality";
        bool Taken(string n) => settings.Find(n) is not null || made.Any(p => p.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
        if (!Taken(wanted)) return wanted;
        for (var i = 2; ; i++) if (!Taken($"{wanted} {i}")) return $"{wanted} {i}";
    }
}
