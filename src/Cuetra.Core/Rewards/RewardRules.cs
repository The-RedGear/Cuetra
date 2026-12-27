namespace Cuetra.Core.Rewards;

/// <summary>Saved in Rewards/rules.json. The live show state that turns rewards on and off.</summary>
public sealed class RewardRulesFile
{
    /// <summary>The mode the stream is in. It is one of the names on the Rewards page.</summary>
    public string Mode { get; set; } = "Default";
    /// <summary>The Twitch game or category being streamed.</summary>
    public string Game { get; set; } = "";
    /// <summary>The OBS, Streamlabs or Meld scene on program, or a scene picked on the Rewards page.</summary>
    public string Scene { get; set; } = "";
    /// <summary>Tag overrides: on or off. A tag that is not listed follows the reward rules.</summary>
    public Dictionary<string, string> Tags { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Tags shown on the Rewards page. Null means the starting set has not been saved yet. An empty list means the streamer removed them all.</summary>
    public List<string>? KnownTags { get; set; }
    /// <summary>Modes shown on the Rewards page. Null means the starting set has not been saved yet. An empty list means the streamer removed them all.</summary>
    public List<string>? KnownModes { get; set; }
    /// <summary>Scenes the streamer named, plus scenes Cuetra has seen. Null means none have been saved yet.</summary>
    public List<string>? KnownScenes { get; set; }
}

/// <summary>
/// Gizmos-style availability: tags, the game being streamed, the scene, the stream mode, and
/// rewards that block others because they overlap. A forced-on tag skips game, scene and mode.
/// A forced-off tag turns off every reward that has that tag.
/// </summary>
public static class RewardRules
{
    /// <summary>A starting set. The streamer can rename or remove these and add their own.</summary>
    public static readonly string[] BuiltInModes = ["Default", "Lobby", "In-Game", "Event", "Ranked", "Shared Chat"];
    public static readonly string[] BuiltInTags =
    [
        "Sound Effect", "TTS", "Challenge", "Activity", "Customization", "Smart Command", "Combat", "Overlay", "Text Input", "Utility",
    ];

    /// <summary>Why this reward is held right now, or null when the rules let it through.</summary>
    public static string? HoldReason(Reward reward, IReadOnlyList<Reward> all, RewardRulesFile rules)
    {
        if (WhyHeld(reward, rules, skipBlocks: true) is { } own) return own;
        foreach (var other in all)
        {
            if (other.Id == reward.Id) continue;
            if (!other.Enabled) continue;
            if (WhyHeld(other, rules, skipBlocks: true) is not null) continue;
            if (other.Blocks.Any(name => name.Equals(reward.Name, StringComparison.OrdinalIgnoreCase) || name.Equals(reward.Id, StringComparison.OrdinalIgnoreCase)))
                return $"{reward.Name} is off while {other.Name} is available, because they overlap.";
        }
        return null;
    }

    public static string TagState(RewardRulesFile rules, string tag)
    {
        foreach (var (name, state) in rules.Tags)
            if (name.Equals(tag, StringComparison.OrdinalIgnoreCase))
                return state.Equals("on", StringComparison.OrdinalIgnoreCase) ? "on" : state.Equals("off", StringComparison.OrdinalIgnoreCase) ? "off" : "auto";
        return "auto";
    }

    static string? WhyHeld(Reward reward, RewardRulesFile rules, bool skipBlocks)
    {
        _ = skipBlocks;
        var tags = reward.Tags;
        foreach (var tag in tags)
            if (TagState(rules, tag) == "off")
                return $"{reward.Name} is off because the {tag} tag is off.";

        foreach (var tag in reward.TagsOff)
            if (TagState(rules, tag) == "on")
                return $"{reward.Name} is off while the {tag} tag is on.";

        var forced = tags.Any(tag => TagState(rules, tag) == "on");
        if (forced) return null;

        var mode = string.IsNullOrWhiteSpace(rules.Mode) ? "Default" : rules.Mode.Trim();
        if (reward.ModesOff.Any(m => m.Equals(mode, StringComparison.OrdinalIgnoreCase)))
            return $"{reward.Name} is off in {mode} mode.";
        if (reward.Modes.Count > 0 && !reward.Modes.Any(m => m.Equals(mode, StringComparison.OrdinalIgnoreCase)))
            return $"{reward.Name} is for {Join(reward.Modes)} mode, and the stream is in {mode}.";

        var game = rules.Game.Trim();
        if (game.Length > 0 && reward.GamesOff.Any(g => g.Equals(game, StringComparison.OrdinalIgnoreCase)))
            return $"{reward.Name} is off while you stream {game}.";
        if (reward.Games.Count > 0)
        {
            if (game.Length == 0) return $"{reward.Name} is for {Join(reward.Games)}. Cuetra does not know the game yet.";
            if (!reward.Games.Any(g => g.Equals(game, StringComparison.OrdinalIgnoreCase)))
                return $"{reward.Name} is for {Join(reward.Games)}, and you are streaming {game}.";
        }

        var scene = rules.Scene.Trim();
        if (scene.Length > 0 && reward.ScenesOff.Any(s => s.Equals(scene, StringComparison.OrdinalIgnoreCase)))
            return $"{reward.Name} is off on the {scene} scene.";
        if (reward.Scenes.Count > 0)
        {
            if (scene.Length == 0) return $"{reward.Name} is for the {Join(reward.Scenes)} scene. Cuetra does not know the scene yet.";
            if (!reward.Scenes.Any(s => s.Equals(scene, StringComparison.OrdinalIgnoreCase)))
                return $"{reward.Name} is for the {Join(reward.Scenes)} scene, and the scene is {scene}.";
        }
        return null;
    }

    static string Join(IReadOnlyList<string> items) => items.Count switch
    {
        0 => "",
        1 => items[0],
        2 => items[0] + " or " + items[1],
        _ => string.Join(", ", items.Take(items.Count - 1)) + " or " + items[^1],
    };
}
