using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Rewards;

/// <summary>Saved in Rewards/rewards.json.</summary>
public sealed class RewardsFile
{
    public List<Reward> Rewards { get; set; } = new();
    /// <summary>The chat command for redeeming with Cuetra points, without the !.</summary>
    public string Command { get; set; } = "redeem";
    /// <summary>The chat command that lists rewards and their prices, without the !.</summary>
    public string ListCommand { get; set; } = "rewards";
    /// <summary>When this stream started, for the per-stream limits. Set when Twitch says you went live, or by Reset counts.</summary>
    public DateTimeOffset? StreamStarted { get; set; }
    /// <summary>Each reward's counts, by reward id.</summary>
    public Dictionary<string, RewardCount> Counts { get; set; } = new();
}

/// <summary>
/// The Rewards page behind the scenes: one list of rewards, redeemed with Twitch Channel Points
/// or with Cuetra points from any chat, one queue of redemptions to mark done or refund, and a
/// Reward redeemed trigger that fires the same way for both.
/// Rewards are saved in Rewards/rewards.json; the queue and recent redemptions in
/// Rewards/redemptions.json, so a restart in the middle of a stream keeps them.
/// </summary>
public sealed partial class RewardService : IDisposable
{
    public const string RedeemedType = "rewards.redeemed";
    public const string Source = "cuetra";
    const int KeepDone = 500;

    readonly string _rewardsPath;
    readonly string _redemptionsPath;
    readonly string _rulesPath;
    readonly PointsLedger _points;
    readonly ChatHub _chat;
    readonly EventBus _bus;
    readonly ActivityLog _activity;
    readonly TimeProvider _time;
    readonly object _gate = new();
    readonly IDisposable _subscription;
    RewardsFile _file;
    RewardRulesFile _rules;
    readonly List<Redemption> _redemptions;
    readonly Dictionary<string, string> _twitchProblems = new(StringComparer.Ordinal);
    IReadOnlyList<TwitchRewardInfo> _twitchOwn = Array.Empty<TwitchRewardInfo>();

    public RewardService(string folder, PointsLedger points, ChatHub chat, EventBus bus, ActivityLog activity, TimeProvider? time = null)
    {
        Directory.CreateDirectory(folder);
        _rewardsPath = Path.Combine(folder, "rewards.json");
        _redemptionsPath = Path.Combine(folder, "redemptions.json");
        _points = points;
        _chat = chat;
        _bus = bus;
        _activity = activity;
        _time = time ?? TimeProvider.System;
        _rulesPath = Path.Combine(folder, "rules.json");
        _file = Load<RewardsFile>(_rewardsPath, "your rewards") ?? new RewardsFile();
        _redemptions = Load<List<Redemption>>(_redemptionsPath, "the redemption queue") ?? new List<Redemption>();
        _rules = Load<RewardRulesFile>(_rulesPath, "the reward rules") ?? new RewardRulesFile();
        _rules.Tags ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (_rules.KnownTags is null) _rules.KnownTags = RewardRules.BuiltInTags.ToList();
        if (_rules.KnownModes is null) _rules.KnownModes = RewardRules.BuiltInModes.ToList();
        _rules.KnownScenes ??= new();
        foreach (var reward in _file.Rewards) Normalize(reward);
        _subscription = bus.Subscribe("rewards", OnEventAsync);
    }

    /// <summary>Talks to Twitch while the streamer is signed in.</summary>
    public TwitchRewardsControl Twitch { get; } = new();

    /// <summary>Reads the channel game from Twitch. Set while the streamer is signed in.</summary>
    public Func<CancellationToken, Task>? RefreshGame;

    /// <summary>Raised after every change to rewards or redemptions. UI code must marshal.</summary>
    public event Action? Changed;

    /// <summary>A tag, mode or scene got a new name: what it is, the old name, then the new one. Recipes that named it follow.</summary>
    public event Action<Recipes.NamedThing, string, string>? Renamed;

    public IReadOnlyList<Reward> Rewards { get { lock (_gate) return _file.Rewards.Select(r => r.Copy()).ToList(); } }
    public string Command { get { lock (_gate) return _file.Command; } }
    /// <summary>The mode the stream is in, from Rewards > Modes.</summary>
    public string CurrentMode { get { lock (_gate) return string.IsNullOrWhiteSpace(_rules.Mode) ? "Default" : _rules.Mode; } }
    public string ListCommand { get { lock (_gate) return _file.ListCommand; } }
    public DateTimeOffset? StreamStarted { get { lock (_gate) return _file.StreamStarted; } }

    /// <summary>Waiting redemptions, oldest first.</summary>
    public IReadOnlyList<Redemption> Waiting { get { lock (_gate) return _redemptions.Where(r => r.Status == RedemptionStatus.Waiting).Select(r => r.Copy()).ToList(); } }

    /// <summary>Every redemption kept, newest first.</summary>
    public IReadOnlyList<Redemption> Recent { get { lock (_gate) return _redemptions.AsEnumerable().Reverse().Select(r => r.Copy()).ToList(); } }

    /// <summary>Rewards on your Twitch channel that Cuetra did not make: it can react to them, not change them.</summary>
    public IReadOnlyList<TwitchRewardInfo> TwitchOwn { get { lock (_gate) return _twitchOwn; } }

    /// <summary>The last thing Twitch said was wrong with this reward, or null.</summary>
    public string? TwitchProblem(string rewardId) { lock (_gate) return _twitchProblems.GetValueOrDefault(rewardId); }

    public Reward? Find(string idOrName)
    {
        var key = idOrName.Trim();
        lock (_gate)
            return (_file.Rewards.FirstOrDefault(r => r.Id == key)
                ?? _file.Rewards.FirstOrDefault(r => r.TwitchId is { Length: > 0 } t && t == key)   // Twitch's own id, as Streamer.bot scripts pass it
                ?? _file.Rewards.FirstOrDefault(r => r.Name.Equals(key, StringComparison.OrdinalIgnoreCase)))?.Copy();
    }

    /// <summary>How many times it was redeemed this stream (refunds do not count).</summary>
    public int CountThisStream(string rewardId)
    {
        lock (_gate) return ThisStream(rewardId).Count();
    }

    // ------------------------------------------------------------------ editing

    public const int TwitchNameLimit = 45;
    public const int TwitchPromptLimit = 200;
    public const int MaxCooldown = 7 * 24 * 3600;

    /// <summary>What is wrong with a reward, in words for the streamer. Empty when it can be saved.</summary>
    public IReadOnlyList<string> Problems(Reward r)
    {
        var list = new List<string>();
        var name = r.Name.Trim();
        if (name.Length == 0) list.Add("Give the reward a name.");
        if (r.OnTwitch && name.Length > TwitchNameLimit) list.Add($"Twitch allows {TwitchNameLimit} characters in a reward name; this one has {name.Length}.");
        if (r.OnTwitch && (r.Prompt?.Length ?? 0) > TwitchPromptLimit) list.Add($"Twitch allows {TwitchPromptLimit} characters in the description; this one has {r.Prompt!.Length}.");
        if (!r.OnTwitch && !r.WithPoints) list.Add("Pick at least one way to redeem it: Twitch Channel Points, Cuetra points, or both.");
        if (r.TwitchCost is < 1) list.Add("The Twitch Channel Points price has to be at least 1.");
        if (r.PointsCost is < 1) list.Add("The Cuetra points price has to be at least 1.");
        if (r.WithPoints && (string.IsNullOrWhiteSpace(r.Currency) || _points.GetCurrency(r.Currency) is null))
            list.Add(string.IsNullOrWhiteSpace(r.Currency) ? "Pick which Cuetra points it costs." : $"There is no currency called {r.Currency}. Pick one from the list.");
        if (r.CooldownSeconds is < 0 or > MaxCooldown) list.Add("The cooldown can be from 0 seconds to 7 days.");
        if (r.MaxPerStream < 0 || r.MaxPerViewer < 0) list.Add("Limits can't be below 0. Use 0 for no limit.");
        if (r.MaxPerStream > 0 && r.MaxPerViewer > r.MaxPerStream) list.Add("Max per viewer can't be more than max per stream.");
        lock (_gate)
            if (name.Length > 0 && _file.Rewards.FirstOrDefault(o => o.Id != r.Id && o.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)) is { } same)
                list.Add($"There is already a reward called {same.Name}. Reward names have to be different, so !{_file.Command} knows which one.");
        return list;
    }

    /// <summary>
    /// Saves a reward (a new one gets an id) and brings Twitch up to date when it is on Twitch and
    /// Twitch is connected. Saving never fails because of Twitch: the problem is returned, kept for
    /// the page, and written to Activity. Returns null when everything worked.
    /// </summary>
    public async Task<string?> SaveAsync(Reward reward, CancellationToken ct = default)
    {
        var saved = Save(reward);
        return await PushAsync(saved.Id, ct).ConfigureAwait(false);
    }

    /// <summary>Brings Twitch up to date with one saved reward. Returns the problem, or null when it worked.</summary>
    public async Task<string?> PushAsync(string rewardId, CancellationToken ct = default)
    {
        if (Find(rewardId) is not { } r) return null;
        var problem = await PushToTwitchAsync(r, ct).ConfigureAwait(false);
        Raise();
        return problem;
    }

    /// <summary>Saves a reward in Cuetra only (a new one gets an id). Throws RewardException when it can't be saved. Call PushAsync after for Twitch.</summary>
    public Reward Save(Reward reward)
    {
        if (Problems(reward) is { Count: > 0 } problems) throw new RewardException(string.Join(" ", problems));
        var r = reward.Copy();
        r.Name = r.Name.Trim();
        r.Prompt = string.IsNullOrWhiteSpace(r.Prompt) ? null : r.Prompt.Trim();
        r.Group = BlankToNull(r.Group);
        r.Category = BlankToNull(r.Category);
        r.Folder = BlankToNull(r.Folder);
        r.Tags = CleanList(r.Tags);
        r.TagsOff = CleanList(r.TagsOff);
        r.Games = CleanList(r.Games);
        r.GamesOff = CleanList(r.GamesOff);
        r.Scenes = CleanList(r.Scenes);
        r.ScenesOff = CleanList(r.ScenesOff);
        r.Modes = CleanList(r.Modes);
        r.ModesOff = CleanList(r.ModesOff);
        r.Blocks = CleanList(r.Blocks);
        if (!r.WithPoints) r.Currency = null;
        Reward? before;
        lock (_gate)
        {
            if (string.IsNullOrEmpty(r.Id)) r.Id = NewId();
            var at = _file.Rewards.FindIndex(o => o.Id == r.Id);
            before = at >= 0 ? _file.Rewards[at] : null;
            r.TwitchId = before?.TwitchId ?? r.TwitchId;
            if (at >= 0) _file.Rewards[at] = r; else _file.Rewards.Add(r);
            RememberTags(r.Tags.Concat(r.TagsOff));
            RememberNames(_rules.KnownModes ??= new(), r.Modes.Concat(r.ModesOff));
            RememberNames(_rules.KnownScenes ??= new(), r.Scenes.Concat(r.ScenesOff));
            SaveRewards();
        }
        Raise();
        return r.Copy();
    }

    void RememberTags(IEnumerable<string> tags) => RememberNames(_rules.KnownTags ??= new(), tags);

    void RememberNames(List<string> known, IEnumerable<string> names)
    {
        var added = false;
        foreach (var name in names)
        {
            var trimmed = name.Trim();
            if (trimmed.Length == 0 || known.Any(t => t.Equals(trimmed, StringComparison.OrdinalIgnoreCase))) continue;
            known.Add(trimmed);
            added = true;
        }
        if (added) SaveRules();
    }

    /// <summary>Deletes a reward, and its Twitch copy when Twitch is connected.</summary>
    public async Task<string?> DeleteAsync(string rewardId, CancellationToken ct = default)
    {
        Reward? gone;
        lock (_gate)
        {
            gone = _file.Rewards.FirstOrDefault(r => r.Id == rewardId);
            if (gone is null) return null;
            _file.Rewards.Remove(gone);
            _file.Counts.Remove(gone.Id);
            _twitchProblems.Remove(rewardId);
            SaveRewards();
        }
        string? problem = null;
        if (gone.TwitchId is { } tid)
        {
            if (Twitch.Api is { } api)
            {
                try { await api.DeleteAsync(tid, ct).ConfigureAwait(false); }
                catch (TwitchRewardGoneException) { }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    problem = $"Deleted {gone.Name} in Cuetra, but Twitch did not delete its copy: {ex.Message} Delete it on Twitch's Channel Points page.";
                }
            }
            else problem = $"Deleted {gone.Name} in Cuetra. Twitch is not connected, so its copy is still on Twitch: delete it on Twitch's Channel Points page.";
        }
        var waiting = Waiting.Count(r => r.RewardId == gone.Id || (gone.TwitchId is { } tid && r.TwitchRewardId == tid));
        if (problem is not null) _activity.Warn("rewards", problem);
        else if (waiting > 0)
            _activity.Info("rewards", $"Deleted the reward {gone.Name}. {waiting} waiting redemption{(waiting == 1 ? "" : "s")} {(waiting == 1 ? "is" : "are")} still in the queue. Press Done or Refund to clear {(waiting == 1 ? "it" : "them")}. Twitch marks waiting redemptions done when a reward is deleted, so Channel Points cannot be given back through Twitch after that.");
        else _activity.Info("rewards", $"Deleted the reward {gone.Name}.");
        Raise();
        return problem;
    }

    /// <summary>Changes the chat command words. Letters, numbers and _ only.</summary>
    public void SetCommands(string command, string listCommand)
    {
        static string Clean(string s, string what)
        {
            s = s.Trim().TrimStart('!');
            if (s.Length == 0 || !s.All(c => char.IsLetterOrDigit(c) || c == '_')) throw new RewardException($"The {what} command can only use letters, numbers and _, like redeem.");
            return s;
        }
        var c = Clean(command, "redeem");
        var l = Clean(listCommand, "list");
        if (c.Equals(l, StringComparison.OrdinalIgnoreCase)) throw new RewardException("The redeem and list commands have to be different.");
        lock (_gate) { _file.Command = c; _file.ListCommand = l; SaveRewards(); }
        Raise();
    }

    /// <summary>Starts the per-stream counts over, as if you just went live. Counts a reward keeps between streams stay.</summary>
    public void ResetStream()
    {
        lock (_gate)
        {
            _file.StreamStarted = _time.GetUtcNow();
            foreach (var (id, count) in _file.Counts)
            {
                count.Since = null;
                var r = _file.Rewards.FirstOrDefault(x => x.Id == id);
                if (r is null || !r.KeepCount) count.Count = 0;
                if (r is null || !r.KeepViewerCounts) count.Viewers.Clear();
            }
            SaveRewards();
        }
        _activity.Info("rewards", "Reward counts start over: per-stream limits count from now.");
        Raise();
    }

    /// <summary>One reward's count and every viewer's count for it start at 0, and its per-stream limits count from now.</summary>
    public void ResetCounts(string rewardId)
    {
        string name;
        lock (_gate)
        {
            var r = _file.Rewards.FirstOrDefault(x => x.Id == rewardId) ?? throw new RewardException("That reward is gone.");
            name = r.Name;
            _file.Counts[rewardId] = new RewardCount { Since = _time.GetUtcNow() };
            SaveRewards();
        }
        _activity.Info("rewards", $"{name}: its counts start over.");
        Raise();
    }

    /// <summary>A reward's count, and one viewer's count for it ("platform:userId"), or 0.</summary>
    public (long Count, long Viewer) Counts(string rewardId, string? viewer = null)
    {
        lock (_gate)
            return _file.Counts.TryGetValue(rewardId, out var c) ? (c.Count, viewer is not null ? c.Viewers.GetValueOrDefault(viewer) : 0) : (0, 0);
    }

    /// <summary>Counts one more redemption. Returns the new counts. Simulated ones are shown as one more but not saved.</summary>
    (long Count, long Viewer) Bump(Reward reward, Redemption r)
    {
        var viewer = $"{r.Platform}:{r.UserId}";
        lock (_gate)
        {
            var c = _file.Counts.TryGetValue(reward.Id, out var have) ? have : new RewardCount();
            if (r.Simulated) return (c.Count + 1, c.Viewers.GetValueOrDefault(viewer) + 1);
            c.Count++;
            c.Viewers[viewer] = c.Viewers.GetValueOrDefault(viewer) + 1;
            _file.Counts[reward.Id] = c;
            SaveRewards();
            return (c.Count, c.Viewers[viewer]);
        }
    }

    // ------------------------------------------------------------------ Twitch

    async Task<string?> PushToTwitchAsync(Reward r, CancellationToken ct)
    {
        if (!r.OnTwitch && r.TwitchId is null) { SetProblem(r.Id, null); return null; }
        if (Twitch.Api is not { } api)
        {
            if (!r.OnTwitch) return null;
            var wait = r.TwitchId is null
                ? $"{r.Name} is saved. Twitch is not connected, so it is not on Twitch yet: Cuetra adds it when you sign in on Connections > Twitch."
                : $"{r.Name} is saved. Twitch is not connected, so Twitch still has the old version: Cuetra updates it when you sign in.";
            SetProblem(r.Id, wait);
            return wait;
        }
        if (r.OnTwitch && r.TwitchId is null && r.ReplacesTwitchId is { } old)
        {
            IReadOnlyList<TwitchRewardInfo> listed;
            try { listed = await api.ListAsync(ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var problem = $"{r.Name} is saved in Cuetra, but Cuetra could not read your Twitch rewards: {ex.Message}";
                SetProblem(r.Id, problem);
                return problem;
            }
            if (listed.FirstOrDefault(t => t.Id == old) is { } still)
            {
                var wait = OldStillThere(still.Title);
                SetProblem(r.Id, wait);
                return wait;
            }
            SetReplaces(r.Id, null);
            r.ReplacesTwitchId = null;
        }
        r = ForTwitch(r);
        try
        {
            if (!r.OnTwitch)
            {
                await api.DeleteAsync(r.TwitchId!, ct).ConfigureAwait(false);
                SetTwitchId(r.Id, null);
                _activity.Info("rewards", $"{r.Name} is no longer on Twitch.");
            }
            else if (r.TwitchId is null) await CreateOnTwitchAsync(api, r, ct).ConfigureAwait(false);
            else
            {
                try { await api.UpdateAsync(r, ct).ConfigureAwait(false); }
                catch (TwitchRewardGoneException)
                {
                    _activity.Info("rewards", $"{r.Name} was deleted on Twitch's own page, so Cuetra made it again.");
                    r.TwitchId = null;
                    await CreateOnTwitchAsync(api, r, ct).ConfigureAwait(false);
                }
            }
            SetProblem(r.Id, null);
            return null;
        }
        catch (TwitchRewardGoneException) when (!r.OnTwitch)
        {
            SetTwitchId(r.Id, null);
            SetProblem(r.Id, null);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var problem = $"{r.Name} is saved in Cuetra, but Twitch refused it: {ex.Message}";
            _activity.Error("rewards", problem);
            SetProblem(r.Id, problem);
            return problem;
        }
    }

    async Task CreateOnTwitchAsync(ITwitchRewards api, Reward r, CancellationToken ct)
    {
        var id = await api.CreateAsync(r, ct).ConfigureAwait(false);
        r.TwitchId = id;
        SetTwitchId(r.Id, id);
        _activity.Info("rewards", $"Added {r.Name} to your Twitch Channel Points for {r.TwitchCost:N0}.");
    }

    void SetTwitchId(string rewardId, string? twitchId)
    {
        lock (_gate)
        {
            if (_file.Rewards.FirstOrDefault(x => x.Id == rewardId) is not { } saved) return;
            saved.TwitchId = twitchId;
            SaveRewards();
        }
    }

    /// <summary>#RRGGBB in capitals, or null when it is not one.</summary>
    static string? Hex(string? color)
    {
        var c = (color ?? "").Trim().TrimStart('#');
        return c.Length == 6 && c.All(Uri.IsHexDigit) ? "#" + c.ToUpperInvariant() : null;
    }

    static string OldStillThere(string title) =>
        $"Taken over: recipes and limits use this reward now, and redemptions of the old one count as it. To let Cuetra manage it on Twitch, delete the old {title} on Twitch (Creator Dashboard > Viewer Rewards > Channel Points), then press Sync with Twitch.";

    void SetReplaces(string rewardId, string? twitchId)
    {
        lock (_gate)
        {
            if (_file.Rewards.FirstOrDefault(x => x.Id == rewardId) is not { } saved) return;
            saved.ReplacesTwitchId = twitchId;
            SaveRewards();
        }
    }

    /// <summary>
    /// Takes over a reward made on Twitch's own page: a Cuetra reward with its name, description,
    /// price, color and state, Channel Points only. Its redemptions count as the new reward at once;
    /// Cuetra makes its own copy on Twitch once the old one is deleted there (see OldStillThere).
    /// Throws RewardException when it can't (not listed, or the name is taken in Cuetra).
    /// </summary>
    public Reward TakeOver(string twitchId)
    {
        TwitchRewardInfo? info;
        lock (_gate) info = _twitchOwn.FirstOrDefault(t => t.Id == twitchId);
        if (info is null) throw new RewardException("That reward is not in the list of rewards made on Twitch any more. Press Sync with Twitch and try again.");
        var saved = Save(new Reward
        {
            Name = info.Title.Trim(), Prompt = info.Prompt, Color = Hex(info.Color), Enabled = info.Enabled, Paused = info.Paused,
            TwitchCost = Math.Max(1, info.Cost), ReplacesTwitchId = info.Id,
        });
        lock (_gate) _twitchOwn = _twitchOwn.Where(t => t.Id != twitchId).ToList();
        SetProblem(saved.Id, OldStillThere(info.Title));
        _activity.Info("rewards", $"Took over {info.Title} from Twitch. Delete the old one on Twitch's own page, then sync, and Cuetra makes its own copy it can manage.");
        Raise();
        return saved;
    }

    void SetProblem(string rewardId, string? problem)
    {
        lock (_gate)
        {
            if (problem is null) _twitchProblems.Remove(rewardId);
            else _twitchProblems[rewardId] = problem;
        }
    }

    /// <summary>
    /// Brings Twitch up to date with every reward (adds missing ones, updates the rest, notices
    /// ones deleted on Twitch) and reads which rewards Twitch has that Cuetra did not make.
    /// Returns a line for the page.
    /// </summary>
    public async Task<string> SyncTwitchAsync(CancellationToken ct = default)
    {
        if (Twitch.Api is not { } api) return "Twitch is not connected. Sign in as the streamer on Connections > Twitch, then sync again.";
        if (RefreshGame is { } readGame)
        {
            try { await readGame(ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _activity.Error("rewards", $"Could not read the game on Twitch: {ex.Message}");
            }
        }
        IReadOnlyList<TwitchRewardInfo> listed;
        try { listed = await api.ListAsync(ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var problem = $"Could not read your Twitch rewards: {ex.Message}";
            _activity.Error("rewards", problem);
            return problem;
        }
        var mine = Rewards;
        var problems = 0;
        foreach (var r in mine.Where(r => r.OnTwitch || r.TwitchId is not null))
        {
            if (r.TwitchId is { } tid && !listed.Any(t => t.Id == tid)) { r.TwitchId = null; SetTwitchId(r.Id, null); }
            if (await PushToTwitchAsync(r, ct).ConfigureAwait(false) is not null) problems++;
        }
        var ids = Rewards.SelectMany(r => new[] { r.TwitchId, r.ReplacesTwitchId }).OfType<string>().ToHashSet();
        lock (_gate) _twitchOwn = listed.Where(t => !ids.Contains(t.Id)).OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase).ToList();
        Raise();
        var onTwitch = mine.Count(r => r.OnTwitch);
        var line = problems == 0
            ? $"Twitch is up to date: {onTwitch} reward{(onTwitch == 1 ? "" : "s")} from Cuetra" + (TwitchOwn.Count > 0 ? $", and {TwitchOwn.Count} made on Twitch that Cuetra can react to." : ".")
            : $"{problems} reward{(problems == 1 ? "" : "s")} could not be brought up to date on Twitch. See the red note on each.";
        _activity.Write(problems == 0 ? ActivityLevel.Info : ActivityLevel.Warning, "rewards", line, null, null, false);
        return line;
    }

    // ------------------------------------------------------------------ the queue

    /// <summary>Marks a waiting redemption done. For Twitch ones, Twitch is told too.</summary>
    public Task DoneAsync(string redemptionId, CancellationToken ct = default) => SettleAsync(redemptionId, done: true, ct);

    /// <summary>Gives the points back: Cuetra points to the viewer's balance, Twitch ones through Twitch.</summary>
    public Task RefundAsync(string redemptionId, CancellationToken ct = default) => SettleAsync(redemptionId, done: false, ct);

    async Task SettleAsync(string redemptionId, bool done, CancellationToken ct)
    {
        Redemption copy;
        lock (_gate)
        {
            var r = _redemptions.FirstOrDefault(x => x.Id == redemptionId || x.TwitchRedemptionId == redemptionId)
                    ?? throw new RewardException($"There is no redemption {redemptionId} in the queue. It may have been cleared already.");
            if (r.Status != RedemptionStatus.Waiting)
                throw new RewardException($"{r.Name}'s {r.RewardName} is already {(r.Status == RedemptionStatus.Done ? "done" : "refunded")}.");
            copy = r.Copy();
        }
        string? goneNote = null;
        if (copy.Source == Redemption.FromTwitch)
        {
            var rewardGone = RewardAlreadyGone(copy);
            if (Twitch.Api is not { } api)
            {
                if (!rewardGone)
                    throw new RewardException($"Twitch is not connected, so Cuetra can't {(done ? "mark" : "refund")} {copy.Name}'s {copy.RewardName} on Twitch. Sign in on Connections > Twitch.");
                goneNote = GoneNote(copy, done);
            }
            else
            {
                try { await api.SetRedemptionAsync(copy.TwitchRewardId ?? "", copy.TwitchRedemptionId ?? "", done, ct).ConfigureAwait(false); }
                catch (Exception ex) when (ex is not OperationCanceledException and not RewardException)
                {
                    if (!RewardMissing(ex) && !rewardGone)
                        throw new RewardException($"Twitch did not {(done ? "mark" : "refund")} {copy.Name}'s {copy.RewardName}: {ex.Message}");
                    goneNote = GoneNote(copy, done);
                }
            }
        }
        else if (!done && copy.Currency is { Length: > 0 } currency && _points.GetCurrency(currency) is not null)
            _points.Add(new ViewerKey(copy.Platform, copy.UserId), currency, copy.Cost, $"refund: {copy.RewardName}", copy.Login);
        lock (_gate)
        {
            if (_redemptions.FirstOrDefault(x => x.Id == copy.Id) is { } r) r.Status = done ? RedemptionStatus.Done : RedemptionStatus.Refunded;
            SaveRedemptions();
        }
        if (goneNote is not null) _activity.Warn("rewards", goneNote);
        else _activity.Info("rewards", done ? $"Done: {copy.Name}'s {copy.RewardName}." : $"Refunded {copy.Name}'s {copy.RewardName}: {Price(copy.Cost, copy.Currency)} back.");
        Raise();
    }

    bool RewardAlreadyGone(Redemption copy)
    {
        lock (_gate)
        {
            if (copy.RewardId is { Length: > 0 } id && _file.Rewards.Any(r => r.Id == id)) return false;
            if (copy.TwitchRewardId is { Length: > 0 } twitch && _file.Rewards.Any(r => r.TwitchId == twitch || r.ReplacesTwitchId == twitch)) return false;
            return copy.RewardId is { Length: > 0 } || copy.TwitchRewardId is { Length: > 0 };
        }
    }

    static bool RewardMissing(Exception ex) =>
        ex is TwitchRewardGoneException
        || (ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase)
            && (ex.Message.Contains("reward", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("reward_id", StringComparison.OrdinalIgnoreCase)));

    static string GoneNote(Redemption copy, bool done) => done
        ? $"Cleared {copy.Name}'s {copy.RewardName}. Twitch no longer has that reward. Twitch marks waiting redemptions done when a reward is deleted, so the Channel Points stay spent."
        : $"Cleared {copy.Name}'s {copy.RewardName} from the queue. Twitch cannot give the {copy.Cost:N0} Channel Points back after the reward was deleted. Give them back on Twitch's Channel Points page if you still want to.";

    // ------------------------------------------------------------------ redeeming

    async Task OnEventAsync(ShowEvent ev, CancellationToken ct)
    {
        try
        {
            if (ev.Type == EventTypes.ChatMessage) await OnChatAsync(ev, ct).ConfigureAwait(false);
            else if (ev.Source == "twitch" && ev.Type == "channel-reward.reward-redemption") await OnTwitchRedeemAsync(ev, ct).ConfigureAwait(false);
            else if (ev.Source == "twitch" && ev.Type == "channel-reward.reward-redemption-updated") OnTwitchUpdated(ev);
            else if (ev.Type == "channel.stream-online" && !ev.Simulated)
            {
                ResetStream();
                var liveGame = ev.Data.GetValueOrDefault("game")?.ToString() ?? ev.Data.GetValueOrDefault("gameName")?.ToString();
                if (!string.IsNullOrWhiteSpace(liveGame)) await SetGameAsync(liveGame, ct).ConfigureAwait(false);
            }
            else if (ev.Type == "general.stream-update" && (ev.Data.GetValueOrDefault("gameUpdate") is true or "true" or "True" || ev.Data.ContainsKey("gameName")))
                await SetGameAsync(ev.Data.GetValueOrDefault("gameName")?.ToString() ?? "", ct).ConfigureAwait(false);
            else if (ev.Source == "obs" && ev.Type == "scene-changed")
                await SetSceneAsync(ev.Data.GetValueOrDefault("obs.sceneName")?.ToString() ?? "", ct).ConfigureAwait(false);
            else if (ev.Source == "meld" && ev.Type == "scene-changed")
                await SetSceneAsync(ev.Data.GetValueOrDefault("meldStudio.sceneName")?.ToString() ?? "", ct).ConfigureAwait(false);
            else if (ev.Source == "slobs" && ev.Type == "scene-changed")
                await SetSceneAsync(ev.Data.GetValueOrDefault("sd.sceneName")?.ToString() ?? "", ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _activity.Error("rewards", $"A reward redemption went wrong: {ex.Message}");
        }
    }

    async Task OnChatAsync(ShowEvent ev, CancellationToken ct)
    {
        if (ev.Actor is not { } who || ev.Text is not { } text) return;
        var t = text.Trim();
        if (!t.StartsWith('!')) return;
        string command, list;
        lock (_gate) { command = _file.Command; list = _file.ListCommand; }
        var word = t[1..].Split(' ', 2)[0];
        var rest = t.Length > word.Length + 1 ? t[(word.Length + 1)..].Trim() : "";
        if (word.Equals(list, StringComparison.OrdinalIgnoreCase) || (word.Equals(command, StringComparison.OrdinalIgnoreCase) && rest.Length == 0))
        {
            await ReplyAsync(ev, ListLine(), ct).ConfigureAwait(false);
            return;
        }
        if (!word.Equals(command, StringComparison.OrdinalIgnoreCase)) return;

        var (reward, input) = Match(rest);
        if (reward is null)
        {
            await ReplyAsync(ev, $"@{who.DisplayName} there is no reward called {Cut(rest, 30)}. Type !{list} to see them.", ct).ConfigureAwait(false);
            return;
        }
        if (Refusal(reward, who, input, chat: true) is { } no)
        {
            await ReplyAsync(ev, $"@{who.DisplayName} {no}", ct).ConfigureAwait(false);
            return;
        }
        var cost = reward.PointsCost!.Value;
        var key = new ViewerKey(who.Platform, who.UserId);
        long balance;
        bool paid;
        if (ev.Simulated) { balance = _points.Get(key, reward.Currency!); paid = balance >= cost; }
        else paid = _points.TrySpend(key, reward.Currency!, cost, $"reward: {reward.Name}", out balance, who.Login);
        if (!paid)
        {
            await ReplyAsync(ev, $"@{who.DisplayName} {reward.Name} costs {Price(cost, reward.Currency)}. You have {balance:N0}.", ct).ConfigureAwait(false);
            return;
        }
        var redemption = new Redemption
        {
            Id = NewId(), RewardId = reward.Id, RewardName = reward.Name, Source = Redemption.FromPoints, Platform = who.Platform, UserId = who.UserId,
            Login = who.Login, Name = who.DisplayName, Input = input.Length > 0 ? input : null, Cost = cost, Currency = reward.Currency, At = _time.GetUtcNow(),
            Status = reward.SkipQueue ? RedemptionStatus.Done : RedemptionStatus.Waiting, Simulated = ev.Simulated,
        };
        Keep(redemption);
        await ReplyAsync(ev, $"@{who.DisplayName} redeemed {reward.Name} for {Price(cost, reward.Currency)}.", ct).ConfigureAwait(false);
        await PublishAsync(reward, redemption, ev, ct).ConfigureAwait(false);
    }

    async Task OnTwitchRedeemAsync(ShowEvent ev, CancellationToken ct)
    {
        var twitchRewardId = ev.Data.GetValueOrDefault("rewardId")?.ToString() ?? "";
        Reward? reward;
        bool takenOver;
        lock (_gate)
        {
            reward = _file.Rewards.FirstOrDefault(r => r.TwitchId is not null && r.TwitchId == twitchRewardId)?.Copy();
            takenOver = reward is null && (reward = _file.Rewards.FirstOrDefault(r => r.ReplacesTwitchId == twitchRewardId)?.Copy()) is not null;
        }
        var who = ev.Actor;
        var input = ev.Data.GetValueOrDefault("rawInput")?.ToString();
        var status = ev.Data.GetValueOrDefault("rewardStatus")?.ToString();
        var redemption = new Redemption
        {
            Id = NewId(), RewardId = reward?.Id ?? "", RewardName = reward?.Name ?? ev.Data.GetValueOrDefault("rewardName")?.ToString() ?? "",
            Source = Redemption.FromTwitch, Platform = "twitch", UserId = who?.UserId ?? "", Login = who?.Login ?? "", Name = who?.DisplayName ?? who?.Login ?? "",
            Input = string.IsNullOrEmpty(input) ? null : input, Cost = long.TryParse(ev.Data.GetValueOrDefault("rewardCost")?.ToString(), out var c) ? c : reward?.TwitchCost ?? 0,
            At = ev.At, Status = string.Equals(status, "fulfilled", StringComparison.OrdinalIgnoreCase) ? RedemptionStatus.Done : RedemptionStatus.Waiting,
            TwitchRedemptionId = ev.Data.GetValueOrDefault("redemptionId")?.ToString(), TwitchRewardId = twitchRewardId, Simulated = ev.Simulated,
        };
        // Rewards made on Twitch's own page can't be marked done or refunded by Cuetra, so they stay out of the queue
        // (a taken-over one too, until Cuetra's own copy replaces it).
        if (reward is not null && !takenOver) Keep(redemption);
        await PublishAsync(reward, redemption, ev, ct).ConfigureAwait(false);
    }

    void OnTwitchUpdated(ShowEvent ev)
    {
        var id = ev.Data.GetValueOrDefault("redemptionId")?.ToString();
        var status = ev.Data.GetValueOrDefault("rewardStatus")?.ToString()?.ToLowerInvariant();
        if (string.IsNullOrEmpty(id) || ev.Simulated) return;
        lock (_gate)
        {
            if (_redemptions.FirstOrDefault(r => r.TwitchRedemptionId == id) is not { Status: RedemptionStatus.Waiting } r) return;
            r.Status = status switch { "fulfilled" => RedemptionStatus.Done, "canceled" => RedemptionStatus.Refunded, _ => r.Status };
            SaveRedemptions();
        }
        Raise();
    }

    /// <summary>Why this viewer can't redeem it right now, or null when they can.</summary>
    string? Refusal(Reward r, Actor who, string input, bool chat)
    {
        if (!r.Enabled) return $"{r.Name} is turned off right now.";
        if (r.Paused) return $"{r.Name} is paused right now.";
        if (HoldReason(r) is { } held) return held;
        lock (_gate)
        {
            if (chat && r.AsksForText && input.Length == 0) return $"{r.Name} needs some text: !{_file.Command} {r.Name} your text";
            var now = _time.GetUtcNow();
            if (r.CooldownSeconds > 0 && _redemptions.Where(x => x.RewardId == r.Id && x.Status != RedemptionStatus.Refunded && !x.Simulated).Select(x => x.At).DefaultIfEmpty().Max() is var last
                && last != default && last.AddSeconds(r.CooldownSeconds) > now)
                return $"{r.Name} is cooling down. Try again in {Seconds(last.AddSeconds(r.CooldownSeconds) - now)}.";
            if (r.MaxPerStream > 0 && ThisStream(r.Id).Count() >= r.MaxPerStream) return $"{r.Name} can't be redeemed again this stream.";
            if (r.MaxPerViewer > 0 && ThisStream(r.Id).Count(x => x.Platform == who.Platform && x.UserId == who.UserId) >= r.MaxPerViewer)
                return $"you've redeemed {r.Name} as many times as you can this stream.";
        }
        return null;
    }

    IEnumerable<Redemption> ThisStream(string rewardId)
    {
        var since = _file.StreamStarted ?? DateTimeOffset.MinValue;
        if (_file.Counts.TryGetValue(rewardId, out var own) && own.Since is { } mine && mine > since) since = mine;
        return _redemptions.Where(x => x.RewardId == rewardId && x.Status != RedemptionStatus.Refunded && !x.Simulated && x.At >= since);
    }

    /// <summary>The reward named at the start of the text (the longest name that fits), and what is written after it.</summary>
    (Reward? Reward, string Input) Match(string rest)
    {
        lock (_gate)
        {
            var hit = _file.Rewards.Where(r => r.WithPoints)
                .Where(r => rest.Equals(r.Name, StringComparison.OrdinalIgnoreCase) || rest.StartsWith(r.Name + " ", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(r => r.Name.Length).FirstOrDefault();
            return hit is null ? (null, "") : (hit.Copy(), rest[hit.Name.Length..].Trim());
        }
    }

    string ListLine()
    {
        List<Reward> open;
        string command;
        lock (_gate) { open = _file.Rewards.Where(r => r.WithPoints && r.Enabled && !r.Paused && HoldReason(r) is null).Select(r => r.Copy()).ToList(); command = _file.Command; }
        if (open.Count == 0) return "There are no rewards to redeem with points right now.";
        var items = string.Join(" | ", open.OrderBy(r => r.PointsCost).Select(r => $"{r.Name} {r.PointsCost:N0}"));
        var line = $"Rewards: {items}. Type !{command} and the name.";
        return line.Length <= 480 ? line : line[..477] + "...";
    }

    void Keep(Redemption r)
    {
        if (r.Simulated) return;
        lock (_gate)
        {
            _redemptions.Add(r);
            var settled = _redemptions.Where(x => x.Status != RedemptionStatus.Waiting).ToList();
            if (settled.Count > KeepDone) foreach (var old in settled.Take(settled.Count - KeepDone)) _redemptions.Remove(old);
            SaveRedemptions();
        }
        _activity.Info("rewards", $"{r.Name} redeemed {r.RewardName} for {Price(r.Cost, r.Currency)}{(r.Source == Redemption.FromPoints && r.Platform != "twitch" ? $" on {r.Platform}" : "")}{(r.Status == RedemptionStatus.Waiting ? ". It is waiting on the Rewards page." : ".")}");
        Raise();
    }

    Task PublishAsync(Reward? reward, Redemption r, ShowEvent from, CancellationToken ct)
    {
        var data = new Dictionary<string, object?>
        {
            ["rewardId"] = r.RewardId, ["rewardName"] = r.RewardName, ["rewardPrompt"] = reward?.Prompt ?? from.Data.GetValueOrDefault("rewardPrompt")?.ToString() ?? "",
            ["rewardCost"] = r.Cost, ["rewardInput"] = r.Input ?? "", ["rawInput"] = r.Input ?? "", ["redemptionId"] = r.Id,
            ["redemptionSource"] = r.Source, ["redeemedWith"] = r.Source == Redemption.FromTwitch ? "Twitch Channel Points" : CurrencyName(r.Currency),
            ["currency"] = r.Currency ?? "", ["redemptionStatus"] = r.Status.ToString().ToLowerInvariant(), ["platform"] = r.Platform,
            ["twitchRedemptionId"] = r.TwitchRedemptionId ?? "", ["twitchRewardId"] = r.TwitchRewardId ?? "",
        };
        if (reward is not null)
        {
            var (count, viewer) = Bump(reward, r);
            data["rewardCounter"] = count;
            data["rewardViewerCounter"] = viewer;
        }
        return _bus.PublishAsync(new ShowEvent
        {
            Source = Source, Type = RedeemedType, Actor = from.Actor, Channel = from.Channel, Text = r.Input, Data = data,
            Simulated = from.Simulated, CorrelationId = from.Id,
        }, ct);
    }

    Task ReplyAsync(ShowEvent ev, string text, CancellationToken ct) =>
        _chat.SendAsync(ev.Source, ev.Channel ?? "", text, replyTo: ev.Simulated ? null : ev.Id, simulated: ev.Simulated, ct: ct);

    // ------------------------------------------------------------------ helpers

    string CurrencyName(string? id) => id is { Length: > 0 } && _points.GetCurrency(id) is { } c ? (c.PluralName.Length > 0 ? c.PluralName : c.Name) : "points";

    /// <summary>"250 Gears" or "500 Channel Points".</summary>
    public string Price(long cost, string? currency) => currency is { Length: > 0 } ? $"{cost:N0} {CurrencyName(currency)}" : $"{cost:N0} Channel Points";

    static string Seconds(TimeSpan t) => t.TotalSeconds < 60 ? $"{Math.Ceiling(t.TotalSeconds):0}s" : t.TotalMinutes < 60 ? $"{Math.Ceiling(t.TotalMinutes):0} min" : $"{t.TotalHours:0.#} h";
    static string Cut(string s, int n) => s.Length <= n ? s : s[..n] + "...";
    static string? BlankToNull(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    static List<string> CleanList(List<string>? list) =>
        (list ?? new()).Select(s => s.Trim()).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    static void Normalize(Reward r)
    {
        r.Tags = CleanList(r.Tags);
        r.TagsOff = CleanList(r.TagsOff);
        r.Games = CleanList(r.Games);
        r.GamesOff = CleanList(r.GamesOff);
        r.Scenes = CleanList(r.Scenes);
        r.ScenesOff = CleanList(r.ScenesOff);
        r.Modes = CleanList(r.Modes);
        r.ModesOff = CleanList(r.ModesOff);
        r.Blocks = CleanList(r.Blocks);
    }
    static string NewId() => Guid.NewGuid().ToString("n")[..12];

    T? Load<T>(string path, string what) where T : class
    {
        try { return AtomicFile.ReadJson<T>(path); }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            _activity.Error("rewards", $"Could not read {what} ({Path.GetFileName(path)}): {ex.Message} Cuetra starts with none and leaves the file alone until you change something.");
            return null;
        }
    }

    void SaveRewards()
    {
        try { AtomicFile.WriteJson(_rewardsPath, _file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _activity.Error("rewards", $"Could not save your rewards (Rewards/rewards.json): {ex.Message}");
            throw new RewardException($"Could not save your rewards: {ex.Message}");
        }
    }

    void SaveRedemptions()
    {
        try { AtomicFile.WriteJson(_redemptionsPath, _redemptions); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _activity.Error("rewards", $"Could not save the redemption queue (Rewards/redemptions.json): {ex.Message}");
        }
    }

    void Raise() { try { Changed?.Invoke(); } catch { } }

    public void Dispose() => _subscription.Dispose();
}
