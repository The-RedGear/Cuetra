using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Tests;

/// <summary>Steps that turn recipes, triggers, commands and queues on and off: saved, and seen after a reload.</summary>
public class SwitchStepTests
{
    static Recipe Hello() => new()
    {
        Id = "greet", Name = "Greeter", Group = "Fun",
        Triggers =
        {
            new Trigger { Kind = TriggerKind.Command, Command = "!greet", Aliases = new() { "!gr" }, Group = "Chatty" },
            new Trigger { Kind = TriggerKind.Command, Command = "!wavey", Group = "Chatty" },
        },
        Steps = { Make.Step("chat.send", ("text", "hello")) },
    };

    static Recipe Control(params Step[] steps) => new() { Id = "control", Name = "Control", Group = "Admin", Steps = steps.ToList() };

    static async Task<RunResult> Run(ShowHost host, Step step, bool simulated = false)
    {
        host.Store.Save(Control(step));
        host.ReloadRecipes();
        return await host.Runtime.RunAsync("control", simulated: simulated);
    }

    static ShowHost Start(TempUserData d)
    {
        var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Store.Save(Hello());
        host.ReloadRecipes();
        return host;
    }

    [Fact]
    public async Task Recipes_and_groups_turn_off_and_on_and_stay_that_way_after_a_reload()
    {
        using var d = new TempUserData();
        await using var host = Start(d);

        var off = await Run(host, Make.Step("recipe.state", ("recipe", "Greeter"), ("turn", "off")));
        Assert.True(off.Success, off.Error);
        Assert.False(host.Runtime.Find("greet")!.Enabled);
        Assert.False(host.Store.LoadAll().Recipes.Single(r => r.Id == "greet").Enabled);

        await Run(host, Make.Step("recipe.state", ("recipe", "greet"), ("turn", "toggle")));
        Assert.True(host.Runtime.Find("greet")!.Enabled);

        await Run(host, Make.Step("recipe.state", ("recipe", "greet"), ("turn", "off")), simulated: true);
        Assert.True(host.Runtime.Find("greet")!.Enabled);

        await Run(host, Make.Step("recipe.group.state", ("group", "fun"), ("turn", "toggle")));
        Assert.False(host.Runtime.Find("greet")!.Enabled);
        Assert.True(host.Runtime.Find("control")!.Enabled);

        var missing = await Run(host, Make.Step("recipe.state", ("recipe", "Nope")));
        Assert.Contains("there is no recipe \"Nope\"", missing.Error);
    }

    [Fact]
    public async Task Triggers_commands_and_command_groups_turn_off_and_on()
    {
        using var d = new TempUserData();
        await using var host = Start(d);
        Trigger T(int i) => host.Runtime.Find("greet")!.Triggers[i];

        await Run(host, Make.Step("trigger.state", ("recipe", "greet"), ("trigger", "2"), ("turn", "off")));
        Assert.Equal((true, false), (T(0).Enabled, T(1).Enabled));

        await Run(host, Make.Step("command.state", ("command", "!GR"), ("turn", "off")));
        Assert.Equal((false, false), (T(0).Enabled, T(1).Enabled));

        var check = new Step { Kind = "command.if", Args = { ["command"] = "!greet" }, Then = new() { Make.Step("set", ("name", "x"), ("value", "on")) }, Else = new() { Make.Step("stop") } };
        Assert.True((await Run(host, check)).Stopped);

        await Run(host, Make.Step("command.group.state", ("group", "chatty"), ("turn", "on")));
        Assert.Equal((true, true), (T(0).Enabled, T(1).Enabled));
        Assert.False((await Run(host, check)).Stopped);

        var wrong = await Run(host, Make.Step("trigger.state", ("recipe", "greet"), ("trigger", "!nope")));
        Assert.Contains("has no trigger \"!nope\"", wrong.Error);
    }

    [Fact]
    public async Task Queues_pause_and_resume_from_a_step()
    {
        using var d = new TempUserData();
        await using var host = Start(d);
        Assert.True((await Run(host, Make.Step("queue.state", ("queue", "default"), ("action", "pause")))).Success);
        Assert.True(host.Runtime.IsPaused("default"));

        // Running the control recipe now would wait on the paused queue, so check from an Always Run recipe.
        var resume = Control(Make.Step("queue.state", ("queue", "Default"), ("action", "toggle")));
        resume.AlwaysRun = true;
        host.Store.Save(resume);
        host.ReloadRecipes();
        Assert.True((await host.Runtime.RunAsync("control")).Success);
        Assert.False(host.Runtime.IsPaused("default"));

        Assert.Contains("there is no queue \"Music\"", (await Run(host, Make.Step("queue.state", ("queue", "Music")))).Error);
    }

    [Fact]
    public async Task Queue_steps_count_force_shuffle_clear_and_switch_one_at_a_time()
    {
        using var d = new TempUserData();
        await using var host = Start(d);
        // Each alert holds its place until the test opens the gate, however slow the PC is.
        var gate = new Gate();
        host.Steps.Register(gate);
        host.Store.SaveQueues([new QueueDefinition { Name = "Alerts", Blocking = true }]);
        host.Store.Save(new Recipe { Id = "alert", Name = "Alert", Queue = "Alerts", Steps = { Make.Step("test.gate") } });
        host.ReloadRecipes();
        var runs = Enumerable.Range(0, 5).Select(_ => host.Runtime.RunAsync("alert")).ToList();
        await Wait.Until(() => host.Runtime.WaitingCount("Alerts") == 4 && host.Runtime.RunningCount("Alerts") == 1, "4 alerts waiting and 1 going");

        var count = Control(Make.Step("queue.count", ("queue", "alerts")), Make.Step("log", ("message", "Q %queueWaiting%/%queueRunning%/%queueBlocking%")));
        host.Store.Save(count);
        host.ReloadRecipes();
        Assert.True((await host.Runtime.RunAsync("control")).Success);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("Q 4/1/", StringComparison.Ordinal) && e.Message.EndsWith("ue", StringComparison.OrdinalIgnoreCase));

        // Simulated: nothing moves.
        Assert.True((await Run(host, Make.Step("queue.clear", ("queue", "Alerts")), simulated: true)).Success);
        Assert.Equal(4, host.Runtime.WaitingCount("Alerts"));

        Assert.True((await Run(host, Make.Step("queue.force", ("queue", "Alerts"), ("which", "next")))).Success);
        Assert.Equal(3, host.Runtime.WaitingCount("Alerts"));
        Assert.Equal(1, host.Runtime.RunningCount("Alerts"));   // the forced run goes outside the queue's one slot
        Assert.True((await Run(host, Make.Step("queue.shuffle", ("queue", "Alerts")))).Success);
        Assert.Equal(3, host.Runtime.WaitingCount("Alerts"));

        Assert.True((await Run(host, Make.Step("queue.clear", ("queue", "Alerts")))).Success);
        Assert.Equal(0, host.Runtime.WaitingCount("Alerts"));
        gate.OpenAll();
        var results = await Task.WhenAll(runs).WaitAsync(Wait.Long);
        Assert.Equal(2, results.Count(r => r.Success));   // the one going and the one forced
        Assert.Equal(3, results.Count(r => r.Error?.Contains("was cleared while it waited") == true));

        // Off: the queue runs side by side, so waiting runs start at once.
        gate.Close();
        runs = Enumerable.Range(0, 3).Select(_ => host.Runtime.RunAsync("alert")).ToList();
        await Wait.Until(() => host.Runtime.WaitingCount("Alerts") == 2, "2 alerts waiting");
        Assert.True((await Run(host, Make.Step("queue.blocking", ("queue", "Alerts"), ("turn", "off")))).Success);
        Assert.Equal((0, 3, false), (host.Runtime.WaitingCount("Alerts"), host.Runtime.RunningCount("Alerts"), host.Runtime.IsBlocking("Alerts")));
        host.ReloadRecipes();
        Assert.False(host.Runtime.IsBlocking("Alerts"));   // lasts until Cuetra closes, even across a reload
        Assert.True(host.Store.LoadAll().Queues.Single().Blocking);   // the saved setting is untouched
        gate.OpenAll();
        Assert.All(await Task.WhenAll(runs).WaitAsync(Wait.Long), r => Assert.True(r.Success));

        Assert.Contains("which must be next or random", (await Run(host, Make.Step("queue.force", ("queue", "Alerts"), ("which", "last")))).Error);
    }

    sealed class Gate : IStepHandler
    {
        TaskCompletionSource _open = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string Kind => "test.gate";
        public string Summary => "test";
        public IEnumerable<string> Validate(Step step) => Array.Empty<string>();
        public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx) => _open.Task.ContinueWith(_ => StepOutcome.Continue);
        public void OpenAll() => _open.TrySetResult();
        public void Close() => _open = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
