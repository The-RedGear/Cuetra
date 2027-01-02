using System.Collections.Concurrent;
using System.Diagnostics;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Recipes;

/// <summary>
/// The engine. Matches events to recipe triggers, applies cooldowns, puts runs on queues and
/// executes steps. Every decision (matched, skipped and why, each step, result) goes to Activity
/// with the run id, so any run can be explained after the fact.
///
/// Queue semantics: a blocking queue runs one recipe at a time in arrival order. A non-blocking
/// queue starts runs immediately, up to its MaxRunning; more wait in arrival order. A queue holds at
/// most MaxWaiting runs (waiting or paused); past that, new runs are turned away and Activity says
/// so. "default" is non-blocking unless _queues.json says otherwise.
/// </summary>
public sealed class RecipeRuntime : IAsyncDisposable
{
    public const int MaxInlineDepth = 8;

    readonly StepRegistry _steps;
    readonly TimeProvider _time;
    readonly CancellationTokenSource _shutdown = new();
    readonly ConcurrentDictionary<string, Lane> _lanes = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, (DateTimeOffset At, int Since)> _turnedAwayNotes = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<long, Task> _inFlight = new();
    readonly ConcurrentDictionary<string, PauseGate> _paused = new(StringComparer.OrdinalIgnoreCase);
    readonly object _cooldownGate = new();
    readonly Dictionary<string, DateTimeOffset> _globalCooldown = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<(string Recipe, string Viewer), DateTimeOffset> _userCooldown = new();
    long _runCounter;
    readonly ConcurrentDictionary<string, LiveRun> _live = new();
    readonly object _heldGate = new();
    readonly List<HeldRun> _held = new();
    ITimer? _heldTimer;

    /// <summary>A run the block list holds back until what blocks it ends.</summary>
    sealed record HeldRun(Recipe Recipe, Trigger Trigger, ShowEvent Event, Dictionary<string, object?> Vars, string Who, DateTimeOffset Since, string Why);

    /// <summary>True while the built-in alert overlay shows an alert. Set by the host, for the block list.</summary>
    public Func<bool>? AlertShowing { get; set; }

    /// <summary>Runs going now or waiting their turn on a queue, for the block list.</summary>
    public IReadOnlyCollection<LiveRun> LiveRuns => _live.Values.ToArray();

    /// <summary>How many runs the block list is holding back.</summary>
    public int HeldCount { get { lock (_heldGate) return _held.Count; } }

    volatile Snapshot _snapshot = new(new Dictionary<string, Recipe>(StringComparer.OrdinalIgnoreCase), new Dictionary<string, QueueDefinition>(StringComparer.OrdinalIgnoreCase));

    public RecipeRuntime(ActivityLog activity, ChatHub chat, PointsLedger points, StepRegistry? steps = null, TimeProvider? time = null,
        Timers.TimerService? timers = null, Variables.VariableStore? variables = null)
    {
        Variables = variables;
        Activity = activity;
        Chat = chat;
        Points = points;
        Timers = timers;
        _steps = steps ?? StepRegistry.CreateDefault();
        _time = time ?? TimeProvider.System;
    }

    public Viewers.ViewerGroups? Groups { get; init; }
    public CommandCounters Counters { get; init; } = new();
    /// <summary>Why the current stream mode turns this command off, or null. Set by the host from Modes.</summary>
    public Func<Trigger, string?>? CommandOff { get; set; }

    /// <summary>Why the current stream mode turns this whole recipe off, or null. Set by the host from Modes.</summary>
    public Func<Recipe, string?>? RecipeOff { get; set; }

    /// <summary>What to say in chat when a mode turned a command off, or null to say nothing. Set by the host from Modes.</summary>
    public Func<string?>? CommandOffReply { get; set; }

    /// <summary>True while you are live on any platform. Set by the host; null means every trigger fires.</summary>
    public Func<bool>? IsLive { get; set; }

    /// <summary>When this stream started, for first time this stream. Set by the host.</summary>
    public Func<DateTimeOffset?>? StreamStartedAt { get; set; }

    /// <summary>What first time only and every Nth time remember. In memory unless the host gives it a file.</summary>
    public TriggerFilterBook FilterBook { get; init; } = new();

    /// <summary>A number from 0 up to 1, for a trigger's chance. Tests set it.</summary>
    public Func<double> Roll { get; set; } = Random.Shared.NextDouble;

    /// <summary>What the show-reading trigger rules look at (watch time, points, follows, ads). Values fall back to globals and HostValues.</summary>
    public Func<Actor, bool, long>? WatchSeconds { get; set; }
    public Func<Actor, string?, long>? PointsOf { get; set; }
    public Func<Actor, bool>? Follows { get; set; }
    public Func<Actor, bool>? IsSelf { get; set; }
    public Func<bool>? AdRunning { get; set; }
    DateTimeOffset? _since;

    TriggerWorld World() => new()
    {
        Value = name => Variables?.GetGlobal(name)?.Value ?? HostValues?.Invoke(name),
        WatchSeconds = WatchSeconds, Points = PointsOf, Follows = Follows, IsSelf = IsSelf, AdRunning = AdRunning,
        StreamStart = IsLive?.Invoke() != false ? StreamStartedAt?.Invoke() : null,
    };

    /// <summary>All the trigger's own rules, the ones that remember last. Null means it passes.</summary>
    string? RuleReason(Recipe recipe, Trigger trigger, ShowEvent ev, CommandMatching.Hit? hit, out (string Key, string Viewer)? seen)
    {
        seen = null;
        var vars = TriggerMatcher.BuildVars(ev, trigger, hit);
        var now = TimeZoneInfo.ConvertTime(_time.GetUtcNow(), _time.LocalTimeZone);
        return TriggerFilters.Reason(trigger, vars, ev.Actor, now, Groups)
            ?? TriggerFilters.ShowReason(trigger, ev, vars, now, World())
            ?? PerStream(recipe, trigger, ev)
            ?? Remembered(recipe, trigger, ev, out seen);
    }

    string Key(Recipe recipe, Trigger t) => $"{recipe.Id}:{recipe.Triggers.IndexOf(t)}";
    /// <summary>When this stream started; offline, when Cuetra started.</summary>
    DateTimeOffset StreamOrStart() => (IsLive?.Invoke() != false ? StreamStartedAt?.Invoke() : null) ?? (_since ??= _time.GetUtcNow());

    string? PerStream(Recipe recipe, Trigger t, ShowEvent ev)
    {
        var key = Key(recipe, t);
        var since = StreamOrStart();
        if (t.MaxPerStream is > 0 and var all && FilterBook.FiredSince(key, since, ev.Simulated) >= all) return $"it already ran {all} times this stream";
        if (t.MaxPerViewer is > 0 and var each && ev.Actor is { } a && FilterBook.FiredSince($"{key}|{a.Platform}:{a.UserId}", since, ev.Simulated) >= each)
            return $"{a.Login} already set it off {each} times this stream";
        return null;
    }

    /// <summary>After a trigger passes everything, including cooldowns: what first time and times per stream remember.</summary>
    void Fired(Recipe recipe, Trigger t, ShowEvent ev, (string Key, string Viewer)? seen)
    {
        var now = _time.GetUtcNow();
        if (seen is { } mark) FilterBook.MarkSeen(mark.Key, mark.Viewer, now, ev.Simulated);
        var key = Key(recipe, t);
        if (t.MaxPerStream is > 0) FilterBook.MarkFired(key, now, ev.Simulated);
        if (t.MaxPerViewer is > 0 && ev.Actor is { } a) FilterBook.MarkFired($"{key}|{a.Platform}:{a.UserId}", now, ev.Simulated);
    }

    /// <summary>
    /// The trigger filters that remember (first time only, then chance, then every Nth time). Null when it
    /// passes; then <paramref name="seen"/> says which viewer to mark once the run goes ahead.
    /// </summary>
    string? Remembered(Recipe recipe, Trigger t, ShowEvent ev, out (string Key, string Viewer)? seen)
    {
        seen = null;
        var key = $"{recipe.Id}:{recipe.Triggers.IndexOf(t)}";
        if (t.FirstTime is "stream" or "ever" && ev.Actor is { } a)
        {
            var viewer = $"{a.Platform}:{a.UserId}";
            var last = FilterBook.LastSeen(key, viewer, ev.Simulated);
            var since = t.FirstTime == "stream" ? StreamStartedAt?.Invoke() : null;
            if (last is { } l && (since is null || l >= since)) return t.FirstTime == "stream" ? "it is only for their first time this stream" : "it is only for their first time";
            seen = (key, viewer);
        }
        if (t.Chance is > 0 and < 100 && Roll() * 100 >= t.Chance) return $"its {t.Chance}% chance did not come up";
        if (t.EveryNth is > 1 and var nth)
        {
            var n = FilterBook.Count(key, ev.Simulated);
            if (n % nth != 0) return $"it only runs every {nth}th time, this was {n % nth} of {nth}";
        }
        return null;
    }

    public static string CounterKey(string recipeId, Trigger t) => recipeId + ":" + (t.Options?.Id ?? t.Command);

    /// <summary>How many times a command has run: its %counter% now, without counting a use.</summary>
    public long TimesUsed(string recipeId, Trigger t) =>
        Math.Max(0, Counters.Update(CounterKey(recipeId, t) + ":total", "all", t.Options?.PersistCounter == true, preview: true) - 1);

    /// <summary>Starts every viewer's own count for a command (%userCounter%) over from zero.</summary>
    public void ResetUserCounts(string recipeId, Trigger t) =>
        Counters.Update(CounterKey(recipeId, t) + ":users", null, t.Options?.PersistUserCounter == true);

    /// <summary>Sets how many times a command has run, so its next use is <paramref name="value"/> + 1.</summary>
    public void SetTimesUsed(string recipeId, Trigger t, long value) =>
        Counters.Set(CounterKey(recipeId, t) + ":total", "all", value, t.Options?.PersistCounter == true);

    /// <summary>The name a command's count goes by in any recipe: !hydrate is %counter.hydrate%.</summary>
    public static string CounterVariable(Trigger t)
    {
        var word = new string((t.Command ?? "").Trim().SkipWhile(c => !char.IsLetterOrDigit(c)).Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '_').ToArray()).Trim('_');
        return "counter." + (word.Length == 0 ? "command" : word);
    }

    /// <summary>%counter.name%: the first command, on or off, whose counter goes by that name.</summary>
    internal long? CounterByName(string variable)
    {
        foreach (var r in Recipes)
            foreach (var t in r.Triggers.Where(t => t.Kind == TriggerKind.Command))
                if (string.Equals(CounterVariable(t), variable, StringComparison.OrdinalIgnoreCase)) return TimesUsed(r.Id, t);
        return null;
    }

    Dictionary<string, object?> Count(string recipeId, Trigger? t, ShowEvent ev, Dictionary<string, object?> vars, bool preview)
    {
        if (t?.Kind != TriggerKind.Command) return vars;
        var key = CounterKey(recipeId, t);
        var viewer = ev.Actor is { } a ? a.Platform + ":" + (string.IsNullOrEmpty(a.UserId) ? a.Login.ToLowerInvariant() : a.UserId) : "anonymous";
        vars["counter"] = Counters.Update(key + ":total", "all", t.Options?.PersistCounter == true, preview);
        vars["userCounter"] = Counters.Update(key + ":users", viewer, t.Options?.PersistUserCounter == true, preview);
        return vars;
    }

    public ActivityLog Activity { get; }
    public ChatHub Chat { get; }
    public PointsLedger Points { get; }
    public StepRegistry Steps => _steps;

    /// <summary>Global and viewer variables. Null in some tests.</summary>
    public Variables.VariableStore? Variables { get; }

    /// <summary>
    /// Values every run can read that the host keeps, like %voices% and %sounds%. Asked after the
    /// run's own variables, so a step that sets one of the same name wins. Null in some tests.
    /// </summary>
    public Func<string, object?>? HostValues { get; set; }

    /// <summary>Null when the host has no timer service (some tests).</summary>
    public Timers.TimerService? Timers { get; }

    /// <summary>Recent runs and per-queue counters, for Run History and Queues.</summary>
    public RunHistory History { get; } = new();

    public IReadOnlyCollection<QueueDefinition> QueueDefinitions => _snapshot.Queues.Values.ToArray();

    /// <summary>
    /// Off (the default): simulated runs never change points, leaderboards or variables.
    /// On: they do, live, while chat messages are still never posted.
    /// </summary>
    public bool SimulationsAffectStats { get; set; }

    /// <summary>
    /// A made-up event made real for Run for real: it comes from you, the broadcaster, on your joined
    /// channel, so sends post there. A made-up viewer would keep it a practice run on purpose.
    /// </summary>
    ShowEvent ForReal(ShowEvent ev)
    {
        var target = Chat.DefaultTarget;
        var platform = target?.Platform ?? ev.Actor?.Platform ?? "twitch";
        var login = target?.Channel ?? "broadcaster";
        return ev with
        {
            Simulated = false,
            Channel = target?.Channel,
            Actor = new Actor(platform, "broadcaster", login, login, new[] { "broadcaster" }),
        };
    }

    void SayRunningForReal(Recipe recipe) =>
        Activity.Info("recipe", $"Ran {recipe.Name} for real, as you, with a made-up event (Run for real on the Simulate button). Chat, OBS and Twitch got what it did.");

    /// <summary>Picks the step for recipes set to Random. Replaceable for tests.</summary>
    public Random Rng { get; set; } = Random.Shared;

    /// <summary>Send signal and Wait for signal, between recipes on this PC.</summary>
    public LocalSignals Signals { get; } = new();

    /// <summary>Raised when a queue is paused or resumed.</summary>
    public event Action? QueuesChanged;

    public bool IsPaused(string queue) => _paused.ContainsKey(queue);

    public IReadOnlyCollection<string> PausedQueues => _paused.Keys.ToArray();

    /// <summary>Holds new runs on this queue until it is resumed. Recipes set to Always Run still run.</summary>
    public void PauseQueue(string queue)
    {
        if (!_paused.TryAdd(queue, new PauseGate())) return;
        Activity.Info("queue", $"Queue '{queue}' paused. Its recipes wait until you resume it (Always Run recipes still run).");
        try { QueuesChanged?.Invoke(); } catch { }
    }

    /// <summary>Lets a paused queue go. Returns how many waiting runs were released.</summary>
    public int ResumeQueue(string queue)
    {
        if (!_paused.TryRemove(queue, out var gate)) return 0;
        List<QueuedRun> held;
        lock (gate)
        {
            gate.Released = true;
            held = gate.Held.ToList();
            gate.Held.Clear();
        }
        gate.Open.TrySetResult();
        foreach (var run in held) Dispatch(run, bypassBlocking: false);
        Activity.Info("queue", $"Queue '{queue}' resumed{(held.Count > 0 ? $", {held.Count} waiting run(s) released" : "")}.");
        try { QueuesChanged?.Invoke(); } catch { }
        return held.Count;
    }

    internal Task WaitIfPausedAsync(string queue) =>
        _paused.TryGetValue(queue, out var gate) ? gate.Open.Task.WaitAsync(_shutdown.Token) : Task.CompletedTask;

    sealed class PauseGate
    {
        public readonly List<QueuedRun> Held = new();
        public readonly TaskCompletionSource Open = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Released;
    }

    /// <summary>Longest a single run may take before it is cancelled.</summary>
    public TimeSpan RunTimeout { get; set; } = TimeSpan.FromMinutes(2);

    public IReadOnlyCollection<Recipe> Recipes => _snapshot.Recipes.Values.ToArray();

    public Recipe? Find(string id) => _snapshot.Recipes.GetValueOrDefault(id)
        // A script may hand back the Guid CPH.GetActions gave it for a recipe.
        ?? (Guid.TryParse(id, out var g) ? _snapshot.Recipes.Values.FirstOrDefault(r => Scripting.ScriptCalls.ScriptGuid(r.Id) == g) : null);

    /// <summary>Swaps in a new set of recipes in one go. Runs already in progress finish with the old definitions.</summary>
    public void Load(IEnumerable<Recipe> recipes, IEnumerable<QueueDefinition>? queues = null)
    {
        var r = new Dictionary<string, Recipe>(StringComparer.OrdinalIgnoreCase);
        foreach (var recipe in recipes) r[recipe.Id] = recipe;
        var q = new Dictionary<string, QueueDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var queue in queues ?? Array.Empty<QueueDefinition>()) q[queue.Name] = queue;
        _snapshot = new Snapshot(r, q);
        RearmHolds(_snapshot);
        RecipesLoaded?.Invoke();
    }

    public event Action? RecipesLoaded;

    /// <summary>Called for every ShowEvent. Returns once matching runs are queued, not when they finish.</summary>
    public Task HandleEventAsync(ShowEvent ev, CancellationToken ct = default)
    {
        var snap = _snapshot;
        ev = AppEcho(ev);
        var queued = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var recipe in snap.Recipes.Values)
        {
            if (!recipe.Enabled || queued.Contains(recipe.Id))
            {
                // A turned-off recipe's command still runs the recipes that share it.
                if (!recipe.Enabled) RunShared(snap, recipe, null, ev, queued);
                continue;
            }
            foreach (var trigger in recipe.Triggers)
            {
                var result = TriggerMatcher.Match(trigger, ev, Chat.BotLogins);
                if (result.Verdict == TriggerMatcher.Verdict.NoMatch) continue;

                var who = ev.Actor?.Login ?? ev.Source;
                if (result.Verdict == TriggerMatcher.Verdict.Filtered)
                {
                    if (recipe.LogSkips) Activity.Info("recipe.skip", $"{recipe.Name}: skipped for {who}, {result.Reason}.", data: SkipData(recipe, ev), simulated: ev.Simulated);
                    continue;
                }

                if (ModeOff(recipe, trigger, ev, who)) continue;

                if (trigger.OnlyLive && IsLive?.Invoke() == false)
                {
                    // A test while offline says why nothing happened, even without Log skips.
                    if (recipe.LogSkips || ev.Simulated) Activity.Info("recipe.skip", $"{recipe.Name}: skipped for {who}, this trigger only works while you are live.", data: SkipData(recipe, ev), simulated: ev.Simulated);
                    continue;
                }

                if (RecipeStates.OnlyIn(trigger) is { Count: > 0 } onlyIn && RecipeStates.RemembersState(recipe.Type)
                    && !onlyIn.Contains(StateBook.NameOf(recipe) ?? "", StringComparer.OrdinalIgnoreCase))
                {
                    if (recipe.LogSkips) Activity.Info("recipe.skip", $"{recipe.Name}: skipped for {who}, this trigger only works in {string.Join(" or ", onlyIn)} and it is in {StateBook.NameOf(recipe) ?? "no state yet"}.", data: SkipData(recipe, ev), simulated: ev.Simulated);
                    continue;
                }

                if (trigger.Kind == TriggerKind.Command && trigger.Options?.Allows(ev.Actor, Groups) == false)
                {
                    if (recipe.LogSkips) Activity.Info("recipe.skip", $"{recipe.Name}: command permission denied for {who}.", data: SkipData(recipe, ev), simulated: ev.Simulated);
                    continue;
                }
                // Amount, days, hours and groups first; the ones that remember (first time, chance, every Nth) last,
                // so a skip for another reason never uses up a first time or counts toward every Nth.
                var rule = RuleReason(recipe, trigger, ev, result.Hit, out var seen);
                if (rule is not null)
                {
                    if (recipe.LogSkips || ev.Simulated) Activity.Info("recipe.skip", $"{recipe.Name}: skipped for {who}, {rule}.", data: SkipData(recipe, ev), simulated: ev.Simulated);
                    continue;
                }
                // The block list: always said in Activity, so an alert that did not show is never a mystery.
                var blocked = TriggerBlocks.Reason(trigger, recipe, _live.Values, ev.Simulated, AlertShowing?.Invoke() == true);
                if (blocked is not null && !trigger.NotWhileWait)
                {
                    Activity.Info("recipe.skip", $"{recipe.Name}: skipped for {who}, {blocked}.", data: SkipData(recipe, ev), simulated: ev.Simulated);
                    continue;
                }
                if (!PassCooldowns(recipe, trigger, ev, out var wait))
                {
                    if (recipe.LogSkips) Activity.Info("recipe.skip", $"{recipe.Name}: skipped for {who}, on cooldown for {wait.TotalSeconds:0}s more.", data: SkipData(recipe, ev), simulated: ev.Simulated);
                    if (trigger.Kind == TriggerKind.Command) TellCooldown(recipe, trigger, ev, wait);
                    break;
                }

                Fired(recipe, trigger, ev, seen);
                var vars = TriggerMatcher.BuildVars(ev, trigger, result.Hit);
                if (RecipeStates.HasStates(recipe)) vars[RecipeStates.DoVariable] = string.IsNullOrWhiteSpace(trigger.Does) ? RecipeStates.DefaultDoes(recipe.Type) : trigger.Does.Trim();
                try { Count(recipe.Id, trigger, ev, vars, ev.Simulated && (ev.Practice || !SimulationsAffectStats)); }
                catch (Exception ex)
                {
                    Activity.Error("recipe", $"{recipe.Name}: cannot update command counters: {ex.Message}", simulated: ev.Simulated);
                    break;
                }
                if (recipe.Type == RecipeType.Timeline && StopTimelineFirst(recipe, vars, ev.Simulated)) break;
                try { RecipeMatched?.Invoke(recipe, trigger, ev); }
                catch (Exception ex) { Activity.Error("recipe", $"{recipe.Name}: could not note this run in viewer history: {ex.Message}", simulated: ev.Simulated); }
                if (blocked is not null) Hold(recipe, trigger, ev, vars, who, blocked);
                else Enqueue(recipe, ev, vars, ev.Simulated);
                queued.Add(recipe.Id);
                FireShared(snap, recipe, trigger, ev, vars, queued);
                // Its other commands may be shared too, even though this recipe runs once.
                RunShared(snap, recipe, trigger, ev, queued);
                break; // one run per recipe per event, even if several triggers match
            }
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// The shared commands of a recipe that is off, or whose run came from another trigger: each one that
    /// matches and passes its own checks (who can use it, its cooldown) runs the recipes that share it.
    /// </summary>
    void RunShared(Snapshot snap, Recipe recipe, Trigger? done, ShowEvent ev, HashSet<string> queued)
    {
        if (snap.Shared.Count == 0) return;
        foreach (var trigger in recipe.Triggers)
        {
            if (ReferenceEquals(trigger, done) || trigger.Kind != TriggerKind.Command || trigger.SharesCommand
                || trigger.Options?.Id is not { Length: > 0 } id || !snap.Shared.ContainsKey(id)) continue;
            var result = TriggerMatcher.Match(trigger, ev, Chat.BotLogins);
            if (result.Verdict != TriggerMatcher.Verdict.Match) continue;
            if (ModeOff(recipe, trigger, ev, ev.Actor?.Login ?? ev.Source)) continue;
            if (trigger.Options?.Allows(ev.Actor, Groups) == false) continue;
            // The command's own rules hold for the recipes that share it, even with its own recipe turned off.
            if (trigger.OnlyLive && IsLive?.Invoke() == false) continue;
            if (RuleReason(recipe, trigger, ev, result.Hit, out var seen) is not null) continue;
            if (!PassCooldowns(recipe, trigger, ev, out var wait, withRecipe: false)) { TellCooldown(recipe, trigger, ev, wait); continue; }
            Fired(recipe, trigger, ev, seen);
            var vars = TriggerMatcher.BuildVars(ev, trigger, result.Hit);
            try { Count(recipe.Id, trigger, ev, vars, ev.Simulated && (ev.Practice || !SimulationsAffectStats)); }
            catch (Exception ex) { Activity.Error("recipe", $"{recipe.Name}: cannot update command counters: {ex.Message}", simulated: ev.Simulated); continue; }
            FireShared(snap, recipe, trigger, ev, vars, queued);
        }
    }

    /// <summary>Runs every recipe that shares this command, with the command's variables. Each runs once per event.</summary>
    void FireShared(Snapshot snap, Recipe owner, Trigger command, ShowEvent ev, Dictionary<string, object?> vars, HashSet<string> queued)
    {
        if (command.Kind != TriggerKind.Command || command.Options?.Id is not { Length: > 0 } id || !snap.Shared.TryGetValue(id, out var sharing)) return;
        foreach (var (recipe, link) in sharing)
        {
            if (!recipe.Enabled || !link.Enabled || recipe.Id == owner.Id || !queued.Add(recipe.Id)) continue;
            if (!PassCooldowns(recipe, link, ev, out var wait))
            {
                if (recipe.LogSkips) Activity.Info("recipe.skip", $"{recipe.Name}: skipped for {ev.Actor?.Login ?? ev.Source}, on cooldown for {wait.TotalSeconds:0}s more.", data: SkipData(recipe, ev), simulated: ev.Simulated);
                continue;
            }
            try { RecipeMatched?.Invoke(recipe, link, ev); }
            catch (Exception ex) { Activity.Error("recipe", $"{recipe.Name}: could not note this run in viewer history: {ex.Message}", simulated: ev.Simulated); }
            Enqueue(recipe, ev, new Dictionary<string, object?>(vars, StringComparer.OrdinalIgnoreCase), ev.Simulated);
        }
    }

    /// <summary>
    /// True when the stream mode turns this command off. Always said in Activity, so a command that did
    /// nothing in a mode is never a mystery, and the mode's reply (if any) goes to chat.
    /// </summary>
    bool ModeOff(Recipe recipe, Trigger trigger, ShowEvent ev, string who)
    {
        var why = RecipeOff?.Invoke(recipe);
        if (why is not null && trigger.Kind != TriggerKind.Command)
        {
            // Not a command: nobody asked, so no reply. Log skips off keeps a busy trigger quiet.
            if (recipe.LogSkips) Activity.Info("recipe.skip", $"{recipe.Name}: skipped for {who}. {why}", data: SkipData(recipe, ev), simulated: ev.Simulated);
            return true;
        }
        if (trigger.Kind != TriggerKind.Command || (why ??= CommandOff?.Invoke(trigger)) is null) return false;
        Activity.Info("recipe.skip", $"{recipe.Name}: skipped for {who}. {why}", data: SkipData(recipe, ev), simulated: ev.Simulated);
        if (CommandOffReply?.Invoke() is { Length: > 0 } reply)
            _ = SayOffAsync(recipe, ev, reply);
        return true;
    }

    async Task SayOffAsync(Recipe recipe, ShowEvent ev, string reply)
    {
        try
        {
            var result = await Chat.SendAsync(ev.Source, ev.Channel ?? "", reply, replyTo: ev.Simulated ? null : ev.Id, simulated: ev.Simulated).ConfigureAwait(false);
            if (!result.Ok) Activity.Warn("recipe", $"{recipe.Name}: could not say the mode's reply in chat: {result.Error}", simulated: ev.Simulated);
        }
        catch (Exception ex) { Activity.Error("recipe", $"{recipe.Name}: could not say the mode's reply in chat: {ex.Message}", simulated: ev.Simulated); }
    }

    /// <summary>A trigger matched and the recipe is about to be queued for this event. Viewer history listens.</summary>
    public event Action<Recipe, Trigger, ShowEvent>? RecipeMatched;

    /// <summary>A command was used while its recipe was on cooldown (the Command Cooldown trigger).</summary>
    public event Action<ShowEvent>? CommandCooldown;

    void TellCooldown(Recipe recipe, Trigger trigger, ShowEvent ev, TimeSpan wait)
    {
        if (CommandCooldown is not { } handler) return;
        var left = (int)Math.Ceiling(wait.TotalSeconds);
        handler(new ShowEvent
        {
            Source = "cuetra",
            Type = "commands.command-cooldown",
            Actor = ev.Actor,
            Channel = ev.Channel,
            Text = ev.Text,
            Simulated = ev.Simulated,
            Practice = ev.Practice,
            Data = new Dictionary<string, object?>
            {
                ["command"] = trigger.Command, ["commandId"] = recipe.Id, ["commandSource"] = ev.Source, ["commandType"] = "chat",
                ["cooldownLeft"] = left, ["recipeName"] = recipe.Name,
            },
        });
    }

    static Dictionary<string, object?> SkipData(Recipe recipe, ShowEvent ev) => new() { ["eventId"] = ev.Id, ["recipeId"] = recipe.Id };

    /// <summary>Runs a recipe now (Test button, Stream Deck, API) and waits for it to finish. Ignores cooldowns.</summary>
    /// <summary>
    /// Runs this one recipe, simulated, as if the scenario happened: same variables a real trigger
    /// would set (%user%, %input0%, %viewers%...), plus the scenario's own.
    /// </summary>
    /// <summary>Runs one recipe with a made-up event. forReal: steps really run, so a send posts and a pin pins.</summary>
    public Task<RunResult> SimulateAsync(string recipeId, SimScenario scenario, bool forReal = false)
    {
        var recipe = Find(recipeId);
        if (recipe is null)
            return Task.FromResult(new RunResult("", recipeId, false, false, $"No recipe with id '{recipeId}' is loaded.", TimeSpan.Zero, 0));
        var ev = Simulation.EventFor(scenario);
        if (forReal) ev = ForReal(ev);
        // Use live command matching for simulated input too.
        var first = ev.Text is { } t ? TriggerMatcher.FirstWord(t.Trim()) : "";
        var command = recipe.Triggers.FirstOrDefault(tr => tr.Kind == TriggerKind.Command
            && CommandMatching.Find(tr, ev.Text ?? "") != null);
        var hint = command ?? (first.StartsWith('!') ? new Trigger { Kind = TriggerKind.Command } : null);
        var vars = Count(recipeId, command, ev, TriggerMatcher.BuildVars(ev, hint), !forReal);
        foreach (var (k, v) in scenario.Args) if (!string.IsNullOrWhiteSpace(k)) vars[k.Trim().Trim('%')] = v;
        if (forReal) { SayRunningForReal(recipe); return RunAsync(recipeId, vars, ev, simulated: false); }
        return RunAsync(recipeId, vars, ev, simulated: true, simulateLocal: true);
    }

    /// <summary>Runs this one recipe, simulated, as if this trigger of it just fired.</summary>
    public Task<RunResult> SimulateTriggerAsync(string recipeId, Trigger trigger, bool forReal = false)
    {
        var ev = Simulation.EventFor(trigger);
        if (forReal) ev = ForReal(ev);
        var vars = Count(recipeId, trigger, ev, TriggerMatcher.BuildVars(ev, trigger), !forReal);
        if (Find(recipeId) is { } r && RecipeStates.HasStates(r)) vars[RecipeStates.DoVariable] = string.IsNullOrWhiteSpace(trigger.Does) ? RecipeStates.DefaultDoes(r.Type) : trigger.Does.Trim();
        if (forReal && Find(recipeId) is { } real) { SayRunningForReal(real); return RunAsync(recipeId, vars, ev, simulated: false); }
        return RunAsync(recipeId, vars, ev, simulated: true, simulateLocal: true);
    }

    /// <summary>
    /// A test run of steps that are not saved yet, like the code in an open editor: always simulated,
    /// left out of Run History, on its own so it never waits behind a queue.
    /// </summary>
    public Task<RunResult> TestAsync(string name, IReadOnlyList<Step> steps, Dictionary<string, object?>? vars = null) =>
        RunStepsAsync(name, steps, vars, simulated: true);

    /// <summary>
    /// Runs steps that belong to no recipe, like a /title typed in the Chat window: left out of Run
    /// History, on its own so it never waits behind a queue. Activity still shows it.
    /// </summary>
    public Task<RunResult> RunStepsAsync(string name, IReadOnlyList<Step> steps, Dictionary<string, object?>? vars, bool simulated)
    {
        var recipe = new Recipe { Id = (simulated ? "test-" : "chat-") + Guid.NewGuid().ToString("n")[..8], Name = name, Steps = steps.ToList(), ExcludeFromHistory = true, AlwaysRun = true };
        var bag = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["eventType"] = EventTypes.Manual, ["simulated"] = simulated };
        if (vars is not null) foreach (var kv in vars) bag[kv.Key] = kv.Value;
        var key = Interlocked.Increment(ref _runCounter);
        var runId = Guid.NewGuid().ToString("n")[..12];
        bag["runId"] = runId;
        bag["recipeName"] = name;
        var tcs = new TaskCompletionSource<RunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _inFlight[key] = tcs.Task;
        _ = tcs.Task.ContinueWith(_ => _inFlight.TryRemove(key, out Task? _), TaskScheduler.Default);
        _ = Task.Run(() => ExecuteRunAsync(new QueuedRun(runId, recipe, null, bag, simulated, tcs)));
        return tcs.Task;
    }

    public Task<RunResult> RunAsync(string recipeId, Dictionary<string, object?>? vars = null, ShowEvent? ev = null, bool simulated = false, bool simulateLocal = false)
    {
        var recipe = Find(recipeId);
        if (recipe is null)
            return Task.FromResult(new RunResult("", recipeId, false, false, $"No recipe with id '{recipeId}'.", TimeSpan.Zero, 0));

        var bag = ev is null
            ? new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["eventType"] = EventTypes.Manual, ["simulated"] = simulated }
            : TriggerMatcher.BuildVars(ev, null);
        if (vars is not null) foreach (var kv in vars) bag[kv.Key] = kv.Value;
        return Enqueue(recipe, ev, bag, simulated, simulateLocal);
    }

    /// <summary>Waits until every queued and running recipe has finished. For tests and clean shutdown.</summary>
    public async Task DrainAsync()
    {
        while (!_inFlight.IsEmpty)
            await Task.WhenAll(_inFlight.Values.ToArray()).ConfigureAwait(false);
    }

    /// <summary>Where a command's own cooldown is kept, apart from its recipe's.</summary>
    static string CommandCooldownKey(string recipeId, Trigger t) => "command|" + CounterKey(recipeId, t);

    /// <summary>
    /// Checks the recipe's cooldown and, for a command, the command's own, then stamps both only when
    /// both pass, so a command on cooldown never uses up its recipe's cooldown (or the other way round).
    /// </summary>
    bool PassCooldowns(Recipe recipe, Trigger trigger, ShowEvent ev, out TimeSpan wait, bool withRecipe = true)
    {
        wait = TimeSpan.Zero;
        var checks = new List<(string Key, Cooldown Cd)>(2);
        void Add(string key, Cooldown? cd)
        {
            if (cd is null || (cd.GlobalSeconds <= 0 && cd.UserSeconds <= 0)) return;
            if (cd.ModsBypass && ev.Actor is { } a && (a.HasRole(Roles.Moderator) || a.HasRole(Roles.Broadcaster))) return;
            checks.Add((key, cd));
        }
        if (withRecipe) Add(recipe.Id, recipe.Cooldown);
        if (trigger.Kind == TriggerKind.Command && !trigger.SharesCommand) Add(CommandCooldownKey(recipe.Id, trigger), trigger.Cooldown);
        else if (trigger.Kind != TriggerKind.Command) Add($"trigger|{recipe.Id}:{recipe.Triggers.IndexOf(trigger)}", trigger.Cooldown);
        if (checks.Count == 0) return true;

        var now = _time.GetUtcNow();
        var viewer = ev.Actor is null ? null : $"{ev.Actor.Platform}:{ev.Actor.UserId}";
        lock (_cooldownGate)
        {
            foreach (var (key, cd) in checks)
            {
                if (cd.GlobalSeconds > 0 && _globalCooldown.TryGetValue(key, out var g) && now < g && g - now > wait) wait = g - now;
                if (cd.UserSeconds > 0 && viewer is not null && _userCooldown.TryGetValue((key, viewer), out var u) && now < u && u - now > wait) wait = u - now;
            }
            if (wait > TimeSpan.Zero) return false;
            // Stamp inside the lock so two messages in the same instant cannot both pass.
            foreach (var (key, cd) in checks)
            {
                if (cd.GlobalSeconds > 0) _globalCooldown[key] = now.AddSeconds(cd.GlobalSeconds);
                if (cd.UserSeconds > 0 && viewer is not null) _userCooldown[(key, viewer)] = now.AddSeconds(cd.UserSeconds);
            }
            return true;
        }
    }

    Task<RunResult> Enqueue(Recipe recipe, ShowEvent? ev, Dictionary<string, object?> vars, bool simulated, bool simulateLocal = false)
    {
        // Every run of a recipe passes here, so one set off by a simulated event or viewer is a simulation, whoever started it.
        if (ev is { Simulated: false } && Simulation.IsSimulated(ev.Actor)) ev = ev with { Simulated = true, Practice = true };
        // So is one that a run from simulated chat asks for, with or without an event.
        if (PracticeScope.Current is not null && ev is not { Practice: true })
            ev = (ev ?? new ShowEvent { Source = QuickActions.Source, Type = EventTypes.Manual }) with { Simulated = true, Practice = true };
        if (ev is { Simulated: true }) vars["simulated"] = simulated = true;
        var runId = Guid.NewGuid().ToString("n")[..12];
        vars["runId"] = runId;
        vars["recipeName"] = recipe.Name;
        var tcs = new TaskCompletionSource<RunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var work = new QueuedRun(runId, recipe, ev, vars, simulated, tcs)
        {
            // Set off by a run that has just been stopped: this one stops too.
            Practice = ev?.Practice == true ? PracticeScope.Current?.Token ?? Volatile.Read(ref _practice).Token : default,
            SimulateLocal = simulateLocal && ev is not { Practice: true },
        };
        if (!recipe.ExcludeFromHistory)
        {
            var inputs = new Dictionary<string, object?>(vars, StringComparer.OrdinalIgnoreCase);
            var recipeId = recipe.Id;
            History.Queued(new RunRecord(runId, recipe.Id, recipe.Name, recipe.Queue, RunState.Queued,
                vars.GetValueOrDefault("userName")?.ToString(), simulated, _time.GetUtcNow(), null, null, 0, null, ev?.Id)
                { Queued = RunHistory.Capture(inputs) }, () =>
            {
                if (Find(recipeId) is not { Enabled: true } current)
                {
                    Activity.Error("recipe", $"Cannot requeue {recipeId}: recipe is missing or disabled.", simulated: simulated);
                    return;
                }
                _ = Enqueue(current, ev, new(inputs, StringComparer.OrdinalIgnoreCase), simulated, simulateLocal);
            });
        }

        var key = Interlocked.Increment(ref _runCounter);
        _inFlight[key] = tcs.Task;
        // From here until it ends, the block list sees it. Test runs and chat commands are left out.
        if (!recipe.ExcludeFromHistory) _live[runId] = new LiveRun(runId, recipe, simulated);
        _ = tcs.Task.ContinueWith(finished =>
        {
            _inFlight.TryRemove(key, out Task? _);
            if (_live.TryRemove(runId, out LiveRun? _)) ReleaseHeld();
        }, TaskScheduler.Default);

        var paused = _paused.TryGetValue(recipe.Queue, out var gate);
        if (paused && !recipe.AlwaysRun)
        {
            var held = false;
            var full = false;
            var limit = QueueFor(recipe.Queue).WaitingLimit;
            lock (gate!)
            {
                if (!gate.Released)
                {
                    if (gate.Held.Count >= limit) full = true;
                    else { gate.Held.Add(work); held = true; }
                }
            }
            if (full)
            {
                TurnAway(work, limit == 0
                    ? $"{recipe.Name} was skipped: queue '{recipe.Queue}' is paused and lets no runs wait."
                    : $"{recipe.Name} was turned away: queue '{recipe.Queue}' is paused and already holds {limit} waiting runs, its limit. Resume the queue, or raise \"maxWaiting\" for it in Recipes/_queues.json.");
                return tcs.Task;
            }
            if (held)
            {
                Activity.Info("queue", $"{recipe.Name} is waiting: queue '{recipe.Queue}' is paused.", runId, simulated: simulated);
                return tcs.Task;
            }
        }
        // Always Run on a paused blocking queue skips the line instead of waiting behind it.
        Dispatch(work, bypassBlocking: paused && recipe.AlwaysRun);
        return tcs.Task;
    }

    /// <summary>The block list holds this run back: it waits until nothing on the list is going, at most <see cref="TriggerBlocks.MaxWait"/>.</summary>
    void Hold(Recipe recipe, Trigger trigger, ShowEvent ev, Dictionary<string, object?> vars, string who, string why)
    {
        lock (_heldGate)
        {
            if (_held.Count(h => h.Recipe.Id == recipe.Id) >= TriggerBlocks.MaxWaitingPerRecipe)
            {
                Activity.Info("recipe.skip", $"{recipe.Name}: skipped for {who}, {why} and {TriggerBlocks.MaxWaitingPerRecipe} runs already wait for it to end.", data: SkipData(recipe, ev), simulated: ev.Simulated);
                return;
            }
            _held.Add(new HeldRun(recipe, trigger, ev, vars, who, _time.GetUtcNow(), why));
            // A blocker that is not a run (the alert overlay) ends on its own, so look again every second.
            _heldTimer ??= _time.CreateTimer(_ => ReleaseHeld(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        }
        Activity.Info("recipe", $"{recipe.Name}: waiting for {who}, {why}. It runs when that ends.", data: SkipData(recipe, ev), simulated: ev.Simulated);
    }

    /// <summary>Starts every held run whose block list is clear now, in the order they came. Drops ones that waited too long.</summary>
    internal void ReleaseHeld()
    {
        while (true)
        {
            HeldRun? go = null;
            var dropped = new List<HeldRun>();
            lock (_heldGate)
            {
                var now = _time.GetUtcNow();
                for (var i = 0; i < _held.Count; i++)
                {
                    var h = _held[i];
                    if (now - h.Since > TriggerBlocks.MaxWait) { dropped.Add(h); _held.RemoveAt(i--); continue; }
                    if (TriggerBlocks.Reason(h.Trigger, h.Recipe, _live.Values, h.Event.Simulated, AlertShowing?.Invoke() == true) is null)
                    {
                        go = h;
                        _held.RemoveAt(i);
                        break;
                    }
                }
                if (_held.Count == 0) { _heldTimer?.Dispose(); _heldTimer = null; }
            }
            foreach (var d in dropped)
                Activity.Info("recipe.skip", $"{d.Recipe.Name}: dropped for {d.Who}, it waited {TriggerBlocks.MaxWait.TotalMinutes:0} minutes and {d.Why}.", data: SkipData(d.Recipe, d.Event), simulated: d.Event.Simulated);
            if (go is null) return;
            if (Find(go.Recipe.Id) is not { Enabled: true } current)
            {
                Activity.Info("recipe.skip", $"{go.Recipe.Name}: dropped for {go.Who}, it was turned off or deleted while it waited.", simulated: go.Event.Simulated);
                continue;
            }
            Activity.Info("recipe", $"{current.Name}: what held it back has ended, running now for {go.Who}.", simulated: go.Event.Simulated);
            // Enqueue marks it live at once, so the next held run sees it before it starts.
            Enqueue(current, go.Event, go.Vars, go.Event.Simulated);
        }
    }

    /// <summary>The queue's settings, or the defaults for a queue that _queues.json does not list.</summary>
    QueueDefinition QueueFor(string name)
    {
        var def = _snapshot.Queues.GetValueOrDefault(name) ?? new QueueDefinition { Name = name };
        return _blocking.TryGetValue(name, out var blocking) && blocking != def.Blocking
            ? new QueueDefinition { Name = def.Name, Blocking = blocking, MaxRunning = def.MaxRunning, MaxWaiting = def.MaxWaiting }
            : def;
    }

    // Blocking set by a step while Cuetra runs. _queues.json keeps its own setting for the next start.
    readonly ConcurrentDictionary<string, bool> _blocking = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a queue runs one recipe at a time right now, counting a change made by a step.</summary>
    public bool IsBlocking(string queue) => QueueFor(queue).Blocking;

    /// <summary>
    /// Makes a queue blocking (one run at a time) or not until Cuetra closes. Runs already going
    /// finish; the change decides how the next ones start.
    /// </summary>
    public void SetBlocking(string queue, bool blocking)
    {
        _blocking[queue] = blocking;
        // Runs that waited only because the queue was one-at-a-time may start now.
        if (!blocking && _lanes.TryGetValue(queue, out var lane) && !_paused.ContainsKey(queue)) lane.Fill(QueueFor(queue).RunningLimit);
        Activity.Info("queue", $"Queue '{queue}' now runs {(blocking ? "one recipe at a time" : "recipes side by side")} until Cuetra closes. Its saved setting is unchanged.");
        try { QueuesChanged?.Invoke(); } catch { }
    }

    /// <summary>How many runs wait on a queue: for their turn, or for the queue to be resumed.</summary>
    public int WaitingCount(string queue)
    {
        var count = _lanes.TryGetValue(queue, out var lane) ? lane.WaitingCount : 0;
        if (_paused.TryGetValue(queue, out var gate)) lock (gate) count += gate.Held.Count;
        return count;
    }

    /// <summary>How many runs on a queue are going right now.</summary>
    public int RunningCount(string queue) => _lanes.TryGetValue(queue, out var lane) ? lane.RunningCount : 0;

    /// <summary>Drops every run waiting on a queue. Runs already going finish. Returns how many were dropped.</summary>
    public int ClearQueue(string queue)
    {
        var dropped = new List<QueuedRun>();
        if (_lanes.TryGetValue(queue, out var lane)) dropped.AddRange(lane.TakeAll());
        if (_paused.TryGetValue(queue, out var gate)) lock (gate) { dropped.AddRange(gate.Held); gate.Held.Clear(); }
        foreach (var run in dropped)
        {
            var why = $"{run.Recipe.Name} did not run: queue '{queue}' was cleared while it waited.";
            if (!run.Recipe.ExcludeFromHistory) History.TurnedAway(run.RunId, _time.GetUtcNow(), why);
            run.Completion.TrySetResult(new RunResult(run.RunId, run.Recipe.Id, false, false, why, TimeSpan.Zero, 0));
        }
        if (dropped.Count > 0) Activity.Info("queue", $"Cleared queue '{queue}': {dropped.Count} waiting run(s) dropped.");
        return dropped.Count;
    }

    /// <summary>Puts the runs waiting on a queue in a random order. Returns how many there are.</summary>
    public int ShuffleQueue(string queue)
    {
        var count = _lanes.TryGetValue(queue, out var lane) ? lane.Shuffle(Rng) : 0;
        if (_paused.TryGetValue(queue, out var gate))
            lock (gate)
            {
                Shuffle(gate.Held, Rng);
                count += gate.Held.Count;
            }
        return count;
    }

    internal static void Shuffle<T>(List<T> items, Random rng)
    {
        lock (rng)
            for (var i = items.Count - 1; i > 0; i--)
            {
                var j = rng.Next(i + 1);
                (items[i], items[j]) = (items[j], items[i]);
            }
    }

    /// <summary>
    /// Starts one waiting run right away, without waiting for its turn or for a paused queue: the
    /// next in line, or one at random. Returns its recipe's name, or null when nothing waits.
    /// </summary>
    public string? ForceNext(string queue, bool random)
    {
        QueuedRun? run = _lanes.TryGetValue(queue, out var lane) ? lane.TakeOne(random ? Rng : null) : null;
        if (run is null && _paused.TryGetValue(queue, out var gate))
            lock (gate)
                if (gate.Held.Count > 0)
                {
                    int i;
                    if (random) lock (Rng) i = Rng.Next(gate.Held.Count);
                    else i = 0;
                    run = gate.Held[i];
                    gate.Held.RemoveAt(i);
                }
        if (run is null) return null;
        Activity.Info("queue", $"{run.Recipe.Name} starts now, ahead of queue '{queue}'.", run.RunId, simulated: run.Simulated);
        _ = Task.Run(() => ExecuteRunAsync(run));
        return run.Recipe.Name;
    }

    void Dispatch(QueuedRun work, bool bypassBlocking)
    {
        var recipe = work.Recipe;
        if (bypassBlocking)
        {
            _ = Task.Run(() => ExecuteRunAsync(work));
            return;
        }
        var def = QueueFor(recipe.Queue);
        var lane = _lanes.GetOrAdd(recipe.Queue, name => new Lane(name, this));
        var posted = lane.Post(work, def.RunningLimit, def.WaitingLimit, out var position, out var running);
        if (posted == Lane.Posted.Full)
        {
            var limit = def.WaitingLimit;
            TurnAway(work, limit == 0
                ? $"{recipe.Name} was skipped: queue '{recipe.Queue}' is busy and lets no runs wait."
                : $"{recipe.Name} was turned away: queue '{recipe.Queue}' already has {limit} runs waiting, its limit. Check what is holding the queue up (a long wait step, or a flood of events), or raise \"maxWaiting\" for it in Recipes/_queues.json.");
        }
        else if (def.Blocking)
            Activity.Info("queue", $"{recipe.Name} queued on '{recipe.Queue}' (position {position}).", work.RunId, simulated: work.Simulated);
        else if (posted == Lane.Posted.Waiting)
            Activity.Info("queue", $"{recipe.Name} is waiting its turn on '{recipe.Queue}': {running} runs are already going, its limit (position {position}).", work.RunId, simulated: work.Simulated);
    }

    /// <summary>
    /// Finishes a run that never started because its queue was full. Activity gets one warning per
    /// queue every 10 seconds, with a count of the rest, so a flood cannot drown the log.
    /// </summary>
    void TurnAway(QueuedRun work, string why)
    {
        if (!work.Recipe.ExcludeFromHistory) History.TurnedAway(work.RunId, _time.GetUtcNow(), why);
        work.Completion.TrySetResult(new RunResult(work.RunId, work.Recipe.Id, false, false, why, TimeSpan.Zero, 0));
        var now = _time.GetUtcNow();
        int since;
        lock (_turnedAwayNotes)
        {
            var queue = work.Recipe.Queue;
            if (_turnedAwayNotes.TryGetValue(queue, out var note) && now - note.At < TurnedAwayNoteEvery)
            {
                _turnedAwayNotes[queue] = (note.At, note.Since + 1);
                return;
            }
            since = note.Since;
            _turnedAwayNotes[queue] = (now, 0);
        }
        Activity.Warn("queue", since > 0 ? $"{why} ({since} more run(s) on this queue were turned away since the last note.)" : why,
            work.RunId, simulated: work.Simulated);
    }

    internal static readonly TimeSpan TurnedAwayNoteEvery = TimeSpan.FromSeconds(10);

    /// <summary>A recipe's own steps, honoring Random (one step) and Concurrent (all at once). A recipe with states runs its new state's steps.</summary>
    async Task<StepOutcome> RunRecipeStepsAsync(Recipe recipe, RunContext ctx)
    {
        if (recipe.Type == RecipeType.Timeline) return await RunTimelineAsync(recipe, ctx).ConfigureAwait(false);
        if (recipe.Type == RecipeType.Counter) return await RunCounterAsync(recipe, ctx).ConfigureAwait(false);
        if (recipe.Type == RecipeType.Deck)
        {
            if (DrawFromDeck(recipe, ctx) is not { } card) return StepOutcome.Continue;
            return await RunStepListAsync(recipe, card, ctx).ConfigureAwait(false);
        }
        if (recipe.Type == RecipeType.Variants) return await RunStepListAsync(recipe, PickVariant(recipe, ctx), ctx).ConfigureAwait(false);
        if (recipe.Type == RecipeType.Router)
        {
            if (PickCase(recipe, ctx) is not { } chosen) return StepOutcome.Continue;
            return await RunStepListAsync(recipe, chosen, ctx).ConfigureAwait(false);
        }
        if (RecipeStates.HasStates(recipe))
        {
            if (EnterState(recipe, ctx) is not { } entered) return StepOutcome.Continue;
            return await RunStepListAsync(recipe, entered, ctx).ConfigureAwait(false);
        }
        return await RunStepListAsync(recipe, recipe.Steps, ctx).ConfigureAwait(false);
    }

    /// <summary>One of the steps at random, by weight: weight 2 is twice as likely as weight 1. Returns its index.</summary>
    internal int PickWeighted(IReadOnlyList<Step> steps)
    {
        var total = steps.Sum(s => (long)Math.Max(1, s.Weight));
        var rng = Rng;
        long ticket;
        lock (rng) ticket = total <= int.MaxValue ? rng.Next((int)total) : rng.NextInt64(total);
        var pick = 0;
        while ((ticket -= Math.Max(1, steps[pick].Weight)) >= 0) pick++;
        return pick;
    }

    async Task<StepOutcome> RunStepListAsync(Recipe recipe, List<Step> all, RunContext ctx)
    {
        var steps = all.Where(s => s.Enabled).ToList();
        if (recipe.Random && steps.Count > 0)
        {
            var pick = PickWeighted(steps);
            Activity.Info("recipe", $"{recipe.Name}: picked step {pick + 1} of {steps.Count} at random ({steps[pick].Kind}).", ctx.RunId, simulated: ctx.Simulated);
            steps = new List<Step> { steps[pick] };
        }
        if (!recipe.Concurrent || steps.Count < 2) return await ExecuteStepsAsync(steps, ctx).ConfigureAwait(false);

        // Each step gets its own copy of the variables, so steps running side by side cannot trip over each other.
        var branches = steps.Select(step => new RunContext(ctx.RunId, recipe, ctx.Event,
            new Dictionary<string, object?>(ctx.Vars, StringComparer.OrdinalIgnoreCase), ctx.SimulatedRun, ctx.Depth, this, ctx.CancellationToken, ctx.SimulateLocal)).ToList();
        try
        {
            await Task.WhenAll(steps.Select((step, i) => Task.Run(() => ExecuteStepsAsync(new[] { step }, branches[i])))).ConfigureAwait(false);
        }
        catch
        {
            ctx.FailedAt ??= branches.Select(b => b.FailedAt).FirstOrDefault(f => f is not null);
            throw;
        }
        finally
        {
            ctx.StepsRun += branches.Sum(b => b.StepsRun);
        }
        return StepOutcome.Continue;
    }

    static readonly AsyncLocal<ShowEvent?> Cause = new();
    /// <summary>
    /// The event that started the run this code is part of, or null outside a run. Whatever a run changes (a
    /// variable, say) can tell it came from that run, however the run was queued.
    /// </summary>
    public static ShowEvent? CurrentCause => Cause.Value;

    internal async Task ExecuteRunAsync(QueuedRun run)
    {
        Cause.Value = run.Event;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token, run.Practice);
        // A timeline waits for its cues, so it gets its last cue's time on top of the usual limit.
        timeout.CancelAfter(run.Recipe.Type == RecipeType.Timeline && run.Recipe.States is { Count: > 0 } cues
            ? RunTimeout + TimeSpan.FromSeconds(Math.Clamp(cues.Max(c => c.At ?? 0), 0, RecipeStates.MaxCueSeconds))
            : RunTimeout);
        var ctx = new RunContext(run.RunId, run.Recipe, run.Event, run.Vars, run.Simulated, 0, this, timeout.Token, run.SimulateLocal) { LetQueueMoveOn = run.LetNextGo };
        PracticeScope? practice = null;
        if (ctx.Practice) practice = PracticeScope.Enter(run.Practice); else PracticeScope.Leave();
        var sw = Stopwatch.StartNew();
        var history = !run.Recipe.ExcludeFromHistory;
        if (history) History.Started(run.RunId, _time.GetUtcNow());
        var who = run.Vars.GetValueOrDefault("userName") is { } u ? $" for {u}" : "";
        Activity.Info("recipe", $"Run {run.Recipe.Name}{who}", run.RunId, new Dictionary<string, object?> { ["recipeId"] = run.Recipe.Id }, run.Simulated);

        RunResult result;
        try
        {
            var outcome = await RunRecipeStepsAsync(run.Recipe, ctx).ConfigureAwait(false);
            result = new RunResult(run.RunId, run.Recipe.Id, true, outcome == StepOutcome.Stop, null, sw.Elapsed, ctx.StepsRun);
            if (history) History.Finished(run.RunId, outcome == StepOutcome.Stop ? RunState.Stopped : RunState.Completed, _time.GetUtcNow(), ctx.StepsRun, null, RunHistory.Capture(ctx.Vars));
            // A new recipe starts empty: say so, so a quick action or command that does nothing is not a mystery.
            var empty = run.Recipe.Steps.Count == 0 && !RecipeStates.HasStates(run.Recipe);
            Activity.Info("recipe", empty
                ? $"Done {run.Recipe.Name}: it has no steps yet, so nothing happened. Add steps to make it do something."
                : $"Done {run.Recipe.Name} in {sw.ElapsedMilliseconds} ms ({ctx.StepsRun} steps{(outcome == StepOutcome.Stop ? ", stopped" : "")})", run.RunId, simulated: run.Simulated);
            ClearFailure(run.Recipe.Id);
        }
        catch (OperationCanceledException) when (run.Practice.IsCancellationRequested && !_shutdown.IsCancellationRequested)
        {
            const string why = "Simulate chat was turned off";
            result = new RunResult(run.RunId, run.Recipe.Id, true, true, null, sw.Elapsed, ctx.StepsRun);
            if (history) History.Finished(run.RunId, RunState.Cancelled, _time.GetUtcNow(), ctx.StepsRun, why + ".", RunHistory.Capture(ctx.Vars));
            Activity.Info("recipe", $"{run.Recipe.Name} stopped because {why}.", run.RunId, simulated: run.Simulated);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            var why = _shutdown.IsCancellationRequested ? "Cuetra is shutting down" : $"it ran longer than {RunTimeout.TotalSeconds:0}s";
            result = new RunResult(run.RunId, run.Recipe.Id, false, false, $"Cancelled because {why}.", sw.Elapsed, ctx.StepsRun);
            if (history) History.Finished(run.RunId, RunState.Cancelled, _time.GetUtcNow(), ctx.StepsRun, result.Error, RunHistory.Capture(ctx.Vars));
            Activity.Error("recipe", $"{run.Recipe.Name} cancelled because {why}.", run.RunId, simulated: run.Simulated);
        }
        catch (Exception ex)
        {
            var msg = ex is StepException ? ex.Message : $"{ex.GetType().Name}: {ex.Message}";
            result = new RunResult(run.RunId, run.Recipe.Id, false, false, msg, sw.Elapsed, ctx.StepsRun);
            if (history) History.Finished(run.RunId, RunState.Failed, _time.GetUtcNow(), ctx.StepsRun, msg, RunHistory.Capture(ctx.Vars));
            Activity.Error("recipe", $"{run.Recipe.Name} failed: {msg}", run.RunId, RecordFailure(run, ctx, msg), run.Simulated);
        }
        try { RunEnded?.Invoke(run.RunId, result.Success, result.Error); }
        catch (Exception ex) { Activity.Error("recipe", $"After {run.Recipe.Name} finished, cleaning up failed: {ex.Message}", run.RunId, simulated: run.Simulated); }
        practice?.Dispose();
        run.Completion.TrySetResult(result);
    }

    /// <summary>Raised when a run ends, before its caller hears: run id, whether it finished, and the error if not. Held points are kept or given back here.</summary>
    public event Action<string, bool, string?>? RunEnded;

    internal DateTimeOffset Now => _time.GetUtcNow();

    readonly ConcurrentDictionary<string, RecipeFailure> _failures = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The last failure of each recipe that has not run cleanly since. Keyed by recipe id.</summary>
    public IReadOnlyDictionary<string, RecipeFailure> Failures => _failures;

    /// <summary>Raised when a recipe fails, or a failed recipe runs cleanly again or is cleared.</summary>
    public event Action? FailuresChanged;

    public RecipeFailure? FailureOf(string recipeId) => _failures.GetValueOrDefault(recipeId);

    /// <summary>Forgets a recipe's last failure, for example after it was edited.</summary>
    public void ClearFailure(string recipeId)
    {
        if (_failures.TryRemove(recipeId, out _)) FailuresChanged?.Invoke();
    }

    /// <summary>
    /// Remembers which recipe and step failed, so the recipe list can mark it and Activity can
    /// jump to it. The recipe is the one holding the step: for a recipe run from another
    /// recipe, that is the inner one, because that is where the fix goes.
    /// </summary>
    IReadOnlyDictionary<string, object?> RecordFailure(QueuedRun run, RunContext ctx, string msg)
    {
        var where = ctx.FailedAt;
        var recipe = where?.Recipe ?? run.Recipe;
        var path = where is { } w ? StepPath.Find(w.Recipe.Steps, w.Step) : null;
        var title = where is { } f ? Catalog.Step(f.Step.Kind)?.Title ?? f.Step.Kind : null;
        _failures[recipe.Id] = new RecipeFailure(recipe.Id, recipe.Name, path, where?.Step.Kind, title, msg, _time.GetUtcNow(), run.RunId, run.Simulated);
        FailuresChanged?.Invoke();
        var data = new Dictionary<string, object?> { ["recipeId"] = recipe.Id };
        if (path is not null) { data["stepPath"] = path; data["stepKind"] = where!.Value.Step.Kind; }
        if (title is not null) data["stepTitle"] = title;
        return data;
    }

    /// <summary>Runs a list of steps in order. Used by recipes and by steps with children (if, group).</summary>
    public async Task<StepOutcome> ExecuteStepsAsync(IReadOnlyList<Step> steps, RunContext ctx)
    {
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            ctx.CancellationToken.ThrowIfCancellationRequested();
            if (!step.Enabled) continue;
            ctx.NextStep = steps.Skip(i + 1).FirstOrDefault(s => s.Enabled);

            StepOutcome outcome;
            try
            {
                var handler = _steps.Find(step.Kind) ?? throw new StepException($"Unknown step kind '{step.Kind}'.");
                ctx.StepsRun++;
                var ready = Cuetra.Core.Recipes.Steps.StepSettings.Resolve(step, ctx);
                outcome = ctx.Practice ? await PracticeAsync(handler, ready, ctx).ConfigureAwait(false)
                    : ctx.SimulateLocal ? await SimulateLocalAsync(handler, ready, ctx).ConfigureAwait(false)
                    : await handler.ExecuteAsync(ready, ctx).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The innermost step wins: steps inside an If / else or Group record first.
                ctx.FailedAt ??= (ctx.Recipe, step);
                throw;
            }
            if (outcome != StepOutcome.Continue) return outcome;
        }
        return StepOutcome.Continue;
    }

    /// <summary>
    /// One step of a Recipes Simulate run. What stays on this PC really happens. Everything else stays
    /// simulated, the same way it does today. No practice notes go to chat, and a scene change is not
    /// marked as practice.
    /// </summary>
    async Task<StepOutcome> SimulateLocalAsync(Cuetra.Core.Recipes.Steps.IStepHandler handler, Step step, RunContext ctx)
    {
        var was = ctx.ForReal;
        ctx.ForReal = PracticeSteps.For(step) == PracticeRule.ForReal;
        try { return await handler.ExecuteAsync(step, ctx).ConfigureAwait(false); }
        finally { ctx.ForReal = was; }
    }

    /// <summary>
    /// One step of a run set off from simulated chat. What stays on this PC really happens; for the rest, chat
    /// says what it would have done. Every such run goes through here, so this is where it is kept safe.
    /// </summary>
    async Task<StepOutcome> PracticeAsync(Cuetra.Core.Recipes.Steps.IStepHandler handler, Step step, RunContext ctx)
    {
        var rule = PracticeSteps.For(step);
        var outcome = StepOutcome.Continue;
        // A scene change comes back as an event of its own a moment later, outside this run.
        var app = rule == PracticeRule.ForReal && PracticeSteps.IsApp(step.Kind);
        void Echo() { if (app) Interlocked.Exchange(ref _appsPractice, Environment.TickCount64 + AppEchoMs); }
        Echo();
        // Put back after: Keyword sounds runs for real, but the steps inside it are each judged on their own.
        var was = ctx.ForReal;
        ctx.ForReal = rule == PracticeRule.ForReal;
        try { if (rule != PracticeRule.LeftOut) outcome = await handler.ExecuteAsync(step, ctx).ConfigureAwait(false); }
        finally { ctx.ForReal = was; Echo(); }
        if (rule is PracticeRule.ForReal or PracticeRule.Quiet) return outcome;
        PracticeSteps.Moderate(step, ctx);
        var note = PracticeSteps.Describe(step, ctx);
        if (PracticeScope.Current?.IsNew(note) != false)
        {
            Activity.Info("recipe", "[simulated] " + note, ctx.RunId, simulated: true);
            ctx.Chat.ShowNote(note, ctx.CancellationToken);
        }
        return outcome;
    }

    /// <summary>How long after a simulated click a change in OBS, Meld or Streamlabs Desktop counts as its doing. A slow transition takes a few seconds.</summary>
    const int AppEchoMs = 5000;
    long _appsPractice;

    ShowEvent AppEcho(ShowEvent ev) =>
        !ev.Simulated && ev.Source is "obs" or "meld" or "slobs" && !ev.Type.StartsWith("streaming-", StringComparison.Ordinal) && Environment.TickCount64 < Interlocked.Read(ref _appsPractice)
            ? ev with { Simulated = true, Practice = true } : ev;

    CancellationTokenSource _practice = new();

    /// <summary>Ends every run set off from simulated chat, running or waiting. Called when Simulate chat is turned off.</summary>
    public void StopPractice() => Interlocked.Exchange(ref _practice, new CancellationTokenSource()).Cancel();

    /// <summary>
    /// Queues the voice that follows a waited Play sound, so it is made while the sound plays.
    /// A problem here is left for the Speak step, which reports it after the sound.
    /// </summary>
    internal async Task PrepareNextVoiceAsync(RunContext ctx)
    {
        var next = ctx.NextStep;
        if (ctx.Simulated || next is null) return;   // a run from simulated chat does speak: Play sound, which calls this, runs for real there
        if (next.Kind is not ("tts.speak" or "tts.read-chat")) return;
        var handler = _steps.Find(next.Kind);
        if (handler is null) return;
        ctx.QueueSpeechOnly = true;
        try { await handler.ExecuteAsync(Cuetra.Core.Recipes.Steps.StepSettings.Resolve(next, ctx), ctx).ConfigureAwait(false); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ctx.QueuedSpeech = null;
        }
        finally { ctx.QueueSpeechOnly = false; }
    }

    internal async Task RunInlineAsync(string recipeId, RunContext parent, string? does = null, bool mustHaveStates = false)
    {
        if (parent.Depth >= MaxInlineDepth)
            throw new StepException($"run: recipes are nested more than {MaxInlineDepth} deep. Check for a recipe that runs itself.");
        var recipe = Find(recipeId) ?? throw new StepException($"run: no recipe with id '{recipeId}'.");
        // A turned-off recipe does not run, from a trigger or from inside another recipe. This one carries on.
        if (!recipe.Enabled)
        {
            Activity.Info("recipe", $"Skipped {recipe.Name} inside {parent.Recipe.Name}: it is turned off. Turn it on in Recipes to run it from here.", parent.RunId, simulated: parent.Simulated);
            return;
        }
        if (mustHaveStates && !RecipeStates.HasStates(recipe))
            throw new StepException($"Run another recipe: {recipe.Name} is a normal recipe, so it has nothing to switch to \"{does}\". Leave Switch to empty, or make it a switch or cycle recipe.");
        var child = new RunContext(parent.RunId, recipe, parent.Event, parent.Vars, parent.SimulatedRun, parent.Depth + 1, this, parent.CancellationToken, parent.SimulateLocal) { LetQueueMoveOn = parent.LetQueueMoveOn };
        Activity.Info("recipe", $"Run {recipe.Name} (inside {parent.Recipe.Name})", parent.RunId, simulated: parent.Simulated);
        // Run another recipe on one with states does what its triggers usually do, not what started this run.
        var hadDo = parent.Vars.Remove(RecipeStates.DoVariable, out var outerDo);
        if (RecipeStates.HasStates(recipe)) parent.Vars[RecipeStates.DoVariable] = does ?? RecipeStates.DefaultDoes(recipe.Type);
        try
        {
            await RunRecipeStepsAsync(recipe, child).ConfigureAwait(false);
        }
        catch
        {
            parent.FailedAt ??= child.FailedAt;
            throw;
        }
        finally
        {
            parent.StepsRun += child.StepsRun;
            parent.Vars.Remove(RecipeStates.DoVariable);
            if (hadDo) parent.Vars[RecipeStates.DoVariable] = outerDo;
        }
    }

    public async ValueTask DisposeAsync()
    {
        _shutdown.Cancel();
        lock (_heldGate) { _held.Clear(); _heldTimer?.Dispose(); _heldTimer = null; }
        // Runs held by a paused queue never started: finish them as cancelled so nothing waits forever.
        foreach (var name in _paused.Keys.ToList())
        {
            if (!_paused.TryRemove(name, out var gate)) continue;
            List<QueuedRun> held;
            lock (gate) { gate.Released = true; held = gate.Held.ToList(); gate.Held.Clear(); }
            foreach (var run in held)
            {
                if (!run.Recipe.ExcludeFromHistory) History.Finished(run.RunId, RunState.Cancelled, _time.GetUtcNow(), 0, "Cuetra closed while its queue was paused.");
                run.Completion.TrySetResult(new RunResult(run.RunId, run.Recipe.Id, false, false, "Cuetra closed while its queue was paused.", TimeSpan.Zero, 0));
            }
            gate.Open.TrySetResult();
        }
        try { await DrainAsync().ConfigureAwait(false); } catch { }
        _shutdown.Dispose();
    }

    sealed record Snapshot(IReadOnlyDictionary<string, Recipe> Recipes, IReadOnlyDictionary<string, QueueDefinition> Queues)
    {
        /// <summary>Recipes that share a command, by the command's id.</summary>
        public IReadOnlyDictionary<string, List<(Recipe Recipe, Trigger Trigger)>> Shared { get; } = Recipes.Values
            .SelectMany(r => r.Triggers.Where(t => t.SharesCommand).Select(t => (Recipe: r, Trigger: t)))
            .GroupBy(x => x.Trigger.UsesCommand!.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The recipes that share this command, other than its own.</summary>
    public IReadOnlyList<(Recipe Recipe, Trigger Trigger)> SharedBy(Trigger command) =>
        command.Kind == TriggerKind.Command && command.Options?.Id is { Length: > 0 } id && _snapshot.Shared.TryGetValue(id, out var list) ? list : [];

    /// <summary>The command a sharing trigger uses, with its recipe. Null when it was deleted.</summary>
    public (Recipe Recipe, Trigger Trigger)? SharedCommand(Trigger link) =>
        link.SharesCommand ? _snapshot.Recipes.Values.SelectMany(r => r.Triggers.Select(t => (Recipe: r, Trigger: t)))
            .Cast<(Recipe Recipe, Trigger Trigger)?>()
            .FirstOrDefault(x => x!.Value.Trigger.Kind == TriggerKind.Command && !x.Value.Trigger.SharesCommand
                && string.Equals(x.Value.Trigger.Options?.Id, link.UsesCommand!.Trim(), StringComparison.OrdinalIgnoreCase)) : null;

    /// <summary>The state each recipe with states is in. ShowHost points it at a file so it lasts after a restart.</summary>
    public RecipeStateBook StateBook { get; set; } = new();

    readonly object _stateGate = new();

    /// <summary>
    /// Where each recipe is in practice: Simulate and Test runs move this instead of the saved state,
    /// so simulating a switch twice plays On and then Off, and a counter keeps counting, while the real
    /// state never changes. Forgotten when the real state changes or Cuetra closes.
    /// </summary>
    readonly Dictionary<string, int> _practiceState = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, double> _practiceCount = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, List<string>> _practiceDrawn = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The state a simulated run of this recipe starts from: the practice one, else the saved one.</summary>
    public int PracticeIndex(Recipe recipe)
    {
        lock (_stateGate)
            return _practiceState.TryGetValue(recipe.Id, out var i) && recipe.States is { } s && i < s.Count ? i : StateBook.IndexOf(recipe);
    }

    void ForgetPractice(string recipeId)
    {
        _practiceState.Remove(recipeId);
        _practiceCount.Remove(recipeId);
        _practiceDrawn.Remove(recipeId);
    }
    readonly Dictionary<string, ITimer> _holdTimers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Moves a recipe with states to the state this run asks for and returns that state's steps, or
    /// null when nothing should run (like Turn on while it is already on). Simulated runs show what
    /// would happen and change nothing.
    /// </summary>
    List<Step>? EnterState(Recipe recipe, RunContext ctx)
    {
        var states = recipe.States;
        if (states is not { Count: >= 2 }) throw new StepException($"{recipe.Name} is a {RecipeStates.Title(recipe.Type).ToLowerInvariant()} recipe with no states. Open it and save it again.");
        var does = ctx.Vars.GetValueOrDefault(RecipeStates.DoVariable)?.ToString();
        int from, to;
        var testing = ctx.Vars.GetValueOrDefault(RecipeStates.TestVariable) is true;
        lock (_stateGate)
        {
            from = ctx.Simulated && _practiceState.TryGetValue(recipe.Id, out var practiced) && practiced < states.Count ? practiced : StateBook.IndexOf(recipe);
            to = RecipeStates.Target(recipe, from, does);
            var onOff = RecipeStates.IsOnOff(recipe.Type);
            if (ctx.Simulated) _practiceState[recipe.Id] = to;
            if (onOff && to == from && !testing)
            {
                if (recipe.Type == RecipeType.Hold && to == 0) { HoldAgainNow(recipe, ctx); return null; }
                Activity.Info("recipe", $"{recipe.Name} is already {states[to].Name.ToLowerInvariant()}, so nothing ran.", ctx.RunId, simulated: ctx.Simulated);
                SetStateVars(ctx, recipe, from, to);
                return null;
            }
            if (!ctx.Simulated)
            {
                ForgetPractice(recipe.Id);
                var until = TimedUntil(recipe, to);
                if (StateBook.Set(recipe.Id, states[to].Name, until) is { } error)
                    Activity.Warn("recipe", $"{recipe.Name} is now {states[to].Name}, but Cuetra could not save that, so after a restart it may be wrong: {error}", ctx.RunId);
                if (until is { } u) ArmHold(recipe.Id, u); else DisarmHold(recipe.Id);
            }
        }
        SetStateVars(ctx, recipe, from, to);
        var was = from >= 0 ? $" (was {states[from].Name})" : "";
        var hold = recipe.Type == RecipeType.Hold && to == 0 ? $", turns off in {ToolDuration(recipe.HoldSeconds)}"
            : recipe.Type == RecipeType.Stages && states[to].AfterSeconds is { } after ? $", moves on to {MoveOnTarget(recipe, to)} in {ToolDuration(after)}" : "";
        var next = ctx.Simulated && RecipeStates.IsOnOff(recipe.Type) ? $" Simulate again for {states[to == 0 ? 1 : 0].Name}." : "";
        Activity.Info("recipe", ctx.Simulated
            ? (testing && to == from ? $"Testing {states[to].Name} of {recipe.Name} (simulated: the saved state did not change).{next}"
                : $"{recipe.Name} would go to {states[to].Name}{was}{hold} (simulated: the saved state did not change).{next}")
            : $"{recipe.Name} is now {states[to].Name}{was}{hold}.", ctx.RunId, simulated: ctx.Simulated);
        return states[to].Steps;
    }

    /// <summary>
    /// Router: the case whose values match %routeOn%, or the case Test or Set state named. Null, with
    /// an Activity line, when no case takes the value.
    /// </summary>
    List<Step>? PickCase(Recipe recipe, RunContext ctx)
    {
        var cases = recipe.States;
        if (cases is not { Count: > 0 }) throw new StepException($"{recipe.Name} is a router with no cases. Open it and add one.");
        var does = ctx.Vars.GetValueOrDefault(RecipeStates.DoVariable)?.ToString()?.Trim();
        var value = string.IsNullOrWhiteSpace(recipe.RouteOn)
            ? throw new StepException($"{recipe.Name} has nothing to route on. Edit recipe > Route on, like %rewardName%.")
            : ctx.Render(recipe.RouteOn);
        int pick;
        if (!string.IsNullOrEmpty(does) && !does.Equals(RecipeStates.Route, StringComparison.OrdinalIgnoreCase))
        {
            pick = cases.FindIndex(c => c.Name.Equals(does, StringComparison.OrdinalIgnoreCase));
            if (pick < 0) throw new StepException($"{recipe.Name} has no case \"{does}\". Its cases are {string.Join(", ", cases.Select(c => c.Name))}.");
        }
        else pick = cases.FindIndex(c => !RecipeStates.IsOff(c) && RecipeStates.Matches(c, value));
        ctx.Vars["route"] = value;
        if (pick < 0)
        {
            var off = cases.Where(c => RecipeStates.IsOff(c) && RecipeStates.Matches(c, value)).Select(c => c.Name).FirstOrDefault();
            Activity.Info("recipe", off is not null
                ? $"{recipe.Name}: \"{value}\" goes to {off}, which is off, so nothing ran. Turn it on in the list to use it again."
                : $"{recipe.Name}: no case takes \"{value}\", so nothing ran. Add a case for it, or one that matches * for anything else.", ctx.RunId, simulated: ctx.Simulated);
            return null;
        }
        ctx.Vars["case"] = cases[pick].Name;
        ctx.Vars["caseNumber"] = pick + 1;
        Activity.Info("recipe", $"{recipe.Name}: \"{value}\" goes to {cases[pick].Name}.", ctx.RunId, simulated: ctx.Simulated);
        return cases[pick].Steps;
    }

    /// <summary>
    /// Variants: the Base steps with the first matching variant's settings put in, or the variant
    /// Test or Set state named. No match runs Base as it is. A change to a step that is no longer on
    /// Base is skipped with a warning naming the variant, so nothing goes missing quietly.
    /// </summary>
    List<Step> PickVariant(Recipe recipe, RunContext ctx)
    {
        var tabs = recipe.States;
        if (tabs is not { Count: > 0 }) throw new StepException($"{recipe.Name} is a variants recipe with no Base tab. Open it and add steps.");
        var does = ctx.Vars.GetValueOrDefault(RecipeStates.DoVariable)?.ToString()?.Trim();
        int pick;
        string? value = null;
        if (!string.IsNullOrEmpty(does) && !does.Equals(RecipeStates.Route, StringComparison.OrdinalIgnoreCase))
        {
            pick = tabs.FindIndex(t => t.Name.Equals(does, StringComparison.OrdinalIgnoreCase));
            if (pick < 0) throw new StepException($"{recipe.Name} has no variant \"{does}\". Its variants are {string.Join(", ", tabs.Select(t => t.Name))}.");
        }
        else
        {
            (pick, value) = RecipeVariants.Pick(recipe, ctx.Render);
            ctx.Vars["route"] = value ?? "";
        }
        ctx.Vars["variant"] = tabs[pick].Name;
        ctx.Vars["variantNumber"] = pick;
        var steps = tabs[0].Steps;
        if (pick == 0)
        {
            Activity.Info("recipe", does is { Length: > 0 } && !does.Equals(RecipeStates.Route, StringComparison.OrdinalIgnoreCase) ? $"{recipe.Name}: running Base."
                : tabs.Count == 1 ? $"{recipe.Name}: no variants yet, so Base runs as it is."
                : $"{recipe.Name}: no variant matched ({string.Join("; ", tabs.Skip(1).Select(t => $"{t.Name} looks at {RecipeVariants.WatchOf(recipe, t)}: \"{ctx.Render(RecipeVariants.WatchOf(recipe, t))}\""))}), so Base runs as it is.", ctx.RunId, simulated: ctx.Simulated);
            return steps;
        }
        var variant = tabs[pick];
        var changed = RecipeVariants.Apply(steps, variant, out var missing);
        var count = RecipeVariants.Count(variant) - missing.Sum(id => variant.Changes!.First(c => c.Key.Equals(id, StringComparison.OrdinalIgnoreCase)).Value.Count);
        var why = value is null ? "" : $" {RecipeVariants.WatchOf(recipe, variant)} is \"{value}\".";
        Activity.Info("recipe", $"{recipe.Name}: variant {variant.Name}, {count} setting(s) changed.{why}", ctx.RunId, simulated: ctx.Simulated);
        if (missing.Count > 0)
            Activity.Warn("recipe", $"{recipe.Name}: variant {variant.Name} changes {missing.Count} step(s) that are no longer on Base, so those changes were skipped. Open the recipe and set them again on the step you want.", ctx.RunId, simulated: ctx.Simulated);
        return changed;
    }

    /// <summary>
    /// Deck: draws a card by weight from the cards left (Shuffle) or all of them (Random), or the card
    /// Test or Set state named. Shuffle runs nothing. Simulated draws change nothing.
    /// </summary>
    List<Step>? DrawFromDeck(Recipe recipe, RunContext ctx)
    {
        var cards = recipe.States;
        if (cards is not { Count: > 0 }) throw new StepException($"{recipe.Name} is a deck with no cards. Open it and add some.");
        var does = ctx.Vars.GetValueOrDefault(RecipeStates.DoVariable)?.ToString()?.Trim();
        lock (_stateGate)
        {
            var drawn = (ctx.Simulated && _practiceDrawn.TryGetValue(recipe.Id, out var practiced) ? practiced : StateBook.Drawn(recipe.Id))
                .Where(n => cards.Any(c => c.Name.Equals(n, StringComparison.OrdinalIgnoreCase))).ToList();
            if (string.Equals(does, RecipeStates.Reshuffle, StringComparison.OrdinalIgnoreCase))
            {
                if (ctx.Simulated) _practiceDrawn[recipe.Id] = new List<string>();
                else
                {
                    ForgetPractice(recipe.Id);
                    if (StateBook.SetDrawn(recipe.Id, "", new List<string>()) is { } err) Activity.Warn("recipe", $"Shuffled {recipe.Name}, but could not save that: {err}", ctx.RunId);
                }
                Activity.Info("recipe", ctx.Simulated ? $"{recipe.Name} would shuffle all {cards.Count} cards back in (simulated)." : $"Shuffled all {cards.Count} cards of {recipe.Name} back in.", ctx.RunId, simulated: ctx.Simulated);
                return null;
            }
            int pick;
            var shuffled = false;
            if (!string.IsNullOrEmpty(does) && !does.Equals(RecipeStates.DrawCard, StringComparison.OrdinalIgnoreCase))
            {
                pick = cards.FindIndex(c => c.Name.Equals(does, StringComparison.OrdinalIgnoreCase));
                if (pick < 0) throw new StepException($"{recipe.Name} has no card \"{does}\". Its cards are {string.Join(", ", cards.Select(c => c.Name))}.");
            }
            else
            {
                var on = Enumerable.Range(0, cards.Count).Where(i => !RecipeStates.IsOff(cards[i])).ToList();
                if (on.Count == 0)
                {
                    Activity.Warn("recipe", $"{recipe.Name}: every card is off, so nothing was drawn. Turn a card on in the list.", ctx.RunId, simulated: ctx.Simulated);
                    return null;
                }
                var pool = on.ToList();
                if (recipe.Draw == DeckDraw.Shuffle)
                {
                    pool.RemoveAll(i => drawn.Contains(cards[i].Name, StringComparer.OrdinalIgnoreCase));
                    if (pool.Count == 0) { drawn.Clear(); pool = on.ToList(); shuffled = true; }
                }
                var total = pool.Sum(i => (long)Math.Clamp(cards[i].Weight ?? 1, 1, RecipeStates.MaxWeight));
                long ticket;
                lock (Rng) ticket = Rng.NextInt64(total);
                pick = pool[0];
                foreach (var i in pool)
                {
                    ticket -= Math.Clamp(cards[i].Weight ?? 1, 1, RecipeStates.MaxWeight);
                    if (ticket < 0) { pick = i; break; }
                }
            }
            var card = cards[pick];
            if (recipe.Draw == DeckDraw.Shuffle && !drawn.Contains(card.Name, StringComparer.OrdinalIgnoreCase)) drawn.Add(card.Name);
            // Only cards that are on count: an off card is never drawn, so it is not "left" either.
            var inPlay = cards.Count(c => !RecipeStates.IsOff(c));
            var left = recipe.Draw == DeckDraw.Shuffle ? inPlay - cards.Count(c => !RecipeStates.IsOff(c) && drawn.Contains(c.Name, StringComparer.OrdinalIgnoreCase)) : inPlay;
            if (ctx.Simulated) _practiceDrawn[recipe.Id] = recipe.Draw == DeckDraw.Shuffle ? drawn : new List<string>();
            else
            {
                ForgetPractice(recipe.Id);
                if (StateBook.SetDrawn(recipe.Id, card.Name, recipe.Draw == DeckDraw.Shuffle ? drawn : new List<string>()) is { } error)
                    Activity.Warn("recipe", $"{recipe.Name} drew {card.Name}, but could not save that, so it may come up again after a restart: {error}", ctx.RunId);
            }
            ctx.Vars["card"] = card.Name;
            ctx.Vars["cardNumber"] = pick + 1;
            ctx.Vars["cardsLeft"] = left;
            var note = recipe.Draw == DeckDraw.Shuffle ? $", {left} of {inPlay} left{(shuffled ? " (every card was drawn, so it shuffled first)" : "")}" : "";
            Activity.Info("recipe", $"{recipe.Name} drew {card.Name}{note}{(ctx.Simulated ? " (simulated: the real deck did not change)" : "")}.", ctx.RunId, simulated: ctx.Simulated);
            return card.Steps;
        }
    }

    /// <summary>
    /// Counter: changes the count, then runs the every-change tabs and each goal the count passed on
    /// the way up, lowest first. Test or Set state can name a tab to run it without counting.
    /// </summary>
    async Task<StepOutcome> RunCounterAsync(Recipe recipe, RunContext ctx)
    {
        if (recipe.States is not { Count: > 0 } tabs) throw new StepException($"{recipe.Name} is a counter with no goals. Open it and add one.");
        var does = ctx.Vars.GetValueOrDefault(RecipeStates.DoVariable)?.ToString()?.Trim() ?? RecipeStates.Add;
        var goals = RecipeStates.Goals(recipe);
        List<RecipeState> run;
        double from, to;
        lock (_stateGate)
        {
            from = ctx.Simulated && _practiceCount.TryGetValue(recipe.Id, out var practiced) ? practiced : StateBook.Count(recipe.Id);
            var known = does.ToLowerInvariant() is RecipeStates.Add or RecipeStates.Subtract or RecipeStates.Reset or "";
            if (!known)
            {
                var named = tabs.FirstOrDefault(t => t.Name.Equals(does, StringComparison.OrdinalIgnoreCase))
                    ?? throw new StepException($"{recipe.Name} can add, take away or reset, or run one of its goals ({string.Join(", ", tabs.Select(t => t.Name))}), not \"{does}\".");
                SetCountVars(ctx, from, from, 0, goals);
                Activity.Info("recipe", $"{recipe.Name}: ran {named.Name} without counting (the count stays {RecipeStates.Number(from)}).", ctx.RunId, simulated: ctx.Simulated);
                run = new List<RecipeState> { named };
                to = from;
            }
            else
            {
                double amount = 0;
                if (!does.Equals(RecipeStates.Reset, StringComparison.OrdinalIgnoreCase))
                {
                    var text = ctx.Render(string.IsNullOrWhiteSpace(recipe.CountBy) ? "1" : recipe.CountBy).Trim();
                    if (!double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out amount) || double.IsNaN(amount) || double.IsInfinity(amount))
                        throw new StepException($"{recipe.Name} counts by \"{recipe.CountBy}\", which gave \"{text}\", not a number. Edit recipe > Count by.");
                }
                to = does.ToLowerInvariant() switch
                {
                    RecipeStates.Reset => 0,
                    RecipeStates.Subtract => from - amount,
                    _ => from + amount,
                };
                var passed = goals.Where(g => g.Goal.At > from && g.Goal.At <= to && !RecipeStates.IsOff(g.Goal)).ToList();
                run = tabs.Where(t => t.At is null && !RecipeStates.IsOff(t)).Concat(passed.Select(g => g.Goal)).ToList();
                var saved = to;
                var top = goals.Count > 0 ? goals[^1].Goal.At!.Value : (double?)null;
                var restart = recipe.CountResets && top is { } t && to >= t;
                if (restart) saved = 0;
                if (ctx.Simulated) _practiceCount[recipe.Id] = saved;
                else ForgetPractice(recipe.Id);
                if (!ctx.Simulated && StateBook.SetCount(recipe.Id, saved) is { } error)
                    Activity.Warn("recipe", $"{recipe.Name} is at {RecipeStates.Number(saved)}, but Cuetra could not save that, so after a restart it may be wrong: {error}", ctx.RunId);
                SetCountVars(ctx, from, to, amount, goals);
                if (passed.Count > 0) ctx.Vars["goal"] = RecipeStates.Number(passed[^1].Goal.At!.Value);
                ctx.Vars["goalsReached"] = string.Join(", ", passed.Select(g => g.Goal.Name));
                var reached = passed.Count > 0 ? $", reached {string.Join(", ", passed.Select(g => g.Goal.Name))}" : "";
                var again = restart ? ", the last goal, so it starts again at 0" : "";
                Activity.Info("recipe", ctx.Simulated
                    ? $"{recipe.Name} would go from {RecipeStates.Number(from)} to {RecipeStates.Number(to)}{reached}{again} (simulated: the real count did not change)."
                    : $"{recipe.Name} is now {RecipeStates.Number(to)} (was {RecipeStates.Number(from)}){reached}{again}.", ctx.RunId, simulated: ctx.Simulated);
            }
        }
        foreach (var tab in run)
        {
            var outcome = await RunStepListAsync(recipe, tab.Steps, ctx).ConfigureAwait(false);
            if (outcome == StepOutcome.Stop) return outcome;
        }
        return StepOutcome.Continue;
    }

    static void SetCountVars(RunContext ctx, double from, double to, double amount, IReadOnlyList<(RecipeState Goal, int Index)> goals)
    {
        ctx.Vars["count"] = RecipeStates.Number(to);
        ctx.Vars["previousCount"] = RecipeStates.Number(from);
        ctx.Vars["amount"] = RecipeStates.Number(amount);
        var next = goals.FirstOrDefault(g => g.Goal.At > to).Goal;
        ctx.Vars["nextGoal"] = next is null ? "" : RecipeStates.Number(next.At!.Value);
        ctx.Vars["goal"] = next is null ? "" : RecipeStates.Number(next.At!.Value);
        ctx.Vars["goalsReached"] = "";
    }

    readonly Dictionary<string, CancellationTokenSource> _timelines = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Before a timeline run is queued: a real start or stop ends the run already going, so a restart
    /// never waits behind the old one. Returns true for a stop, which then needs no run of its own.
    /// </summary>
    bool StopTimelineFirst(Recipe recipe, Dictionary<string, object?> vars, bool simulated)
    {
        var stop = string.Equals(vars.GetValueOrDefault(RecipeStates.DoVariable)?.ToString()?.Trim(), RecipeStates.Stop, StringComparison.OrdinalIgnoreCase);
        if (simulated)
        {
            if (stop) Activity.Info("recipe", $"{recipe.Name} would stop before its next cue (simulated: a running timeline keeps going).", simulated: true);
            return stop;
        }
        CancellationTokenSource? running;
        lock (_timelines) _timelines.Remove(recipe.Id, out running);
        if (running is not null)
        {
            CancelQuietly(running);
            StateBook.Touch(recipe.Id);
            Activity.Info("recipe", stop ? $"Stopped {recipe.Name} before its next cue." : $"{recipe.Name} starts again from the top.");
        }
        else if (stop) Activity.Info("recipe", $"{recipe.Name} was not running, so there was nothing to stop.");
        return stop;
    }

    /// <summary>Timeline: each cue's steps at its time after the start. A stop ends it before the next cue.</summary>
    async Task<StepOutcome> RunTimelineAsync(Recipe recipe, RunContext ctx)
    {
        if (recipe.States is not { Count: > 0 }) throw new StepException($"{recipe.Name} is a timeline with no cues. Open it and add one.");
        var does = ctx.Vars.GetValueOrDefault(RecipeStates.DoVariable)?.ToString()?.Trim();
        if (string.Equals(does, RecipeStates.Stop, StringComparison.OrdinalIgnoreCase))
        {
            // Stop from inside another run (Set state): ends the running one, runs nothing.
            StopTimelineFirst(recipe, ctx.Vars, ctx.Simulated);
            return StepOutcome.Continue;
        }
        var order = RecipeStates.CueOrder(recipe);
        // Test or Set state can name one cue: just that cue runs, now.
        if (!string.IsNullOrEmpty(does) && !does.Equals(RecipeStates.Start, StringComparison.OrdinalIgnoreCase))
        {
            var one = order.FirstOrDefault(c => c.Cue.Name.Equals(does, StringComparison.OrdinalIgnoreCase));
            if (one.Cue is null) throw new StepException($"{recipe.Name} has no cue \"{does}\". Its cues are {string.Join(", ", order.Select(c => c.Cue.Name))}.");
            order = new[] { one };
        }
        else order = order.Where(c => !RecipeStates.IsOff(c.Cue)).ToList();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ctx.CancellationToken);
        if (!ctx.Simulated)
        {
            lock (_timelines) { if (_timelines.Remove(recipe.Id, out var old)) CancelQuietly(old); _timelines[recipe.Id] = stop; }
            StateBook.Touch(recipe.Id);
        }
        var start = Now;
        try
        {
            for (var i = 0; i < order.Count; i++)
            {
                var (cue, index) = order[i];
                if (order.Count > 1)
                {
                    var wait = start + TimeSpan.FromSeconds(Math.Clamp(cue.At ?? 0, 0, RecipeStates.MaxCueSeconds)) - Now;
                    if (wait > TimeSpan.Zero) await Task.Delay(wait, stop.Token).ConfigureAwait(false);
                }
                stop.Token.ThrowIfCancellationRequested();
                ctx.Vars["cue"] = cue.Name;
                ctx.Vars["cueNumber"] = i + 1;
                ctx.Vars["elapsed"] = Math.Round((Now - start).TotalSeconds, 1);
                Activity.Info("recipe", $"{recipe.Name}: cue {cue.Name} at {(Now - start).TotalSeconds:0.#} s.", ctx.RunId, simulated: ctx.Simulated);
                var outcome = await RunStepListAsync(recipe, cue.Steps, ctx).ConfigureAwait(false);
                if (outcome == StepOutcome.Stop) return outcome;
            }
            return StepOutcome.Continue;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested && !ctx.CancellationToken.IsCancellationRequested)
        {
            ctx.Vars["stopped"] = true;
            return StepOutcome.Stop;
        }
        finally
        {
            bool ended;
            lock (_timelines) ended = _timelines.TryGetValue(recipe.Id, out var mine) && ReferenceEquals(mine, stop) && _timelines.Remove(recipe.Id);
            if (ended) StateBook.Touch(recipe.Id);
        }
    }

    /// <summary>The run it belongs to may have just finished and disposed it; that is fine.</summary>
    static void CancelQuietly(CancellationTokenSource cts)
    {
        try { cts.Cancel(); } catch (ObjectDisposedException) { }
    }

    /// <summary>True while a real run of this timeline is waiting for or running its cues.</summary>
    public bool IsTimelineRunning(string recipeId) { lock (_timelines) return _timelines.ContainsKey(recipeId); }

    static void SetStateVars(RunContext ctx, Recipe recipe, int from, int to)
    {
        var states = recipe.States!;
        ctx.Vars["state"] = states[to].Name;
        ctx.Vars["stateNumber"] = to + 1;
        ctx.Vars["previousState"] = from >= 0 ? states[from].Name : "";
        if (RecipeStates.IsOnOff(recipe.Type)) ctx.Vars["isOn"] = to == 0;
    }

    /// <summary>When the state just entered ends by itself: a Hold turning off, or a stage moving on. Null when it waits for a trigger.</summary>
    DateTimeOffset? TimedUntil(Recipe recipe, int state) => recipe.Type switch
    {
        RecipeType.Hold when state == 0 => Now + TimeSpan.FromSeconds(recipe.HoldSeconds),
        RecipeType.Stages when recipe.States![state].AfterSeconds is { } after => Now + TimeSpan.FromSeconds(after),
        _ => null,
    };

    static string MoveOnTarget(Recipe recipe, int state) =>
        recipe.States![state].Then is { Length: > 0 } then && !string.IsNullOrWhiteSpace(then) ? then.Trim() : recipe.States[(state + 1) % recipe.States.Count].Name;

    static string ToolDuration(int seconds) => seconds % 60 == 0 && seconds >= 60 ? $"{seconds / 60} min" : $"{seconds} s";

    /// <summary>Hold, turned on while already on: restart the time, add to it, or leave it.</summary>
    void HoldAgainNow(Recipe recipe, RunContext ctx)
    {
        SetStateVars(ctx, recipe, 0, 0);
        var left = StateBook.HoldUntil(recipe.Id) is { } u && u > Now ? u : Now;
        DateTimeOffset? next = recipe.HoldAgain switch
        {
            HoldAgain.Restart => Now + TimeSpan.FromSeconds(recipe.HoldSeconds),
            HoldAgain.AddTime => left + TimeSpan.FromSeconds(recipe.HoldSeconds),
            _ => null,
        };
        if (next is null)
        {
            Activity.Info("recipe", $"{recipe.Name} is already on, so nothing changed.", ctx.RunId, simulated: ctx.Simulated);
            return;
        }
        var secs = (int)Math.Ceiling((next.Value - Now).TotalSeconds);
        if (ctx.Simulated)
        {
            Activity.Info("recipe", $"{recipe.Name} is already on and would now turn off in {ToolDuration(secs)} (simulated: nothing changed).", ctx.RunId, simulated: true);
            return;
        }
        if (StateBook.SetHoldUntil(recipe.Id, next) is { } error) Activity.Warn("recipe", $"Could not save when {recipe.Name} turns off: {error}", ctx.RunId);
        ArmHold(recipe.Id, next.Value);
        Activity.Info("recipe", $"{recipe.Name} is already on, now turns off in {ToolDuration(secs)}.", ctx.RunId);
    }

    void ArmHold(string recipeId, DateTimeOffset until)
    {
        lock (_holdTimers)
        {
            if (_holdTimers.Remove(recipeId, out var old)) old.Dispose();
            var due = until - Now;
            if (due < TimeSpan.Zero) due = TimeSpan.Zero;
            _holdTimers[recipeId] = _time.CreateTimer(_ => HoldEnded(recipeId, until), null, due, Timeout.InfiniteTimeSpan);
        }
    }

    void DisarmHold(string recipeId)
    {
        lock (_holdTimers) if (_holdTimers.Remove(recipeId, out var old)) old.Dispose();
    }

    void HoldEnded(string recipeId, DateTimeOffset until)
    {
        lock (_holdTimers)
        {
            // A newer time replaced this one.
            if (StateBook.HoldUntil(recipeId) is { } current && current != until) return;
            if (_holdTimers.Remove(recipeId, out var t)) t.Dispose();
        }
        if (Find(recipeId) is not { } recipe) return;
        if (recipe.Type == RecipeType.Hold && StateBook.IndexOf(recipe) == 0)
            _ = RunAsync(recipeId, new Dictionary<string, object?> { [RecipeStates.DoVariable] = RecipeStates.TurnOff, ["holdEnded"] = true });
        else if (recipe.Type == RecipeType.Stages && StateBook.IndexOf(recipe) is var at and >= 0 && recipe.States![at].AfterSeconds is not null)
            _ = RunAsync(recipeId, new Dictionary<string, object?> { [RecipeStates.DoVariable] = MoveOnTarget(recipe, at), ["movedOn"] = true });
    }

    /// <summary>After loading recipes: Hold recipes that are on, and stages that move on by themselves, get their time back, or end now if it passed.</summary>
    void RearmHolds(Snapshot snap)
    {
        foreach (var r in snap.Recipes.Values)
        {
            var timed = r.Type switch
            {
                RecipeType.Hold => StateBook.IndexOf(r) == 0,
                RecipeType.Stages => StateBook.IndexOf(r) is var at and >= 0 && r.States is { } st && at < st.Count && st[at].AfterSeconds is not null,
                _ => false,
            };
            if (!timed) { DisarmHold(r.Id); continue; }
            lock (_holdTimers) if (_holdTimers.ContainsKey(r.Id)) continue;
            var until = StateBook.HoldUntil(r.Id);
            if (until is null && r.Type == RecipeType.Stages)
            {
                // The stage was given a time while the recipe was already in it: the time starts now.
                until = TimedUntil(r, StateBook.IndexOf(r));
                StateBook.SetHoldUntil(r.Id, until);
            }
            ArmHold(r.Id, until ?? Now);
        }
    }

    /// <summary>Changes a recipe's state from outside a run, like the pill on the Recipes page: runs that state's steps.</summary>
    public Task<RunResult> SetStateAsync(string recipeId, string does, bool simulated = false, Dictionary<string, object?>? vars = null)
    {
        var bag = vars is null ? new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) : new Dictionary<string, object?>(vars, StringComparer.OrdinalIgnoreCase);
        bag[RecipeStates.DoVariable] = does;
        if (Find(recipeId) is { Type: RecipeType.Timeline } timeline && StopTimelineFirst(timeline, bag, simulated))
            return Task.FromResult(new RunResult("", recipeId, true, true, null, TimeSpan.Zero, 0));
        return RunAsync(recipeId, bag, simulated: simulated);
    }

    internal sealed record QueuedRun(string RunId, Recipe Recipe, ShowEvent? Event, Dictionary<string, object?> Vars, bool Simulated, TaskCompletionSource<RunResult> Completion)
    {
        /// <summary>Cancelled when Simulate chat is turned off, for a run set off from it.</summary>
        public CancellationToken Practice { get; init; }
        /// <summary>Recipes Simulate: local steps run for real, without becoming a simulated-chat practice run.</summary>
        public bool SimulateLocal { get; init; }
        /// <summary>Hands its queue spot to the next run in line before this one ends. Null when it runs outside a queue.</summary>
        public Action? LetNextGo { get; set; }
    }

    /// <summary>
    /// The runs of one queue: at most maxRunning go at once (one on a blocking queue), the rest wait
    /// in arrival order, and at most maxWaiting may wait. Limits are read on every post, so a reload
    /// of _queues.json applies to the next run.
    /// </summary>
    sealed class Lane(string name, RecipeRuntime owner)
    {
        readonly object _gate = new();
        readonly Queue<QueuedRun> _waiting = new();
        int _running;

        public enum Posted { Started, Waiting, Full }

        /// <summary>Position counts the runs going plus those waiting, this one included.</summary>
        public Posted Post(QueuedRun run, int maxRunning, int maxWaiting, out int position, out int running)
        {
            lock (_gate)
            {
                running = _running;
                if (_running < maxRunning && _waiting.Count == 0)
                {
                    _running++;
                    position = _running;
                    Start(run);
                    return Posted.Started;
                }
                if (_waiting.Count >= maxWaiting)
                {
                    position = _running + _waiting.Count;
                    return Posted.Full;
                }
                _waiting.Enqueue(run);
                position = _running + _waiting.Count;
                return Posted.Waiting;
            }
        }

        void Start(QueuedRun run) => _ = Task.Run(() => RunAsync(run));

        public int WaitingCount { get { lock (_gate) return _waiting.Count; } }

        /// <summary>Starts waiting runs until the queue has its limit going.</summary>
        public void Fill(int maxRunning)
        {
            lock (_gate)
                while (_running < maxRunning && _waiting.TryDequeue(out var next))
                {
                    _running++;
                    Start(next);
                }
        }
        public int RunningCount { get { lock (_gate) return _running; } }

        public List<QueuedRun> TakeAll()
        {
            lock (_gate)
            {
                var all = _waiting.ToList();
                _waiting.Clear();
                return all;
            }
        }

        public int Shuffle(Random rng)
        {
            lock (_gate)
            {
                var all = _waiting.ToList();
                RecipeRuntime.Shuffle(all, rng);
                _waiting.Clear();
                foreach (var run in all) _waiting.Enqueue(run);
                return all.Count;
            }
        }

        /// <summary>Takes the next waiting run, or a random one, out of line. It runs outside the queue's slots.</summary>
        public QueuedRun? TakeOne(Random? rng)
        {
            lock (_gate)
            {
                if (_waiting.Count == 0) return null;
                if (rng is null) return _waiting.Dequeue();
                var all = _waiting.ToList();
                int i;
                lock (rng) i = rng.Next(all.Count);
                var pick = all[i];
                all.RemoveAt(i);
                _waiting.Clear();
                foreach (var run in all) _waiting.Enqueue(run);
                return pick;
            }
        }

        async Task RunAsync(QueuedRun run)
        {
            // Hand the slot straight to the next run in line, so arrival order holds. A Speak step that waits
            // for its whole queue hands it on early, so the next run's message can line up behind its own.
            var handed = 0;
            void HandOn()
            {
                if (Interlocked.Exchange(ref handed, 1) != 0) return;
                lock (_gate)
                {
                    if (_waiting.TryDequeue(out var next)) Start(next);
                    else _running--;
                }
            }
            run.LetNextGo = HandOn;
            try
            {
                try { await owner.WaitIfPausedAsync(name).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                await owner.ExecuteRunAsync(run).ConfigureAwait(false);
            }
            finally { HandOn(); }
        }
    }
}
