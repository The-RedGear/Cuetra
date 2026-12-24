using System.Globalization;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Timers;

/// <summary>What adds time to the subathon, saved in Services/subathon.json. Seconds; 0 turns a row off.</summary>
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
    /// <summary>Keep the Hype train timer in step with Twitch's hype train.</summary>
    public bool FollowHypeTrain { get; set; } = true;
}

/// <summary>One line of the subathon's recent list.</summary>
public sealed record SubathonEntry(DateTimeOffset At, string Text, TimeSpan Added, bool Simulated);

/// <summary>The hype train as Twitch last described it.</summary>
public sealed record HypeTrainState(bool Active, int Level, int Percent, int Total, DateTimeOffset? ExpiresAt);

/// <summary>
/// A subathon: one countdown ("subathon") that subs, gifts, bits, follows and raids add time to, by
/// the rules in its settings, with a cap and a happy hour multiplier. And the hype train follower:
/// one countdown ("hype-train") whose end is moved to Twitch's expiresAt on every start, update and
/// level up. Twitch moves that time at each new level, so the same timer is overridden, never a new one.
/// Simulated events only say what they would have done.
/// </summary>
public sealed class Subathon : IDisposable
{
    public const string TimerId = "subathon";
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
    const int Kept = 50;

    readonly TimerService _timers;
    readonly EventBus _bus;
    readonly ActivityLog _activity;
    readonly AlertOverlay? _overlay;
    readonly string _path;
    readonly IDisposable _subscription;
    readonly object _gate = new();
    readonly LinkedList<SubathonEntry> _recent = new();
    SubathonSettings _settings;
    HypeTrainState _hype = new(false, 0, 0, 0, null);
    // What the clock watcher saw last, to notice a state change or a mark being passed.
    TimerState _lastState = TimerState.Stopped;
    TimeSpan? _lastLeft;
    TimeSpan _lastElapsed;
    bool _wasHappy;

    public Subathon(string servicesDirectory, TimerService timers, EventBus bus, ActivityLog activity, AlertOverlay? overlay = null)
    {
        _timers = timers;
        _bus = bus;
        _activity = activity;
        _overlay = overlay;
        _path = Path.Combine(servicesDirectory, "subathon.json");
        _settings = Read();
        _subscription = bus.Subscribe("subathon", (ev, _) => { Handle(ev); return Task.CompletedTask; });
        _lastState = _timers.Get(TimerId)?.State ?? TimerState.Stopped;
        _wasHappy = HappyHour(out _);
        _timers.TimerChanged += OnTimerChanged;
        _timers.Ticked += OnTick;
    }

    /// <summary>
    /// The marks recipes wait for: (trigger type, seconds), like (subathon.time-left, 3600). Set by the
    /// host from the loaded recipes, so only marks someone uses are watched.
    /// </summary>
    public Func<IEnumerable<(string Type, int Seconds)>>? Marks { get; set; }

    public event Action? Changed;

    public SubathonSettings Settings { get { lock (_gate) return Copy(_settings); } }
    public IReadOnlyList<SubathonEntry> Recent { get { lock (_gate) return _recent.ToList(); } }
    public HypeTrainState Hype { get { lock (_gate) return _hype; } }
    public TimeSpan TotalAdded { get { lock (_gate) return _totalAdded; } }
    TimeSpan _totalAdded;

    public TimerSnapshot? Timer => _timers.Get(TimerId);
    public TimerSnapshot? HypeTimer => _timers.Get(HypeTimerId);

    public void Save(SubathonSettings settings)
    {
        lock (_gate)
        {
            _settings = Copy(settings);
            AtomicFile.WriteJson(_path, _settings);
        }
        Raise();
    }

    public bool HappyHour(out TimeSpan left)
    {
        var until = Settings.HappyUntil;
        var now = _timers.Time.GetUtcNow();
        left = until is { } u && u > now ? u - now : TimeSpan.Zero;
        return left > TimeSpan.Zero;
    }

    /// <summary>Starts happy hour for this many minutes (0 ends it).</summary>
    public void SetHappyHour(int minutes)
    {
        var s = Settings;
        s.HappyUntil = minutes > 0 ? _timers.Time.GetUtcNow().AddMinutes(minutes) : null;
        Save(s);
        Log(minutes > 0 ? $"Happy hour for {minutes} min: time added x{KitSteps.Number(s.HappyMultiplier)}" : "Happy hour ended", TimeSpan.Zero, false);
        lock (_gate) _wasHappy = minutes > 0;
        Publish(minutes > 0 ? HappyStartedType : HappyEndedType, new() { ["happyMinutes"] = minutes, ["happyMultiplier"] = KitSteps.Number(s.HappyMultiplier) });
    }

    /// <summary>Ends the subathon now: the time left goes to zero and Subathon ended fires.</summary>
    public TimerSnapshot End()
    {
        Need();
        var t = _timers.Get(TimerId)!;
        if (t.State is not (TimerState.Running or TimerState.Paused)) throw new InvalidOperationException("The subathon is not running.");
        return _timers.SetRemaining(TimerId, TimeSpan.Zero, start: false);
    }

    /// <summary>
    /// Adds (or takes) time from a recipe or by hand, with the cap. With happy, happy hour multiplies
    /// what is added. Returns how much really changed, which the cap can make less.
    /// </summary>
    public (TimerSnapshot Timer, TimeSpan Real) Add(TimeSpan delta, string reason, bool happy = false)
    {
        Need();
        var t = _timers.Get(TimerId)!;
        if (t.State is not (TimerState.Running or TimerState.Paused)) throw new InvalidOperationException("Start the subathon first. It is not running.");
        if (happy && delta > TimeSpan.Zero && HappyHour(out _))
            delta = TimeSpan.FromSeconds((double)Math.Round((decimal)delta.TotalSeconds * Settings.HappyMultiplier));
        var before = t.Remaining ?? TimeSpan.Zero;
        var snap = _timers.AddTime(TimerId, delta, Cap(), start: false);
        var real = (snap.Remaining ?? TimeSpan.Zero) - before;
        Log(reason, real, false);
        Added(real, reason);
        return (snap, real);
    }

    /// <summary>The rule names Set subathon rule takes.</summary>
    public static readonly IReadOnlyList<string> RuleNames = new[] { "tier1", "tier2", "tier3", "prime", "bits", "follow", "raid", "cap", "start" };

    /// <summary>Changes one rule, in seconds: tier1, tier2, tier3, prime, bits (per 100), follow, raid (per viewer), cap, start.</summary>
    public void SetRule(string rule, int seconds)
    {
        if (seconds < 0) throw new ArgumentException("A rule's time can't be less than zero.");
        var s = Settings;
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
        Save(s);
    }

    /// <summary>The subathon as recipe variables: %subathonDisplay%, %subathonLeft% and the rest.</summary>
    public Dictionary<string, object?> Vars()
    {
        var t = _timers.Get(TimerId);
        var happy = HappyHour(out var happyLeft);
        return new()
        {
            ["subathonState"] = (t?.State ?? TimerState.Stopped).ToString().ToLowerInvariant(),
            ["subathonRunning"] = t?.State == TimerState.Running,
            ["subathonDisplay"] = t is { State: not TimerState.Stopped } ? t.Display : TimerSnapshot.Format(TimeSpan.FromSeconds(Settings.StartSeconds)),
            ["subathonLeft"] = (long)Math.Ceiling((t?.Remaining ?? TimeSpan.Zero).TotalSeconds),
            ["subathonElapsed"] = (long)(t?.Elapsed ?? TimeSpan.Zero).TotalSeconds,
            ["subathonElapsedDisplay"] = TimerSnapshot.Format(t?.Elapsed ?? TimeSpan.Zero),
            ["subathonEndsAt"] = t?.EndsAt?.ToString("o", CultureInfo.InvariantCulture) ?? "",
            ["subathonTotalAdded"] = TimerSnapshot.Format(TotalAdded),
            ["subathonHappyHour"] = happy,
            ["subathonHappyLeft"] = (long)happyLeft.TotalSeconds,
        };
    }

    // ------------------------------------------------------------------ events for triggers

    void OnTimerChanged(TimerSnapshot snap)
    {
        if (!string.Equals(snap.Id, TimerId, StringComparison.OrdinalIgnoreCase)) return;
        TimerState was;
        lock (_gate) { was = _lastState; _lastState = snap.State; }
        if (was == snap.State) return;
        switch (snap.State)
        {
            case TimerState.Running when was is TimerState.Stopped or TimerState.Finished:
                lock (_gate) { _lastLeft = snap.Remaining; _lastElapsed = TimeSpan.Zero; }
                Publish(StartedType);
                break;
            case TimerState.Running: Publish(ResumedType); break;
            case TimerState.Paused: Publish(PausedType); break;
            case TimerState.Finished:
                _activity.Info("subathon", $"The subathon ended after {TimerSnapshot.Format(snap.Elapsed)}, with {TimerSnapshot.Format(TotalAdded)} added.");
                Publish(EndedType);
                break;
        }
    }

    void OnTick()
    {
        var happy = HappyHour(out _);
        bool happyEnded;
        lock (_gate) { happyEnded = _wasHappy && !happy; _wasHappy = happy; }
        if (happyEnded)
        {
            Log("Happy hour ended", TimeSpan.Zero, false);
            Publish(HappyEndedType);
        }

        var t = _timers.Get(TimerId);
        if (t is null || t.State is not (TimerState.Running or TimerState.Paused) || t.Remaining is not { } left) return;
        TimeSpan? lastLeft;
        TimeSpan lastElapsed;
        lock (_gate) { lastLeft = _lastLeft; lastElapsed = _lastElapsed; _lastLeft = left; _lastElapsed = t.Elapsed; }
        if (Marks is null) return;
        IEnumerable<(string Type, int Seconds)> marks;
        try { marks = Marks().Distinct().ToList(); }
        catch (Exception ex) { _activity.Error("subathon", $"Could not read the subathon marks from your recipes: {ex.Message}"); return; }
        foreach (var (type, seconds) in marks)
        {
            var mark = TimeSpan.FromSeconds(seconds);
            // Time left: passed on the way down, and not the end itself (that is Subathon ended).
            var passed = type == TimeLeftType ? lastLeft is { } before && before > mark && left <= mark && left > TimeSpan.Zero
                : type == RunningForType && lastElapsed < mark && t.Elapsed >= mark;
            if (!passed) continue;
            var text = TimerSnapshot.Format(mark);
            _activity.Info("subathon", type == TimeLeftType ? $"Subathon: {text} left" : $"Subathon: running for {text}");
            Publish(type, new() { [MarkKey] = seconds, ["subathonMark"] = text });
        }
    }

    void Added(TimeSpan real, string reason) =>
        Publish(TimeAddedType, new() { ["subathonAdded"] = (long)real.TotalSeconds, ["subathonAddedDisplay"] = (real < TimeSpan.Zero ? "-" : "+") + TimerSnapshot.Format(real.Duration()), ["subathonReason"] = reason });

    void Publish(string type, Dictionary<string, object?>? extra = null)
    {
        var data = Vars();
        if (extra is not null) foreach (var (k, v) in extra) data[k] = v;
        var ev = new ShowEvent { Source = Source, Type = type, Data = data };
        // Fire and forget, like timer events: a slow recipe must not stall the clock.
        _ = Task.Run(() => _bus.PublishAsync(ev));
    }


    /// <summary>Makes the subathon countdown at the start length and starts it. One that is running is kept.</summary>
    public TimerSnapshot Start()
    {
        var s = Settings;
        var (timer, created) = _timers.Ensure(TimerId, "Subathon", TimerMode.Countdown, Math.Max(s.StartSeconds, 60));
        if (!created && timer.State is TimerState.Stopped or TimerState.Finished && timer.DurationSeconds != s.StartSeconds)
            _timers.Upsert(new TimerDefinition { Id = TimerId, Name = timer.Name, Mode = TimerMode.Countdown, DurationSeconds = Math.Max(s.StartSeconds, 60), Group = timer.Group, Icon = timer.Icon, Color = timer.Color });
        if (timer.State is TimerState.Finished) _timers.Reset(TimerId);
        var started = _timers.Start(TimerId);
        lock (_gate) if (timer.State is TimerState.Stopped or TimerState.Finished) { _recent.Clear(); _totalAdded = TimeSpan.Zero; }
        Log($"Subathon started at {started.Display}", TimeSpan.Zero, false);
        return started;
    }

    public TimerSnapshot Pause() => _timers.Pause(TimerId);
    public TimerSnapshot Resume() => _timers.Start(TimerId);

    /// <summary>Adds (or with a minus, takes) time by hand. Not changed by happy hour; the cap applies.</summary>
    public TimerSnapshot AddByHand(TimeSpan delta) =>
        Add(delta, $"{(delta >= TimeSpan.Zero ? "Added" : "Took away")} by hand").Timer;

    void Need()
    {
        if (_timers.Get(TimerId) is null) throw new InvalidOperationException("Start the subathon first.");
    }

    TimeSpan? Cap() => Settings.CapSeconds > 0 ? TimeSpan.FromSeconds(Settings.CapSeconds) : null;

    /// <summary>What an event adds before happy hour, and how to describe it. Zero when it adds nothing.</summary>
    public (TimeSpan Time, string Text) ValueOf(ShowEvent ev)
    {
        var s = Settings;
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
        var (time, text) = ValueOf(ev);
        if (time <= TimeSpan.Zero) return;
        var timer = _timers.Get(TimerId);
        if (timer is null || timer.State is not (TimerState.Running or TimerState.Paused)) return;
        var happy = HappyHour(out _);
        var added = happy ? TimeSpan.FromSeconds((double)Math.Round((decimal)time.TotalSeconds * Settings.HappyMultiplier)) : time;
        var line = $"{text}: +{TimerSnapshot.Format(added)}{(happy ? $" (happy hour x{KitSteps.Number(Settings.HappyMultiplier)})" : "")}";
        if (ev.Simulated)
        {
            _activity.Info("subathon", $"[simulated] {line}. The subathon timer did not change.", simulated: true);
            Log(text, added, true);
            return;
        }
        var before = timer.Remaining ?? TimeSpan.Zero;
        var after = _timers.AddTime(TimerId, added, Cap(), start: false).Remaining ?? TimeSpan.Zero;
        var real = after - before;
        _activity.Info("subathon", real < added ? $"{line}, but the cap allows only +{TimerSnapshot.Format(real)}." : line + ".");
        Log(text, real, false);
        Added(real, text);
    }

    void HandleHype(ShowEvent ev)
    {
        int Int(string key) => (int)Number(ev.Data.GetValueOrDefault(key));
        var ended = ev.Type == "hype-train.end";
        DateTimeOffset? expires = DateTimeOffset.TryParse(ev.Data.GetValueOrDefault("expiresAt")?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var e) ? e : null;
        var state = new HypeTrainState(!ended, Int("level"), Int("percent"), Int("total"), ended ? null : expires);
        if (ev.Simulated)
        {
            _activity.Info("hype", $"[simulated] Hype train level {state.Level}, {state.Percent}%{(expires is { } x && !ended ? $", ends {x.ToLocalTime():t}" : "")}. The Hype train timer did not change.", simulated: true);
            return;
        }
        lock (_gate) _hype = state;
        _overlay?.Send("hype-train", new { active = state.Active, level = state.Level, percent = state.Percent, total = state.Total, expiresAt = state.ExpiresAt?.ToUnixTimeMilliseconds() });
        if (Settings.FollowHypeTrain)
        {
            // One timer for every train: made the first time, then only its end moves.
            _timers.Ensure(HypeTimerId, "Hype train", TimerMode.Countdown, 300);
            if (ended)
            {
                var t = _timers.Get(HypeTimerId);
                if (t is { State: TimerState.Running or TimerState.Paused }) _timers.SetRemaining(HypeTimerId, TimeSpan.Zero);
            }
            else if (expires is { } at) _timers.EndAt(HypeTimerId, at, start: true);
            else _activity.Warn("hype", "Twitch sent a hype train update without an end time, so the Hype train timer was left as it was.");
        }
        Raise();
    }

    void Log(string text, TimeSpan added, bool simulated)
    {
        lock (_gate)
        {
            _recent.AddFirst(new SubathonEntry(_timers.Time.GetUtcNow(), text, added, simulated));
            while (_recent.Count > Kept) _recent.RemoveLast();
            if (!simulated) _totalAdded += added;
        }
        Raise();
    }

    void Raise()
    {
        try { Changed?.Invoke(); } catch { }
    }

    SubathonSettings Read()
    {
        try { return AtomicFile.ReadJson<SubathonSettings>(_path) ?? new(); }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            _activity.Error("subathon", $"Could not read Services/subathon.json, so the subathon uses its starting rules: {ex.Message}");
            return new();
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
