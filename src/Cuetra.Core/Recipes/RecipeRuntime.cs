using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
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
/// queue starts every run immediately. "default" is non-blocking unless _queues.json says otherwise.
/// </summary>
public sealed class RecipeRuntime : IAsyncDisposable
{
    public const int MaxInlineDepth = 8;

    readonly StepRegistry _steps;
    readonly TimeProvider _time;
    readonly CancellationTokenSource _shutdown = new();
    readonly ConcurrentDictionary<string, BlockingQueue> _blockingQueues = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<long, Task> _inFlight = new();
    readonly ConcurrentDictionary<string, PauseGate> _paused = new(StringComparer.OrdinalIgnoreCase);
    readonly object _cooldownGate = new();
    readonly Dictionary<string, DateTimeOffset> _globalCooldown = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<(string Recipe, string Viewer), DateTimeOffset> _userCooldown = new();
    long _runCounter;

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
    public static string CounterKey(string recipeId, Trigger t) => recipeId + ":" + (t.Options?.Id ?? t.Command);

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

    /// <summary>Picks the step for recipes set to Random. Replaceable for tests.</summary>
    public Random Rng { get; set; } = Random.Shared;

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

    public Recipe? Find(string id) => _snapshot.Recipes.GetValueOrDefault(id);

    /// <summary>Swaps in a new set of recipes in one go. Runs already in progress finish with the old definitions.</summary>
    public void Load(IEnumerable<Recipe> recipes, IEnumerable<QueueDefinition>? queues = null)
    {
        var r = new Dictionary<string, Recipe>(StringComparer.OrdinalIgnoreCase);
        foreach (var recipe in recipes) r[recipe.Id] = recipe;
        var q = new Dictionary<string, QueueDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var queue in queues ?? Array.Empty<QueueDefinition>()) q[queue.Name] = queue;
        _snapshot = new Snapshot(r, q);
        RecipesLoaded?.Invoke();
    }

    public event Action? RecipesLoaded;

    /// <summary>Called for every ShowEvent. Returns once matching runs are queued, not when they finish.</summary>
    public Task HandleEventAsync(ShowEvent ev, CancellationToken ct = default)
    {
        var snap = _snapshot;
        foreach (var recipe in snap.Recipes.Values)
        {
            if (!recipe.Enabled) continue;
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

                if (trigger.Kind == TriggerKind.Command && trigger.Options?.Allows(ev.Actor, Groups) == false)
                {
                    if (recipe.LogSkips) Activity.Info("recipe.skip", $"{recipe.Name}: command permission denied for {who}.", data: SkipData(recipe, ev), simulated: ev.Simulated);
                    continue;
                }
                if (!PassCooldown(recipe, ev, out var wait))
                {
                    if (recipe.LogSkips) Activity.Info("recipe.skip", $"{recipe.Name}: skipped for {who}, on cooldown for {wait.TotalSeconds:0}s more.", data: SkipData(recipe, ev), simulated: ev.Simulated);
                    if (trigger.Kind == TriggerKind.Command) TellCooldown(recipe, trigger, ev, wait);
                    break;
                }

                var vars = TriggerMatcher.BuildVars(ev, trigger, result.Hit);
                try { Count(recipe.Id, trigger, ev, vars, ev.Simulated && !SimulationsAffectStats); }
                catch (Exception ex)
                {
                    Activity.Error("recipe", $"{recipe.Name}: cannot update command counters: {ex.Message}", simulated: ev.Simulated);
                    break;
                }
                Enqueue(recipe, ev, vars, ev.Simulated);
                break; // one run per recipe per event, even if several triggers match
            }
        }
        return Task.CompletedTask;
    }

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
    public Task<RunResult> SimulateAsync(string recipeId, SimScenario scenario)
    {
        var recipe = Find(recipeId);
        if (recipe is null)
            return Task.FromResult(new RunResult("", recipeId, false, false, $"No recipe with id '{recipeId}' is loaded.", TimeSpan.Zero, 0));
        var ev = Simulation.EventFor(scenario);
        // Use live command matching for simulated input too.
        var first = ev.Text is { } t ? TriggerMatcher.FirstWord(t.Trim()) : "";
        var command = recipe.Triggers.FirstOrDefault(tr => tr.Kind == TriggerKind.Command
            && CommandMatching.Find(tr, ev.Text ?? "") != null);
        var hint = command ?? (first.StartsWith('!') ? new Trigger { Kind = TriggerKind.Command } : null);
        var vars = Count(recipeId, command, ev, TriggerMatcher.BuildVars(ev, hint), true);
        foreach (var (k, v) in scenario.Args) if (!string.IsNullOrWhiteSpace(k)) vars[k.Trim().Trim('%')] = v;
        return RunAsync(recipeId, vars, ev, simulated: true);
    }

    /// <summary>Runs this one recipe, simulated, as if this trigger of it just fired.</summary>
    public Task<RunResult> SimulateTriggerAsync(string recipeId, Trigger trigger)
    {
        var ev = Simulation.EventFor(trigger);
        return RunAsync(recipeId, Count(recipeId, trigger, ev, TriggerMatcher.BuildVars(ev, trigger), true), ev, simulated: true);
    }

    public Task<RunResult> RunAsync(string recipeId, Dictionary<string, object?>? vars = null, ShowEvent? ev = null, bool simulated = false)
    {
        var recipe = Find(recipeId);
        if (recipe is null)
            return Task.FromResult(new RunResult("", recipeId, false, false, $"No recipe with id '{recipeId}'.", TimeSpan.Zero, 0));

        var bag = ev is null
            ? new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["eventType"] = EventTypes.Manual, ["simulated"] = simulated }
            : TriggerMatcher.BuildVars(ev, null);
        if (vars is not null) foreach (var kv in vars) bag[kv.Key] = kv.Value;
        return Enqueue(recipe, ev, bag, simulated);
    }

    /// <summary>Waits until every queued and running recipe has finished. For tests and clean shutdown.</summary>
    public async Task DrainAsync()
    {
        while (!_inFlight.IsEmpty)
            await Task.WhenAll(_inFlight.Values.ToArray()).ConfigureAwait(false);
    }

    bool PassCooldown(Recipe recipe, ShowEvent ev, out TimeSpan wait)
    {
        wait = TimeSpan.Zero;
        var cd = recipe.Cooldown;
        if (cd is null || (cd.GlobalSeconds <= 0 && cd.UserSeconds <= 0)) return true;
        if (cd.ModsBypass && ev.Actor is { } a && (a.HasRole(Roles.Moderator) || a.HasRole(Roles.Broadcaster))) return true;

        var now = _time.GetUtcNow();
        var viewer = ev.Actor is null ? null : $"{ev.Actor.Platform}:{ev.Actor.UserId}";
        lock (_cooldownGate)
        {
            if (cd.GlobalSeconds > 0 && _globalCooldown.TryGetValue(recipe.Id, out var g) && now < g)
            {
                wait = g - now;
                return false;
            }
            if (cd.UserSeconds > 0 && viewer is not null && _userCooldown.TryGetValue((recipe.Id, viewer), out var u) && now < u)
            {
                wait = u - now;
                return false;
            }
            // Stamp inside the lock so two messages in the same instant cannot both pass.
            if (cd.GlobalSeconds > 0) _globalCooldown[recipe.Id] = now.AddSeconds(cd.GlobalSeconds);
            if (cd.UserSeconds > 0 && viewer is not null) _userCooldown[(recipe.Id, viewer)] = now.AddSeconds(cd.UserSeconds);
            return true;
        }
    }

    Task<RunResult> Enqueue(Recipe recipe, ShowEvent? ev, Dictionary<string, object?> vars, bool simulated)
    {
        var runId = Guid.NewGuid().ToString("n")[..12];
        vars["runId"] = runId;
        vars["recipeName"] = recipe.Name;
        var tcs = new TaskCompletionSource<RunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var work = new QueuedRun(runId, recipe, ev, vars, simulated, tcs);
        if (!recipe.ExcludeFromHistory)
        {
            var inputs = new Dictionary<string, object?>(vars, StringComparer.OrdinalIgnoreCase);
            var recipeId = recipe.Id;
            History.Queued(new RunRecord(runId, recipe.Id, recipe.Name, recipe.Queue, RunState.Queued,
                vars.GetValueOrDefault("userName")?.ToString(), simulated, _time.GetUtcNow(), null, null, 0, null, ev?.Id)
                { QueuedVariables = RunHistory.Snapshot(inputs) }, () =>
            {
                if (Find(recipeId) is not { Enabled: true } current)
                {
                    Activity.Error("recipe", $"Cannot requeue {recipeId}: recipe is missing or disabled.", simulated: simulated);
                    return;
                }
                _ = Enqueue(current, ev, new(inputs, StringComparer.OrdinalIgnoreCase), simulated);
            });
        }

        var key = Interlocked.Increment(ref _runCounter);
        _inFlight[key] = tcs.Task;
        _ = tcs.Task.ContinueWith(_ => _inFlight.TryRemove(key, out Task? _), TaskScheduler.Default);

        var paused = _paused.TryGetValue(recipe.Queue, out var gate);
        if (paused && !recipe.AlwaysRun)
        {
            var held = false;
            lock (gate!)
            {
                if (!gate.Released) { gate.Held.Add(work); held = true; }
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

    void Dispatch(QueuedRun work, bool bypassBlocking)
    {
        var recipe = work.Recipe;
        var queueDef = _snapshot.Queues.GetValueOrDefault(recipe.Queue);
        if (queueDef?.Blocking == true && !bypassBlocking)
        {
            var q = _blockingQueues.GetOrAdd(recipe.Queue, name => new BlockingQueue(name, this));
            var depth = q.Post(work);
            Activity.Info("queue", $"{recipe.Name} queued on '{recipe.Queue}' (position {depth}).", work.RunId, simulated: work.Simulated);
        }
        else
        {
            _ = Task.Run(() => ExecuteRunAsync(work));
        }
    }

    /// <summary>A recipe's own steps, honoring Random (one step) and Concurrent (all at once).</summary>
    async Task<StepOutcome> RunRecipeStepsAsync(Recipe recipe, RunContext ctx)
    {
        var steps = recipe.Steps.Where(s => s.Enabled).ToList();
        if (recipe.Random && steps.Count > 0)
        {
            var total = steps.Sum(s => (long)Math.Max(1, s.Weight));
            var rng = Rng;
            long ticket;
            lock (rng) ticket = total <= int.MaxValue ? rng.Next((int)total) : rng.NextInt64(total);
            var pick = 0;
            while ((ticket -= Math.Max(1, steps[pick].Weight)) >= 0) pick++;
            Activity.Info("recipe", $"{recipe.Name}: picked step {pick + 1} of {steps.Count} at random ({steps[pick].Kind}).", ctx.RunId, simulated: ctx.Simulated);
            steps = new List<Step> { steps[pick] };
        }
        if (!recipe.Concurrent || steps.Count < 2) return await ExecuteStepsAsync(steps, ctx).ConfigureAwait(false);

        // Each step gets its own copy of the variables, so steps running side by side cannot trip over each other.
        var branches = steps.Select(step => new RunContext(ctx.RunId, recipe, ctx.Event,
            new Dictionary<string, object?>(ctx.Vars, StringComparer.OrdinalIgnoreCase), ctx.Simulated, ctx.Depth, this, ctx.CancellationToken)).ToList();
        try
        {
            await Task.WhenAll(steps.Select((step, i) => Task.Run(() => ExecuteStepsAsync(new[] { step }, branches[i])))).ConfigureAwait(false);
        }
        finally
        {
            ctx.StepsRun += branches.Sum(b => b.StepsRun);
        }
        return StepOutcome.Continue;
    }

    internal async Task ExecuteRunAsync(QueuedRun run)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        timeout.CancelAfter(RunTimeout);
        var ctx = new RunContext(run.RunId, run.Recipe, run.Event, run.Vars, run.Simulated, 0, this, timeout.Token);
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
            if (history) History.Finished(run.RunId, outcome == StepOutcome.Stop ? RunState.Stopped : RunState.Completed, _time.GetUtcNow(), ctx.StepsRun, null, RunHistory.Snapshot(ctx.Vars));
            Activity.Info("recipe", $"Done {run.Recipe.Name} in {sw.ElapsedMilliseconds} ms ({ctx.StepsRun} steps{(outcome == StepOutcome.Stop ? ", stopped" : "")})", run.RunId, simulated: run.Simulated);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            var why = _shutdown.IsCancellationRequested ? "Cuetra is shutting down" : $"it ran longer than {RunTimeout.TotalSeconds:0}s";
            result = new RunResult(run.RunId, run.Recipe.Id, false, false, $"Cancelled because {why}.", sw.Elapsed, ctx.StepsRun);
            if (history) History.Finished(run.RunId, RunState.Cancelled, _time.GetUtcNow(), ctx.StepsRun, result.Error, RunHistory.Snapshot(ctx.Vars));
            Activity.Error("recipe", $"{run.Recipe.Name} cancelled because {why}.", run.RunId, simulated: run.Simulated);
        }
        catch (Exception ex)
        {
            var msg = ex is StepException ? ex.Message : $"{ex.GetType().Name}: {ex.Message}";
            result = new RunResult(run.RunId, run.Recipe.Id, false, false, msg, sw.Elapsed, ctx.StepsRun);
            if (history) History.Finished(run.RunId, RunState.Failed, _time.GetUtcNow(), ctx.StepsRun, msg, RunHistory.Snapshot(ctx.Vars));
            Activity.Error("recipe", $"{run.Recipe.Name} failed: {msg}", run.RunId, simulated: run.Simulated);
        }
        run.Completion.TrySetResult(result);
    }

    /// <summary>Runs a list of steps in order. Used by recipes and by steps with children (if, group).</summary>
    public async Task<StepOutcome> ExecuteStepsAsync(IReadOnlyList<Step> steps, RunContext ctx)
    {
        foreach (var step in steps)
        {
            ctx.CancellationToken.ThrowIfCancellationRequested();
            if (!step.Enabled) continue;

            var handler = _steps.Find(step.Kind) ?? throw new StepException($"Unknown step kind '{step.Kind}'.");
            ctx.StepsRun++;
            var outcome = await handler.ExecuteAsync(step, ctx).ConfigureAwait(false);
            if (outcome == StepOutcome.Stop) return StepOutcome.Stop;
        }
        return StepOutcome.Continue;
    }

    internal async Task RunInlineAsync(string recipeId, RunContext parent)
    {
        if (parent.Depth >= MaxInlineDepth)
            throw new StepException($"run: recipes are nested more than {MaxInlineDepth} deep. Check for a recipe that runs itself.");
        var recipe = Find(recipeId) ?? throw new StepException($"run: no recipe with id '{recipeId}'.");
        var child = new RunContext(parent.RunId, recipe, parent.Event, parent.Vars, parent.Simulated, parent.Depth + 1, this, parent.CancellationToken);
        Activity.Info("recipe", $"Run {recipe.Name} (inside {parent.Recipe.Name})", parent.RunId, simulated: parent.Simulated);
        await RunRecipeStepsAsync(recipe, child).ConfigureAwait(false);
        parent.StepsRun += child.StepsRun;
    }

    public async ValueTask DisposeAsync()
    {
        _shutdown.Cancel();
        foreach (var q in _blockingQueues.Values) q.Complete();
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

    sealed record Snapshot(IReadOnlyDictionary<string, Recipe> Recipes, IReadOnlyDictionary<string, QueueDefinition> Queues);

    internal sealed record QueuedRun(string RunId, Recipe Recipe, ShowEvent? Event, Dictionary<string, object?> Vars, bool Simulated, TaskCompletionSource<RunResult> Completion);

    /// <summary>One consumer per blocking queue, so runs on it never overlap.</summary>
    sealed class BlockingQueue
    {
        readonly Channel<QueuedRun> _channel = Channel.CreateUnbounded<QueuedRun>(new UnboundedChannelOptions { SingleReader = true });
        readonly RecipeRuntime _owner;
        int _depth;

        public BlockingQueue(string name, RecipeRuntime owner)
        {
            Name = name;
            _owner = owner;
            _ = Task.Run(ConsumeAsync);
        }

        public string Name { get; }

        public int Post(QueuedRun run)
        {
            var d = Interlocked.Increment(ref _depth);
            _channel.Writer.TryWrite(run);
            return d;
        }

        public void Complete() => _channel.Writer.TryComplete();

        async Task ConsumeAsync()
        {
            await foreach (var run in _channel.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                try
                {
                    try { await _owner.WaitIfPausedAsync(Name).ConfigureAwait(false); }
                    catch (OperationCanceledException) { }
                    await _owner.ExecuteRunAsync(run).ConfigureAwait(false);
                }
                finally { Interlocked.Decrement(ref _depth); }
            }
        }
    }
}
