using Cuetra.Core.Storage;

namespace Cuetra.Core.Rewards;

public sealed partial class RewardService
{
    /// <summary>The live game and scene, and the tags you keep.</summary>
    public RewardRulesFile Rules { get { lock (_gate) return CopyRules(_rules); } }

    /// <summary>Why this reward is held by the stream mode, its game, scene or an overlapping reward. Null when it can be redeemed.</summary>
    public string? HoldReason(Reward reward)
    {
        var mode = ModeHold;
        lock (_gate) return RewardRules.HoldReason(reward, _file.Rewards, _rules, mode);
    }

    /// <summary>Why the current stream mode turns a reward off, or null. Set by the host from Modes.</summary>
    public Func<Reward, string?>? ModeHold { get; set; }

    /// <summary>The tags on commands and on recipes, with each command's or recipe's name. Set by the host from the recipes, so tags are one list for rewards, commands and recipes.</summary>
    public Func<IReadOnlyList<(string Command, IReadOnlyList<string> Tags)>>? CommandTags { get; set; }

    /// <summary>Every tag: the ones you keep, plus any a reward or command still uses.</summary>
    public IReadOnlyList<string> TagsInUse()
    {
        var commands = CommandTagList();
        lock (_gate)
            return TagsInUseUnlocked(commands).OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The rewards and the commands that have this tag, by name.</summary>
    public (IReadOnlyList<string> Rewards, IReadOnlyList<string> Commands) TagUse(string tag)
    {
        tag = tag.Trim();
        var commands = CommandTagList().Where(c => c.Tags.Any(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase))).Select(c => c.Command).ToList();
        lock (_gate)
            return (_file.Rewards.Where(r => r.Tags.Any(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase))).Select(r => r.Name).ToList(), commands);
    }

    IReadOnlyList<(string Command, IReadOnlyList<string> Tags)> CommandTagList() =>
        CommandTags?.Invoke() ?? Array.Empty<(string, IReadOnlyList<string>)>();

    /// <summary>Adds a tag the streamer named. The starting tags are only a first set.</summary>
    public void AddTag(string tag)
    {
        tag = CleanTag(tag);
        var commands = CommandTagList();
        lock (_gate)
        {
            _rules.KnownTags ??= new();
            if (TagsInUseUnlocked(commands).Any(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase)))
                throw new RewardException($"There is already a tag called {tag}.");
            _rules.KnownTags.Add(tag);
            SaveRules();
        }
        _activity.Info("rewards", $"Added the tag {tag}. Put it on rewards and commands in their editors, then pick it in a stream mode to turn them all off together.");
        Raise();
    }

    /// <summary>Renames a tag on every reward. Commands and stream modes follow through Renamed.</summary>
    public async Task RenameTagAsync(string from, string to, CancellationToken ct = default)
    {
        from = CleanTag(from);
        to = CleanTag(to);
        if (from.Equals(to, StringComparison.Ordinal)) return;
        var commands = CommandTagList();
        lock (_gate)
        {
            if (!from.Equals(to, StringComparison.OrdinalIgnoreCase) && TagsInUseUnlocked(commands).Any(t => t.Equals(to, StringComparison.OrdinalIgnoreCase)))
                throw new RewardException($"There is already a tag called {to}.");
            foreach (var reward in _file.Rewards)
                ReplaceTag(reward.Tags, from, to);
            _rules.KnownTags ??= new();
            var at = _rules.KnownTags.FindIndex(t => t.Equals(from, StringComparison.OrdinalIgnoreCase));
            if (at >= 0) _rules.KnownTags[at] = to;
            else _rules.KnownTags.Add(to);
            SaveRewards();
            SaveRules();
        }
        _activity.Info("rewards", $"Renamed the tag {from} to {to}.");
        Renamed?.Invoke(Recipes.NamedThing.RewardTag, from, to);
        await ApplyHoldsAsync(ct).ConfigureAwait(false);
        Raise();
    }

    /// <summary>Takes a tag off the list. Rewards and commands that still use it have to be changed first.</summary>
    public void RemoveTag(string tag)
    {
        tag = CleanTag(tag);
        var (_, commands) = TagUse(tag);
        lock (_gate)
        {
            var used = _file.Rewards.Where(r => r.Tags.Any(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase))).Select(r => r.Name).Concat(commands).ToList();
            if (used.Count > 0)
                throw new RewardException($"{tag} is still on {string.Join(", ", used)}. Take it off those first.");
            _rules.KnownTags ??= new();
            _rules.KnownTags.RemoveAll(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase));
            SaveRules();
        }
        _activity.Info("rewards", $"Removed the tag {tag}.");
        Raise();
    }

    List<string> TagsInUseUnlocked(IReadOnlyList<(string Command, IReadOnlyList<string> Tags)> commands) =>
        (_rules.KnownTags ?? new List<string>())
            .Concat(_file.Rewards.SelectMany(r => r.Tags))
            .Concat(commands.SelectMany(c => c.Tags))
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

    static void ReplaceTag(List<string> tags, string from, string to) => ReplaceName(tags, from, to);

    static void ReplaceName(List<string> names, string from, string to)
    {
        for (var i = 0; i < names.Count; i++)
            if (names[i].Equals(from, StringComparison.OrdinalIgnoreCase)) names[i] = to;
    }

    /// <summary>What the old reward modes held, taken once by stream modes (Modes/StreamModes.cs).</summary>
    public sealed record OldModes(string Current, IReadOnlyList<string> KnownModes, IReadOnlyList<(Reward Reward, List<string> Only, List<string> Off)> Rewards);

    /// <summary>
    /// Hands over the modes from before stream modes, then clears them from the rewards and the rules,
    /// so the old lists never turn a reward off again.
    /// </summary>
    public OldModes TakeOldModes()
    {
        lock (_gate)
        {
            var known = (_rules.KnownModes ?? new()).ToList();
            // The starting set nobody changed is not a list of the streamer's own modes.
            if (known.Count == RewardRules.BuiltInModes.Length && known.Zip(RewardRules.BuiltInModes).All(p => p.First.Equals(p.Second, StringComparison.OrdinalIgnoreCase)))
                known.Clear();
            var used = _file.Rewards.Where(r => r.Modes.Count + r.ModesOff.Count > 0)
                .Select(r => (r.Copy(), r.Modes.ToList(), r.ModesOff.ToList())).ToList();
            var old = new OldModes(_rules.Mode ?? "", known, used);
            foreach (var r in _file.Rewards) { r.Modes.Clear(); r.ModesOff.Clear(); }
            _rules.Mode = "Default";
            _rules.KnownModes = new();
            if (used.Count > 0) SaveRewards();
            SaveRules();
            return old;
        }
    }

    /// <summary>Every scene the streamer can pick: the ones they keep, scenes Cuetra has seen, and any a reward still uses.</summary>
    public IReadOnlyList<string> ScenesInUse()
    {
        lock (_gate) return NamesInUse(_rules.KnownScenes, _file.Rewards.SelectMany(r => r.Scenes.Concat(r.ScenesOff)), _rules.Scene);
    }

    /// <summary>Adds a scene name the streamer uses for reward holds.</summary>
    public void AddScene(string scene)
    {
        scene = CleanName(scene, "scene");
        lock (_gate)
        {
            _rules.KnownScenes ??= new();
            if (ScenesInUseUnlocked().Any(s => s.Equals(scene, StringComparison.OrdinalIgnoreCase)))
                throw new RewardException($"There is already a scene called {scene}.");
            _rules.KnownScenes.Add(scene);
            SaveRules();
        }
        _activity.Info("rewards", $"Added the scene {scene}. Pick it to hold rewards for that scene, or let OBS, Streamlabs or Meld set the scene.");
        Raise();
    }

    /// <summary>Renames a scene on every reward and, when it is the current scene, on the live show.</summary>
    public async Task RenameSceneAsync(string from, string to, CancellationToken ct = default)
    {
        from = CleanName(from, "scene");
        to = CleanName(to, "scene");
        if (from.Equals(to, StringComparison.Ordinal)) return;
        lock (_gate)
        {
            if (!from.Equals(to, StringComparison.OrdinalIgnoreCase) && ScenesInUseUnlocked().Any(s => s.Equals(to, StringComparison.OrdinalIgnoreCase)))
                throw new RewardException($"There is already a scene called {to}.");
            foreach (var reward in _file.Rewards)
            {
                ReplaceName(reward.Scenes, from, to);
                ReplaceName(reward.ScenesOff, from, to);
            }
            _rules.KnownScenes ??= new();
            var at = _rules.KnownScenes.FindIndex(s => s.Equals(from, StringComparison.OrdinalIgnoreCase));
            if (at >= 0) _rules.KnownScenes[at] = to;
            else _rules.KnownScenes.Add(to);
            if (_rules.Scene.Equals(from, StringComparison.OrdinalIgnoreCase)) _rules.Scene = to;
            SaveRewards();
            SaveRules();
        }
        _activity.Info("rewards", $"Renamed the scene {from} to {to}.");
        Renamed?.Invoke(Recipes.NamedThing.RewardScene, from, to);
        await ApplyHoldsAsync(ct).ConfigureAwait(false);
        Raise();
    }

    /// <summary>Takes a scene off the Rewards page. Rewards that still use it have to be changed first.</summary>
    public async Task RemoveSceneAsync(string scene, CancellationToken ct = default)
    {
        scene = CleanName(scene, "scene");
        var cleared = false;
        lock (_gate)
        {
            var used = _file.Rewards.Where(r => r.Scenes.Concat(r.ScenesOff).Any(s => s.Equals(scene, StringComparison.OrdinalIgnoreCase))).Select(r => r.Name).ToList();
            if (used.Count > 0)
                throw new RewardException($"{scene} is still on {string.Join(", ", used)}. Take it off those rewards first.");
            _rules.KnownScenes ??= new();
            _rules.KnownScenes.RemoveAll(s => s.Equals(scene, StringComparison.OrdinalIgnoreCase));
            if (_rules.Scene.Equals(scene, StringComparison.OrdinalIgnoreCase))
            {
                _rules.Scene = "";
                cleared = true;
            }
            SaveRules();
        }
        _activity.Info("rewards", cleared
            ? $"Removed the scene {scene}. Cuetra does not know the scene now."
            : $"Removed the scene {scene}.");
        if (cleared) await ApplyHoldsAsync(ct).ConfigureAwait(false);
        Raise();
    }

    List<string> ScenesInUseUnlocked() =>
        NamesInUse(_rules.KnownScenes, _file.Rewards.SelectMany(r => r.Scenes.Concat(r.ScenesOff)), _rules.Scene);

    static List<string> NamesInUse(List<string>? known, IEnumerable<string> used, string current) =>
        (known ?? new List<string>())
            .Concat(used)
            .Append(current)
            .Where(n => n.Trim().Length > 0)
            .Select(n => n.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

    static string CleanName(string name, string what)
    {
        name = name.Trim();
        if (name.Length == 0) throw new RewardException($"Give the {what} a name.");
        if (name.Length > 80) throw new RewardException($"A {what} name can be 80 characters.");
        return name;
    }

    /// <summary>
    /// Pauses or resumes every reward with a tag, once: the same as pausing each one by hand. Returns how
    /// many rewards it changed. Throws RewardException when no reward has the tag or one could not be saved.
    /// What Twitch said (like not being signed in) goes to Activity: the rewards are still changed in Cuetra.
    /// </summary>
    public async Task<int> PauseTaggedAsync(string tag, bool pause, CancellationToken ct = default)
    {
        tag = tag.Trim();
        var list = Rewards.Where(r => r.Tags.Any(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase))).ToList();
        if (list.Count == 0) throw new RewardException($"No rewards have the tag {tag}. Put it on a reward in the reward editor.");
        var failed = new List<string>();
        foreach (var reward in list)
        {
            reward.Paused = pause;
            try { if (await SaveAsync(reward, ct).ConfigureAwait(false) is { } twitch) _activity.Warn("rewards", twitch); }
            catch (RewardException ex) { failed.Add($"{reward.Name}: {ex.Message}"); }
        }
        if (failed.Count > 0) throw new RewardException(string.Join(" ", failed));
        return list.Count;
    }

    /// <summary>True when every reward with this tag is paused, and at least one has it.</summary>
    public bool TaggedPaused(string tag)
    {
        tag = tag.Trim();
        lock (_gate)
        {
            var list = _file.Rewards.Where(r => r.Tags.Any(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase))).ToList();
            return list.Count > 0 && list.All(r => r.Paused);
        }
    }

    /// <summary>
    /// Tags used to be switches (Auto, Off, On) and a reward could be off while a tag was on. Tags are plain
    /// labels now, so this runs once: a tag that was Off pauses its rewards, the same as before, and Activity
    /// says what else went away. Stream modes on Modes turn rewards off by tag from now on.
    /// </summary>
    void MoveOldTagSwitches()
    {
        var switches = _rules.Tags.Where(kv => kv.Key.Trim().Length > 0).ToList();
        var offWhile = _file.Rewards.Where(r => r.TagsOff.Count > 0).ToList();
        if (switches.Count == 0 && offWhile.Count == 0) return;
        var notes = new List<string>();
        foreach (var (tag, state) in switches)
        {
            if (state.Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                var paused = _file.Rewards.Where(r => r.Tags.Any(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase))).ToList();
                foreach (var r in paused) r.Paused = true;
                notes.Add(paused.Count == 0
                    ? $"The {tag} tag was switched Off."
                    : $"The {tag} tag was switched Off, so its {paused.Count} reward(s) are paused now ({string.Join(", ", paused.Select(r => r.Name))}). Resume them on Rewards, or pick {tag} in a stream mode instead.");
            }
            else if (state.Equals("on", StringComparison.OrdinalIgnoreCase))
                notes.Add($"The {tag} tag was switched On, which let its rewards skip game and scene. Its rewards follow their own game and scene now.");
        }
        foreach (var r in offWhile)
        {
            notes.Add($"{r.Name} was off while the {string.Join(" or ", r.TagsOff)} tag was on. That list is gone: use a stream mode to turn {r.Name} off.");
            r.TagsOff = new();
        }
        _rules.Tags.Clear();
        try
        {
            SaveRewards();
            SaveRules();
        }
        catch (RewardException) { return; }   // the save already wrote its error to Activity
        _activity.Warn("rewards", "Tags are plain labels now: no more Auto, Off and On switches. " + string.Join(" ", notes));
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
            if (scene.Length > 0)
            {
                _rules.KnownScenes ??= new();
                if (!_rules.KnownScenes.Any(s => s.Equals(scene, StringComparison.OrdinalIgnoreCase)))
                {
                    _rules.KnownScenes.Add(scene);
                    SaveRules();
                }
            }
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
        Tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
        KnownTags = rules.KnownTags?.ToList(),
        KnownModes = rules.KnownModes?.ToList(),
        KnownScenes = rules.KnownScenes?.ToList(),
    };
}
