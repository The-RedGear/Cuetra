using System.Globalization;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Timers;

namespace Cuetra.Core.Ads;

/// <summary>
/// Twitch's ad schedule, as Get Ad Schedule gives it. Times are null when Twitch says 0: no ad is
/// scheduled, none has run, or the channel is not live. Seconds are whole seconds.
/// </summary>
public sealed record AdSchedule(DateTimeOffset? NextAdAt, DateTimeOffset? LastAdAt, int NextAdLength, int PrerollFreeSeconds, int Snoozes, DateTimeOffset? SnoozeRefreshAt);

/// <summary>Everything the Ads page, the text file and browser sources show, at one moment.</summary>
public sealed record AdState
{
    public AdSchedule? Schedule { get; init; }
    /// <summary>When Twitch last told Cuetra the schedule. Null until it has.</summary>
    public DateTimeOffset? ReadAt { get; init; }
    public bool Running { get; init; }
    public DateTimeOffset? RunningSince { get; init; }
    public DateTimeOffset? RunningEndsAt { get; init; }
    public int RunningLength { get; init; }
    public bool RunningScheduled { get; init; }
    /// <summary>Time to the next scheduled ad. Null when Twitch has none scheduled.</summary>
    public TimeSpan? NextIn { get; init; }
    /// <summary>Time until the running ad ends. Null when none is running.</summary>
    public TimeSpan? EndsIn { get; init; }
    /// <summary>Pre-roll free time left, counted down from Twitch's last answer.</summary>
    public int PrerollLeft { get; init; }
    /// <summary>When Twitch lets you run another ad, after Run ad break said to wait. Null when you can run one now.</summary>
    public DateTimeOffset? NextRunAllowedAt { get; init; }
    public TimeSpan? RunWait { get; init; }

    /// <summary>running, upcoming, none or unknown (Twitch has not been asked yet).</summary>
    public string Status => Running ? "running" : NextIn is not null ? "upcoming" : ReadAt is null ? "unknown" : "none";

    /// <summary>One line for a text file or a page: Ad in 4:30, Ad running, back in 1:30, or empty.</summary>
    public string Display => Status switch
    {
        "running" => $"Ad running, back in {AdService.Clock(EndsIn ?? TimeSpan.Zero)}",
        "upcoming" => $"Ad in {AdService.Clock(NextIn!.Value)}",
        _ => "",
    };
}

/// <summary>
/// Keeps track of Twitch ads for the whole app: the schedule Twitch gives (fed by the Twitch connection
/// each minute while live, and by the ad steps), and the ad running now (from Twitch's Ad Run event, or
/// from Run ad break). Twitch tells Cuetra when an ad starts but not when it ends, so Ad ended is worked
/// out here from the start and the length. Also fires the countdown, schedule, snooze and pre-roll triggers.
/// </summary>
public sealed class AdService : IAsyncDisposable
{
    public const string Source = "twitch";
    public const string RunType = "ads.ad-run";
    public const string UpcomingType = "ads.upcoming-ad";
    public const string EndedType = "ads.ad-ended";
    public const string CountdownType = "ads.countdown";
    public const string ScheduleChangedType = "ads.schedule-changed";
    public const string SnoozesChangedType = "ads.snoozes-changed";
    public const string PrerollChangedType = "ads.preroll-changed";
    /// <summary>The lengths Twitch suggests, in seconds. Twitch takes any length up to your channel's most and gets close to it.</summary>
    public static readonly int[] Lengths = { 30, 60, 90, 120, 150, 180 };
    public const int MaxLength = 180;
    const string Category = "ads";

    readonly EventBus _bus;
    readonly ActivityLog _activity;
    readonly TwitchControl _twitch;
    readonly TimeProvider _time;
    readonly IDisposable _subscription;
    readonly object _gate = new();
    readonly CancellationTokenSource _cts = new();
    readonly Task? _loop;

    AdSchedule? _schedule;
    DateTimeOffset? _readAt;
    DateTimeOffset? _runningSince;
    int _runningLength;
    bool _runningScheduled;
    DateTimeOffset? _nextRunAllowedAt;
    TimeSpan? _lastLeft;
    bool _prerollWasFree;
    DateTimeOffset? _refreshAfter;
    string _lastShown = "\0";

    public AdService(EventBus bus, ActivityLog activity, TwitchControl twitch, TimeProvider? time = null, bool runLoop = true)
    {
        _bus = bus;
        _activity = activity;
        _twitch = twitch;
        _time = time ?? TimeProvider.System;
        twitch.Ads = this;
        _subscription = bus.Subscribe("ads", OnEventAsync);
        if (runLoop) _loop = Task.Run(LoopAsync);
    }

    /// <summary>Raised when anything shown may have changed: once a second while a countdown runs.</summary>
    public event Action? Changed;

    /// <summary>The ad countdown marks (seconds) in your enabled recipes. Set by the host.</summary>
    public Func<IEnumerable<int>>? Marks { get; set; }

    /// <summary>True while the Ads page is open: Cuetra reads the schedule once a minute even when not live.</summary>
    public bool Watching { get; set; }

    /// <summary>Why ads cannot be read or changed now, in words that say what to do. Null when they can.</summary>
    public string? WhyNot => _twitch.Execute is null ? "Sign in with Twitch on Connections > Twitch to see and run your ads."
        : _twitch.WhyNot?.Invoke("twitch.ad-schedule");

    DateTimeOffset Now => _time.GetUtcNow();

    public AdState State()
    {
        lock (_gate) return StateLocked(Now);
    }

    AdState StateLocked(DateTimeOffset now)
    {
        var running = _runningSince is { } since && now < since.AddSeconds(_runningLength);
        var next = _schedule?.NextAdAt is { } at && at > now ? at - now : (TimeSpan?)null;
        var preroll = _schedule is { } s && _readAt is { } read ? Math.Max(0, s.PrerollFreeSeconds - (int)(now - read).TotalSeconds) : 0;
        var wait = _nextRunAllowedAt is { } allowed && allowed > now ? allowed - now : (TimeSpan?)null;
        return new AdState
        {
            Schedule = _schedule, ReadAt = _readAt, Running = running,
            RunningSince = running ? _runningSince : null, RunningLength = running ? _runningLength : 0,
            RunningEndsAt = running ? _runningSince!.Value.AddSeconds(_runningLength) : null, RunningScheduled = running && _runningScheduled,
            EndsIn = running ? _runningSince!.Value.AddSeconds(_runningLength) - now : null,
            NextIn = next, PrerollLeft = preroll, NextRunAllowedAt = wait is null ? null : _nextRunAllowedAt, RunWait = wait,
        };
    }

    // ------------------------------------------------------------------ what Twitch tells us

    /// <summary>
    /// A fresh schedule from Twitch. Fires Ad schedule changed when the next ad moved, Ad snoozes changed
    /// when the count did, and Preroll free time changed when you earned more. The first read only records.
    /// </summary>
    public void Update(AdSchedule schedule)
    {
        var events = new List<(string Type, Dictionary<string, object?> Data, string Line)>();
        lock (_gate)
        {
            var now = Now;
            var old = _schedule;
            var oldRead = _readAt;
            _schedule = schedule;
            _readAt = now;
            if (old is not null && oldRead is { } before)
            {
                if (schedule.Snoozes != old.Snoozes)
                    events.Add((SnoozesChangedType, new()
                    {
                        ["snoozesLeft"] = schedule.Snoozes, ["oldSnoozesLeft"] = old.Snoozes, ["snoozeUsed"] = schedule.Snoozes < old.Snoozes,
                        ["snoozeRefreshAt"] = Iso(schedule.SnoozeRefreshAt),
                    }, $"Ad snoozes left: {schedule.Snoozes} (was {old.Snoozes})."));
                var moved = schedule.NextAdAt is { } a && old.NextAdAt is { } b ? (a - b).TotalSeconds : (double?)null;
                if (moved is { } m ? Math.Abs(m) >= 5 : schedule.NextAdAt != old.NextAdAt)
                    events.Add((ScheduleChangedType, new()
                    {
                        ["nextAdAt"] = Iso(schedule.NextAdAt), ["oldNextAdAt"] = Iso(old.NextAdAt), ["adMovedSeconds"] = moved is { } mm ? (long)Math.Round(mm) : 0L,
                        ["nextAdIn"] = Seconds(schedule.NextAdAt, now), ["nextAdInText"] = schedule.NextAdAt is { } n && n > now ? Clock(n - now) : "",
                        ["adLength"] = schedule.NextAdLength, ["snoozed"] = schedule.Snoozes < old.Snoozes, ["snoozesLeft"] = schedule.Snoozes,
                    }, schedule.NextAdAt is { } next ? $"Next ad moved to {next.ToLocalTime():t}." : "Twitch has no ad scheduled now."));
                var expected = Math.Max(0, old.PrerollFreeSeconds - (int)(now - before).TotalSeconds);
                if (schedule.PrerollFreeSeconds > expected + 30)
                    events.Add(Preroll(schedule.PrerollFreeSeconds, expected));
            }
            _prerollWasFree = schedule.PrerollFreeSeconds > 0;
            if (old?.NextAdAt != schedule.NextAdAt) _lastLeft = null;
        }
        foreach (var (type, data, line) in events) Publish(type, data, line);
        Changed?.Invoke();
    }

    static (string, Dictionary<string, object?>, string) Preroll(int now, int before) => (PrerollChangedType, new()
    {
        ["prerollFreeSeconds"] = now, ["prerollFreeText"] = Clock(TimeSpan.FromSeconds(now)), ["oldPrerollFreeSeconds"] = before, ["prerollFree"] = now > 0,
    }, now > 0 ? $"Pre-roll free time is now {Clock(TimeSpan.FromSeconds(now))}." : "Pre-roll free time ran out.");

    /// <summary>
    /// Run ad break worked: the ad starts now (Twitch's Ad Run event follows and takes over), and Twitch
    /// asks to wait retryAfter seconds before the next one.
    /// </summary>
    public void Requested(int length, int retryAfter)
    {
        lock (_gate)
        {
            var now = Now;
            _runningSince = now;
            _runningLength = Math.Max(1, length);
            _runningScheduled = false;
            _nextRunAllowedAt = retryAfter > 0 ? now.AddSeconds(retryAfter) : null;
        }
        Changed?.Invoke();
    }

    Task OnEventAsync(ShowEvent ev, CancellationToken ct)
    {
        if (ev.Simulated || ev.Practice || ev.Source != Source || ev.Type != RunType) return Task.CompletedTask;
        var length = ev.Data.GetValueOrDefault("adLength") is { } l && int.TryParse(Convert.ToString(l, CultureInfo.InvariantCulture), out var n) ? n : 0;
        var started = ev.Data.GetValueOrDefault("adStartedAt") is string s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : Now;
        lock (_gate)
        {
            // One ad at a time: Twitch's start and length replace what Run ad break expected.
            _runningSince = started;
            _runningLength = Math.Max(1, length);
            _runningScheduled = ev.Data.GetValueOrDefault("adScheduled") is true;
        }
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    // ------------------------------------------------------------------ the clock

    /// <summary>Checks the clock: ends the running ad, passes countdown marks, notices pre-roll running out. Public for tests.</summary>
    public void Tick()
    {
        var events = new List<(string Type, Dictionary<string, object?> Data, string Line)>();
        AdState state;
        bool refresh;
        lock (_gate)
        {
            var now = Now;
            if (_runningSince is { } since && now >= since.AddSeconds(_runningLength))
            {
                events.Add((EndedType, new()
                {
                    ["adLength"] = _runningLength, ["adLengthMs"] = _runningLength * 1000L, ["adStartedAt"] = Iso(since), ["adEndedAt"] = Iso(since.AddSeconds(_runningLength)),
                    ["adScheduled"] = _runningScheduled,
                }, $"Ad break ended after {Clock(TimeSpan.FromSeconds(_runningLength))}."));
                _runningSince = null;
                // Twitch has a new schedule, snooze count and pre-roll time now.
                _refreshAfter = now.AddSeconds(3);
            }

            if (_schedule?.NextAdAt is { } next)
            {
                var left = next - now;
                if (left > TimeSpan.Zero && _lastLeft is { } before && Marks is { } marks)
                {
                    List<int> wanted;
                    try { wanted = marks().Distinct().ToList(); }
                    catch (Exception ex) { _activity.Error(Category, $"Could not read the ad countdown times from your recipes: {ex.Message}"); wanted = new(); }
                    foreach (var mark in wanted.Where(m => before > TimeSpan.FromSeconds(m) && left <= TimeSpan.FromSeconds(m)).OrderByDescending(m => m))
                        events.Add((CountdownType, new()
                        {
                            [Subathon.MarkKey] = mark, ["adCountdownMark"] = Clock(TimeSpan.FromSeconds(mark)),
                            ["nextAdIn"] = (long)Math.Ceiling(left.TotalSeconds), ["nextAdInText"] = Clock(left), ["nextAdAt"] = Iso(next),
                            ["adLength"] = _schedule.NextAdLength, ["snoozesLeft"] = _schedule.Snoozes,
                        }, $"Next ad in {Clock(TimeSpan.FromSeconds(mark))}."));
                }
                _lastLeft = left > TimeSpan.Zero ? left : null;
                // The ad should have started: ask Twitch what comes next.
                if (left <= TimeSpan.Zero && left > TimeSpan.FromSeconds(-1.5)) _refreshAfter ??= now.AddSeconds(10);
            }

            if (_schedule is { } s && _readAt is { } read)
            {
                var free = s.PrerollFreeSeconds - (now - read).TotalSeconds > 0;
                if (_prerollWasFree && !free) events.Add(Preroll(0, s.PrerollFreeSeconds));
                _prerollWasFree = free;
            }

            refresh = _refreshAfter is { } due && now >= due
                || Watching && (_readAt is not { } r || now - r >= TimeSpan.FromMinutes(1));
            if (refresh) _refreshAfter = null;
            state = StateLocked(now);
        }
        foreach (var (type, data, line) in events) Publish(type, data, line);
        var shown = state.Display + "|" + state.PrerollLeft + "|" + state.RunWait?.TotalSeconds.ToString("0", CultureInfo.InvariantCulture);
        if (events.Count > 0 || shown != _lastShown) { _lastShown = shown; Changed?.Invoke(); }
        if (refresh && WhyNot is null) _ = RefreshQuietlyAsync();
    }

    async Task RefreshQuietlyAsync()
    {
        try { await RefreshAsync(_cts.Token).ConfigureAwait(false); }
        catch (Exception ex) when (ex is StepException or HttpRequestException or OperationCanceledException or TaskCanceledException) { }
    }

    async Task LoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(500, _cts.Token).ConfigureAwait(false);
                Tick();
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { _activity.Error(Category, $"Ad tracking failed: {ex.Message}"); }
        }
    }

    // ------------------------------------------------------------------ doing things

    IReadOnlyDictionary<string, string> Nothing { get; } = new Dictionary<string, string>();

    Task<IReadOnlyDictionary<string, string>> RunAsync(string kind, Dictionary<string, string> args, CancellationToken ct)
    {
        if (WhyNot is { } why) throw new StepException(why);
        return _twitch.Execute!(kind, args, ct);
    }

    /// <summary>Asks Twitch for the schedule now. The Twitch connection hands the answer to Update.</summary>
    public Task<IReadOnlyDictionary<string, string>> RefreshAsync(CancellationToken ct = default) => RunAsync("twitch.ad-schedule", new(), ct);

    /// <summary>Starts an ad break now, from the Ads page. Throws StepException with Twitch's reason.</summary>
    public async Task<IReadOnlyDictionary<string, string>> RunNowAsync(int seconds, CancellationToken ct = default)
    {
        if (seconds is < 1 or > MaxLength) throw new StepException($"An ad break can be 1 to {MaxLength} seconds.");
        var result = await RunAsync("twitch.ad", new() { ["length"] = seconds.ToString(CultureInfo.InvariantCulture) }, ct).ConfigureAwait(false);
        _activity.Info(Category, $"Started a {Clock(TimeSpan.FromSeconds(seconds))} ad break from the Ads page.");
        return result;
    }

    /// <summary>Pushes the next scheduled ad back five minutes, from the Ads page.</summary>
    public async Task<IReadOnlyDictionary<string, string>> SnoozeAsync(CancellationToken ct = default)
    {
        var result = await RunAsync("twitch.ad-snooze", new(), ct).ConfigureAwait(false);
        _activity.Info(Category, "Snoozed the next ad from the Ads page.");
        return result;
    }

    /// <summary>Waits until the running ad ends, or returns at once when none is. Returns how long it waited.</summary>
    public async Task<TimeSpan> WaitForEndAsync(CancellationToken ct)
    {
        var start = Now;
        while (State() is { Running: true, EndsIn: { } left })
            await Task.Delay(left < TimeSpan.FromMilliseconds(250) ? left + TimeSpan.FromMilliseconds(20) : TimeSpan.FromMilliseconds(250), _time, ct).ConfigureAwait(false);
        return Now - start;
    }

    void Publish(string type, Dictionary<string, object?> data, string line)
    {
        _activity.Info(Category, line, data: data);
        _ = _bus.PublishAsync(new ShowEvent { Source = Source, Type = type, Data = data, At = Now });
    }

    // ------------------------------------------------------------------ words and numbers

    /// <summary>4:30, 1:02:03.</summary>
    public static string Clock(TimeSpan t) => TimerSnapshot.Format(t);

    /// <summary>A time as Cuetra's ad variables give it: ISO 8601 in UTC, empty for none.</summary>
    public static string Iso(DateTimeOffset? at) => at is { } a ? a.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture) : "";

    static long Seconds(DateTimeOffset? at, DateTimeOffset now) => at is { } a && a > now ? (long)Math.Ceiling((a - now).TotalSeconds) : 0;

    /// <summary>The ad countdown marks, in seconds, in these recipes' enabled Ad coming up triggers.</summary>
    public static IEnumerable<int> MarksIn(IEnumerable<Recipe> recipes) =>
        recipes.Where(r => r.Enabled).SelectMany(r => r.Triggers)
            .Where(t => t.Enabled && t.Kind == TriggerKind.Event && string.Equals(t.Type, CountdownType, StringComparison.OrdinalIgnoreCase))
            .Select(t => TimerSnapshot.ParseDuration(t.At ?? "") ?? 0)
            .Where(s => s > 0);

    public async ValueTask DisposeAsync()
    {
        _subscription.Dispose();
        _cts.Cancel();
        if (_loop is not null) { try { await _loop.ConfigureAwait(false); } catch (OperationCanceledException) { } }
        _cts.Dispose();
        if (_twitch.Ads == this) _twitch.Ads = null;
    }
}
