using System.Globalization;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Viewers;

/// <summary>How long an achievement counts before it can be unlocked again: for good, or each day, week or month.</summary>
public static class AchievementPeriods
{
    public const string AllTime = "all", Daily = "daily", Weekly = "weekly", Monthly = "monthly";

    public static readonly (string Title, string Kind)[] Choices =
    {
        ("All time", AllTime), ("Each day", Daily), ("Each week", Weekly), ("Each month", Monthly),
    };

    public static bool IsKnown(string? kind) => Choices.Any(c => c.Kind == kind);

    public static string Title(string? kind) => Choices.FirstOrDefault(c => c.Kind == kind).Title ?? "All time";

    /// <summary>The words after a goal: "all time", "in a day", "in a week", "in a month".</summary>
    public static string Within(string? kind) => kind switch { Daily => "in a day", Weekly => "in a week", Monthly => "in a month", _ => "all time" };

    /// <summary>The Leaderboard period that counts it: each day is Today, each week is This week (from Monday), each month is This month.</summary>
    public static BoardPeriod Board(string? kind) => kind switch
    {
        Daily => new(BoardPeriod.Today),
        Weekly => new(BoardPeriod.ThisWeek),
        Monthly => new(BoardPeriod.ThisMonth),
        _ => BoardPeriod.AllTime,
    };
}

/// <summary>One achievement on Leaderboard > Achievements: a Leaderboard stat reaching a number within a period, and what it gives.</summary>
public sealed class Achievement
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>A Leaderboard stat key, like messages or bits, or "uses" for one command, reward or recipe.</summary>
    public string Stat { get; set; } = "messages";
    /// <summary>For Stat "uses": the command, reward or recipe, like !hydrate.</summary>
    public string? Uses { get; set; }
    /// <summary>The number to reach. Hours for watch time.</summary>
    public long Target { get; set; } = 100;
    public string Period { get; set; } = AchievementPeriods.AllTime;
    /// <summary>The currency id the reward is paid in. Empty with a reward of 0: it only fires the trigger.</summary>
    public string? Currency { get; set; }
    public long Reward { get; set; }

    public Achievement Copy() => (Achievement)MemberwiseClone();
}

/// <summary>A viewer unlocked an achievement in one period. Period is the day, week or month it started (yyyy-MM-dd), or "all".</summary>
public sealed record AchievementUnlock(string Achievement, string Platform, string UserId, string Login, string Name, string Period, DateTimeOffset At, long Reward, string? Currency)
{
    public ViewerKey Viewer => new(Platform, UserId);
}

/// <summary>A change to achievements that was refused, with a message for the streamer.</summary>
public sealed class AchievementException(string message) : Exception(message);

/// <summary>A stat an achievement can count, as the editor offers it.</summary>
public sealed record AchievementStat(string Key, string Title, bool AllTimeOnly);

/// <summary>
/// Achievements: goals built from what the Leaderboard already counts. When a viewer's stat reaches an
/// achievement's number within its period, they get its reward through the points ledger, the unlock is
/// saved (once per viewer per period), Activity says so, and the Achievement unlocked trigger fires.
///
/// When goals are checked: on a short tick (<see cref="CheckEvery"/>) after viewer history, points or watch
/// time changed, and once a minute regardless. Not on every history line, on purpose:
/// a check builds the whole Leaderboard, which is too heavy for every chat line in a busy chat, a burst
/// (a gift bomb, a raid) is checked once instead of hundreds of times, and paying a reward records a
/// points line in history, which would otherwise start another check from inside the first one.
/// A few seconds of delay is fine for an achievement: nobody is waiting on it to the second.
/// </summary>
public sealed class AchievementService : IDisposable
{
    public const string UnlockedType = "achievements.unlocked";
    public const string Source = "cuetra";
    public const string FileName = "achievements.json";
    public const string UnlocksFileName = "achievements-unlocked.json";
    public const string UsesStat = "uses";
    public const int NameLimit = 60;

    public static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan CheckAnyway = TimeSpan.FromMinutes(1);

    sealed class AchievementsFile
    {
        public int Version { get; set; } = 1;
        public List<Achievement> Achievements { get; set; } = new();
    }

    sealed class UnlocksFile
    {
        public int Version { get; set; } = 1;
        public List<AchievementUnlock> Unlocks { get; set; } = new();
    }

    readonly string _path, _unlocksPath;
    readonly ViewerHistory _history;
    readonly PointsLedger _points;
    readonly WatchTimeService? _watch;
    readonly ViewerGroups? _groups;
    readonly EventBus _bus;
    readonly ActivityLog _activity;
    readonly TimeProvider _time;
    readonly object _gate = new();
    readonly List<Achievement> _list = new();
    readonly List<AchievementUnlock> _unlocks = new();
    readonly HashSet<(string Id, ViewerKey Viewer, string Period)> _unlocked = new();
    /// <summary>Problems already told in Activity, by achievement id, so a broken one is named once and not every tick.</summary>
    readonly Dictionary<string, string> _told = new(StringComparer.Ordinal);
    bool _brokenList;
    /// <summary>The unlocks file could not be read. Nothing is checked: checking would pay everyone again.</summary>
    string? _brokenUnlocks;
    bool _saveFailed;
    int _dirty = 1;
    CancellationTokenSource? _loop;

    public AchievementService(string servicesDirectory, ViewerHistory history, PointsLedger points, WatchTimeService? watch, ViewerGroups? groups,
        EventBus bus, ActivityLog activity, TimeProvider? time = null)
    {
        Directory.CreateDirectory(servicesDirectory);
        _path = Path.Combine(servicesDirectory, FileName);
        _unlocksPath = Path.Combine(servicesDirectory, UnlocksFileName);
        (_history, _points, _watch, _groups, _bus, _activity, _time) = (history, points, watch, groups, bus, activity, time ?? TimeProvider.System);
        Load();
        _history.Changed += MarkDirty;
        _points.Changed += MarkDirty;
        if (_watch is not null) _watch.Changed += MarkDirty;
    }

    /// <summary>Raised after achievements or unlocks change. UI code must marshal.</summary>
    public event Action? Changed;

    public string FilePath => _path;
    public string UnlocksPath => _unlocksPath;

    /// <summary>Why nothing is being checked, like an unreadable unlocks file, or null when checking works.</summary>
    public string? Paused { get { lock (_gate) return _brokenUnlocks; } }

    // ------------------------------------------------------------------ loading and saving

    void Load()
    {
        try
        {
            var file = AtomicFile.ReadJson<AchievementsFile>(_path);
            foreach (var a in file?.Achievements ?? new())
            {
                if (a is null) continue;
                a.Name = (a.Name ?? "").Trim();
                a.Stat = (a.Stat ?? "").Trim();
                a.Period = string.IsNullOrWhiteSpace(a.Period) ? AchievementPeriods.AllTime : a.Period.Trim();
                if (string.IsNullOrWhiteSpace(a.Id)) a.Id = NewId();
                if (_list.Any(x => x.Id == a.Id)) a.Id = NewId();
                _list.Add(a);
            }
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            _brokenList = true;
            _activity.Error("achievements", $"Could not read your achievements ({_path}): {ex.Message} Cuetra starts with none. The file is kept as it is: "
                + $"fix it and restart Cuetra, or add an achievement and the old file is set aside as {Path.GetFileNameWithoutExtension(FileName)}.broken.json.");
        }

        try
        {
            var file = AtomicFile.ReadJson<UnlocksFile>(_unlocksPath);
            foreach (var u in file?.Unlocks ?? new())
                if (u is not null && !string.IsNullOrEmpty(u.Achievement) && !string.IsNullOrEmpty(u.UserId))
                {
                    _unlocks.Add(u);
                    _unlocked.Add((u.Achievement, u.Viewer, u.Period));
                }
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            _brokenUnlocks = $"Could not read who unlocked achievements ({_unlocksPath}): {ex.Message} Achievements are paused so nobody is paid twice. Fix or delete the file, then restart Cuetra.";
            _activity.Error("achievements", _brokenUnlocks);
        }
    }

    static string NewId() => Guid.NewGuid().ToString("n")[..12];

    void SaveListLocked()
    {
        if (_brokenList)
        {
            // Keep what the streamer had: the unreadable file goes aside before the first save replaces it.
            var aside = Path.Combine(Path.GetDirectoryName(_path)!, Path.GetFileNameWithoutExtension(FileName) + ".broken.json");
            try { File.Copy(_path, aside, overwrite: true); _activity.Warn("achievements", $"Your unreadable achievements file was set aside as {aside}."); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new AchievementException($"Your achievements file ({_path}) could not be read, and could not be set aside to save a new one: {ex.Message}");
            }
            _brokenList = false;
        }
        try { AtomicFile.WriteJson(_path, new AchievementsFile { Achievements = _list }); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new AchievementException($"Could not save your achievements ({_path}): {ex.Message} Check the disk has space and the file is not open elsewhere.");
        }
    }

    bool SaveUnlocksLocked()
    {
        try
        {
            AtomicFile.WriteJson(_unlocksPath, new UnlocksFile { Unlocks = _unlocks });
            _saveFailed = false;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!_saveFailed)
                _activity.Error("achievements", $"Could not save who unlocked achievements ({_unlocksPath}): {ex.Message} Nobody gets a reward until it saves again. Check the disk has space and the file is not open elsewhere.");
            _saveFailed = true;
            return false;
        }
    }

    void Raise()
    {
        try { Changed?.Invoke(); } catch { }
    }

    // ------------------------------------------------------------------ the list

    public IReadOnlyList<Achievement> All { get { lock (_gate) return _list.Select(a => a.Copy()).ToList(); } }

    public Achievement? Get(string id) { lock (_gate) return _list.FirstOrDefault(a => a.Id == id)?.Copy(); }

    /// <summary>Adds an achievement, or throws with what to fix.</summary>
    public Achievement Add(Achievement achievement)
    {
        var a = achievement.Copy();
        a.Id = NewId();
        Tidy(a);
        if (Problem(a) is { } problem) throw new AchievementException(problem);
        lock (_gate)
        {
            if (_list.Any(x => x.Name.Equals(a.Name, StringComparison.OrdinalIgnoreCase))) throw new AchievementException($"There is already an achievement called {a.Name}. Pick another name.");
            _list.Add(a);
            try { SaveListLocked(); } catch { _list.Remove(a); throw; }
        }
        _activity.Info("achievements", $"Added the achievement {a.Name}: {Describe(a)}.");
        MarkDirty();
        Raise();
        return a.Copy();
    }

    /// <summary>Saves changes to an achievement, found by its id. Who already unlocked it stays unlocked.</summary>
    public void Update(Achievement achievement)
    {
        var a = achievement.Copy();
        Tidy(a);
        if (Problem(a) is { } problem) throw new AchievementException(problem);
        lock (_gate)
        {
            var i = _list.FindIndex(x => x.Id == a.Id);
            if (i < 0) throw new AchievementException($"The achievement {a.Name} is not there any more. It may have been deleted.");
            if (_list.Any(x => x.Id != a.Id && x.Name.Equals(a.Name, StringComparison.OrdinalIgnoreCase))) throw new AchievementException($"There is already an achievement called {a.Name}. Pick another name.");
            var old = _list[i];
            _list[i] = a;
            try { SaveListLocked(); } catch { _list[i] = old; throw; }
            _told.Remove(a.Id);
        }
        MarkDirty();
        Raise();
    }

    public void SetEnabled(string id, bool on)
    {
        var a = Get(id) ?? throw new AchievementException("That achievement is not there any more. It may have been deleted.");
        if (a.Enabled == on) return;
        a.Enabled = on;
        lock (_gate)
        {
            var i = _list.FindIndex(x => x.Id == id);
            var old = _list[i];
            _list[i] = a;
            try { SaveListLocked(); } catch { _list[i] = old; throw; }
        }
        _activity.Info("achievements", on ? $"Turned on the achievement {a.Name}." : $"Turned off the achievement {a.Name}. Nobody can unlock it until you turn it on again.");
        MarkDirty();
        Raise();
    }

    /// <summary>Deletes an achievement and the list of who unlocked it. Points already paid stay paid.</summary>
    public void Remove(string id)
    {
        Achievement gone;
        lock (_gate)
        {
            var i = _list.FindIndex(x => x.Id == id);
            if (i < 0) return;
            gone = _list[i];
            _list.RemoveAt(i);
            try { SaveListLocked(); } catch { _list.Insert(i, gone); throw; }
            if (_unlocks.RemoveAll(u => u.Achievement == id) > 0)
            {
                _unlocked.RemoveWhere(u => u.Id == id);
                SaveUnlocksLocked();
            }
        }
        _activity.Info("achievements", $"Deleted the achievement {gone.Name}. Points it already gave stay with the viewers.");
        Raise();
    }

    /// <summary>Who unlocked an achievement, newest first.</summary>
    public IReadOnlyList<AchievementUnlock> UnlocksOf(string id)
    {
        lock (_gate) return _unlocks.Where(u => u.Achievement == id).OrderByDescending(u => u.At).ToList();
    }

    static void Tidy(Achievement a)
    {
        a.Name = (a.Name ?? "").Trim();
        a.Stat = (a.Stat ?? "").Trim();
        a.Uses = string.IsNullOrWhiteSpace(a.Uses) ? null : a.Uses.Trim();
        a.Currency = string.IsNullOrWhiteSpace(a.Currency) ? null : a.Currency.Trim();
        if (a.Stat != UsesStat) a.Uses = null;
    }

    // ------------------------------------------------------------------ what an achievement can count

    /// <summary>Every stat an achievement can count: the Leaderboard's numbers (not its dates), then uses of one command, reward or recipe.</summary>
    public IReadOnlyList<AchievementStat> Stats()
    {
        var list = ViewerBoard.Stats(_points.Currencies).Where(s => !s.IsDate)
            // Balances are what a viewer has now and watch time is kept all time, so neither can count "in a week".
            .Select(s => new AchievementStat(s.Key, s.Title, s.Key == "watch" || s.Key.StartsWith(ViewerBoard.BalancePrefix, StringComparison.Ordinal)))
            .ToList();
        list.Add(new(UsesStat, "Uses of one command, reward or recipe", false));
        return list;
    }

    /// <summary>What is wrong with an achievement, in words for the streamer, or null when it works.</summary>
    public string? Problem(Achievement a)
    {
        var name = string.IsNullOrWhiteSpace(a.Name) ? "This achievement" : a.Name.Trim();
        if (string.IsNullOrWhiteSpace(a.Name)) return "Give the achievement a name.";
        if (a.Name.Trim().Length > NameLimit) return $"An achievement name can be {NameLimit} characters.";
        if (Stats().FirstOrDefault(s => s.Key == a.Stat) is not { } stat)
            return a.Stat?.StartsWith(ViewerBoard.BalancePrefix, StringComparison.Ordinal) == true
                ? $"{name} counts a currency that is gone ({a.Stat[ViewerBoard.BalancePrefix.Length..]}). Pick another goal."
                : $"{name} counts \"{a.Stat}\", which is not a Leaderboard stat. Pick another goal.";
        if (stat.Key == UsesStat && string.IsNullOrWhiteSpace(a.Uses)) return $"{name}: type the command, reward or recipe to count, like !hydrate.";
        if (!AchievementPeriods.IsKnown(a.Period)) return $"{name} has the period \"{a.Period}\". Pick All time, Each day, Each week or Each month.";
        if (stat.AllTimeOnly && a.Period != AchievementPeriods.AllTime)
            return $"{name}: {stat.Title} is kept all time only, so pick All time, or count something else.";
        if (a.Target < 1) return $"{name}: the goal must be 1 or more.";
        if (a.Reward < 0) return $"{name}: the reward cannot be below 0. Use 0 for no points.";
        if (a.Reward > 0 && (a.Currency is not { Length: > 0 } c || _points.GetCurrency(c) is null))
            return a.Currency is { Length: > 0 } gone ? $"{name} pays in {gone}, which is not one of your currencies any more. Pick a currency." : $"{name}: pick the currency the reward is paid in.";
        return null;
    }

    /// <summary>The goal in words: "Messages reaches 100 in a week", "!hydrate used 10 times all time".</summary>
    public string Describe(Achievement a)
    {
        var n = a.Target.ToString("N0", CultureInfo.InvariantCulture);
        if (a.Stat == UsesStat) return $"{a.Uses} used {n} {(a.Target == 1 ? "time" : "times")} {AchievementPeriods.Within(a.Period)}";
        var title = Stats().FirstOrDefault(s => s.Key == a.Stat)?.Title ?? a.Stat;
        var target = a.Stat == "watch" ? WatchTimeService.Format(a.Target * 3600) : n;
        return $"{title} reaches {target} {AchievementPeriods.Within(a.Period)}";
    }

    /// <summary>The reward in words: "500 Cog Coins", or "no points" when it only fires the trigger.</summary>
    public string RewardText(Achievement a)
    {
        if (a.Reward <= 0 || a.Currency is null) return "no points";
        var c = _points.GetCurrency(a.Currency);
        var word = c is null ? a.Currency : a.Reward == 1 && c.Name.Length > 0 ? c.Name : c.PluralName.Length > 0 ? c.PluralName : c.Name.Length > 0 ? c.Name : c.Id;
        return $"{a.Reward.ToString("N0", CultureInfo.InvariantCulture)} {word}";
    }

    /// <summary>The key that names the day, week or month now, in the streamer's time zone: 2027-01-04 for the week from Monday 4 January. "all" for all time.</summary>
    public string PeriodKey(string period, DateTimeOffset now) =>
        AchievementPeriods.Board(period).Since(now, _watch, _history.Zone) is { } since ? since.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "all";

    /// <summary>A viewer's number for an achievement's goal, from one Leaderboard row.</summary>
    static long Value(Achievement a, BoardRow row, IReadOnlyList<BoardStat> stats) =>
        a.Stat == UsesStat ? Recipes.Steps.ViewerStatsSteps.Uses(row.Stats, a.Uses ?? "") : stats.FirstOrDefault(s => s.Key == a.Stat)?.Value(row) ?? 0;

    /// <summary>The goal in the stat's own units: watch time is set in hours and counted in seconds.</summary>
    static long Goal(Achievement a) => a.Stat == "watch" ? a.Target * 3600 : a.Target;

    /// <summary>Viewers who reach an achievement's goal now and have not unlocked it this period: who saving it would reward.</summary>
    public IReadOnlyList<BoardRow> WhoWouldUnlock(Achievement a)
    {
        if (Problem(a) is not null) return Array.Empty<BoardRow>();
        var now = _time.GetUtcNow();
        var stats = ViewerBoard.Stats(_points.Currencies);
        var key = PeriodKey(a.Period, now);
        var rows = ViewerBoard.Build(_history, _points, _watch, _groups, now, AchievementPeriods.Board(a.Period));
        lock (_gate)
            return rows.Where(r => Counts(r) && Value(a, r, stats) >= Goal(a) && !_unlocked.Contains((a.Id, r.Key, key))).ToList();
    }

    /// <summary>You (the channel's own account) never unlock your own achievements, the same as group rules.</summary>
    static bool Counts(BoardRow r) => !r.Stats.Roles.Contains(Roles.Broadcaster);

    // ------------------------------------------------------------------ checking

    void MarkDirty() => Interlocked.Exchange(ref _dirty, 1);

    /// <summary>Checks on the tick from now on. The host starts it last, when recipes are ready for the trigger.</summary>
    public void Start()
    {
        if (_loop is not null) return;
        var loop = _loop = new CancellationTokenSource();
        _ = Task.Run(() => RunAsync(loop.Token));
    }

    async Task RunAsync(CancellationToken ct)
    {
        var last = DateTimeOffset.MinValue;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var now = _time.GetUtcNow();
                if (Interlocked.Exchange(ref _dirty, 0) == 1 || now - last >= CheckAnyway)
                {
                    last = now;
                    Check();
                }
            }
            catch (Exception ex)
            {
                _activity.Error("achievements", $"Checking achievements failed: {ex.Message} Cuetra tries again in a few seconds.");
            }
            try { await Task.Delay(CheckEvery, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>
    /// Looks at every viewer for every turned-on achievement and unlocks what they reached. Returns the
    /// unlocks it made. Safe to call at any time; the tick calls it, and tests call it straight away.
    /// </summary>
    public IReadOnlyList<AchievementUnlock> Check()
    {
        var made = new List<(AchievementUnlock Unlock, Achievement Achievement, long Value)>();
        lock (_gate)
        {
            if (_brokenUnlocks is not null) return Array.Empty<AchievementUnlock>();
            var active = new List<Achievement>();
            foreach (var a in _list.Where(a => a.Enabled))
            {
                if (Problem(a) is { } problem)
                {
                    if (!_told.TryGetValue(a.Id, out var said) || said != problem)
                        _activity.Warn("achievements", $"The achievement {a.Name} is paused: {problem}");
                    _told[a.Id] = problem;
                    continue;
                }
                _told.Remove(a.Id);
                active.Add(a);
            }
            if (active.Count == 0) return Array.Empty<AchievementUnlock>();

            var now = _time.GetUtcNow();
            var stats = ViewerBoard.Stats(_points.Currencies);
            var boards = new Dictionary<string, IReadOnlyList<BoardRow>>();
            foreach (var a in active)
            {
                if (!boards.TryGetValue(a.Period, out var rows))
                    boards[a.Period] = rows = ViewerBoard.Build(_history, _points, _watch, _groups, now, AchievementPeriods.Board(a.Period));
                var key = PeriodKey(a.Period, now);
                foreach (var r in rows)
                {
                    if (!Counts(r) || _unlocked.Contains((a.Id, r.Key, key))) continue;
                    var value = Value(a, r, stats);
                    if (value < Goal(a)) continue;
                    var paid = a.Reward > 0 ? a.Reward : 0;
                    var u = new AchievementUnlock(a.Id, r.Key.Platform, r.Key.UserId, r.Login, r.Name, key, now, paid, paid > 0 ? a.Currency : null);
                    made.Add((u, a.Copy(), value));
                }
            }
            if (made.Count == 0) return Array.Empty<AchievementUnlock>();

            // Saved before anyone is paid: if Cuetra stops between the two, a viewer misses one reward rather than getting it twice.
            foreach (var (u, _, _) in made) { _unlocks.Add(u); _unlocked.Add((u.Achievement, u.Viewer, u.Period)); }
            if (!SaveUnlocksLocked())
            {
                foreach (var (u, _, _) in made) { _unlocks.Remove(u); _unlocked.Remove((u.Achievement, u.Viewer, u.Period)); }
                return Array.Empty<AchievementUnlock>();
            }
        }

        foreach (var (u, a, value) in made)
        {
            var reward = RewardText(a);
            if (u.Reward > 0 && u.Currency is { } currency)
                _points.Add(u.Viewer, currency, u.Reward, $"Achievement: {a.Name}", u.Login);
            _activity.Info("achievements", u.Reward > 0
                ? $"{u.Name} unlocked the achievement {a.Name} ({Describe(a)}) and got {reward}."
                : $"{u.Name} unlocked the achievement {a.Name} ({Describe(a)}).");
            var data = new Dictionary<string, object?>
            {
                ["achievement"] = a.Name,
                ["achievementId"] = a.Id,
                ["achievementGoal"] = Describe(a),
                ["achievementPeriod"] = AchievementPeriods.Title(a.Period),
                ["achievementValue"] = a.Stat == "watch" ? value / 3600 : value,
                ["achievementTarget"] = a.Target,
                ["reward"] = reward,
                ["rewardAmount"] = u.Reward,
                ["rewardCurrency"] = u.Currency ?? "",
            };
            _ = _bus.PublishAsync(new ShowEvent
            {
                Source = Source, Type = UnlockedType, Data = data,
                Actor = new Actor(u.Platform, u.UserId, u.Login, u.Name, Array.Empty<string>()),
            });
        }
        Raise();
        return made.Select(m => m.Unlock).ToList();
    }

    public void Dispose()
    {
        _loop?.Cancel();
        _history.Changed -= MarkDirty;
        _points.Changed -= MarkDirty;
        if (_watch is not null) _watch.Changed -= MarkDirty;
    }
}
