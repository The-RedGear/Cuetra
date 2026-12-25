using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Tests;

/// <summary>Repeat, For each, While, Break loop, Continue loop, Switch and Case.</summary>
public class LoopStepTests
{
    static Step Inside(string kind, (string, string)[] args, params Step[] steps)
    {
        var s = Make.Step(kind, args);
        s.Steps = steps.ToList();
        return s;
    }
    static Step Say(string text) => Make.Step("chat.send", ("text", text));
    static Step When(string left, string op, string right, params Step[] then)
    {
        var s = Make.Step("if", ("left", left), ("op", op), ("right", right));
        s.Then = then.ToList();
        s.Else = new();
        return s;
    }

    static async Task<List<string>> Run(params Step[] steps)
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var twitch = new FakeConnection();
        host.Chat.Register(twitch);
        host.Runtime.Load(new[] { Make.Command("go", "!go", steps) });
        await host.Chat.IngestAsync(Make.Chat("alice", "!go"));
        await host.Runtime.DrainAsync();
        LastActivity = host.Activity;
        lock (twitch.Sent) return twitch.Sent.Select(s => s.Text).ToList();
    }
    static Cuetra.Core.Activity.ActivityLog? LastActivity;

    [Fact]
    public async Task Repeat_and_for_each_go_round_with_their_variables()
    {
        Assert.Equal(new[] { "0/1", "1/2", "2/3", "after" },
            await Run(Inside("repeat", new[] { ("times", "3") }, Say("%loopIndex%/%loopCount%")), Say("after")));
        Assert.Equal(new[] { "red of 3", "green of 3", "blue of 3" },
            await Run(Inside("foreach", new[] { ("items", "red, green,\nblue") }, Say("%item% of %itemTotal%"))));
        Assert.Equal(new[] { "a b", "c" },
            await Run(Inside("foreach", new[] { ("items", "a b|c"), ("separator", "|"), ("name", "%song%") }, Say("%song%"))));
    }

    [Fact]
    public async Task Break_and_continue_affect_only_the_nearest_loop_and_stop_ends_the_run()
    {
        Assert.Equal(new[] { "0", "2", "done" }, await Run(
            Inside("repeat", new[] { ("times", "5") },
                When("%loopIndex%", "equals", "1", Make.Step("loop.continue")),
                When("%loopIndex%", "equals", "3", Make.Step("loop.break")),
                Say("%loopIndex%")),
            Say("done")));

        // Break inside the inner loop leaves only the inner loop.
        Assert.Equal(new[] { "outer 0", "outer 1" }, await Run(
            Inside("repeat", new[] { ("times", "2") },
                Inside("foreach", new[] { ("items", "x,y") }, Make.Step("loop.break"), Say("never")),
                Say("outer %loopIndex%"))));

        Assert.Equal(new[] { "0" }, await Run(Inside("repeat", new[] { ("times", "3") }, Say("%loopIndex%"), Make.Step("stop")), Say("after")));

        Assert.Empty(await Run(Make.Step("loop.break"), Say("after")));
        Assert.True(Make.HasActivity(LastActivity!, "only works inside While, Repeat or For each"));
    }

    [Fact]
    public async Task While_rechecks_its_condition_and_stops_at_the_limit()
    {
        Assert.Equal(new[] { "1", "2", "3", "done" }, await Run(
            Make.Step("set", ("name", "n"), ("value", "0")),
            Inside("while", new[] { ("left", "%n%"), ("op", "lessThan"), ("right", "3") },
                Make.Step("math.add", ("left", "%n%"), ("right", "1"), ("into", "n")),
                Say("%n%")),
            Say("done")));

        Assert.Equal(5, (await Run(Inside("while", new[] { ("left", "1"), ("op", "equals"), ("right", "1"), ("limit", "5") }, Say("x")), Say("after"))).Count);
        Assert.True(Make.HasActivity(LastActivity!, "still true after 5 times round"));
    }

    [Fact]
    public async Task Switch_runs_the_first_matching_case_or_otherwise()
    {
        Step Pick(string value) => Inside("switch", new[] { ("value", value) },
            Inside("case", new[] { ("values", "red, crimson") }, Say("warm")),
            Inside("case", new[] { ("otherwise", "true") }, Say("other")),
            Inside("case", new[] { ("values", "blue, 7") }, Say("cool")));
        Assert.Equal(new[] { "warm" }, await Run(Pick("Crimson")));
        Assert.Equal(new[] { "cool" }, await Run(Pick("7.0")));
        Assert.Equal(new[] { "other" }, await Run(Pick("green")));

        Assert.Empty(await Run(Make.Step("case", ("values", "x")), Say("after")));
        Assert.True(Make.HasActivity(LastActivity!, "Case only works inside a Switch"));
    }
}
