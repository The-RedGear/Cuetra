using System.Text.Json;
using System.Text.Json.Nodes;

namespace Cuetra.Core.Recipes;

/// <summary>
/// Recognizes a recipe file written by the first version of Cuetra, before the rebuild. Its app wrote
/// capitalized names, a trigger as Id, Source, Type and Filters (no Kind), and a step as Id, Kind, Args
/// and Children. Today's names load in any case, so capitals alone prove nothing: every part has to
/// have the old shape, and one name the old app never wrote means the file is not treated as old.
/// </summary>
public static class FirstVersionRecipe
{
    static readonly string[] RecipeNeeds = { "Id", "Triggers", "Steps" };
    static readonly string[] RecipeAllows = { "Id", "Name", "Queue", "Triggers", "Steps", "Chrome", "Enabled" };
    static readonly string[] TriggerNeeds = { "Id", "Source", "Type", "Filters" };
    static readonly string[] TriggerAllows = { "Id", "Source", "Type", "Filters", "Chrome" };
    static readonly string[] StepShape = { "Id", "Kind", "Args", "Children" };

    public static bool Is(JsonObject root) =>
        Has(root, RecipeNeeds, RecipeAllows)
        && IsText(root["Id"])
        && root["Triggers"] is JsonArray triggers
        && root["Steps"] is JsonArray steps
        && triggers.Count + steps.Count > 0
        && triggers.All(IsTrigger)
        && steps.All(IsStep);

    static bool IsTrigger(JsonNode? node) =>
        node is JsonObject t && Has(t, TriggerNeeds, TriggerAllows) && IsText(t["Id"]) && IsText(t["Source"]) && IsText(t["Type"]);

    static bool IsStep(JsonNode? node) =>
        node is JsonObject s && Has(s, StepShape, StepShape) && IsText(s["Id"]) && IsText(s["Kind"])
        && s["Args"] is null or JsonObject
        && (s["Children"] is null || s["Children"] is JsonArray children && children.All(IsStep));

    static bool Has(JsonObject o, string[] needs, string[] allows) =>
        needs.All(o.ContainsKey) && o.All(p => allows.Contains(p.Key, StringComparer.Ordinal));

    static bool IsText(JsonNode? node) => node?.GetValueKind() == JsonValueKind.String;
}
