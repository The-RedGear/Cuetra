using System.Globalization;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Goals;

/// <summary>What Goals/progress.json holds.</summary>
sealed class GoalProgressFile
{
    public Dictionary<string, GoalProgress> Goals { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The last things counted, so one that a platform sends again never counts twice.</summary>
    public List<string> Counted { get; set; } = new();
    public DateTimeOffset? LastLiveAt { get; set; }
}

/// <summary>
/// The Goals page: every goal, how far it is, when it starts over, and what it tells recipes.
/// goals.json holds the goals, progress.json how far they are (with the ids of what was counted, saved
/// together, so a restart neither loses nor repeats anything), history.jsonl the finished periods. A file
/// that cannot be read is reported and never written over.
/// </summary>
public sealed class GoalService : IDisposable
{
    public const string Source = "cuetra";
    public const string ProgressType = "goals.progress", MilestoneType = "goals.milestone", ReachedType = "goals.reached", ResetType = "goals.reset";
    public const string IdKey = "goalId", NameKey = "goalName", MarkKey = "goalMilestone";

    public const string DefinitionsFile = "goals.json";
    const string ProgressFile = "progress.json", HistoryFile = "history.jsonl";
    const int KeepCounted = 2000;
    /// <summary>One huge jump tells recipes about this many targets at most, then moves on quietly.</summary>
    const int MostTargetsAtOnce = 25;
    /// <summary>A recipe on Goal progress that adds to the same goal would run forever. Past this many a second, steps stop firing it.</summary>
    const int StepProgressPerSecond = 20;
    static readonly TimeSpan SameStreamGap = TimeSpan.FromMinutes(30);
    static readonly TimeSpan TickEvery = TimeSpan.FromSeconds(10);

    readonly string _dir;
    readonly EventBus _bus;
    readonly ActivityLog _activity;
    readonly TimeProvider _time;
    readonly object _gate = new();
    readonly List<IGoalSource> _sources = new();
    readonly Dictionary<string, (DateTimeOffset At, string? Problem)> _totalReads = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, (DateTimeOffset Window, int Count)> _stepEvents = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _live = new(StringComparer.OrdinalIgnoreCase);
    readonly Queue<ShowEvent> _outbox = new();
    readonly IDisposable _subscription;
    readonly CancellationTokenSource _stop = new();
    readonly Task _loop;
    IDisposable? _after;
    List<GoalDefinition> _goals = new();
    GoalProgressFile _progress = new();
    HashSet<string> _counted = new(StringComparer.Ordinal);
    string? _brokenGoals, _brokenProgress;
    string? _counterEvent;
    bool _publishing, _saveFailed;
    DateTimeOffset _liveSaved;

    public GoalService(string directory, EventBus bus, ActivityLog activity, TimeProvider? time = null, bool runLoop = true)
    {
        _dir = directory;
        _bus = bus;
        _activity = activity;
        _time = time ?? TimeProvider.System;
        Directory.CreateDirectory(directory);
        lock (_gate)
        {
            LoadGoals();
            LoadProgress();
            foreach (var gone in _progress.Goals.Keys.Where(id => _brokenGoals is null && Find(id) is null).ToList()) _progress.Goals.Remove(gone);
            foreach (var g in _goals) Settle(g);
            if (Due(Now)) SaveProgress();
        }
        _subscription = bus.Subscribe("goals", OnEventAsync);
        _loop = runLoop ? Task.Run(RunAsync) : Task.CompletedTask;
    }

    DateTimeOffset Now => _time.GetUtcNow();
    DateTime Local(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, _time.LocalTimeZone).DateTime;

    /// <summary>Something about a goal changed: its progress, its settings or the list. Raised outside any lock, on any thread.</summary>
    public event Action? Changed;

    /// <summary>The percentages recipes wait for on a goal: its id in, percentages out. Set by the host.</summary>
    public Func<string, IReadOnlyCollection<decimal>>? Marks { get; set; }

    /// <summary>On, simulated events count for real, as with Simulations change stats. Set by the host.</summary>
    public Func<bool>? CountSimulated { get; set; }

    /// <summary>Why goals cannot be saved, or null.</summary>
    public string? Problem { get { lock (_gate) return _brokenGoals ?? _brokenProgress; } }

    // ------------------------------------------------------------------ sources

    /// <summary>Adds something goals can count, like a tip service. A second one for the same platform and kind replaces the first.</summary>
    public void AddSource(IGoalSource source)
    {
        lock (_gate)
        {
            _sources.RemoveAll(s => s.Kind == source.Kind && s.Platform.Equals(source.Platform, StringComparison.OrdinalIgnoreCase));
            _sources.Add(source);
        }
        Changed?.Invoke();
    }

    /// <summary>A source connected, dropped or ran into a problem, so what goals say about it is out of date.</summary>
    public void SourcesChanged() => Changed?.Invoke();

    public IReadOnlyList<IGoalSource> Sources { get { lock (_gate) return _sources.ToArray(); } }

    static string SourceKey(IGoalSource s) => $"{s.Platform}:{s.Kind.ToString().ToLowerInvariant()}";

    /// <summary>Every platform for one kind, with whether it works for new ones or for the channel total.</summary>
    public IReadOnlyList<GoalSourceLine> Lines(GoalKind kind, bool total)
    {
        lock (_gate)
            return _sources.Where(s => s.Kind == kind).Select(s =>
            {
                var status = total ? s.Total : s.New;
                if (total && status.Level == GoalSourceLevel.Works && _totalReads.GetValueOrDefault(SourceKey(s)).Problem is { } why) status = GoalSourceStatus.Needs(why);
                return new GoalSourceLine(s.Platform, s.Name, kind, status);
            }).ToArray();
    }

    // ------------------------------------------------------------------ reading

    public IReadOnlyList<GoalSnapshot> All() { lock (_gate) return _goals.Select(Shot).ToArray(); }

    public GoalSnapshot? Get(string? id) { lock (_gate) return Find(id) is { } g ? Shot(g) : null; }

    GoalDefinition? Find(string? id) => _goals.FirstOrDefault(g => g.Id.Equals(id?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>A goal by id or name. Empty is the only goal there is. Throws with what to do otherwise.</summary>
    public string Resolve(string? which)
    {
        lock (_gate)
        {
            var w = which?.Trim() ?? "";
            if (w.Length > 0)
                return (Find(w) ?? _goals.FirstOrDefault(g => g.Name.Equals(w, StringComparison.OrdinalIgnoreCase)))?.Id
                    ?? throw new InvalidOperationException($"There is no goal called \"{w}\". Make it on the Goals page, or pick another one.");
            return _goals.Count switch
            {
                1 => _goals[0].Id,
                0 => throw new InvalidOperationException("There are no goals yet. Make one on the Goals page."),
                _ => throw new InvalidOperationException("Pick which goal. You have more than one."),
            };
        }
    }

    GoalSnapshot Shot(GoalDefinition g)
    {
        var p = State(g);
        var lines = g.Parts.SelectMany(part => Lines(part.Kind, g.ChannelTotal).Where(l => Takes(part, l.Platform, l.Status))).ToArray();
        DateTimeOffset? next = g.Reset.IsScheduled && !g.ChannelTotal && GoalCalendar.Next(g.Reset, Local(Now)) is { } at ? GoalCalendar.Moment(at, _time.LocalTimeZone) : null;
        return new GoalSnapshot(g.Copy(), p.State, p.Value, p.Target, p.Reached, p.TimesReached, p.StartedAt, next,
            new Dictionary<string, decimal>(p.By), lines, new Dictionary<string, int>(p.Skipped), g.Money ?? (g.Type == GoalType.Charity ? p.Currency ?? "" : null), !g.ChannelTotal || p.Totals.Count > 0);
    }

    // A platform that can never count is only worth a line when the goal names it.
    static bool Takes(GoalPart part, string platform, GoalSourceStatus status) => part.Takes(platform) && (part.Platforms is not null || status.Level != GoalSourceLevel.NotPossible);

    /// <summary>
    /// The variables a goal gives: goalName, goalValue, goalTarget and the rest, set by the goal triggers and steps.
    /// </summary>
    public Dictionary<string, object?> Vars(string id)
    {
        lock (_gate) return Find(id) is { } g ? Vars(g, State(g)) : new();
    }

    static Dictionary<string, object?> Vars(GoalDefinition g, GoalProgress p)
    {
        var currency = g.Money ?? (g.Type == GoalType.Charity ? p.Currency : null);
        return new()
        {
            [IdKey] = g.Id, [NameKey] = g.Name, ["goalType"] = g.Type.ToString().ToLowerInvariant(),
            ["goalValue"] = GoalMath.Plain(p.Value), ["goalTarget"] = GoalMath.Plain(p.Target), ["goalLeft"] = GoalMath.Plain(Math.Max(0, p.Target - p.Value)),
            ["goalPercent"] = GoalMath.Percent(p.Value, p.Target), ["goalDisplay"] = GoalMath.Display(g, p.Value, p.Target, currency),
            ["goalState"] = p.State.ToString().ToLowerInvariant(), ["goalReached"] = p.Reached, ["goalTimesReached"] = p.TimesReached,
        };
    }

    /// <summary>What goals.id.value and the others read anywhere in a recipe, or null when there is no such goal or value.</summary>
    public object? Variable(string name)
    {
        if (!name.StartsWith("goals.", StringComparison.OrdinalIgnoreCase)) return null;
        var rest = name[6..];
        var dot = rest.LastIndexOf('.');
        if (dot <= 0) return null;
        lock (_gate)
        {
            if (Find(rest[..dot]) is not { } g) return null;
            return Vars(g, State(g)).FirstOrDefault(v => v.Key.Equals("goal" + rest[(dot + 1)..], StringComparison.OrdinalIgnoreCase)).Value;
        }
    }

    /// <summary>The words that end a goals.id.word variable.</summary>
    public static readonly string[] VariableWords = ["value", "target", "percent", "left", "display", "name", "state", "reached", "timesReached"];

    /// <summary>Finished periods, newest first. One goal, or all of them with null.</summary>
    public IReadOnlyList<GoalPeriod> History(string? id = null)
    {
        var path = Path.Combine(_dir, HistoryFile);
        var list = new List<GoalPeriod>();
        lock (_gate)
        {
            if (!File.Exists(path)) return list;
            try
            {
                foreach (var line in File.ReadLines(path))
                {
                    if (line.Length == 0) continue;
                    // A line cut short by a power cut is skipped; the rest still reads.
                    try { if (JsonSerializer.Deserialize<GoalPeriod>(line, Json.Compact) is { } p && (id is null || p.Goal.Equals(id, StringComparison.OrdinalIgnoreCase))) list.Add(p); }
                    catch (JsonException) { }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _activity.Warn("goals", $"Could not read Goals/{HistoryFile}: {ex.Message}"); }
        }
        list.Reverse();
        return list;
    }

    // ------------------------------------------------------------------ changing goals

    /// <summary>Adds a goal (its id is made from its name) or saves changes to one. Returns its id.</summary>
    public string Save(GoalDefinition goal, decimal startAt = 0)
    {
        var g = goal.Copy();
        Check(g);
        string id;
        lock (_gate)
        {
            NeedFiles();
            if (g.Id.Length == 0) g.Id = NewId(g.Name);
            id = g.Id;
            var at = _goals.FindIndex(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            var was = at < 0 ? null : _goals[at];
            var next = _goals.ToList();
            if (at < 0) next.Add(g); else next[at] = g;
            WriteGoals(next);
            // Counting something else, or counting it another way, is a new goal with the same name. So is another
            // currency: dollars counted so far are not that many euros.
            var money = was is not null && was.Type == g.Type && was.Money != g.Money;
            if (was is null || was.Type != g.Type || was.ChannelTotal != g.ChannelTotal || money)
            {
                if (money && State(g) is { Value: > 0 } counted) Record(was!, counted, "currency");
                _progress.Goals[id] = new GoalProgress { Target = g.Target, StartedAt = Now, Period = GoalCalendar.Key(g.Reset, Local(Now)), Value = g.ChannelTotal ? 0 : Math.Max(0, startAt) };
                // One that starts past its target was reached before Cuetra counted it: nothing to celebrate.
                Evaluate(g, _progress.Goals[id], 0, new Cause("start", Quiet: true));
            }
            else Edited(g, State(g));
            SaveProgress();
        }
        Done();
        return id;
    }

    /// <summary>
    /// Changes what counts and what it is worth, and nothing else, so a target a recipe changed meanwhile stays.
    /// What was counted already is left alone.
    /// </summary>
    public void SetValues(string id, List<GoalPart> parts)
    {
        GoalDefinition g;
        lock (_gate) g = (Find(id) ?? throw new InvalidOperationException("This goal was deleted meanwhile.")).Copy();
        g.Parts = parts;
        Save(g);
    }

    void Edited(GoalDefinition g, GoalProgress p)
    {
        // A new schedule takes effect at its next time, never the moment it is saved.
        p.Period = GoalCalendar.Key(g.Reset, Local(Now));
        if (g.ChannelTotal)
        {
            var kept = _sources.Where(s => g.Parts.Any(part => part.Kind == s.Kind && part.Takes(s.Platform))).Select(SourceKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var gone in p.Totals.Keys.Where(k => !kept.Contains(k)).ToList()) p.Totals.Remove(gone);
            ReadTotal(g, p, quiet: true);
        }
        if (p.Step == 0 || g.AtTarget != GoalAfter.Next) Retarget(g, p, g.Target, new Cause("edit"));
    }

    static void Check(GoalDefinition g)
    {
        g.Name = (g.Name ?? "").Trim();
        g.Unit = string.IsNullOrWhiteSpace(g.Unit) ? null : g.Unit.Trim();
        if (g.Name.Length == 0) throw new ArgumentException("Give the goal a name, like Follower goal.");
        if (g.Name.Length > 80) throw new ArgumentException("The name can be 80 characters at most.");
        if (g.Target <= 0) throw new ArgumentException("The target is a number above 0.");
        if (g.Target > 1_000_000_000_000m) throw new ArgumentException("The target is too big.");
        if (g.Type == GoalType.Counter) { g.Parts.Clear(); g.ChannelTotal = false; }
        else if (g.Type == GoalType.Combined) g.ChannelTotal = false;
        else
        {
            var kind = Enum.Parse<GoalKind>(g.Type.ToString());
            g.Parts = [g.Parts.FirstOrDefault(p => p.Kind == kind) ?? new GoalPart { Kind = kind }];
            g.Parts[0].Weight = g.Parts[0].Per = 1;
        }
        if (g.ChannelTotal)
        {
            if (g.Type is not (GoalType.Followers or GoalType.Subs or GoalType.Charity)) throw new ArgumentException("Only follower, sub and charity goals can show the channel total.");
            g.Reset.Every = GoalEvery.Never;   // a channel total has nothing to go back to
        }
        CheckParts(g);
        if (!GoalCalendar.TryTime(g.Reset.At, out var at)) throw new ArgumentException($"\"{g.Reset.At}\" is not a time of day. Try 4:00 AM.");
        g.Reset.At = at.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
        g.Reset.Day = Math.Clamp(g.Reset.Day, 1, 31);
        g.Reset.Month = Math.Clamp(g.Reset.Month, 1, 12);
        if (g.NextStep < 0) throw new ArgumentException("How much the next target goes up by is 0 or more.");
        if (g.AtTarget == GoalAfter.Next)
        {
            var last = g.Target;
            foreach (var t in g.NextTargets)
            {
                if (t <= last) throw new ArgumentException($"Each next target is higher than the one before. {GoalMath.Plain(t)} comes after {GoalMath.Plain(last)}.");
                last = t;
            }
            if (g.NextTargets.Count == 0 && g.NextStep == 0) throw new ArgumentException("Say which targets come next, or how much the target goes up by.");
        }
        else { g.NextTargets.Clear(); g.NextStep = 0; }
    }

    /// <summary>What it counts and what that is worth. Throws with what to fix.</summary>
    public static void CheckParts(GoalDefinition g)
    {
        if (g.Type == GoalType.Combined && g.Parts.Count == 0) throw new ArgumentException("A combined goal adds up at least one thing. Turn one on.");
        foreach (var p in g.Parts)
        {
            p.Currency = (p.Currency ?? "").Trim().ToUpperInvariant();
            if (p.Kind == GoalKind.Tips && (p.Currency.Length != 3 || !p.Currency.All(char.IsAsciiLetter))) throw new ArgumentException("The currency is three letters, like USD.");
            if (p.Platforms is { Count: 0 }) throw new ArgumentException("Pick at least one platform to count.");
            if (p.Kind == GoalKind.Subs && !g.ChannelTotal && !p.NewSubs && !p.Resubs && !p.Gifts) throw new ArgumentException("Subs: turn on new subs, resubs or gift subs.");
            var worths = new[] { GoalSubKind.New, GoalSubKind.Resub, GoalSubKind.Gift }.Select(p.SubWorth).SelectMany(t => new[] { t.Tier1, t.Tier2, t.Tier3, t.Prime }).Append(p.Weight);
            if (worths.Any(w => w is < 0 or > 1_000_000_000m)) throw new ArgumentException("What something is worth is 0 or more, and at most a billion.");
            if (p.Per is <= 0 or > 1_000_000_000m) throw new ArgumentException("\"For every\" is a number above 0, like 100 bits.");
        }
    }

    string NewId(string name)
    {
        var slug = RecipeStore.Slug(name);
        if (slug == "recipe") slug = "goal";
        var id = slug;
        for (var i = 2; Find(id) is not null; i++) id = $"{slug}-{i}";
        return id;
    }

    public void Delete(string id)
    {
        lock (_gate)
        {
            NeedFiles();
            if (Find(id) is not { } g) return;
            WriteGoals(_goals.Where(x => x != g).ToList());
            // Its progress stays until Cuetra restarts, so Undo brings back the goal as it was.
            _activity.Info("goals", $"Deleted the goal {g.Name}. Its finished periods stay in Goals/{HistoryFile}.");
        }
        Done();
    }

    /// <summary>Puts a goal at a place in the list, 0 first.</summary>
    public void Move(string id, int index)
    {
        lock (_gate)
        {
            NeedFiles();
            if (Find(id) is not { } g) return;
            var next = _goals.Where(x => x != g).ToList();
            next.Insert(Math.Clamp(index, 0, next.Count), g);
            WriteGoals(next);
        }
        Done();
    }

    /// <summary>Reads goals.json again, after an edit by hand or Undo. Progress is kept.</summary>
    public void Reload()
    {
        lock (_gate)
        {
            LoadGoals();
            foreach (var g in _goals) Settle(g);
            SaveProgress();
        }
        Done();
    }

    // ------------------------------------------------------------------ progress by hand and from recipes

    /// <summary>Why a change happened, who set it off, and whether recipes should hear about it.</summary>
    readonly record struct Cause(string Why, Actor? Actor = null, string? Channel = null, bool Simulated = false, bool Quiet = false, bool FromStep = false);

    public void Add(string id, decimal amount, bool fromStep = false, Actor? actor = null) =>
        Act(id, (g, p) => { Countable(g, p, "add to"); Apply(g, p, p.Value + amount, new Cause(fromStep ? "step" : "hand", actor, FromStep: fromStep)); });

    public void Set(string id, decimal value, bool fromStep = false, Actor? actor = null) =>
        Act(id, (g, p) =>
        {
            if (value < 0) throw new ArgumentException("A goal is 0 or more.");
            Countable(g, p, "set");
            Apply(g, p, value, new Cause(fromStep ? "step" : "hand", actor, FromStep: fromStep));
        });

    static void Countable(GoalDefinition g, GoalProgress p, string what)
    {
        if (g.ChannelTotal) throw new InvalidOperationException($"{g.Name} shows your channel's total, so Cuetra cannot {what} it.");
        if (p.State == GoalState.Finished) throw new InvalidOperationException($"{g.Name} is finished. Start it first, which starts it over at 0.");
    }

    /// <summary>
    /// Changes the target. On a goal still at its first target this is its target from now on; on one that moved
    /// to a later target it lasts until the goal starts over.
    /// </summary>
    public void SetTarget(string id, decimal target, bool fromStep = false, Actor? actor = null) =>
        Act(id, (g, p) =>
        {
            if (target <= 0) throw new ArgumentException("The target is a number above 0.");
            if (p.Step == 0)
            {
                var next = g.Copy();
                next.Target = target;
                next.NextTargets.RemoveAll(t => t <= target);
                if (next.AtTarget == GoalAfter.Next && next.NextTargets.Count == 0 && next.NextStep == 0) next.AtTarget = GoalAfter.Keep;
                WriteGoals(_goals.Select(x => x == g ? next : x).ToList());
                g = next;
            }
            Retarget(g, p, target, new Cause(fromStep ? "step" : "hand", actor, FromStep: fromStep));
        });

    /// <summary>Goes on after a pause, or starts a finished goal over at 0. A running goal keeps going.</summary>
    public void Start(string id) => Act(id, (g, p) =>
    {
        if (p.State == GoalState.Paused) { p.State = GoalState.Running; ReadTotal(g, p, quiet: false); }
        else if (p.State == GoalState.Finished) Begin(g, p, "reset", running: true, new Cause("start"));
    });

    public void Pause(string id) => Act(id, (g, p) =>
    {
        if (p.State == GoalState.Finished) throw new InvalidOperationException($"{g.Name} is finished, so there is nothing to pause.");
        p.State = GoalState.Paused;
    });

    /// <summary>Stops counting and puts this period in the history. It stays finished until someone starts it.</summary>
    public void Finish(string id) => Act(id, (g, p) =>
    {
        if (p.State != GoalState.Finished) Record(g, p, "finished");
        p.State = GoalState.Finished;
        p.ByHand = true;
    });

    /// <summary>Puts this period in the history and starts over at 0. A paused goal stays paused.</summary>
    public void Reset(string id, bool fromStep = false, Actor? actor = null) => Act(id, (g, p) =>
    {
        if (g.ChannelTotal) throw new InvalidOperationException($"{g.Name} shows your channel's total, so there is nothing to start over.");
        Begin(g, p, "reset", p.State != GoalState.Paused, new Cause(fromStep ? "step" : "hand", actor, FromStep: fromStep));
    });

    void Act(string id, Action<GoalDefinition, GoalProgress> act)
    {
        lock (_gate)
        {
            NeedFiles();
            Due(Now);
            var g = Find(id) ?? throw new InvalidOperationException($"There is no goal with the id {id}. It may have been deleted.");
            act(g, State(g));
            SaveProgress();
        }
        Done();
    }

    // ------------------------------------------------------------------ the engine, all under the lock

    GoalProgress State(GoalDefinition g)
    {
        if (!_progress.Goals.TryGetValue(g.Id, out var p)) _progress.Goals[g.Id] = p = new GoalProgress { Target = g.Target, StartedAt = Now, Period = GoalCalendar.Key(g.Reset, Local(Now)) };
        return p;
    }

    /// <summary>After reading the files: a target changed in goals.json by hand is used.</summary>
    void Settle(GoalDefinition g)
    {
        var p = State(g);
        if (p.Target <= 0 || (p.Step == 0 && p.Target != g.Target)) Retarget(g, p, g.Target, new Cause("edit"));
        if (g.Reset.IsScheduled) p.Period ??= GoalCalendar.Key(g.Reset, Local(Now)); else p.Period = null;
    }

    void Retarget(GoalDefinition g, GoalProgress p, decimal target, Cause cause)
    {
        if (p.Target == target) return;
        p.Target = target;
        p.Marks.Clear();
        p.Reached = false;
        // Stopped at the old target: a higher one gives it somewhere to go.
        if (p.State == GoalState.Finished && !p.ByHand && p.Value < target) { p.State = GoalState.Running; p.Recorded = false; }
        if (p.State != GoalState.Finished) Evaluate(g, p, p.Value, cause);
    }

    void Apply(GoalDefinition g, GoalProgress p, decimal value, Cause cause)
    {
        var from = p.Value;
        p.Value = Math.Clamp(value, 0, 1_000_000_000_000_000m);
        if (p.Value == from) return;
        Evaluate(g, p, from, cause);
    }

    /// <summary>Fires progress, milestones and targets passed on the way from one value to the current one.</summary>
    void Evaluate(GoalDefinition g, GoalProgress p, decimal from, Cause cause)
    {
        if (p.Value != from) Tell(g, p, ProgressType, cause, ("goalAdded", GoalMath.Plain(p.Value - from)), ("goalReason", cause.Why));
        for (var hits = 1; ; hits++)
        {
            foreach (var mark in (Marks?.Invoke(g.Id) ?? []).Order())
            {
                var at = p.Target * mark / 100;
                if (p.Value < at || p.Marks.Contains(mark)) continue;
                p.Marks.Add(mark);
                // Already past it when the goal, the target or the recipe was made: not news.
                if (from < at) Tell(g, p, MilestoneType, cause, (MarkKey, GoalMath.Plain(mark)));
            }
            if (p.Value < p.Target || p.Reached) return;
            p.Reached = true;
            p.TimesReached++;
            p.ReachedAt = Now;
            var next = g.AtTarget == GoalAfter.Next ? NextTarget(g, p, hits > MostTargetsAtOnce) : null;
            Tell(g, p, ReachedType, cause, ("goalNextTarget", next is { } n ? GoalMath.Plain(n) : ""));
            if (!cause.Quiet) _activity.Info("goals", $"{g.Name} reached {GoalMath.Amount(p.Target, g.Money)}.", simulated: cause.Simulated);
            if (g.AtTarget == GoalAfter.Stop && !cause.Quiet)
            {
                Record(g, p, "finished");
                p.State = GoalState.Finished;
                p.ByHand = false;
            }
            if (next is not { } target) return;
            p.Step++;
            p.Target = target;
            p.Reached = false;
            p.Marks.Clear();
        }
    }

    static decimal? NextTarget(GoalDefinition g, GoalProgress p, bool jump)
    {
        foreach (var t in g.NextTargets) if (t > p.Target) return t;
        if (g.NextStep <= 0) return null;
        return jump ? p.Target + g.NextStep * (Math.Floor((p.Value - p.Target) / g.NextStep) + 1) : p.Target + g.NextStep;
    }

    void Record(GoalDefinition g, GoalProgress p, string why, DateTimeOffset? ended = null)
    {
        if (p.Recorded) return;
        p.Recorded = true;
        var line = new GoalPeriod
        {
            Goal = g.Id, Name = g.Name, From = p.StartedAt, To = ended ?? Now, Value = p.Value, Target = p.Target, Reached = p.Reached || p.TimesReached > 0, TimesReached = p.TimesReached, Why = why,
            Display = GoalMath.Display(g, p.Value, p.Target, g.Money ?? (g.Type == GoalType.Charity ? p.Currency : null)),
        };
        try { File.AppendAllText(Path.Combine(_dir, HistoryFile), JsonSerializer.Serialize(line, Json.Compact) + Environment.NewLine); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _activity.Error("goals", $"{g.Name}: could not add this period to Goals/{HistoryFile}: {ex.Message}"); }
    }

    /// <summary>A new period: the old one goes to the history and the goal is back at 0 and its first target.</summary>
    void Begin(GoalDefinition g, GoalProgress p, string why, bool running, Cause cause, DateTimeOffset? ended = null, DateTimeOffset? began = null)
    {
        if (p.Value != 0 || p.TimesReached > 0 || g.Reset.Every != GoalEvery.Never) Record(g, p, why, ended);
        var (value, target, reached) = (p.Value, p.Target, p.Reached || p.TimesReached > 0);
        var fresh = new GoalProgress { Target = g.Target, StartedAt = began ?? Now, Period = GoalCalendar.Key(g.Reset, Local(Now)), State = running ? GoalState.Running : GoalState.Paused, Currency = p.Currency };
        _progress.Goals[g.Id] = fresh;
        if (g.ChannelTotal) { fresh.Totals = p.Totals; ReadTotal(g, fresh, quiet: true); }
        Tell(g, fresh, ResetType, cause, ("goalReason", why), ("goalLastValue", GoalMath.Plain(value)), ("goalLastTarget", GoalMath.Plain(target)), ("goalLastReached", reached));
        _activity.Info("goals", $"{g.Name} starts over{(g.ChannelTotal ? "" : " at 0")}. It ended at {GoalMath.Display(g, value, target, g.Money)}.");
    }

    /// <summary>Starts over every goal whose next period has begun. Asked before anything counts, so nothing lands in the wrong day.</summary>
    bool Due(DateTimeOffset now)
    {
        if (_brokenGoals is not null || _brokenProgress is not null) return false;
        var local = Local(now);
        var any = false;
        foreach (var g in _goals)
        {
            if (!g.Reset.IsScheduled) continue;
            var p = State(g);
            var key = GoalCalendar.Key(g.Reset, local);
            if (string.CompareOrdinal(key, p.Period) <= 0) continue;
            any = true;
            if (p.State == GoalState.Finished && p.ByHand) { p.Period = key; continue; }
            // The period ended when it was due, also when Cuetra was closed then.
            DateTimeOffset? ended = DateTime.TryParseExact(p.Period, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                && GoalCalendar.Next(g.Reset, day + GoalCalendar.Time(g.Reset.At)) is { } end ? GoalCalendar.Moment(end, _time.LocalTimeZone) : null;
            DateTimeOffset? began = GoalCalendar.Began(g.Reset, local) is { } b ? GoalCalendar.Moment(b, _time.LocalTimeZone) : null;
            Begin(g, p, g.Reset.Every.ToString().ToLowerInvariant(), p.State != GoalState.Paused, new Cause("schedule"), ended, began);
        }
        return any;
    }

    void Tell(GoalDefinition g, GoalProgress p, string type, Cause cause, params (string Key, object? Value)[] more)
    {
        if (cause.Quiet) return;
        if (cause.FromStep && type == ProgressType)
        {
            var (window, count) = _stepEvents.GetValueOrDefault(g.Id);
            if (Now - window > TimeSpan.FromSeconds(1)) (window, count) = (Now, 0);
            _stepEvents[g.Id] = (window, ++count);
            if (count == StepProgressPerSecond + 1)
                _activity.Warn("goals", $"Recipes changed {g.Name} more than {StepProgressPerSecond} times in a second, probably one that reacts to its own change. Its Goal progress trigger is paused for a moment. The goal still counts.");
            if (count > StepProgressPerSecond) return;
        }
        var data = Vars(g, p);
        foreach (var (k, v) in more) data[k] = v;
        _outbox.Enqueue(new ShowEvent { Source = Source, Type = type, At = Now, Actor = cause.Actor, Channel = cause.Channel, Data = data, Simulated = cause.Simulated });
    }

    // ------------------------------------------------------------------ counting

    Task OnEventAsync(ShowEvent ev, CancellationToken ct)
    {
        if (ev.Source == Source && ev.Type.StartsWith("goals.", StringComparison.Ordinal)) return Task.CompletedTask;
        var changed = false;
        lock (_gate)
        {
            if (_goals.Count == 0 || _brokenGoals is not null) return Task.CompletedTask;
            foreach (var source in _sources)
            {
                GoalGain? gain;
                try { gain = source.Read(ev); }
                catch (Exception ex) { _activity.Error("goals", $"{source.Name} sent something goals could not read ({ev.Type}): {ex.Message}"); continue; }
                if (gain is not { Amount: > 0 }) continue;
                // A total goal reads its new total soon, not at the next round.
                if (_goals.Any(g => g.ChannelTotal && g.Parts.Any(p => p.Kind == source.Kind)) && _totalReads.TryGetValue(SourceKey(source), out var read) && !ev.Simulated)
                    _totalReads[SourceKey(source)] = (Now - source.TotalEvery + TimeSpan.FromSeconds(5), read.Problem);
                changed |= Count(source, gain, ev);
            }
        }
        if (changed) Changed?.Invoke();
        return Task.CompletedTask;
    }

    bool Count(IGoalSource source, GoalGain gain, ShowEvent ev)
    {
        var real = !gain.Test && !ev.Practice && (!ev.Simulated || CountSimulated?.Invoke() == true);
        var note = gain.Test && !ev.Simulated ? "[test]" : "[simulated]";
        var key = $"{SourceKey(source)}:{gain.Key ?? ev.Id}";
        if (real)
        {
            if (_counted.Contains(key)) return false;
            Due(Now);
        }
        var any = false;
        foreach (var g in _goals.ToArray())
        {
            if (g.ChannelTotal) continue;
            var p = State(g);
            if (p.State != GoalState.Running) continue;
            if (g.FollowsSubCounter && source.Kind == GoalKind.Subs && _counterEvent == ev.Id) continue;   // the counter started over on this very sub
            foreach (var part in g.Parts)
            {
                if (part.Kind != source.Kind || !part.Takes(source.Platform)) continue;
                var by = SourceKey(source);
                if (gain.Currency is { } money && Only(g, part, p, by) is { } only && !money.Equals(only, StringComparison.OrdinalIgnoreCase))
                {
                    var one = $"{GoalMath.Amount(gain.Amount, null)}{(money.Length == 0 ? " that came without a currency" : " " + money.ToUpperInvariant())}";
                    if (!real) { _activity.Info("goals", $"{note} {g.Name} counts {only}, so {one} would not count.", simulated: ev.Simulated); continue; }
                    // Every one is counted on the page; Activity says it once per currency.
                    if (!p.Skipped.ContainsKey(money)) _activity.Warn("goals", $"{g.Name} counts {only}, so {one} from {source.Name} was left out. Cuetra does not convert money. The Goals page shows how many were left out.");
                    p.Skipped[money] = p.Skipped.GetValueOrDefault(money) + 1;
                    any = true;
                    continue;
                }
                var worth = Worth(part, gain);
                if (worth <= 0) continue;
                if (!real)
                {
                    _activity.Info("goals", $"{note} would add {GoalMath.Amount(worth, g.Money)} to {g.Name}, making it {GoalMath.Display(g, p.Value + worth, p.Target, g.Money)}. Nothing changed.", simulated: ev.Simulated);
                    continue;
                }
                any = true;
                if (part.Kind == GoalKind.Charity && gain.Currency is { Length: > 0 } c) p.Currency = c.ToUpperInvariant();
                p.By[by] = GoalMath.Tidy(p.By.GetValueOrDefault(by) + worth);
                Apply(g, p, GoalMath.Tidy(p.Value + worth), new Cause(by, ev.Actor, ev.Channel, ev.Simulated));
                p = State(g);
                if (p.State != GoalState.Running) break;
            }
        }
        if (!any) return false;
        _counted.Add(key);
        _progress.Counted.Add(key);
        while (_progress.Counted.Count > KeepCounted) { _counted.Remove(_progress.Counted[0]); _progress.Counted.RemoveAt(0); }
        SaveProgress();
        return true;
    }

    /// <summary>The one currency this part may count now, so different ones are never added up. Null takes whichever comes first.</summary>
    static string? Only(GoalDefinition g, GoalPart part, GoalProgress p, string by) =>
        part.Kind == GoalKind.Tips ? part.Currency
        // Points for each dollar of tips and each euro of charity would mix them too.
        : g.Parts.FirstOrDefault(x => x.Kind == GoalKind.Tips) is { } tips ? tips.Currency
        : p.By.GetValueOrDefault(by) > 0 ? p.Currency : null;

    static decimal Worth(GoalPart part, GoalGain gain) => part.Kind switch
    {
        GoalKind.Bits when gain.PowerUp && !part.PowerUps => 0,
        GoalKind.Subs => part.Counts(gain.Sub) ? gain.Amount * part.SubWorth(gain.Sub).Of(gain.Tier) : 0,
        _ => part.Worth(gain.Amount),
    };

    /// <summary>The Twitch sub counter was set by a step, or started over at its rollover number on this event.</summary>
    public void OnSubCounterSet(int count, string? eventId)
    {
        var any = false;
        lock (_gate)
        {
            _counterEvent = eventId;
            foreach (var g in _goals.Where(g => g.FollowsSubCounter).ToArray())
            {
                var p = State(g);
                if (p.State == GoalState.Finished || p.Value == count) continue;
                Apply(g, p, count, new Cause("sub counter"));
                any = true;
            }
            if (any) SaveProgress();
        }
        if (any) Done();
    }

    // ------------------------------------------------------------------ streams

    /// <summary>
    /// A platform is live or not. Goals that start over each stream do so when nothing was live before it and
    /// the last stream was seen over half an hour ago, so a dropped stream or a restart of Cuetra goes on
    /// counting, and midnight changes nothing.
    /// </summary>
    public void SetLive(string platform, bool live, DateTimeOffset? startedAt)
    {
        lock (_gate)
        {
            var was = _live.Count > 0;
            if (!live)
            {
                if (_live.Remove(platform) && _live.Count == 0) { _progress.LastLiveAt = Now; SaveProgress(); }
                return;
            }
            _live.Add(platform);
            if (was) return;
            var seen = _progress.LastLiveAt;
            var same = seen is { } last && (Now - last <= SameStreamGap || startedAt is { } began && began <= last);
            _progress.LastLiveAt = Now;
            _liveSaved = Now;
            if (!same)
                foreach (var g in _goals.Where(g => g.Reset.Every == GoalEvery.Stream && !g.ChannelTotal).ToArray())
                {
                    var p = State(g);
                    if (p.State == GoalState.Finished && p.ByHand) continue;
                    Begin(g, p, "stream", p.State != GoalState.Paused, new Cause("schedule"));
                }
            SaveProgress();
        }
        Done();
    }

    // ------------------------------------------------------------------ the clock and channel totals

    async Task RunAsync()
    {
        using var timer = new PeriodicTimer(TickEvery, _time);
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false))
            {
                try
                {
                    TimeZoneInfo.ClearCachedData();   // the PC's time zone may have changed while Cuetra is open
                    Tick();
                    await RefreshTotalsAsync(false, _stop.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { _activity.Error("goals", $"Goals missed a check of the clock: {ex.Message}"); }
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Starts over what is due. Runs every ten seconds; tests call it.</summary>
    public void Tick()
    {
        bool changed;
        lock (_gate)
        {
            changed = Due(Now);
            var live = _live.Count > 0 && Now - _liveSaved > TimeSpan.FromMinutes(1);
            if (live) _progress.LastLiveAt = _liveSaved = Now;
            if (changed || live) SaveProgress();
        }
        if (changed) Done();
    }

    /// <summary>Reads the channel totals that channel total goals show, each as often as its platform allows.</summary>
    public async Task RefreshTotalsAsync(bool now = true, CancellationToken ct = default)
    {
        IGoalSource[] wanted;
        lock (_gate)
            wanted = _sources.Where(s => _goals.Any(g => g.ChannelTotal && State(g).State != GoalState.Finished && g.Parts.Any(p => p.Kind == s.Kind && p.Takes(s.Platform)))
                && s.Total.Level == GoalSourceLevel.Works && (now || Now - _totalReads.GetValueOrDefault(SourceKey(s)).At >= s.TotalEvery)).ToArray();
        foreach (var source in wanted)
        {
            var key = SourceKey(source);
            GoalTotal total;
            try { total = await source.ReadTotalAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                bool news;
                lock (_gate)
                {
                    news = _totalReads.GetValueOrDefault(key).Problem != ex.Message;
                    _totalReads[key] = (Now, ex.Message);
                }
                if (news) { _activity.Warn("goals", $"Could not read the {source.Name} total for {source.Kind.ToString().ToLowerInvariant()} goals: {ex.Message}"); Changed?.Invoke(); }
                continue;
            }
            lock (_gate)
            {
                _totalReads[key] = (Now, null);
                var any = false;
                foreach (var g in _goals.Where(g => g.ChannelTotal && g.Parts.Any(p => p.Kind == source.Kind && p.Takes(source.Platform))).ToArray())
                {
                    var p = State(g);
                    if (total.Currency is { } c && g.Type == GoalType.Charity) p.Currency = c.ToUpperInvariant();
                    var first = !p.Totals.ContainsKey(key);
                    if (!first && p.Totals[key] == total.Amount) continue;
                    p.Totals[key] = total.Amount;
                    any = true;
                    if (p.State == GoalState.Running) ReadTotal(g, p, quiet: first);
                }
                if (any) SaveProgress();
            }
            Done();
        }
    }

    /// <summary>Shows the totals read so far. The first read is where the channel already was, so nothing fires for it.</summary>
    void ReadTotal(GoalDefinition g, GoalProgress p, bool quiet)
    {
        if (!g.ChannelTotal) return;
        p.By = new(p.Totals, StringComparer.OrdinalIgnoreCase);
        Apply(g, p, p.Totals.Values.Sum(), new Cause("total", Quiet: quiet));
    }

    // ------------------------------------------------------------------ telling recipes

    /// <summary>
    /// Goal events go out after the event that caused them has reached every recipe, so a sub's own alert comes
    /// before "goal reached". Called once by the host, after the recipes subscribe.
    /// </summary>
    public void StartPublishing()
    {
        _after = _bus.Subscribe("goals-after", (ev, ct) => FlushAsync());
        _ = FlushAsync();
    }

    void Done()
    {
        Changed?.Invoke();
        _ = FlushAsync();
    }

    async Task FlushAsync()
    {
        lock (_gate)
        {
            if (_publishing || _after is null) return;
            _publishing = true;
        }
        while (true)
        {
            ShowEvent ev;
            lock (_gate)
                if (!_outbox.TryDequeue(out ev!)) { _publishing = false; return; }
            try { await _bus.PublishAsync(ev).ConfigureAwait(false); }
            catch (Exception ex) { _activity.Error("goals", $"Could not tell recipes about a goal: {ex.Message}"); }
        }
    }

    /// <summary>Every percentage recipes wait for on this goal.</summary>
    public static IReadOnlyCollection<decimal> MarksIn(IEnumerable<Recipe> recipes, string id) =>
        recipes.Where(r => r.Enabled).SelectMany(r => r.Triggers)
            .Where(t => t.Enabled && string.Equals(t.Type, MilestoneType, StringComparison.OrdinalIgnoreCase) && (string.IsNullOrWhiteSpace(t.Timer) || t.Timer.Trim() == "*" || t.Timer.Trim().Equals(id, StringComparison.OrdinalIgnoreCase)))
            .Select(t => GoalMath.Mark(t.At)).OfType<decimal>().Distinct().ToArray();

    // ------------------------------------------------------------------ files

    void NeedFiles()
    {
        if ((_brokenGoals ?? _brokenProgress) is { } why) throw new InvalidOperationException(why);
    }

    void LoadGoals()
    {
        try
        {
            var read = AtomicFile.ReadJson<List<GoalDefinition>>(Path.Combine(_dir, DefinitionsFile)) ?? new();
            foreach (var g in read)
            {
                if (g.Id.Length == 0 || read.Count(x => x.Id.Equals(g.Id, StringComparison.OrdinalIgnoreCase)) > 1) throw new ArgumentException($"every goal needs an id of its own, and {(g.Name.Length > 0 ? g.Name : "one goal")} does not have one");
                try { Check(g); }
                catch (ArgumentException ex) { throw new ArgumentException($"{g.Name}: {ex.Message}"); }
            }
            _goals = read;
            _brokenGoals = null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            _brokenGoals = $"Goals/{DefinitionsFile} could not be read ({ex.Message.TrimEnd('.')}). Fix or remove the file, then press Reload. Until then goals are not counted.";
            _activity.Error("goals", _brokenGoals);
        }
    }

    void LoadProgress()
    {
        try
        {
            var read = AtomicFile.ReadJson<GoalProgressFile>(Path.Combine(_dir, ProgressFile)) ?? new();
            read.Goals = new(read.Goals, StringComparer.OrdinalIgnoreCase);
            _progress = read;
            _counted = new(read.Counted, StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _brokenProgress = $"Goals/{ProgressFile} could not be read ({ex.Message.TrimEnd('.')}). Fix or remove the file, then restart Cuetra. Until then progress is not saved.";
            _activity.Error("goals", _brokenProgress);
        }
    }

    void WriteGoals(List<GoalDefinition> next)
    {
        AtomicFile.WriteJson(Path.Combine(_dir, DefinitionsFile), next);
        _goals = next;
    }

    void SaveProgress()
    {
        if (_brokenGoals is not null || _brokenProgress is not null) return;
        try
        {
            AtomicFile.WriteJson(Path.Combine(_dir, ProgressFile), _progress);
            _saveFailed = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!_saveFailed) _activity.Error("goals", $"Could not save Goals/{ProgressFile} ({ex.Message}). Goals keep counting, and Cuetra tries again at the next change.");
            _saveFailed = true;
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _subscription.Dispose();
        _after?.Dispose();
    }
}
