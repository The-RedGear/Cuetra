using System.Text.Json;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Recipes;

/// <summary>
/// Rules for Variants recipes. The first tab, Base, holds the steps. Every other tab is a variant:
/// it has values to match, like a router case, and a list of setting changes for steps on Base,
/// found by step id. A run picks the first variant that matches and runs a copy of the Base steps
/// with that variant's changes put in. The Base steps themselves never change.
/// </summary>
public static class RecipeVariants
{
    /// <summary>The name of the first tab, the one that holds the steps.</summary>
    public const string Base = "Base";

    /// <summary>A new step id: eight letters and digits, unlikely to repeat inside one recipe.</summary>
    public static string NewId() => Guid.NewGuid().ToString("N")[..8];

    /// <summary>Gives the step an id if it has none, and returns it.</summary>
    public static string EnsureId(Step step) => step.Id is { Length: > 0 } id ? id : step.Id = NewId();

    /// <summary>Every step in the list, inner steps too, top first.</summary>
    public static IEnumerable<Step> All(IEnumerable<Step> steps)
    {
        foreach (var s in steps)
        {
            yield return s;
            foreach (var kids in new[] { s.Then, s.Else, s.Steps })
                if (kids is not null)
                    foreach (var inner in All(kids)) yield return inner;
        }
    }

    /// <summary>The step with this id, or null when no step has it any more.</summary>
    public static Step? Find(IEnumerable<Step> steps, string id) =>
        All(steps).FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>The Base tab's steps.</summary>
    public static List<Step> BaseSteps(Recipe r) => r.States is { Count: > 0 } s ? s[0].Steps : r.Steps;

    /// <summary>What a variant changes on this step, by setting name. Empty when it changes nothing.</summary>
    public static IReadOnlyDictionary<string, string> ChangesFor(RecipeState variant, Step step) =>
        step.Id is { Length: > 0 } id && variant.Changes is { } all
            && all.FirstOrDefault(c => c.Key.Equals(id, StringComparison.OrdinalIgnoreCase)).Value is { } mine
            ? mine
            : new Dictionary<string, string>();

    /// <summary>
    /// Keeps what the step editor changed as this variant's changes to the step: every setting that
    /// now differs from the Base step becomes a change, and one put back to the Base value is no
    /// longer a change. Only settings count; turning the step off or its inner steps stay with Base.
    /// Returns how many settings the variant now changes on this step.
    /// </summary>
    public static int Record(RecipeState variant, Step baseStep, Step edited)
    {
        var id = EnsureId(baseStep);
        var changes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in baseStep.Args.Keys.Concat(edited.Args.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            // A setting Base never stored counts as its default, which is what the step editor fills in.
            var was = baseStep.Arg(name) ?? DefaultOf(baseStep.Kind, name) ?? "";
            var now = edited.Arg(name) ?? "";
            if (!string.Equals(was, now, StringComparison.Ordinal)) changes[name] = now;
        }
        variant.Changes ??= new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var key = variant.Changes.Keys.FirstOrDefault(k => k.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? id;
        if (changes.Count == 0) variant.Changes.Remove(key);
        else variant.Changes[key] = changes;
        if (variant.Changes.Count == 0) variant.Changes = null;
        return changes.Count;
    }

    static string? DefaultOf(string kind, string name) =>
        Catalog.Step(kind)?.Args.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } spec
            ? spec.Default ?? (spec.Kind == ArgKind.Bool ? "false" : null)
            : null;

    /// <summary>Back to Base: the variant stops changing this step. True when it changed something.</summary>
    public static bool Forget(RecipeState variant, Step step)
    {
        if (step.Id is not { Length: > 0 } id || variant.Changes is null) return false;
        var key = variant.Changes.Keys.FirstOrDefault(k => k.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (key is null) return false;
        variant.Changes.Remove(key);
        if (variant.Changes.Count == 0) variant.Changes = null;
        return true;
    }

    /// <summary>
    /// A copy of the Base steps with the variant's changes put in. Changes to steps that are no
    /// longer on Base are left out and returned in <paramref name="missing"/>, by step id, so the
    /// run can say so instead of quietly skipping them.
    /// </summary>
    public static List<Step> Apply(List<Step> baseSteps, RecipeState variant, out List<string> missing)
    {
        var copy = JsonSerializer.Deserialize<List<Step>>(JsonSerializer.Serialize(baseSteps, Json.Pretty), Json.Pretty) ?? new List<Step>();
        missing = new List<string>();
        foreach (var (id, settings) in variant.Changes ?? new())
        {
            if (Find(copy, id) is not { } step) { missing.Add(id); continue; }
            foreach (var (name, value) in settings) step.Args[name] = value;
        }
        return copy;
    }

    /// <summary>
    /// The variant whose values take this value, as an index into the tabs (1 and up), or 0 for
    /// Base when none does. Base itself is never matched.
    /// </summary>
    public static int Pick(Recipe r, string value)
    {
        var states = r.States ?? new();
        for (var i = 1; i < states.Count; i++)
            if (RecipeStates.Matches(states[i], value)) return i;
        return 0;
    }

    /// <summary>
    /// Step ids that appear twice, which happens when steps are copied by hand in the file: every
    /// step after the first gets a new id, so a variant's change lands on one step only.
    /// </summary>
    public static void FixRepeatedIds(Recipe r)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in All(BaseSteps(r)))
            if (s.Id is { Length: > 0 } id && !seen.Add(id)) s.Id = NewId();
    }

    /// <summary>
    /// Drops changes to steps that are no longer on Base. Called after an edit in the app, where
    /// deleting a step is what took them away. Returns how many steps' changes were dropped.
    /// </summary>
    public static int DropMissing(Recipe r)
    {
        if (r.Type != RecipeType.Variants || r.States is not { Count: > 1 } states) return 0;
        var ids = All(states[0].Steps).Where(s => s.Id is { Length: > 0 }).Select(s => s.Id!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var dropped = 0;
        foreach (var v in states.Skip(1))
        {
            if (v.Changes is null) continue;
            foreach (var gone in v.Changes.Keys.Where(k => !ids.Contains(k)).ToList()) { v.Changes.Remove(gone); dropped++; }
            if (v.Changes.Count == 0) v.Changes = null;
        }
        return dropped;
    }

    /// <summary>How many settings a variant changes, over all steps.</summary>
    public static int Count(RecipeState variant) => variant.Changes?.Values.Sum(c => c.Count) ?? 0;
}
