using System.Globalization;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Timers;

/// <summary>What adds time to one subathon, saved on its timer in Timers/timers.json. Seconds; 0 turns a row off.</summary>
public sealed class SubathonSettings
{
    public int StartSeconds { get; set; } = 4 * 3600;
    public int Tier1 { get; set; } = 300;
    public int Tier2 { get; set; } = 600;
    public int Tier3 { get; set; } = 1500;
    public int Prime { get; set; } = 300;
    public bool Resubs { get; set; } = true;
    public bool GiftSubs { get; set; } = true;
    /// <summary>Seconds for every 100 bits. 50 bits adds half.</summary>
    public int Per100Bits { get; set; } = 60;
    public int Follow { get; set; }
    /// <summary>Seconds per raiding viewer.</summary>
    public int RaidPerViewer { get; set; }
    /// <summary>The time left never goes above this. 0: no cap.</summary>
    public int CapSeconds { get; set; }
    public decimal HappyMultiplier { get; set; } = 2;
    public DateTimeOffset? HappyUntil { get; set; }
    /// <summary>Only read from the old Services/subathon.json, when it moves onto timers. Hype train timers have their own switch now.</summary>
    public bool FollowHypeTrain { get; set; } = true;
}

/// <summary>One line of a subathon's recent list.</summary>
public sealed record SubathonEntry(DateTimeOffset At, string Text, TimeSpan Added, bool Simulated);

/// <summary>The hype train as Twitch last described it.</summary>
public sealed record HypeTrainState(bool Active, int Level, int Percent, int Total, DateTimeOffset? ExpiresAt);

/// <summary>
/// Subathons and hype trains, as kinds of timer. Every Subathon timer is a countdown that subs,
/// gifts, bits, follows and raids add time to, by its own rules, with a cap and a happy hour
/// multiplier; make as many as you like. Every Hype train timer whose Follow Twitch is on has its end
/// moved to Twitch's expiresAt on every start, update and level up: Twitch moves that time at each new
/// level, so the same timer is overridden, never a new one. Simulated events only say what they
/// would have done.
/// </summary>
public sealed class Subathon : IDisposable
{
    /// <summary>The id the one subathon had before subathons were timers. Kept so old links still work.</summary>
    public const string TimerId = "subathon";
    /// <summary>The id the one hype train timer had before hype trains were timers.</summary>
    public const string HypeTimerId = "hype-train";
    public const string Source = "cuetra";
    public const string StartedType = "subathon.started";
    public const string PausedType = "subathon.paused";
    public const string ResumedType = "subathon.resumed";
    public const string EndedType = "subathon.ended";
    public const string TimeAddedType = "subathon.time-added";
    public const string TimeLeftType = "subathon.time-left";
    public const string RunningForType = "subathon.running-for";
    public const string HappyStartedType = "subathon.happy-hour-started";
    public const string HappyEndedType = "subathon.happy-hour-ended";
    /// <summary>Event data: the mark in whole seconds that a time trigger compares with its At.</summary>
    public const string MarkKey = "markSeconds";
    /// <summary>Event data: which subathon an event is about. A trigger's Subathon choice compares with it.</summary>
    public const string IdKey = "subathonId";
    const int Kept = 50;

    readonly TimerService _timers;
    readonly EventBus _bus;
    readonly ActivityLog _activity;
    readonly AlertOverlay? _overlay;
    readonly IDisposable _subscription;
    readonly object _gate = new();
    readonly Dictionary<string, Run> _runs = new(StringComparer.OrdinalIgnoreCase);
    HypeTrainState _hype = new(false, 0, 0, 0, null);

    /// <summary>What one subathon did this session: its recent list, and what the clock watcher saw last.</summary>
    sealed class Run
    {
        public readonly LinkedList<SubathonEntry> Recent = new();
        public TimeSpan TotalAdded;
        public TimerState LastState = TimerState.Stopped;
        public TimeSpan? LastLeft;
        public TimeSpan LastElapsed;
        public bool WasHappy;
    }

    public Subathon(string servicesDirectory, TimerService timers, EventBus bus, ActivityLog activity, AlertOverlay? overlay = null)
    {
        _timers = timers;
        _bus = bus;
        _activity = activity;
        _overlay = overlay;
        MoveOldSubathon(Path.Combine(servicesDirectory, "subathon.json"));
        _subscription = bus.Subscribe("subathon", (ev, _) => { Handle(ev); return Task.CompletedTask; });
        lock (_gate)
            foreach (var t in Subathons)
            {
                var run = R(t.Id);
                run.LastState = t.State;
            }
        _timers.TimerChanged += OnTimerChanged;
        _timers.Ticked += OnTick;
    }

    /// <summary>
    /// The marks recipes wait for: (trigger type, seconds), like (subathon.time-left, 3600). Set by the
    /// host from the loaded recipes, so only marks someone uses are watched.
    /// </summary>
    public Func<IEnumerable<(string Type, int Seconds)>>? Marks { get; set; }

    public event Action? Changed;

    /// <summary>Every Subathon timer, by name.</summary>
    public IReadOnlyList<TimerSnapshot> Subathons => _timers.All().Where(t => t.Mode == TimerMode.Subathon).ToList();

    /// <summary>Every Hype train timer, by name.</summary>
    public IReadOnlyList<TimerSnapshot> HypeTimers => _timers.All().Where(t => t.Mode == TimerMode.HypeTrain).ToList();

    public HypeTrainState Hype { get { lock (_gate) return _hype; } }

    /// <summary>
    /// Which subathon a step or trigger means: by id or name, or when empty, the only one there is.
    /// Throws with what to do when there is none, or more than one and none was picked.
    /// </summary>
    public string Resolve(string? which)
    {
        var all = Subathons;
        if (string.IsNullOrWhiteSpace(which) || which.Trim() == "*")
        {
            if (all.Count == 1) return all[0].Id;
            if (all.Count == 0) throw new InvalidOperationException("There is no subathon yet. Make one on Triggers > Timers with New timer > Subathon.");
            throw new InvalidOperationException($"There are {all.Count} subathons ({string.Join(", ", all.Select(t => t.Name))}). Pick which one in the step.");
        }
        var id = _timers.Find(which.Trim());
        if (id is null || _timers.Get(id)?.Mode != TimerMode.Subathon)
            throw new InvalidOperationException($"There is no subathon called \"{which.Trim()}\". Your subathons: {(all.Count == 0 ? "none yet" : string.Join(", ", all.Select(t => t.Name)))}.");
        return id;
    }

    public TimerSnapshot? Timer(string id) => _timers.Get(id) is { Mode: TimerMode.Subathon } t ? t : null;

    public SubathonSettings Settings(string id) => Copy(Need(id).Subathon ?? new());

    public IReadOnlyList<SubathonEntry> Recent(string id) { lock (_gate) return R(id).Recent.ToList(); }
    public TimeSpan TotalAdded(string id) { lock (_gate) return R(id).TotalAdded; }

    /// <summary>Saves one subathon's rules. Its starting length changes only while it is not running.</summary>
    public void Save(string id, SubathonSettings settings)
    {
        var copy = Copy(settings);
        var idle = _timers.Get(id)?.State is not (TimerState.Running or TimerState.Paused);
        _timers.Update(id, d =>
        {
            if (d.Mode != TimerMode.Subathon) throw new InvalidOperationException($"{d.Name} is not a subathon.");
            d.Subathon = copy;
            if (idle) d.DurationSeconds = Math.Max(copy.StartSeconds, 60);
        });
        Raise();
    }

    public bool HappyHour(string id, out TimeSpan left)
    {
        var until = Settings(id).HappyUntil;
        var now = _timers.Time.GetUtcNow();
        left = until is { } u && u > now ? u - now : TimeSpan.Zero;
        return left > TimeSpan.Zero;
    }

    /// <summary>Starts happy hour on one subathon for this many minutes (0 ends it).</summary>
    public void SetHappyHour(string id, int minutes)
    {
        var s = Settings(id);
        s.HappyUntil = minutes > 0 ? _timers.Time.GetUtcNow().AddMinutes(minutes) : null;
        Save(id, s);
        Log(id, minutes > 0 ? $"Happy hour for {minutes} min: time added x{KitSteps.Number(s.HappyMultiplier)}" : "Happy hour ended", TimeSpan.Zero, false);
        lock (_gate) R(id).WasHappy = minutes > 0;
        Publish(id, minutes > 0 ? HappyStartedType : HappyEndedType, new() { ["happyMinutes"] = minutes, ["happyMultiplier"] = KitSteps.Number(s.HappyMultiplier) });
    }

    /// <summary>Ends a subathon now: the time left goes to zero and Subathon ended fires.</summary>
    public TimerSnapshot End(string id)
    {
        var t = Need(id);
        if (_timers.Get(id)!.State is not (TimerState.Running or TimerState.Paused)) throw new InvalidOperationException($"{t.Name} is not running.");
        return _timers.SetRemaining(id, TimeSpan.Zero, start: false);
    }

    /// <summary>
    /// Adds (or takes) time from a recipe or by hand, with the cap. With happy, happy hour multiplies
    /// what is added. Returns how much really changed, which the cap can make less.
    /// </summary>
    public (TimerSnapshot Timer, TimeSpan Real) Add(string id, TimeSpan delta, string reason, bool happy = false)
    {
        var def = Need(id);
        var t = _timers.Get(id)!;
        if (t.State is not (TimerState.Running or TimerState.Paused)) throw new InvalidOperationException($"Start {def.Name} first. It is not running.");
        var s = def.Subathon ?? new();
        if (happy && delta > TimeSpan.Zero && HappyHour(id, out _))
            delta = TimeSpan.FromSeconds((double)Math.Round((decimal)delta.TotalSeconds * s.HappyMultiplier));
        var before = t.Remaining ?? TimeSpan.Zero;
        var snap = _timers.AddTime(id, delta, Cap(s), start: false);
        var real = (snap.Remaining ?? TimeSpan.Zero) - before;
        Log(id, reason, real, false);
        Added(id, real, reason);
        return (snap, real);
    }

    /// <summary>The rule names Set subathon rule takes.</summary>
    public static readonly IReadOnlyList<string> RuleNames = new[] { "tier1", "tier2", "tier3", "prime", "bits", "follow", "raid", "cap", "start" };

    /// <summary>Changes one rule, in seconds: tier1, tier2, tier3, prime, bits (per 100), follow, raid (per viewer), cap, start.</summary>
    public void SetRule(string id, string rule, int seconds)
    {
        if (seconds < 0) throw new ArgumentException("A rule's time can't be less than zero.");
        var s = Settings(id);
        switch (rule.Trim().ToLowerInvariant())
        {
            case "tier1": s.Tier1 = seconds; break;
            case "tier2": s.Tier2 = seconds; break;
            case "tier3": s.Tier3 = seconds; break;
            case "prime": s.Prime = seconds; break;
            case "bits": s.Per100Bits = seconds; break;
            case "follow": s.Follow = seconds; break;
            case "raid": s.RaidPerViewer = seconds; break;
            case "cap": s.CapSeconds = seconds; break;
            case "start": s.StartSeconds = Math.Max(seconds, 60); break;
            default: throw new ArgumentException($"There is no subathon rule called \"{rule}\". Use one of: {string.Join(", ", RuleNames)}.");
        }
        Save(id, s);
    }

    /// <summary>One subathon as recipe variables: %subathonDisplay%, %subathonLeft% and the rest.</summary>
    public Dictionary<string, object?> Vars(string id)
    {
        var t = _timers.Get(id);
        var s = Settings(id);
        var happy = HappyHour(id, out var happyLeft);
        return new()
        {
            [IdKey] = id,
            ["subathonName"] = t?.Name ?? id,
            ["subathonState"] = (t?.State ?? TimerState.Stopped).ToString().ToLowerInvariant(),
            ["subathonRunning"] = t?.State == TimerState.Running,
            ["subathonDisplay"] = t is { State: not TimerState.Stopped } ? t.Display : TimerSnapshot.Format(TimeSpan.FromSeconds(s.StartSeconds)),
            ["subathonLeft"] = (long)Math.Ceiling((t?.Remaining ?? TimeSpan.Zero).TotalSeconds),
            ["subathonElapsed"] = (long)(t?.Elapsed ?? TimeSpan.Zero).TotalSeconds,
            ["subathonElapsedDisplay"] = TimerSnapshot.Format(t?.Elapsed ?? TimeSpan.Zero),
            ["subathonEndsAt"] = t?.EndsAt?.ToString("o", CultureInfo.InvariantCulture) ?? "",
            ["subathonTotalAdded"] = TimerSnapshot.Format(TotalAdded(id)),
            ["subathonHappyHour"] = happy,
            ["subathonHappyLeft"] = (long)happyLeft.TotalSeconds,
        };
    }

    /// <summary>Makes a subathon timer with the usual rules, ready to start.</summary>
    public TimerSnapshot Create(string name, SubathonSettings? settings = null, string? group = null, string? folder = null)
    {
        var s = Copy(settings ?? new());
        var snap = _timers.Upsert(new TimerDefinition { Name = name, Mode = TimerMode.Subathon, DurationSeconds = Math.Max(s.StartSeconds, 60), Subathon = s, Group = group, Folder = folder });
        Raise();
        return snap;
    }

    /// <summary>Starts a subathon at its starting length. One that is paused resumes; one that is running keeps going.</summary>
    public TimerSnapshot Start(string id)
    {
        var def = Need(id);
        var timer = _timers.Get(id)!;
        if (timer.State == TimerState.Paused) return _timers.Start(id);
        if (timer.State == TimerState.Running) return timer;
        var start = Math.Max((def.Subathon ?? new()).StartSeconds, 60);
        if (def.DurationSeconds != start) _timers.Update(id, d => d.DurationSeconds = start);
        if (timer.State is TimerState.Finished || timer.Remaining != TimeSpan.FromSeconds(start)) _timers.Reset(id);
        lock (_gate) { var run = R(id); run.Recent.Clear(); run.TotalAdded = TimeSpan.Zero; }
        var started = _timers.Start(id);
        Log(id, $"{def.Name} started at {started.Display}", TimeSpan.Zero, false);
        return started;
    }

    public TimerSnapshot Pause(string id) { Need(id); return _timers.Pause(id); }
    public TimerSnapshot Resume(string id) { Need(id); return _timers.Start(id); }

    /// <summary>Adds (or with a minus, takes) time by hand. Not changed by happy hour; the cap applies.</summary>
    public TimerSnapshot AddByHand(string id, TimeSpan delta) =>
        Add(id, delta, $"{(delta >= TimeSpan.Zero ? "Added" : "Took away")} by hand").Timer;

    // ------------------------------------------------------------------ events for triggers

    void OnTimerChanged(TimerSnapshot snap)
    {
        if (snap.Mode != TimerMode.Subathon) return;
        TimerState was;
        lock (_gate) { var run = R(snap.Id); was = run.LastState; run.LastState = snap.State; }
        if (was == snap.State) return;
        switch (snap.State)
        {
            case TimerState.Running when was is TimerState.Stopped or TimerState.Finished:
                lock (_gate) { var run = R(snap.Id); run.LastLeft = snap.Remaining; run.LastElapsed = TimeSpan.Zero; }
                Publish(snap.Id, StartedType);
                break;
            case TimerState.Running: Publish(snap.Id, ResumedType); break;
            case TimerState.Paused: Publish(snap.Id, PausedType); break;
            case TimerState.Finished:
                _activity.Info("subathon", $"{snap.Name} ended after {TimerSnapshot.Format(snap.Elapsed)}, with {TimerSnapshot.Format(TotalAdded(snap.Id))} added.");
                Publish(snap.Id, EndedType);
                break;
        }
    }

    void OnTick()
    {
        List<(string Type, int Seconds)>? marks = null;
        foreach (var t in Subathons)
        {
            var happy = HappyHour(t.Id, out _);
            bool happyEnded;
            lock (_gate) { var run = R(t.Id); happyEnded = run.WasHappy && !happy; run.WasHappy = happy; }
            if (happyEnded)
            {
                Log(t.Id, "Happy hour ended", TimeSpan.Zero, false);
                Publish(t.Id, HappyEndedType);
            }

            if (t.State is not (TimerState.Running or TimerState.Paused) || t.Remaining is not { } left) continue;
            TimeSpan? lastLeft;
            TimeSpan lastElapsed;
            lock (_gate) { var run = R(t.Id); lastLeft = run.LastLeft; lastElapsed = run.LastElapsed; run.LastLeft = left; run.LastElapsed = t.Elapsed; }
            if (Marks is null) continue;
            if (marks is null)
            {
                try { marks = Marks().Distinct().ToList(); }
                catch (Exception ex) { _activity.Error("subathon", $"Could not read the subathon marks from your recipes: {ex.Message}"); return; }
            }
            foreach (var (type, seconds) in marks)
            {
                var mark = TimeSpan.FromSeconds(seconds);
                // Time left: passed on the way down, and not the end itself (that is Subathon ended).
                var passed = type == TimeLeftType ? lastLeft is { } before && before > mark && left <= mark && left > TimeSpan.Zero
                    : type == RunningForType && lastElapsed < mark && t.Elapsed >= mark;
                if (!passed) continue;
                var text = TimerSnapshot.Format(mark);
                _activity.Info("subathon", type == TimeLeftType ? $"{t.Name}: {text} left" : $"{t.Name}: running for {text}");
                Publish(t.Id, type, new() { [MarkKey] = seconds, ["subathonMark"] = text });
            }
        }
    }

    void Added(string id, TimeSpan real, string reason) =>
        Publish(id, TimeAddedType, new() { ["subathonAdded"] = (long)real.TotalSeconds, ["subathonAddedDisplay"] = (real < TimeSpan.Zero ? "-" : "+") + TimerSnapshot.Format(real.Duration()), ["subathonReason"] = reason });

    void Publish(string id, string type, Dictionary<string, object?>? extra = null)
    {
        var data = Vars(id);
        if (extra is not null) foreach (var (k, v) in extra) data[k] = v;
        var ev = new ShowEvent { Source = Source, Type = type, Data = data };
        // Fire and forget, like timer events: a slow recipe must not stall the clock.
        _ = Task.Run(() => _bus.PublishAsync(ev));
    }

    TimerDefinition Need(string id) =>
        _timers.Definition(id) is { Mode: TimerMode.Subathon } d ? d
        : throw new InvalidOperationException(_timers.Get(id) is { } other ? $"{other.Name} is a {other.Mode.Title().ToLowerInvariant()}, not a subathon." : $"There is no subathon with the id {id}. It may have been deleted.");

    Run R(string id)
    {
        if (!_runs.TryGetValue(id, out var run))
        {
            run = new Run();
            _runs[id] = run;
            var until = _timers.Definition(id)?.Subathon?.HappyUntil;
            run.WasHappy = until is { } u && u > _timers.Time.GetUtcNow();
        }
        return run;
    }

    static TimeSpan? Cap(SubathonSettings s) => s.CapSeconds > 0 ? TimeSpan.FromSeconds(s.CapSeconds) : null;

    /// <summary>What an event adds to a subathon with these rules, before happy hour, and how to describe it. Zero when it adds nothing.</summary>
    public static (TimeSpan Time, string Text) ValueOf(ShowEvent ev, SubathonSettings s)
    {
        var who = ev.Actor?.DisplayName ?? "Someone";
        string Tier() => (ev.Data.GetValueOrDefault("tier")?.ToString() ?? "1").ToLowerInvariant();
        int TierSeconds(string tier) => tier switch { "2" => s.Tier2, "3" => s.Tier3, "prime" => s.Prime, _ => s.Tier1 };
        string TierName(string tier) => tier == "prime" ? "Prime" : $"Tier {tier}";
        if (ev.Source != "twitch") return (TimeSpan.Zero, "");
        switch (ev.Type)
        {
            case EventTypes.Subscription:
                return (TimeSpan.FromSeconds(TierSeconds(Tier())), $"{who} subscribed ({TierName(Tier())})");
            case EventTypes.Resubscription when s.Resubs:
                return (TimeSpan.FromSeconds(TierSeconds(Tier())), $"{who} resubscribed ({TierName(Tier())})");
            case EventTypes.GiftSubscription when s.GiftSubs:
                var to = ev.Data.GetValueOrDefault("recipient")?.ToString();
                return (TimeSpan.FromSeconds(TierSeconds(Tier())), $"{who} gifted a sub{(string.IsNullOrEmpty(to) ? "" : " to " + to)} ({TierName(Tier())})");
            case "chat.cheer" when s.Per100Bits > 0:
                var bits = Number(ev.Data.GetValueOrDefault("bits"));
                return (TimeSpan.FromSeconds((double)Math.Round(bits / 100m * s.Per100Bits)), $"{who} cheered {bits} bits");
            case "channel.follow" when s.Follow > 0:
                return (TimeSpan.FromSeconds(s.Follow), $"{who} followed");
            case EventTypes.Raid when s.RaidPerViewer > 0:
                var viewers = Number(ev.Data.GetValueOrDefault("viewers"));
                return (TimeSpan.FromSeconds(viewers * s.RaidPerViewer), $"{who} raided with {viewers} viewers");
        }
        return (TimeSpan.Zero, "");
    }

    static long Number(object? v) => v switch
    {
        int i => i, long l => l, decimal d => (long)d, double d => (long)d,
        _ => long.TryParse(v?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0,
    };

    void Handle(ShowEvent ev)
    {
        if (ev.Source == "twitch" && ev.Type.StartsWith("hype-train.", StringComparison.Ordinal)) { HandleHype(ev); return; }
        if (ev.Source != "twitch") return;
        // Every running or paused subathon gets time by its own rules.
        foreach (var timer in Subathons.Where(t => t.State is TimerState.Running or TimerState.Paused))
        {
            var s = Settings(timer.Id);
            var (time, text) = ValueOf(ev, s);
            if (time <= TimeSpan.Zero) continue;
            var happy = HappyHour(timer.Id, out _);
            var added = happy ? TimeSpan.FromSeconds((double)Math.Round((decimal)time.TotalSeconds * s.HappyMultiplier)) : time;
            var line = $"{timer.Name}: {text}: +{TimerSnapshot.Format(added)}{(happy ? $" (happy hour x{KitSteps.Number(s.HappyMultiplier)})" : "")}";
            if (ev.Simulated)
            {
                _activity.Info("subathon", $"[simulated] {line}. The timer did not change.", simulated: true);
                Log(timer.Id, text, added, true);
                continue;
            }
            var before = timer.Remaining ?? TimeSpan.Zero;
            var after = _timers.AddTime(timer.Id, added, Cap(s), start: false).Remaining ?? TimeSpan.Zero;
            var real = after - before;
            _activity.Info("subathon", real < added ? $"{line}, but the cap allows only +{TimerSnapshot.Format(real)}." : line + ".");
            Log(timer.Id, text, real, false);
            Added(timer.Id, real, text);
        }
    }

    void HandleHype(ShowEvent ev)
    {
        int Int(string key) => (int)Number(ev.Data.GetValueOrDefault(key));
        var ended = ev.Type == "hype-train.end";
        DateTimeOffset? expires = DateTimeOffset.TryParse(ev.Data.GetValueOrDefault("expiresAt")?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var e) ? e : null;
        var state = new HypeTrainState(!ended, Int("level"), Int("percent"), Int("total"), ended ? null : expires);
        if (ev.Simulated)
        {
            _activity.Info("hype", $"[simulated] Hype train level {state.Level}, {state.Percent}%{(expires is { } x && !ended ? $", ends {x.ToLocalTime():t}" : "")}. The hype train timers did not change.", simulated: true);
            return;
        }
        lock (_gate) _hype = state;
        _overlay?.Send("hype-train", new { active = state.Active, level = state.Level, percent = state.Percent, total = state.Total, expiresAt = state.ExpiresAt?.ToUnixTimeMilliseconds() });
        var following = HypeTimers.Where(t => _timers.Definition(t.Id)?.FollowTwitch == true).ToList();
        if (!ended && expires is null && following.Count > 0)
            _activity.Warn("hype", "Twitch sent a hype train update without an end time, so the hype train timers were left as they were.");
        // Each timer is only moved, never made again: a new level overrides the same timer.
        foreach (var t in following)
        {
            if (ended)
            {
                if (t.State is TimerState.Running or TimerState.Paused) _timers.SetRemaining(t.Id, TimeSpan.Zero);
            }
            else if (expires is { } at) _timers.EndAt(t.Id, at, start: true);
        }
        Raise();
    }

    void Log(string id, string text, TimeSpan added, bool simulated)
    {
        lock (_gate)
        {
            var run = R(id);
            run.Recent.AddFirst(new SubathonEntry(_timers.Time.GetUtcNow(), text, added, simulated));
            while (run.Recent.Count > Kept) run.Recent.RemoveLast();
            if (!simulated) run.TotalAdded += added;
        }
        Raise();
    }

    void Raise()
    {
        try { Changed?.Invoke(); } catch { }
    }

    /// <summary>
    /// Before subathons were timers, there was one subathon ("subathon") with its rules in
    /// Services/subathon.json, and one hype train timer ("hype-train"). Both become timers of their
    /// own type, with the same ids, so links and text files keep working. The old file is renamed to
    /// subathon.json.old, not deleted.
    /// </summary>
    void MoveOldSubathon(string path)
    {
        var hadFile = File.Exists(path);
        SubathonSettings? old = null;
        if (hadFile)
        {
            try { old = AtomicFile.ReadJson<SubathonSettings>(path); }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
            {
                _activity.Error("subathon", $"Could not read Services/subathon.json, so your subathon gets the usual rules: {ex.Message}");
            }
        }
        try
        {
            var sub = _timers.Get(TimerId);
            if (sub is { Mode: TimerMode.Countdown } || (sub is null && hadFile))
            {
                var s = Copy(old ?? new());
                if (sub is null) _timers.Upsert(new TimerDefinition { Id = TimerId, Name = "Subathon", Mode = TimerMode.Subathon, DurationSeconds = Math.Max(s.StartSeconds, 60), Subathon = s });
                else _timers.Update(TimerId, d => { d.Mode = TimerMode.Subathon; d.Subathon = s; d.DurationSeconds = Math.Max(s.StartSeconds, 60); d.Repeat = false; });
                _activity.Info("subathon", "Your subathon is now a Subathon timer on Triggers > Timers, with its rules. Make more with New timer > Subathon.");
            }
            if (_timers.Get(HypeTimerId) is { Mode: TimerMode.Countdown })
            {
                var follow = old?.FollowHypeTrain ?? true;
                _timers.Update(HypeTimerId, d => { d.Mode = TimerMode.HypeTrain; d.FollowTwitch = follow; d.Repeat = false; });
            }
            if (hadFile)
            {
                var moved = path + ".old";
                if (File.Exists(moved)) File.Delete(moved);
                File.Move(path, moved);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            _activity.Error("subathon", $"Could not move your subathon onto Triggers > Timers: {ex.Message}");
        }
    }

    static SubathonSettings Copy(SubathonSettings s) => new()
    {
        StartSeconds = s.StartSeconds, Tier1 = s.Tier1, Tier2 = s.Tier2, Tier3 = s.Tier3, Prime = s.Prime, Resubs = s.Resubs, GiftSubs = s.GiftSubs,
        Per100Bits = s.Per100Bits, Follow = s.Follow, RaidPerViewer = s.RaidPerViewer, CapSeconds = s.CapSeconds,
        HappyMultiplier = s.HappyMultiplier, HappyUntil = s.HappyUntil, FollowHypeTrain = s.FollowHypeTrain,
    };

    public void Dispose()
    {
        _subscription.Dispose();
        _timers.TimerChanged -= OnTimerChanged;
        _timers.Ticked -= OnTick;
    }

    /// <summary>The marks in these recipes' enabled Subathon time triggers.</summary>
    public static IEnumerable<(string Type, int Seconds)> MarksIn(IEnumerable<Recipes.Recipe> recipes) =>
        recipes.Where(r => r.Enabled).SelectMany(r => r.Triggers)
            .Where(t => t.Enabled && t.Kind == Recipes.TriggerKind.Event && t.Type is TimeLeftType or RunningForType)
            .Select(t => (Type: t.Type!, Seconds: TimerSnapshot.ParseDuration(t.At ?? "") ?? 0))
            .Where(m => m.Seconds > 0);
}
