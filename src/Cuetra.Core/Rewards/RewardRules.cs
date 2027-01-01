namespace Cuetra.Core.Rewards;

/// <summary>Saved in Rewards/rules.json. The live show state that turns rewards on and off.</summary>
public sealed class RewardRulesFile
{
    /// <summary>Before stream modes: the reward mode. Read once to move it to Modes, then always Default.</summary>
    public string Mode { get; set; } = "Default";
    /// <summary>The Twitch game or category being streamed.</summary>
    public string Game { get; set; } = "";
    /// <summary>The OBS, Streamlabs or Meld scene on program, or a scene picked on the Rewards page.</summary>
    public string Scene { get; set; } = "";
    /// <summary>Before tags were plain labels: the tag switches (on or off). Read once when Cuetra starts, then empty.</summary>
    public Dictionary<string, string> Tags { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Tags on Modes > Tags. Null means the starting set has not been saved yet. An empty list means the streamer removed them all.</summary>
    public List<string>? KnownTags { get; set; }
    /// <summary>Before stream modes: the reward modes. Read once to move them to Modes, then empty.</summary>
    public List<string>? KnownModes { get; set; }
    /// <summary>Scenes the streamer named, plus scenes Cuetra has seen. Null means none have been saved yet.</summary>
    public List<string>? KnownScenes { get; set; }
}

/// <summary>
/// Gizmos-style availability: the stream mode (from Modes), the game being streamed, the scene, and
/// rewards that block others because they overlap. The stream mode comes first and nothing skips it.
/// Tags are plain labels: a mode can turn off every reward with a tag, but a tag itself holds nothing.
/// </summary>
public static class RewardRules
{
    /// <summary>The starting set of the old reward modes, so moving them to stream modes can leave an untouched set behind.</summary>
    public static readonly string[] BuiltInModes = ["Default", "Lobby", "In-Game", "Event", "Ranked", "Shared Chat"];
    public static readonly string[] BuiltInTags =
    [
        "Sound Effect", "TTS", "Challenge", "Activity", "Customization", "Smart Command", "Combat", "Overlay", "Text Input", "Utility",
    ];

    /// <summary>Why this reward is held right now, or null when the rules let it through.</summary>
    public static string? HoldReason(Reward reward, IReadOnlyList<Reward> all, RewardRulesFile rules, Func<Reward, string?>? mode = null)
    {
        if (mode?.Invoke(reward) is { } byMode) return byMode;
        if (WhyHeld(reward, rules, skipBlocks: true) is { } own) return own;
        foreach (var other in all)
        {
            if (other.Id == reward.Id) continue;
            if (!other.Enabled) continue;
            if (mode?.Invoke(other) is not null || WhyHeld(other, rules, skipBlocks: true) is not null) continue;
            if (other.Blocks.Any(name => name.Equals(reward.Name, StringComparison.OrdinalIgnoreCase) || name.Equals(reward.Id, StringComparison.OrdinalIgnoreCase)))
                return $"{reward.Name} is off while {other.Name} is available, because they overlap.";
        }
        return null;
    }

    static string? WhyHeld(Reward reward, RewardRulesFile rules, bool skipBlocks)
    {
        _ = skipBlocks;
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
