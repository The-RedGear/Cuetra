using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Tests;

/// <summary>
/// A flood of events must never pile up runs without end: each queue lets a set number of runs go at
/// once, a set number wait, and turns the rest away with a readable Activity warning.
/// </summary>
public class QueueLimitTests : IAsyncLifetime
{
    readonly TempUserData _data = new();
    readonly ManualTime _time = new();
    ActivityLog _log = null!;
    PointsLedger _points = null!;
    RecipeRuntime _runtime = null!;
    StepRegistry _steps = null!;
    readonly HoldStep _hold = new();

    public Task InitializeAsync()
    {
        _log = new ActivityLog();
        var bus = new EventBus(_log);
        var chat = new ChatHub(bus, _log);
        _points = new PointsLedger(_data.Paths.Currencies, _log);
        _steps = StepRegistry.CreateDefault();
        _steps.Register(_hold);
        _runtime = new RecipeRuntime(_log, chat, _points, _steps, _time);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _hold.ReleaseAll();
        await _runtime.DisposeAsync();
        _points.Dispose();
        _data.Dispose();
    }

    static Recipe Held(string id, string queue) => new()
    {
        Id = id, Name = id, Queue = queue,
        Steps = { new Step { Kind = HoldStep.KindName, Args = new() { ["tag"] = "%n%" } } },
    };

    Task<RunResult> Run(string id, int n) => _runtime.RunAsync(id, new() { ["n"] = n.ToString() });

    int Warnings(string text) => _log.Snapshot().Count(e => e.Level == ActivityLevel.Warning && e.Message.Contains(text));

    [Fact]
    public async Task A_full_blocking_queue_turns_runs_away_and_says_so_once_per_ten_seconds()
    {
        _runtime.Load(new[] { Held("alert", "alerts") }, new[] { new QueueDefinition { Name = "alerts", Blocking = true, MaxWaiting = 3 } });

        var runs = Enumerable.Range(1, 10).Select(n => Run("alert", n)).ToList();
        await _hold.WaitForStarted(1);

        // One going, three waiting, six turned away straight away.
        var turnedAway = runs.Skip(4).ToList();
        await Task.WhenAll(turnedAway);
        foreach (var r in turnedAway.Select(t => t.Result))
        {
            Assert.False(r.Success);
            Assert.Contains("turned away", r.Error);
            Assert.Contains("'alerts' already has 3 runs waiting", r.Error);
            Assert.Contains("_queues.json", r.Error);
        }
        Assert.All(runs.Take(4), t => Assert.False(t.IsCompleted));

        // A flood writes one warning, not six.
        Assert.Equal(1, Warnings("was turned away"));

        // Ten seconds on, the next note counts the ones it kept quiet about.
        _time.Advance(TimeSpan.FromSeconds(11));
        var late = await Run("alert", 11);
        Assert.False(late.Success);
        Assert.Equal(1, Warnings("5 more run(s) on this queue were turned away"));

        // The ones that got in still run, one at a time, in the order they came.
        _hold.ReleaseAll();
        var done = await Task.WhenAll(runs.Take(4));
        Assert.All(done, r => Assert.True(r.Success, r.Error));
        Assert.Equal(new[] { "1", "2", "3", "4" }, _hold.Order);
        Assert.Equal(1, _hold.MaxConcurrent);

        var history = _runtime.History.Recent();
        Assert.Equal(7, history.Count(h => h.State == RunState.Cancelled && h.Error!.Contains("turned away")));
        var stats = _runtime.History.Queues(_runtime.QueueDefinitions).Single(q => q.Name == "alerts");
        Assert.Equal(0, stats.Pending);
        Assert.Equal(0, stats.Running);
    }

    [Fact]
    public async Task A_non_blocking_queue_runs_up_to_its_limit_at_once_and_the_rest_wait_their_turn()
    {
        _runtime.Load(new[] { Held("hello", "chatty") }, new[] { new QueueDefinition { Name = "chatty", MaxRunning = 2 } });

        var runs = Enumerable.Range(1, 6).Select(n => Run("hello", n)).ToList();
        await _hold.WaitForStarted(2);
        await Task.Delay(100);
        Assert.Equal(2, _hold.Started);
        Assert.Contains(_log.Snapshot(), e => e.Message.Contains("hello is waiting its turn on 'chatty': 2 runs are already going"));

        _hold.ReleaseAll();
        var done = await Task.WhenAll(runs);
        Assert.All(done, r => Assert.True(r.Success, r.Error));
        Assert.Equal(2, _hold.MaxConcurrent);
        // The first two in start first; the waiting ones only after them.
        Assert.Equal(new[] { "1", "2" }, _hold.Order.Take(2).Order());
        Assert.Equal(new[] { "3", "4", "5", "6" }, _hold.Order.Skip(2).Order());
    }

    [Fact]
    public async Task Max_waiting_zero_skips_a_run_while_the_queue_is_busy()
    {
        _runtime.Load(new[] { Held("brb", "scene") }, new[] { new QueueDefinition { Name = "scene", Blocking = true, MaxWaiting = 0 } });

        var first = Run("brb", 1);
        await _hold.WaitForStarted(1);
        var second = await Run("brb", 2);
        Assert.False(second.Success);
        Assert.Equal("brb was skipped: queue 'scene' is busy and lets no runs wait.", second.Error);

        _hold.ReleaseAll();
        Assert.True((await first).Success);
        // Once the queue is free again, the next run goes.
        Assert.True((await Run("brb", 3)).Success);
    }

    [Fact]
    public async Task A_paused_queue_holds_no_more_than_its_limit()
    {
        _runtime.Load(new[] { Held("alert", "alerts") }, new[] { new QueueDefinition { Name = "alerts", Blocking = true, MaxWaiting = 2 } });
        _runtime.PauseQueue("alerts");

        var runs = Enumerable.Range(1, 5).Select(n => Run("alert", n)).ToList();
        var refused = await Task.WhenAll(runs.Skip(2));
        Assert.All(refused, r => Assert.Contains("is paused and already holds 2 waiting runs", r.Error));
        Assert.Contains("Resume the queue", refused[0].Error);

        Assert.Equal(2, _runtime.ResumeQueue("alerts"));
        _hold.ReleaseAll();
        Assert.All(await Task.WhenAll(runs.Take(2)), r => Assert.True(r.Success, r.Error));
        Assert.Equal(new[] { "1", "2" }, _hold.Order);
    }

    [Fact]
    public void Queues_without_limits_get_safe_defaults_and_bad_limits_are_reported()
    {
        var plain = new QueueDefinition { Name = "default" };
        Assert.Equal(25, plain.RunningLimit);
        Assert.Equal(500, plain.WaitingLimit);
        Assert.Equal(1, new QueueDefinition { Blocking = true, MaxRunning = 9 }.RunningLimit);

        Directory.CreateDirectory(_data.Paths.Recipes);
        File.WriteAllText(Path.Combine(_data.Paths.Recipes, RecipeStore.QueuesFile),
            """[ { "name": "alerts", "blocking": true, "maxWaiting": -1 }, { "name": "chatty", "maxRunning": 0 } ]""");
        var report = new RecipeStore(_data.Paths.Recipes, _steps, _log).LoadAll();

        Assert.Contains(report.Problems, p => p.File == RecipeStore.QueuesFile && p.Message.Contains("Queue 'alerts': maxWaiting must be 0 or more, not -1. Using 500."));
        Assert.Contains(report.Problems, p => p.File == RecipeStore.QueuesFile && p.Message.Contains("Queue 'chatty': maxRunning must be 1 or more, not 0. Using 25."));
        Assert.All(report.Queues, q => { Assert.Null(q.MaxRunning); Assert.Null(q.MaxWaiting); });
    }

    /// <summary>A step that holds its run until the test lets it go.</summary>
    sealed class HoldStep : IStepHandler
    {
        public const string KindName = "test.hold";
        readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int _current, _started;
        public int MaxConcurrent;
        public List<string> Order { get; } = new();
        public int Started => Volatile.Read(ref _started);
        public string Kind => KindName;
        public string Summary => "test";
        public IEnumerable<string> Validate(Step step) => Array.Empty<string>();

        public void ReleaseAll() => _release.TrySetResult();

        public async Task WaitForStarted(int count)
        {
            for (var i = 0; i < 500 && Started < count; i++) await Task.Delay(10);
            Assert.True(Started >= count, $"only {Started} run(s) started");
        }

        public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
        {
            var now = Interlocked.Increment(ref _current);
            lock (Order)
            {
                MaxConcurrent = Math.Max(MaxConcurrent, now);
                Order.Add(ctx.Render(step.Arg("tag")));
            }
            Interlocked.Increment(ref _started);
            await _release.Task.WaitAsync(ctx.CancellationToken);
            Interlocked.Decrement(ref _current);
            return StepOutcome.Continue;
        }
    }
}
