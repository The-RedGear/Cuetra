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

    /// <summary>Every tag the streamer can switch: the ones they keep, plus any a reward still uses.</summary>
    public IReadOnlyList<string> TagsInUse()
    {
        lock (_gate)
        {
            return (_rules.KnownTags ?? RewardRules.BuiltInTags.ToList())
                .Concat(_file.Rewards.SelectMany(r => r.Tags.Concat(r.TagsOff)))
                .Concat(_rules.Tags.Keys)
                .Where(t => t.Trim().Length > 0)
                .Select(t => t.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    /// <summary>Adds a tag the streamer named. The starting tags are only a first set.</summary>
    public void AddTag(string tag)
    {
        tag = CleanTag(tag);
        lock (_gate)
        {
            _rules.KnownTags ??= new();
            if (TagsInUseUnlocked().Any(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase)))
                throw new RewardException($"There is already a tag called {tag}.");
            _rules.KnownTags.Add(tag);
            SaveRules();
        }
        _activity.Info("rewards", $"Added the tag {tag}. Put it on a reward, then use its switch or a Change reward tag step.");
        Raise();
    }

    /// <summary>Renames a tag on every reward and on its switch.</summary>
    public async Task RenameTagAsync(string from, string to, CancellationToken ct = default)
    {
        from = CleanTag(from);
        to = CleanTag(to);
        if (from.Equals(to, StringComparison.Ordinal)) return;
        lock (_gate)
        {
            if (!from.Equals(to, StringComparison.OrdinalIgnoreCase) && TagsInUseUnlocked().Any(t => t.Equals(to, StringComparison.OrdinalIgnoreCase)))
                throw new RewardException($"There is already a tag called {to}.");
            foreach (var reward in _file.Rewards)
            {
                ReplaceTag(reward.Tags, from, to);
                ReplaceTag(reward.TagsOff, from, to);
            }
            _rules.KnownTags ??= new();
            var at = _rules.KnownTags.FindIndex(t => t.Equals(from, StringComparison.OrdinalIgnoreCase));
            if (at >= 0) _rules.KnownTags[at] = to;
            else _rules.KnownTags.Add(to);
            var key = _rules.Tags.Keys.FirstOrDefault(k => k.Equals(from, StringComparison.OrdinalIgnoreCase));
            if (key is not null)
            {
                var state = _rules.Tags[key];
                _rules.Tags.Remove(key);
                _rules.Tags[to] = state;
            }
            SaveRewards();
            SaveRules();
        }
        _activity.Info("rewards", $"Renamed the tag {from} to {to}.");
        await ApplyHoldsAsync(ct).ConfigureAwait(false);
        Raise();
    }

    /// <summary>Takes a tag off the Rewards page. Rewards that still use it have to be changed first.</summary>
    public void RemoveTag(string tag)
    {
        tag = CleanTag(tag);
        lock (_gate)
        {
            var used = _file.Rewards.Where(r => r.Tags.Concat(r.TagsOff).Any(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase))).Select(r => r.Name).ToList();
            if (used.Count > 0)
                throw new RewardException($"{tag} is still on {string.Join(", ", used)}. Take it off those rewards first.");
            _rules.KnownTags ??= new();
            _rules.KnownTags.RemoveAll(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase));
            var key = _rules.Tags.Keys.FirstOrDefault(k => k.Equals(tag, StringComparison.OrdinalIgnoreCase));
            if (key is not null) _rules.Tags.Remove(key);
            SaveRules();
        }
        _activity.Info("rewards", $"Removed the tag {tag}.");
        Raise();
    }

    List<string> TagsInUseUnlocked() =>
        (_rules.KnownTags ?? new List<string>())
            .Concat(_file.Rewards.SelectMany(r => r.Tags.Concat(r.TagsOff)))
            .Concat(_rules.Tags.Keys)
            .Where(t => t.Trim().Length > 0)
            .Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    static string CleanTag(string tag)
    {
        tag = tag.Trim();
        if (tag.Length == 0) throw new RewardException("Give the tag a name.");
        if (tag.Length > 40) throw new RewardException("A tag name can be 40 characters.");
        return tag;
    }

    static void ReplaceTag(List<string> tags, string from, string to)
    {
        for (var i = 0; i < tags.Count; i++)
            if (tags[i].Equals(from, StringComparison.OrdinalIgnoreCase)) tags[i] = to;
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
        KnownTags = rules.KnownTags?.ToList(),
    };
}
