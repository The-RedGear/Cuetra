using Cuetra.Core.Storage;

namespace Cuetra.Core.Rewards;

public sealed partial class RewardService
{
    /// <summary>The live mode, game, scene and tag switches.</summary>
    public RewardRulesFile Rules { get { lock (_gate) return CopyRules(_rules); } }

    /// <summary>Why this reward is held by its tags, game, scene, mode or an overlapping reward. Null when it can be redeemed.</summary>
    public string? HoldReason(Reward reward)
    {
        lock (_gate) return RewardRules.HoldReason(reward, _file.Rewards, _rules);
    }

    /// <summary>Every tag in use, plus the built-in Gizmos tags, for the switches on the Rewards page.</summary>
    public IReadOnlyList<string> TagsInUse()
    {
        lock (_gate)
        {
            return RewardRules.BuiltInTags
                .Concat(_file.Rewards.SelectMany(r => r.Tags.Concat(r.TagsOff)))
                .Concat(_rules.Tags.Keys)
                .Where(t => t.Trim().Length > 0)
                .Select(t => t.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public string TagState(string tag)
    {
        lock (_gate) return RewardRules.TagState(_rules, tag);
    }

    /// <summary>on, off, or auto. Auto follows each reward's own game, scene and mode rules.</summary>
    public async Task SetTagAsync(string tag, string state, CancellationToken ct = default)
    {
        tag = tag.Trim();
        if (tag.Length == 0) throw new RewardException("Name the tag to turn on or off.");
        state = state.Trim().ToLowerInvariant();
        if (state is not ("on" or "off" or "auto")) throw new RewardException("A tag is on, off, or auto.");
        lock (_gate)
        {
            var key = _rules.Tags.Keys.FirstOrDefault(k => k.Equals(tag, StringComparison.OrdinalIgnoreCase));
            if (key is not null) _rules.Tags.Remove(key);
            if (state != "auto") _rules.Tags[tag] = state;
            SaveRules();
        }
        _activity.Info("rewards", state == "auto"
            ? $"The {tag} tag follows each reward's own rules again."
            : state == "on"
                ? $"The {tag} tag is on. Rewards with that tag ignore game, scene and mode until you set the tag back to auto."
                : $"The {tag} tag is off. Rewards with that tag stay off until you turn the tag back on.");
        await ApplyHoldsAsync(ct).ConfigureAwait(false);
        Raise();
    }

    public async Task SetModeAsync(string mode, CancellationToken ct = default)
    {
        mode = string.IsNullOrWhiteSpace(mode) ? "Default" : mode.Trim();
        lock (_gate) { _rules.Mode = mode; SaveRules(); }
        _activity.Info("rewards", $"Stream mode is {mode}. Rewards follow their mode rules.");
        await ApplyHoldsAsync(ct).ConfigureAwait(false);
        Raise();
    }

    public async Task SetGameAsync(string game, CancellationToken ct = default)
    {
        game = game.Trim();
        lock (_gate)
        {
            if (string.Equals(_rules.Game, game, StringComparison.Ordinal)) return;
            _rules.Game = game;
            SaveRules();
        }
        if (game.Length > 0) _activity.Info("rewards", $"The stream category is {game}. Rewards follow their game rules.");
        await ApplyHoldsAsync(ct).ConfigureAwait(false);
        Raise();
    }

    public async Task SetSceneAsync(string scene, CancellationToken ct = default)
    {
        scene = scene.Trim();
        lock (_gate)
        {
            if (string.Equals(_rules.Scene, scene, StringComparison.Ordinal)) return;
            _rules.Scene = scene;
            SaveRules();
        }
        if (scene.Length > 0) _activity.Info("rewards", $"The scene is {scene}. Rewards follow their scene rules.");
        await ApplyHoldsAsync(ct).ConfigureAwait(false);
        Raise();
    }

    /// <summary>Pauses or resumes Twitch copies so held rewards cannot be redeemed there either.</summary>
    public async Task ApplyHoldsAsync(CancellationToken ct = default)
    {
        foreach (var reward in Rewards.Where(r => r.OnTwitch || r.TwitchId is not null))
            await PushToTwitchAsync(reward, ct).ConfigureAwait(false);
    }

    Reward ForTwitch(Reward reward)
    {
        var copy = reward.Copy();
        if (HoldReason(reward) is not null) copy.Paused = true;
        return copy;
    }

    void SaveRules()
    {
        try { AtomicFile.WriteJson(_rulesPath, _rules); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _activity.Error("rewards", $"Could not save the reward rules (Rewards/rules.json): {ex.Message}");
            throw new RewardException($"Could not save the reward rules: {ex.Message}");
        }
    }

    static RewardRulesFile CopyRules(RewardRulesFile rules) => new()
    {
        Mode = rules.Mode,
        Game = rules.Game,
        Scene = rules.Scene,
        Tags = new Dictionary<string, string>(rules.Tags, StringComparer.OrdinalIgnoreCase),
    };
}
