using Cuetra.Core.Recipes;
using Cuetra.Core.Rewards;

namespace Cuetra.Core.Mods;

/// <summary>A chat command, as a mod with "library" sees it. Command is the words viewers type, like !spin.</summary>
public sealed record ModLibraryCommand(string Command, string Recipe, IReadOnlyList<string> Tags, bool Enabled);

/// <summary>A reward, as a mod with "library" sees it. Cost is in Currency: a currency's name, or Channel Points.</summary>
public sealed record ModLibraryReward(string Name, IReadOnlyList<string> Tags, long? Cost, string? Currency, bool Enabled);

/// <summary>A recipe that has at least one trigger. Trigger says what starts it, like "command !spin".</summary>
public sealed record ModLibraryRecipe(string Name, string Trigger, bool Enabled);

/// <summary>
/// The show's library a mod may read with the "library" need: chat commands, rewards, recipes that
/// something starts, and the tags rewards and commands share. Read only: a mod never changes these.
/// </summary>
public sealed record ModLibrary(
    IReadOnlyList<ModLibraryCommand> Commands,
    IReadOnlyList<ModLibraryReward> Rewards,
    IReadOnlyList<ModLibraryRecipe> Recipes,
    IReadOnlyList<string> Tags)
{
    public static readonly ModLibrary Empty = new(Array.Empty<ModLibraryCommand>(), Array.Empty<ModLibraryReward>(), Array.Empty<ModLibraryRecipe>(), Array.Empty<string>());

    /// <summary>Builds the library from the recipes, the rewards and the tag list. CurrencyName turns a currency id into its name.</summary>
    public static ModLibrary Build(IEnumerable<Recipe> recipes, IEnumerable<Reward> rewards, IEnumerable<string> tags, Func<string, string?>? currencyName = null)
    {
        var list = recipes.ToList();
        var commands = list
            .SelectMany(r => r.Triggers
                .Where(t => t.Kind == TriggerKind.Command && !t.SharesCommand && !string.IsNullOrWhiteSpace(t.Command))
                .Select(t => new ModLibraryCommand(t.Command!.Trim(), r.Name, Clean(t.Options?.Tags), r.Enabled && t.Enabled)))
            .GroupBy(c => c.Command, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(c => c.Command, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var recipeList = list
            .Where(r => r.Triggers.Count > 0 && r.Name.Trim().Length > 0)
            .Select(r => new ModLibraryRecipe(r.Name.Trim(), string.Join(", ", r.Triggers.Select(Describe)), r.Enabled))
            .GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var rewardList = rewards
            .Where(r => r.Name.Trim().Length > 0)
            .Select(r => r.PointsCost is { } points
                ? new ModLibraryReward(r.Name.Trim(), Clean(r.Tags), points, CurrencyName(r.Currency), r.Enabled)
                : new ModLibraryReward(r.Name.Trim(), Clean(r.Tags), r.TwitchCost, r.TwitchCost is null ? null : "Channel Points", r.Enabled))
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var tagList = Clean(tags).OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();
        return new ModLibrary(commands, rewardList, recipeList, tagList);

        string? CurrencyName(string? id) => id is null ? null : currencyName?.Invoke(id) ?? id;
    }

    static IReadOnlyList<string> Clean(IEnumerable<string>? names) =>
        (names ?? Array.Empty<string>()).Select(n => n.Trim()).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    static string Describe(Trigger t) => t.Kind switch
    {
        TriggerKind.Command => t.SharesCommand ? "a shared command" : $"command {t.Command?.Trim()}",
        TriggerKind.Timer => $"timer {t.Timer}",
        _ => $"{t.Source} {t.Type}".Trim(),
    } + (t.Enabled ? "" : " (off)");
}
