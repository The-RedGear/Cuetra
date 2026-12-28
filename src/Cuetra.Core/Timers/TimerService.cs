using System.Globalization;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Timers;

public enum TimerMode
{
    /// <summary>Counts down from a duration and fires timer.finished at zero.</summary>
    Countdown,

    /// <summary>Counts up from zero until stopped. Never finishes on its own.</summary>
    Stopwatch,

    /// <summary>Fires timer.finished at a time of day (local time), on chosen days.</summary>
    Schedule,

    /// <summary>A countdown that subs, bits, follows and raids add time to, by its own rules (TimerDefinition.Subathon).</summary>
    Subathon,

    /// <summary>A countdown that follows Twitch's hype train: every start, update and level up moves its end.</summary>
    HypeTrain,
}

public static class TimerModes
{
    /// <summary>True for every kind of timer that has time left: countdowns, subathons and hype trains.</summary>
    public static bool CountsDown(this TimerMode mode) => mode is TimerMode.Countdown or TimerMode.Subathon or TimerMode.HypeTrain;

    /// <summary>How a person reads the type: Countdown, Stopwatch, Schedule, Subathon, Hype train.</summary>
    public static string Title(this TimerMode mode) => mode == TimerMode.HypeTrain ? "Hype train" : mode.ToString();
}

public enum TimerState { Stopped, Running, Paused, Finished }

/// <summary>A named timer. Stored in UserData/Timers/timers.json.</summary>
public sealed class TimerDefinition
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public TimerMode Mode { get; set; } = TimerMode.Countdown;

    /// <summary>Countdown length in seconds. Ignored for stopwatches and schedules.</summary>
    public int DurationSeconds { get; set; } = 300;

    /// <summary>Countdown starts over by itself when it reaches zero.</summary>
    public bool Repeat { get; set; }

    /// <summary>Schedules: time of day in 24-hour local time, for example "18:00".</summary>
    public string? At { get; set; }

    /// <summary>Schedules: which days it fires. Empty means every day.</summary>
    public List<DayOfWeek> Days { get; set; } = new();

    /// <summary>Schedules: armed. Saved, so a schedule stays on after a restart.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Display only: the group it is listed under. Empty means no group.</summary>
    public string? Group { get; set; }

    /// <summary>Display only: an icon name from RecipeIcons or custom:name. Empty shows the default icon.</summary>
    public string? Icon { get; set; }

    /// <summary>Display only: #RRGGBB for the icon. Empty uses the usual color.</summary>
    public string? Color { get; set; }

    /// <summary>Display only: the folder inside its group. Empty means not in a folder.</summary>
    public string? Folder { get; set; }

    /// <summary>Subathons: what adds time, the cap and happy hour. Made with the defaults when missing.</summary>
    public SubathonSettings? Subathon { get; set; }

    /// <summary>Hype trains: keep this timer in step with Twitch. Off leaves it alone.</summary>
    public bool FollowTwitch { get; set; } = true;
}

public sealed record TimerSnapshot(
    string Id,
    string Name,
    TimerMode Mode,
    TimerState State,
    TimeSpan Elapsed,
    TimeSpan? Remaining,
    int DurationSeconds,
    bool Repeat,
    string? At = null,
    IReadOnlyList<DayOfWeek>? Days = null,
    DateTimeOffset? NextFire = null,
    string? Group = null,
    string? Icon = null,
    string? Color = null,
    DateTimeOffset? EndsAt = null,
    string? Folder = null)
{
    /// <summary>The countdown's length this run, with time added or taken away by recipes or by hand.</summary>
    public TimeSpan? Length => Mode.CountsDown() && Remaining is { } r ? Elapsed + r : null;

    /// <summary>What a person reads: remaining time for countdowns and schedules, elapsed for stopwatches.</summary>
    public string Display => Mode switch
    {
        TimerMode.Stopwatch => Format(Elapsed),
        TimerMode.Schedule => State == TimerState.Running && Remaining is { } r ? Format(r) : "off",
        _ => Format(Remaining ?? TimeSpan.Zero),
    };

    /// <summary>Schedules: "Every day at 6:00 PM" or "Mon, Wed at 9:30 AM".</summary>
    public string When
    {
        get
        {
            if (Mode != TimerMode.Schedule || At is null) return "";
            var time = DateTime.Today.Add(TimeSpan.Parse(At, CultureInfo.InvariantCulture)).ToString("h:mm tt", CultureInfo.InvariantCulture);
            var days = Days is { Count: > 0 and < 7 }
                ? string.Join(", ", Days.OrderBy(d => ((int)d + 6) % 7).Select(d => CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedDayName(d)))
                : "Every day";
            return $"{days} at {time}";
        }
    }

    public static string Format(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        var secs = (long)Math.Ceiling(t.TotalSeconds - 0.0001);
        var d = secs / 86400;
        var h = secs % 86400 / 3600;
        var m = secs % 3600 / 60;
        var s = secs % 60;
        if (d > 0) return $"{d}d {h}:{m:00}:{s:00}";
        return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m}:{s:00}";
    }

    /// <summary>Parses "90", "1:30", "1:00:00", "5m", "2h", "45s". Returns seconds, or null.</summary>
    public static int? ParseDuration(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim().ToLowerInvariant();
        // 90s, 10m, 2h, and together like 1h30m or 1h 30m 15s.
        var units = System.Text.RegularExpressions.Regex.Match(t, @"^(?:(\d+)\s*h)?\s*(?:(\d+)\s*m)?\s*(?:(\d+)\s*s)?$");
        if (units.Success && t.Length > 0 && char.IsLetter(t[^1]))
        {
            long total = 0;
            for (var g = 1; g <= 3; g++)
                if (units.Groups[g].Success) total += long.Parse(units.Groups[g].Value) * (g == 1 ? 3600 : g == 2 ? 60 : 1);
            return total <= int.MaxValue ? (int)total : null;
        }
        var parts = t.Split(':');
        if (parts.Length is < 1 or > 3 || parts.Any(p => !int.TryParse(p, out var n) || n < 0)) return null;
        return parts.Select(int.Parse).Aggregate(0, (acc, n) => acc * 60 + n);
    }

    /// <summary>Parses "18:00", "6pm", "6:30 pm", "06:30". Returns "HH:mm", or null.</summary>
    public static string? ParseTimeOfDay(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim().ToLowerInvariant().Replace(" ", "").Replace(".", "");
        var pm = t.EndsWith("pm");
        var am = t.EndsWith("am");
        if (pm || am) t = t[..^2];
        var parts = t.Split(':');
        if (parts.Length is < 1 or > 2 || !int.TryParse(parts[0], out var h)) return null;
        var m = 0;
        if (parts.Length == 2 && (!int.TryParse(parts[1], out m) || m is < 0 or > 59 || parts[1].Length != 2)) return null;
        if (pm || am)
        {
            if (h is < 1 or > 12) return null;
            h = h % 12 + (pm ? 12 : 0);
        }
        if (h is < 0 or > 23) return null;
        return $"{h:00}:{m:00}";
    }
}

/// <summary>
/// Named countdowns, stopwatches and schedules. Recipes control them with timer.start,
/// timer.pause and timer.reset, and react to them with timer triggers. Each start and finish is
/// a ShowEvent (source "cuetra", type "timer.started" / "timer.finished") with timerId and timerName.
/// Running countdowns and stopwatches do not survive a restart; schedules stay armed.
/// A countdown's time left can be changed while it runs (AddTime, SetRemaining, EndAt) without
/// changing its saved length: the change lasts until it finishes or is reset.
/// </summary>
public sealed class TimerService : IAsyncDisposable
{
    public const string Source = "cuetra";
    public const string StartedType = "timer.started";
    public const string FinishedType = "timer.finished";

    readonly object _gate = new();
    readonly Dictionary<string, Live> _timers = new(StringComparer.OrdinalIgnoreCase);
    readonly string _path;
    readonly EventBus _bus;
    readonly ActivityLog _activity;
    readonly TimeProvider _time;
    readonly CancellationTokenSource _cts = new();
    readonly Task? _loop;

    public TimerService(string timersDirectory, EventBus bus, ActivityLog activity, TimeProvider? time = null, bool runTickLoop = true)
    {
        Directory.CreateDirectory(timersDirectory);
        _path = Path.Combine(timersDirectory, "timers.json");
        _bus = bus;
        _activity = activity;
        _time = time ?? TimeProvider.System;
        lock (_gate) Merge(ReadFile() ?? new());
        if (runTickLoop) _loop = Task.Run(LoopAsync);
    }

    /// <summary>Raised when a timer is added, removed, or changes state. Not raised every tick.</summary>
    public event Action? Changed;

    /// <summary>One timer started, paused, reset, finished or had its time changed. Overlays and text files follow this.</summary>
    public event Action<TimerSnapshot>? TimerChanged;

    public TimeProvider Time => _time;

    public IReadOnlyList<TimerSnapshot> All()
    {
        lock (_gate) return _timers.Values.Select(Snap).OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public TimerSnapshot? Get(string id)
    {
        lock (_gate) return _timers.TryGetValue(id, out var t) ? Snap(t) : null;
    }

    /// <summary>Changes only how a timer is listed: its group, icon and color. A running timer keeps running.</summary>
    public void SetLook(string id, string? group, string? icon, string? color)
    {
        lock (_gate)
        {
            if (!_timers.TryGetValue(id, out var t)) throw new ArgumentException($"There is no timer with the id {id}. It may have been deleted.");
            t.Definition.Group = string.IsNullOrWhiteSpace(group) ? null : group.Trim();
            t.Definition.Icon = string.IsNullOrWhiteSpace(icon) ? null : icon;
            t.Definition.Color = string.IsNullOrWhiteSpace(color) ? null : color;
            Save();
        }
        RaiseChanged();
    }

    /// <summary>A copy of a timer's saved settings, or null.</summary>
    public TimerDefinition? Definition(string id)
    {
        lock (_gate) return _timers.TryGetValue(id, out var t) ? Clone(t.Definition) : null;
    }

    /// <summary>
    /// Changes a timer's saved settings in place: its name, folder, subathon rules and the rest. A
    /// running timer keeps running unless its type changes. Throws with a readable message when the
    /// change is not valid, and then nothing is saved.
    /// </summary>
    public TimerSnapshot Update(string id, Action<TimerDefinition> change)
    {
        TimerSnapshot snap;
        lock (_gate)
        {
            var t = Require(id);
            var next = Clone(t.Definition);
            change(next);
            next.Id = t.Definition.Id;
            if (string.IsNullOrWhiteSpace(next.Name)) throw new ArgumentException("Give the timer a name.");
            next.Name = next.Name.Trim();
            next.Folder = string.IsNullOrWhiteSpace(next.Folder) ? null : next.Folder.Trim();
            Validate(next);
            var modeChanged = t.Definition.Mode != next.Mode;
            t.Definition = next;
            if (modeChanged) { t.State = TimerState.Stopped; t.Accumulated = TimeSpan.Zero; t.Bonus = TimeSpan.Zero; }
            Arm(t);
            Save();
            snap = Snap(t);
        }
        RaiseChanged();
        RaiseTimer(snap);
        return snap;
    }

    static TimerDefinition Clone(TimerDefinition d) => JsonSerializer.Deserialize<TimerDefinition>(JsonSerializer.Serialize(d))!;

    public TimerSnapshot Upsert(TimerDefinition def)
    {
        if (string.IsNullOrWhiteSpace(def.Name)) throw new ArgumentException("Give the timer a name.");
        if (string.IsNullOrWhiteSpace(def.Id)) def.Id = MakeId(def.Name);
        Validate(def);
        TimerSnapshot snap;
        lock (_gate)
        {
            if (_timers.TryGetValue(def.Id, out var existing))
            {
                var modeChanged = existing.Definition.Mode != def.Mode;
                existing.Definition = def;
                if (modeChanged) { existing.State = TimerState.Stopped; existing.Accumulated = TimeSpan.Zero; }
                Arm(existing);
            }
            else
            {
                var live = new Live(def);
                Arm(live);
                _timers[def.Id] = live;
            }
            Save();
            snap = Snap(_timers[def.Id]);
        }
        RaiseChanged();
        return snap;
    }

    static void Validate(TimerDefinition def)
    {
        switch (def.Mode)
        {
            case TimerMode.Countdown when def.DurationSeconds <= 0:
                throw new ArgumentException("A countdown needs a length above zero, like 5:00.");
            case TimerMode.Subathon:
                def.Subathon ??= new SubathonSettings { StartSeconds = def.DurationSeconds >= 60 ? def.DurationSeconds : 4 * 3600 };
                if (def.Subathon.StartSeconds < 60) throw new ArgumentException("A subathon starts at one minute or more, like 4:00:00.");
                if (def.DurationSeconds < 60) def.DurationSeconds = def.Subathon.StartSeconds;
                def.Repeat = false;
                break;
            case TimerMode.HypeTrain:
                if (def.DurationSeconds <= 0) def.DurationSeconds = 300;
                def.Repeat = false;
                break;
            case TimerMode.Schedule:
                def.At = TimerSnapshot.ParseTimeOfDay(def.At)
                         ?? throw new ArgumentException($"\"{def.At}\" is not a time of day. Try 18:00, 6pm or 6:30 pm.");
                def.Days = def.Days.Distinct().ToList();
                break;
        }
    }

    public bool Delete(string id)
    {
        bool removed;
        lock (_gate)
        {
            removed = _timers.Remove(id);
            if (removed) Save();
        }
        if (removed) RaiseChanged();
        return removed;
    }

    /// <summary>Starts a countdown or stopwatch (or resumes it), or turns a schedule on.</summary>
    public TimerSnapshot Start(string id)
    {
        Live t;
        bool fresh;
        lock (_gate)
        {
            t = Require(id);
            if (t.Definition.Mode == TimerMode.Schedule)
            {
                t.Definition.Enabled = true;
                Arm(t);
                Save();
                fresh = false;
            }
            else
            {
                if (t.State == TimerState.Running) return Snap(t);
                fresh = t.State is TimerState.Stopped or TimerState.Finished;
                if (fresh) { t.Accumulated = TimeSpan.Zero; if (t.State == TimerState.Finished) t.Bonus = TimeSpan.Zero; } // a time set while stopped is kept
                t.StartedAt = _time.GetUtcNow();
                t.State = TimerState.Running;
            }
        }
        var snap = Get(id)!;
        RaiseTimer(snap);
        _activity.Info("timer", t.Definition.Mode == TimerMode.Schedule
            ? $"{t.Definition.Name} turned on. Next: {Local(snap.NextFire)}"
            : $"{t.Definition.Name} {(fresh ? "started" : "resumed")}");
        if (fresh) Publish(StartedType, t);
        RaiseChanged();
        return snap;
    }

    /// <summary>Pauses a countdown or stopwatch, or turns a schedule off.</summary>
    public TimerSnapshot Pause(string id)
    {
        Live t;
        lock (_gate)
        {
            t = Require(id);
            if (t.Definition.Mode == TimerMode.Schedule)
            {
                t.Definition.Enabled = false;
                t.State = TimerState.Stopped;
                t.NextFire = null;
                Save();
            }
            else
            {
                if (t.State != TimerState.Running) return Snap(t);
                t.Accumulated += _time.GetUtcNow() - t.StartedAt;
                t.State = TimerState.Paused;
            }
        }
        _activity.Info("timer", t.Definition.Mode == TimerMode.Schedule ? $"{t.Definition.Name} turned off" : $"{t.Definition.Name} paused at {Get(id)!.Display}");
        RaiseChanged();
        var paused = Get(id)!;
        RaiseTimer(paused);
        return paused;
    }

    public TimerSnapshot Reset(string id)
    {
        Live t;
        lock (_gate)
        {
            t = Require(id);
            t.Accumulated = TimeSpan.Zero;
            t.Bonus = TimeSpan.Zero;
            if (t.Definition.Mode == TimerMode.Schedule) Arm(t);
            else t.State = TimerState.Stopped;
        }
        _activity.Info("timer", $"{t.Definition.Name} reset");
        RaiseChanged();
        var reset = Get(id)!;
        RaiseTimer(reset);
        return reset;
    }

    /// <summary>
    /// Adds time to a countdown (or takes it away with a minus amount), for this run only. With a cap,
    /// the time left never goes above it. A stopped or finished countdown starts fresh first when
    /// <paramref name="start"/> is true; otherwise the change waits for it like a paused one.
    /// </summary>
    public TimerSnapshot AddTime(string id, TimeSpan delta, TimeSpan? cap = null, bool start = false) =>
        ChangeTime(id, delta, cap, start).Timer;

    /// <summary>
    /// <see cref="AddTime"/>, and how much the time left really changed (the cap or zero can make it less).
    /// Comparing the time left before and after gets this wrong on a running timer, which ticks in between.
    /// </summary>
    public (TimerSnapshot Timer, TimeSpan Changed) ChangeTime(string id, TimeSpan delta, TimeSpan? cap = null, bool start = false) =>
        ChangeLeft(id, start, left => cap is { } c && delta > TimeSpan.Zero && left + delta > c ? (left > c ? left : c) : left + delta,
            delta >= TimeSpan.Zero ? $"+{TimerSnapshot.Format(delta)}" : $"-{TimerSnapshot.Format(-delta)}");

    /// <summary>Sets how long a countdown has left, for this run only.</summary>
    public TimerSnapshot SetRemaining(string id, TimeSpan left, bool start = false) =>
        ChangeLeft(id, start, _ => left, $"set to {TimerSnapshot.Format(left)}").Timer;

    /// <summary>Makes a countdown end at an exact time, like the end of a hype train. A time already past finishes it.</summary>
    public TimerSnapshot EndAt(string id, DateTimeOffset at, bool start = false) =>
        ChangeLeft(id, start, _ => at - _time.GetUtcNow(), $"ends at {Local(at)}").Timer;

    (TimerSnapshot Timer, TimeSpan Changed) ChangeLeft(string id, bool start, Func<TimeSpan, TimeSpan> change, string what)
    {
        Live t;
        TimeSpan changed;
        bool fresh = false;
        lock (_gate)
        {
            t = Require(id);
            if (!t.Definition.Mode.CountsDown())
                throw new InvalidOperationException($"{t.Definition.Name} is a {t.Definition.Mode.Title().ToLowerInvariant()}. Only countdowns, subathons and hype trains have time left to change.");
            var now = _time.GetUtcNow();
            if (t.State is TimerState.Stopped or TimerState.Finished)
            {
                t.Accumulated = TimeSpan.Zero;
                t.Bonus = TimeSpan.Zero;
                if (start)
                {
                    fresh = true;
                    t.StartedAt = now;
                    t.State = TimerState.Running;
                }
                else t.State = TimerState.Stopped;
            }
            var length = TimeSpan.FromSeconds(t.Definition.DurationSeconds);
            var left = length + t.Bonus - Elapsed(t, now);
            if (left < TimeSpan.Zero) left = TimeSpan.Zero;
            var target = change(left);
            if (target < TimeSpan.Zero) target = TimeSpan.Zero;
            changed = target - left;
            t.Bonus = target + Elapsed(t, now) - length;
        }
        var snap = Get(id)!;
        _activity.Info("timer", $"{t.Definition.Name} {what}: {snap.Display} left");
        if (fresh) Publish(StartedType, t);
        RaiseChanged();
        RaiseTimer(snap);
        Tick();
        return (snap, changed);
    }

    /// <summary>Makes a countdown or stopwatch when there is none with this id. An existing one is kept as it is.</summary>
    public (TimerSnapshot Timer, bool Created) Ensure(string id, string name, TimerMode mode, int seconds)
    {
        lock (_gate)
            if (_timers.TryGetValue(id, out var had)) return (Snap(had), false);
        var snap = Upsert(new TimerDefinition { Id = id, Name = name, Mode = mode, DurationSeconds = seconds });
        return (snap, true);
    }

    /// <summary>A timer's id from its id or its name, or null.</summary>
    public string? Find(string idOrName)
    {
        lock (_gate)
        {
            if (_timers.ContainsKey(idOrName)) return _timers[idOrName].Definition.Id;
            return _timers.Values.FirstOrDefault(t => string.Equals(t.Definition.Name, idOrName, StringComparison.OrdinalIgnoreCase))?.Definition.Id;
        }
    }

    /// <summary>The id a new timer called <paramref name="name"/> would get.</summary>
    public static string IdFor(string name)
    {
        var id = new string(name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        while (id.Contains("--")) id = id.Replace("--", "-");
        return id.Length == 0 ? "timer" : id;
    }

    /// <summary>Re-reads timers.json. Running timers keep going; new ones appear; deleted ones go away. Returns the count, or -1 if the file is unreadable.</summary>
    public int Reload()
    {
        var defs = ReadFile();
        if (defs is null) return -1; // unreadable file: keep what is loaded, the error is in Activity
        lock (_gate)
        {
            foreach (var id in _timers.Keys.Where(k => defs.All(d => !string.Equals(d.Id, k, StringComparison.OrdinalIgnoreCase))).ToList())
                _timers.Remove(id);
            Merge(defs);
        }
        RaiseChanged();
        return defs.Count;
    }

    /// <summary>Checks running countdowns and armed schedules. Called by the background loop; tests call it directly.</summary>
    public void Tick()
    {
        var fired = new List<Live>();
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            foreach (var t in _timers.Values)
            {
                if (t.State != TimerState.Running) continue;
                switch (t.Definition.Mode)
                {
                    case var mode when mode.CountsDown() && Elapsed(t, now) >= TimeSpan.FromSeconds(t.Definition.DurationSeconds) + t.Bonus:
                        fired.Add(t);
                        if (t.Definition.Repeat)
                        {
                            t.Accumulated = TimeSpan.Zero;
                            t.Bonus = TimeSpan.Zero;
                            t.StartedAt = now;
                        }
                        else
                        {
                            t.Accumulated = TimeSpan.FromSeconds(t.Definition.DurationSeconds) + t.Bonus;
                            t.State = TimerState.Finished;
                        }
                        break;
                    case TimerMode.Schedule when t.NextFire is { } next && now >= next:
                        fired.Add(t);
                        t.NextFire = NextOccurrence(t.Definition, now.AddSeconds(1));
                        break;
                }
            }
        }
        foreach (var t in fired)
        {
            _activity.Info("timer", t.Definition.Mode == TimerMode.Schedule
                ? $"{t.Definition.Name} fired. Next: {Local(t.NextFire)}"
                : $"{t.Definition.Name} finished{(t.Definition.Repeat ? ", starting again" : "")}");
            Publish(FinishedType, t);
            RaiseTimer(Get(t.Definition.Id)!);
        }
        if (fired.Count > 0) RaiseChanged();
        try { Ticked?.Invoke(); } catch (Exception ex) { _activity.Error("timer", $"A timer watcher failed: {ex.Message}"); }
    }

    /// <summary>After every check of the clock (about five times a second), for things that watch time pass, like subathon marks.</summary>
    public event Action? Ticked;

    /// <summary>The next time a schedule fires strictly after 'after', in the host's local time zone. Handles DST.</summary>
    public DateTimeOffset? NextOccurrence(TimerDefinition def, DateTimeOffset after)
    {
        if (def.Mode != TimerMode.Schedule || def.At is null) return null;
        var tz = _time.LocalTimeZone;
        var tod = TimeSpan.Parse(def.At, CultureInfo.InvariantCulture);
        var localAfter = TimeZoneInfo.ConvertTime(after, tz);
        for (var d = 0; d <= 8; d++)
        {
            var date = localAfter.Date.AddDays(d);
            if (def.Days.Count > 0 && !def.Days.Contains(date.DayOfWeek)) continue;
            var wall = date + tod;
            if (tz.IsInvalidTime(wall)) wall = wall.AddHours(1); // skipped by a DST jump: fire right after it
            var candidate = new DateTimeOffset(wall, tz.GetUtcOffset(wall));
            if (candidate >= after) return candidate;
        }
        return null;
    }

    async Task LoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(200, _cts.Token).ConfigureAwait(false);
                Tick();
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { _activity.Error("timer", $"Timer check failed: {ex.Message}"); }
        }
    }

    void Arm(Live t)
    {
        if (t.Definition.Mode != TimerMode.Schedule) return;
        if (t.Definition.Enabled)
        {
            t.State = TimerState.Running;
            t.NextFire = NextOccurrence(t.Definition, _time.GetUtcNow());
        }
        else
        {
            t.State = TimerState.Stopped;
            t.NextFire = null;
        }
    }

    void Merge(List<TimerDefinition> defs)
    {
        foreach (var d in defs)
        {
            try { Validate(d); }
            catch (ArgumentException ex)
            {
                _activity.Error("timer", $"Timer '{d.Id}' in timers.json is skipped: {ex.Message}");
                continue;
            }
            if (_timers.TryGetValue(d.Id, out var existing))
            {
                var modeChanged = existing.Definition.Mode != d.Mode;
                existing.Definition = d;
                if (modeChanged) { existing.State = TimerState.Stopped; existing.Accumulated = TimeSpan.Zero; }
                Arm(existing);
            }
            else
            {
                var live = new Live(d);
                Arm(live);
                _timers[d.Id] = live;
            }
        }
    }

    void Publish(string type, Live t)
    {
        var ev = new ShowEvent
        {
            Source = Source,
            Type = type,
            Data = new Dictionary<string, object?>
            {
                ["timerId"] = t.Definition.Id,
                ["timerName"] = t.Definition.Name,
                ["timerDuration"] = TimerSnapshot.Format(TimeSpan.FromSeconds(t.Definition.DurationSeconds)),
                ["timerType"] = t.Definition.Mode.Title(),
            },
        };
        // Fire and forget: the bus isolates subscribers, and a slow recipe must not stall the clock.
        _ = Task.Run(() => _bus.PublishAsync(ev));
    }

    Live Require(string id) =>
        _timers.TryGetValue(id, out var t) ? t : throw new InvalidOperationException($"No timer with id '{id}'. Check the Timers page.");

    TimeSpan Elapsed(Live t, DateTimeOffset now) =>
        t.State == TimerState.Running ? t.Accumulated + (now - t.StartedAt) : t.Accumulated;

    TimerSnapshot Snap(Live t)
    {
        var now = _time.GetUtcNow();
        var d = t.Definition;
        if (d.Mode == TimerMode.Schedule)
            return new TimerSnapshot(d.Id, d.Name, d.Mode, t.State, TimeSpan.Zero, t.NextFire is { } n ? n - now : null, 0, false, d.At, d.Days.ToArray(), t.NextFire, d.Group, d.Icon, d.Color, Folder: d.Folder);

        var elapsed = Elapsed(t, now);
        TimeSpan? remaining = d.Mode.CountsDown() ? TimeSpan.FromSeconds(d.DurationSeconds) + t.Bonus - elapsed : null;
        if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
        var endsAt = d.Mode.CountsDown() && t.State == TimerState.Running ? now + remaining : null;
        return new TimerSnapshot(d.Id, d.Name, d.Mode, t.State, elapsed, remaining, d.DurationSeconds, d.Repeat, Group: d.Group, Icon: d.Icon, Color: d.Color, EndsAt: endsAt, Folder: d.Folder);
    }

    string Local(DateTimeOffset? t) =>
        t is { } v ? TimeZoneInfo.ConvertTime(v, _time.LocalTimeZone).ToString("ddd h:mm tt", CultureInfo.InvariantCulture) : "never";

    string MakeId(string name)
    {
        var baseId = new string(name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        while (baseId.Contains("--")) baseId = baseId.Replace("--", "-");
        if (baseId.Length == 0) baseId = "timer";
        var id = baseId;
        lock (_gate)
            for (var i = 2; _timers.ContainsKey(id); i++) id = $"{baseId}-{i}";
        return id;
    }

    void Save() => AtomicFile.WriteJson(_path, _timers.Values.Select(t => t.Definition).OrderBy(d => d.Id).ToList());

    List<TimerDefinition>? ReadFile()
    {
        try
        {
            return (AtomicFile.ReadJson<List<TimerDefinition>>(_path) ?? new()).Where(d => !string.IsNullOrWhiteSpace(d.Id)).ToList();
        }
        catch (JsonException ex)
        {
            _activity.Error("timer", $"Timers/timers.json could not be read: {ex.Message}");
            return null;
        }
    }

    void RaiseChanged()
    {
        try { Changed?.Invoke(); } catch { }
    }

    void RaiseTimer(TimerSnapshot snap)
    {
        try { TimerChanged?.Invoke(snap); }
        catch (Exception ex) { _activity.Error("timer", $"Showing {snap.Name} failed: {ex.Message}"); }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        if (_loop is not null) { try { await _loop.ConfigureAwait(false); } catch { } }
        _cts.Dispose();
    }

    sealed class Live(TimerDefinition def)
    {
        public TimerDefinition Definition { get; set; } = def;
        public TimerState State { get; set; } = TimerState.Stopped;
        public TimeSpan Accumulated { get; set; }
        /// <summary>Time added (or taken away, below zero) to this run of a countdown.</summary>
        public TimeSpan Bonus { get; set; }
        public DateTimeOffset StartedAt { get; set; }
        public DateTimeOffset? NextFire { get; set; }
    }
}
