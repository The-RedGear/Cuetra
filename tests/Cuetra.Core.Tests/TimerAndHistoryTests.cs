using System.Collections.Concurrent;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Timers;

namespace Cuetra.Core.Tests;

public class TimerTests
{
    static (TimerService Timers, EventBus Bus, ManualTime Time, ConcurrentQueue<ShowEvent> Events) Make(TempUserData d)
    {
        var log = new ActivityLog();
        var bus = new EventBus(log);
        var events = new ConcurrentQueue<ShowEvent>();   // timers publish from the background while the test reads
        bus.Subscribe("capture", (e, _) => { events.Enqueue(e); return Task.CompletedTask; });
        var time = new ManualTime();
        return (new TimerService(d.Paths.Timers, bus, log, time, runTickLoop: false), bus, time, events);
    }

    static async Task Until(Func<bool> c)
    {
        for (var i = 0; i < 200 && !c(); i++) await Task.Delay(10);
        Assert.True(c());
    }

    [Fact]
    public async Task Countdown_runs_pauses_resumes_and_finishes_once()
    {
        using var d = new TempUserData();
        var (timers, _, time, events) = Make(d);
        timers.Upsert(new TimerDefinition { Id = "brb", Name = "BRB", DurationSeconds = 60 });

        timers.Start("brb");
        time.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal("0:40", timers.Get("brb")!.Display);

        timers.Pause("brb");
        time.Advance(TimeSpan.FromMinutes(5));
        timers.Tick();
        Assert.Equal("0:40", timers.Get("brb")!.Display);

        timers.Start("brb");
        time.Advance(TimeSpan.FromSeconds(41));
        timers.Tick();
        timers.Tick();
        Assert.Equal(TimerState.Finished, timers.Get("brb")!.State);
        await Until(() => events.Any(e => e.Type == TimerService.FinishedType) && events.Any(e => e.Type == TimerService.StartedType));
        Assert.Equal("brb", events.Single(e => e.Type == TimerService.FinishedType).Data["timerId"]);
        Assert.Single(events, e => e.Type == TimerService.StartedType); // resume is not a new start
    }

    [Fact]
    public async Task Repeating_countdown_starts_over()
    {
        using var d = new TempUserData();
        var (timers, _, time, events) = Make(d);
        timers.Upsert(new TimerDefinition { Id = "r", Name = "Reminder", DurationSeconds = 10, Repeat = true });
        timers.Start("r");
        time.Advance(TimeSpan.FromSeconds(10));
        timers.Tick();
        Assert.Equal(TimerState.Running, timers.Get("r")!.State);
        Assert.Equal("0:10", timers.Get("r")!.Display);
        await Until(() => events.Any(e => e.Type == TimerService.FinishedType));
    }

    [Fact]
    public void Stopwatch_counts_up_and_never_finishes()
    {
        using var d = new TempUserData();
        var (timers, _, time, _) = Make(d);
        timers.Upsert(new TimerDefinition { Id = "up", Name = "Uptime", Mode = TimerMode.Stopwatch });
        timers.Start("up");
        time.Advance(TimeSpan.FromMinutes(75) + TimeSpan.FromSeconds(3));
        timers.Tick();
        var s = timers.Get("up")!;
        Assert.Equal(TimerState.Running, s.State);
        Assert.Equal("1:15:03", s.Display);
    }

    [Fact]
    public void Definitions_persist_and_ids_are_made_from_names()
    {
        using var d = new TempUserData();
        var (timers, _, _, _) = Make(d);
        var a = timers.Upsert(new TimerDefinition { Name = "Hype Train!", DurationSeconds = 30 });
        var b = timers.Upsert(new TimerDefinition { Name = "Hype Train!", DurationSeconds = 30 });
        Assert.Equal("hype-train", a.Id);
        Assert.Equal("hype-train-2", b.Id);

        var (again, _, _, _) = Make(d);
        Assert.Equal(2, again.All().Count);
        Assert.Equal(TimerState.Stopped, again.Get("hype-train")!.State);
    }

    [Fact]
    public void Bad_input_gets_a_clear_message()
    {
        using var d = new TempUserData();
        var (timers, _, _, _) = Make(d);
        Assert.Contains("length above zero", Assert.Throws<ArgumentException>(() => timers.Upsert(new TimerDefinition { Name = "x", DurationSeconds = 0 })).Message);
        Assert.Contains("No timer with id 'nope'", Assert.Throws<InvalidOperationException>(() => timers.Start("nope")).Message);
    }

    [Theory]
    [InlineData("90", 90)]
    [InlineData("1:30", 90)]
    [InlineData("1:00:00", 3600)]
    [InlineData("5m", 300)]
    [InlineData("45s", 45)]
    [InlineData("2h", 7200)]
    public void Durations_parse(string text, int seconds)
    {
        Assert.Equal(seconds, TimerSnapshot.ParseDuration(text));
    }

    [Fact]
    public void Junk_durations_do_not_parse()
    {
        Assert.Equal(5400, TimerSnapshot.ParseDuration("1h30m"));
        Assert.Equal(5415, TimerSnapshot.ParseDuration("1h 30m 15s"));
        Assert.Equal(125, TimerSnapshot.ParseDuration("2m5s"));
        Assert.Null(TimerSnapshot.ParseDuration("h"));
        Assert.Null(TimerSnapshot.ParseDuration("5x"));
        Assert.Null(TimerSnapshot.ParseDuration("soon"));
        Assert.Null(TimerSnapshot.ParseDuration("1:2:3:4"));
        Assert.Null(TimerSnapshot.ParseDuration(""));
    }
}

public class TimerRecipeTests
{
    [Fact]
    public async Task Brb_command_starts_the_timer_and_its_finish_triggers_a_recipe()
    {
        using var d = new TempUserData();
        var time = new ManualTime();
        await using var host = new ShowHost(d.Paths, time, writeLogFiles: false);
        var twitch = new FakeConnection();
        host.Chat.Register(twitch);

        await host.Chat.IngestAsync(Make.Chat("viewer", "!brb"));            // needs mod
        await host.Chat.IngestAsync(Make.Chat("mod", "!brb", Roles.Moderator));
        await host.Runtime.DrainAsync();

        Assert.Equal(TimerState.Running, host.Timers.Get("brb")!.State);
        Assert.Equal("Be right back! Back in 5:00.", twitch.Sent.Last().Text);

        time.Advance(TimeSpan.FromMinutes(5));
        host.Timers.Tick();
        for (var i = 0; i < 200 && twitch.Sent.Last().Text != "And we're back!"; i++)
        {
            await Task.Delay(10);
            await host.Runtime.DrainAsync();
        }
        Assert.True(twitch.Sent.Last().Text == "And we're back!", string.Join("\n", host.Activity.Snapshot().Select(e => e.Category + " " + e.Message)));
    }

    [Fact]
    public void Timer_trigger_without_an_id_is_rejected_on_load()
    {
        using var d = new TempUserData();
        Make.WriteRecipe(d.Paths, "t.json", """{ "id": "t", "triggers": [ { "kind": "timer" } ], "steps": [ { "kind": "stop" } ] }""");
        var report = new RecipeStore(d.Paths.Recipes, Recipes.Steps.StepRegistry.CreateDefault(), new ActivityLog()).LoadAll();
        Assert.Contains(report.Problems, p => p.Message.Contains("timer trigger needs 'timer'"));
    }
}

public class RunHistoryTests
{
    [Fact]
    public async Task Runs_are_recorded_with_state_and_queue_counters()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Chat.Register(new FakeConnection());

        await host.Chat.IngestAsync(Make.Chat("alice", "!hello"));
        await host.Runtime.DrainAsync();
        var inputs = new Dictionary<string, object?> { ["api_key"] = "never-show" };
        for (int i = 0; i < 100; i++) inputs[$"v{i}"] = i;
        var bad = await host.Runtime.RunAsync("coins", inputs); // no viewer to look up: fails
        await host.Runtime.DrainAsync();

        var runs = host.Runtime.History.Recent();
        var hello = runs.Single(r => r.RecipeId == "hello");
        Assert.Equal(RunState.Completed, hello.State);
        Assert.Equal("alice", hello.User);
        Assert.Contains("alice", hello.QueuedVariables);
        Assert.Contains("alice", hello.FinalVariables);
        var failed = runs.First(r => r.RecipeId == "coins");
        foreach (var snapshot in new[] { failed.QueuedVariables, failed.FinalVariables })
        {
            Assert.Contains("api_key = [hidden]", snapshot);
            Assert.DoesNotContain("never-show", snapshot);
            Assert.Contains("More variables omitted", snapshot);
        }
        Assert.NotNull(hello.CompletedAt);
        Assert.False(bad.Success);
        Assert.Equal(RunState.Failed, runs.First(r => r.RecipeId == "coins").State);
        Assert.Contains("needs a viewer", runs.First(r => r.RecipeId == "coins").Error);
        Assert.Equal("coins", runs[0].RecipeId); // newest first

        var def = host.Runtime.History.Queues(host.Runtime.QueueDefinitions).Single(q => q.Name == "default");
        Assert.True(def.Completed >= 2);
        Assert.Equal(1, def.Failed);
        Assert.Equal(0, def.Pending);
        Assert.Contains(host.Runtime.History.Queues(host.Runtime.QueueDefinitions), q => q.Name == "alerts" && q.Blocking);
    }
}
