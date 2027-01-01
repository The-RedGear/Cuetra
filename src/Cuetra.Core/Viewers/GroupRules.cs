using System.Globalization;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Points;

namespace Cuetra.Core.Viewers;

public enum RuleIs { AtLeast, AtMost }

/// <summary>One rule of a viewer group, like watch time at least 10 hours. Stat is a key from <see cref="GroupRules.Stats"/>.</summary>
public sealed record GroupRule(string Stat, RuleIs Is, double Value);

/// <summary>What rules can ask about one viewer: what viewer history, watch time and the points ledger already keep.</summary>
public sealed class ViewerFacts
{
    public required GroupMember Who { get; init; }
    public string Name { get; set; } = "";
    public long Messages { get; init; }
    public long DaysActive { get; init; }
    /// <summary>The most months any of their sub or resub messages said.</summary>
    public long SubMonths { get; init; }
    public long Bits { get; init; }
    public long GiftedSubs { get; init; }
    public DateTimeOffset? FirstSeen { get; init; }
    public DateTimeOffset? LastSeen { get; set; }
    public long WatchSeconds { get; set; }
    /// <summary>The channel's own account: never added by rules.</summary>
    public bool IsBroadcaster { get; init; }
    public Dictionary<string, long> Balances { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Something a rule can compare: its name, the word after the number, the viewer's value, and that value in words.</summary>
public sealed record RuleStat(string Key, string Title, string One, string Many, Func<ViewerFacts, DateTimeOffset, double?> Value, Func<ViewerFacts, DateTimeOffset, string> Say)
{
    public string Unit(double value) => value == 1 ? One : Many;
}

/// <summary>What saving a set of rules does to one viewer.</summary>
public enum RuleFate { Joins, Leaves, Stays, ByHand, KeptOut }

public sealed record RulePreviewRow(ViewerFacts Viewer, RuleFate Fate, string Numbers);

/// <summary>Who a set of rules matches and what saving would change. Problem is set when the rules cannot be checked.</summary>
public sealed record RulePreview(IReadOnlyList<RulePreviewRow> Rows, string? Problem = null)
{
    public int Count(RuleFate fate) => Rows.Count(r => r.Fate == fate);
    public int Matching => Rows.Count(r => r.Fate != RuleFate.Leaves);
}

/// <summary>
/// Fills your own viewer groups from their rules. A viewer joins when they match every rule and leaves
/// when they stop, except anyone added or removed by hand or by a recipe: rules never move those.
/// A viewer is checked when they do something (one viewer, so a chat line stays cheap) and everyone
/// once a minute, for what changes while they are quiet: watch time, balances and days since.
/// </summary>
public sealed class GroupRules : IDisposable
{
    static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(1);

    readonly ViewerGroups _groups;
    readonly ViewerHistory _history;
    readonly PointsLedger _points;
    readonly WatchTimeService _watch;
    readonly ActivityLog _activity;
    readonly TimeProvider _time;
    readonly IDisposable _subscription;
    CancellationTokenSource? _loop;
    /// <summary>One check at a time, so an older look at everyone never undoes a newer one.</summary>
    readonly object _gate = new();
    /// <summary>Groups whose rules cannot be checked, with the reason already told.</summary>
    readonly Dictionary<string, string> _problems = new(StringComparer.OrdinalIgnoreCase);

    public GroupRules(ViewerGroups groups, ViewerHistory history, PointsLedger points, WatchTimeService watch, EventBus bus, ActivityLog activity, TimeProvider? time = null)
    {
        (_groups, _history, _points, _watch, _activity, _time) = (groups, history, points, watch, activity, time ?? TimeProvider.System);
        _subscription = bus.Subscribe("group-rules", OnEventAsync);
    }

    /// <summary>Checks everyone now and then once a minute. The host starts it last, when recipes are ready to react.</summary>
    public void Start()
    {
        if (_loop is not null) return;
        var loop = _loop = new CancellationTokenSource();
        _ = Task.Run(() => RunAsync(loop.Token));
    }

    // ------------------------------------------------------------------ what rules can ask

    public const string BalancePrefix = ViewerBoard.BalancePrefix;

    public IReadOnlyList<RuleStat> Stats()
    {
        static double? Days(DateTimeOffset? at, DateTimeOffset now) => at is { } a ? Math.Max(0, (now - a).TotalDays) : null;
        static string Ago(DateTimeOffset? at, DateTimeOffset now) => Days(at, now) is not { } d ? "unknown" : (long)d switch { 0 => "today", 1 => "1 day ago", var n => $"{n:N0} days ago" };
        static string N(long n, string one, string many) => $"{n.ToString("N0", CultureInfo.CurrentCulture)} {(n == 1 ? one : many)}";
        var list = new List<RuleStat>
        {
            new("watch", "Watch time", "hour", "hours", (v, _) => v.WatchSeconds / 3600.0, (v, _) => WatchTimeService.Format(v.WatchSeconds) + " watched"),
            new("messages", "Messages", "", "", (v, _) => v.Messages, (v, _) => N(v.Messages, "message", "messages")),
        };
        foreach (var c in _points.Currencies)
        {
            var id = c.Id;
            var name = !string.IsNullOrWhiteSpace(c.PluralName) ? c.PluralName : !string.IsNullOrWhiteSpace(c.Name) ? c.Name : id;
            list.Add(new(BalancePrefix + id, name, "", "", (v, _) => v.Balances.GetValueOrDefault(id), (v, _) => N(v.Balances.GetValueOrDefault(id), string.IsNullOrWhiteSpace(c.Name) ? name : c.Name, name)));
        }
        list.AddRange(new RuleStat[]
        {
            new("subMonths", "Subscribed for", "month", "months", (v, _) => v.SubMonths, (v, _) => N(v.SubMonths, "sub month", "sub months")),
            new("daysActive", "Days active", "", "", (v, _) => v.DaysActive, (v, _) => N(v.DaysActive, "active day", "active days")),
            new("firstSeen", "First seen", "day ago", "days ago", (v, now) => Days(v.FirstSeen, now), (v, now) => "first seen " + Ago(v.FirstSeen, now)),
            new("lastSeen", "Last seen", "day ago", "days ago", (v, now) => Days(v.LastSeen, now), (v, now) => "last seen " + Ago(v.LastSeen, now)),
            new("bits", "Bits", "", "", (v, _) => v.Bits, (v, _) => N(v.Bits, "bit", "bits")),
            new("gifts", "Gifted subs", "", "", (v, _) => v.GiftedSubs, (v, _) => N(v.GiftedSubs, "gifted sub", "gifted subs")),
        });
        return list;
    }

    /// <summary>The rules in one line: Watch time at least 10 hours, and Messages at least 100.</summary>
    public string Describe(IEnumerable<GroupRule> rules)
    {
        var stats = Stats();
        return string.Join(", and ", rules.Select(r =>
        {
            var stat = stats.FirstOrDefault(s => s.Key == r.Stat);
            var unit = stat?.Unit(r.Value) ?? "";
            return $"{stat?.Title ?? r.Stat} {(r.Is == RuleIs.AtLeast ? "at least" : "at most")} {r.Value.ToString("#,0.##", CultureInfo.CurrentCulture)}{(unit.Length > 0 ? " " + unit : "")}";
        }));
    }

    /// <summary>
    /// The rules with their stats looked up, or why they cannot be checked. A group with a problem is left
    /// as it is: a deleted currency or an unreadable watch time file must not empty it.
    /// </summary>
    (List<(RuleStat Stat, GroupRule Rule)>? Tests, string? Problem) Read(IReadOnlyList<GroupRule> rules, IReadOnlyList<RuleStat> stats)
    {
        var tests = new List<(RuleStat, GroupRule)>();
        foreach (var r in rules)
        {
            if (stats.FirstOrDefault(s => s.Key == r.Stat) is not { } stat)
                return (null, r.Stat?.StartsWith(BalancePrefix, StringComparison.Ordinal) == true
                    ? $"There is no currency called {r.Stat[BalancePrefix.Length..]} any more. Pick another one in its rules."
                    : $"Cuetra does not know the rule \"{r.Stat}\". Pick another one in its rules.");
            if (r.Stat == "watch" && !_watch.IsReadable)
                return (null, "Watch time could not be read (Services/watchtime.json), so its watch time rule cannot be checked.");
            tests.Add((stat, r));
        }
        return (tests, null);
    }

    bool Matches(ViewerFacts v, List<(RuleStat Stat, GroupRule Rule)> tests, DateTimeOffset now)
    {
        if (tests.Count == 0) return false;
        foreach (var (stat, rule) in tests)
            if (stat.Value(v, now) is not { } value || (rule.Is == RuleIs.AtLeast ? value < rule.Value : value > rule.Value)) return false;
        // You, your bots and the names left out of watch time are not regulars.
        return !v.IsBroadcaster && !_watch.IsLeftOut(v.Who.Login);
    }

    // ------------------------------------------------------------------ looking at viewers

    static ViewerFacts From(ViewerStats s) => new()
    {
        Who = Who(s.Platform, s.UserId, s.Login),
        Name = s.Name.Length > 0 ? s.Name : s.Login,
        Messages = s.Messages, DaysActive = s.DaysActive, SubMonths = s.SubMonths, Bits = s.Bits, GiftedSubs = s.GiftedSubs,
        FirstSeen = s.FirstSeen, LastSeen = s.LastSeen, IsBroadcaster = s.Roles.Contains(Roles.Broadcaster),
    };

    static void AddWatch(ViewerFacts v, long seconds, DateTimeOffset? lastSeen)
    {
        v.WatchSeconds += seconds;
        if (lastSeen is { } at && (v.LastSeen is null || at > v.LastSeen)) v.LastSeen = at;
    }

    /// <summary>Everyone Cuetra knows, each looked up once, whatever the number of viewers.</summary>
    public IReadOnlyList<ViewerFacts> Everyone()
    {
        var all = new Dictionary<ViewerKey, ViewerFacts>();
        ViewerFacts Get(ViewerKey key, string? login, string? name)
        {
            if (all.TryGetValue(key, out var v)) return v;
            login = string.IsNullOrEmpty(login) ? key.UserId : login;
            return all[key] = new ViewerFacts { Who = Who(key.Platform, key.UserId, login), Name = string.IsNullOrWhiteSpace(name) ? login : name };
        }
        foreach (var (key, v) in _history.Select(s => (s.Key, From(s)))) all[key] = v;
        var watched = _watch.Totals();
        foreach (var w in watched.Where(w => w.UserId.Length > 0))
            AddWatch(Get(new ViewerKey(w.Platform, w.UserId), w.Login, w.Name), w.TotalSeconds, w.LastSeen);
        var ids = _points.Currencies.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var (viewer, login, currency, balance) in _points.Balances())
            if (ids.Contains(currency)) Get(viewer, login, null).Balances[currency] = balance;

        // Someone first known only by name can be filed twice, by name and later by id. The id is who they
        // are now, so the older one is left out: that is also what a check of just that viewer sees.
        var known = new Dictionary<(string, string), ViewerFacts>();
        foreach (var v in all.Values.Where(v => v.Who.UserId.Length > 0)) known.TryAdd((v.Who.Platform, v.Who.Login), v);
        foreach (var (key, v) in all.Where(kv => kv.Value.Who.UserId.Length == 0).ToList())
            if (!known.TryAdd((v.Who.Platform, v.Who.Login), v)) all.Remove(key);
        foreach (var w in watched.Where(w => w.UserId.Length == 0))
        {
            var login = w.Login.ToLowerInvariant();
            AddWatch(known.TryGetValue((w.Platform, login), out var v) ? v : Get(new ViewerKey(w.Platform, login), login, w.Name), w.TotalSeconds, w.LastSeen);
        }
        return all.Values.ToList();
    }

    /// <summary>History, watch time and points file someone they only know by name under that name: a group then waits for their id.</summary>
    static GroupMember Who(string platform, string userId, string login) =>
        new() { Platform = platform, UserId = userId.Equals(login, StringComparison.OrdinalIgnoreCase) ? "" : userId, Login = login.ToLowerInvariant() };

    ViewerFacts Look(Actor a)
    {
        var v = _history.Find(new ViewerKey(a.Platform, a.UserId), From)
            ?? new ViewerFacts { Who = new GroupMember { Platform = a.Platform, UserId = a.UserId, Login = a.Login.ToLowerInvariant() }, Name = a.DisplayName };
        // Found by name, it may be someone else who had that name before.
        if (_watch.Find(a.Platform, a.UserId, a.Login) is { } w && (w.UserId.Length == 0 || w.UserId == a.UserId)) AddWatch(v, w.TotalSeconds, w.LastSeen);
        foreach (var c in _points.Currencies) v.Balances[c.Id] = _points.Get(new ViewerKey(a.Platform, a.UserId), c.Id);
        return v;
    }

    /// <summary>Who these rules match and what saving them on this group would do, using the same steps as the real check.</summary>
    public RulePreview Preview(string group, IReadOnlyList<GroupRule> rules, IReadOnlyList<ViewerFacts> everyone)
    {
        var (tests, problem) = Read(rules, Stats());
        if (tests is null || _groups.Find(group) is not { IsEveryone: false } g) return new(Array.Empty<RulePreviewRow>(), problem ?? $"{group} is not one of your groups any more.");
        var now = _time.GetUtcNow();
        var stats = tests.Select(t => t.Stat).Distinct().ToList();
        var facts = new Dictionary<GroupMember, ViewerFacts>(ReferenceEqualityComparer.Instance);
        foreach (var v in everyone) if (g.Allows(v.Who.Platform) && Matches(v, tests, now)) facts[v.Who] = v;
        var plan = ViewerGroups.Plan(g, facts.Keys.ToList());
        // Someone leaving does not match, so their numbers are looked up apart, to show why.
        var known = plan.Leaves.Count == 0 ? null : new MemberLookup<ViewerFacts>(everyone.Select(v => (v.Who, v)));
        RulePreviewRow Row(ViewerFacts v, RuleFate fate) => new(v, fate, string.Join(", ", stats.Select(s => s.Say(v, now))));
        var rows = plan.Joins.Select(m => Row(facts[m], RuleFate.Joins))
            .Concat(plan.Leaves.Select(m => Row(known!.Find(m) ?? new ViewerFacts { Who = m, Name = m.Login }, RuleFate.Leaves)))
            .Concat(plan.Stays.Select(m => Row(facts[m], RuleFate.Stays)))
            .Concat(plan.ByHand.Select(m => Row(facts[m], RuleFate.ByHand)))
            .Concat(plan.KeptOut.Select(m => Row(facts[m], RuleFate.KeptOut)));
        return new(rows.OrderBy(r => r.Fate).ThenBy(r => r.Viewer.Name, StringComparer.OrdinalIgnoreCase).ToList());
    }

    // ------------------------------------------------------------------ checking

    /// <summary>Why a group's rules are paused, like a currency that is gone, or null when they work.</summary>
    public string? ProblemOf(ViewerGroup group) => group.Rules is { Count: > 0 } rules ? Read(rules, Stats()).Problem : null;

    /// <summary>Saves a group's rules (none turns them off) and fills the group from them right away.</summary>
    public void Save(string group, IReadOnlyList<GroupRule> rules)
    {
        if (Read(rules, Stats()).Problem is { } problem) throw new ArgumentException(problem);
        _groups.SetRules(group, rules, rules.Count == 0 ? "" : Describe(rules));
        Check();
    }

    /// <summary>Undoes adding someone by hand: from now on the rules decide about them, so they may leave right away.</summary>
    public void LetRulesDecide(string group, string platform, string userIdOrLogin)
    {
        if (_groups.LetRulesDecide(group, platform, userIdOrLogin)) Check();
    }

    /// <summary>The same for everyone who was removed by hand.</summary>
    public void LetRulesDecideAboutRemoved(string group)
    {
        if (_groups.ForgetKeptOut(group) > 0) Check();
    }

    /// <summary>Checks every viewer against every group with rules. Costs nothing when no group has any.</summary>
    public void Check() => Check(null);

    void Check(Actor? only)
    {
        var withRules = _groups.Editable.Where(g => g.HasRules).ToList();
        if (withRules.Count == 0) return;
        IReadOnlyList<RuleChange> changes;
        lock (_gate)
        {
            var stats = Stats();
            var everyone = only is null ? Everyone() : new[] { Look(only) };
            var now = _time.GetUtcNow();
            var results = new List<RuleResult>();
            foreach (var g in withRules)
            {
                if (g.Rules is not { Count: > 0 } rules) continue;
                var (tests, problem) = Read(rules, stats);
                if (tests is null) { Tell(g.Name, problem!); continue; }
                if (_problems.Remove(g.Name)) _activity.Info("groups", $"The rules of {g.Name} work again.");
                results.Add(new RuleResult(rules, everyone.Where(v => g.Allows(v.Who.Platform) && Matches(v, tests, now)).Select(v => v.Who).ToList(), only is null ? null : everyone[0].Who));
            }
            changes = _groups.ApplyRules(results);
        }
        // Outside the lock: this starts recipes, which may change groups themselves.
        _groups.Announce(changes);
    }

    void Tell(string group, string problem)
    {
        if (_problems.GetValueOrDefault(group) == problem) return;
        _problems[group] = problem;
        _activity.Warn("groups", $"The rules of {group} are paused, and everyone in it stays: {problem}");
    }

    Task OnEventAsync(ShowEvent ev, CancellationToken ct)
    {
        if (!ev.Simulated && ev.Actor is { UserId.Length: > 0 } a && !Recipes.Simulation.IsSimulated(a)) Check(a);
        return Task.CompletedTask;
    }

    async Task RunAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(CheckEvery, _time);
        try
        {
            do
            {
                try { Check(); }
                catch (Exception ex) { _activity.Error("groups", $"Viewer group rules could not be checked: {ex.Message}. Cuetra tries again in a minute."); }
            }
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
        }
        catch (OperationCanceledException) { }
    }

    public void Dispose()
    {
        _loop?.Cancel();
        _loop?.Dispose();
        _subscription.Dispose();
    }
}
