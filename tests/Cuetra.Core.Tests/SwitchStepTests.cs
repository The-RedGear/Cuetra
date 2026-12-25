using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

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
}
