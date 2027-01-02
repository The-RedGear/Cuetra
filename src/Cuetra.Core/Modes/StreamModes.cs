using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes;
using Cuetra.Core.Rewards;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Modes;

/// <summary>One stream mode: a name, and what it turns off while the stream is in it.</summary>
public sealed class StreamMode
{
    public string Name { get; set; } = "";
    /// <summary>An icon name from RecipeIcons. Empty shows the default icon.</summary>
    public string? Icon { get; set; }
    /// <summary>Every reward is off in this mode, like for a sponsored stream.</summary>
    public bool AllRewards { get; set; }
    /// <summary>Every chat command is off in this mode.</summary>
    public bool AllCommands { get; set; }
    /// <summary>Reward ids this mode turns off.</summary>
    public List<string> Rewards { get; set; } = new();
    /// <summary>Command keys this mode turns off. See <see cref="StreamModeService.CommandKey"/>.</summary>
    public List<string> Commands { get; set; } = new();
    /// <summary>Recipe ids this mode turns off, whatever starts them.</summary>
    public List<string> Recipes { get; set; } = new();
    /// <summary>Tags: every reward, command and recipe with one of these tags is off in this mode.</summary>
    public List<string> Tags { get; set; } = new();
    /// <summary>Said in chat when a viewer uses a command this mode turns off. Empty says nothing.</summary>
    public string? Reply { get; set; }

    public StreamMode Copy() => new()
    {
        Name = Name, Icon = Icon, AllRewards = AllRewards, AllCommands = AllCommands,
        Rewards = Rewards.ToList(), Commands = Commands.ToList(), Recipes = Recipes.ToList(), Tags = Tags.ToList(), Reply = Reply,
    };
}

/// <summary>Saved in Services/stream-modes.json.</summary>
public sealed class StreamModesFile
{
    /// <summary>The mode the stream is in. "Normal" turns nothing off.</summary>
    public string Current { get; set; } = StreamModeService.Normal;
    public List<StreamMode> Modes { get; set; } = new();
    /// <summary>True once the old reward modes (the Modes tab that was on Rewards) were moved here.</summary>
    public bool MovedRewardModes { get; set; }
}

/// <summary>
/// Stream modes. The stream is in one mode at a time. Normal turns nothing off; every other mode has a
/// list of rewards and commands it turns off. A reward or command works only when it is on and the
/// current mode does not turn it off. Leaving a mode puts everything back, because a mode never
/// changes a reward or command itself.
/// </summary>
public sealed class StreamModeService
{
    public const string Normal = "Normal";
    public const string ChangedType = "stream.mode-changed";
    public const string Source = "cuetra";
    public const int NameLimit = 40;
    /// <summary>The same off reply is said at most once in this many seconds, so a busy chat is not flooded.</summary>
    public const int ReplySeconds = 30;

    /// <summary>The first modes a new show gets. Both start empty; they show what modes are for.</summary>
    public static readonly string[] StarterModes = ["Shared chat", "Sponsored"];

    readonly string _path;
    readonly ActivityLog _activity;
    readonly EventBus? _bus;
    readonly TimeProvider _time;
    readonly object _gate = new();
    readonly StreamModesFile _file;
    readonly Dictionary<string, DateTimeOffset> _lastReply = new(StringComparer.OrdinalIgnoreCase);

    public StreamModeService(string path, ActivityLog activity, EventBus? bus = null, TimeProvider? time = null)
    {
        _path = path;
        _activity = activity;
        _bus = bus;
        _time = time ?? TimeProvider.System;
        StreamModesFile? loaded = null;
        var exists = File.Exists(path);
        try { loaded = AtomicFile.ReadJson<StreamModesFile>(path); }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            _activity.Error("modes", $"Could not read your stream modes ({Path.GetFileName(path)}): {ex.Message} Cuetra starts in Normal mode and leaves the file alone until you change something.");
            _broken = true;
        }
        _file = loaded ?? new StreamModesFile();
        _file.Modes ??= new();
        foreach (var m in _file.Modes)
        {
            m.Rewards ??= new();
            m.Commands ??= new();
            m.Tags ??= new();
        }
        _file.Modes.RemoveAll(m => string.IsNullOrWhiteSpace(m.Name) || m.Name.Trim().Equals(Normal, StringComparison.OrdinalIgnoreCase));
        if (!exists && !_broken)
        {
            foreach (var name in StarterModes) _file.Modes.Add(new StreamMode { Name = name });
            _starters = true;
        }
        if (Find(_file.Current) is null) _file.Current = Normal;
    }

    bool _broken;
    /// <summary>True while the modes are the starter set a new show got, so moving old reward modes can take their place.</summary>
    bool _starters;

    /// <summary>Raised after the current mode or any mode changes. UI code must marshal.</summary>
    public event Action? Changed;

    /// <summary>A mode got a new name: old, then new. Recipes that named it follow.</summary>
    public event Action<string, string>? Renamed;

    /// <summary>The mode the stream is in now.</summary>
    public string Current { get { lock (_gate) return _file.Current; } }

    public bool IsNormal => Current.Equals(Normal, StringComparison.OrdinalIgnoreCase);

    /// <summary>Every mode you made, in order. Normal is not in it.</summary>
    public IReadOnlyList<StreamMode> Modes { get { lock (_gate) return _file.Modes.Select(m => m.Copy()).ToList(); } }

    /// <summary>Normal, then every mode you made.</summary>
    public IReadOnlyList<string> Names { get { lock (_gate) return _file.Modes.Select(m => m.Name).Prepend(Normal).ToList(); } }

    public StreamMode? Get(string name) { lock (_gate) return Find(name)?.Copy(); }

    StreamMode? Find(string? name) =>
        name is null ? null : _file.Modes.FirstOrDefault(m => m.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>How a mode names a command: its own id, or the command word for commands saved before they had one.</summary>
    public static string CommandKey(Trigger t) => t.Options?.Id is { Length: > 0 } id ? id : (t.Command ?? "").Trim();

    // ------------------------------------------------------------------ what is off

    /// <summary>Why the current mode turns this reward off, or null when it does not.</summary>
    public string? RewardOff(Reward reward)
    {
        lock (_gate)
        {
            if (Find(_file.Current) is not { } m) return null;
            if (m.AllRewards) return $"{reward.Name} is off in {m.Name} mode, which turns off every reward.";
            if (m.Rewards.Any(id => id.Equals(reward.Id, StringComparison.OrdinalIgnoreCase))) return $"{reward.Name} is off in {m.Name} mode.";
            if (reward.Tags.FirstOrDefault(t => m.Tags.Any(x => x.Equals(t, StringComparison.OrdinalIgnoreCase))) is { } tag)
                return $"{reward.Name} is off in {m.Name} mode, which turns off anything tagged {tag}.";
            return null;
        }
    }

    /// <summary>Why the current mode turns this command off, or null when it does not.</summary>
    public string? CommandOff(Trigger command)
    {
        if (command.Kind != TriggerKind.Command) return null;
        var key = CommandKey(command);
        var word = command.Command ?? command.Name ?? "This command";
        lock (_gate)
        {
            if (Find(_file.Current) is not { } m) return null;
            if (m.AllCommands) return $"{word} is off in {m.Name} mode, which turns off every command.";
            if (key.Length > 0 && m.Commands.Any(k => k.Equals(key, StringComparison.OrdinalIgnoreCase))) return $"{word} is off in {m.Name} mode.";
            if ((command.Options?.Tags ?? new()).FirstOrDefault(t => m.Tags.Any(x => x.Equals(t, StringComparison.OrdinalIgnoreCase))) is { } tag)
                return $"{word} is off in {m.Name} mode, which turns off anything tagged {tag}.";
            return null;
        }
    }

    /// <summary>Why the current mode turns this whole recipe off, or null when it does not.</summary>
    public string? RecipeOff(Recipe recipe)
    {
        lock (_gate)
        {
            if (Find(_file.Current) is not { } m) return null;
            if (m.Recipes.Any(id => id.Equals(recipe.Id, StringComparison.OrdinalIgnoreCase))) return $"{recipe.Name} is off in {m.Name} mode.";
            if (TagOff(m, recipe) is { } tag) return $"{recipe.Name} is off in {m.Name} mode, which turns off anything tagged {tag}.";
            return null;
        }
    }

    static string? TagOff(StreamMode m, Recipe recipe) =>
        (recipe.Tags ?? new()).FirstOrDefault(t => m.Tags.Any(x => x.Equals(t, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The modes that turn this recipe off, by name, by hand or by tag.</summary>
    public IReadOnlyList<string> ModesTurningOff(Recipe recipe)
    {
        lock (_gate)
            return _file.Modes.Where(m => m.Recipes.Any(id => id.Equals(recipe.Id, StringComparison.OrdinalIgnoreCase)) || TagOff(m, recipe) is not null)
                .Select(m => m.Name).ToList();
    }

    /// <summary>The modes that list this recipe by hand. Tags do not count.</summary>
    public IReadOnlyList<string> ModesListing(Recipe recipe)
    {
        lock (_gate)
            return _file.Modes.Where(m => m.Recipes.Any(id => id.Equals(recipe.Id, StringComparison.OrdinalIgnoreCase))).Select(m => m.Name).ToList();
    }

    /// <summary>The tag by which this mode turns the recipe off, or null.</summary>
    public string? TagTurningOff(string mode, Recipe recipe)
    {
        lock (_gate) return Find(mode) is { } m ? TagOff(m, recipe) : null;
    }

    /// <summary>
    /// The current mode's reply for a command it turned off, or null when there is none or it was
    /// said less than <see cref="ReplySeconds"/> ago. Calling it counts as saying it.
    /// </summary>
    public string? TakeReply()
    {
        lock (_gate)
        {
            if (Find(_file.Current) is not { Reply: { Length: > 0 } reply } m || reply.Trim().Length == 0) return null;
            var now = _time.GetUtcNow();
            if (_lastReply.TryGetValue(m.Name, out var last) && now - last < TimeSpan.FromSeconds(ReplySeconds)) return null;
            _lastReply[m.Name] = now;
            return reply.Trim();
        }
    }

    /// <summary>The modes that turn this reward off, by name. Tag and All rewards count too.</summary>
    public IReadOnlyList<string> ModesTurningOff(Reward reward)
    {
        lock (_gate)
            return _file.Modes.Where(m => m.AllRewards || m.Rewards.Any(id => id.Equals(reward.Id, StringComparison.OrdinalIgnoreCase))
                || reward.Tags.Any(t => m.Tags.Any(x => x.Equals(t, StringComparison.OrdinalIgnoreCase)))).Select(m => m.Name).ToList();
    }

    /// <summary>The modes that turn this command off, by name. Tag and All commands count too.</summary>
    public IReadOnlyList<string> ModesTurningOff(Trigger command)
    {
        var key = CommandKey(command);
        var tags = command.Options?.Tags ?? new();
        lock (_gate)
            return _file.Modes.Where(m => m.AllCommands || key.Length > 0 && m.Commands.Any(k => k.Equals(key, StringComparison.OrdinalIgnoreCase))
                || tags.Any(t => m.Tags.Any(x => x.Equals(t, StringComparison.OrdinalIgnoreCase)))).Select(m => m.Name).ToList();
    }

    /// <summary>The modes that list this reward by hand. Tag and All rewards do not count.</summary>
    public IReadOnlyList<string> ModesListing(Reward reward)
    {
        lock (_gate)
            return _file.Modes.Where(m => m.Rewards.Any(id => id.Equals(reward.Id, StringComparison.OrdinalIgnoreCase))).Select(m => m.Name).ToList();
    }

    // ------------------------------------------------------------------ switching

    /// <summary>Puts the stream in this mode. Rewards on Twitch follow through the Changed event.</summary>
    public async Task SetCurrentAsync(string name, CancellationToken ct = default)
    {
        name = string.IsNullOrWhiteSpace(name) ? Normal : name.Trim();
        string from, to;
        lock (_gate)
        {
            if (!name.Equals(Normal, StringComparison.OrdinalIgnoreCase) && Find(name) is null)
                throw new ModeException($"There is no mode called {name}. Make it on Modes first.");
            to = name.Equals(Normal, StringComparison.OrdinalIgnoreCase) ? Normal : Find(name)!.Name;
            from = _file.Current;
            if (from.Equals(to, StringComparison.Ordinal)) return;
            _file.Current = to;
            Save();
        }
        _activity.Info("modes", to == Normal
            ? $"The stream is back in Normal mode. Everything follows its own on and off switch again."
            : $"The stream is in {to} mode. {Summary(to)}");
        Changed?.Invoke();
        if (_bus is not null)
            await _bus.PublishAsync(new ShowEvent
            {
                Source = Source, Type = ChangedType, At = _time.GetUtcNow(),
                Data = new Dictionary<string, object?> { ["streamMode"] = to, ["previousStreamMode"] = from },
            }, ct).ConfigureAwait(false);
    }

    /// <summary>What a mode turns off, in one line, like "It turns off every reward and 2 commands."</summary>
    public string Summary(string name)
    {
        lock (_gate)
        {
            if (Find(name) is not { } m) return "It turns nothing off.";
            var parts = new List<string>();
            if (m.AllRewards) parts.Add("every reward");
            else if (m.Rewards.Count > 0) parts.Add(m.Rewards.Count == 1 ? "1 reward" : $"{m.Rewards.Count} rewards");
            if (m.AllCommands) parts.Add("every command");
            else if (m.Commands.Count > 0) parts.Add(m.Commands.Count == 1 ? "1 command" : $"{m.Commands.Count} commands");
            if (m.Recipes.Count > 0) parts.Add(m.Recipes.Count == 1 ? "1 recipe" : $"{m.Recipes.Count} recipes");
            if (m.Tags.Count > 0) parts.Add($"anything tagged {string.Join(" or ", m.Tags)}");
            return parts.Count == 0 ? "It turns nothing off yet. Pick what it turns off on Modes." : $"It turns off {JoinAnd(parts)}.";
        }
    }

    static string JoinAnd(List<string> parts) => parts.Count switch
    {
        1 => parts[0],
        2 => parts[0] + " and " + parts[1],
        _ => string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1],
    };

    // ------------------------------------------------------------------ editing

    public StreamMode Add(string name)
    {
        name = CleanName(name);
        lock (_gate)
        {
            if (Find(name) is not null) throw new ModeException($"There is already a mode called {name}.");
            var m = new StreamMode { Name = name };
            _file.Modes.Add(m);
            Save();
        }
        _activity.Info("modes", $"Added the mode {name}. Pick what it turns off, then switch to it when you need it.");
        Changed?.Invoke();
        return Get(name)!;
    }

    public void Rename(string from, string to)
    {
        to = CleanName(to);
        string old;
        lock (_gate)
        {
            if (Find(from) is not { } m) throw new ModeException($"There is no mode called {from}.");
            if (m.Name.Equals(to, StringComparison.Ordinal)) return;
            if (!m.Name.Equals(to, StringComparison.OrdinalIgnoreCase) && Find(to) is not null) throw new ModeException($"There is already a mode called {to}.");
            old = m.Name;
            if (_file.Current.Equals(old, StringComparison.OrdinalIgnoreCase)) _file.Current = to;
            m.Name = to;
            Save();
        }
        _activity.Info("modes", $"Renamed the mode {old} to {to}.");
        Renamed?.Invoke(old, to);
        Changed?.Invoke();
    }

    /// <summary>Deletes a mode. When the stream is in it, the stream goes back to Normal.</summary>
    public async Task RemoveAsync(string name, CancellationToken ct = default)
    {
        bool wasCurrent;
        string removed;
        lock (_gate)
        {
            if (Find(name) is not { } m) throw new ModeException($"There is no mode called {name}.");
            removed = m.Name;
            wasCurrent = _file.Current.Equals(removed, StringComparison.OrdinalIgnoreCase);
            _file.Modes.Remove(m);
            if (wasCurrent) _file.Current = Normal;
            Save();
        }
        _activity.Info("modes", wasCurrent ? $"Removed the mode {removed}. The stream is back in Normal mode." : $"Removed the mode {removed}.");
        Changed?.Invoke();
        if (wasCurrent && _bus is not null)
            await _bus.PublishAsync(new ShowEvent
            {
                Source = Source, Type = ChangedType, At = _time.GetUtcNow(),
                Data = new Dictionary<string, object?> { ["streamMode"] = Normal, ["previousStreamMode"] = removed },
            }, ct).ConfigureAwait(false);
    }

    /// <summary>Saves what a mode turns off. The name is how it is found; use Rename to change it.</summary>
    public void Update(StreamMode mode)
    {
        lock (_gate)
        {
            if (Find(mode.Name) is not { } m) throw new ModeException($"There is no mode called {mode.Name}.");
            m.Icon = string.IsNullOrWhiteSpace(mode.Icon) ? null : mode.Icon.Trim();
            m.AllRewards = mode.AllRewards;
            m.AllCommands = mode.AllCommands;
            m.Rewards = Clean(mode.Rewards);
            m.Commands = Clean(mode.Commands);
            m.Recipes = Clean(mode.Recipes);
            m.Tags = Clean(mode.Tags);
            m.Reply = string.IsNullOrWhiteSpace(mode.Reply) ? null : mode.Reply.Trim();
            Save();
        }
        Changed?.Invoke();
    }

    /// <summary>Turns one reward off or back on in one mode, from the reward's own editor.</summary>
    public void SetRewardOff(string mode, string rewardId, bool off)
    {
        lock (_gate)
        {
            if (Find(mode) is not { } m) throw new ModeException($"There is no mode called {mode}.");
            var has = m.Rewards.Any(id => id.Equals(rewardId, StringComparison.OrdinalIgnoreCase));
            if (has == off) return;
            if (off) m.Rewards.Add(rewardId);
            else m.Rewards.RemoveAll(id => id.Equals(rewardId, StringComparison.OrdinalIgnoreCase));
            Save();
        }
        Changed?.Invoke();
    }

    /// <summary>Turns one recipe off or back on in one mode, from the recipe's Used by.</summary>
    public void SetRecipeOff(string mode, string recipeId, bool off)
    {
        lock (_gate)
        {
            if (Find(mode) is not { } m) throw new ModeException($"There is no mode called {mode}.");
            var has = m.Recipes.Any(id => id.Equals(recipeId, StringComparison.OrdinalIgnoreCase));
            if (has == off) return;
            if (off) m.Recipes.Add(recipeId);
            else m.Recipes.RemoveAll(id => id.Equals(recipeId, StringComparison.OrdinalIgnoreCase));
            Save();
        }
        Changed?.Invoke();
    }

    /// <summary>A tag got a new name on Modes > Tags. Modes that name it follow.</summary>
    public void RenameTag(string from, string to)
    {
        var hit = false;
        lock (_gate)
        {
            foreach (var m in _file.Modes)
                for (var i = 0; i < m.Tags.Count; i++)
                    if (m.Tags[i].Equals(from, StringComparison.OrdinalIgnoreCase)) { m.Tags[i] = to; hit = true; }
            if (hit) Save();
        }
        if (hit) Changed?.Invoke();
    }

    // ------------------------------------------------------------------ the old reward modes

    /// <summary>
    /// Moves the modes from the old Modes tab on Rewards (before stream modes) here, once. "Off in" becomes the mode's
    /// list; "only for" becomes every other mode's list, with a note, because Normal never turns anything off.
    /// </summary>
    public void MoveOldRewardModes(RewardService rewards)
    {
        lock (_gate) if (_file.MovedRewardModes || _broken) return;
        var old = rewards.TakeOldModes();
        var notes = new List<string>();
        lock (_gate)
        {
            StreamMode Ensure(string name)
            {
                name = name.Trim();
                if (Find(name) is { } found) return found;
                var m = new StreamMode { Name = name.Length > NameLimit ? name[..NameLimit] : name };
                _file.Modes.Add(m);
                return m;
            }
            static bool IsDefault(string n) => n.Trim().Equals("Default", StringComparison.OrdinalIgnoreCase) || n.Trim().Equals(Normal, StringComparison.OrdinalIgnoreCase);
            // A show that had its own reward modes gets those, not the starters.
            var hasOld = old.KnownModes.Any(n => !IsDefault(n)) || old.Rewards.Count > 0 || !IsDefault(old.Current) && old.Current.Trim().Length > 0;
            if (_starters && hasOld) _file.Modes.Clear();

            foreach (var name in old.KnownModes.Where(n => n.Trim().Length > 0 && !IsDefault(n))) Ensure(name);
            foreach (var (reward, _, off) in old.Rewards)
                foreach (var name in off.Where(n => !IsDefault(n))) AddOnce(Ensure(name).Rewards, reward.Id);
            foreach (var (reward, only, _) in old.Rewards.Where(r => r.Only.Count > 0))
            {
                foreach (var name in only.Where(n => !IsDefault(n))) Ensure(name);
                foreach (var m in _file.Modes.Where(m => !only.Any(n => n.Trim().Equals(m.Name, StringComparison.OrdinalIgnoreCase))))
                    AddOnce(m.Rewards, reward.Id);
                if (!only.Any(IsDefault))
                    notes.Add($"{reward.Name} was only for {string.Join(" or ", only)} mode. It is off in every other mode now, and it works in Normal mode. Turn it off on Rewards if it should not.");
            }
            if (!IsDefault(old.Current) && old.Current.Trim().Length > 0) _file.Current = Ensure(old.Current).Name;
            _file.MovedRewardModes = true;
            Save();
        }
        if (old.Rewards.Count > 0 || old.KnownModes.Any(n => !IsDefaultName(n)))
            _activity.Info("modes", "Modes moved out of Rewards to their own page, Modes. Each mode now lists what it turns off, rewards and commands. Your reward modes came along.");
        foreach (var note in notes) _activity.Warn("modes", note);
        Changed?.Invoke();
    }

    static bool IsDefaultName(string n) => n.Trim().Equals("Default", StringComparison.OrdinalIgnoreCase);

    static void AddOnce(List<string> list, string id)
    {
        if (!list.Any(x => x.Equals(id, StringComparison.OrdinalIgnoreCase))) list.Add(id);
    }

    static List<string> Clean(IEnumerable<string>? items) =>
        (items ?? Array.Empty<string>()).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    static string CleanName(string name)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0) throw new ModeException("Give the mode a name.");
        if (name.Length > NameLimit) throw new ModeException($"A mode name can be {NameLimit} characters.");
        if (name.Equals(Normal, StringComparison.OrdinalIgnoreCase)) throw new ModeException("Normal is the mode that turns nothing off. Pick another name.");
        return name;
    }

    void Save()
    {
        try
        {
            AtomicFile.WriteJson(_path, _file);
            _broken = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _activity.Error("modes", $"Could not save your stream modes ({Path.GetFileName(_path)}): {ex.Message}");
            throw new ModeException($"Could not save your stream modes: {ex.Message}");
        }
    }
}

/// <summary>Something about a mode could not be done. The message says what to do.</summary>
public sealed class ModeException(string message) : Exception(message);
